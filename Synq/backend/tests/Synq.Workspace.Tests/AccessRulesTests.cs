using Synq.Common.Contracts;
using Synq.Workspace.Domain;

namespace Synq.Workspace.Tests;

/// <summary>Teisių matrica (AccessRules komentaro lentelė) – kiekviena eilutė patikrinta.</summary>
public class AccessRulesTests
{
    private static readonly WorkspaceRole? NotMember = null;

    [Theory]
    [InlineData(WorkspaceRole.Owner, true, true, true)]
    [InlineData(WorkspaceRole.Administrator, true, true, false)]
    [InlineData(WorkspaceRole.Member, true, false, false)]
    public void Workspace_actions(WorkspaceRole role, bool read, bool manageMembers, bool ownerOnly)
    {
        Assert.Equal(read, AccessRules.IsAllowed(AccessRules.WorkspaceRead, role, null));
        Assert.Equal(manageMembers, AccessRules.IsAllowed(AccessRules.WorkspaceManageMembers, role, null));
        Assert.Equal(ownerOnly, AccessRules.IsAllowed(AccessRules.WorkspaceManageAdministrators, role, null));
        Assert.Equal(ownerOnly, AccessRules.IsAllowed(AccessRules.WorkspaceTransferOwnership, role, null));
    }

    [Theory]
    [InlineData(WorkspaceRole.Owner, WorkspaceRole.Administrator, true)]
    [InlineData(WorkspaceRole.Owner, WorkspaceRole.Member, true)]
    [InlineData(WorkspaceRole.Administrator, WorkspaceRole.Member, true)]
    [InlineData(WorkspaceRole.Administrator, WorkspaceRole.Administrator, false)]
    [InlineData(WorkspaceRole.Administrator, WorkspaceRole.Owner, false)]
    [InlineData(WorkspaceRole.Member, WorkspaceRole.Member, false)]
    [InlineData(WorkspaceRole.Member, WorkspaceRole.Owner, false)]
    [InlineData(WorkspaceRole.Owner, WorkspaceRole.Owner, false)]
    public void Removing_other_members(WorkspaceRole actor, WorkspaceRole target, bool allowed) =>
        Assert.Equal(allowed, AccessRules.CanRemoveMember(actor, target));

    [Fact]
    public void Non_member_can_do_nothing()
    {
        foreach (var action in AccessRules.AllActions)
            Assert.False(AccessRules.IsAllowed(action, NotMember,
                AccessRules.ForChannel(NotMember, ChannelVisibility.Public, false, isParticipant: true)));
    }

    [Fact]
    public void Member_reads_public_channel_but_writes_only_after_joining()
    {
        var notJoined = AccessRules.ForChannel(WorkspaceRole.Member, ChannelVisibility.Public, false, isParticipant: false);
        var joined = AccessRules.ForChannel(WorkspaceRole.Member, ChannelVisibility.Public, false, isParticipant: true);

        Assert.True(notJoined.CanRead);
        Assert.False(notJoined.CanWrite);
        Assert.True(joined.CanWrite);
        Assert.False(joined.CanManage);
    }

    [Fact]
    public void Member_does_not_see_private_channel_unless_participant()
    {
        Assert.False(AccessRules.ForChannel(WorkspaceRole.Member, ChannelVisibility.Private, false, false).CanRead);
        Assert.True(AccessRules.ForChannel(WorkspaceRole.Member, ChannelVisibility.Private, false, true).CanRead);
    }

    [Theory]
    [InlineData(WorkspaceRole.Owner)]
    [InlineData(WorkspaceRole.Administrator)]
    public void Managers_see_and_manage_private_channels_without_being_participants(WorkspaceRole role)
    {
        var access = AccessRules.ForChannel(role, ChannelVisibility.Private, false, isParticipant: false);
        Assert.True(access.CanRead);
        Assert.True(access.CanManage);
        Assert.False(access.CanWrite);
        Assert.True(AccessRules.IsAllowed(AccessRules.MessageModerate, role, access));
    }

    [Fact]
    public void Archived_channel_is_read_only_for_everyone()
    {
        var access = AccessRules.ForChannel(WorkspaceRole.Owner, ChannelVisibility.Public, archived: true, isParticipant: true);
        Assert.True(access.CanRead);
        Assert.False(access.CanWrite);
    }

    [Fact]
    public void Unknown_action_or_missing_channel_fails_closed()
    {
        Assert.False(AccessRules.IsAllowed("workspace.delete-everything", WorkspaceRole.Owner, null));
        Assert.False(AccessRules.IsAllowed(AccessRules.ChannelRead, WorkspaceRole.Owner, null));
    }

    [Fact]
    public void Invitation_email_is_masked() => Assert.Equal("j***@example.com", InvitationRules.MaskEmail("jonas@example.com"));
}
