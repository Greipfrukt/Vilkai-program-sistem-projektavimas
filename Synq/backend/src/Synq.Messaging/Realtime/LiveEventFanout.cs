using System.Text.Json;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Synq.Common.Events;
using Synq.Common.Events.Consuming;
using Synq.Common.Json;

namespace Synq.Messaging.Realtime;

/// <summary>
/// Gyva eilė <c>messaging.live.&lt;instanceId&gt;</c> (R-05): exclusive + auto-delete, surišta su <c>synq.events</c>
/// ir <c>synq.transient</c>. Kiekviena instancija turi savo eilę, todėl kiekvienas įvykis pasiekia VISAS instancijas –
/// klientas ant messaging-1 mato žinutę, išsiųstą per messaging-2. autoAck: praradimas po restarto nekenkia (catch-up per REST).
/// </summary>
public sealed class LiveEventFanout(
    RabbitMqConnection rabbit, LiveEventDispatcher dispatcher, IConfiguration configuration, ILogger<LiveEventFanout> logger)
    : BackgroundService
{
    public string QueueName { get; } = $"messaging.live.{configuration["Messaging:InstanceId"] ?? Environment.MachineName}";

    private IChannel? _channel;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var connection = await rabbit.GetAsync(stoppingToken);
                var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);
                await LiveQueue.DeclareAsync(channel, QueueName,
                    (RabbitMqTopology.EventsExchange, LiveEventDispatcher.DurableEventTypes),
                    (RabbitMqTopology.TransientExchange, LiveEventDispatcher.TransientEventTypes));

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += (_, delivery) => OnDeliveryAsync(delivery);
                await channel.BasicConsumeAsync(QueueName, autoAck: true, consumer, stoppingToken);
                _channel = channel;
                logger.LogInformation("Live fan-out listening on {Queue}", QueueName);

                await Task.Delay(Timeout.Infinite, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning("Live fan-out cannot subscribe yet: {Error}", ex.Message);
                try { await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken); } catch (OperationCanceledException) { break; }
            }
        }

        if (_channel is not null)
        {
            try { await _channel.DisposeAsync(); } catch { /* jau uždarytas */ }
        }
    }

    private async Task OnDeliveryAsync(BasicDeliverEventArgs delivery)
    {
        EventEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<EventEnvelope>(delivery.Body.Span, SynqJson.Options);
        }
        catch (JsonException)
        {
            envelope = null;
        }

        if (envelope is null)
        {
            logger.LogWarning("Malformed live event {MessageId} ignored", delivery.BasicProperties.MessageId);
            return;
        }
        await dispatcher.DispatchAsync(envelope);
    }
}
