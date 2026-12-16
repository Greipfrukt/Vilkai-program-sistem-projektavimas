using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Synq.Common.Contracts;
using Synq.Common.Errors;
using Synq.Common.Events;
using Synq.Common.Events.Payloads;
using Synq.Common.Json;
using Synq.Search.Data;
using Synq.TestKit;

namespace Synq.Search.Tests;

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

/// <summary>Teisės testuose: kuriuos pokalbius kiekvienas narys gali skaityti.</summary>
public sealed class FakeAccessFilter : IAccessFilter
{
    public ConcurrentDictionary<(Guid Workspace, Guid User), HashSet<Guid>> Readable { get; } = new();
    public bool Unavailable { get; set; }

    public Task<IReadOnlySet<Guid>> ReadableConversationsAsync(Guid workspaceId, Guid userId, CancellationToken ct)
    {
        if (Unavailable)
            throw ApiException.DependencyUnavailable();
        return Readable.TryGetValue((workspaceId, userId), out var ids)
            ? Task.FromResult<IReadOnlySet<Guid>>(ids.ToHashSet())
            : throw ApiException.Forbidden();
    }
}

/// <summary>Search servisas atmintyje prieš tikrą Postgres; indeksas pildomas tikrais įvykiais per <see cref="Indexer"/>.</summary>
public sealed class SearchHost : IAsyncDisposable
{
    private readonly ServiceFactory<Program> _root;

    public SearchHost(InfrastructureFixture infra)
    {
        _root = new ServiceFactory<Program>(infra);
        Factory = _root.WithWebHostBuilder(b => b.ConfigureTestServices(s => { s.AddSingleton<IAccessFilter>(Access); s.AddSingleton<Synq.Common.Http.IUserDirectory>(Directory);
            s.AddSingleton<Synq.Common.Http.IConversationDirectory>(Conversations); }));
    }

    public WebApplicationFactory<Program> Factory { get; }
    public FakeConversationDirectory Conversations { get; } = new();
    public FakeUserDirectory Directory { get; } = new();
    public FakeAccessFilter Access { get; } = new();

    public HttpClient ClientAs(Guid userId)
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        client.DefaultRequestHeaders.Add(Synq.Common.Http.SynqHeaders.UserId, userId.ToString());
        client.DefaultRequestHeaders.Add(Synq.Common.Http.SynqHeaders.SessionId, Guid.NewGuid().ToString());
        return client;
    }

    public async Task ApplyEventAsync<T>(string eventType, Guid aggregateId, Guid? workspaceId, T payload, Guid? eventId = null)
    {
        var envelope = new EventEnvelope(eventId ?? Guid.CreateVersion7(), eventType, aggregateId, workspaceId, 1, DateTime.UtcNow,
            JsonSerializer.SerializeToElement(payload, SynqJson.Options));
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SearchDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync();
        await scope.ServiceProvider.GetRequiredService<Indexer>().HandleAsync(envelope, db, CancellationToken.None);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    public async Task<Guid> UserAsync(string name, int version = 1)
    {
        var id = Guid.NewGuid();
        await ApplyEventAsync(EventTypes.UserProfileUpdated, id, null, new UserProfileUpdated(id, name, 0, $"{id:N}@example.com", version));
        return id;
    }

    public void Grant(Guid workspaceId, Guid userId, params Guid[] conversationIds) =>
        Access.Readable.AddOrUpdate((workspaceId, userId), _ => conversationIds.ToHashSet(), (_, set) => { set.UnionWith(conversationIds); return set; });

    public async Task<Guid> ChannelAsync(Guid workspaceId, string name)
    {
        var id = Guid.CreateVersion7();
        await ApplyEventAsync(EventTypes.ChannelCreated, id, workspaceId, new ChannelCreated(id, name, ChannelVisibility.Public, []));
        await ApplyEventAsync(EventTypes.ConversationCreated, id, workspaceId, new ConversationCreated(id, ConversationType.Channel, []));
        return id;
    }

    public async Task<Guid> DirectAsync(Guid workspaceId, ConversationType type, params Guid[] participants)
    {
        var id = Guid.CreateVersion7();
        await ApplyEventAsync(EventTypes.ConversationCreated, id, workspaceId, new ConversationCreated(id, type, participants));
        return id;
    }

    private long _seq;

    public async Task<Guid> MessageAsync(
        Guid workspaceId, Guid conversationId, Guid senderId, string senderName, string text,
        DateTime? createdAtUtc = null, MessageKind kind = MessageKind.User, Guid? id = null)
    {
        var messageId = id ?? Guid.CreateVersion7();
        await ApplyEventAsync(EventTypes.MessageCreated, conversationId, workspaceId, new MessageCreated
        {
            Id = messageId,
            ConversationId = conversationId,
            Seq = Interlocked.Increment(ref _seq),
            Kind = kind,
            Sender = new UserRef(senderId, senderName),
            Text = text,
            CreatedAtUtc = createdAtUtc ?? DateTime.UtcNow,
        });
        return messageId;
    }

    public async ValueTask DisposeAsync()
    {
        await Factory.DisposeAsync();
        await _root.DisposeAsync();
    }
}
