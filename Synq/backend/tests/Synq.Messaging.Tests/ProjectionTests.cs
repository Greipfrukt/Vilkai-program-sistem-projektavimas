using Microsoft.EntityFrameworkCore;
using Synq.Common.Contracts;
using Synq.Common.Events;
using Synq.Common.Events.Payloads;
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
}
