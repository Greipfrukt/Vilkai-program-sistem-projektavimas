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

/// <summary>R-02 siuntimas ir R-03 istorija prieš tikrą Postgres/Redis.</summary>
[Collection(InfrastructureCollection.Name)]
public sealed class MessagesApiTests(InfrastructureFixture infra) : IAsyncLifetime
{
    private readonly MessagingHost _host = new(infra);

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private async Task<(Guid Alice, Guid Bob, Guid Workspace, Guid Channel)> ChannelWithAliceAndBobAsync()
    {
        var alice = await _host.UserAsync("Alice");
        var bob = await _host.UserAsync("Bob");
        var workspace = await _host.WorkspaceAsync(alice, bob);
        var channel = await _host.ChannelAsync(workspace, ChannelVisibility.Public, alice, bob);
        return (alice, bob, workspace, channel);
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, Guid conversationId, string text, Guid? clientRequestId = null) =>
        client.PostJsonAsync($"/api/v1/conversations/{conversationId}/messages",
            new { clientRequestId = clientRequestId ?? Guid.NewGuid(), text });

    [Fact]
    public async Task Send_returns_201_with_seq_and_writes_message_created_to_outbox()
    {
        var (alice, bob, workspace, channel) = await ChannelWithAliceAndBobAsync();
        var client = _host.ClientAs(alice);

        var response = await SendAsync(client, channel, "  Labas, komanda!  ");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var message = await response.ReadJsonAsync();
        var id = message.GetProperty("id").GetGuid();
        Assert.Equal($"/api/v1/messages/{id}", response.Headers.Location?.ToString());
        Assert.Equal(1, message.GetProperty("seq").GetInt64());
        Assert.Equal("Labas, komanda!", message.GetProperty("text").GetString());
        Assert.Equal("USER", message.GetProperty("kind").GetString());
        Assert.Equal("Alice", message.GetProperty("sender").GetProperty("displayName").GetString());
        Assert.Equal(0, message.GetProperty("editVersion").GetInt32());
        Assert.False(message.GetProperty("deleted").GetBoolean());
        Assert.Equal(0, message.GetProperty("attachments").GetArrayLength());
        Assert.Equal(0, message.GetProperty("reactions").GetArrayLength());
        Assert.Matches(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z$", message.GetProperty("createdAtUtc").GetString());

        var outbox = await _host.WithDbAsync(db => db.Set<OutboxMessage>().Where(o => o.AggregateId == channel && o.EventType == EventTypes.MessageCreated).ToListAsync());
        var evt = Assert.Single(outbox);
        Assert.Equal(EventTypes.MessageCreated, evt.EventType);
        Assert.Equal(workspace, evt.WorkspaceId);
        var envelope = JsonSerializer.Deserialize<EventEnvelope>(evt.Body, SynqJson.Options)!;
        var payload = envelope.PayloadAs<MessageCreated>();
        Assert.Equal(id, payload.Id);
        Assert.Equal(1, payload.Seq);
        Assert.Equal(new[] { alice, bob }.Order(), payload.ParticipantUserIds.Order());
    }

    [Fact]
    public async Task Repeated_clientRequestId_returns_200_original_and_no_new_event()
    {
        var (alice, _, _, channel) = await ChannelWithAliceAndBobAsync();
        var client = _host.ClientAs(alice);
        var requestId = Guid.NewGuid();

        var first = await SendAsync(client, channel, "Vienas kartas", requestId);
        var second = await SendAsync(client, channel, "Vienas kartas (retry)", requestId);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var a = await first.ReadJsonAsync();
        var b = await second.ReadJsonAsync();
        Assert.Equal(a.GetProperty("id").GetGuid(), b.GetProperty("id").GetGuid());
        Assert.Equal("Vienas kartas", b.GetProperty("text").GetString());
        Assert.Equal(requestId, b.GetProperty("clientRequestId").GetGuid());

        Assert.Equal(1, await _host.WithDbAsync(db => db.Messages.CountAsync(m => m.ConversationId == channel)));
        Assert.Equal(1, await _host.WithDbAsync(db => db.Set<OutboxMessage>().CountAsync(o => o.AggregateId == channel && o.EventType == EventTypes.MessageCreated)));
    }

    [Fact]
    public async Task Fifty_parallel_sends_get_gapless_seq_and_parallel_retries_create_one_record()
    {
        await using var host = new MessagingHost(infra, rateLimit: false);
        var alice = await host.UserAsync("Alice");
        var bob = await host.UserAsync("Bob");
        var workspace = await host.WorkspaceAsync(alice, bob);
        var channel = await host.ChannelAsync(workspace, ChannelVisibility.Public, alice, bob);
        var aliceClient = host.ClientAs(alice);
        var bobClient = host.ClientAs(bob);

        var sends = Enumerable.Range(0, 50)
            .Select(i => SendAsync(i % 2 == 0 ? aliceClient : bobClient, channel, $"Žinutė {i}"))
            .ToList();
        var responses = await Task.WhenAll(sends);
        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));

        var seqs = (await host.WithDbAsync(db => db.Messages.Where(m => m.ConversationId == channel).Select(m => m.Seq).ToListAsync()))
            .Order().ToList();
        Assert.Equal(Enumerable.Range(1, 50).Select(i => (long)i), seqs);
        Assert.Equal(50, await host.WithDbAsync(db => db.Conversations.Where(c => c.Id == channel).Select(c => c.LastSeq).SingleAsync()));

        // 10 lygiagrečių to paties clientRequestId pakartojimų → vienas įrašas, visi gauna tą pačią žinutę.
        var requestId = Guid.NewGuid();
        var retries = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => SendAsync(aliceClient, channel, "Retry", requestId)));
        Assert.All(retries, r => Assert.True(r.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK, r.StatusCode.ToString()));
        Assert.Single(retries, r => r.StatusCode == HttpStatusCode.Created);
        var ids = await Task.WhenAll(retries.Select(async r => (await r.ReadJsonAsync()).GetProperty("id").GetGuid()));
        Assert.Single(ids.Distinct());
        Assert.Equal(51, await host.WithDbAsync(db => db.Messages.CountAsync(m => m.ConversationId == channel)));
        Assert.Equal(51, await host.WithDbAsync(db => db.Set<OutboxMessage>().CountAsync(o => o.AggregateId == channel && o.EventType == EventTypes.MessageCreated)));
    }

    [Theory]
    [InlineData("", "text", "REQUIRED")]
    [InlineData("   ", "text", "REQUIRED")]
    public async Task Empty_text_is_422(string text, string field, string code)
    {
        var (alice, _, _, channel) = await ChannelWithAliceAndBobAsync();
        var response = await SendAsync(_host.ClientAs(alice), channel, text);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var error = await response.ReadErrorAsync();
        Assert.Equal("VALIDATION_FAILED", error.Code);
        Assert.Contains(error.FieldErrors!, f => f.Field == field && f.Code == code);
    }

    [Fact]
    public async Task Text_length_is_counted_in_code_points_after_trim()
    {
        var (alice, _, _, channel) = await ChannelWithAliceAndBobAsync();
        var client = _host.ClientAs(alice);

        // 4000 emoji = 8000 UTF-16 simbolių, bet 4000 kodo taškų → leidžiama.
        var ok = await SendAsync(client, channel, "  " + string.Concat(Enumerable.Repeat("😀", 4000)) + "  ");
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);

        var tooLong = await SendAsync(client, channel, new string('a', 4001));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, tooLong.StatusCode);
        Assert.Contains((await tooLong.ReadErrorAsync()).FieldErrors!, f => f.Field == "text" && f.Code == "TOO_LONG");
    }

    [Fact]
    public async Task Attachments_and_missing_clientRequestId_are_422()
    {
        var (alice, _, _, channel) = await ChannelWithAliceAndBobAsync();
        var client = _host.ClientAs(alice);

        var attachments = await client.PostJsonAsync($"/api/v1/conversations/{channel}/messages",
            new { clientRequestId = Guid.NewGuid(), text = "failas", attachmentIds = new[] { Guid.NewGuid() } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, attachments.StatusCode);
        Assert.Contains((await attachments.ReadErrorAsync()).FieldErrors!, f => f.Field == "attachmentIds");

        var noId = await client.PostJsonAsync($"/api/v1/conversations/{channel}/messages", new { text = "be id" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, noId.StatusCode);
        Assert.Contains((await noId.ReadErrorAsync()).FieldErrors!, f => f.Field == "clientRequestId" && f.Code == "REQUIRED");

        var badJson = await client.PostAsync($"/api/v1/conversations/{channel}/messages",
            new StringContent("{not json", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, badJson.StatusCode);
    }

    [Fact]
    public async Task Mentions_keep_only_workspace_members()
    {
        var (alice, bob, _, channel) = await ChannelWithAliceAndBobAsync();
        var stranger = await _host.UserAsync("Eve");

        var response = await SendAsync(_host.ClientAs(alice), channel, $"Sveiki <@{bob}> ir <@{stranger}> ir vėl <@{bob}>");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var mentioned = (await response.ReadJsonAsync()).GetProperty("mentionedUserIds").EnumerateArray().Select(e => e.GetGuid()).ToList();
        Assert.Equal([bob], mentioned);
    }

    [Fact]
    public async Task Twenty_first_message_in_ten_seconds_is_429_with_retry_after()
    {
        var (alice, bob, _, channel) = await ChannelWithAliceAndBobAsync();
        var client = _host.ClientAs(alice);

        for (var i = 0; i < 20; i++)
            Assert.Equal(HttpStatusCode.Created, (await SendAsync(client, channel, $"#{i}")).StatusCode);

        var limited = await SendAsync(client, channel, "per daug");
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("RATE_LIMITED", (await limited.ReadErrorAsync()).Code);
        var retryAfter = int.Parse(limited.Headers.GetValues("Retry-After").Single());
        Assert.InRange(retryAfter, 1, 10);

        // Limitas – vienam vartotojui: Bob vis dar gali rašyti.
        Assert.Equal(HttpStatusCode.Created, (await SendAsync(_host.ClientAs(bob), channel, "aš galiu")).StatusCode);
    }

    [Fact]
    public async Task Access_rules_404_403_archived_and_fail_closed()
    {
        var (alice, bob, workspace, channel) = await ChannelWithAliceAndBobAsync();
        var carol = await _host.UserAsync("Carol");
        await _host.AddMemberAsync(workspace, carol);
        var outsider = await _host.UserAsync("Eve");

        // Nežinomas pokalbis → 404.
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(_host.ClientAs(alice), Guid.NewGuid(), "x")).StatusCode);

        // Carol – narė, bet ne kanalo dalyvė: skaityti viešą gali, rašyti – ne.
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(_host.ClientAs(carol), channel, "x")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _host.ClientAs(carol).GetAsync($"/api/v1/conversations/{channel}/messages")).StatusCode);

        // Ne narys → 403 ir skaitant.
        Assert.Equal(HttpStatusCode.Forbidden, (await _host.ClientAs(outsider).GetAsync($"/api/v1/conversations/{channel}/messages")).StatusCode);

        // Privatus kanalas: ne dalyvis negali skaityti.
        var privateChannel = await _host.ChannelAsync(workspace, ChannelVisibility.Private, alice);
        Assert.Equal(HttpStatusCode.Forbidden, (await _host.ClientAs(bob).GetAsync($"/api/v1/conversations/{privateChannel}/messages")).StatusCode);

        // Workspace nepasiekiamas → 503 + Retry-After, niekada „leidžiama“.
        _host.Access.Down = true;
        var down = await SendAsync(_host.ClientAs(alice), channel, "x");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, down.StatusCode);
        Assert.Equal("DEPENDENCY_UNAVAILABLE", (await down.ReadErrorAsync()).Code);
        Assert.True(down.Headers.Contains("Retry-After"));
        _host.Access.Down = false;

        // Archyvuotas: dalyvis gauna 403 CHANNEL_ARCHIVED, bet istoriją skaityti gali.
        await _host.ArchiveChannelAsync(channel);
        var archived = await SendAsync(_host.ClientAs(alice), channel, "x");
        Assert.Equal(HttpStatusCode.Forbidden, archived.StatusCode);
        Assert.Equal("CHANNEL_ARCHIVED", (await archived.ReadErrorAsync()).Code);
        Assert.Equal(HttpStatusCode.OK, (await _host.ClientAs(alice).GetAsync($"/api/v1/conversations/{channel}/messages")).StatusCode);
        Assert.True(await _host.WithDbAsync(db => db.Conversations.Where(c => c.Id == channel).Select(c => c.Archived).SingleAsync()));
    }

    [Fact]
    public async Task Without_gateway_identity_is_401()
    {
        var client = _host.Factory.CreateClient();
        var response = await client.GetAsync($"/api/v1/conversations/{Guid.NewGuid()}/messages");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("AUTH_REQUIRED", (await response.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task History_pages_by_seq_in_ascending_order()
    {
        await using var host = new MessagingHost(infra, rateLimit: false);
        var alice = await host.UserAsync("Alice");
        var workspace = await host.WorkspaceAsync(alice);
        var channel = await host.ChannelAsync(workspace, ChannelVisibility.Public, alice);
        var client = host.ClientAs(alice);
        for (var i = 1; i <= 120; i++)
            Assert.Equal(HttpStatusCode.Created, (await SendAsync(client, channel, $"m{i}")).StatusCode);

        async Task<(long[] Seqs, bool HasMore)> PageAsync(string query)
        {
            var response = await client.GetAsync($"/api/v1/conversations/{channel}/messages{query}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.ReadJsonAsync();
            return (body.GetProperty("items").EnumerateArray().Select(m => m.GetProperty("seq").GetInt64()).ToArray(),
                body.GetProperty("hasMore").GetBoolean());
        }

        var newest = await PageAsync("");
        Assert.Equal(Range(71, 120), newest.Seqs);
        Assert.True(newest.HasMore);

        var older = await PageAsync("?beforeSeq=71");
        Assert.Equal(Range(21, 70), older.Seqs);
        Assert.True(older.HasMore);

        var oldest = await PageAsync("?beforeSeq=21&limit=100");
        Assert.Equal(Range(1, 20), oldest.Seqs);
        Assert.False(oldest.HasMore);

        var catchUp = await PageAsync("?afterSeq=100&limit=10");
        Assert.Equal(Range(101, 110), catchUp.Seqs);
        Assert.True(catchUp.HasMore);

        var tail = await PageAsync("?afterSeq=110&thread=all");
        Assert.Equal(Range(111, 120), tail.Seqs);
        Assert.False(tail.HasMore);

        var nothing = await PageAsync("?afterSeq=120");
        Assert.Empty(nothing.Seqs);
        Assert.False(nothing.HasMore);

        foreach (var bad in new[] { "?beforeSeq=5&afterSeq=1", "?limit=0", "?limit=101", "?beforeSeq=0", "?afterSeq=-1", "?thread=nope", "?limit=abc" })
        {
            var response = await client.GetAsync($"/api/v1/conversations/{channel}/messages{bad}");
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{bad} → {response.StatusCode}");
            Assert.Equal("BAD_REQUEST", (await response.ReadErrorAsync()).Code);
        }

        static long[] Range(int from, int to) => Enumerable.Range(from, to - from + 1).Select(i => (long)i).ToArray();
    }

    [Fact]
    public async Task Get_message_checks_access_of_its_conversation()
    {
        var (alice, _, workspace, channel) = await ChannelWithAliceAndBobAsync();
        var privateChannel = await _host.ChannelAsync(workspace, ChannelVisibility.Private, alice);
        var carol = await _host.UserAsync("Carol");
        await _host.AddMemberAsync(workspace, carol);

        var sent = await (await SendAsync(_host.ClientAs(alice), privateChannel, "slaptas")).ReadJsonAsync();
        var id = sent.GetProperty("id").GetGuid();

        var own = await _host.ClientAs(alice).GetAsync($"/api/v1/messages/{id}");
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        Assert.Equal("slaptas", (await own.ReadJsonAsync()).GetProperty("text").GetString());

        var forbidden = await _host.ClientAs(carol).GetAsync($"/api/v1/messages/{id}");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.DoesNotContain("slaptas", await forbidden.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.NotFound, (await _host.ClientAs(alice).GetAsync($"/api/v1/messages/{Guid.NewGuid()}")).StatusCode);
        _ = channel;
    }
}
