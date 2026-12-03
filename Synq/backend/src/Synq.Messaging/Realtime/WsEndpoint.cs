using System.Net.WebSockets;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Synq.Common.Errors;
using Synq.Common.Http;
using Synq.Common.Json;
using Synq.Common.Time;
using Synq.Messaging.Clients;
using Synq.Messaging.Data;

namespace Synq.Messaging.Realtime;

/// <summary>Konfigūracija <c>Messaging:Ws:*</c> (testuose sutrumpinama).</summary>
public sealed class RealtimeOptions
{
    public int HeartbeatIntervalSec { get; set; } = 10;
    public int HeartbeatTimeoutSec { get; set; } = 30;
    public int MaxFramesPerSecond { get; set; } = 20;
    public int MaxFrameBytes { get; set; } = 64 * 1024;
}

/// <summary>
/// <c>GET /api/v1/ws</c> (R-05, FR-012). Tapatybę jau patikrino gateway (X-User-Id, X-Session-Id; Origin – taip pat gateway).
/// <list type="number">
/// <item>Po prisijungimo – <c>session.ready</c>.</item>
/// <item><c>workspace.select</c> → patikrinama narystė (Workspace) → prenumeruojami visi mano pokalbiai → <c>workspace.selected</c>.</item>
/// <item><c>heartbeat</c> → <c>heartbeat.ack</c>; be heartbeat <see cref="RealtimeOptions.HeartbeatTimeoutSec"/> → 4008 (<see cref="HeartbeatMonitor"/>).</item>
/// <item>&gt; 20 kadrų per sekundę → 4029; blogas kadras → <c>error</c> (prisijungimas lieka).</item>
/// </list>
/// Push'ai – <see cref="LiveEventDispatcher"/>.
/// </summary>
public static class WsEndpoint
{
    public const string Path = "/api/v1/ws";

    public static void MapWsEndpoint(this IEndpointRouteBuilder app) => app.Map(Path, HandleAsync);

    private static async Task HandleAsync(HttpContext http)
    {
        var userId = http.RequireUserId();
        var sessionId = http.RequireSessionId();
        if (!http.WebSockets.IsWebSocketRequest)
            throw ApiException.BadRequest("WebSocket upgrade expected.");

        var services = http.RequestServices;
        var options = services.GetRequiredService<RealtimeOptions>();
        var registry = services.GetRequiredService<ConnectionRegistry>();
        var time = services.GetRequiredService<TimeProvider>();
        var hooks = services.GetServices<IConnectionHooks>().ToList();
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("Synq.Messaging.Ws");

        using var socket = await http.WebSockets.AcceptWebSocketAsync();
        var connection = new WsConnection(socket, userId, sessionId, time);
        registry.Add(connection);
        logger.LogInformation("WS {ConnectionId} opened for user {UserId} ({Count} on this instance)", connection.Id, userId, registry.Count);

        try
        {
            await connection.SendAsync(FrameTypes.SessionReady, new WsSessionReady(sessionId, userId, options.HeartbeatIntervalSec));
            foreach (var hook in hooks)
                await hook.OnOpenedAsync(connection);
            await ReceiveLoopAsync(connection, services, options, time, logger, http.RequestAborted);
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException)
        {
            // Klientas atsijungė be close kadro.
        }
        finally
        {
            registry.Remove(connection);
            foreach (var hook in hooks)
            {
                try { await hook.OnClosedAsync(connection); }
                catch (Exception ex) { logger.LogWarning("WS close hook failed: {Error}", ex.Message); }
            }
            logger.LogInformation("WS {ConnectionId} closed ({Status})", connection.Id, socket.CloseStatus);
        }
    }

    private static async Task ReceiveLoopAsync(
        WsConnection connection, IServiceProvider services, RealtimeOptions options, TimeProvider time, ILogger logger, CancellationToken ct)
    {
        var buffer = new byte[options.MaxFrameBytes];
        var recent = new Queue<long>();

        while (connection.Socket.State == WebSocketState.Open)
        {
            var length = 0;
            ValueWebSocketReceiveResult result;
            do
            {
                if (length == buffer.Length)
                {
                    await connection.CloseAsync((int)WebSocketCloseStatus.MessageTooBig, "Frame too large");
                    return;
                }
                result = await connection.Socket.ReceiveAsync(buffer.AsMemory(length), ct);
                length += result.Count;
            } while (!result.EndOfMessage && result.MessageType != WebSocketMessageType.Close);

            if (result.MessageType == WebSocketMessageType.Close)
            {
                await connection.CloseAsync(CloseCodes.Normal, "Closed by client");
                return;
            }

            // Kadrų limitas: slankusis 1 s langas.
            var now = time.GetTimestamp();
            recent.Enqueue(now);
            while (recent.Count > 0 && time.GetElapsedTime(recent.Peek(), now) > TimeSpan.FromSeconds(1))
                recent.Dequeue();
            if (recent.Count > options.MaxFramesPerSecond)
            {
                logger.LogWarning("WS {ConnectionId} exceeded {Limit} frames/s", connection.Id, options.MaxFramesPerSecond);
                await connection.CloseAsync(CloseCodes.RateLimited, "Too many frames");
                return;
            }

            if (result.MessageType != WebSocketMessageType.Text)
            {
                await connection.SendAsync(FrameTypes.Error, new WsError(ErrorCodes.BadRequest, "Only JSON text frames are supported.", null));
                continue;
            }

            WsFrame? frame = null;
            try
            {
                frame = JsonSerializer.Deserialize<WsFrame>(buffer.AsSpan(0, length), SynqJson.Options);
            }
            catch (JsonException)
            {
            }

            if (frame is null || string.IsNullOrEmpty(frame.Type))
            {
                await connection.SendAsync(FrameTypes.Error, new WsError(ErrorCodes.BadRequest, "Malformed frame.", null));
                continue;
            }

            await HandleFrameAsync(connection, frame, services, time, ct);
        }
    }

    private static Task HandleFrameAsync(WsConnection connection, WsFrame frame, IServiceProvider services, TimeProvider time, CancellationToken ct) =>
        frame.Type switch
        {
            FrameTypes.Heartbeat => HeartbeatAsync(connection, services, time),
            FrameTypes.WorkspaceSelect => SelectWorkspaceAsync(connection, frame, services, ct),
            _ => connection.SendAsync(FrameTypes.Error, new WsError(ErrorCodes.BadRequest, $"Unknown frame type '{frame.Type}'.", frame.Id)),
        };

    private static async Task HeartbeatAsync(WsConnection connection, IServiceProvider services, TimeProvider time)
    {
        connection.TouchHeartbeat();
        await connection.SendAsync(FrameTypes.HeartbeatAck, new WsHeartbeatAck(time.UtcNowMs()));
        foreach (var hook in services.GetServices<IConnectionHooks>())
            await hook.OnHeartbeatAsync(connection);
    }

    private static async Task SelectWorkspaceAsync(WsConnection connection, WsFrame frame, IServiceProvider services, CancellationToken ct)
    {
        WsWorkspaceSelect? payload = null;
        try
        {
            payload = frame.Payload.ValueKind == JsonValueKind.Object ? frame.Payload.Deserialize<WsWorkspaceSelect>(SynqJson.Options) : null;
        }
        catch (JsonException)
        {
        }
        if (payload?.WorkspaceId is not { } workspaceId || workspaceId == Guid.Empty)
        {
            await connection.SendAsync(FrameTypes.Error, new WsError(ErrorCodes.BadRequest, "workspaceId is required.", frame.Id));
            return;
        }

        await using var scope = services.CreateAsyncScope();
        try
        {
            var access = scope.ServiceProvider.GetRequiredService<IWorkspaceAccess>();
            if (!(await access.CheckAsync(connection.UserId, workspaceId, null, AccessActions.WorkspaceRead, ct)).Allowed)
            {
                await connection.SendAsync(FrameTypes.Error, new WsError(ErrorCodes.Forbidden, ErrorCodes.MessageOf(ErrorCodes.Forbidden), frame.Id));
                return;
            }
        }
        catch (ApiException ex)
        {
            await connection.SendAsync(FrameTypes.Error, new WsError(ex.Code, ex.Message, frame.Id));
            return;
        }

        var db = scope.ServiceProvider.GetRequiredService<MessagingDbContext>();
        var conversationIds = await db.Participants.AsNoTracking()
            .Where(p => p.UserId == connection.UserId && !p.ViaRole && p.Conversation.WorkspaceId == workspaceId)
            .Select(p => p.ConversationId)
            .ToListAsync(ct);

        connection.Select(workspaceId, conversationIds);
        await connection.SendAsync(FrameTypes.WorkspaceSelected, new WsWorkspaceSelect(workspaceId));
        foreach (var hook in scope.ServiceProvider.GetServices<IConnectionHooks>())
            await hook.OnWorkspaceSelectedAsync(connection);
    }
}

/// <summary>Kitų modulių (Presence heartbeat, R-09) kabliukai į prisijungimo gyvavimo ciklą.</summary>
public interface IConnectionHooks
{
    Task OnOpenedAsync(WsConnection connection) => Task.CompletedTask;
    Task OnWorkspaceSelectedAsync(WsConnection connection) => Task.CompletedTask;
    Task OnHeartbeatAsync(WsConnection connection) => Task.CompletedTask;
    Task OnClosedAsync(WsConnection connection) => Task.CompletedTask;
}
