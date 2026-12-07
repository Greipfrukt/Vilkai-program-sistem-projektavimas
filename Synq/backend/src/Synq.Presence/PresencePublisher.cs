using System.Text;
using System.Text.Json;
using RabbitMQ.Client;
using Synq.Common.Contracts;
using Synq.Common.Events;
using Synq.Common.Events.Payloads;
using Synq.Common.Http;
using Synq.Common.Json;
using Synq.Common.Time;

namespace Synq.Presence;

/// <summary>presence.changed publikavimas (testuose pakeičiamas).</summary>
public interface IPresencePublisher
{
    Task PublishAsync(Guid userId, PresenceStatus status, DateTime? lastSeenAtUtc, CancellationToken ct = default);
}

/// <summary>
/// <c>presence.changed</c> į <c>synq.transient</c> (topic, non-durable) – be outbox: tai trumpalaikė būsena, o praradimas
/// nekenkia (klientai po prisijungimo ima GET /workspaces/{id}/presence). Adresatai – vartotojo workspace'ai,
/// kad Messaging instancijos persiųstų tik tų workspace'ų prisijungimams.
/// </summary>
public sealed class RabbitPresencePublisher(
    RabbitMqConnection rabbit, PresenceStore store, TimeProvider time, ILogger<RabbitPresencePublisher> logger)
    : IPresencePublisher, IAsyncDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private IChannel? _channel;

    public async Task PublishAsync(Guid userId, PresenceStatus status, DateTime? lastSeenAtUtc, CancellationToken ct = default)
    {
        var workspaceIds = await store.WorkspacesOfAsync(userId);
        var envelope = new EventEnvelope(Guid.CreateVersion7(), EventTypes.PresenceChanged, userId, null, 1, time.UtcNowMs(),
            JsonSerializer.SerializeToElement(new PresenceChanged(userId, status, lastSeenAtUtc, workspaceIds), SynqJson.Options));

        await _lock.WaitAsync(ct);
        try
        {
            if (_channel is not { IsOpen: true })
            {
                var connection = await rabbit.GetAsync(ct);
                _channel = await connection.CreateChannelAsync(cancellationToken: ct);
            }
            await _channel.BasicPublishAsync(RabbitMqTopology.TransientExchange, EventTypes.PresenceChanged, mandatory: false,
                new BasicProperties
                {
                    MessageId = envelope.EventId.ToString(),
                    CorrelationId = CorrelationContext.Current?.ToString(),
                    ContentType = "application/json",
                    Type = EventTypes.PresenceChanged,
                },
                Encoding.UTF8.GetBytes(JsonSerializer.Serialize(envelope, SynqJson.Options)), ct);
            logger.LogInformation("presence.changed {UserId} {Status}", userId, status);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("presence.changed for {UserId} not published: {Error}", userId, ex.Message);
            _channel = null;
        }
        finally
        {
            _lock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_channel is not null)
            try { await _channel.DisposeAsync(); } catch { /* jau uždarytas */ }
        _lock.Dispose();
    }
}

/// <summary>RabbitMq:Enabled=false (testai be brokerio) – nieko nepublikuoja.</summary>
public sealed class NoopPresencePublisher : IPresencePublisher
{
    public Task PublishAsync(Guid userId, PresenceStatus status, DateTime? lastSeenAtUtc, CancellationToken ct = default) => Task.CompletedTask;
}
