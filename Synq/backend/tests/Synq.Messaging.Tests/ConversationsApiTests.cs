using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Synq.Common.Contracts;
using Synq.Common.Events;
using Synq.Common.Events.Outbox;
using Synq.Common.Events.Payloads;
using Synq.Common.Json;
using Synq.TestKit;

namespace Synq.Messaging.Tests;

/// <summary>R-04: pokalbių sąrašas su neperskaitytais, DM / grupės, kanalų pokalbiai iš įvykių, vidiniai endpoint'ai.</summary>
[Collection(InfrastructureCollection.Name)]
public sealed class ConversationsApiTests(InfrastructureFixture infra) : IAsyncLifetime
{
    private readonly MessagingHost _host = new(infra, rateLimit: false);

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private static async Task<JsonElement> CreateAsync(HttpClient client, Guid workspace, HttpStatusCode expected, params Guid[] participants)
    {
        var response = await client.PostJsonAsync($"/api/v1/workspaces/{workspace}/conversations", new { participantUserIds = participants });
        Assert.Equal(expected, response.StatusCode);
        return await response.ReadJsonAsync();
    }

    private static async Task SendAsync(HttpClient client, Guid conversation, string text)
    {
        var response = await client.PostJsonAsync($"/api/v1/conversations/{conversation}/messages", new { clientRequestId = Guid.NewGuid(), text });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private async Task<List<OutboxMessage>> OutboxAsync(Guid aggregateId, string eventType) =>
        await _host.WithDbAsync(db => db.Set<OutboxMessage>().Where(o => o.AggregateId == aggregateId && o.EventType == eventType).ToListAsync());

    [Fact]
    public async Task Direct_conversation_is_unique_per_pair_and_returns_existing_with_200()
    {
        var alice = await _host.UserAsync("Alice");
        var bob = await _host.UserAsync("Bob");
        var workspace = await _host.WorkspaceAsync(alice, bob);

        var created = await CreateAsync(_host.ClientAs(alice), workspace, HttpStatusCode.Created, bob);
        var id = created.GetProperty("id").GetGuid();
        Assert.Equal("DIRECT", created.GetProperty("type").GetString());
        Assert.Equal("Bob", created.GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, created.GetProperty("channelId").ValueKind);
        Assert.False(created.TryGetProperty("archived", out _));
        Assert.Equal(2, created.GetProperty("participants").GetArrayLength());
        Assert.Equal(0, created.GetProperty("latestSeq").GetInt64());

        // Ta pati pora iš kitos pusės (ir su savimi sąraše) → 200 su tuo pačiu pokalbiu.
        var again = await CreateAsync(_host.ClientAs(bob), workspace, HttpStatusCode.OK, alice, bob);
        Assert.Equal(id, again.GetProperty("id").GetGuid());
        Assert.Equal("Alice", again.GetProperty("name").GetString());

        var evt = Assert.Single(await OutboxAsync(id, EventTypes.ConversationCreated));
        var payload = JsonSerializer.Deserialize<EventEnvelope>(evt.Body, SynqJson.Options)!.PayloadAs<ConversationCreated>();
        Assert.Equal(ConversationType.Direct, payload.Type);
        Assert.Equal(new[] { alice, bob }.Order(), payload.ParticipantUserIds.Order());
    }

    [Fact]
    public async Task Removed_and_rejoined_member_can_write_to_the_existing_direct_conversation()
    {
        var alice = await _host.UserAsync("Alice");
        var bob = await _host.UserAsync("Bob");
        var workspace = await _host.WorkspaceAsync(alice, bob);
        var dm = (await CreateAsync(_host.ClientAs(alice), workspace, HttpStatusCode.Created, bob)).GetProperty("id").GetGuid();
        var first = await _host.ClientAs(alice).PostJsonAsync($"/api/v1/conversations/{dm}/messages", new { clientRequestId = Guid.NewGuid(), text = "Labas" });
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        await _host.RemoveMemberAsync(workspace, bob);
        await _host.AddMemberAsync(workspace, bob);

        // Tas pats DM (200), Bob vėl dalyvis: gali rašyti, o sena žinutė jam ne „neperskaityta“.
        var again = await CreateAsync(_host.ClientAs(bob), workspace, HttpStatusCode.OK, alice);
        Assert.Equal(dm, again.GetProperty("id").GetGuid());
        Assert.Equal(0, again.GetProperty("unreadCount").GetInt32());
        var reply = await _host.ClientAs(bob).PostJsonAsync($"/api/v1/conversations/{dm}/messages", new { clientRequestId = Guid.NewGuid(), text = "Grįžau" });
        Assert.Equal(HttpStatusCode.Created, reply.StatusCode);

        // Pakartotinis kūrimas dublių nesukuria; conversation.created grįžusiam – kad WS jį prenumeruotų.
        await CreateAsync(_host.ClientAs(alice), workspace, HttpStatusCode.OK, bob);
        Assert.Equal(2, await _host.WithDbAsync(db => db.Participants.CountAsync(p => p.ConversationId == dm)));
        var events = await OutboxAsync(dm, EventTypes.ConversationCreated);
        Assert.Equal(2, events.Count);
        var restored = events.Select(e => JsonSerializer.Deserialize<EventEnvelope>(e.Body, SynqJson.Options)!.PayloadAs<ConversationCreated>())
            .OrderBy(p => p.ParticipantUserIds.Count).First();
        Assert.Equal([bob], restored.ParticipantUserIds);
    }

    [Fact]
    public async Task Concurrent_direct_creation_returns_one_conversation()
    {
        var alice = await _host.UserAsync("Alice");
        var bob = await _host.UserAsync("Bob");
        var workspace = await _host.WorkspaceAsync(alice, bob);

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(i =>
            (i % 2 == 0 ? _host.ClientAs(alice) : _host.ClientAs(bob))
                .PostJsonAsync($"/api/v1/workspaces/{workspace}/conversations", new { participantUserIds = new[] { i % 2 == 0 ? bob : alice } })));

        Assert.All(responses, r => Assert.True(r.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK, r.StatusCode.ToString()));
        var ids = await Task.WhenAll(responses.Select(async r => (await r.ReadJsonAsync()).GetProperty("id").GetGuid()));
        Assert.Single(ids.Distinct());
        Assert.Equal(1, await _host.WithDbAsync(db => db.Conversations.CountAsync(c => c.WorkspaceId == workspace)));
    }

    [Fact]
    public async Task Group_validation_and_non_members()
    {
        var alice = await _host.UserAsync("Alice");
        var bob = await _host.UserAsync("Bob");
        var carol = await _host.UserAsync("Carol");
        var eve = await _host.UserAsync("Eve");
        var workspace = await _host.WorkspaceAsync(alice, bob, carol);
        var client = _host.ClientAs(alice);

        var group = await CreateAsync(client, workspace, HttpStatusCode.Created, bob, carol);
        Assert.Equal("GROUP", group.GetProperty("type").GetString());
        Assert.Equal("Bob, Carol", group.GetProperty("name").GetString());
        Assert.Equal(3, group.GetProperty("participants").GetArrayLength());
        // Grupė su tais pačiais žmonėmis – visada nauja.
        Assert.NotEqual(group.GetProperty("id").GetGuid(),
            (await CreateAsync(client, workspace, HttpStatusCode.Created, bob, carol)).GetProperty("id").GetGuid());

        var notMember = await client.PostJsonAsync($"/api/v1/workspaces/{workspace}/conversations", new { participantUserIds = new[] { bob, eve } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, notMember.StatusCode);
        Assert.Equal("NOT_A_MEMBER", (await notMember.ReadErrorAsync()).Code);

        foreach (var body in new object[]
                 {
                     new { participantUserIds = Array.Empty<Guid>() },
                     new { participantUserIds = new[] { alice } },
                     new { participantUserIds = new[] { bob, bob } },
                     new { participantUserIds = Enumerable.Range(0, 20).Select(_ => Guid.NewGuid()).ToArray() },
                     new { },
                 })
        {
            var response = await client.PostJsonAsync($"/api/v1/workspaces/{workspace}/conversations", body);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
            var error = await response.ReadErrorAsync();
            Assert.Equal("VALIDATION_FAILED", error.Code);
            Assert.Equal("participantUserIds", Assert.Single(error.FieldErrors!).Field);
        }

        // Ne workspace narys negali kurti → 403.
        Assert.Equal(HttpStatusCode.Forbidden,
            (await _host.ClientAs(eve).PostJsonAsync($"/api/v1/workspaces/{workspace}/conversations", new { participantUserIds = new[] { alice } })).StatusCode);
    }

    [Fact]
    public async Task Removal_already_projected_blocks_conversation_even_if_access_check_passed()
    {
        var alice = await _host.UserAsync("Alice");
        var bob = await _host.UserAsync("Bob");
        var carol = await _host.UserAsync("Carol");
        var workspace = await _host.WorkspaceAsync(alice, bob, carol);

        // Workspace atsakymas dar "senas" (leidžia), bet workspace.member-removed Messaging'e jau pritaikytas.
        await _host.ApplyEventAsync(EventTypes.WorkspaceMemberRemoved, workspace, workspace, new MembershipChanged(carol, null, 100));

        var response = await _host.ClientAs(alice).PostJsonAsync($"/api/v1/workspaces/{workspace}/conversations", new { participantUserIds = new[] { bob, carol } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("NOT_A_MEMBER", (await response.ReadErrorAsync()).Code);
        Assert.False(await _host.WithDbAsync(db => db.Participants.AnyAsync(p => p.UserId == carol)));
    }

    [Fact]
    public async Task List_shows_my_conversations_with_unread_and_mentions()
    {
        var alice = await _host.UserAsync("Alice");
        var bob = await _host.UserAsync("Bob");
        var carol = await _host.UserAsync("Carol");
        var workspace = await _host.WorkspaceAsync(alice, bob, carol);
        var channel = await _host.ChannelAsync(workspace, ChannelVisibility.Public, alice, bob);
        var otherChannel = await _host.ChannelAsync(workspace, ChannelVisibility.Public, carol);
        var dm = (await CreateAsync(_host.ClientAs(alice), workspace, HttpStatusCode.Created, bob)).GetProperty("id").GetGuid();

        await SendAsync(_host.ClientAs(bob), channel, "labas");
        await SendAsync(_host.ClientAs(bob), channel, $"<@{alice}> pažiūrėk");
        await SendAsync(_host.ClientAs(alice), channel, "mano pačios");
        await SendAsync(_host.ClientAs(bob), dm, "dm");

        var response = await _host.ClientAs(alice).GetAsync($"/api/v1/workspaces/{workspace}/conversations");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await response.ReadJsonAsync();
        Assert.Equal(2, page.GetProperty("total").GetInt32());
        Assert.Equal(0, page.GetProperty("offset").GetInt32());
        Assert.Equal(50, page.GetProperty("limit").GetInt32());
        var items = page.GetProperty("items").EnumerateArray().ToList();

        // Numatyta -lastMessageAtUtc: DM paskutinis gavo žinutę.
        Assert.Equal(dm, items[0].GetProperty("id").GetGuid());
        Assert.Equal(1, items[0].GetProperty("unreadCount").GetInt32());

        var ch = items[1];
        Assert.Equal(channel, ch.GetProperty("id").GetGuid());
        Assert.Equal(channel, ch.GetProperty("channelId").GetGuid());
        Assert.Equal("CHANNEL", ch.GetProperty("type").GetString());
        Assert.False(ch.GetProperty("archived").GetBoolean());
        Assert.False(ch.TryGetProperty("participants", out _));
        Assert.Equal(3, ch.GetProperty("latestSeq").GetInt64());
        Assert.Equal(0, ch.GetProperty("lastReadSeq").GetInt64());
        Assert.Equal(2, ch.GetProperty("unreadCount").GetInt32());   // savos žinutės neskaičiuojamos
        Assert.Equal(1, ch.GetProperty("mentionCount").GetInt32());
        Assert.DoesNotContain(items, i => i.GetProperty("id").GetGuid() == otherChannel);

        var channelsOnly = await (await _host.ClientAs(alice).GetAsync($"/api/v1/workspaces/{workspace}/conversations?type=CHANNEL")).ReadJsonAsync();
        Assert.Equal(1, channelsOnly.GetProperty("total").GetInt32());

        var byName = await (await _host.ClientAs(alice).GetAsync($"/api/v1/workspaces/{workspace}/conversations?sort=name&limit=1&offset=1")).ReadJsonAsync();
        Assert.Equal(2, byName.GetProperty("total").GetInt32());
        Assert.Equal(1, byName.GetProperty("items").GetArrayLength());
        // „Bob“ < „general-…“
        Assert.Equal(channel, byName.GetProperty("items")[0].GetProperty("id").GetGuid());

        foreach (var bad in new[] { "?type=FOO", "?sort=createdAtUtc", "?limit=0", "?offset=-1" })
            Assert.Equal(HttpStatusCode.BadRequest, (await _host.ClientAs(alice).GetAsync($"/api/v1/workspaces/{workspace}/conversations{bad}")).StatusCode);

        var outsider = await _host.UserAsync("Eve");
        Assert.Equal(HttpStatusCode.Forbidden, (await _host.ClientAs(outsider).GetAsync($"/api/v1/workspaces/{workspace}/conversations")).StatusCode);
    }

    [Fact]
    public async Task Get_conversation_includes_participants_and_checks_access()
    {
        var alice = await _host.UserAsync("Alice");
        var bob = await _host.UserAsync("Bob");
        var carol = await _host.UserAsync("Carol");
        var workspace = await _host.WorkspaceAsync(alice, bob, carol);
        var channel = await _host.ChannelAsync(workspace, ChannelVisibility.Public, alice, bob);
        var dm = (await CreateAsync(_host.ClientAs(alice), workspace, HttpStatusCode.Created, bob)).GetProperty("id").GetGuid();

        var got = await (await _host.ClientAs(bob).GetAsync($"/api/v1/conversations/{channel}")).ReadJsonAsync();
        Assert.Equal(2, got.GetProperty("participants").GetArrayLength());
        Assert.Contains(got.GetProperty("participants").EnumerateArray(), p => p.GetProperty("displayName").GetString() == "Alice");

        // Carol mato viešą kanalą (narė), bet ne svetimą DM.
        Assert.Equal(HttpStatusCode.OK, (await _host.ClientAs(carol).GetAsync($"/api/v1/conversations/{channel}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _host.ClientAs(carol).GetAsync($"/api/v1/conversations/{dm}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await _host.ClientAs(carol).PostJsonAsync($"/api/v1/conversations/{dm}/messages", new { clientRequestId = Guid.NewGuid(), text = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _host.ClientAs(alice).GetAsync($"/api/v1/conversations/{Guid.NewGuid()}")).StatusCode);

        // DM nepriklauso nuo Workspace pasiekiamumo.
        _host.Access.Down = true;
        Assert.Equal(HttpStatusCode.OK, (await _host.ClientAs(bob).GetAsync($"/api/v1/conversations/{dm}")).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await _host.ClientAs(bob).GetAsync($"/api/v1/conversations/{channel}")).StatusCode);
        _host.Access.Down = false;
    }

    [Fact]
    public async Task Channel_events_emit_conversation_created_for_creation_and_joins()
    {
        var alice = await _host.UserAsync("Alice");
        var bob = await _host.UserAsync("Bob");
        var workspace = await _host.WorkspaceAsync(alice, bob);
        var channel = await _host.ChannelAsync(workspace, ChannelVisibility.Public, alice, bob);

        var events = (await OutboxAsync(channel, EventTypes.ConversationCreated))
            .Select(o => JsonSerializer.Deserialize<EventEnvelope>(o.Body, SynqJson.Options)!.PayloadAs<ConversationCreated>())
            .ToList();
        Assert.Equal(2, events.Count);
        Assert.Contains(events, e => e.ParticipantUserIds.SequenceEqual([alice]));   // channel.created
        Assert.Contains(events, e => e.ParticipantUserIds.SequenceEqual([bob]));     // Bob prisijungė
        Assert.All(events, e => Assert.Equal(ConversationType.Channel, e.Type));

        // Bob dabar mato kanalą savo sąraše.
        var list = await (await _host.ClientAs(bob).GetAsync($"/api/v1/workspaces/{workspace}/conversations")).ReadJsonAsync();
        Assert.Contains(list.GetProperty("items").EnumerateArray(), i => i.GetProperty("id").GetGuid() == channel);
    }

    [Fact]
    public async Task Internal_endpoints_require_token_and_answer_access_and_ids()
    {
        var alice = await _host.UserAsync("Alice");
        var bob = await _host.UserAsync("Bob");
        var carol = await _host.UserAsync("Carol");
        var workspace = await _host.WorkspaceAsync(alice, bob, carol);
        var channel = await _host.ChannelAsync(workspace, ChannelVisibility.Public, alice);
        var dm = (await CreateAsync(_host.ClientAs(alice), workspace, HttpStatusCode.Created, bob)).GetProperty("id").GetGuid();
        var group = (await CreateAsync(_host.ClientAs(alice), workspace, HttpStatusCode.Created, bob, carol)).GetProperty("id").GetGuid();

        var noToken = await _host.Factory.CreateClient().GetAsync($"/internal/v1/conversations/{dm}/access?userId={alice}");
        Assert.Equal(HttpStatusCode.Unauthorized, noToken.StatusCode);

        var client = _host.InternalClient();
        async Task<(bool Read, bool Write)> AccessAsync(Guid conversation, Guid user)
        {
            var body = await (await client.GetAsync($"/internal/v1/conversations/{conversation}/access?userId={user}")).ReadJsonAsync();
            return (body.GetProperty("canRead").GetBoolean(), body.GetProperty("canWrite").GetBoolean());
        }

        Assert.Equal((true, true), await AccessAsync(dm, bob));
        Assert.Equal((false, false), await AccessAsync(dm, carol));
        Assert.Equal((true, true), await AccessAsync(channel, alice));
        Assert.Equal((true, false), await AccessAsync(channel, carol));       // viešas, bet ne dalyvė
        Assert.Equal((false, false), await AccessAsync(Guid.NewGuid(), alice));

        _host.Access.Down = true;
        Assert.Equal(HttpStatusCode.ServiceUnavailable,
            (await client.GetAsync($"/internal/v1/conversations/{channel}/access?userId={alice}")).StatusCode);
        _host.Access.Down = false;

        var ids = await (await client.GetAsync($"/internal/v1/workspaces/{workspace}/users/{bob}/conversation-ids")).ReadJsonAsync();
        Assert.Equal(new[] { dm, group }.Order(), ids.GetProperty("conversationIds").EnumerateArray().Select(e => e.GetGuid()).Order());
    }
}
