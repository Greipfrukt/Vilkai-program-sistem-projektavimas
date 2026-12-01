using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Synq.Common.Data;
using Synq.Common.Events;
using Synq.Common.Events.Consuming;
using Synq.Common.Events.Outbox;

namespace Synq.Common.Tests;

public class OutboxSchemaTests
{
    private const string ConnectionString = "Host=127.0.0.1;Database=x";

    private sealed class WithSchemaDb(DbContextOptions<WithSchemaDb> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.AddSynqOutbox("sample");
    }

    private sealed class WithoutSchemaDb(DbContextOptions<WithoutSchemaDb> options) : DbContext(options);

    [Theory]
    [InlineData(typeof(OutboxMessage), "outbox")]
    [InlineData(typeof(ProcessedEvent), "processed_event")]
    public void Tables_are_created_in_the_service_schema(Type entity, string table)
    {
        var options = new DbContextOptionsBuilder<WithSchemaDb>();
        DatabaseSetup.Configure(options, ConnectionString, "sample");
        using var db = new WithSchemaDb(options.Options);

        var type = db.Model.FindEntityType(entity)!;
        Assert.Equal(("sample", table), (type.GetSchema(), type.GetTableName()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Empty_schema_is_rejected(string schema) =>
        Assert.Throws<ArgumentException>(() => new ModelBuilder().AddSynqOutbox(schema));

    [Fact]
    public async Task Relay_fails_instead_of_falling_back_to_public()
    {
        var services = new ServiceCollection();
        services.AddDbContext<WithoutSchemaDb>(o => DatabaseSetup.Configure(o, ConnectionString, "sample"));
        await using var provider = services.BuildServiceProvider();
        await using var rabbit = new RabbitMqConnection(new RabbitMqOptions(), "tests", NullLogger<RabbitMqConnection>.Instance);
        using var relay = new OutboxRelay<WithoutSchemaDb>(
            provider.GetRequiredService<IServiceScopeFactory>(), rabbit, TimeProvider.System,
            NullLogger<OutboxRelay<WithoutSchemaDb>>.Instance);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await relay.StartAsync(CancellationToken.None);
            await relay.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10));
        });
        Assert.Contains("no default schema", ex.Message);
    }
}
