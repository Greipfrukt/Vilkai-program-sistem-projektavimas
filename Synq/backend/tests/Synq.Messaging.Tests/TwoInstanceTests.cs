using System.Diagnostics;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using RabbitMQ.Client;
using Synq.Common.Contracts;
using Synq.Common.Events;
using Synq.Common.Events.Payloads;
using Synq.Common.Json;
using Synq.Messaging.Realtime;
using Synq.TestKit;
using Testcontainers.RabbitMq;
using Xunit.Abstractions;

namespace Synq.Messaging.Tests;

public sealed class RabbitFixture : IAsyncLifetime
{
    public RabbitMqContainer Container { get; } = new RabbitMqBuilder("rabbitmq:3.13-management").Build();

    public Task InitializeAsync() => Container.StartAsync();

    public Task DisposeAsync() => Container.DisposeAsync().AsTask();

    public IReadOnlyDictionary<string, string?> Settings(string instanceId)
    {
        var uri = new Uri(Container.GetConnectionString());
        var credentials = uri.UserInfo.Split(':');
        return new Dictionary<string, string?>
        {
            ["RabbitMq:Enabled"] = "true",
            ["RabbitMq:Host"] = uri.Host,
            ["RabbitMq:Port"] = uri.Port.ToString(),
            ["RabbitMq:User"] = Uri.UnescapeDataString(credentials[0]),
            ["RabbitMq:Password"] = Uri.UnescapeDataString(credentials[1]),
            ["Messaging:InstanceId"] = instanceId,
        };
    }

    /// <summary>Publikuoja įvykį į synq.events, tarsi jį būtų išsiuntęs kito serviso outbox relay.</summary>
    public async Task PublishAsync<T>(string eventType, Guid aggregateId, Guid? workspaceId, T payload)
    {
        var envelope = new EventEnvelope(Guid.CreateVersion7(), eventType, aggregateId, workspaceId, 1, DateTime.UtcNow,
            JsonSerializer.SerializeToElement(payload, SynqJson.Options));
        var factory = new ConnectionFactory { Uri = new Uri(Container.GetConnectionString()) };
        await using var connection = await factory.CreateConnectionAsync();
        await using var channel = await connection.CreateChannelAsync();
        await channel.BasicPublishAsync(RabbitMqTopology.EventsExchange, eventType, mandatory: false,
            new BasicProperties { MessageId = envelope.EventId.ToString(), ContentType = "application/json" },
            Encoding.UTF8.GetBytes(JsonSerializer.Serialize(envelope, SynqJson.Options)));
    }
}

/// <summary>
/// R-05 per dvi instancijas su tikru RabbitMQ: messaging-1 ir messaging-2 dalijasi DB, o įvykiai tarp jų keliauja
/// per outbox → synq.events → kiekvienos instancijos messaging.live.&lt;id&gt; eilę.
/// </summary>
[Collection(InfrastructureCollection.Name)]
public sealed class TwoInstanceTests(InfrastructureFixture infra, RabbitFixture rabbit, ITestOutputHelper output)
    : IClassFixture<RabbitFixture>, IAsyncLifetime
{
    private MessagingHost _one = null!;
    private MessagingHost _two = null!;

    public Task InitializeAsync()
    {
        _one = new MessagingHost(infra, rateLimit: false, settings: rabbit.Settings($"test-1-{Guid.NewGuid():N}"));
        _two = new MessagingHost(infra, rateLimit: false, settings: rabbit.Settings($"test-2-{Guid.NewGuid():N}"));
        // Abi instancijos turi matyti tas pačias teises.
        _two.Access.Members.Clear();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _one.DisposeAsync();
        await _two.DisposeAsync();
    }

    /// <summary>Projekcijos – bendroje DB, todėl užtenka pritaikyti per vieną instanciją; teisės – abiem netikriems Workspace.</summary>
    private async Task<(Guid Alice, Guid Bob, Guid Workspace, Guid Channel)> SetupAsync()
    {
        var alice = await _one.UserAsync("Alice");
        var bob = await _one.UserAsync("Bob");
        var workspace = await _one.WorkspaceAsync(alice, bob);
        var channel = await _one.ChannelAsync(workspace, ChannelVisibility.Private, alice, bob);
        foreach (var (key, value) in _one.Access.Members)
            _two.Access.Members[key] = value;
        foreach (var (key, value) in _one.Access.Channels)
            _two.Access.Channels[key] = value;
        return (alice, bob, workspace, channel);
    }

    private static async Task<WsTestClient> ConnectAndSelectAsync(MessagingHost host, Guid user, Guid workspace)
    {
        var ws = await host.ConnectWsAsync(user);
        await ws.ReceiveAsync("session.ready");
        await ws.SendAsync("workspace.select", new { workspaceId = workspace });
        await ws.ReceiveAsync("workspace.selected");
        return ws;
    }

    [Fact]
    public async Task Message_sent_through_instance_two_reaches_client_on_instance_one_within_a_second()
    {
        var (alice, bob, workspace, channel) = await SetupAsync();
        await using var bobWs = await ConnectAndSelectAsync(_one, bob, workspace);
        await using var aliceWs = await ConnectAndSelectAsync(_two, alice, workspace);
        // Leidžiame abiem gyvoms eilėms prisijungti prie brokerio.
        await Task.Delay(1500);

        var latencies = new List<double>();
        for (var i = 0; i < 5; i++)
        {
            var stopwatch = Stopwatch.StartNew();
            var response = await _two.ClientAs(alice).PostJsonAsync($"/api/v1/conversations/{channel}/messages",
                new { clientRequestId = Guid.NewGuid(), text = $"per instanciją 2 #{i}" });
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var id = (await response.ReadJsonAsync()).GetProperty("id").GetGuid();

            var frame = await bobWs.ReceiveAsync("message.created", TimeSpan.FromSeconds(5));
            latencies.Add(stopwatch.Elapsed.TotalMilliseconds);
            Assert.Equal(id, frame.GetProperty("payload").GetProperty("id").GetGuid());
            // Siuntėjas savo kitoje instancijoje irgi gauna (kitoms jo sesijoms).
            Assert.Equal(id, (await aliceWs.ReceiveAsync("message.created", TimeSpan.FromSeconds(5))).GetProperty("payload").GetProperty("id").GetGuid());
        }

        output.WriteLine($"send → push latencies (ms): {string.Join(", ", latencies.Select(l => l.ToString("F0")))}");
        Assert.All(latencies, l => Assert.True(l < 1000, $"latency {l:F0} ms ≥ 1 s"));
    }

    [Fact]
    public async Task Removed_member_loses_access_on_every_instance_within_five_seconds()
    {
        var (alice, bob, workspace, channel) = await SetupAsync();
        await using var bobOnOne = await ConnectAndSelectAsync(_one, bob, workspace);
        await using var bobOnTwo = await ConnectAndSelectAsync(_two, bob, workspace);
        await Task.Delay(1500);

        var stopwatch = Stopwatch.StartNew();
        // Workspace servisas pašalina Bob (P-07) – įvykis per brokerį.
        await rabbit.PublishAsync(EventTypes.WorkspaceMemberRemoved, workspace, workspace, new MembershipChanged(bob, null, 100));

        foreach (var ws in new[] { bobOnOne, bobOnTwo })
        {
            var revoked = await ws.ReceiveAsync("access.revoked", TimeSpan.FromSeconds(5));
            Assert.Equal("WORKSPACE", revoked.GetProperty("payload").GetProperty("scope").GetString());
            Assert.Equal((WebSocketCloseStatus)CloseCodes.AccessRevoked, await ws.WaitForCloseAsync(TimeSpan.FromSeconds(5)));
        }
        output.WriteLine($"revocation on both instances after {stopwatch.ElapsedMilliseconds} ms");
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5));
        _ = alice;
        _ = channel;
    }
}
