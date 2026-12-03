using System.Collections.Concurrent;
using Synq.Messaging.Clients;

namespace Synq.Messaging.Tests;

/// <summary>Įrašo Messaging → Presence kvietimus (heartbeat / end-session).</summary>
public sealed class FakePresenceClient : IPresenceClient
{
    public sealed record Call(string Kind, Guid SessionId, Guid UserId, IReadOnlyList<Guid> WorkspaceIds);

    public ConcurrentQueue<Call> Calls { get; } = new();

    public Task HeartbeatAsync(Guid sessionId, Guid userId, IReadOnlyList<Guid> workspaceIds, CancellationToken ct)
    {
        Calls.Enqueue(new Call("heartbeat", sessionId, userId, workspaceIds));
        return Task.CompletedTask;
    }

    public Task EndSessionAsync(Guid sessionId, Guid userId, CancellationToken ct)
    {
        Calls.Enqueue(new Call("end", sessionId, userId, []));
        return Task.CompletedTask;
    }

    public async Task<Call> WaitForAsync(Func<Call, bool> match, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        while (DateTime.UtcNow < deadline)
        {
            if (Calls.FirstOrDefault(match) is { } call)
                return call;
            await Task.Delay(50);
        }
        throw new TimeoutException("Expected presence call was not made.");
    }
}
