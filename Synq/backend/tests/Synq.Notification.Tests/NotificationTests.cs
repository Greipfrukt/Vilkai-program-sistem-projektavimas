using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Synq.Common.Contracts;
using Synq.Common.Events;
using Synq.Common.Events.Outbox;
using Synq.Common.Events.Payloads;
using Synq.Common.Http;
using Synq.TestKit;

namespace Synq.Notification.Tests;

/// <summary>A-08 (FR-023): pranešimų kūrimas iš įvykių, notification.created per outbox ir REST API.</summary>
[Collection(InfrastructureCollection.Name)]
public sealed class NotificationTests(InfrastructureFixture infra) : IAsyncLifetime
{
    private readonly NotificationHost _host = new(infra);

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private Task<List<Data.NotificationRecord>> NotificationsOfAsync(Guid userId) =>
        _host.WithDbAsync(db => db.Notifications.AsNoTracking().Where(n => n.RecipientUserId == userId).ToListAsync());

    private async Task<JsonElement> ListAsync(Guid userId, string query)
    {
        using var response = await _host.ClientAs(userId).GetAsync($"/api/v1/notifications?{query}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadJsonAsync();
    }

    [Fact]
    public async Task Direct_message_notifies_every_participant_except_sender_once_and_publishes_event()
    {
        var workspace = Guid.NewGuid();
        var ana = await _host.UserAsync("Ana");
        var bob = await _host.UserAsync("Bob");
        var carol = await _host.UserAsync("Carol");
        var group = await _host.ConversationAsync(workspace, ConversationType.Group, ana, bob, carol);

        var (messageId, eventId) = await _host.MessageAsync(workspace, group, ana, "Ana", "Labas visiems", [ana, bob, carol]);
        // Tas pats įvykis dar kartą (at-least-once) – antro pranešimo nėra.
        await _host.MessageAsync(workspace, group, ana, "Ana", "Labas visiems", [ana, bob, carol], eventId: eventId, messageId: messageId);

        Assert.Empty(await NotificationsOfAsync(ana));
        foreach (var recipient in new[] { bob, carol })
        {
            var notification = Assert.Single(await NotificationsOfAsync(recipient));
            Assert.Equal(NotificationType.DirectMessage, notification.Type);
            Assert.Equal(messageId, notification.MessageId);
            Assert.Equal(group, notification.ConversationId);
            Assert.Equal(workspace, notification.WorkspaceId);
            Assert.Equal(ana, notification.ActorUserId);
            Assert.Equal("Labas visiems", notification.Preview);
            Assert.False(notification.Read);
        }

        var events = await _host.WithDbAsync(db => db.Set<OutboxMessage>().AsNoTracking()
            .Where(o => o.EventType == EventTypes.NotificationCreated && o.WorkspaceId == workspace).ToListAsync());
        Assert.Equal(new[] { bob, carol }.Order(), events.Select(e => e.AggregateId).Order());
        var payload = JsonDocument.Parse(events[0].Body).RootElement.GetProperty("payload");
        Assert.Equal("DIRECT_MESSAGE", payload.GetProperty("type").GetString());
        Assert.Equal("Ana", payload.GetProperty("actor").GetProperty("displayName").GetString());
    }

    [Fact]
    public async Task Channel_mentions_notify_only_users_who_can_read_and_channel_messages_without_mentions_do_not()
    {
        var workspace = Guid.NewGuid();
        var ana = await _host.UserAsync("Ana");
        var bob = await _host.UserAsync("Bob");
        var carol = await _host.UserAsync("Carol");
        var dave = await _host.UserAsync("Dave");
        var channel = await _host.ConversationAsync(workspace, ConversationType.Channel, ana, bob);
        _host.Access.CanRead[(carol, channel)] = true;   // pvz. viešas kanalas, bet ne dalyvis
        // dave – privatus kanalas, skaityti negali.

        await _host.MessageAsync(workspace, channel, ana, "Ana", "be paminėjimų", [ana, bob]);
        Assert.Empty(await NotificationsOfAsync(bob));

        var text = $"<@{bob}> <@{carol}> <@{dave}> <@{ana}> žiūrėkit";
        await _host.MessageAsync(workspace, channel, ana, "Ana", text, [ana, bob], [bob, carol, dave, ana]);

        Assert.Equal(NotificationType.Mention, Assert.Single(await NotificationsOfAsync(bob)).Type);
        var carols = Assert.Single(await NotificationsOfAsync(carol));
        Assert.Equal(NotificationType.Mention, carols.Type);
        Assert.Equal("@Bob @Carol @Dave @Ana žiūrėkit", carols.Preview);
        Assert.Empty(await NotificationsOfAsync(dave));
        Assert.Empty(await NotificationsOfAsync(ana));
    }

    [Fact]
    public async Task Mention_in_direct_conversation_wins_over_direct_message_and_outsiders_are_ignored()
    {
        var workspace = Guid.NewGuid();
        var ana = await _host.UserAsync("Ana");
        var bob = await _host.UserAsync("Bob");
        var outsider = await _host.UserAsync("Eve");
        var direct = await _host.ConversationAsync(workspace, ConversationType.Direct, ana, bob);

        await _host.MessageAsync(workspace, direct, ana, "Ana", $"<@{bob}> ir <@{outsider}>", [ana, bob], [bob, outsider]);

        Assert.Equal(NotificationType.Mention, Assert.Single(await NotificationsOfAsync(bob)).Type);
        Assert.Empty(await NotificationsOfAsync(outsider));
    }

    [Fact]
    public async Task Preview_is_one_line_and_at_most_100_characters_and_system_messages_are_ignored()
    {
        var workspace = Guid.NewGuid();
        var ana = await _host.UserAsync("Ana");
        var bob = await _host.UserAsync("Bob");
        var direct = await _host.ConversationAsync(workspace, ConversationType.Direct, ana, bob);

        await _host.MessageAsync(workspace, direct, ana, "Ana", "sistema", [ana, bob], kind: MessageKind.System);
        Assert.Empty(await NotificationsOfAsync(bob));

        await _host.MessageAsync(workspace, direct, ana, "Ana", "pirma eilutė\nantra  eilutė " + new string('ą', 200), [ana, bob]);
        var preview = Assert.Single(await NotificationsOfAsync(bob)).Preview;
        Assert.StartsWith("pirma eilutė antra eilutė ą", preview);
        Assert.EndsWith("…", preview);
        Assert.Equal(100, preview.EnumerateRunes().Count());
    }

    [Fact]
    public async Task Preview_asks_auth_for_names_missing_from_the_projection()
    {
        var workspace = Guid.NewGuid();
        var ana = await _host.UserAsync("Ana");
        var bob = Guid.NewGuid();   // užsiregistravo anksčiau nei atsirado notification.events
        _host.Directory.Names[bob] = "Bob";
        var direct = await _host.ConversationAsync(workspace, ConversationType.Direct, ana, bob);

        await _host.MessageAsync(workspace, direct, ana, "Ana", $"<@{bob}> labas", [ana, bob], [bob]);

        Assert.Equal("@Bob labas", Assert.Single(await NotificationsOfAsync(bob)).Preview);
        Assert.Contains((bob, ana), _host.Directory.Calls);
    }

    [Fact]
    public async Task Direct_conversation_missing_from_projection_is_asked_from_messaging_once()
    {
        var workspace = Guid.NewGuid();
        var ana = await _host.UserAsync("Ana");
        var bob = await _host.UserAsync("Bob");
        // DM sukurtas anksčiau nei atsirado notification.events – conversation.created šis servisas nematė.
        var oldDirect = Guid.CreateVersion7();
        _host.Conversations.Conversations[oldDirect] = new ConversationInfo(
            oldDirect, workspace, ConversationType.Direct, "Bob", [new UserRef(ana, "Ana"), new UserRef(bob, "Bob")]);

        await _host.MessageAsync(workspace, oldDirect, ana, "Ana", "sena DM", [ana, bob]);
        await _host.MessageAsync(workspace, oldDirect, ana, "Ana", "dar viena", [ana, bob]);

        Assert.All(await NotificationsOfAsync(bob), n => Assert.Equal(NotificationType.DirectMessage, n.Type));
        Assert.Equal(2, (await NotificationsOfAsync(bob)).Count);
        // Paklausta siuntėjo vardu, o tipas įsimintas – antrą kartą neklausiama.
        Assert.Equal([(oldDirect, ana)], _host.Conversations.Calls.ToList());
    }

    [Fact]
    public async Task Unknown_conversation_with_messaging_down_fails_the_event_and_unknown_to_messaging_means_no_dm()
    {
        var workspace = Guid.NewGuid();
        var ana = await _host.UserAsync("Ana");
        var bob = await _host.UserAsync("Bob");
        var unknown = Guid.CreateVersion7();

        _host.Conversations.Unavailable = true;
        await Assert.ThrowsAsync<HttpRequestException>(() => _host.MessageAsync(workspace, unknown, ana, "Ana", "labas", [ana, bob]));
        Assert.Empty(await NotificationsOfAsync(bob));

        // Pakartojimas, kai Messaging veikia, bet pokalbio nerado – laikoma kanalu, DIRECT_MESSAGE nekuriamas.
        _host.Conversations.Unavailable = false;
        await _host.MessageAsync(workspace, unknown, ana, "Ana", "labas", [ana, bob]);
        Assert.Empty(await NotificationsOfAsync(bob));
    }

    [Fact]
    public void Preview_keeps_short_text_unchanged() =>
        Assert.Equal("Labas", NotificationCreator.Preview("  Labas "));

    [Fact]
    public async Task Deleted_message_and_removed_member_lose_their_notifications()
    {
        var workspace = Guid.NewGuid();
        var otherWorkspace = Guid.NewGuid();
        var ana = await _host.UserAsync("Ana");
        var bob = await _host.UserAsync("Bob");
        var direct = await _host.ConversationAsync(workspace, ConversationType.Direct, ana, bob);
        var elsewhere = await _host.ConversationAsync(otherWorkspace, ConversationType.Direct, ana, bob);

        var (deleted, _) = await _host.MessageAsync(workspace, direct, ana, "Ana", "trinsiu", [ana, bob]);
        await _host.MessageAsync(workspace, direct, ana, "Ana", "lieka", [ana, bob]);
        await _host.MessageAsync(otherWorkspace, elsewhere, ana, "Ana", "kitur", [ana, bob]);

        await _host.ApplyEventAsync(EventTypes.MessageDeleted, direct, workspace, new MessageDeleted(deleted, direct, 1, [], DeletedBy.Author));
        Assert.Equal(["kitur", "lieka"], (await NotificationsOfAsync(bob)).Select(n => n.Preview).Order().ToList());

        await _host.ApplyEventAsync(EventTypes.WorkspaceMemberRemoved, workspace, workspace, new MembershipChanged(bob, null, 5));
        Assert.Equal(["kitur"], (await NotificationsOfAsync(bob)).Select(n => n.Preview).ToList());
    }

    [Fact]
    public async Task Unavailable_access_check_fails_the_event_so_it_is_retried()
    {
        var workspace = Guid.NewGuid();
        var ana = await _host.UserAsync("Ana");
        var carol = await _host.UserAsync("Carol");
        var channel = await _host.ConversationAsync(workspace, ConversationType.Channel, ana);
        _host.Access.Unavailable = true;

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            _host.MessageAsync(workspace, channel, ana, "Ana", $"<@{carol}>", [ana], [carol]));
        Assert.Empty(await NotificationsOfAsync(carol));
    }

    [Fact]
    public async Task List_filters_counts_unread_and_sorts()
    {
        var workspace = Guid.NewGuid();
        var otherWorkspace = Guid.NewGuid();
        var ana = await _host.UserAsync("Ana");
        var bob = await _host.UserAsync("Bob");
        var direct = await _host.ConversationAsync(workspace, ConversationType.Direct, ana, bob);
        var elsewhere = await _host.ConversationAsync(otherWorkspace, ConversationType.Direct, ana, bob);
        await _host.MessageAsync(workspace, direct, ana, "Ana", "pirma", [ana, bob]);
        await _host.MessageAsync(workspace, direct, ana, "Ana", "antra", [ana, bob]);
        await _host.MessageAsync(workspace, direct, ana, "Ana", "trečia", [ana, bob]);
        await _host.MessageAsync(otherWorkspace, elsewhere, ana, "Ana", "kitur", [ana, bob]);

        var first = (await NotificationsOfAsync(bob)).Single(n => n.Preview == "pirma");
        using (var marked = await _host.ClientAs(bob).PatchJsonAsync($"/api/v1/notifications/{first.Id}", new { read = true }))
        {
            Assert.Equal(HttpStatusCode.OK, marked.StatusCode);
            var body = await marked.ReadJsonAsync();
            Assert.True(body.GetProperty("read").GetBoolean());
            Assert.Equal("pirma", body.GetProperty("preview").GetString());
        }

        var page = await ListAsync(bob, $"workspaceId={workspace}");
        Assert.Equal(3, page.GetProperty("total").GetInt32());
        Assert.Equal(2, page.GetProperty("unreadTotal").GetInt32());
        Assert.Equal(0, page.GetProperty("offset").GetInt32());
        Assert.Equal(50, page.GetProperty("limit").GetInt32());
        var items = page.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(["trečia", "antra", "pirma"], items.Select(i => i.GetProperty("preview").GetString()));
        var item = items[0];
        Assert.Equal("DIRECT_MESSAGE", item.GetProperty("type").GetString());
        Assert.Equal(workspace, item.GetProperty("workspaceId").GetGuid());
        Assert.Equal(direct, item.GetProperty("conversationId").GetGuid());
        Assert.Equal(ana, item.GetProperty("actor").GetProperty("userId").GetGuid());
        Assert.Matches("Z$", item.GetProperty("createdAtUtc").GetString());

        var unread = await ListAsync(bob, $"workspaceId={workspace}&read=false&sort=createdAtUtc&limit=1");
        Assert.Equal(2, unread.GetProperty("total").GetInt32());
        Assert.Equal(2, unread.GetProperty("unreadTotal").GetInt32());
        Assert.Equal("antra", unread.GetProperty("items")[0].GetProperty("preview").GetString());

        Assert.Equal(4, (await ListAsync(bob, "")).GetProperty("total").GetInt32());
        Assert.Equal(0, (await ListAsync(ana, $"workspaceId={workspace}")).GetProperty("total").GetInt32());

        using var badSort = await _host.ClientAs(bob).GetAsync("/api/v1/notifications?sort=preview");
        Assert.Equal(HttpStatusCode.BadRequest, badSort.StatusCode);
    }

    [Fact]
    public async Task Mark_all_read_counts_only_my_unread_in_that_workspace_and_errors_follow_the_contract()
    {
        var workspace = Guid.NewGuid();
        var otherWorkspace = Guid.NewGuid();
        var ana = await _host.UserAsync("Ana");
        var bob = await _host.UserAsync("Bob");
        var direct = await _host.ConversationAsync(workspace, ConversationType.Direct, ana, bob);
        var elsewhere = await _host.ConversationAsync(otherWorkspace, ConversationType.Direct, ana, bob);
        await _host.MessageAsync(workspace, direct, ana, "Ana", "vienas", [ana, bob]);
        await _host.MessageAsync(workspace, direct, ana, "Ana", "du", [ana, bob]);
        await _host.MessageAsync(otherWorkspace, elsewhere, ana, "Ana", "kitur", [ana, bob]);
        await _host.MessageAsync(workspace, direct, bob, "Bob", "anai", [ana, bob]);
        var bobs = _host.ClientAs(bob);

        using (var all = await bobs.PatchJsonAsync("/api/v1/notifications", new { read = true, workspaceId = workspace }))
        {
            Assert.Equal(HttpStatusCode.OK, all.StatusCode);
            Assert.Equal(2, (await all.ReadJsonAsync()).GetProperty("updated").GetInt32());
        }
        using (var again = await bobs.PatchJsonAsync("/api/v1/notifications", new { read = true, workspaceId = workspace }))
            Assert.Equal(0, (await again.ReadJsonAsync()).GetProperty("updated").GetInt32());
        Assert.Equal(1, (await ListAsync(bob, "")).GetProperty("unreadTotal").GetInt32());
        Assert.Equal(1, (await ListAsync(ana, "")).GetProperty("unreadTotal").GetInt32());

        using (var noWorkspace = await bobs.PatchJsonAsync("/api/v1/notifications", new { read = true }))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, noWorkspace.StatusCode);
            Assert.Equal("workspaceId", Assert.Single((await noWorkspace.ReadErrorAsync()).FieldErrors!).Field);
        }
        using (var unreadNotAllowed = await bobs.PatchJsonAsync("/api/v1/notifications", new { read = false, workspaceId = workspace }))
            Assert.Equal(HttpStatusCode.UnprocessableEntity, unreadNotAllowed.StatusCode);

        var anasNotification = Assert.Single(await NotificationsOfAsync(ana));
        using (var foreign = await bobs.PatchJsonAsync($"/api/v1/notifications/{anasNotification.Id}", new { read = true }))
            Assert.Equal(HttpStatusCode.Forbidden, foreign.StatusCode);
        Assert.False(Assert.Single(await NotificationsOfAsync(ana)).Read);

        using (var missing = await bobs.PatchJsonAsync($"/api/v1/notifications/{Guid.NewGuid()}", new { read = true }))
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        using (var readFalse = await _host.ClientAs(ana).PatchJsonAsync($"/api/v1/notifications/{anasNotification.Id}", new { read = false }))
            Assert.Equal(HttpStatusCode.UnprocessableEntity, readFalse.StatusCode);

        using var anonymous = await _host.Factory.CreateClient().GetAsync("/api/v1/notifications");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }
}
