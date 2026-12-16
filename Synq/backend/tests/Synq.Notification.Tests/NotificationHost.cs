using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Synq.Common.Contracts;
using Synq.Common.Events;
using Synq.Common.Events.Payloads;
using Synq.Common.Http;
using Synq.Common.Json;
using Synq.Notification.Data;
using Synq.TestKit;

namespace Synq.Notification.Tests;

/// <summary>Auth vardų katalogas testuose: kas ko klausė ir ką atsakyti.</summary>
public sealed class FakeUserDirectory : Synq.Common.Http.IUserDirectory
{
    public ConcurrentDictionary<Guid, string> Names { get; } = new();
    public ConcurrentBag<(Guid User, Guid AskedBy)> Calls { get; } = [];

    public Task<string?> DisplayNameAsync(Guid userId, Guid askingUserId, CancellationToken ct)
    {
        Calls.Add((userId, askingUserId));
        return Task.FromResult(Names.TryGetValue(userId, out var name) ? name : null);
    }
}

/// <summary>Kanalų skaitymo teisės testuose.</summary>
public sealed class FakeChannelAccess : IChannelAccess
{
    public ConcurrentDictionary<(Guid User, Guid Channel), bool> CanRead { get; } = new();
    public bool Unavailable { get; set; }

    public Task<bool> CanReadChannelAsync(Guid userId, Guid workspaceId, Guid channelId, CancellationToken ct) =>
        Unavailable
            ? throw new HttpRequestException("workspace down")
            : Task.FromResult(CanRead.GetValueOrDefault((userId, channelId)));
}

/// <summary>Notification servisas atmintyje prieš tikrą Postgres; įvykiai apdorojami per <see cref="NotificationCreator"/>.</summary>
public sealed class NotificationHost : IAsyncDisposable
{
    private readonly ServiceFactory<Program> _root;

    public NotificationHost(InfrastructureFixture infra)
    {
        _root = new ServiceFactory<Program>(infra);
        Factory = _root.WithWebHostBuilder(b => b.ConfigureTestServices(s => { s.AddSingleton<IChannelAccess>(Access); s.AddSingleton<Synq.Common.Http.IUserDirectory>(Directory);
            s.AddSingleton<Synq.Common.Http.IConversationDirectory>(Conversations); }));
    }

    public WebApplicationFactory<Program> Factory { get; }
    public FakeConversationDirectory Conversations { get; } = new();
    public FakeUserDirectory Directory { get; } = new();
    public FakeChannelAccess Access { get; } = new();

    public HttpClient ClientAs(Guid userId)
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        client.DefaultRequestHeaders.Add(SynqHeaders.UserId, userId.ToString());
        client.DefaultRequestHeaders.Add(SynqHeaders.SessionId, Guid.NewGuid().ToString());
        return client;
    }

    public async Task ApplyEventAsync<T>(string eventType, Guid aggregateId, Guid? workspaceId, T payload, Guid? eventId = null)
    {
        var envelope = new EventEnvelope(eventId ?? Guid.CreateVersion7(), eventType, aggregateId, workspaceId, 1, DateTime.UtcNow,
            JsonSerializer.SerializeToElement(payload, SynqJson.Options));
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync();
        await scope.ServiceProvider.GetRequiredService<NotificationCreator>().HandleAsync(envelope, db, CancellationToken.None);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    public async Task<T> WithDbAsync<T>(Func<NotificationDbContext, Task<T>> action)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<NotificationDbContext>());
    }

    public async Task<Guid> UserAsync(string name)
    {
        var id = Guid.NewGuid();
        await ApplyEventAsync(EventTypes.UserProfileUpdated, id, null, new UserProfileUpdated(id, name, 0, $"{id:N}@example.com", 1));
        return id;
    }

    public async Task<Guid> ConversationAsync(Guid workspaceId, ConversationType type, params Guid[] participants)
    {
        var id = Guid.CreateVersion7();
        await ApplyEventAsync(EventTypes.ConversationCreated, id, workspaceId, new ConversationCreated(id, type, participants));
        return id;
    }

    private long _seq;

    /// <summary>message.created; grąžina (messageId, eventId).</summary>
    public async Task<(Guid MessageId, Guid EventId)> MessageAsync(
        Guid workspaceId, Guid conversationId, Guid senderId, string senderName, string text,
        IReadOnlyList<Guid> participants, IReadOnlyList<Guid>? mentions = null, Guid? eventId = null, Guid? messageId = null,
        MessageKind kind = MessageKind.User)
    {
        var id = messageId ?? Guid.CreateVersion7();
        var evt = eventId ?? Guid.CreateVersion7();
        await ApplyEventAsync(EventTypes.MessageCreated, conversationId, workspaceId, new MessageCreated
        {
            Id = id,
            ConversationId = conversationId,
            Seq = Interlocked.Increment(ref _seq),
            Kind = kind,
            Sender = new UserRef(senderId, senderName),
            Text = text,
            MentionedUserIds = mentions ?? [],
            CreatedAtUtc = DateTime.UtcNow,
            ParticipantUserIds = participants,
        }, evt);
        return (id, evt);
    }

    public async ValueTask DisposeAsync()
    {
        await Factory.DisposeAsync();
        await _root.DisposeAsync();
    }
}
