using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Synq.Common.Contracts;
using Synq.Common.Data;
using Synq.Messaging.Data;
using Synq.Messaging.Data.Entities;
using Synq.Messaging.Domain;
using Synq.TestKit;

namespace Synq.Messaging.Tests;

/// <summary>
/// Neperskaitytų skaičiai viena užklausa: rezultatas turi sutapti su paprastu skaičiavimu (seq &gt; lastRead,
/// neištrintos, ne mano; mentions – iš jų su mano paminėjimu) bet kokiam pokalbių ir žymeklių deriniui.
/// </summary>
[Collection(InfrastructureCollection.Name)]
public sealed class UnreadTests(InfrastructureFixture infra) : IAsyncLifetime
{
    private readonly MessagingHost _host = new(infra, rateLimit: false);

    public async Task InitializeAsync() => await _host.WithDbAsync(db => db.Database.CanConnectAsync()); // paleidžia migracijas

    public async Task DisposeAsync() => await _host.DisposeAsync();

    /// <summary>Skaičiuoja SQL užklausas ir išsaugo jų tekstą.</summary>
    private sealed class CommandCounter : DbCommandInterceptor
    {
        public int Count => Commands.Count;
        public List<string> Commands { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken ct = default)
        {
            lock (Commands)
                Commands.Add(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, ct);
        }
    }

    private MessagingDbContext CountingContext(CommandCounter counter)
    {
        var options = new DbContextOptionsBuilder<MessagingDbContext>();
        DatabaseSetup.Configure(options, infra.Postgres.GetConnectionString(), MessagingDbContext.Schema).AddInterceptors(counter);
        return new MessagingDbContext(options.Options);
    }

    [Fact]
    public async Task Counts_match_naive_calculation_and_use_one_query_for_all_conversations()
    {
        var random = new Random(20261207);
        var me = Guid.NewGuid();
        var others = new[] { Guid.NewGuid(), Guid.NewGuid() };
        var workspace = Guid.NewGuid();
        var conversations = Enumerable.Range(0, 8).Select(_ => Guid.CreateVersion7()).ToList();
        var messages = new List<Message>();

        await _host.WithDbAsync(async db =>
        {
            foreach (var (conversationId, index) in conversations.Select((c, i) => (c, i)))
            {
                // Paskutinis pokalbis – be žinučių.
                var count = index == conversations.Count - 1 ? 0 : random.Next(5, 40);
                db.Conversations.Add(new Conversation
                {
                    Id = conversationId, WorkspaceId = workspace, Type = ConversationType.Group, LastSeq = count, CreatedAtUtc = DateTime.UtcNow,
                });
                for (var seq = 1; seq <= count; seq++)
                {
                    var message = new Message
                    {
                        Id = Guid.CreateVersion7(), ConversationId = conversationId, Seq = seq, Kind = MessageKind.User,
                        SenderId = random.Next(4) == 0 ? me : others[random.Next(others.Length)],
                        Text = $"#{seq}", CreatedAtUtc = DateTime.UtcNow, Deleted = random.Next(6) == 0,
                    };
                    if (random.Next(3) == 0)
                        message.Mentions.Add(new MessageMention { UserId = me });
                    if (random.Next(4) == 0)
                        message.Mentions.Add(new MessageMention { UserId = others[0] });
                    messages.Add(message);
                    db.Messages.Add(message);
                }
            }
            await db.SaveChangesAsync();
        });

        // Įvairūs žymekliai: 0, viduryje, ties pabaiga, už pabaigos.
        var lastRead = conversations.ToDictionary(c => c, c => (long)random.Next(0, 45));
        lastRead[conversations[0]] = 0;

        var counter = new CommandCounter();
        var options = new DbContextOptionsBuilder<MessagingDbContext>();
        DatabaseSetup.Configure(options, infra.Postgres.GetConnectionString(), MessagingDbContext.Schema).AddInterceptors(counter);
        await using var db = new MessagingDbContext(options.Options);

        var actual = await Unread.CountAsync(db, me, lastRead, CancellationToken.None);

        Assert.Equal(1, counter.Count);
        Assert.Equal(conversations.Order(), actual.Keys.Order());
        foreach (var conversationId in conversations)
        {
            var unread = messages.Where(m => m.ConversationId == conversationId && m.Seq > lastRead[conversationId] && !m.Deleted && m.SenderId != me).ToList();
            Assert.Equal(new UnreadCounts(unread.Count, unread.Count(m => m.Mentions.Any(x => x.UserId == me))), actual[conversationId]);
        }
        Assert.Contains(actual.Values, c => c.UnreadCount > 0 && c.MentionCount > 0);
        Assert.Equal(new UnreadCounts(0, 0), actual[conversations[^1]]);
    }

    /// <summary>
    /// Reikšmės turi būti SQL parametrai, ne literalai: kitaip kiekvienas kvietimas – naujas SQL tekstas
    /// (EF kompiliuoja iš naujo, Postgres nepanaudoja plano). SQL tekstas turi priklausyti tik nuo pokalbių skaičiaus.
    /// </summary>
    [Fact]
    public async Task Values_are_sent_as_parameters_so_sql_text_depends_only_on_conversation_count()
    {
        var me = Guid.NewGuid();
        var first = new Dictionary<Guid, long> { [Guid.NewGuid()] = 5, [Guid.NewGuid()] = 17 };
        var second = new Dictionary<Guid, long> { [Guid.NewGuid()] = 9, [Guid.NewGuid()] = 2 };
        var counter = new CommandCounter();
        await using var db = CountingContext(counter);

        await Unread.CountAsync(db, me, first, CancellationToken.None);
        await Unread.CountAsync(db, Guid.NewGuid(), second, CancellationToken.None);

        Assert.Equal(2, counter.Count);
        Assert.Equal(counter.Commands[0], counter.Commands[1]);
        foreach (var id in first.Keys.Concat(second.Keys).Append(me))
            Assert.DoesNotContain(id.ToString(), counter.Commands[0], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task No_conversations_means_no_query()
    {
        var counter = new CommandCounter();
        var options = new DbContextOptionsBuilder<MessagingDbContext>();
        DatabaseSetup.Configure(options, infra.Postgres.GetConnectionString(), MessagingDbContext.Schema).AddInterceptors(counter);
        await using var db = new MessagingDbContext(options.Options);

        Assert.Empty(await Unread.CountAsync(db, Guid.NewGuid(), new Dictionary<Guid, long>(), CancellationToken.None));
        Assert.Equal(0, counter.Count);
    }
}
