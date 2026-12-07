using System.Collections.Concurrent;
using Synq.Messaging.Clients;

namespace Synq.Messaging.Tests;

/// <summary>Auth sesijų netikrinys: numatyta – galioja; Revoke – atsijungė; Unavailable – Auth neatsako.</summary>
public sealed class FakeSessionCheck : ISessionCheck
{
    private readonly ConcurrentDictionary<Guid, byte> _revoked = new();

    public bool Unavailable { get; set; }

    public void Revoke(Guid sessionId) => _revoked[sessionId] = 0;

    public Task<bool?> IsActiveAsync(Guid userId, Guid sessionId, CancellationToken ct) =>
        Task.FromResult<bool?>(Unavailable ? null : !_revoked.ContainsKey(sessionId));
}
