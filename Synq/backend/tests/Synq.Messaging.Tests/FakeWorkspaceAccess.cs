using System.Collections.Concurrent;
using Synq.Common.Contracts;
using Synq.Common.Errors;
using Synq.Messaging.Clients;

namespace Synq.Messaging.Tests;

/// <summary>
/// Workspace /internal/v1/access imitacija: tos pačios taisyklės kaip Workspace AccessRules (narys skaito viešus kanalus,
/// rašo tik dalyvis neužarchyvuotame, OWNER/ADMIN skaito visus). <see cref="Down"/> – Workspace nepasiekiamas (503).
/// </summary>
public sealed class FakeWorkspaceAccess : IWorkspaceAccess
{
    public sealed class Channel
    {
        public Guid WorkspaceId { get; init; }
        public ChannelVisibility Visibility { get; init; }
        public bool Archived { get; set; }
        public HashSet<Guid> Participants { get; } = [];
    }

    public ConcurrentDictionary<(Guid Workspace, Guid User), WorkspaceRole> Members { get; } = new();
    public ConcurrentDictionary<Guid, Channel> Channels { get; } = new();
    public bool Down { get; set; }
    public int Calls => _calls;
    private int _calls;

    public Task<AccessDecision> CheckAsync(Guid userId, Guid workspaceId, Guid? channelId, string action, CancellationToken ct)
    {
        Interlocked.Increment(ref _calls);
        if (Down)
            throw ApiException.DependencyUnavailable();

        WorkspaceRole? role = Members.TryGetValue((workspaceId, userId), out var r) ? r : null;
        Channel? channel = channelId is { } id && Channels.TryGetValue(id, out var c) && c.WorkspaceId == workspaceId ? c : null;

        if (role is null)
            return Task.FromResult(new AccessDecision(false, null, channel?.Archived));

        var isManager = role.Value.IsManager();
        var participant = channel?.Participants.Contains(userId) == true;
        var canRead = channel is not null && (channel.Visibility == ChannelVisibility.Public || participant || isManager);
        var allowed = action switch
        {
            AccessActions.WorkspaceRead => true,
            AccessActions.ChannelRead => canRead,
            AccessActions.ChannelWrite => canRead && participant && channel!.Archived == false,
            AccessActions.MessageModerate => canRead && isManager,
            _ => false,
        };
        return Task.FromResult(new AccessDecision(allowed, role, channel?.Archived));
    }
}
