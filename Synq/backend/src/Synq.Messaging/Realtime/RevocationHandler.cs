using Synq.Common.Events.Payloads;

namespace Synq.Messaging.Realtime;

/// <summary>
/// Prieigos atšaukimas (R-05, NFR-008): <c>workspace.member-removed</c> ir <c>channel.participant-removed</c> ateina į
/// KIEKVIENOS instancijos gyvą eilę, todėl prenumeratos nutraukiamos visose instancijose iškart (≤ 5 s su outbox relay).
/// <list type="bullet">
/// <item>Workspace: <c>access.revoked</c> {WORKSPACE} → uždaroma su 4003 (klientas renkasi kitą workspace).</item>
/// <item>Kanalas: <c>access.revoked</c> {CHANNEL} → prenumerata pašalinama, prisijungimas lieka.</item>
/// </list>
/// </summary>
public sealed class RevocationHandler(ConnectionRegistry registry, ILogger<RevocationHandler> logger)
{
    public async Task WorkspaceMemberRemovedAsync(Guid workspaceId, MembershipChanged payload)
    {
        foreach (var connection in registry.OfUser(payload.UserId).Where(c => c.WorkspaceId == workspaceId).ToList())
        {
            logger.LogInformation("Revoking workspace {WorkspaceId} on WS {ConnectionId}", workspaceId, connection.Id);
            connection.Select(null, []);
            await connection.SendAsync(FrameTypes.AccessRevoked, new WsAccessRevoked(RevokeScopes.Workspace, workspaceId));
            await connection.CloseAsync(CloseCodes.AccessRevoked, "Workspace access revoked");
        }
    }

    public async Task ChannelParticipantRemovedAsync(ChannelParticipantChanged payload)
    {
        foreach (var connection in registry.OfUser(payload.UserId).Where(c => c.IsSubscribed(payload.ChannelId)).ToList())
        {
            logger.LogInformation("Revoking channel {ChannelId} on WS {ConnectionId}", payload.ChannelId, connection.Id);
            connection.Unsubscribe(payload.ChannelId);
            await connection.SendAsync(FrameTypes.AccessRevoked, new WsAccessRevoked(RevokeScopes.Channel, payload.ChannelId));
        }
    }
}
