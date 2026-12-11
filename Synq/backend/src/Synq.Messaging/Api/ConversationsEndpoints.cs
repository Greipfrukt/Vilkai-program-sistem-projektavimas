using Microsoft.EntityFrameworkCore;
using Npgsql;
using Synq.Common.Contracts;
using Synq.Common.Errors;
using Synq.Common.Events;
using Synq.Common.Events.Outbox;
using Synq.Common.Events.Payloads;
using Synq.Common.Http;
using Synq.Common.Time;
using Synq.Messaging.Clients;
using Synq.Messaging.Data;
using Synq.Messaging.Data.Entities;
using Synq.Messaging.Domain;

namespace Synq.Messaging.Api;

/// <summary>
/// Pokalbiai (R-04, FR-008, FR-015, FR-021): mano pokalbių sąrašas su neperskaitytais, DM / grupės kūrimas, vienas pokalbis.
/// CHANNEL pokalbiai kuriami ne čia, o iš <c>channel.created</c> įvykio (id = channelId).
/// </summary>
public static class ConversationsEndpoints
{
    public const int MaxOtherParticipants = 19;

    public static void MapConversationsEndpoints(this IEndpointRouteBuilder app)
    {
        var workspace = app.MapGroup("/api/v1/workspaces/{workspaceId:guid}/conversations");
        workspace.MapGet("", List);
        workspace.MapPost("", Create);

        app.MapGet("/api/v1/conversations/{conversationId:guid}", Get);
    }

    /// <summary>
    /// GET /workspaces/{id}/conversations – pokalbiai, kurių dalyvis esu. type filtras, sort=name|lastMessageAtUtc
    /// (numatyta -lastMessageAtUtc; pokalbis be žinučių rūšiuojamas pagal sukūrimo laiką).
    /// </summary>
    private static async Task<IResult> List(
        Guid workspaceId, string? type, int? offset, int? limit, string? sort, HttpContext http,
        IWorkspaceAccess access, ConversationViews views, CancellationToken ct)
    {
        var me = http.RequireUserId();
        var page = PageRequest.From(offset, limit);
        var typeFilter = ParseType(type);
        var order = ParseSort(sort);

        if (!(await access.CheckAsync(me, workspaceId, null, AccessActions.WorkspaceRead, ct)).Allowed)
            throw ApiException.Forbidden();

        var rows = await views.MineAsync(me, workspaceId, typeFilter, ct);
        IOrderedEnumerable<ConversationViews.Row>? sorted = null;
        foreach (var (field, descending) in order)
        {
            Func<ConversationViews.Row, object> key = field == "name"
                ? r => ConversationViews.NameFor(r, me).ToLowerInvariant()
                : r => r.Conversation.LastMessageAtUtc ?? r.Conversation.CreatedAtUtc;
            sorted = sorted is null
                ? descending ? rows.OrderByDescending(key) : rows.OrderBy(key)
                : descending ? sorted.ThenByDescending(key) : sorted.ThenBy(key);
        }
        var pageRows = (sorted ?? rows.OrderBy(_ => 0)).ThenBy(r => r.Conversation.Id)
            .Skip(page.Offset).Take(page.Limit).ToList();

        var items = await views.ToDtosAsync(pageRows, me, alwaysIncludeParticipants: false, ct);
        return Results.Ok(new ConversationPageDto(items, rows.Count, page.Offset, page.Limit));
    }

    /// <summary>
    /// POST /workspaces/{id}/conversations: 1 kitas dalyvis → DIRECT (jei pora jau turi DM – 200 su esamu),
    /// 2–19 → GROUP. Visi turi būti workspace nariai (kitaip 422 NOT_A_MEMBER). Kūrėjas pridedamas automatiškai.
    /// </summary>
    private static async Task<IResult> Create(
        Guid workspaceId, CreateConversationRequest request, HttpContext http,
        IWorkspaceAccess access, MessagingDbContext db, OutboxWriter outbox, ConversationViews views, TimeProvider time,
        CancellationToken ct)
    {
        var me = http.RequireUserId();

        var others = ValidateParticipants(request.ParticipantUserIds, me);

        if (!(await access.CheckAsync(me, workspaceId, null, AccessActions.WorkspaceRead, ct)).Allowed)
            throw ApiException.Forbidden();

        var decisions = await Task.WhenAll(others.Select(id => access.CheckAsync(id, workspaceId, null, AccessActions.WorkspaceRead, ct)));
        if (decisions.Any(d => !d.Allowed))
            throw new ApiException(ErrorCodes.NotAMember);

        var type = others.Count == 1 ? ConversationType.Direct : ConversationType.Group;
        var directKey = type == ConversationType.Direct ? DirectKey(me, others[0]) : null;
        var everyone = new List<Guid> { me };
        everyone.AddRange(others);

        if (directKey is not null && await FindDirectAsync(db, workspaceId, directKey, ct) is { } existing)
            return Results.Ok(await views.ToDtoAsync(await RestoreDirectParticipantsAsync(db, outbox, time, existing, everyone, ct), me, ct));

        for (var attempt = 1; ; attempt++)
        {
            var conversation = await TryInsertAsync(db, outbox, time, workspaceId, type, directKey, me, everyone, ct);
            if (conversation is not null)
                return Results.Created($"/api/v1/conversations/{conversation.Id}", await views.ToDtoAsync(conversation, me, ct));

            db.ChangeTracker.Clear();
            // Abu vartotojai vienu metu kūrė tą patį DM – laimėjo kitas.
            if (directKey is not null && await FindDirectAsync(db, workspaceId, directKey, ct) is { } winner)
                return Results.Ok(await views.ToDtoAsync(await RestoreDirectParticipantsAsync(db, outbox, time, winner, everyone, ct), me, ct));
            if (attempt == 3)
                throw new InvalidOperationException("Conversation creation kept conflicting with membership changes.");
        }
    }

    /// <summary>
    /// Įrašo pokalbį. Workspace prieigos patikra ir įrašymas nėra viena transakcija, todėl tikriname ir narystės
    /// projekciją: jei pašalinimas jau pritaikytas - 422 NOT_A_MEMBER. Narystės eilutės "paliečiamos" su concurrency
    /// token, todėl lygiagretus pašalinimas arba palaukia mūsų (ir ištrina naujas dalyvio eilutes), arba mes gauname
    /// konfliktą ir bandome dar kartą. null - konfliktas (DM unikalumas ar narystė), reikia bandyti iš naujo.
    /// </summary>
    private static async Task<Conversation?> TryInsertAsync(
        MessagingDbContext db, OutboxWriter outbox, TimeProvider time, Guid workspaceId, ConversationType type, string? directKey,
        Guid me, List<Guid> everyone, CancellationToken ct)
    {
        var members = await db.WorkspaceMembers
            .Where(m => m.WorkspaceId == workspaceId && everyone.Contains(m.UserId))
            .ToListAsync(ct);
        if (members.Any(m => !m.Active))
            throw new ApiException(ErrorCodes.NotAMember);
        foreach (var member in members)
            db.Entry(member).Property(m => m.MembershipVersion).IsModified = true;

        var now = time.UtcNowMs();
        var conversation = new Conversation
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Type = type,
            DirectKey = directKey,
            CreatedByUserId = me,
            CreatedAtUtc = now,
            Participants = everyone.Select(id => new ConversationParticipant { UserId = id, JoinedAtUtc = now }).ToList(),
        };
        db.Conversations.Add(conversation);
        outbox.Enqueue(db, EventTypes.ConversationCreated, conversation.Id, workspaceId,
            new ConversationCreated(conversation.Id, type, everyone));

        try
        {
            await db.SaveChangesAsync(ct);
            return conversation;
        }
        catch (DbUpdateConcurrencyException)
        {
            return null;
        }
        catch (DbUpdateException ex) when (directKey is not null && ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return null;
        }
    }

    /// <summary>
    /// Grąžinamas esamas DM turi būti naudojamas: pašalinus narį <c>ProjectionConsumer</c> ištrina jo dalyvio eilutes,
    /// o DirectKey unikalus, todėl grįžęs narys naujo DM sukurti negali. Trūkstami dalyviai pridedami atgal
    /// (senos žinutės jiems nepažymimos neperskaitytomis) ir jiems siunčiamas conversation.created (WS prenumerata).
    /// Narystės „paliečiamos“ kaip <see cref="TryInsertAsync"/> – lygiagretus pašalinimas sukelia konfliktą ir kartojimą.
    /// </summary>
    private static async Task<Conversation> RestoreDirectParticipantsAsync(
        MessagingDbContext db, OutboxWriter outbox, TimeProvider time, Conversation existing, List<Guid> everyone, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            var present = await db.Participants
                .Where(p => p.ConversationId == existing.Id && everyone.Contains(p.UserId))
                .Select(p => p.UserId)
                .ToListAsync(ct);
            var missing = everyone.Except(present).ToList();
            if (missing.Count == 0)
                return existing;

            var members = await db.WorkspaceMembers
                .Where(m => m.WorkspaceId == existing.WorkspaceId && missing.Contains(m.UserId))
                .ToListAsync(ct);
            if (members.Any(m => !m.Active))
                throw new ApiException(ErrorCodes.NotAMember);
            foreach (var member in members)
                db.Entry(member).Property(m => m.MembershipVersion).IsModified = true;

            var now = time.UtcNowMs();
            var lastSeq = await db.Conversations.Where(c => c.Id == existing.Id).Select(c => c.LastSeq).SingleAsync(ct);
            foreach (var userId in missing)
                db.Participants.Add(new ConversationParticipant
                {
                    ConversationId = existing.Id, UserId = userId, JoinedAtUtc = now, LastReadSeq = lastSeq,
                });
            outbox.Enqueue(db, EventTypes.ConversationCreated, existing.Id, existing.WorkspaceId,
                new ConversationCreated(existing.Id, existing.Type, missing));

            try
            {
                await db.SaveChangesAsync(ct);
                return existing;
            }
            catch (DbUpdateException ex) when (attempt < 3 &&
                (ex is DbUpdateConcurrencyException || ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }))
            {
                // Kita užklausa ką tik pridėjo tą patį dalyvį arba lygiagrečiai pasikeitė narystė – tikriname iš naujo.
                db.ChangeTracker.Clear();
            }
        }
    }

    /// <summary>GET /conversations/{id} – su dalyviais; teisės kaip istorijai.</summary>
    private static async Task<IResult> Get(
        Guid conversationId, HttpContext http, ConversationGuard guard, ConversationViews views, CancellationToken ct)
    {
        var me = http.RequireUserId();
        var conversation = await guard.RequireAsync(conversationId, me, ConversationAccessLevel.Read, ct);
        return Results.Ok(await views.ToDtoAsync(conversation, me, ct));
    }

    /// <summary>Surūšiuota pora – tas pats raktas nepriklausomai nuo to, kas kuria.</summary>
    public static string DirectKey(Guid a, Guid b) =>
        a.CompareTo(b) < 0 ? $"{a:N}:{b:N}" : $"{b:N}:{a:N}";

    private static Task<Conversation?> FindDirectAsync(MessagingDbContext db, Guid workspaceId, string directKey, CancellationToken ct) =>
        db.Conversations.AsNoTracking().FirstOrDefaultAsync(c => c.WorkspaceId == workspaceId && c.DirectKey == directKey, ct);

    private static List<Guid> ValidateParticipants(IReadOnlyList<Guid>? ids, Guid me)
    {
        const string field = "participantUserIds";
        if (ids is null || ids.Count == 0)
            throw ApiException.Validation(field, FieldErrorCodes.Required, "Add at least one participant.");
        if (ids.Any(id => id == Guid.Empty))
            throw ApiException.Validation(field, FieldErrorCodes.InvalidFormat, "Participant ids must be valid UUIDs.");
        if (ids.Distinct().Count() != ids.Count)
            throw ApiException.Validation(field, FieldErrorCodes.NotAllowed, "Participants must be unique.");

        // Kūrėjas pridedamas automatiškai; jei jis nurodytas sąraše – tiesiog praleidžiamas.
        var others = ids.Where(id => id != me).ToList();
        if (others.Count == 0)
            throw ApiException.Validation(field, FieldErrorCodes.Required, "Add at least one other participant.");
        if (others.Count > MaxOtherParticipants)
            throw ApiException.Validation(field, FieldErrorCodes.OutOfRange, $"At most {MaxOtherParticipants} other participants.");
        return others;
    }

    private static ConversationType? ParseType(string? value) => value switch
    {
        null or "" => null,
        "CHANNEL" => ConversationType.Channel,
        "DIRECT" => ConversationType.Direct,
        "GROUP" => ConversationType.Group,
        _ => throw ApiException.BadRequest("type must be CHANNEL, DIRECT or GROUP."),
    };

    private static List<(string Field, bool Descending)> ParseSort(string? sort)
    {
        var spec = string.IsNullOrWhiteSpace(sort) ? "-lastMessageAtUtc" : sort;
        var result = new List<(string, bool)>();
        foreach (var raw in spec.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var descending = raw.StartsWith('-');
            var field = descending ? raw[1..] : raw;
            if (field is not ("name" or "lastMessageAtUtc"))
                throw ApiException.BadRequest($"Unknown sort field '{field}'. Allowed: name, lastMessageAtUtc.");
            result.Add((field, descending));
        }
        return result;
    }
}
