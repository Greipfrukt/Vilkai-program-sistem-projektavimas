using Synq.Common.Contracts;

namespace Synq.Presence;

/// <summary>
/// Kas <see cref="PresenceOptions.SweepIntervalSec"/> (5 s) ieško sesijų be heartbeat ilgiau nei TTL (15 s) –
/// pvz. kai Messaging instancija nukrito ir DELETE neatėjo. Paskutinė sesija pasibaigė → OFFLINE + presence.changed (R-09).
/// </summary>
public sealed class ExpiryWatcher(PresenceStore store, IPresencePublisher publisher, PresenceOptions options, TimeProvider time, ILogger<ExpiryWatcher> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.SweepIntervalSec), time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    foreach (var transition in await store.SweepAsync())
                        await publisher.PublishAsync(transition.UserId, PresenceStatus.Offline, transition.LastSeenAtUtc, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning("Presence sweep failed: {Error}", ex.Message);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
