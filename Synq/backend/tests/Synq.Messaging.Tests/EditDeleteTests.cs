using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Synq.Common.Contracts;
using Synq.Common.Events;
using Synq.Common.Events.Outbox;
using Synq.Common.Events.Payloads;
using Synq.Common.Json;
using Microsoft.Extensions.DependencyInjection;
using Synq.Messaging.Data.Entities;
using Synq.Messaging.Realtime;
using Synq.TestKit;

namespace Synq.Messaging.Tests;

/// <summary>R-06 redagavimas ir trynimas (FR-016, FR-019).</summary>
[Collection(InfrastructureCollection.Name)]
public sealed class EditDeleteTests(InfrastructureFixture infra) : IAsyncLifetime
{
    private readonly MessagingHost _host = new(infra, rateLimit: false);

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _host.DisposeAsync();

    /// <summary>Alice – OWNER, Bob ir Carol – MEMBER; visi viešo kanalo dalyviai.</summary>
    private async Task<(Guid Alice, Guid Bob, Guid Carol, Guid Workspace, Guid Channel)> SetupAsync()
    {
        var alice = await _host.UserAsync("Alice");
        var bob = await _host.UserAsync("Bob");
        var carol = await _host.UserAsync("Carol");
        var workspace = await _host.WorkspaceAsync(alice, bob, carol);
        var channel = await _host.ChannelAsync(workspace, ChannelVisibility.Public, alice, bob, carol);
        return (alice, bob, carol, workspace, channel);
    }

    private async Task<Guid> SendAsync(Guid user, Guid conversation, string text)
    {
        var response = await _host.ClientAs(user).PostJsonAsync($"/api/v1/conversations/{conversation}/messages",
            new { clientRequestId = Guid.NewGuid(), text });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.ReadJsonAsync()).GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> EditAsync(Guid user, Guid message, object body) =>
        _host.ClientAs(user).PatchAsJsonAsync($"/api/v1/messages/{message}", body, SynqJson.Options);

    private Task<HttpResponseMessage> DeleteAsync(Guid user, Guid message, string? reason = null) =>
        _host.ClientAs(user).DeleteAsync($"/api/v1/messages/{message}" + (reason is null ? "" : $"?reason={Uri.EscapeDataString(reason)}"));

    private Task<List<OutboxMessage>> EventsAsync(Guid conversation, string type) =>
        _host.WithDbAsync(db => db.Set<OutboxMessage>().Where(o => o.AggregateId == conversation && o.EventType == type).ToListAsync());

    [Fact]
    public async Task Author_edits_with_version_check_and_mentions_are_recomputed()
    {
        var (alice, bob, carol, _, channel) = await SetupAsync();
        var id = await SendAsync(alice, channel, $"Labas <@{bob}>");

        var edited = await EditAsync(alice, id, new { text = $"Labas <@{carol}>", expectedEditVersion = 0 });
        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        var body = await edited.ReadJsonAsync();
        Assert.Equal($"Labas <@{carol}>", body.GetProperty("text").GetString());
        Assert.Equal(1, body.GetProperty("editVersion").GetInt32());
        Assert.Equal(JsonValueKindString, body.GetProperty("editedAtUtc").ValueKind);
        Assert.Equal([carol], body.GetProperty("mentionedUserIds").EnumerateArray().Select(e => e.GetGuid()).ToArray());

        var mentions = await _host.WithDbAsync(db => db.Mentions.Where(m => m.MessageId == id).Select(m => m.UserId).ToListAsync());
        Assert.Equal([carol], mentions);

        var evt = Assert.Single(await EventsAsync(channel, EventTypes.MessageUpdated));
        var payload = evt.Body.Payload<MessageUpdated>();
        Assert.Equal(1, payload.EditVersion);
        Assert.Equal([carol], payload.MentionedUserIds);

        // Sena versija → 409 EDIT_CONFLICT, nieko nekeičia.
        var stale = await EditAsync(alice, id, new { text = "per vėlu", expectedEditVersion = 0 });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("EDIT_CONFLICT", (await stale.ReadErrorAsync()).Code);
        Assert.Single(await EventsAsync(channel, EventTypes.MessageUpdated));

        // Kitas vartotojas – 403, net OWNER (redaguoti gali tik autorius).
        var bobsMessage = await SendAsync(bob, channel, "Bob");
        Assert.Equal(HttpStatusCode.Forbidden, (await EditAsync(alice, bobsMessage, new { text = "x", expectedEditVersion = 0 })).StatusCode);

        // Validacija.
        foreach (var bad in new object[] { new { text = "", expectedEditVersion = 1 }, new { text = "x" }, new { text = "x", expectedEditVersion = -1 }, new { text = new string('a', 4001), expectedEditVersion = 1 } })
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await EditAsync(alice, id, bad)).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await EditAsync(alice, Guid.NewGuid(), new { text = "x", expectedEditVersion = 0 })).StatusCode);
    }

    private const System.Text.Json.JsonValueKind JsonValueKindString = System.Text.Json.JsonValueKind.String;

    [Fact]
    public async Task Concurrent_edits_with_same_version_yield_one_success_and_one_conflict()
    {
        var (alice, _, _, _, channel) = await SetupAsync();
        var id = await SendAsync(alice, channel, "originalas");

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(i => EditAsync(alice, id, new { text = $"v{i}", expectedEditVersion = 0 })));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(4, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        var stored = await _host.WithDbAsync(db => db.Messages.SingleAsync(m => m.Id == id));
        Assert.Equal(1, stored.EditVersion);
        Assert.Single(await EventsAsync(channel, EventTypes.MessageUpdated));
    }

    [Fact]
    public async Task Author_delete_leaves_tombstone_and_removes_mentions_and_reactions()
    {
        var (alice, bob, _, _, channel) = await SetupAsync();
        var first = await SendAsync(alice, channel, "pirma");
        var id = await SendAsync(alice, channel, $"trinsiu <@{bob}>");
        await _host.WithDbAsync(async db =>
        {
            db.Reactions.Add(new Reaction { MessageId = id, UserId = bob, Emoji = "thumbs_up", CreatedAtUtc = DateTime.UtcNow });
            await db.SaveChangesAsync();
        });

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(alice, id)).StatusCode);

        var tombstone = await (await _host.ClientAs(bob).GetAsync($"/api/v1/messages/{id}")).ReadJsonAsync();
        Assert.True(tombstone.GetProperty("deleted").GetBoolean());
        Assert.Equal("AUTHOR", tombstone.GetProperty("deletedBy").GetString());
        Assert.Equal(2, tombstone.GetProperty("seq").GetInt64());
        Assert.True(tombstone.GetProperty("text").ValueKind is System.Text.Json.JsonValueKind.Null or System.Text.Json.JsonValueKind.Undefined);

        var (text, mentions, reactions, audits) = await _host.WithDbAsync(async db => (
            (await db.Messages.SingleAsync(m => m.Id == id)).Text,
            await db.Mentions.CountAsync(m => m.MessageId == id),
            await db.Reactions.CountAsync(r => r.MessageId == id),
            await db.AuditRecords.CountAsync(a => a.MessageId == id)));
        Assert.Null(text);
        Assert.Equal(0, mentions);
        Assert.Equal(0, reactions);
        Assert.Equal(0, audits);

        var evt = Assert.Single(await EventsAsync(channel, EventTypes.MessageDeleted));
        var payload = evt.Body.Payload<MessageDeleted>();
        Assert.Equal(id, payload.MessageId);
        Assert.Equal(2, payload.Seq);
        Assert.Equal(DeletedBy.Author, payload.DeletedBy);
        Assert.Empty(payload.AttachmentFileIds);

        // Jau ištrinta – 404 ir trinant, ir redaguojant; istorijoje lieka kaip tombstone.
        Assert.Equal(HttpStatusCode.NotFound, (await DeleteAsync(alice, id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await EditAsync(alice, id, new { text = "x", expectedEditVersion = 0 })).StatusCode);
        var history = await (await _host.ClientAs(bob).GetAsync($"/api/v1/conversations/{channel}/messages")).ReadJsonAsync();
        Assert.Equal([first, id], history.GetProperty("items").EnumerateArray().Select(m => m.GetProperty("id").GetGuid()).ToArray());
        Assert.Single(await EventsAsync(channel, EventTypes.MessageDeleted));
    }

    [Fact]
    public async Task Owner_moderates_others_messages_with_audit_but_member_cannot()
    {
        var (alice, bob, carol, workspace, channel) = await SetupAsync();
        var id = await SendAsync(bob, channel, "netinkama");

        // Paprastas narys svetimos žinutės netrina.
        Assert.Equal(HttpStatusCode.Forbidden, (await DeleteAsync(carol, id)).StatusCode);

        var tooLong = await DeleteAsync(alice, id, new string('r', 201));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, tooLong.StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(alice, id, "Spamas")).StatusCode);

        var audit = await _host.WithDbAsync(db => db.AuditRecords.SingleAsync(a => a.MessageId == id));
        Assert.Equal(alice, audit.ActorUserId);
        Assert.Equal(workspace, audit.WorkspaceId);
        Assert.Equal("message.delete", audit.Action);
        Assert.Equal("Spamas", audit.Reason);

        var payload = Assert.Single(await EventsAsync(channel, EventTypes.MessageDeleted)).Body.Payload<MessageDeleted>();
        Assert.Equal(DeletedBy.Moderator, payload.DeletedBy);

        // Savo žinutę OWNER trina kaip autorius – be audito.
        var own = await SendAsync(alice, channel, "mano");
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(alice, own)).StatusCode);
        Assert.Equal(0, await _host.WithDbAsync(db => db.AuditRecords.CountAsync(a => a.MessageId == own)));
    }

    [Fact]
    public async Task Archived_channel_blocks_edit_and_author_delete_and_dm_has_no_moderation()
    {
        var (alice, bob, _, workspace, channel) = await SetupAsync();
        var id = await SendAsync(bob, channel, "prieš archyvą");
        await _host.ArchiveChannelAsync(channel);

        var edit = await EditAsync(bob, id, new { text = "po archyvo", expectedEditVersion = 0 });
        Assert.Equal(HttpStatusCode.Forbidden, edit.StatusCode);
        Assert.Equal("CHANNEL_ARCHIVED", (await edit.ReadErrorAsync()).Code);
        var delete = await DeleteAsync(bob, id);
        Assert.Equal(HttpStatusCode.Forbidden, delete.StatusCode);
        Assert.Equal("CHANNEL_ARCHIVED", (await delete.ReadErrorAsync()).Code);

        // DM: Alice (OWNER) nėra moderatorė svetimame pokalbyje – 403; dalyvis svetimos žinutės irgi netrina.
        var carolId = await _host.UserAsync("Dana");
        await _host.AddMemberAsync(workspace, carolId);
        var dm = (await (await _host.ClientAs(bob).PostJsonAsync($"/api/v1/workspaces/{workspace}/conversations",
            new { participantUserIds = new[] { carolId } })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var dmMessage = await SendAsync(bob, dm, "privatu");
        Assert.Equal(HttpStatusCode.Forbidden, (await DeleteAsync(alice, dmMessage)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await DeleteAsync(carolId, dmMessage)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(bob, dmMessage)).StatusCode);
    }

    [Fact]
    public async Task Edit_and_delete_events_reach_websocket_subscribers()
    {
        var (alice, bob, _, workspace, channel) = await SetupAsync();
        await using var bobWs = await _host.ConnectWsAsync(bob);
        await bobWs.ReceiveAsync("session.ready");
        await bobWs.SendAsync("workspace.select", new { workspaceId = workspace });
        await bobWs.ReceiveAsync("workspace.selected");

        var id = await SendAsync(alice, channel, "pirmas");
        Assert.Equal(HttpStatusCode.OK, (await EditAsync(alice, id, new { text = "pataisytas", expectedEditVersion = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(alice, id)).StatusCode);

        // Outbox įvykiai – tokie, kokius relay išsiųstų; perduodame juos gyvam dispatcher'iui.
        var dispatcher = _host.Factory.Services.GetRequiredService<LiveEventDispatcher>();
        foreach (var type in new[] { EventTypes.MessageUpdated, EventTypes.MessageDeleted })
            foreach (var evt in await EventsAsync(channel, type))
                await dispatcher.DispatchAsync(System.Text.Json.JsonSerializer.Deserialize<EventEnvelope>(evt.Body, SynqJson.Options)!);

        var updated = (await bobWs.ReceiveAsync("message.updated")).GetProperty("payload");
        Assert.Equal(id, updated.GetProperty("id").GetGuid());
        Assert.Equal(1, updated.GetProperty("editVersion").GetInt32());

        var deleted = (await bobWs.ReceiveAsync("message.deleted")).GetProperty("payload");
        Assert.Equal(id, deleted.GetProperty("messageId").GetGuid());
        Assert.Equal("AUTHOR", deleted.GetProperty("deletedBy").GetString());
    }
}

internal static class OutboxBodyExtensions
{
    public static T Payload<T>(this string body) =>
        System.Text.Json.JsonSerializer.Deserialize<EventEnvelope>(body, SynqJson.Options)!.PayloadAs<T>();
}
