using System.Net;
using System.Text.Json;
using Synq.Common.Contracts;
using Synq.Common.Events;
using Synq.Common.Events.Payloads;
using Synq.Common.Http;
using Synq.Search.Api;
using Synq.TestKit;

namespace Synq.Search.Tests;

/// <summary>A-07 (FR-022): indeksas iš įvykių, paieška tik skaitomuose pokalbiuose, filtrai, fragmentai ir klaidos.</summary>
[Collection(InfrastructureCollection.Name)]
public sealed class SearchTests(InfrastructureFixture infra) : IAsyncLifetime
{
    private readonly SearchHost _host = new(infra);

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private static string Url(Guid workspaceId, string query) => $"/api/v1/workspaces/{workspaceId}/search/messages?{query}";

    private async Task<JsonElement> SearchAsync(Guid userId, Guid workspaceId, string query)
    {
        using var response = await _host.ClientAs(userId).GetAsync(Url(workspaceId, query));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadJsonAsync();
    }

    private static List<string> Snippets(JsonElement page) =>
        page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("snippet").GetString()!).ToList();

    [Fact]
    public async Task Finds_only_messages_in_readable_conversations_with_all_terms_case_insensitive()
    {
        var workspace = Guid.NewGuid();
        var ana = await _host.UserAsync("Ana");
        var bob = await _host.UserAsync("Bob");
        var general = await _host.ChannelAsync(workspace, "general");
        var secret = await _host.ChannelAsync(workspace, "secret");
        _host.Grant(workspace, bob, general);

        await _host.MessageAsync(workspace, general, ana, "Ana", "Rytoj ŠVENTĖ biure");
        await _host.MessageAsync(workspace, general, ana, "Ana", "Šventė atšaukta");
        await _host.MessageAsync(workspace, general, ana, "Ana", "Kažkas kito");
        await _host.MessageAsync(workspace, secret, ana, "Ana", "Slapta šventė");

        var page = await SearchAsync(bob, workspace, "q=" + Uri.EscapeDataString("šventė"));
        Assert.Equal(2, page.GetProperty("total").GetInt32());
        Assert.DoesNotContain("Slapta šventė", Snippets(page));

        // Visi žodžiai turi būti žinutėje.
        page = await SearchAsync(bob, workspace, "q=" + Uri.EscapeDataString("šventė biure"));
        Assert.Equal(["Rytoj ŠVENTĖ biure"], Snippets(page));

        var hit = page.GetProperty("items")[0];
        Assert.Equal(general, hit.GetProperty("conversationId").GetGuid());
        Assert.Equal("general", hit.GetProperty("conversationName").GetString());
        Assert.Equal("CHANNEL", hit.GetProperty("conversationType").GetString());
        Assert.Equal(ana, hit.GetProperty("sender").GetProperty("userId").GetGuid());
        Assert.Equal("Ana", hit.GetProperty("sender").GetProperty("displayName").GetString());
        Assert.True(hit.GetProperty("seq").GetInt64() > 0);
        var highlights = hit.GetProperty("highlights").EnumerateArray()
            .Select(h => "Rytoj ŠVENTĖ biure".Substring(h.GetProperty("start").GetInt32(), h.GetProperty("length").GetInt32()))
            .ToList();
        Assert.Equal(["ŠVENTĖ", "biure"], highlights);
    }

    [Fact]
    public async Task Direct_conversation_is_named_after_the_other_participants_and_mentions_are_readable()
    {
        var workspace = Guid.NewGuid();
        var ana = await _host.UserAsync("Ana");
        var bob = await _host.UserAsync("Bob");
        var carol = await _host.UserAsync("Carol");
        var group = await _host.DirectAsync(workspace, ConversationType.Group, ana, bob, carol);
        _host.Grant(workspace, bob, group);

        await _host.MessageAsync(workspace, group, ana, "Ana", $"Labas <@{carol}>, žiūrėk planą");

        var page = await SearchAsync(bob, workspace, "q=Carol");
        var hit = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal("Labas @Carol, žiūrėk planą", hit.GetProperty("snippet").GetString());
        Assert.Equal("Ana, Carol", hit.GetProperty("conversationName").GetString());
        Assert.Equal("GROUP", hit.GetProperty("conversationType").GetString());
    }

    [Fact]
    public async Task Names_missing_from_the_projection_are_asked_from_auth_as_the_sender()
    {
        var workspace = Guid.NewGuid();
        var ana = await _host.UserAsync("Ana");
        var oldUser = Guid.NewGuid();   // užsiregistravo anksčiau nei atsirado search.events
        _host.Directory.Names[oldUser] = "Senbuvis";
        var channel = await _host.ChannelAsync(workspace, "general");
        _host.Grant(workspace, ana, channel);

        await _host.MessageAsync(workspace, channel, ana, "Ana", $"Sveikas <@{oldUser}>");

        Assert.Equal(["Sveikas @Senbuvis"], Snippets(await SearchAsync(ana, workspace, "q=Senbuvis")));
        Assert.Contains((oldUser, ana), _host.Directory.Calls);
        // Įrašytas į projekciją – antrą kartą neklausiama.
        await _host.MessageAsync(workspace, channel, ana, "Ana", $"Dar kartą <@{oldUser}>");
        Assert.Single(_host.Directory.Calls, c => c.User == oldUser);
    }

    [Fact]
    public async Task Conversation_missing_from_projection_is_learned_from_messaging_when_indexing()
    {
        var workspace = Guid.NewGuid();
        var ana = await _host.UserAsync("Ana");
        var bob = await _host.UserAsync("Bob");
        // DM sukurtas anksčiau nei atsirado search.events – conversation.created šis servisas nematė.
        var oldDirect = Guid.CreateVersion7();
        _host.Conversations.Conversations[oldDirect] = new ConversationInfo(
            oldDirect, workspace, ConversationType.Direct, "Bob", [new UserRef(ana, "Ana"), new UserRef(bob, "Bob")]);
        _host.Grant(workspace, bob, oldDirect);

        await _host.MessageAsync(workspace, oldDirect, ana, "Ana", "sena DM žinutė");

        var hit = Assert.Single((await SearchAsync(bob, workspace, "q=sena")).GetProperty("items").EnumerateArray());
        Assert.Equal("DIRECT", hit.GetProperty("conversationType").GetString());
        Assert.Equal("Ana", hit.GetProperty("conversationName").GetString());
        Assert.Equal([(oldDirect, ana)], _host.Conversations.Calls.ToList());
    }

    [Fact]
    public async Task Sender_name_comes_from_auth_when_messaging_does_not_know_it()
    {
        var workspace = Guid.NewGuid();
        var bob = await _host.UserAsync("Bob");
        var oldUser = Guid.NewGuid();   // nėra nei Search, nei Messaging projekcijoje
        _host.Directory.Names[oldUser] = "Alice";
        var channel = await _host.ChannelAsync(workspace, "general");
        _host.Grant(workspace, bob, channel);

        await _host.MessageAsync(workspace, channel, oldUser, "Unknown user", "labas visiems");

        var hit = (await SearchAsync(bob, workspace, "q=labas")).GetProperty("items")[0];
        Assert.Equal("Alice", hit.GetProperty("sender").GetProperty("displayName").GetString());
    }

    [Fact]
    public async Task Conversation_still_unknown_at_query_time_is_asked_as_the_viewer()
    {
        var workspace = Guid.NewGuid();
        var ana = await _host.UserAsync("Ana");
        var bob = await _host.UserAsync("Bob");
        var group = Guid.CreateVersion7();
        _host.Grant(workspace, bob, group);

        // Indeksuojant Messaging nepasiekiamas – žinutė vis tiek indeksuojama.
        _host.Conversations.Unavailable = true;
        await _host.MessageAsync(workspace, group, ana, "Ana", "grupės planas");
        _host.Conversations.Unavailable = false;
        _host.Conversations.Conversations[group] = new ConversationInfo(
            group, workspace, ConversationType.Group, "Ana, Carol", [new UserRef(ana, "Ana"), new UserRef(bob, "Bob"), new UserRef(Guid.NewGuid(), "Carol")]);

        var hit = (await SearchAsync(bob, workspace, "q=planas")).GetProperty("items")[0];
        Assert.Equal("GROUP", hit.GetProperty("conversationType").GetString());
        Assert.Equal("Ana, Carol", hit.GetProperty("conversationName").GetString());
        Assert.Contains((group, bob), _host.Conversations.Calls);

        // Įsimintas – kita paieška Messaging nebeklausia.
        var calls = _host.Conversations.Calls.Count;
        await SearchAsync(bob, workspace, "q=planas");
        Assert.Equal(calls, _host.Conversations.Calls.Count);
    }

    [Fact]
    public async Task Edit_delete_system_messages_and_duplicates_keep_the_index_correct()
    {
        var workspace = Guid.NewGuid();
        var ana = await _host.UserAsync("Ana");
        var channel = await _host.ChannelAsync(workspace, "general");
        _host.Grant(workspace, ana, channel);

        var edited = await _host.MessageAsync(workspace, channel, ana, "Ana", "senas tekstas");
        // Tas pats message.created dar kartą (at-least-once) – antro įrašo nėra.
        await _host.MessageAsync(workspace, channel, ana, "Ana", "senas tekstas", id: edited);
        var deleted = await _host.MessageAsync(workspace, channel, ana, "Ana", "trinamas tekstas");
        await _host.MessageAsync(workspace, channel, ana, "Ana", "sistemos tekstas", kind: MessageKind.System);
        Assert.Equal(2, (await SearchAsync(ana, workspace, "q=tekstas")).GetProperty("total").GetInt32());

        await _host.ApplyEventAsync(EventTypes.MessageUpdated, channel, workspace, new MessageUpdated(edited, channel, "naujas tekstas", 2, []));
        // Pavėlavęs senesnis redagavimas – ignoruojamas.
        await _host.ApplyEventAsync(EventTypes.MessageUpdated, channel, workspace, new MessageUpdated(edited, channel, "tarpinis tekstas", 1, []));
        await _host.ApplyEventAsync(EventTypes.MessageDeleted, channel, workspace, new MessageDeleted(deleted, channel, 2, [], DeletedBy.Author));

        Assert.Equal(["naujas tekstas"], Snippets(await SearchAsync(ana, workspace, "q=tekstas")));
        Assert.Equal(0, (await SearchAsync(ana, workspace, "q=senas")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Filters_sorting_and_paging()
    {
        var workspace = Guid.NewGuid();
        var ana = await _host.UserAsync("Ana");
        var bob = await _host.UserAsync("Bob");
        var general = await _host.ChannelAsync(workspace, "general");
        var random = await _host.ChannelAsync(workspace, "random");
        var hidden = await _host.ChannelAsync(workspace, "hidden");
        _host.Grant(workspace, bob, general, random);

        var day = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
        await _host.MessageAsync(workspace, general, ana, "Ana", "deploy pirmas", day);
        await _host.MessageAsync(workspace, general, bob, "Bob", "deploy antras", day.AddDays(1));
        await _host.MessageAsync(workspace, random, ana, "Ana", "deploy trečias", day.AddDays(2));
        await _host.MessageAsync(workspace, hidden, ana, "Ana", "deploy slaptas", day.AddDays(3));

        var newest = await SearchAsync(bob, workspace, "q=deploy&sort=-createdAtUtc");
        Assert.Equal(["deploy trečias", "deploy antras", "deploy pirmas"], Snippets(newest));

        Assert.Equal(["deploy antras", "deploy pirmas"], Snippets(await SearchAsync(bob, workspace, $"q=deploy&sort=-createdAtUtc&conversationId={general}")));
        Assert.Equal(["deploy antras"], Snippets(await SearchAsync(bob, workspace, $"q=deploy&senderId={bob}")));
        Assert.Equal(["deploy antras"], Snippets(await SearchAsync(bob, workspace,
            "q=deploy&fromUtc=2026-12-02T00:00:00.000Z&toUtc=2026-12-02T23:59:59.999Z")));
        // Neskaitomas pokalbis filtre – tiesiog nėra rezultatų.
        Assert.Equal(0, (await SearchAsync(bob, workspace, $"q=deploy&conversationId={hidden}")).GetProperty("total").GetInt32());

        var second = await SearchAsync(bob, workspace, "q=deploy&sort=-createdAtUtc&offset=1&limit=1");
        Assert.Equal(3, second.GetProperty("total").GetInt32());
        Assert.Equal(1, second.GetProperty("offset").GetInt32());
        Assert.Equal(1, second.GetProperty("limit").GetInt32());
        Assert.Equal(["deploy antras"], Snippets(second));

        Assert.Equal(3, (await SearchAsync(bob, workspace, "q=deploy")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Errors_validation_forbidden_and_dependency_unavailable()
    {
        var workspace = Guid.NewGuid();
        var ana = await _host.UserAsync("Ana");
        var stranger = Guid.NewGuid();
        _host.Grant(workspace, ana);
        var client = _host.ClientAs(ana);

        using (var tooShort = await client.GetAsync(Url(workspace, "q=a")))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, tooShort.StatusCode);
            var error = await tooShort.ReadErrorAsync();
            Assert.Equal("VALIDATION_FAILED", error.Code);
            Assert.Equal("q", Assert.Single(error.FieldErrors!).Field);
        }
        using (var missing = await client.GetAsync(Url(workspace, "")))
            Assert.Equal(HttpStatusCode.UnprocessableEntity, missing.StatusCode);
        using (var badSort = await client.GetAsync(Url(workspace, "q=labas&sort=name")))
            Assert.Equal(HttpStatusCode.BadRequest, badSort.StatusCode);
        using (var badDate = await client.GetAsync(Url(workspace, "q=labas&fromUtc=vakar")))
            Assert.Equal(HttpStatusCode.BadRequest, badDate.StatusCode);
        using (var badLimit = await client.GetAsync(Url(workspace, "q=labas&limit=101")))
            Assert.Equal(HttpStatusCode.BadRequest, badLimit.StatusCode);

        using (var forbidden = await _host.ClientAs(stranger).GetAsync(Url(workspace, "q=labas")))
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        using (var anonymous = await _host.Factory.CreateClient().GetAsync(Url(workspace, "q=labas")))
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        _host.Access.Unavailable = true;
        using var unavailable = await client.GetAsync(Url(workspace, "q=labas"));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
        Assert.Equal("DEPENDENCY_UNAVAILABLE", (await unavailable.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task Channel_rename_applies_only_newer_versions()
    {
        var workspace = Guid.NewGuid();
        var ana = await _host.UserAsync("Ana");
        var channel = await _host.ChannelAsync(workspace, "general");
        _host.Grant(workspace, ana, channel);
        await _host.MessageAsync(workspace, channel, ana, "Ana", "labas visiems");

        await _host.ApplyEventAsync(EventTypes.ChannelUpdated, channel, workspace, new ChannelUpdated(channel, "team", false, 3));
        await _host.ApplyEventAsync(EventTypes.ChannelUpdated, channel, workspace, new ChannelUpdated(channel, "old", false, 2));

        var hit = (await SearchAsync(ana, workspace, "q=labas")).GetProperty("items")[0];
        Assert.Equal("team", hit.GetProperty("conversationName").GetString());
    }
}

/// <summary>Fragmento kirpimas ir paryškinimų pozicijos (be DB).</summary>
public sealed class SnippetTests
{
    [Fact]
    public void Short_text_is_kept_whole_with_all_occurrences_highlighted()
    {
        var (snippet, highlights) = Snippets.Build("Deploy then deploy again", ["deploy"]);
        Assert.Equal("Deploy then deploy again", snippet);
        Assert.Equal([new HighlightDto(0, 6), new HighlightDto(12, 6)], highlights);
    }

    [Fact]
    public void Long_text_is_cut_around_the_first_match_and_stays_within_200_characters()
    {
        var text = new string('a', 300) + " raktas " + new string('b', 300);
        var (snippet, highlights) = Snippets.Build(text, ["raktas"]);

        Assert.True(snippet.Length <= Synq.Search.Api.Snippets.MaxLength);
        Assert.StartsWith("…", snippet);
        Assert.EndsWith("…", snippet);
        var highlight = Assert.Single(highlights);
        Assert.Equal("raktas", snippet.Substring(highlight.Start, highlight.Length));
    }

    [Fact]
    public void Overlapping_terms_are_merged_into_one_highlight()
    {
        var (_, highlights) = Snippets.Build("planavimas", ["plan", "lanav"]);
        // „plan“ 0–4 ir „lanav“ 1–6 → vienas 0–6.
        Assert.Equal([new HighlightDto(0, 6)], highlights);
    }
}
