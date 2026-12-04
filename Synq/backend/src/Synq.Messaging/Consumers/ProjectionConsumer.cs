using Microsoft.EntityFrameworkCore;
using Synq.Common.Contracts;
using Synq.Common.Events;
using Synq.Common.Events.Consuming;
using Synq.Common.Events.Outbox;
using Synq.Common.Events.Payloads;
using Synq.Messaging.Data;
using Synq.Messaging.Data.Entities;

namespace Synq.Messaging.Consumers;

/// <summary>
/// Patvarus vartotojas <c>messaging.events</c> (abi instancijos konkuruoja). Palaiko projekcijas iš kitų servisų įvykių:
/// <list type="bullet">
/// <item><c>user.profile-updated</c> → vartotojų vardai (tik didesnis profileVersion);</item>
/// <item><c>workspace.member-*</c>, <c>workspace.role-changed</c> → narystės (tik didesnis membershipVersion);
/// pašalinus narį ištrinamos visos jo dalyvio eilutės to workspace pokalbiuose;</item>
/// <item><c>channel.created</c> → CHANNEL pokalbis (id = channelId) su dalyviais;</item>
/// <item><c>channel.updated</c> → pavadinimas / archyvavimas (tik didesnis channelVersion);</item>
/// <item><c>channel.participant-*</c> → pokalbio dalyviai (tik didesnis membershipVersion).</item>
/// </list>
/// Dublis apdorojamas vieną kartą (processed_event toje pačioje transakcijoje – bazinė klasė).
/// Versijų stulpeliai yra concurrency token: jei kita instancija tarp nuskaitymo ir įrašymo pritaikė naujesnį
/// įvykį, SaveChanges meta DbUpdateConcurrencyException, DurableConsumer įvykį pakartoja ir jis atmetamas kaip senas.
/// </summary>
public sealed class ProjectionConsumer(
    IServiceScopeFactory scopes, RabbitMqConnection rabbit, TimeProvider time, ILogger<ProjectionConsumer> logger)
    : DurableConsumer<MessagingDbContext>(scopes, rabbit, time, logger)
{
    public const string Queue = "messaging.events";

    protected override string QueueName => Queue;

    protected override IReadOnlyCollection<string> EventTypes =>
    [
        Common.Events.EventTypes.UserProfileUpdated,
        Common.Events.EventTypes.WorkspaceMemberAdded,
        Common.Events.EventTypes.WorkspaceMemberRemoved,
        Common.Events.EventTypes.WorkspaceRoleChanged,
        Common.Events.EventTypes.ChannelCreated,
        Common.Events.EventTypes.ChannelUpdated,
        Common.Events.EventTypes.ChannelParticipantAdded,
        Common.Events.EventTypes.ChannelParticipantRemoved,
    ];

    protected override Task HandleAsync(EventEnvelope envelope, MessagingDbContext db, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<ProjectionHandler>().HandleAsync(envelope, db, ct);
}

/// <summary>
/// Projekcijų logika atskirai nuo RabbitMQ – testuose kviečiama tiesiogiai su tikru Postgres.
/// SaveChanges nekviečia (tai daro <see cref="DurableConsumer{TDb}"/> kartu su processed_event).
/// </summary>
public sealed class ProjectionHandler(OutboxWriter outbox, ILogger<ProjectionHandler> logger)
{
    public Task HandleAsync(EventEnvelope envelope, MessagingDbContext db, CancellationToken ct) => envelope.EventType switch
    {
        EventTypes.UserProfileUpdated => ApplyProfileAsync(db, envelope.PayloadAs<UserProfileUpdated>(), ct),
        EventTypes.WorkspaceMemberAdded or EventTypes.WorkspaceRoleChanged =>
            ApplyMembershipAsync(db, RequireWorkspace(envelope), envelope.PayloadAs<MembershipChanged>(), active: true, ct),
        EventTypes.WorkspaceMemberRemoved =>
            ApplyMembershipAsync(db, RequireWorkspace(envelope), envelope.PayloadAs<MembershipChanged>(), active: false, ct),
        EventTypes.ChannelCreated =>
            ApplyChannelCreatedAsync(db, RequireWorkspace(envelope), envelope.PayloadAs<ChannelCreated>(), envelope.OccurredAtUtc, ct),
        EventTypes.ChannelUpdated => ApplyChannelUpdatedAsync(db, envelope.PayloadAs<ChannelUpdated>(), ct),
        EventTypes.ChannelParticipantAdded =>
            ApplyParticipantAsync(db, envelope.PayloadAs<ChannelParticipantChanged>(), added: true, envelope.OccurredAtUtc, ct),
        EventTypes.ChannelParticipantRemoved =>
            ApplyParticipantAsync(db, envelope.PayloadAs<ChannelParticipantChanged>(), added: false, envelope.OccurredAtUtc, ct),
        _ => Task.CompletedTask,
    };

    /// <summary>
    /// Kanalo įvykis atėjo anksčiau už channel.created (kitą instanciją ar pakartojimą). Neignoruojame - klaida,
    /// kad DurableConsumer įvykį pakartotų po 1, 2, 4, 8, 16 s, kai kanalas jau bus sukurtas.
    /// </summary>
    private static InvalidOperationException ChannelNotProjectedYet(string eventType, Guid channelId) =>
        new($"{eventType} for channel {channelId} arrived before channel.created; will retry.");

    private static Guid RequireWorkspace(EventEnvelope envelope) =>
        envelope.WorkspaceId ?? throw new InvalidOperationException($"{envelope.EventType} {envelope.EventId} has no workspaceId.");

    private static async Task ApplyProfileAsync(MessagingDbContext db, UserProfileUpdated payload, CancellationToken ct)
    {
        var user = await db.Users.FindAsync([payload.UserId], ct);
        if (user is null)
            db.Users.Add(new UserProjection { UserId = payload.UserId, DisplayName = payload.DisplayName, ProfileVersion = payload.ProfileVersion });
        else if (payload.ProfileVersion > user.ProfileVersion)
        {
            user.DisplayName = payload.DisplayName;
            user.ProfileVersion = payload.ProfileVersion;
        }
    }

    private async Task ApplyMembershipAsync(
        MessagingDbContext db, Guid workspaceId, MembershipChanged payload, bool active, CancellationToken ct)
    {
        var member = await db.WorkspaceMembers.FindAsync([workspaceId, payload.UserId], ct);
        if (member is not null && payload.MembershipVersion <= member.MembershipVersion)
        {
            logger.LogInformation("Stale membership event for {UserId} ignored (v{Version})", payload.UserId, payload.MembershipVersion);
            return;
        }

        if (member is null)
        {
            member = new WorkspaceMemberProjection { WorkspaceId = workspaceId, UserId = payload.UserId };
            db.WorkspaceMembers.Add(member);
        }

        var roleChanged = member.Role != payload.Role;
        member.Active = active;
        member.Role = active ? payload.Role : null;
        member.MembershipVersion = payload.MembershipVersion;

        if (!active)
        {
            // Pirma įrašome narystės eilutę (ji užrakinama iki commit), tik tada triname dalyvius. Lygiagretus
            // channel.participant-added tą pačią eilutę "paliečia", todėl arba palaukia ir gauna konfliktą, arba
            // spėja anksčiau ir jo pridėtą dalyvį šis trynimas jau mato.
            await db.SaveChangesAsync(ct);

            // Pašalintas narys nebeturi prieigos prie jokio šio workspace pokalbio.
            await db.Participants
                .Where(p => p.UserId == payload.UserId && p.Conversation.WorkspaceId == workspaceId)
                .ExecuteDeleteAsync(ct);
        }
        else if (roleChanged)
        {
            // Skaitymo per rolę eilutės kuriamos iš naujo, kai vartotojas vėl skaito (jei vis dar leidžiama).
            await db.Participants
                .Where(p => p.UserId == payload.UserId && p.ViaRole && p.Conversation.WorkspaceId == workspaceId)
                .ExecuteDeleteAsync(ct);
        }
    }

    private async Task ApplyChannelCreatedAsync(
        MessagingDbContext db, Guid workspaceId, ChannelCreated payload, DateTime occurredAtUtc, CancellationToken ct)
    {
        if (await db.Conversations.AnyAsync(c => c.Id == payload.ChannelId, ct))
        {
            logger.LogInformation("Channel conversation {ChannelId} already exists", payload.ChannelId);
            return;
        }

        // Jei dalyvio įvykis kažkaip buvo pritaikytas anksčiau, jo versija svarbesnė už pradinį sąrašą
        // (pvz. kūrėjas jau pašalintas) - tokių vartotojų iš sąrašo neatkuriame.
        var alreadyVersioned = await db.ChannelMembershipVersions
            .Where(v => v.ChannelId == payload.ChannelId)
            .Select(v => v.UserId)
            .ToListAsync(ct);
        var participants = payload.ParticipantUserIds.Distinct().Except(alreadyVersioned).ToList();
        db.Conversations.Add(new Conversation
        {
            Id = payload.ChannelId,
            WorkspaceId = workspaceId,
            Type = ConversationType.Channel,
            Name = payload.Name,
            ChannelVisibility = payload.Visibility,
            ChannelVersion = 1,
            CreatedAtUtc = occurredAtUtc,
            CreatedByUserId = participants.FirstOrDefault(),
            Participants = participants
                .Select(id => new ConversationParticipant { UserId = id, JoinedAtUtc = occurredAtUtc })
                .ToList(),
        });
        // conversation.created → gyvas push dalyviams (R-05) ir Search.
        outbox.Enqueue(db, EventTypes.ConversationCreated, payload.ChannelId, workspaceId,
            new ConversationCreated(payload.ChannelId, ConversationType.Channel, participants));
    }

    private async Task ApplyChannelUpdatedAsync(MessagingDbContext db, ChannelUpdated payload, CancellationToken ct)
    {
        var conversation = await db.Conversations.FindAsync([payload.ChannelId], ct)
            ?? throw ChannelNotProjectedYet(EventTypes.ChannelUpdated, payload.ChannelId);
        if (payload.ChannelVersion <= conversation.ChannelVersion)
            return;

        conversation.Name = payload.Name;
        conversation.Archived = payload.Archived;
        conversation.ChannelVersion = payload.ChannelVersion;
    }

    private async Task ApplyParticipantAsync(
        MessagingDbContext db, ChannelParticipantChanged payload, bool added, DateTime occurredAtUtc, CancellationToken ct)
    {
        var workspaceId = await db.Conversations.Where(c => c.Id == payload.ChannelId).Select(c => (Guid?)c.WorkspaceId).SingleOrDefaultAsync(ct)
            ?? throw ChannelNotProjectedYet(added ? EventTypes.ChannelParticipantAdded : EventTypes.ChannelParticipantRemoved, payload.ChannelId);

        var version = await db.ChannelMembershipVersions.FindAsync([payload.ChannelId, payload.UserId], ct);
        if (version is not null && payload.MembershipVersion <= version.Version)
            return;

        if (version is null)
            db.ChannelMembershipVersions.Add(new ChannelMembershipVersion
            {
                ChannelId = payload.ChannelId, UserId = payload.UserId, Version = payload.MembershipVersion,
            });
        else
            version.Version = payload.MembershipVersion;

        var participant = await db.Participants.FindAsync([payload.ChannelId, payload.UserId], ct);
        if (!added)
        {
            if (participant is not null)
                db.Participants.Remove(participant);
            return;
        }

        if (participant is { ViaRole: false })
            return;

        var member = await db.WorkspaceMembers.FindAsync([workspaceId, payload.UserId], ct);
        if (member is { Active: false })
        {
            // Pavėlavęs kanalo įvykis po workspace.member-removed negali grąžinti prieigos.
            logger.LogInformation("channel.participant-added for removed member {UserId} ignored", payload.UserId);
            return;
        }
        if (member is not null)
        {
            // "Paliečiame" narystės eilutę: UPDATE su concurrency token užrakina ją ir patikrina, kad lygiagrečiai
            // nebuvo pritaikytas pašalinimas (jei buvo - konfliktas ir pakartojimas).
            db.Entry(member).Property(m => m.MembershipVersion).IsModified = true;
        }

        if (participant is not null)
            participant.ViaRole = false;
        else
            db.Participants.Add(new ConversationParticipant
            {
                ConversationId = payload.ChannelId, UserId = payload.UserId, JoinedAtUtc = occurredAtUtc,
            });

        // Prisijungusiam vartotojui kanalas „atsiranda“ – conversation.created tik jam (WS push, R-05).
        outbox.Enqueue(db, EventTypes.ConversationCreated, payload.ChannelId, workspaceId,
            new ConversationCreated(payload.ChannelId, ConversationType.Channel, [payload.UserId]));
    }
}
