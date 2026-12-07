using System.Collections.Concurrent;

namespace Synq.Messaging.Realtime;

/// <summary>
/// Kas prisijungęs prie ŠIOS instancijos. Kitos instancijos turi savo registrą; įvykiai pasiekia visas
/// per jų <c>messaging.live.&lt;instanceId&gt;</c> eiles, todėl bendros būsenos tarp instancijų nereikia.
/// </summary>
public sealed class ConnectionRegistry
{
    private readonly ConcurrentDictionary<Guid, WsConnection> _connections = new();

    public int Count => _connections.Count;

    public IEnumerable<WsConnection> All => _connections.Values;

    public void Add(WsConnection connection) => _connections[connection.Id] = connection;

    public void Remove(WsConnection connection) => _connections.TryRemove(connection.Id, out _);

    /// <summary>Prisijungimai, kurie pasirinko workspace ir prenumeruoja pokalbį.</summary>
    public IEnumerable<WsConnection> SubscribedTo(Guid conversationId, Guid? workspaceId) =>
        _connections.Values.Where(c => c.IsOpen && c.IsSubscribed(conversationId)
            && (workspaceId is null || c.WorkspaceId == workspaceId));

    public IEnumerable<WsConnection> OfUser(Guid userId) =>
        _connections.Values.Where(c => c.IsOpen && c.UserId == userId);

    public IEnumerable<WsConnection> InWorkspaces(IReadOnlyCollection<Guid> workspaceIds) =>
        _connections.Values.Where(c => c.IsOpen && c.WorkspaceId is { } w && workspaceIds.Contains(w));
}
