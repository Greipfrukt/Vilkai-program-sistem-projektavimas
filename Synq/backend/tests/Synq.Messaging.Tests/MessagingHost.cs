using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Synq.Common.Contracts;
using Synq.Common.Events;
using Synq.Common.Events.Payloads;
using Synq.Common.Http;
using Synq.Common.Json;
using Synq.Messaging.Clients;
using Synq.Messaging.Consumers;
using Synq.Messaging.Data;
using Synq.Messaging.Domain;
using Synq.TestKit;

namespace Synq.Messaging.Tests;

/// <summary>
/// Messaging servisas atmintyje prieš tikrą Postgres/Redis. Workspace prieiga – <see cref="FakeWorkspaceAccess"/>;
/// projekcijos pildomos tikrais įvykiais per <see cref="ProjectionHandler"/> (tas pats kodas, kurį kviečia RabbitMQ vartotojas).
/// </summary>
public sealed class MessagingHost : IAsyncDisposable
{
    private readonly ServiceFactory<Program> _root;

    public MessagingHost(
        InfrastructureFixture infra, bool rateLimit = true, Action<IServiceCollection>? configure = null,
        IReadOnlyDictionary<string, string?>? settings = null)
    {
        _root = new ServiceFactory<Program>(infra);
        Factory = _root.WithWebHostBuilder(b =>
        {
            foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
                b.UseSetting(key, value);
            b.ConfigureTestServices(services =>
        {
            services.AddSingleton<IWorkspaceAccess>(Access);
            services.AddSingleton<IPresenceClient>(Presence);
            services.AddSingleton<ISessionCheck>(Sessions);
            if (!rateLimit)
                services.AddSingleton<ISendRateLimiter, NoRateLimit>();
            configure?.Invoke(services);
        });
        });
    }

    public WebApplicationFactory<Program> Factory { get; }
    public FakeWorkspaceAccess Access { get; } = new();
    public FakePresenceClient Presence { get; } = new();
    public FakeSessionCheck Sessions { get; } = new();

    public HttpClient ClientAs(Guid userId, Guid? sessionId = null)
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        client.DefaultRequestHeaders.Add(SynqHeaders.UserId, userId.ToString());
        client.DefaultRequestHeaders.Add(SynqHeaders.SessionId, (sessionId ?? Guid.NewGuid()).ToString());
        return client;
    }

    public HttpClient InternalClient()
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        client.DefaultRequestHeaders.Add(SynqHeaders.InternalToken, ServiceFactory<Program>.InternalToken);
        return client;
    }

    /// <summary>WebSocket klientas per TestServer, tarsi gateway jau patikrino sesiją.</summary>
    public async Task<WsTestClient> ConnectWsAsync(Guid userId, Guid? sessionId = null)
    {
        var client = Factory.Server.CreateWebSocketClient();
        client.ConfigureRequest = request =>
        {
            request.Headers[SynqHeaders.UserId] = userId.ToString();
            request.Headers[SynqHeaders.SessionId] = (sessionId ?? Guid.NewGuid()).ToString();
        };
        var socket = await client.ConnectAsync(new Uri(Factory.Server.BaseAddress, "/api/v1/ws"), CancellationToken.None);
        return new WsTestClient(socket);
    }

    /// <summary>Įvykis taip, kaip jį apdorotų messaging.events vartotojas (be RabbitMQ).</summary>
    public async Task ApplyEventAsync<T>(string eventType, Guid aggregateId, Guid? workspaceId, T payload)
    {
        var envelope = new EventEnvelope(Guid.CreateVersion7(), eventType, aggregateId, workspaceId, 1, DateTime.UtcNow,
            JsonSerializer.SerializeToElement(payload, SynqJson.Options));
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MessagingDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync();
        await scope.ServiceProvider.GetRequiredService<ProjectionHandler>().HandleAsync(envelope, db, CancellationToken.None);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    /// <summary>
    /// Įvykis apdorotas, bet dar neįrašytas – tarsi kita instancija jį būtų pradėjusi tuo pačiu metu.
    /// Leidžia testuose sukurti konkuruojančių vartotojų lenktynes be RabbitMQ.
    /// </summary>
    public async Task<PendingEvent> BeginEventAsync<T>(string eventType, Guid aggregateId, Guid? workspaceId, T payload)
    {
        var envelope = new EventEnvelope(Guid.CreateVersion7(), eventType, aggregateId, workspaceId, 1, DateTime.UtcNow,
            JsonSerializer.SerializeToElement(payload, SynqJson.Options));
        var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MessagingDbContext>();
        var tx = await db.Database.BeginTransactionAsync();
        await scope.ServiceProvider.GetRequiredService<ProjectionHandler>().HandleAsync(envelope, db, CancellationToken.None);
        return new PendingEvent(scope, db, tx);
    }

    public sealed class PendingEvent(AsyncServiceScope scope, MessagingDbContext db, IDbContextTransaction tx) : IAsyncDisposable
    {
        public async Task CommitAsync()
        {
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }

        public async ValueTask DisposeAsync()
        {
            await tx.DisposeAsync();
            await scope.DisposeAsync();
        }
    }

    public async Task WithDbAsync(Func<MessagingDbContext, Task> action)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<MessagingDbContext>());
    }

    public async Task<T> WithDbAsync<T>(Func<MessagingDbContext, Task<T>> action)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<MessagingDbContext>());
    }

    // ------------------------------------------------------------ scenarijų pagalbininkai

    private long _version;

    public async Task<Guid> UserAsync(string name)
    {
        var id = Guid.NewGuid();
        await ApplyEventAsync(EventTypes.UserProfileUpdated, id, null,
            new UserProfileUpdated(id, name, 0, $"{name.ToLowerInvariant()}-{id:N}@example.com", 1));
        return id;
    }

    public async Task AddMemberAsync(Guid workspaceId, Guid userId, WorkspaceRole role = WorkspaceRole.Member)
    {
        Access.Members[(workspaceId, userId)] = role;
        await ApplyEventAsync(EventTypes.WorkspaceMemberAdded, workspaceId, workspaceId,
            new MembershipChanged(userId, role, Interlocked.Increment(ref _version)));
    }

    public async Task RemoveMemberAsync(Guid workspaceId, Guid userId)
    {
        Access.Members.TryRemove((workspaceId, userId), out _);
        await ApplyEventAsync(EventTypes.WorkspaceMemberRemoved, workspaceId, workspaceId,
            new MembershipChanged(userId, null, Interlocked.Increment(ref _version)));
    }

    /// <summary>Workspace su savininku ir nariais (visi – workspace nariai).</summary>
    public async Task<Guid> WorkspaceAsync(Guid owner, params Guid[] members)
    {
        var workspaceId = Guid.NewGuid();
        await AddMemberAsync(workspaceId, owner, WorkspaceRole.Owner);
        foreach (var member in members)
            await AddMemberAsync(workspaceId, member);
        return workspaceId;
    }

    /// <summary>Kanalas, kurio dalyviai – <paramref name="participants"/> (pirmasis – kūrėjas).</summary>
    public async Task<Guid> ChannelAsync(Guid workspaceId, ChannelVisibility visibility, params Guid[] participants)
    {
        var channelId = Guid.CreateVersion7();
        var channel = new FakeWorkspaceAccess.Channel { WorkspaceId = workspaceId, Visibility = visibility };
        channel.Participants.UnionWith(participants);
        Access.Channels[channelId] = channel;

        await ApplyEventAsync(EventTypes.ChannelCreated, channelId, workspaceId,
            new ChannelCreated(channelId, $"general-{channelId:N}"[..20], visibility, [participants[0]]));
        foreach (var user in participants.Skip(1))
            await ApplyEventAsync(EventTypes.ChannelParticipantAdded, channelId, workspaceId,
                new ChannelParticipantChanged(channelId, user, Interlocked.Increment(ref _version)));
        return channelId;
    }

    public async Task ArchiveChannelAsync(Guid channelId, long channelVersion = 2)
    {
        var channel = Access.Channels[channelId];
        channel.Archived = true;
        await ApplyEventAsync(EventTypes.ChannelUpdated, channelId, channel.WorkspaceId,
            new ChannelUpdated(channelId, "archived", true, channelVersion));
    }

    public async ValueTask DisposeAsync()
    {
        await Factory.DisposeAsync();
        await _root.DisposeAsync();
    }

    private sealed class NoRateLimit : ISendRateLimiter
    {
        public Task<int?> TryAcquireAsync(Guid userId, CancellationToken ct) => Task.FromResult<int?>(null);
    }
}
