using Microsoft.EntityFrameworkCore;
using Npgsql;
using Synq.Common.Contracts;
using Synq.Common.Errors;
using Synq.Common.Events;
using Synq.Common.Events.Outbox;
using Synq.Common.Events.Payloads;
using Synq.Common.Http;
using Synq.Common.Time;
using Synq.Workspace.Data;
using Synq.Workspace.Data.Entities;
using Synq.Workspace.Domain;

namespace Synq.Workspace.Api;

/// <summary>
/// Kanalai (P-08, FR-009, FR-010): kūrimas, sąrašas, detalės, pervadinimas ir archyvavimas.
/// Dalyviai – <see cref="ParticipantsEndpoints"/>.
/// </summary>
public static class ChannelsEndpoints
{
    private static readonly SortMap<Channel> Sorts = new SortMap<Channel>(c => c.Id)
        .Add("name", c => c.NameKey)
        .Add("createdAtUtc", c => c.CreatedAtUtc);

    public static void MapChannelsEndpoints(this IEndpointRouteBuilder app)
    {
        var workspaceChannels = app.MapGroup("/api/v1/workspaces/{workspaceId:guid}/channels");
        workspaceChannels.MapPost("", Create);
        workspaceChannels.MapGet("", List);

        var channels = app.MapGroup("/api/v1/channels/{channelId:guid}");
        channels.MapGet("", Get);
        channels.MapPatch("", Update);
    }

    /// <summary>Tik OWNER/ADMINISTRATOR. Kūrėjas – pirmasis dalyvis. channel.created → Messaging sukuria CHANNEL pokalbį.</summary>
    private static async Task<IResult> Create(
        Guid workspaceId, CreateChannelRequest request, WorkspaceDbContext db, OutboxWriter outbox,
        TimeProvider time, HttpContext http, CancellationToken ct)
    {
        var me = http.RequireUserId();
        var v = new Validator();
        var name = v.Text("name", request.Name, min: 2, max: 50);
        var visibility = v.Required("visibility", request.Visibility);
        v.ThrowIfInvalid();

        var membership = await db.RequireMemberAsync(workspaceId, me, ct);
        if (!AccessRules.CanManageChannels(membership.Role))
            throw ApiException.Forbidden();

        var nameKey = Channel.KeyOf(name);
        if (await db.Channels.AnyAsync(c => c.WorkspaceId == workspaceId && c.NameKey == nameKey, ct))
            throw new ApiException(ErrorCodes.ChannelNameTaken);

        var now = time.UtcNowMs();
        var channel = new Channel
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = name,
            NameKey = nameKey,
            Visibility = visibility,
            CreatedByUserId = me,
            CreatedAtUtc = now,
            ChannelVersion = 1,
        };

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Channels.Add(channel);
        db.ChannelParticipants.Add(new ChannelParticipant { ChannelId = channel.Id, UserId = me, JoinedAtUtc = now });
        // Kūrėjo dalyvavimas taip pat gauna versiją – vėlesnis jo pašalinimas turės didesnę.
        await db.NextMembershipVersionAsync(channel.Id, me, ct);
        outbox.Enqueue(db, EventTypes.ChannelCreated, channel.Id, workspaceId,
            new ChannelCreated(channel.Id, channel.Name, channel.Visibility, [me]));

        await SaveUniqueNameAsync(db, ct);
        await tx.CommitAsync(ct);

        var access = AccessRules.ForChannel(membership.Role, channel.Visibility, false, isParticipant: true);
        return Results.Created($"/api/v1/channels/{channel.Id}", ChannelDto.From(channel, 1, access));
    }

    /// <summary>
    /// Vieši kanalai + privatūs, kuriuose dalyvauju (OWNER/ADMIN mato visus).
    /// Filtrai: visibility, archived, joined (ar esu dalyvis), q (pavadinimo dalis).
    /// </summary>
    private static async Task<IResult> List(
        Guid workspaceId, WorkspaceDbContext db, HttpContext http,
        string? visibility, bool? archived, bool? joined, string? q, int? offset, int? limit, string? sort,
        CancellationToken ct)
    {
        var me = http.RequireUserId();
        var page = PageRequest.From(offset, limit);
        var visibilityFilter = WorkspaceGuard.ParseQueryEnum<ChannelVisibility>(visibility, "visibility");
        WorkspaceGuard.ValidateQ(q);
        var membership = await db.RequireMemberAsync(workspaceId, me, ct);
        var isManager = AccessRules.CanManageChannels(membership.Role);

        var query = db.Channels.AsNoTracking().Where(c => c.WorkspaceId == workspaceId);
        // Ta pati taisyklė kaip AccessRules.ForChannel(...).CanRead, tik išreikšta SQL'u.
        if (!isManager)
            query = query.Where(c => c.Visibility == ChannelVisibility.Public || c.Participants.Any(p => p.UserId == me));
        if (visibilityFilter is { } vis)
            query = query.Where(c => c.Visibility == vis);
        if (archived is { } a)
            query = query.Where(c => c.Archived == a);
        if (joined is { } j)
            query = query.Where(c => c.Participants.Any(p => p.UserId == me) == j);
        if (q is not null)
            query = query.Where(c => EF.Functions.ILike(c.Name, WorkspaceGuard.ContainsPattern(q), "\\"));

        var rows = Sorts.Apply(query, sort, defaultSort: "name")
            .Select(c => new { Channel = c, ParticipantCount = c.Participants.Count, IsParticipant = c.Participants.Any(p => p.UserId == me) });
        var result = await rows.ToPageAsync(page, ct);

        return Results.Ok(result.Map(r => ChannelDto.From(r.Channel, r.ParticipantCount,
            AccessRules.ForChannel(membership.Role, r.Channel.Visibility, r.Channel.Archived, r.IsParticipant))));
    }

    private static async Task<IResult> Get(Guid channelId, WorkspaceDbContext db, HttpContext http, CancellationToken ct)
    {
        var me = http.RequireUserId();
        var (channel, _, access) = await db.RequireReadableChannelAsync(channelId, me, ct);
        var count = await db.ChannelParticipants.CountAsync(p => p.ChannelId == channelId, ct);
        return Results.Ok(ChannelDto.From(channel, count, access));
    }

    /// <summary>
    /// Pervadinimas ir/ar archyvavimas (tik OWNER/ADMINISTRATOR). Archyvavimas V1 negrįžtamas:
    /// archived=false → 422 UNARCHIVE_NOT_SUPPORTED; archyvuoto pervadinimas → 403 CHANNEL_ARCHIVED.
    /// </summary>
    private static async Task<IResult> Update(
        Guid channelId, UpdateChannelRequest request, WorkspaceDbContext db, OutboxWriter outbox,
        TimeProvider time, HttpContext http, CancellationToken ct)
    {
        var me = http.RequireUserId();
        if (request.Name is null && request.Archived is null)
            throw ApiException.Validation("name", FieldErrorCodes.Required, "Provide name or archived.");
        if (request.Archived == false)
            throw new ApiException(ErrorCodes.UnarchiveNotSupported);

        string? newName = null;
        if (request.Name is not null)
        {
            var v = new Validator();
            newName = v.Text("name", request.Name, min: 2, max: 50);
            v.ThrowIfInvalid();
        }

        var (channel, membership, access) = await db.RequireReadableChannelAsync(channelId, me, ct, track: true);
        if (!access.CanManage)
            throw ApiException.Forbidden();

        var changed = false;
        if (newName is not null && newName != channel.Name)
        {
            if (channel.Archived)
                throw new ApiException(ErrorCodes.ChannelArchived);
            var nameKey = Channel.KeyOf(newName);
            if (nameKey != channel.NameKey &&
                await db.Channels.AnyAsync(c => c.WorkspaceId == channel.WorkspaceId && c.NameKey == nameKey && c.Id != channel.Id, ct))
                throw new ApiException(ErrorCodes.ChannelNameTaken);
            channel.Name = newName;
            channel.NameKey = nameKey;
            changed = true;
        }

        if (request.Archived == true && !channel.Archived)
        {
            channel.Archived = true;
            channel.ArchivedAtUtc = time.UtcNowMs();
            changed = true;
        }

        if (changed)
        {
            channel.ChannelVersion++;
            outbox.Enqueue(db, EventTypes.ChannelUpdated, channel.Id, channel.WorkspaceId,
                new ChannelUpdated(channel.Id, channel.Name, channel.Archived, channel.ChannelVersion));
            await SaveUniqueNameAsync(db, ct);
        }

        var count = await db.ChannelParticipants.CountAsync(p => p.ChannelId == channelId, ct);
        var newAccess = AccessRules.ForChannel(membership.Role, channel.Visibility, channel.Archived, access.IsParticipant);
        return Results.Ok(ChannelDto.From(channel, count, newAccess));
    }

    /// <summary>Unikalus indeksas (workspace, name_key) – galutinė apsauga, jei du kūrimai lenktyniauja.</summary>
    private static async Task SaveUniqueNameAsync(WorkspaceDbContext db, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new ApiException(ErrorCodes.ChannelNameTaken);
        }
    }
}
