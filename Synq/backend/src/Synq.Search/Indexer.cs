using Microsoft.EntityFrameworkCore;
using Synq.Common.Contracts;
using Synq.Common.Events;
using Synq.Common.Events.Consuming;
using Synq.Common.Events.Payloads;
using Synq.Common.Http;
using Synq.Search.Data;

namespace Synq.Search;

/// <summary>
/// Patvarus vartotojas <c>search.events</c> (A-07). Dublius atmeta bazinė klasė (processed_event toje pačioje transakcijoje).
/// </summary>
public sealed class SearchConsumer(
    IServiceScopeFactory scopes, RabbitMqConnection rabbit, TimeProvider time, ILogger<SearchConsumer> logger)
    : DurableConsumer<SearchDbContext>(scopes, rabbit, time, logger)
{
    public const string Queue = "search.events";

    protected override string QueueName => Queue;

    protected override IReadOnlyCollection<string> EventTypes => Indexer.EventTypes;

    protected override Task HandleAsync(EventEnvelope envelope, SearchDbContext db, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<Indexer>().HandleAsync(envelope, db, ct);
}

/// <summary>
/// Indekso logika atskirai nuo RabbitMQ – testuose kviečiama tiesiogiai su tikru Postgres. SaveChanges nekviečia.
/// <list type="bullet">
/// <item><c>message.created</c> → USER žinutė į indeksą (SYSTEM ir be teksto – ne);</item>
/// <item><c>message.updated</c> → naujas tekstas, tik jei editVersion didesnis;</item>
/// <item><c>message.deleted</c> → pašalinama iš indekso;</item>
/// <item><c>channel.created</c> / <c>channel.updated</c> / <c>conversation.created</c> → pokalbio tipas, vardas, DIRECT/GROUP dalyviai;</item>
/// <item><c>user.profile-updated</c> → vardai (tik didesnis profileVersion). Projekcijoje nesančius vardus (vartotojas užsiregistravo
/// anksčiau nei atsirado search.events) paklausia Auth per <see cref="IUserDirectory"/> ir įrašo su profileVersion 0.</item>
/// <item>žinutė pokalbyje, kurio projekcijoje nėra → pokalbis paklausiamas Messaging siuntėjo vardu (<see cref="ConversationLookup"/>).</item>
/// </list>
/// </summary>
public sealed class Indexer(IUserDirectory directory, ConversationLookup conversations)
{
    public static readonly IReadOnlyCollection<string> EventTypes =
    [
        Common.Events.EventTypes.MessageCreated,
        Common.Events.EventTypes.MessageUpdated,
        Common.Events.EventTypes.MessageDeleted,
        Common.Events.EventTypes.ConversationCreated,
        Common.Events.EventTypes.ChannelCreated,
        Common.Events.EventTypes.ChannelUpdated,
        Common.Events.EventTypes.UserProfileUpdated,
    ];

    public Task HandleAsync(EventEnvelope envelope, SearchDbContext db, CancellationToken ct) => envelope.EventType switch
    {
        Common.Events.EventTypes.MessageCreated when envelope.WorkspaceId is { } ws => MessageCreatedAsync(db, ws, envelope.PayloadAs<MessageCreated>(), ct),
        Common.Events.EventTypes.MessageUpdated => MessageUpdatedAsync(db, envelope.PayloadAs<MessageUpdated>(), ct),
        Common.Events.EventTypes.MessageDeleted => MessageDeletedAsync(db, envelope.PayloadAs<MessageDeleted>(), ct),
        Common.Events.EventTypes.ConversationCreated when envelope.WorkspaceId is { } ws => ConversationCreatedAsync(db, ws, envelope.PayloadAs<ConversationCreated>(), ct),
        Common.Events.EventTypes.ChannelCreated when envelope.WorkspaceId is { } ws => ChannelCreatedAsync(db, ws, envelope.PayloadAs<ChannelCreated>(), ct),
        Common.Events.EventTypes.ChannelUpdated when envelope.WorkspaceId is { } ws => ChannelUpdatedAsync(db, ws, envelope.PayloadAs<ChannelUpdated>(), ct),
        Common.Events.EventTypes.UserProfileUpdated => ProfileAsync(db, envelope.PayloadAs<UserProfileUpdated>(), ct),
        _ => Task.CompletedTask,
    };

    private async Task MessageCreatedAsync(SearchDbContext db, Guid workspaceId, MessageCreated message, CancellationToken ct)
    {
        if (message.Kind != MessageKind.User || message.Deleted || string.IsNullOrWhiteSpace(message.Text))
            return;
        if (await db.Messages.AnyAsync(m => m.Id == message.Id, ct))
            return;
        await RememberAsync(db, message.Sender.UserId, message.Sender.DisplayName, ct);
        if (!db.Conversations.Local.Any(c => c.Id == message.ConversationId)
            && !await db.Conversations.AnyAsync(c => c.Id == message.ConversationId, ct))
            await conversations.LearnAsync(db, message.ConversationId, message.Sender.UserId, ct);

        db.Messages.Add(new IndexedMessage
        {
            Id = message.Id,
            WorkspaceId = workspaceId,
            ConversationId = message.ConversationId,
            Seq = message.Seq,
            SenderId = message.Sender.UserId,
            SenderName = message.Sender.DisplayName,
            Text = await RenderAsync(db, message.Text, message.Sender.UserId, ct),
            EditVersion = message.EditVersion,
            CreatedAtUtc = message.CreatedAtUtc,
        });
    }

    private async Task MessageUpdatedAsync(SearchDbContext db, MessageUpdated updated, CancellationToken ct)
    {
        var message = await db.Messages.FirstOrDefaultAsync(m => m.Id == updated.MessageId, ct);
        if (message is null || updated.EditVersion <= message.EditVersion)
            return;
        message.Text = await RenderAsync(db, updated.Text, message.SenderId, ct);
        message.EditVersion = updated.EditVersion;
    }

    private static Task MessageDeletedAsync(SearchDbContext db, MessageDeleted deleted, CancellationToken ct) =>
        db.Messages.Where(m => m.Id == deleted.MessageId).ExecuteDeleteAsync(ct);

    private async Task ConversationCreatedAsync(SearchDbContext db, Guid workspaceId, ConversationCreated created, CancellationToken ct)
    {
        var conversation = await FindOrAddAsync(db, created.ConversationId, workspaceId, created.Type, ct);
        conversation.Type = created.Type;
        if (created.Type == ConversationType.Channel)
            return;

        // conversation.created gali ateiti dar kartą su naujais GROUP dalyviais – pridedame tik trūkstamus.
        var known = await db.Participants.Where(p => p.ConversationId == created.ConversationId).Select(p => p.UserId).ToListAsync(ct);
        foreach (var userId in created.ParticipantUserIds.Distinct().Except(known))
            db.Participants.Add(new SearchParticipant { ConversationId = created.ConversationId, UserId = userId });
        // Dalyviai dalijasi workspace, todėl bet kuris iš jų gali paklausti kitų vardų.
        if (created.ParticipantUserIds.Count > 0)
            await NamesAsync(db, created.ParticipantUserIds.Distinct().ToList(), created.ParticipantUserIds[0], ct);
    }

    private static async Task ChannelCreatedAsync(SearchDbContext db, Guid workspaceId, ChannelCreated created, CancellationToken ct)
    {
        var conversation = await FindOrAddAsync(db, created.ChannelId, workspaceId, ConversationType.Channel, ct);
        if (conversation.ChannelVersion == 0)
            conversation.Name = created.Name;
    }

    private static async Task ChannelUpdatedAsync(SearchDbContext db, Guid workspaceId, ChannelUpdated updated, CancellationToken ct)
    {
        var conversation = await FindOrAddAsync(db, updated.ChannelId, workspaceId, ConversationType.Channel, ct);
        if (updated.ChannelVersion <= conversation.ChannelVersion)
            return;
        conversation.Name = updated.Name;
        conversation.ChannelVersion = updated.ChannelVersion;
    }

    private static async Task ProfileAsync(SearchDbContext db, UserProfileUpdated profile, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.UserId == profile.UserId, ct);
        if (user is null)
        {
            db.Users.Add(new SearchUser { UserId = profile.UserId, DisplayName = profile.DisplayName, ProfileVersion = profile.ProfileVersion });
            return;
        }
        if (profile.ProfileVersion <= user.ProfileVersion)
            return;
        user.DisplayName = profile.DisplayName;
        user.ProfileVersion = profile.ProfileVersion;
    }

    private static async Task<SearchConversation> FindOrAddAsync(
        SearchDbContext db, Guid id, Guid workspaceId, ConversationType type, CancellationToken ct)
    {
        var conversation = db.Conversations.Local.FirstOrDefault(c => c.Id == id)
            ?? await db.Conversations.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (conversation is not null)
            return conversation;
        conversation = new SearchConversation { Id = id, WorkspaceId = workspaceId, Type = type };
        db.Conversations.Add(conversation);
        return conversation;
    }

    private async Task<string> RenderAsync(SearchDbContext db, string text, Guid senderId, CancellationToken ct)
    {
        var ids = MentionText.UserIds(text);
        return ids.Count == 0 ? text : MentionText.Render(text, await NamesAsync(db, ids, senderId, ct));
    }

    /// <summary>Vardai iš projekcijos; trūkstami – iš Auth (<paramref name="askingUserId"/> vardu) ir įrašomi su profileVersion 0.</summary>
    private async Task<Dictionary<Guid, string>> NamesAsync(SearchDbContext db, IReadOnlyList<Guid> ids, Guid askingUserId, CancellationToken ct)
    {
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.UserId)).ToDictionaryAsync(u => u.UserId, u => u.DisplayName, ct);
        foreach (var local in db.Users.Local.Where(u => ids.Contains(u.UserId)))
            names[local.UserId] = local.DisplayName;
        foreach (var id in ids.Where(id => !names.ContainsKey(id)))
        {
            if (await directory.DisplayNameAsync(id, askingUserId, ct) is not { } name)
                continue;
            names[id] = name;
            db.Users.Add(new SearchUser { UserId = id, DisplayName = name, ProfileVersion = 0 });
        }
        return names;
    }

    /// <summary>Siuntėjo vardas iš paties įvykio, jei projekcijoje jo dar nėra.</summary>
    /// <remarks>Pirmiausia Auth (vardų šaltinis): Messaging projekcija pati gali vardo nežinoti ir atsiųsti „Unknown user“.</remarks>
    private async Task RememberAsync(SearchDbContext db, Guid userId, string displayName, CancellationToken ct)
    {
        var names = await NamesAsync(db, [userId], userId, ct);
        if (!names.ContainsKey(userId))
            db.Users.Add(new SearchUser { UserId = userId, DisplayName = displayName, ProfileVersion = 0 });
    }
}
