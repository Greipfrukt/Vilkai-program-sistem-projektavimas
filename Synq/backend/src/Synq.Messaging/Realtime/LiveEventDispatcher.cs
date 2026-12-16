using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Synq.Common.Contracts;
using Synq.Common.Events;
using Synq.Common.Events.Payloads;
using Synq.Common.Json;
using Synq.Messaging.Data;
using Synq.Messaging.Domain;

namespace Synq.Messaging.Realtime;

/// <summary>
/// Įvykis iš gyvos eilės → kadrai ŠIOS instancijos prisijungimams (R-05). Siunčiama tik autorizuotiems prisijungimams:
/// tiems, kurie pasirinko įvykio workspace ir prenumeruoja pokalbį (prenumeratos – tik pokalbiai, kurių dalyvis esu).
/// Push'ai „best effort“ – praradus kadrą klientas pasiveja per REST (seq tarpas).
/// <para>Dublius (at-least-once) atmeta pagal eventId paskutinių <see cref="DedupCapacity"/> įvykių lange.</para>
/// </summary>
public sealed class LiveEventDispatcher(
    ConnectionRegistry registry, RevocationHandler revocation, IServiceScopeFactory scopes, ILogger<LiveEventDispatcher> logger)
{
    public const int DedupCapacity = 10_000;

    public static readonly IReadOnlyCollection<string> DurableEventTypes =
    [
        EventTypes.MessageCreated, EventTypes.MessageUpdated, EventTypes.MessageDeleted, EventTypes.ReactionChanged,
        EventTypes.ReadCursorUpdated, EventTypes.ConversationCreated, EventTypes.ChannelUpdated,
        EventTypes.WorkspaceMemberRemoved, EventTypes.ChannelParticipantRemoved, EventTypes.NotificationCreated,
    ];

    public static readonly IReadOnlyCollection<string> TransientEventTypes = [EventTypes.PresenceChanged];

    private readonly Lock _dedupLock = new();
    private readonly HashSet<Guid> _seen = [];
    private readonly Queue<Guid> _seenOrder = new();

    public async Task DispatchAsync(EventEnvelope envelope)
    {
        if (!MarkSeen(envelope.EventId))
            return;

        try
        {
            await (envelope.EventType switch
            {
                EventTypes.MessageCreated => MessageCreatedAsync(envelope),
                EventTypes.MessageUpdated => MessageUpdatedAsync(envelope.WorkspaceId, envelope.PayloadAs<MessageUpdated>()),
                EventTypes.MessageDeleted => MessageDeletedAsync(envelope.WorkspaceId, envelope.PayloadAs<MessageDeleted>()),
                EventTypes.ReactionChanged => ReactionChangedAsync(envelope.WorkspaceId, envelope.PayloadAs<ReactionChanged>()),
                EventTypes.ReadCursorUpdated => ReadCursorUpdatedAsync(envelope.WorkspaceId, envelope.PayloadAs<ReadCursorUpdated>()),
                EventTypes.ConversationCreated => ConversationCreatedAsync(envelope.WorkspaceId, envelope.PayloadAs<ConversationCreated>()),
                EventTypes.ChannelUpdated => ChannelUpdatedAsync(envelope.WorkspaceId, envelope.PayloadAs<ChannelUpdated>()),
                EventTypes.PresenceChanged => PresenceChangedAsync(envelope.PayloadAs<PresenceChanged>()),
                EventTypes.NotificationCreated => NotificationCreatedAsync(envelope),
                EventTypes.WorkspaceMemberRemoved when envelope.WorkspaceId is { } workspaceId =>
                    revocation.WorkspaceMemberRemovedAsync(workspaceId, envelope.PayloadAs<MembershipChanged>()),
                EventTypes.ChannelParticipantRemoved => revocation.ChannelParticipantRemovedAsync(envelope.PayloadAs<ChannelParticipantChanged>()),
                _ => Task.CompletedTask,
            });
        }
        catch (Exception ex)
        {
            // Gyvas push'as – ne kritinis: klientai pasiveja per REST.
            logger.LogWarning(ex, "Live dispatch of {EventType} {EventId} failed", envelope.EventType, envelope.EventId);
        }
    }

    private Task MessageUpdatedAsync(Guid? workspaceId, MessageUpdated updated) =>
        PushMessagePerViewerAsync(workspaceId, updated.ConversationId, updated.MessageId, FrameTypes.MessageUpdated);

    private Task MessageDeletedAsync(Guid? workspaceId, MessageDeleted deleted) =>
        BroadcastAsync(registry.SubscribedTo(deleted.ConversationId, workspaceId), FrameTypes.MessageDeleted,
            new WsMessageDeleted(deleted.ConversationId, deleted.MessageId, deleted.Seq, deleted.DeletedBy));

    private Task ChannelUpdatedAsync(Guid? workspaceId, ChannelUpdated channel) =>
        BroadcastAsync(registry.SubscribedTo(channel.ChannelId, workspaceId), FrameTypes.ChannelUpdated,
            new WsChannelUpdated(channel.ChannelId, channel.Name, channel.Archived));

    private Task PresenceChangedAsync(PresenceChanged presence) =>
        BroadcastAsync(registry.InWorkspaces(presence.WorkspaceIds), FrameTypes.PresenceChanged,
            new PresenceDto(presence.UserId, presence.Status, presence.LastSeenAtUtc));

    /// <summary>
    /// A-08: pranešimas tik gavėjo prisijungimams, pasirinkusiems pranešimo workspace.
    /// Gavėjas – vokų <c>aggregateId</c> (Notification servisas jį taip nustato; Notification payload'e gavėjo lauko nėra).
    /// </summary>
    private Task NotificationCreatedAsync(EventEnvelope envelope) =>
        BroadcastAsync(registry.OfUser(envelope.AggregateId).Where(c => c.WorkspaceId is not null && c.WorkspaceId == envelope.WorkspaceId),
            FrameTypes.NotificationCreated, envelope.Payload);

    private bool MarkSeen(Guid eventId)
    {
        lock (_dedupLock)
        {
            if (!_seen.Add(eventId))
                return false;
            _seenOrder.Enqueue(eventId);
            if (_seenOrder.Count > DedupCapacity)
                _seen.Remove(_seenOrder.Dequeue());
            return true;
        }
    }

    private Task MessageCreatedAsync(EventEnvelope envelope)
    {
        var payload = envelope.PayloadAs<MessageCreated>();
        // Kadre – yaml Message (be participantUserIds); naujos žinutės reakcijų dar nėra, todėl visiems vienoda.
        var message = JsonSerializer.SerializeToElement<MessageModel>(payload, SynqJson.Options);
        return BroadcastAsync(registry.SubscribedTo(payload.ConversationId, envelope.WorkspaceId), FrameTypes.MessageCreated, message);
    }

    /// <summary>Žinutė iš DB kiekvienam gavėjui atskirai (reactedByMe priklauso nuo žiūrovo).</summary>
    private async Task PushMessagePerViewerAsync(Guid? workspaceId, Guid conversationId, Guid messageId, string frameType)
    {
        var targets = registry.SubscribedTo(conversationId, workspaceId).ToList();
        if (targets.Count == 0)
            return;

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MessagingDbContext>();
        var reader = scope.ServiceProvider.GetRequiredService<MessageReader>();
        var message = await db.Messages.AsNoTracking().FirstOrDefaultAsync(m => m.Id == messageId);
        if (message is null)
            return;

        foreach (var group in targets.GroupBy(c => c.UserId))
        {
            var model = await reader.ToModelAsync(message, group.Key, CancellationToken.None);
            await BroadcastAsync(group, frameType, model);
        }
    }

    private async Task ReactionChangedAsync(Guid? workspaceId, ReactionChanged payload)
    {
        var targets = registry.SubscribedTo(payload.ConversationId, workspaceId).ToList();
        if (targets.Count == 0)
            return;

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MessagingDbContext>();
        var reader = scope.ServiceProvider.GetRequiredService<MessageReader>();
        var message = await db.Messages.AsNoTracking().FirstOrDefaultAsync(m => m.Id == payload.MessageId);
        if (message is null)
            return;

        foreach (var group in targets.GroupBy(c => c.UserId))
        {
            var model = await reader.ToModelAsync(message, group.Key, CancellationToken.None);
            await BroadcastAsync(group, FrameTypes.ReactionChanged,
                new WsReactionChanged(payload.ConversationId, payload.MessageId, model.Reactions));
        }
    }

    /// <summary>Mano kitoms sesijoms – kad neperskaitytų skaičius sutaptų visuose įrenginiuose.</summary>
    private async Task ReadCursorUpdatedAsync(Guid? workspaceId, ReadCursorUpdated payload)
    {
        var targets = registry.OfUser(payload.UserId).Where(c => workspaceId is null || c.WorkspaceId == workspaceId).ToList();
        if (targets.Count == 0)
            return;

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MessagingDbContext>();
        var latestSeq = await db.Conversations.Where(c => c.Id == payload.ConversationId).Select(c => c.LastSeq).FirstOrDefaultAsync();
        var lastRead = await db.Participants
            .Where(p => p.ConversationId == payload.ConversationId && p.UserId == payload.UserId)
            .Select(p => (long?)p.LastReadSeq).FirstOrDefaultAsync() ?? payload.LastReadSeq;
        var counts = await Unread.CountAsync(db, payload.UserId, new Dictionary<Guid, long> { [payload.ConversationId] = lastRead }, CancellationToken.None);

        await BroadcastAsync(targets, FrameTypes.ReadCursorUpdated,
            new ReadStateDto(payload.ConversationId, lastRead, latestSeq, counts[payload.ConversationId].UnreadCount));
    }

    /// <summary>Naujas DM/grupė arba prisijungimas prie kanalo: prenumeruojama ir siunčiamas pokalbis (su to vartotojo neperskaitytais).</summary>
    private async Task ConversationCreatedAsync(Guid? workspaceId, ConversationCreated payload)
    {
        var targets = payload.ParticipantUserIds
            .SelectMany(registry.OfUser)
            .Where(c => c.WorkspaceId is not null && c.WorkspaceId == workspaceId)
            .ToList();
        if (targets.Count == 0)
            return;

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MessagingDbContext>();
        var views = scope.ServiceProvider.GetRequiredService<ConversationViews>();
        var conversation = await db.Conversations.AsNoTracking().FirstOrDefaultAsync(c => c.Id == payload.ConversationId);
        if (conversation is null)
            return;

        foreach (var group in targets.GroupBy(c => c.UserId))
        {
            // Dalyvio eilutė galėjo būti jau pašalinta (vėlesnis participant-removed) – tada neprenumeruojame.
            var stillParticipant = await db.Participants.AnyAsync(p => p.ConversationId == conversation.Id && p.UserId == group.Key && !p.ViaRole);
            if (!stillParticipant)
                continue;
            var dto = await views.ToDtoAsync(conversation, group.Key, CancellationToken.None);
            foreach (var connection in group)
            {
                connection.Subscribe(conversation.Id);
                await connection.SendAsync(FrameTypes.ConversationCreated, dto);
            }
        }
    }

    private static async Task BroadcastAsync<T>(IEnumerable<WsConnection> connections, string type, T payload)
    {
        var element = payload is JsonElement e ? e : JsonSerializer.SerializeToElement(payload, SynqJson.Options);
        await Task.WhenAll(connections.Select(c => c.SendAsync(type, element)));
    }
}
