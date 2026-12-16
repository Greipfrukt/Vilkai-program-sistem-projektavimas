using System.Diagnostics;
using System.Net;
using System.Net.WebSockets;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Synq.Common.Contracts;
using Synq.Common.Events;
using Synq.Common.Events.Payloads;
using Synq.Common.Json;
using Synq.Messaging.Realtime;
using Synq.TestKit;

namespace Synq.Messaging.Tests;

/// <summary>R-05: /ws protokolas, autorizuoti push'ai, atšaukimas ir uždarymo kodai (vienoje instancijoje, be RabbitMQ).</summary>
[Collection(InfrastructureCollection.Name)]
public sealed class RealtimeTests(InfrastructureFixture infra) : IAsyncLifetime
{
    private readonly MessagingHost _host = new(infra, rateLimit: false, settings: new Dictionary<string, string?>
    {
        ["Messaging:Ws:HeartbeatTimeoutSec"] = "3",
    });

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private Task DispatchAsync<T>(string eventType, Guid aggregateId, Guid? workspaceId, T payload) =>
        _host.Factory.Services.GetRequiredService<LiveEventDispatcher>().DispatchAsync(Envelope(eventType, aggregateId, workspaceId, payload));

    private static EventEnvelope Envelope<T>(string eventType, Guid aggregateId, Guid? workspaceId, T payload) =>
        new(Guid.CreateVersion7(), eventType, aggregateId, workspaceId, 1, DateTime.UtcNow, JsonSerializer.SerializeToElement(payload, SynqJson.Options));

    private static async Task SelectAsync(WsTestClient ws, Guid workspaceId)
    {
        await ws.SendAsync("workspace.select", new { workspaceId });
        var selected = await ws.ReceiveAsync("workspace.selected");
        Assert.Equal(workspaceId, selected.GetProperty("payload").GetProperty("workspaceId").GetGuid());
    }

    [Fact]
    public async Task Notification_created_goes_only_to_recipient_in_that_workspace()
    {
        var alice = await _host.UserAsync("Alice");
        var bob = await _host.UserAsync("Bob");
        var workspace = await _host.WorkspaceAsync(alice, bob);
        var other = await _host.WorkspaceAsync(bob);
        await using var bobWs = await _host.ConnectWsAsync(bob);
        await bobWs.ReceiveAsync("session.ready");
        await SelectAsync(bobWs, workspace);
        await using var bobOtherWs = await _host.ConnectWsAsync(bob);
        await bobOtherWs.ReceiveAsync("session.ready");
        await SelectAsync(bobOtherWs, other);
        await using var aliceWs = await _host.ConnectWsAsync(alice);
        await aliceWs.ReceiveAsync("session.ready");
        await SelectAsync(aliceWs, workspace);

        var notification = new NotificationModel(Guid.NewGuid(), NotificationType.Mention, workspace, Guid.NewGuid(), Guid.NewGuid(),
            new UserRef(alice, "Alice"), "hi @Bob", false, DateTime.UtcNow);
        // aggregateId = gavėjas (taip publikuoja Notification servisas).
        await DispatchAsync(EventTypes.NotificationCreated, bob, workspace, notification);

        var frame = await bobWs.ReceiveAsync("notification.created");
        var payload = frame.GetProperty("payload");
        Assert.Equal(notification.Id, payload.GetProperty("id").GetGuid());
        Assert.Equal("MENTION", payload.GetProperty("type").GetString());
        Assert.Equal("hi @Bob", payload.GetProperty("preview").GetString());
        await bobOtherWs.AssertNoFrameAsync("notification.created", TimeSpan.FromMilliseconds(300));
        await aliceWs.AssertNoFrameAsync("notification.created", TimeSpan.FromMilliseconds(300));
    }

    [Fact]
    public async Task Session_ready_select_heartbeat_and_errors()
    {
        var alice = await _host.UserAsync("Alice");
        var workspace = await _host.WorkspaceAsync(alice);
        var other = await _host.WorkspaceAsync(await _host.UserAsync("Bob"));
        var sessionId = Guid.NewGuid();
        await using var ws = await _host.ConnectWsAsync(alice, sessionId);

        var ready = await ws.ReceiveAsync("session.ready");
        Assert.Equal(sessionId, ready.GetProperty("payload").GetProperty("sessionId").GetGuid());
        Assert.Equal(alice, ready.GetProperty("payload").GetProperty("userId").GetGuid());
        Assert.Equal(10, ready.GetProperty("payload").GetProperty("heartbeatIntervalSec").GetInt32());
        Assert.Matches(@"Z$", ready.GetProperty("sentAtUtc").GetString());

        await SelectAsync(ws, workspace);

        await ws.SendAsync("heartbeat", new { });
        var ack = await ws.ReceiveAsync("heartbeat.ack");
        Assert.True(ack.GetProperty("payload").TryGetProperty("serverTimeUtc", out _));

        await ws.SendAsync("nope", new { }, id: "f-1");
        var unknown = await ws.ReceiveAsync("error");
        Assert.Equal("BAD_REQUEST", unknown.GetProperty("payload").GetProperty("code").GetString());
        Assert.Equal("f-1", unknown.GetProperty("payload").GetProperty("frameId").GetString());

        await ws.SendRawAsync("{not json");
        Assert.Equal("BAD_REQUEST", (await ws.ReceiveAsync("error")).GetProperty("payload").GetProperty("code").GetString());

        // Svetimas workspace → error FORBIDDEN, prisijungimas lieka atviras.
        await ws.SendAsync("workspace.select", new { workspaceId = other }, id: "sel-2");
        var forbidden = await ws.ReceiveAsync("error");
        Assert.Equal("FORBIDDEN", forbidden.GetProperty("payload").GetProperty("code").GetString());
        Assert.Equal("sel-2", forbidden.GetProperty("payload").GetProperty("frameId").GetString());

        await ws.SendAsync("heartbeat", new { });
        await ws.ReceiveAsync("heartbeat.ack");
    }

    [Fact]
    public async Task Upgrade_without_gateway_identity_is_401()
    {
        var client = _host.Factory.Server.CreateWebSocketClient();
        var ex = await Assert.ThrowsAnyAsync<Exception>(() =>
            client.ConnectAsync(new Uri(_host.Factory.Server.BaseAddress, "/api/v1/ws"), CancellationToken.None));
        Assert.Contains("401", ex.Message);

        var plain = await _host.ClientAs(Guid.NewGuid()).GetAsync("/api/v1/ws");
        Assert.Equal(HttpStatusCode.BadRequest, plain.StatusCode);
    }

    [Fact]
    public async Task More_than_20_frames_per_second_closes_with_4029()
    {
        var alice = await _host.UserAsync("Alice");
        await using var ws = await _host.ConnectWsAsync(alice);
        await ws.ReceiveAsync("session.ready");

        for (var i = 0; i < 25; i++)
            await ws.SendAsync("heartbeat", new { });

        Assert.Equal((WebSocketCloseStatus)CloseCodes.RateLimited, await ws.WaitForCloseAsync());
    }

    [Fact]
    public async Task Missing_heartbeat_closes_with_4008()
    {
        var alice = await _host.UserAsync("Alice");
        await using var ws = await _host.ConnectWsAsync(alice);
        await ws.ReceiveAsync("session.ready");

        var stopwatch = Stopwatch.StartNew();
        Assert.Equal((WebSocketCloseStatus)CloseCodes.HeartbeatTimeout, await ws.WaitForCloseAsync(TimeSpan.FromSeconds(10)));
        Assert.InRange(stopwatch.Elapsed.TotalSeconds, 2, 6);
    }

    [Fact]
    public async Task Heartbeats_keep_the_connection_alive()
    {
        var alice = await _host.UserAsync("Alice");
        await using var ws = await _host.ConnectWsAsync(alice);
        await ws.ReceiveAsync("session.ready");

        for (var i = 0; i < 5; i++)
        {
            await Task.Delay(1000);
            await ws.SendAsync("heartbeat", new { });
            await ws.ReceiveAsync("heartbeat.ack");
        }
    }

    [Fact]
    public async Task Pushes_reach_only_authorized_subscribed_connections()
    {
        var alice = await _host.UserAsync("Alice");
        var bob = await _host.UserAsync("Bob");
        var carol = await _host.UserAsync("Carol");
        var workspace = await _host.WorkspaceAsync(alice, bob, carol);
        var otherWorkspace = await _host.WorkspaceAsync(bob);
        var channel = await _host.ChannelAsync(workspace, ChannelVisibility.Public, alice, bob);

        await using var bobWs = await _host.ConnectWsAsync(bob);
        await using var bobOtherWs = await _host.ConnectWsAsync(bob);
        await using var carolWs = await _host.ConnectWsAsync(carol);
        await bobWs.ReceiveAsync("session.ready");
        await SelectAsync(bobWs, workspace);
        await SelectAsync(bobOtherWs, otherWorkspace);
        await SelectAsync(carolWs, workspace);

        var sent = await (await _host.ClientAs(alice).PostJsonAsync($"/api/v1/conversations/{channel}/messages",
            new { clientRequestId = Guid.NewGuid(), text = "realiu laiku" })).ReadJsonAsync();
        var model = sent.Deserialize<MessageModel>(SynqJson.Options)!;
        var created = new MessageCreated
        {
            Id = model.Id, ConversationId = channel, Seq = model.Seq, ClientRequestId = model.ClientRequestId, Kind = model.Kind,
            Sender = model.Sender, Text = model.Text, CreatedAtUtc = model.CreatedAtUtc, ParticipantUserIds = [alice, bob],
        };
        var envelope = Envelope(EventTypes.MessageCreated, channel, workspace, created);
        var dispatcher = _host.Factory.Services.GetRequiredService<LiveEventDispatcher>();
        await dispatcher.DispatchAsync(envelope);
        await dispatcher.DispatchAsync(envelope);   // at-least-once dublis

        var frame = await bobWs.ReceiveAsync("message.created");
        Assert.Equal(model.Id, frame.GetProperty("payload").GetProperty("id").GetGuid());
        Assert.Equal("realiu laiku", frame.GetProperty("payload").GetProperty("text").GetString());
        Assert.False(frame.GetProperty("payload").TryGetProperty("participantUserIds", out _));
        await bobWs.AssertNoFrameAsync("message.created", TimeSpan.FromMilliseconds(500));       // dublis atmestas
        await bobOtherWs.AssertNoFrameAsync("message.created", TimeSpan.FromMilliseconds(300));  // kitas workspace
        await carolWs.AssertNoFrameAsync("message.created", TimeSpan.FromMilliseconds(300));     // ne dalyvė

        await DispatchAsync(EventTypes.ChannelUpdated, channel, workspace, new ChannelUpdated(channel, "renamed", true, 5));
        var updated = await bobWs.ReceiveAsync("channel.updated");
        Assert.Equal("renamed", updated.GetProperty("payload").GetProperty("name").GetString());
        Assert.True(updated.GetProperty("payload").GetProperty("archived").GetBoolean());

        await DispatchAsync(EventTypes.MessageDeleted, channel, workspace, new MessageDeleted(model.Id, channel, model.Seq, [], DeletedBy.Author));
        var deleted = await bobWs.ReceiveAsync("message.deleted");
        Assert.Equal("AUTHOR", deleted.GetProperty("payload").GetProperty("deletedBy").GetString());
    }

    [Fact]
    public async Task Conversation_created_subscribes_new_participants()
    {
        var alice = await _host.UserAsync("Alice");
        var bob = await _host.UserAsync("Bob");
        var workspace = await _host.WorkspaceAsync(alice, bob);
        await using var bobWs = await _host.ConnectWsAsync(bob);
        await SelectAsync(bobWs, workspace);

        var created = await (await _host.ClientAs(alice).PostJsonAsync($"/api/v1/workspaces/{workspace}/conversations",
            new { participantUserIds = new[] { bob } })).ReadJsonAsync();
        var dm = created.GetProperty("id").GetGuid();
        await DispatchAsync(EventTypes.ConversationCreated, dm, workspace, new ConversationCreated(dm, ConversationType.Direct, [alice, bob]));

        var frame = await bobWs.ReceiveAsync("conversation.created");
        Assert.Equal(dm, frame.GetProperty("payload").GetProperty("id").GetGuid());
        Assert.Equal("Alice", frame.GetProperty("payload").GetProperty("name").GetString());

        // Dabar Bob prenumeruoja DM ir gauna jo žinutes.
        var sent = await (await _host.ClientAs(alice).PostJsonAsync($"/api/v1/conversations/{dm}/messages",
            new { clientRequestId = Guid.NewGuid(), text = "labas" })).ReadJsonAsync();
        var model = sent.Deserialize<MessageModel>(SynqJson.Options)!;
        await DispatchAsync(EventTypes.MessageCreated, dm, workspace, new MessageCreated
        {
            Id = model.Id, ConversationId = dm, Seq = 1, Kind = MessageKind.User, Sender = model.Sender, Text = "labas",
            CreatedAtUtc = model.CreatedAtUtc, ParticipantUserIds = [alice, bob],
        });
        Assert.Equal(model.Id, (await bobWs.ReceiveAsync("message.created")).GetProperty("payload").GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Revocation_removes_channel_and_closes_workspace_with_4003()
    {
        var alice = await _host.UserAsync("Alice");
        var bob = await _host.UserAsync("Bob");
        var workspace = await _host.WorkspaceAsync(alice, bob);
        var channel = await _host.ChannelAsync(workspace, ChannelVisibility.Private, alice, bob);
        await using var bobWs = await _host.ConnectWsAsync(bob);
        await SelectAsync(bobWs, workspace);

        await DispatchAsync(EventTypes.ChannelParticipantRemoved, channel, workspace, new ChannelParticipantChanged(channel, bob, 99));
        var revoked = await bobWs.ReceiveAsync("access.revoked");
        Assert.Equal("CHANNEL", revoked.GetProperty("payload").GetProperty("scope").GetString());
        Assert.Equal(channel, revoked.GetProperty("payload").GetProperty("id").GetGuid());

        // Po atšaukimo kanalo žinutės nebepasiekia Bob.
        await DispatchAsync(EventTypes.MessageDeleted, channel, workspace, new MessageDeleted(Guid.NewGuid(), channel, 1, [], DeletedBy.Author));
        await bobWs.AssertNoFrameAsync("message.deleted", TimeSpan.FromMilliseconds(500));

        await DispatchAsync(EventTypes.WorkspaceMemberRemoved, workspace, workspace, new MembershipChanged(bob, null, 99));
        var workspaceRevoked = await bobWs.ReceiveAsync("access.revoked");
        Assert.Equal("WORKSPACE", workspaceRevoked.GetProperty("payload").GetProperty("scope").GetString());
        Assert.Equal((WebSocketCloseStatus)CloseCodes.AccessRevoked, await bobWs.WaitForCloseAsync());
    }

    [Fact]
    public async Task Signed_out_session_is_closed_with_4001_on_next_heartbeat()
    {
        var alice = await _host.UserAsync("Alice");
        var sessionId = Guid.NewGuid();
        await using var ws = await _host.ConnectWsAsync(alice, sessionId);
        await ws.ReceiveAsync("session.ready");

        // Kol sesija galioja – heartbeat'ai prisijungimo neuždaro.
        await ws.SendAsync("heartbeat", new { });
        await ws.ReceiveAsync("heartbeat.ack");

        _host.Sessions.Revoke(sessionId);
        await ws.SendAsync("heartbeat", new { });
        Assert.Equal((WebSocketCloseStatus)CloseCodes.SessionInvalid, await ws.WaitForCloseAsync());
    }

    [Fact]
    public async Task Unknown_session_state_keeps_socket_open_when_auth_is_down()
    {
        await using var host = new MessagingHost(infra, rateLimit: false);
        host.Sessions.Unavailable = true;
        var alice = await host.UserAsync("Alice");
        await using var ws = await host.ConnectWsAsync(alice);
        await ws.ReceiveAsync("session.ready");

        for (var i = 0; i < 3; i++)
        {
            await ws.SendAsync("heartbeat", new { });
            await ws.ReceiveAsync("heartbeat.ack");
        }
        // Prisijungimas vis dar gyvas: dar vienas heartbeat gauna atsakymą.
        await ws.AssertNoFrameAsync("error", TimeSpan.FromMilliseconds(500));
        await ws.SendAsync("heartbeat", new { });
        await ws.ReceiveAsync("heartbeat.ack");
    }

    [Fact]
    public async Task Stopping_the_instance_closes_sockets_with_1001()
    {
        await using var host = new MessagingHost(infra);
        var alice = await host.UserAsync("Alice");
        var ws = await host.ConnectWsAsync(alice);
        await ws.ReceiveAsync("session.ready");

        var stopping = host.DisposeAsync().AsTask();
        Assert.Equal(WebSocketCloseStatus.EndpointUnavailable, await ws.WaitForCloseAsync());
        await stopping;
    }
}
