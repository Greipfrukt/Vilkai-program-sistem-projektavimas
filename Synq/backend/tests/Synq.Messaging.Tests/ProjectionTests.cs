using Microsoft.EntityFrameworkCore;
using Synq.Common.Contracts;
using Synq.Common.Events;
using Synq.Common.Events.Payloads;
using Synq.Messaging.Data.Entities;
using Synq.TestKit;

namespace Synq.Messaging.Tests;

/// <summary>Projekcijos iš Auth/Workspace įvykių: tik didesnės versijos, pašalinimų pasekmės.</summary>
[Collection(InfrastructureCollection.Name)]
public sealed class ProjectionTests(InfrastructureFixture infra) : IAsyncLifetime
{
    private readonly MessagingHost _host = new(infra);

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _host.DisposeAsync();

    [Fact]
    public async Task Profile_applies_only_higher_version()
    {
        var id = Guid.NewGuid();
        await _host.ApplyEventAsync(EventTypes.UserProfileUpdated, id, null, new UserProfileUpdated(id, "Rokas", 0, "r@example.com", 2));
        await _host.ApplyEventAsync(EventTypes.UserProfileUpdated, id, null, new UserProfileUpdated(id, "Senas", 0, "r@example.com", 1));
        Assert.Equal("Rokas", await _host.WithDbAsync(db => db.Users.Where(u => u.UserId == id).Select(u => u.DisplayName).SingleAsync()));

        await _host.ApplyEventAsync(EventTypes.UserProfileUpdated, id, null, new UserProfileUpdated(id, "Rokas B.", 0, "r@example.com", 3));
        Assert.Equal("Rokas B.", await _host.WithDbAsync(db => db.Users.Where(u => u.UserId == id).Select(u => u.DisplayName).SingleAsync()));
    }

    [Fact]
    public async Task Membership_ignores_stale_events_and_removal_deletes_participant_rows()
    {
        var workspace = Guid.NewGuid();
        var user = Guid.NewGuid();
        var owner = Guid.NewGuid();
        await _host.ApplyEventAsync(EventTypes.WorkspaceMemberAdded, workspace, workspace, new MembershipChanged(owner, WorkspaceRole.Owner, 1));
        await _host.ApplyEventAsync(EventTypes.WorkspaceMemberAdded, workspace, workspace, new MembershipChanged(user, WorkspaceRole.Member, 1));
        var channel = Guid.NewGuid();
        await _host.ApplyEventAsync(EventTypes.ChannelCreated, channel, workspace, new ChannelCreated(channel, "general", ChannelVisibility.Public, [owner]));
        await _host.ApplyEventAsync(EventTypes.ChannelParticipantAdded, channel, workspace, new ChannelParticipantChanged(channel, user, 1));
        Assert.Equal(2, await _host.WithDbAsync(db => db.Participants.CountAsync(p => p.ConversationId == channel)));

        await _host.ApplyEventAsync(EventTypes.WorkspaceMemberRemoved, workspace, workspace, new MembershipChanged(user, null, 3));
        // Pavėlavęs senesnis „added“ – ignoruojamas.
        await _host.ApplyEventAsync(EventTypes.WorkspaceMemberAdded, workspace, workspace, new MembershipChanged(user, WorkspaceRole.Administrator, 2));

        var member = await _host.WithDbAsync(db => db.WorkspaceMembers.SingleAsync(m => m.WorkspaceId == workspace && m.UserId == user));
        Assert.False(member.Active);
        Assert.Null(member.Role);
        Assert.Equal(3, member.MembershipVersion);
        Assert.Equal([owner], await _host.WithDbAsync(db => db.Participants.Where(p => p.ConversationId == channel).Select(p => p.UserId).ToListAsync()));

        await _host.ApplyEventAsync(EventTypes.WorkspaceRoleChanged, workspace, workspace, new MembershipChanged(owner, WorkspaceRole.Administrator, 2));
        Assert.Equal(WorkspaceRole.Administrator, await _host.WithDbAsync(db =>
            db.WorkspaceMembers.Where(m => m.WorkspaceId == workspace && m.UserId == owner).Select(m => m.Role).SingleAsync()));
    }

    [Fact]
    public async Task Channel_created_updated_and_participants_follow_versions()
    {
        var workspace = Guid.NewGuid();
        var alice = Guid.NewGuid();
        var bob = Guid.NewGuid();
        var channel = Guid.NewGuid();

        await _host.ApplyEventAsync(EventTypes.ChannelCreated, channel, workspace, new ChannelCreated(channel, "general", ChannelVisibility.Private, [alice]));
        // Dublis (pvz. at-least-once) – antras pokalbis nesukuriamas.
        await _host.ApplyEventAsync(EventTypes.ChannelCreated, channel, workspace, new ChannelCreated(channel, "general", ChannelVisibility.Private, [alice]));

        var conversation = await _host.WithDbAsync(db => db.Conversations.SingleAsync(c => c.Id == channel));
        Assert.Equal(ConversationType.Channel, conversation.Type);
        Assert.Equal(workspace, conversation.WorkspaceId);
        Assert.Equal("general", conversation.Name);
        Assert.Equal(ChannelVisibility.Private, conversation.ChannelVisibility);

        await _host.ApplyEventAsync(EventTypes.ChannelUpdated, channel, workspace, new ChannelUpdated(channel, "random", false, 3));
        await _host.ApplyEventAsync(EventTypes.ChannelUpdated, channel, workspace, new ChannelUpdated(channel, "old", true, 2));
        conversation = await _host.WithDbAsync(db => db.Conversations.SingleAsync(c => c.Id == channel));
        Assert.Equal("random", conversation.Name);
        Assert.False(conversation.Archived);

        await _host.ApplyEventAsync(EventTypes.ChannelParticipantAdded, channel, workspace, new ChannelParticipantChanged(channel, bob, 1));
        await _host.ApplyEventAsync(EventTypes.ChannelParticipantRemoved, channel, workspace, new ChannelParticipantChanged(channel, bob, 2));
        // Senesnis „added“ po „removed“ – ignoruojamas.
        await _host.ApplyEventAsync(EventTypes.ChannelParticipantAdded, channel, workspace, new ChannelParticipantChanged(channel, bob, 1));
        Assert.Equal([alice], await _host.WithDbAsync(db => db.Participants.Where(p => p.ConversationId == channel).Select(p => p.UserId).ToListAsync()));

        await _host.ApplyEventAsync(EventTypes.ChannelParticipantAdded, channel, workspace, new ChannelParticipantChanged(channel, bob, 3));
        Assert.Equal(2, await _host.WithDbAsync(db => db.Participants.CountAsync(p => p.ConversationId == channel)));
    }

    // ---------------------------------------------------------------- konkuruojančios instancijos

    [Fact]
    public async Task Older_profile_event_committing_last_is_rejected_and_ignored_on_retry()
    {
        var id = Guid.NewGuid();
        await _host.ApplyEventAsync(EventTypes.UserProfileUpdated, id, null, new UserProfileUpdated(id, "v1", 0, "r@example.com", 1));

        // Abi instancijos nuskaito v1; v3 įrašoma pirmiau, v2 – po jos.
        await using var stale = await _host.BeginEventAsync(EventTypes.UserProfileUpdated, id, null, new UserProfileUpdated(id, "v2", 0, "r@example.com", 2));
        await _host.ApplyEventAsync(EventTypes.UserProfileUpdated, id, null, new UserProfileUpdated(id, "v3", 0, "r@example.com", 3));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(stale.CommitAsync);

        // DurableConsumer pakartoja v2 – dabar jis matomas kaip senas.
        await _host.ApplyEventAsync(EventTypes.UserProfileUpdated, id, null, new UserProfileUpdated(id, "v2", 0, "r@example.com", 2));
        var user = await _host.WithDbAsync(db => db.Users.SingleAsync(u => u.UserId == id));
        Assert.Equal(("v3", 3), (user.DisplayName, user.ProfileVersion));
    }

    [Fact]
    public async Task Older_membership_event_committing_last_cannot_undo_removal()
    {
        var workspace = Guid.NewGuid();
        var user = Guid.NewGuid();
        await _host.ApplyEventAsync(EventTypes.WorkspaceMemberAdded, workspace, workspace, new MembershipChanged(user, WorkspaceRole.Member, 1));

        await using var stale = await _host.BeginEventAsync(EventTypes.WorkspaceRoleChanged, workspace, workspace,
            new MembershipChanged(user, WorkspaceRole.Administrator, 2));
        await _host.ApplyEventAsync(EventTypes.WorkspaceMemberRemoved, workspace, workspace, new MembershipChanged(user, null, 3));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(stale.CommitAsync);

        var member = await _host.WithDbAsync(db => db.WorkspaceMembers.SingleAsync(m => m.WorkspaceId == workspace && m.UserId == user));
        Assert.False(member.Active);
        Assert.Equal(3, member.MembershipVersion);
    }

    [Fact]
    public async Task Older_channel_update_committing_last_is_rejected()
    {
        var workspace = Guid.NewGuid();
        var channel = Guid.NewGuid();
        await _host.ApplyEventAsync(EventTypes.ChannelCreated, channel, workspace, new ChannelCreated(channel, "general", ChannelVisibility.Public, [Guid.NewGuid()]));

        await using var stale = await _host.BeginEventAsync(EventTypes.ChannelUpdated, channel, workspace, new ChannelUpdated(channel, "senas", false, 2));
        await _host.ApplyEventAsync(EventTypes.ChannelUpdated, channel, workspace, new ChannelUpdated(channel, "naujas", true, 3));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(stale.CommitAsync);

        var conversation = await _host.WithDbAsync(db => db.Conversations.SingleAsync(c => c.Id == channel));
        Assert.Equal(("naujas", true, 3L), (conversation.Name, conversation.Archived, conversation.ChannelVersion));
    }

    [Fact]
    public async Task Older_participant_add_committing_last_cannot_restore_removed_participant()
    {
        var workspace = Guid.NewGuid();
        var alice = Guid.NewGuid();
        var bob = Guid.NewGuid();
        var channel = Guid.NewGuid();
        await _host.ApplyEventAsync(EventTypes.ChannelCreated, channel, workspace, new ChannelCreated(channel, "general", ChannelVisibility.Public, [alice]));
        await _host.ApplyEventAsync(EventTypes.ChannelParticipantAdded, channel, workspace, new ChannelParticipantChanged(channel, bob, 1));

        // Abu mato v1: "added" v2 ir "removed" v3 lenktyniauja, v3 įrašomas pirmas.
        await using var stale = await _host.BeginEventAsync(EventTypes.ChannelParticipantAdded, channel, workspace, new ChannelParticipantChanged(channel, bob, 2));
        await _host.ApplyEventAsync(EventTypes.ChannelParticipantRemoved, channel, workspace, new ChannelParticipantChanged(channel, bob, 3));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(stale.CommitAsync);

        Assert.Equal([alice], await _host.WithDbAsync(db => db.Participants.Where(p => p.ConversationId == channel).Select(p => p.UserId).ToListAsync()));
        Assert.Equal(3, await _host.WithDbAsync(db => db.ChannelMembershipVersions.Where(v => v.ChannelId == channel && v.UserId == bob).Select(v => v.Version).SingleAsync()));
    }

    // ---------------------------------------------------------------- įvykiai prieš channel.created

    [Fact]
    public async Task Channel_events_before_channel_created_fail_for_retry_and_apply_afterwards()
    {
        var workspace = Guid.NewGuid();
        var alice = Guid.NewGuid();
        var bob = Guid.NewGuid();
        var channel = Guid.NewGuid();

        // Kol kanalo nėra, įvykiai neužskaitomi - DurableConsumer juos pakartos.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _host.ApplyEventAsync(EventTypes.ChannelUpdated, channel, workspace, new ChannelUpdated(channel, "random", false, 2)));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _host.ApplyEventAsync(EventTypes.ChannelParticipantAdded, channel, workspace, new ChannelParticipantChanged(channel, bob, 1)));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _host.ApplyEventAsync(EventTypes.ChannelParticipantRemoved, channel, workspace, new ChannelParticipantChanged(channel, alice, 2)));
        Assert.False(await _host.WithDbAsync(db => db.ChannelMembershipVersions.AnyAsync(v => v.ChannelId == channel)));

        await _host.ApplyEventAsync(EventTypes.ChannelCreated, channel, workspace, new ChannelCreated(channel, "general", ChannelVisibility.Public, [alice]));

        // Pakartojimai jau pritaikomi.
        await _host.ApplyEventAsync(EventTypes.ChannelUpdated, channel, workspace, new ChannelUpdated(channel, "random", false, 2));
        await _host.ApplyEventAsync(EventTypes.ChannelParticipantAdded, channel, workspace, new ChannelParticipantChanged(channel, bob, 1));
        await _host.ApplyEventAsync(EventTypes.ChannelParticipantRemoved, channel, workspace, new ChannelParticipantChanged(channel, alice, 2));

        Assert.Equal("random", await _host.WithDbAsync(db => db.Conversations.Where(c => c.Id == channel).Select(c => c.Name).SingleAsync()));
        Assert.Equal([bob], await _host.WithDbAsync(db => db.Participants.Where(p => p.ConversationId == channel).Select(p => p.UserId).ToListAsync()));
    }

    [Fact]
    public async Task Channel_created_does_not_restore_participant_with_newer_version()
    {
        var workspace = Guid.NewGuid();
        var creator = Guid.NewGuid();
        var other = Guid.NewGuid();
        var channel = Guid.NewGuid();
        await _host.WithDbAsync(async db =>
        {
            db.ChannelMembershipVersions.Add(new ChannelMembershipVersion { ChannelId = channel, UserId = creator, Version = 2 });
            await db.SaveChangesAsync();
        });

        await _host.ApplyEventAsync(EventTypes.ChannelCreated, channel, workspace,
            new ChannelCreated(channel, "general", ChannelVisibility.Public, [creator, other]));

        Assert.Equal([other], await _host.WithDbAsync(db => db.Participants.Where(p => p.ConversationId == channel).Select(p => p.UserId).ToListAsync()));
    }

    // ---------------------------------------------------------------- kanalo dalyvis ir workspace pašalinimas

    [Fact]
    public async Task Late_participant_added_after_workspace_removal_does_not_restore_access()
    {
        var workspace = Guid.NewGuid();
        var owner = Guid.NewGuid();
        var user = Guid.NewGuid();
        var channel = Guid.NewGuid();
        await _host.ApplyEventAsync(EventTypes.WorkspaceMemberAdded, workspace, workspace, new MembershipChanged(user, WorkspaceRole.Member, 1));
        await _host.ApplyEventAsync(EventTypes.ChannelCreated, channel, workspace, new ChannelCreated(channel, "general", ChannelVisibility.Public, [owner]));
        await _host.ApplyEventAsync(EventTypes.WorkspaceMemberRemoved, workspace, workspace, new MembershipChanged(user, null, 2));

        await _host.ApplyEventAsync(EventTypes.ChannelParticipantAdded, channel, workspace, new ChannelParticipantChanged(channel, user, 1));

        Assert.Equal([owner], await _host.WithDbAsync(db => db.Participants.Where(p => p.ConversationId == channel).Select(p => p.UserId).ToListAsync()));
    }

    [Fact]
    public async Task Participant_added_racing_with_workspace_removal_conflicts_and_is_skipped_on_retry()
    {
        var workspace = Guid.NewGuid();
        var owner = Guid.NewGuid();
        var user = Guid.NewGuid();
        var channel = Guid.NewGuid();
        await _host.ApplyEventAsync(EventTypes.WorkspaceMemberAdded, workspace, workspace, new MembershipChanged(user, WorkspaceRole.Member, 1));
        await _host.ApplyEventAsync(EventTypes.ChannelCreated, channel, workspace, new ChannelCreated(channel, "general", ChannelVisibility.Public, [owner]));

        // Viena instancija prideda dalyvį (narys dar aktyvus), kita tuo metu pašalina narį ir įrašo pirma.
        await using var add = await _host.BeginEventAsync(EventTypes.ChannelParticipantAdded, channel, workspace, new ChannelParticipantChanged(channel, user, 1));
        await _host.ApplyEventAsync(EventTypes.WorkspaceMemberRemoved, workspace, workspace, new MembershipChanged(user, null, 2));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(add.CommitAsync);

        await _host.ApplyEventAsync(EventTypes.ChannelParticipantAdded, channel, workspace, new ChannelParticipantChanged(channel, user, 1));
        Assert.Equal([owner], await _host.WithDbAsync(db => db.Participants.Where(p => p.ConversationId == channel).Select(p => p.UserId).ToListAsync()));
    }
}
