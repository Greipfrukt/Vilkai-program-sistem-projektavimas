using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using RabbitMQ.Client;
using Synq.Common.Data;
using Synq.Common.Events;
using Synq.Common.Events.Consuming;
using Synq.Common.Events.Outbox;
using Synq.Common.Json;
using Synq.TestKit;
using Testcontainers.RabbitMq;

namespace Synq.Common.Tests;

/// <summary>
/// P-03 priėmimo kriterijai su tikru RabbitMQ ir Postgres:
/// išjungus brokerį komanda pavyksta, o įvykis publikuojamas jį vėl įjungus; dublis apdorojamas vieną kartą;
/// po 5 nesėkmių įvykis patenka į synq.dlq.
/// </summary>
[Collection(InfrastructureCollection.Name)]
public sealed class EventsIntegrationTests(InfrastructureFixture infra) : IAsyncLifetime
{
    private const string Schema = "p03_tests";
    private const string User = "rabbitmq";

    // Fiksuotas portas – kad po brokerio perkrovimo adresas nepasikeistų.
    private readonly int _brokerPort = FreePort();
    private RabbitMqContainer _broker = null!;
    private ServiceProvider _services = null!;
    private RabbitMqConnection _rabbit = null!;

    private sealed class TestDb(DbContextOptions<TestDb> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.AddSynqOutbox(Schema);
    }

    private sealed class TestConsumer(IServiceScopeFactory scopes, RabbitMqConnection rabbit, string queue, string eventType, bool fail)
        : DurableConsumer<TestDb>(scopes, rabbit, TimeProvider.System, NullLogger.Instance)
    {
        public int Handled;

        protected override string QueueName => queue;
        protected override IReadOnlyCollection<string> EventTypes => [eventType];
        protected override IReadOnlyList<TimeSpan> RetryDelays => Enumerable.Repeat(TimeSpan.FromMilliseconds(10), 5).ToArray();

        protected override Task HandleAsync(EventEnvelope envelope, TestDb db, IServiceProvider services, CancellationToken ct)
        {
            Interlocked.Increment(ref Handled);
            return fail ? throw new InvalidOperationException("handler failed") : Task.CompletedTask;
        }
    }

    public async Task InitializeAsync()
    {
        _broker = new RabbitMqBuilder("rabbitmq:3.13").WithUsername(User).WithPassword(User)
            .WithPortBinding(_brokerPort, 5672).Build();

        var services = new ServiceCollection();
        services.AddDbContext<TestDb>(o => DatabaseSetup.Configure(o, infra.Postgres.GetConnectionString(), Schema));
        _services = services.BuildServiceProvider();
        _rabbit = new RabbitMqConnection(
            new RabbitMqOptions { Host = "127.0.0.1", Port = _brokerPort, User = User, Password = User },
            "p03-tests", NullLogger<RabbitMqConnection>.Instance);

        await using var scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TestDb>();
        await db.Database.ExecuteSqlRawAsync($"CREATE SCHEMA IF NOT EXISTS {Schema}");
        try
        {
            await db.GetService<IRelationalDatabaseCreator>().CreateTablesAsync();
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.DuplicateTable)
        {
            // Lenteles jau sukūrė ankstesnis šios klasės testas.
        }
    }

    public async Task DisposeAsync()
    {
        await _rabbit.DisposeAsync();
        await _services.DisposeAsync();
        await _broker.DisposeAsync();
    }

    [Fact]
    public async Task Command_succeeds_while_broker_is_down_and_event_is_published_when_it_returns()
    {
        var eventType = $"p03.test-{Guid.NewGuid():N}";
        var probeQueue = $"p03.probe.{Guid.NewGuid():N}";
        await _broker.StartAsync();
        await WithChannelAsync(async channel =>
        {
            await channel.ExchangeDeclareAsync(RabbitMqTopology.EventsExchange, ExchangeType.Topic, durable: true, autoDelete: false);
            await channel.QueueDeclareAsync(probeQueue, durable: true, exclusive: false, autoDelete: false);
            await channel.QueueBindAsync(probeQueue, RabbitMqTopology.EventsExchange, eventType);
        });
        await _broker.StopAsync();

        using var relay = new OutboxRelay<TestDb>(
            _services.GetRequiredService<IServiceScopeFactory>(), _rabbit, TimeProvider.System, NullLogger<OutboxRelay<TestDb>>.Instance);
        await relay.StartAsync(default);

        // Brokeris išjungtas – komanda (būsena + outbox) vis tiek įrašoma.
        var eventId = await WriteEventAsync(eventType);
        await Task.Delay(TimeSpan.FromSeconds(2));
        Assert.Null(await PublishedAtAsync(eventId));

        await _broker.StartAsync();
        await WaitUntilAsync(async () => await PublishedAtAsync(eventId) is not null, TimeSpan.FromSeconds(60));
        await relay.StopAsync(default);

        var delivered = await WithChannelAsync(channel => channel.BasicGetAsync(probeQueue, autoAck: true));
        Assert.NotNull(delivered);
        Assert.Equal(eventId.ToString(), delivered.BasicProperties.MessageId);
        Assert.Equal(eventId, JsonSerializer.Deserialize<EventEnvelope>(delivered.Body.Span, SynqJson.Options)!.EventId);
    }

    [Fact]
    public async Task Duplicate_event_is_processed_once()
    {
        await _broker.StartAsync();
        var eventType = $"p03.test-{Guid.NewGuid():N}";
        var consumer = await StartConsumerAsync(eventType, fail: false);

        var duplicate = Guid.NewGuid();
        var last = Guid.NewGuid();
        await PublishAsync(eventType, duplicate);
        await PublishAsync(eventType, duplicate);
        await PublishAsync(eventType, last);

        // prefetch = 1 → įvykiai apdorojami eilės tvarka; kai paskutinis apdorotas, dublis jau praleistas.
        await WaitUntilAsync(() => ProcessedAsync(consumer.Name, last), TimeSpan.FromSeconds(30));
        await consumer.Instance.StopAsync(default);

        Assert.Equal(2, consumer.Instance.Handled);
        await using var scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TestDb>();
        Assert.Equal(1, await db.Set<ProcessedEvent>().CountAsync(p => p.ConsumerName == consumer.Name && p.EventId == duplicate));
    }

    [Fact]
    public async Task Event_failing_five_retries_goes_to_dead_letter_queue()
    {
        await _broker.StartAsync();
        var eventType = $"p03.test-{Guid.NewGuid():N}";
        var consumer = await StartConsumerAsync(eventType, fail: true);

        var poison = Guid.NewGuid();
        await PublishAsync(eventType, poison);

        BasicGetResult? dead = null;
        await WaitUntilAsync(async () =>
        {
            dead = await WithChannelAsync(async channel =>
            {
                while (await channel.BasicGetAsync(RabbitMqTopology.DeadLetterQueue, autoAck: true) is { } message)
                    if (message.BasicProperties.MessageId == poison.ToString())
                        return message;
                return null;
            });
            return dead is not null;
        }, TimeSpan.FromSeconds(30));
        await consumer.Instance.StopAsync(default);

        Assert.Equal(6, consumer.Instance.Handled); // 1 bandymas + 5 pakartojimai
        Assert.False(await ProcessedAsync(consumer.Name, poison));
        Assert.Equal(consumer.Name, Encoding.UTF8.GetString((byte[])dead!.BasicProperties.Headers!["x-consumer"]!));
    }

    private async Task<(TestConsumer Instance, string Name)> StartConsumerAsync(string eventType, bool fail)
    {
        var queue = $"p03.{Guid.NewGuid():N}";
        var consumer = new TestConsumer(_services.GetRequiredService<IServiceScopeFactory>(), _rabbit, queue, eventType, fail);
        await consumer.StartAsync(default);
        await WaitUntilAsync(() => WithChannelAsync(async channel =>
        {
            try { return (await channel.QueueDeclarePassiveAsync(queue)).ConsumerCount > 0; }
            catch (RabbitMQ.Client.Exceptions.OperationInterruptedException) { return false; }
        }), TimeSpan.FromSeconds(30));
        return (consumer, queue);
    }

    private async Task<Guid> WriteEventAsync(string eventType)
    {
        await using var scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TestDb>();
        var eventId = new OutboxWriter(TimeProvider.System).Enqueue(db, eventType, Guid.NewGuid(), null, new { value = 1 });
        await db.SaveChangesAsync();
        return eventId;
    }

    private async Task<DateTime?> PublishedAtAsync(Guid eventId)
    {
        await using var scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TestDb>();
        return await db.Set<OutboxMessage>().Where(o => o.Id == eventId).Select(o => o.PublishedAtUtc).SingleAsync();
    }

    private async Task<bool> ProcessedAsync(string consumerName, Guid eventId)
    {
        await using var scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TestDb>();
        return await db.Set<ProcessedEvent>().AnyAsync(p => p.ConsumerName == consumerName && p.EventId == eventId);
    }

    private Task PublishAsync(string eventType, Guid eventId)
    {
        var envelope = new EventEnvelope(eventId, eventType, Guid.NewGuid(), null, 1, DateTime.UtcNow,
            JsonSerializer.SerializeToElement(new { value = 1 }, SynqJson.Options));
        var body = JsonSerializer.SerializeToUtf8Bytes(envelope, SynqJson.Options);
        return WithChannelAsync(async channel =>
        {
            await channel.BasicPublishAsync(RabbitMqTopology.EventsExchange, eventType, mandatory: false,
                new BasicProperties { MessageId = eventId.ToString(), DeliveryMode = DeliveryModes.Persistent }, body);
            return true;
        });
    }

    private async Task<T> WithChannelAsync<T>(Func<IChannel, Task<T>> action)
    {
        var factory = new ConnectionFactory { HostName = "127.0.0.1", Port = _brokerPort, UserName = User, Password = User };
        await using var connection = await factory.CreateConnectionAsync();
        await using var channel = await connection.CreateChannelAsync();
        return await action(channel);
    }

    private Task WithChannelAsync(Func<IChannel, Task> action) => WithChannelAsync(async c => { await action(c); return true; });

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, TimeSpan timeout)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!await condition())
        {
            if (stopwatch.Elapsed > timeout)
                throw new TimeoutException($"Condition not met within {timeout}.");
            await Task.Delay(200);
        }
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
