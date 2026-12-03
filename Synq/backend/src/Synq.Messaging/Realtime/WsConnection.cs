using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
using Synq.Common.Json;
using Synq.Common.Time;

namespace Synq.Messaging.Realtime;

/// <summary>
/// Vienas WebSocket prisijungimas: vartotojas, sesija, pasirinktas workspace ir jo pokalbių prenumeratos.
/// Siuntimai serializuojami (WebSocket neleidžia dviejų lygiagrečių SendAsync).
/// </summary>
public sealed class WsConnection(WebSocket socket, Guid userId, Guid sessionId, TimeProvider time)
{
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly ConcurrentDictionary<Guid, byte> _subscriptions = new();
    private long _lastHeartbeatTicks = time.GetUtcNow().UtcTicks;
    private volatile bool _closing;

    public Guid Id { get; } = Guid.NewGuid();
    public Guid UserId { get; } = userId;
    public Guid SessionId { get; } = sessionId;
    public WebSocket Socket { get; } = socket;

    /// <summary>Pasirinktas workspace (po workspace.select); null – dar nepasirinktas arba prieiga atimta.</summary>
    public Guid? WorkspaceId { get; private set; }

    public bool IsOpen => !_closing && Socket.State == WebSocketState.Open;

    public DateTime LastHeartbeatUtc => new(Interlocked.Read(ref _lastHeartbeatTicks), DateTimeKind.Utc);

    public void TouchHeartbeat() => Interlocked.Exchange(ref _lastHeartbeatTicks, time.GetUtcNow().UtcTicks);

    public bool IsSubscribed(Guid conversationId) => _subscriptions.ContainsKey(conversationId);

    public void Subscribe(Guid conversationId) => _subscriptions[conversationId] = 0;

    public void Unsubscribe(Guid conversationId) => _subscriptions.TryRemove(conversationId, out _);

    /// <summary>workspace.select pakeičia ankstesnį pasirinkimą (yaml).</summary>
    public void Select(Guid? workspaceId, IEnumerable<Guid> conversationIds)
    {
        _subscriptions.Clear();
        WorkspaceId = workspaceId;
        foreach (var id in conversationIds)
            _subscriptions[id] = 0;
    }

    public Task SendAsync<T>(string type, T payload, CancellationToken ct = default) =>
        SendFrameAsync(new WsFrame(type, JsonSerializer.SerializeToElement(payload, SynqJson.Options), SentAtUtc: time.UtcNowMs()), ct);

    public Task SendAsync(string type, JsonElement payload, CancellationToken ct = default) =>
        SendFrameAsync(new WsFrame(type, payload, SentAtUtc: time.UtcNowMs()), ct);

    private async Task SendFrameAsync(WsFrame frame, CancellationToken ct)
    {
        if (!IsOpen)
            return;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(frame, SynqJson.Options);
        await _sendLock.WaitAsync(ct);
        try
        {
            if (IsOpen)
                await Socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct);
        }
        catch (Exception ex) when (ex is WebSocketException or ObjectDisposedException or OperationCanceledException)
        {
            // Klientas dingo – priėmimo ciklas tai pastebės ir išregistruos prisijungimą.
        }
        finally
        {
            _sendLock.Release();
        }
    }

    /// <summary>Uždaro su kodu (vieną kartą). Po to siuntimai ignoruojami.</summary>
    public async Task CloseAsync(int code, string reason)
    {
        if (_closing)
            return;
        _closing = true;
        await _sendLock.WaitAsync();
        try
        {
            if (Socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await Socket.CloseOutputAsync((WebSocketCloseStatus)code, reason, timeout.Token);
            }
        }
        catch (Exception ex) when (ex is WebSocketException or ObjectDisposedException or OperationCanceledException)
        {
        }
        finally
        {
            _sendLock.Release();
        }
    }
}
