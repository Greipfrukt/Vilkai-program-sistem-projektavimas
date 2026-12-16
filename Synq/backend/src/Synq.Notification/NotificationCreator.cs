using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Synq.Common.Contracts;
using Synq.Common.Events;
using Synq.Common.Events.Consuming;
using Synq.Common.Events.Outbox;
using Synq.Common.Events.Payloads;
using Synq.Common.Http;
using Synq.Common.Json;
using Synq.Common.Time;
using Synq.Notification.Data;

namespace Synq.Notification;

/// <summary>Patvarus vartotojas <c>notification.events</c> (A-08). Dublius atmeta bazinė klasė.</summary>
public sealed class NotificationConsumer(
    IServiceScopeFactory scopes, RabbitMqConnection rabbit, TimeProvider time, ILogger<NotificationConsumer> logger)
    : DurableConsumer<NotificationDbContext>(scopes, rabbit, time, logger)
{
    public const string Queue = "notification.events";

    protected override string QueueName => Queue;

    protected override IReadOnlyCollection<string> EventTypes => NotificationCreator.EventTypes;

    protected override Task HandleAsync(EventEnvelope envelope, NotificationDbContext db, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<NotificationCreator>().HandleAsync(envelope, db, ct);
}

/// <summary>
/// Pranešimų kūrimas (A-08, FR-023). SaveChanges nekviečia – tai daro <see cref="DurableConsumer{TDb}"/> kartu su processed_event.
/// <list type="bullet">
/// <item><c>message.created</c> DIRECT/GROUP pokalbyje → DIRECT_MESSAGE kiekvienam dalyviui, išskyrus siuntėją;</item>
/// <item>paminėtas vartotojas → MENTION (svarbesnis už DIRECT_MESSAGE – vienam įvykiui gavėjas gauna vieną pranešimą).
/// Kanale paminėtas ne dalyvis gauna pranešimą tik jei gali kanalą skaityti (klausiama Workspace) – kitaip peržiūra atskleistų
/// privataus kanalo turinį;</item>
/// <item>unikalus (recipient, sourceEventId); kiekvienas naujas pranešimas → <c>notification.created</c> per outbox
/// (aggregateId = gavėjo id, kad Messaging žinotų, kuriam vartotojui siųsti kadrą);</item>
/// <item><c>message.deleted</c> → tos žinutės pranešimai ištrinami; <c>workspace.member-removed</c> → nario pranešimai tame workspace ištrinami;</item>
/// <item><c>conversation.created</c> → pokalbio tipas (nežinomas – klausiama Messaging); <c>user.profile-updated</c> → vardai peržiūrai.</item>
/// </list>
/// </summary>
public sealed class NotificationCreator(
    OutboxWriter outbox, IChannelAccess access, IUserDirectory directory, IConversationDirectory conversations, TimeProvider time)
{
    public const int PreviewLength = 100;

    public static readonly IReadOnlyCollection<string> EventTypes =
    [
        Common.Events.EventTypes.MessageCreated,
        Common.Events.EventTypes.MessageDeleted,
        Common.Events.EventTypes.WorkspaceMemberRemoved,
        Common.Events.EventTypes.ConversationCreated,
        Common.Events.EventTypes.UserProfileUpdated,
    ];

    public Task HandleAsync(EventEnvelope envelope, NotificationDbContext db, CancellationToken ct) => envelope.EventType switch
    {
        Common.Events.EventTypes.MessageCreated when envelope.WorkspaceId is { } ws =>
            MessageCreatedAsync(db, envelope.EventId, ws, envelope.PayloadAs<MessageCreated>(), ct),
        Common.Events.EventTypes.MessageDeleted =>
            db.Notifications.Where(n => n.MessageId == envelope.PayloadAs<MessageDeleted>().MessageId).ExecuteDeleteAsync(ct),
        Common.Events.EventTypes.WorkspaceMemberRemoved when envelope.WorkspaceId is { } ws =>
            MemberRemovedAsync(db, ws, envelope.PayloadAs<MembershipChanged>().UserId, ct),
        Common.Events.EventTypes.ConversationCreated => ConversationCreatedAsync(db, envelope.PayloadAs<ConversationCreated>(), ct),
        Common.Events.EventTypes.UserProfileUpdated => ProfileAsync(db, envelope.PayloadAs<UserProfileUpdated>(), ct),
        _ => Task.CompletedTask,
    };

    private async Task MessageCreatedAsync(NotificationDbContext db, Guid eventId, Guid workspaceId, MessageCreated message, CancellationToken ct)
    {
        if (message.Kind != MessageKind.User || message.Deleted || string.IsNullOrWhiteSpace(message.Text))
            return;

        var senderId = message.Sender.UserId;
        var participants = message.ParticipantUserIds.ToHashSet();
        var type = await ConversationTypeAsync(db, message.ConversationId, senderId, ct);
        var isDirect = type is ConversationType.Direct or ConversationType.Group;

        var recipients = new Dictionary<Guid, NotificationType>();
        if (isDirect)
        {
            foreach (var userId in participants.Where(id => id != senderId))
                recipients[userId] = NotificationType.DirectMessage;
        }

        foreach (var userId in message.MentionedUserIds.Distinct().Where(id => id != senderId))
        {
            var canRead = participants.Contains(userId)
                || (!isDirect && await access.CanReadChannelAsync(userId, workspaceId, message.ConversationId, ct));
            if (canRead)
                recipients[userId] = NotificationType.Mention;
        }

        if (recipients.Count == 0)
            return;

        var preview = await PreviewAsync(db, message, ct);
        var now = time.UtcNowMs();
        var already = await db.Notifications
            .Where(n => n.SourceEventId == eventId && recipients.Keys.Contains(n.RecipientUserId))
            .Select(n => n.RecipientUserId)
            .ToListAsync(ct);

        foreach (var (recipientId, notificationType) in recipients.Where(r => !already.Contains(r.Key)))
        {
            var record = new NotificationRecord
            {
                Id = Guid.CreateVersion7(),
                RecipientUserId = recipientId,
                Type = notificationType,
                WorkspaceId = workspaceId,
                ConversationId = message.ConversationId,
                MessageId = message.Id,
                ActorUserId = senderId,
                ActorDisplayName = message.Sender.DisplayName,
                Preview = preview,
                CreatedAtUtc = now,
                SourceEventId = eventId,
            };
            db.Notifications.Add(record);
            outbox.Enqueue(db, Common.Events.EventTypes.NotificationCreated, recipientId, workspaceId, ToModel(record));
        }
    }

    /// <summary>
    /// Tipas iš conversation.created projekcijos. Pokalbiams, sukurtiems anksčiau nei atsirado notification.events (arba kurių įvykis
    /// prarastas), paklausiama Messaging siuntėjo vardu ir tipas įsimenamas. Messaging nepasiekiamas → išimtis, DurableConsumer įvykį
    /// pakartos – kitaip DM pranešimas būtų tyliai prarastas. Messaging nerado → laikoma kanalu (be DIRECT_MESSAGE).
    /// </summary>
    private async Task<ConversationType?> ConversationTypeAsync(NotificationDbContext db, Guid conversationId, Guid senderId, CancellationToken ct)
    {
        var known = await db.Conversations.Where(c => c.Id == conversationId).Select(c => (ConversationType?)c.Type).FirstOrDefaultAsync(ct);
        if (known is not null)
            return known;
        if (await conversations.GetAsync(conversationId, senderId, ct) is not { } info)
            return null;
        db.Conversations.Add(new KnownConversation { Id = conversationId, Type = info.Type });
        return info.Type;
    }

    public static NotificationModel ToModel(NotificationRecord n) =>
        new(n.Id, n.Type, n.WorkspaceId, n.ConversationId, n.MessageId, new UserRef(n.ActorUserId, n.ActorDisplayName), n.Preview, n.Read, n.CreatedAtUtc);

    /// <summary>
    /// Paminėjimai – <c>@Vardas</c>. Projekcijoje nesančius vardus (vartotojas užsiregistravo anksčiau nei atsirado notification.events)
    /// paklausia Auth siuntėjo vardu ir įrašo su profileVersion 0; vėlesnis user.profile-updated juos atnaujins.
    /// </summary>
    private async Task<string> PreviewAsync(NotificationDbContext db, MessageCreated message, CancellationToken ct)
    {
        var ids = MentionText.UserIds(message.Text);
        var names = ids.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Users.AsNoTracking().Where(u => ids.Contains(u.UserId)).ToDictionaryAsync(u => u.UserId, u => u.DisplayName, ct);
        names.TryAdd(message.Sender.UserId, message.Sender.DisplayName);
        foreach (var id in ids.Where(id => !names.ContainsKey(id)))
        {
            if (await directory.DisplayNameAsync(id, message.Sender.UserId, ct) is not { } name)
                continue;
            names[id] = name;
            if (!db.Users.Local.Any(u => u.UserId == id))
                db.Users.Add(new KnownUser { UserId = id, DisplayName = name, ProfileVersion = 0 });
        }
        return Preview(MentionText.Render(message.Text!, names));
    }

    /// <summary>Viena eilutė, ≤ 100 Unicode simbolių; ilgesnė nukerpama su „…“.</summary>
    public static string Preview(string text)
    {
        var singleLine = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var runes = singleLine.EnumerateRunes().ToList();
        if (runes.Count <= PreviewLength)
            return singleLine;
        var builder = new StringBuilder();
        foreach (var rune in runes.Take(PreviewLength - 1))
            builder.Append(rune.ToString());
        return builder.ToString().TrimEnd() + "…";
    }

    private static Task MemberRemovedAsync(NotificationDbContext db, Guid workspaceId, Guid userId, CancellationToken ct) =>
        db.Notifications.Where(n => n.WorkspaceId == workspaceId && n.RecipientUserId == userId).ExecuteDeleteAsync(ct);

    private static async Task ConversationCreatedAsync(NotificationDbContext db, ConversationCreated created, CancellationToken ct)
    {
        if (await db.Conversations.AnyAsync(c => c.Id == created.ConversationId, ct) || db.Conversations.Local.Any(c => c.Id == created.ConversationId))
            return;
        db.Conversations.Add(new KnownConversation { Id = created.ConversationId, Type = created.Type });
    }

    private static async Task ProfileAsync(NotificationDbContext db, UserProfileUpdated profile, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.UserId == profile.UserId, ct);
        if (user is null)
            db.Users.Add(new KnownUser { UserId = profile.UserId, DisplayName = profile.DisplayName, ProfileVersion = profile.ProfileVersion });
        else if (profile.ProfileVersion > user.ProfileVersion)
        {
            user.DisplayName = profile.DisplayName;
            user.ProfileVersion = profile.ProfileVersion;
        }
    }
}

/// <summary>Ar vartotojas gali skaityti kanalą (testuose pakeičiamas netikru).</summary>
public interface IChannelAccess
{
    /// <summary>Nepavyko gauti atsakymo → išimtis: DurableConsumer įvykį pakartos (fail closed – pranešimas nekuriamas spėjant).</summary>
    Task<bool> CanReadChannelAsync(Guid userId, Guid workspaceId, Guid channelId, CancellationToken ct);
}

/// <summary><c>GET /internal/v1/access?action=channel.read</c> (Workspace). Teisių taisyklės lieka AccessRules.cs.</summary>
public sealed class WorkspaceChannelAccess(IHttpClientFactory clients) : IChannelAccess
{
    public const string ClientName = "workspace";

    private sealed record AccessDecision(bool Allowed);

    public async Task<bool> CanReadChannelAsync(Guid userId, Guid workspaceId, Guid channelId, CancellationToken ct)
    {
        using var response = await clients.CreateClient(ClientName).GetAsync(
            $"/internal/v1/access?userId={userId}&workspaceId={workspaceId}&channelId={channelId}&action=channel.read", ct);
        response.EnsureSuccessStatusCode();
        var decision = await response.Content.ReadFromJsonAsync<AccessDecision>(SynqJson.Options, ct)
            ?? throw new InvalidOperationException("Empty access decision.");
        return decision.Allowed;
    }
}
