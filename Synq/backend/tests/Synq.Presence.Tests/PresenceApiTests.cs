using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Synq.Common.Contracts;
using Synq.Common.Errors;
using Synq.Common.Http;
using Synq.Common.Json;
using Synq.TestKit;

namespace Synq.Presence.Tests;

/// <summary>R-09 Presence prieš tikrą Redis: ONLINE kol yra gyva sesija, TTL pabaiga → OFFLINE, įvykiai tik pasikeitus.</summary>
[Collection(InfrastructureCollection.Name)]
public sealed class PresenceApiTests : IAsyncLifetime
{
    private readonly ServiceFactory<Program> _root;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly FakeMembers _members = new();
    private readonly FakePublisher _publisher = new();

    public PresenceApiTests(InfrastructureFixture infra)
    {
        _root = new ServiceFactory<Program>(infra);
        _factory = _root.WithWebHostBuilder(b =>
        {
            b.UseSetting("Presence:SessionTtlSec", "2");
            b.UseSetting("Presence:SweepIntervalSec", "1");
            b.ConfigureTestServices(s =>
            {
                s.AddSingleton<IWorkspaceMembers>(_members);
                s.AddSingleton<IPresencePublisher>(_publisher);
            });
        });
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _root.DisposeAsync();
    }

    private HttpClient Internal()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add(SynqHeaders.InternalToken, ServiceFactory<Program>.InternalToken);
        return client;
    }

    private HttpClient As(Guid userId)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add(SynqHeaders.UserId, userId.ToString());
        return client;
    }

    private Task<HttpResponseMessage> HeartbeatAsync(Guid session, Guid user, params Guid[] workspaces) =>
        Internal().PutAsJsonAsync($"/internal/v1/sessions/{session}/heartbeat", new { userId = user, workspaceIds = workspaces }, SynqJson.Options);

    private async Task<Dictionary<Guid, (string Status, DateTime? LastSeen)>> PresenceAsync(Guid caller, Guid workspace)
    {
        var response = await As(caller).GetAsync($"/api/v1/workspaces/{workspace}/presence");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.ReadJsonAsync();
        return body.GetProperty("items").EnumerateArray().ToDictionary(
            i => i.GetProperty("userId").GetGuid(),
            i => (i.GetProperty("status").GetString()!,
                i.TryGetProperty("lastSeenAtUtc", out var l) && l.ValueKind == System.Text.Json.JsonValueKind.String ? l.GetDateTime() : (DateTime?)null));
    }

    [Fact]
    public async Task Online_while_any_session_lives_and_events_only_on_change()
    {
        var alice = Guid.NewGuid();
        var bob = Guid.NewGuid();
        var workspace = Guid.NewGuid();
        _members.Members[workspace] = [alice, bob];
        var tab1 = Guid.NewGuid();
        var tab2 = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.NoContent, (await HeartbeatAsync(tab1, alice, workspace)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await HeartbeatAsync(tab1, alice, workspace)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await HeartbeatAsync(tab2, alice, workspace)).StatusCode);
        Assert.Single(_publisher.For(alice));
        Assert.Equal(PresenceStatus.Online, _publisher.For(alice)[0].Status);

        var states = await PresenceAsync(bob, workspace);
        Assert.Equal("ONLINE", states[alice].Status);
        Assert.Null(states[alice].LastSeen);
        Assert.Equal("OFFLINE", states[bob].Status);
        Assert.Null(states[bob].LastSeen);   // niekada nematytas

        // Uždarius vieną skirtuką – vis dar ONLINE, įvykio nėra.
        Assert.Equal(HttpStatusCode.NoContent, (await Internal().DeleteAsync($"/internal/v1/sessions/{tab1}?userId={alice}")).StatusCode);
        Assert.Single(_publisher.For(alice));
        Assert.Equal("ONLINE", (await PresenceAsync(bob, workspace))[alice].Status);

        // Paskutinis – OFFLINE su lastSeenAtUtc ir vienas įvykis.
        await Internal().DeleteAsync($"/internal/v1/sessions/{tab2}?userId={alice}");
        await Internal().DeleteAsync($"/internal/v1/sessions/{tab2}?userId={alice}");   // pakartotinis – be įvykio
        var events = _publisher.For(alice);
        Assert.Equal(2, events.Count);
        Assert.Equal(PresenceStatus.Offline, events[1].Status);
        Assert.NotNull(events[1].LastSeen);
        states = await PresenceAsync(bob, workspace);
        Assert.Equal("OFFLINE", states[alice].Status);
        Assert.NotNull(states[alice].LastSeen);
    }

    [Fact]
    public async Task Expired_session_without_delete_turns_offline_within_ttl_plus_sweep()
    {
        var alice = Guid.NewGuid();
        var workspace = Guid.NewGuid();
        _members.Members[workspace] = [alice];

        await HeartbeatAsync(Guid.NewGuid(), alice, workspace);
        Assert.Equal("ONLINE", (await PresenceAsync(alice, workspace))[alice].Status);

        // TTL 2 s + sweep kas 1 s (produkcijoje 15 s + 5 s). Messaging instancija „nukrito“ – DELETE neatėjo.
        var deadline = DateTime.UtcNow.AddSeconds(8);
        while (_publisher.For(alice).Count < 2 && DateTime.UtcNow < deadline)
            await Task.Delay(200);

        var events = _publisher.For(alice);
        Assert.Equal([PresenceStatus.Online, PresenceStatus.Offline], events.Select(e => e.Status));
        Assert.Equal("OFFLINE", (await PresenceAsync(alice, workspace))[alice].Status);
    }

    [Fact]
    public async Task Access_and_validation()
    {
        var workspace = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _factory.CreateClient().PutAsJsonAsync($"/internal/v1/sessions/{Guid.NewGuid()}/heartbeat", new { userId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await Internal().PutAsJsonAsync($"/internal/v1/sessions/{Guid.NewGuid()}/heartbeat", new { })).StatusCode);

        _members.Members[workspace] = [Guid.NewGuid()];
        Assert.Equal(HttpStatusCode.Forbidden, (await As(Guid.NewGuid()).GetAsync($"/api/v1/workspaces/{workspace}/presence")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.CreateClient().GetAsync($"/api/v1/workspaces/{workspace}/presence")).StatusCode);

        _members.Down = true;
        var down = await As(Guid.NewGuid()).GetAsync($"/api/v1/workspaces/{workspace}/presence");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, down.StatusCode);
        Assert.Equal("DEPENDENCY_UNAVAILABLE", (await down.ReadErrorAsync()).Code);
    }

    private sealed class FakeMembers : IWorkspaceMembers
    {
        public ConcurrentDictionary<Guid, Guid[]> Members { get; } = new();
        public bool Down { get; set; }

        public Task<IReadOnlyList<Guid>> ListAsync(Guid workspaceId, Guid callerId, Guid? callerSessionId, CancellationToken ct)
        {
            if (Down)
                throw ApiException.DependencyUnavailable();
            if (!Members.TryGetValue(workspaceId, out var members))
                throw ApiException.NotFound();
            if (!members.Contains(callerId))
                throw ApiException.Forbidden();
            return Task.FromResult<IReadOnlyList<Guid>>(members);
        }
    }

    private sealed class FakePublisher : IPresencePublisher
    {
        private readonly ConcurrentQueue<(Guid User, PresenceStatus Status, DateTime? LastSeen)> _events = new();

        public List<(Guid User, PresenceStatus Status, DateTime? LastSeen)> For(Guid user) => _events.Where(e => e.User == user).ToList();

        public Task PublishAsync(Guid userId, PresenceStatus status, DateTime? lastSeenAtUtc, CancellationToken ct = default)
        {
            _events.Enqueue((userId, status, lastSeenAtUtc));
            return Task.CompletedTask;
        }
    }
}
