using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Synq.Common.Contracts;
using Synq.Common.Events;
using Synq.Common.Events.Outbox;
using Synq.Common.Events.Payloads;
using Synq.Common.Json;
using Synq.Messaging.Realtime;
using Synq.TestKit;

namespace Synq.Messaging.Tests;

/// <summary>R-07 gijos ir reakcijos (FR-017, FR-018).</summary>
[Collection(InfrastructureCollection.Name)]
public sealed class ThreadsReactionsTests(InfrastructureFixture infra) : IAsyncLifetime
{
    private readonly MessagingHost _host = new(infra, rateLimit: false);

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private async Task<(Guid Alice, Guid Bob, Guid Workspace, Guid Channel)> SetupAsync()
    {
        var alice = await _host.UserAsync("Alice");
        var bob = await _host.UserAsync("Bob");
        var workspace = await _host.WorkspaceAsync(alice, bob);
        var channel = await _host.ChannelAsync(workspace, ChannelVisibility.Public, alice, bob);
        return (alice, bob, workspace, channel);
    }

    private Task<HttpResponseMessage> PostAsync(Guid user, Guid conversation, string text, Guid? parent = null) =>
        _host.ClientAs(user).PostJsonAsync($"/api/v1/conversations/{conversation}/messages",
            new { clientRequestId = Guid.NewGuid(), text, parentMessageId = parent });

    private async Task<JsonElement> SendAsync(Guid user, Guid conversation, string text, Guid? parent = null)
    {
        var response = await PostAsync(user, conversation, text, parent);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadJsonAsync();
    }

    private Task<HttpResponseMessage> ReactAsync(Guid user, Guid message, string emoji) =>
        _host.ClientAs(user).PutAsync($"/api/v1/messages/{message}/reactions/{emoji}", null);

    private Task<HttpResponseMessage> UnreactAsync(Guid user, Guid message, string emoji) =>
        _host.ClientAs(user).DeleteAsync($"/api/v1/messages/{message}/reactions/{emoji}");

    private Task<List<ReactionChanged>> ReactionEventsAsync(Guid conversation) =>
        _host.WithDbAsync(async db => (await db.Set<OutboxMessage>()
                .Where(o => o.AggregateId == conversation && o.EventType == EventTypes.ReactionChanged)
                .OrderBy(o => o.OccurredAtUtc).ThenBy(o => o.Id)
                .ToListAsync())
            .Select(o => o.Body.Payload<ReactionChanged>()).ToList());

    [Fact]
    public async Task Replies_update_parent_and_are_listed_in_order()
    {
        var (alice, bob, _, channel) = await SetupAsync();
        var parent = (await SendAsync(alice, channel, "Gija")).GetProperty("id").GetGuid();
        await SendAsync(alice, channel, "Kita tema");

        var replyIds = new List<Guid>();
        for (var i = 0; i < 3; i++)
        {
            var reply = await SendAsync(bob, channel, $"atsakymas {i}", parent);
            Assert.Equal(parent, reply.GetProperty("parentMessageId").GetGuid());
            replyIds.Add(reply.GetProperty("id").GetGuid());
        }

        var stored = await (await _host.ClientAs(alice).GetAsync($"/api/v1/messages/{parent}")).ReadJsonAsync();
        Assert.Equal(3, stored.GetProperty("replyCount").GetInt32());
        Assert.Equal(JsonValueKind.String, stored.GetProperty("lastReplyAtUtc").ValueKind);

        // Istorija pagal nutylėjimą – tik viršutinis lygis; thread=all – su atsakymais.
        var top = await (await _host.ClientAs(alice).GetAsync($"/api/v1/conversations/{channel}/messages")).ReadJsonAsync();
        Assert.Equal(2, top.GetProperty("items").GetArrayLength());
        var all = await (await _host.ClientAs(alice).GetAsync($"/api/v1/conversations/{channel}/messages?thread=all")).ReadJsonAsync();
        Assert.Equal(5, all.GetProperty("items").GetArrayLength());

        var page1 = await (await _host.ClientAs(alice).GetAsync($"/api/v1/messages/{parent}/replies?limit=2")).ReadJsonAsync();
        Assert.Equal(replyIds.Take(2), page1.GetProperty("items").EnumerateArray().Select(m => m.GetProperty("id").GetGuid()));
        Assert.True(page1.GetProperty("hasMore").GetBoolean());
        var lastSeq = page1.GetProperty("items")[1].GetProperty("seq").GetInt64();
        var page2 = await (await _host.ClientAs(alice).GetAsync($"/api/v1/messages/{parent}/replies?afterSeq={lastSeq}&limit=2")).ReadJsonAsync();
        Assert.Equal([replyIds[2]], page2.GetProperty("items").EnumerateArray().Select(m => m.GetProperty("id").GetGuid()).ToArray());
        Assert.False(page2.GetProperty("hasMore").GetBoolean());

        // message.created įvykis neša parentMessageId.
        var created = await _host.WithDbAsync(db => db.Set<OutboxMessage>()
            .Where(o => o.AggregateId == channel && o.EventType == EventTypes.MessageCreated).ToListAsync());
        Assert.Equal(3, created.Select(o => o.Body.Payload<MessageCreated>()).Count(p => p.ParentMessageId == parent));

        Assert.Equal(HttpStatusCode.BadRequest, (await _host.ClientAs(alice).GetAsync($"/api/v1/messages/{parent}/replies?limit=0")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _host.ClientAs(alice).GetAsync($"/api/v1/messages/{Guid.NewGuid()}/replies")).StatusCode);
        var outsider = await _host.UserAsync("Eve");
        Assert.Equal(HttpStatusCode.Forbidden, (await _host.ClientAs(outsider).GetAsync($"/api/v1/messages/{parent}/replies")).StatusCode);
    }

    [Fact]
    public async Task Invalid_parents_are_rejected_with_422()
    {
        var (alice, bob, workspace, channel) = await SetupAsync();
        var parent = (await SendAsync(alice, channel, "Gija")).GetProperty("id").GetGuid();
        var reply = (await SendAsync(bob, channel, "atsakymas", parent)).GetProperty("id").GetGuid();
        var other = await _host.ChannelAsync(workspace, ChannelVisibility.Public, alice, bob);
        var deleted = (await SendAsync(alice, channel, "trinsiu")).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await _host.ClientAs(alice).DeleteAsync($"/api/v1/messages/{deleted}")).StatusCode);

        foreach (var (conversation, bad) in new[] { (channel, reply), (other, parent), (channel, Guid.NewGuid()), (channel, deleted) })
        {
            var response = await PostAsync(bob, conversation, "x", bad);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
            Assert.Contains((await response.ReadErrorAsync()).FieldErrors!, f => f.Field == "parentMessageId");
        }

        // Atmesti bandymai nepakeitė tėvo ir neužėmė seq.
        var stored = await _host.WithDbAsync(db => db.Messages.SingleAsync(m => m.Id == parent));
        Assert.Equal(1, stored.ReplyCount);
        Assert.Equal(3, await _host.WithDbAsync(db => db.Conversations.Where(c => c.Id == channel).Select(c => c.LastSeq).SingleAsync()));
    }

    [Fact]
    public async Task Reactions_are_idempotent_and_emit_events_only_on_change()
    {
        var (alice, bob, _, channel) = await SetupAsync();
        var id = (await SendAsync(alice, channel, "Reaguokit")).GetProperty("id").GetGuid();

        var first = await ReactAsync(bob, id, "thumbs_up");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var summary = await first.ReadJsonAsync();
        var item = Assert.Single(summary.EnumerateArray());
        Assert.Equal("thumbs_up", item.GetProperty("emoji").GetString());
        Assert.Equal(1, item.GetProperty("count").GetInt32());
        Assert.True(item.GetProperty("reactedByMe").GetBoolean());

        // Pakartotas PUT – tas pats atsakymas, be naujo įvykio.
        Assert.Equal(1, (await (await ReactAsync(bob, id, "thumbs_up")).ReadJsonAsync())[0].GetProperty("count").GetInt32());
        var aliceView = await (await ReactAsync(alice, id, "thumbs_up")).ReadJsonAsync();
        Assert.Equal(2, aliceView[0].GetProperty("count").GetInt32());
        await ReactAsync(alice, id, "heart");

        var events = await ReactionEventsAsync(channel);
        Assert.Equal(3, events.Count);
        Assert.True(events.All(e => e.Added));
        Assert.Equal(new Dictionary<string, int> { ["thumbs_up"] = 2, ["heart"] = 1 }, events[^1].Counts);

        Assert.Equal(HttpStatusCode.NoContent, (await UnreactAsync(bob, id, "thumbs_up")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await UnreactAsync(bob, id, "thumbs_up")).StatusCode);
        events = await ReactionEventsAsync(channel);
        Assert.Equal(4, events.Count);
        Assert.False(events[^1].Added);
        Assert.Equal(bob, events[^1].UserId);
        Assert.Equal(new Dictionary<string, int> { ["thumbs_up"] = 1, ["heart"] = 1 }, events[^1].Counts);

        var message = await (await _host.ClientAs(bob).GetAsync($"/api/v1/messages/{id}")).ReadJsonAsync();
        var reactions = message.GetProperty("reactions").EnumerateArray().ToDictionary(r => r.GetProperty("emoji").GetString()!);
        Assert.Equal(1, reactions["thumbs_up"].GetProperty("count").GetInt32());
        Assert.False(reactions["thumbs_up"].GetProperty("reactedByMe").GetBoolean());
    }

    [Fact]
    public async Task Reaction_errors_unknown_emoji_access_archived_and_deleted()
    {
        var (alice, bob, _, channel) = await SetupAsync();
        var id = (await SendAsync(alice, channel, "x")).GetProperty("id").GetGuid();

        var unknown = await ReactAsync(bob, id, "not_an_emoji");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unknown.StatusCode);
        Assert.Equal("UNKNOWN_EMOJI", (await unknown.ReadErrorAsync()).Code);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await UnreactAsync(bob, id, "not_an_emoji")).StatusCode);

        var outsider = await _host.UserAsync("Eve");
        Assert.Equal(HttpStatusCode.Forbidden, (await ReactAsync(outsider, id, "heart")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ReactAsync(bob, Guid.NewGuid(), "heart")).StatusCode);

        await ReactAsync(bob, id, "heart");
        Assert.Equal(HttpStatusCode.NoContent, (await _host.ClientAs(alice).DeleteAsync($"/api/v1/messages/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ReactAsync(bob, id, "fire")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await UnreactAsync(bob, id, "heart")).StatusCode);

        var live = (await SendAsync(alice, channel, "prieš archyvą")).GetProperty("id").GetGuid();
        await _host.ArchiveChannelAsync(channel);
        var archived = await ReactAsync(bob, live, "heart");
        Assert.Equal(HttpStatusCode.Forbidden, archived.StatusCode);
        Assert.Equal("CHANNEL_ARCHIVED", (await archived.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task Reaction_change_reaches_websocket_subscribers()
    {
        var (alice, bob, workspace, channel) = await SetupAsync();
        await using var aliceWs = await _host.ConnectWsAsync(alice);
        await aliceWs.ReceiveAsync("session.ready");
        await aliceWs.SendAsync("workspace.select", new { workspaceId = workspace });
        await aliceWs.ReceiveAsync("workspace.selected");

        var id = (await SendAsync(alice, channel, "x")).GetProperty("id").GetGuid();
        await ReactAsync(bob, id, "tada");

        var dispatcher = _host.Factory.Services.GetRequiredService<LiveEventDispatcher>();
        var outbox = await _host.WithDbAsync(db => db.Set<OutboxMessage>()
            .Where(o => o.AggregateId == channel && o.EventType == EventTypes.ReactionChanged).ToListAsync());
        await dispatcher.DispatchAsync(JsonSerializer.Deserialize<EventEnvelope>(Assert.Single(outbox).Body, SynqJson.Options)!);

        var frame = (await aliceWs.ReceiveAsync("reaction.changed")).GetProperty("payload");
        Assert.Equal(id, frame.GetProperty("messageId").GetGuid());
        var reaction = Assert.Single(frame.GetProperty("reactions").EnumerateArray());
        Assert.Equal("tada", reaction.GetProperty("emoji").GetString());
        Assert.False(reaction.GetProperty("reactedByMe").GetBoolean());
    }

    [Fact]
    public async Task Concurrent_reactions_emit_each_count_once()
    {
        // Lygiagrečios reakcijos į tą pačią žinutę: kiekvienas reaction.changed turi matyti ankstesnes,
        // kitaip klientai gauna pasenusį skaičių (pvz. du įvykiai su count = 1, nors reakcijų dvi).
        const int users = 12;
        var alice = await _host.UserAsync("Alice");
        var others = new List<Guid>();
        for (var i = 0; i < users - 1; i++)
            others.Add(await _host.UserAsync($"User{i}"));
        var workspace = await _host.WorkspaceAsync(alice, [.. others]);
        var channel = await _host.ChannelAsync(workspace, ChannelVisibility.Public, [alice, .. others]);
        var message = (await SendAsync(alice, channel, "reaguokit")).GetProperty("id").GetGuid();

        var responses = await Task.WhenAll(new[] { alice }.Concat(others).Select(u => ReactAsync(u, message, "thumbs_up")));
        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));

        var counts = (await ReactionEventsAsync(channel)).Select(e => e.Counts["thumbs_up"]).Order().ToList();
        Assert.Equal(Enumerable.Range(1, users), counts);

        // Ir atgal: lygiagretūs atšaukimai.
        await Task.WhenAll(others.Select(u => UnreactAsync(u, message, "thumbs_up")));
        var removals = (await ReactionEventsAsync(channel)).Where(e => !e.Added)
            .Select(e => e.Counts.GetValueOrDefault("thumbs_up")).Order().ToList();
        Assert.Equal(Enumerable.Range(1, users - 1), removals);
    }

    [Fact]
    public async Task Concurrent_replies_count_every_reply_and_repeated_reaction_is_idempotent()
    {
        var (alice, bob, _, channel) = await SetupAsync();
        var parent = (await SendAsync(alice, channel, "gija")).GetProperty("id").GetGuid();

        const int replies = 15;
        var responses = await Task.WhenAll(Enumerable.Range(0, replies)
            .Select(i => PostAsync(i % 2 == 0 ? alice : bob, channel, $"atsakymas {i}", parent)));
        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));

        var stored = await _host.WithDbAsync(db => db.Messages.AsNoTracking().SingleAsync(m => m.Id == parent));
        Assert.Equal(replies, stored.ReplyCount);
        Assert.NotNull(stored.LastReplyAtUtc);

        // Ta pati reakcija lygiagrečiai kelis kartus: viena eilutė ir vienas įvykis.
        var reacts = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => ReactAsync(bob, parent, "tada")));
        Assert.All(reacts, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(1, await _host.WithDbAsync(db => db.Reactions.CountAsync(r => r.MessageId == parent)));
        Assert.Single(await ReactionEventsAsync(channel));
    }
}
