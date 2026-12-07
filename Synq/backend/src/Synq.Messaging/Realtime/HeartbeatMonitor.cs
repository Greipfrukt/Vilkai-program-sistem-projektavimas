namespace Synq.Messaging.Realtime;

/// <summary>
/// Kas sekundę uždaro prisijungimus be heartbeat ilgiau nei <see cref="RealtimeOptions.HeartbeatTimeoutSec"/> (4008),
/// o stabdant instanciją – visus su 1001, kad klientai iškart persijungtų į kitą instanciją (graceful shutdown).
/// </summary>
public sealed class HeartbeatMonitor(ConnectionRegistry registry, RealtimeOptions options, TimeProvider time, ILogger<HeartbeatMonitor> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var timeout = TimeSpan.FromSeconds(options.HeartbeatTimeoutSec);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                var now = time.GetUtcNow().UtcDateTime;
                foreach (var connection in registry.All.Where(c => c.IsOpen && now - c.LastHeartbeatUtc > timeout).ToList())
                {
                    logger.LogInformation("WS {ConnectionId} heartbeat timeout", connection.Id);
                    await connection.CloseAsync(CloseCodes.HeartbeatTimeout, "Heartbeat timeout");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        var open = registry.All.Where(c => c.IsOpen).ToList();
        if (open.Count > 0)
            logger.LogInformation("Closing {Count} WebSocket connection(s) with 1001 (shutdown)", open.Count);
        await Task.WhenAll(open.Select(c => c.CloseAsync(CloseCodes.GoingAway, "Server restarting")));
        await base.StopAsync(cancellationToken);
    }
}
