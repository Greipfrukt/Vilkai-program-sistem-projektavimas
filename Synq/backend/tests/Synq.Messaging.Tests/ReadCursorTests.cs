using System.Net.Http.Json;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Synq.Common.Contracts;
using Synq.Common.Events;
using Synq.Common.Events.Outbox;
using Synq.TestKit;

namespace Synq.Messaging.Tests;

/// <summary>R-08 skaitymo žymeklis ir R-09 WS → Presence heartbeat.</summary>
[Collection(InfrastructureCollection.Name)]
public sealed class ReadCursorTests(InfrastructureFixture infra) : IAsyncLifetime
{
    private readonly MessagingHost _host = new(infra, rateLimit: false);

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private async Task SendManyAsync(HttpClient client, Guid conversation, int count)
    {
        for (var i = 0; i < count; i++)
            Assert.Equal(HttpStatusCode.Created, (await client.PostJsonAsync($"/api/v1/conversations/{conversation}/messages",
                new { clientRequestId = Guid.NewGuid(), text = $"#{i}" })).StatusCode);
    }

    private Task<HttpResponseMessage> PutAsync(Guid user, Guid conversation, object body) =>
        _host.ClientAs(user).PutAsJsonAsync($"/api/v1/conversations/{conversation}/read-cursor", body, Synq.Common.Json.SynqJson.Options);

    private Task<int> CursorEventsAsync(Guid conversation) =>
        _host.WithDbAsync(db => db.Set<OutboxMessage>().CountAsync(o => o.AggregateId == conversation && o.EventType == EventTypes.ReadCursorUpdated));

    [Fact]
    public async Task Cursor_is_monotonic_bounded_and_updates_unread()
    {
        var alice = await _host.UserAsync("Alice");
        var bob = await _host.UserAsync("Bob");
        var workspace = await _host.WorkspaceAsync(alice, bob);
        var channel = await _host.ChannelAsync(workspace, ChannelVisibility.Public, alice, bob);
        await SendManyAsync(_host.ClientAs(alice), channel, 5);

        var first = await PutAsync(bob, channel, new { lastReadSeq = 3 });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var state = await first.ReadJsonAsync();
        Assert.Equal(channel, state.GetProperty("conversationId").GetGuid());
        Assert.Equal(3, state.GetProperty("lastReadSeq").GetInt64());
        Assert.Equal(5, state.GetProperty("latestSeq").GetInt64());
        Assert.Equal(2, state.GetProperty("unreadCount").GetInt32());
        Assert.Equal(1, await CursorEventsAsync(channel));

        // Mažesnė reikšmė ignoruojama, grąžinama saugoma, įvykio nėra.
        var lower = await (await PutAsync(bob, channel, new { lastReadSeq = 1 })).ReadJsonAsync();
        Assert.Equal(3, lower.GetProperty("lastReadSeq").GetInt64());
        Assert.Equal(1, await CursorEventsAsync(channel));

        // > latestSeq → 422.
        var tooHigh = await PutAsync(bob, channel, new { lastReadSeq = 6 });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, tooHigh.StatusCode);
        Assert.Contains((await tooHigh.ReadErrorAsync()).FieldErrors!, f => f.Field == "lastReadSeq" && f.Code == "OUT_OF_RANGE");

        foreach (var bad in new object[] { new { }, new { lastReadSeq = -1 } })
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await PutAsync(bob, channel, bad)).StatusCode);

        var all = await (await PutAsync(bob, channel, new { lastReadSeq = 5 })).ReadJsonAsync();
        Assert.Equal(0, all.GetProperty("unreadCount").GetInt32());
        Assert.Equal(2, await CursorEventsAsync(channel));

        var list = await (await _host.ClientAs(bob).GetAsync($"/api/v1/workspaces/{workspace}/conversations")).ReadJsonAsync();
        var item = list.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("id").GetGuid() == channel);
        Assert.Equal(5, item.GetProperty("lastReadSeq").GetInt64());
        Assert.Equal(0, item.GetProperty("unreadCount").GetInt32());
    }

    [Fact]
    public async Task Via_role_row_created_concurrently_still_gets_the_higher_cursor()
    {
        var alice = await _host.UserAsync("Alice");
        var carol = await _host.UserAsync("Carol");
        var workspace = await _host.WorkspaceAsync(alice, carol);
        var channel = await _host.ChannelAsync(workspace, ChannelVisibility.Public, alice);
        await SendManyAsync(_host.ClientAs(alice), channel, 5);

        // Kita Carol užklausa jau įterpė via_role eilutę su mažesniu žymekliu, bet dar neįrašė (commit).
        await using var scope = _host.Factory.Services.CreateAsyncScope();
        var other = scope.ServiceProvider.GetRequiredService<Synq.Messaging.Data.MessagingDbContext>();
        await using var tx = await other.Database.BeginTransactionAsync();
        other.Participants.Add(new Synq.Messaging.Data.Entities.ConversationParticipant
        {
            ConversationId = channel, UserId = carol, LastReadSeq = 2, ViaRole = true, JoinedAtUtc = DateTime.UtcNow,
        });
        await other.SaveChangesAsync();

        var put = PutAsync(carol, channel, new { lastReadSeq = 5 });
        await Task.Delay(500);
        Assert.False(put.IsCompleted, "PUT turi laukti kitos transakcijos įterptos eilutės");
        await tx.CommitAsync();

        var response = await put;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(5, (await response.ReadJsonAsync()).GetProperty("lastReadSeq").GetInt64());
        var row = await _host.WithDbAsync(db => db.Participants.SingleAsync(p => p.ConversationId == channel && p.UserId == carol));
        Assert.Equal(5, row.LastReadSeq);
        Assert.Equal(1, await CursorEventsAsync(channel));
    }

    [Fact]
    public async Task Reader_who_is_not_participant_gets_via_role_row_not_listed()
    {
        var alice = await _host.UserAsync("Alice");
        var carol = await _host.UserAsync("Carol");
        var workspace = await _host.WorkspaceAsync(alice, carol);
        var channel = await _host.ChannelAsync(workspace, ChannelVisibility.Public, alice);
        await SendManyAsync(_host.ClientAs(alice), channel, 2);

        var response = await PutAsync(carol, channel, new { lastReadSeq = 2 });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, (await response.ReadJsonAsync()).GetProperty("lastReadSeq").GetInt64());

        var row = await _host.WithDbAsync(db => db.Participants.SingleAsync(p => p.ConversationId == channel && p.UserId == carol));
        Assert.True(row.ViaRole);
        var list = await (await _host.ClientAs(carol).GetAsync($"/api/v1/workspaces/{workspace}/conversations")).ReadJsonAsync();
        Assert.Equal(0, list.GetProperty("total").GetInt32());

        // Prisijungus prie kanalo eilutė tampa tikru dalyvavimu, žymeklis išlieka.
        _host.Access.Channels[channel].Participants.Add(carol);
        await _host.ApplyEventAsync(EventTypes.ChannelParticipantAdded, channel, workspace,
            new Synq.Common.Events.Payloads.ChannelParticipantChanged(channel, carol, 1000));
        row = await _host.WithDbAsync(db => db.Participants.SingleAsync(p => p.ConversationId == channel && p.UserId == carol));
        Assert.False(row.ViaRole);
        Assert.Equal(2, row.LastReadSeq);

        // Ne narys – 403.
        var outsider = await _host.UserAsync("Eve");
        Assert.Equal(HttpStatusCode.Forbidden, (await PutAsync(outsider, channel, new { lastReadSeq = 0 })).StatusCode);
    }

    [Fact]
    public async Task Websocket_lifecycle_drives_presence_heartbeats()
    {
        var alice = await _host.UserAsync("Alice");
        var workspace = await _host.WorkspaceAsync(alice);
        var ws = await _host.ConnectWsAsync(alice);
        await ws.ReceiveAsync("session.ready");

        var opened = await _host.Presence.WaitForAsync(c => c.Kind == "heartbeat" && c.UserId == alice);
        Assert.Equal([workspace], opened.WorkspaceIds);

        await ws.SendAsync("heartbeat", new { });
        await ws.ReceiveAsync("heartbeat.ack");
        await _host.Presence.WaitForAsync(c => c.Kind == "heartbeat" && c.UserId == alice && c != opened);

        await ws.DisposeAsync();
        var ended = await _host.Presence.WaitForAsync(c => c.Kind == "end" && c.UserId == alice);
        Assert.Equal(opened.SessionId, ended.SessionId);
    }
}
