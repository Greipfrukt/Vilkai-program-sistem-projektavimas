using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Synq.Common.Contracts;
using Synq.Common.Data;
using Synq.Common.Events.Outbox;

namespace Synq.Search.Data;

// Search serviso duomenys (schema "search", A-07). Viskas – projekcijos iš įvykių (search.events):
// žinutės indeksas, pokalbiai (vardams ir tipui), DIRECT/GROUP dalyviai ir vartotojų vardai.
// Teisės čia NElaikomos – jas kiekvienai užklausai klausiame Workspace ir Messaging (AccessFilter).

/// <summary>Indeksuota USER žinutė. Ištrinta žinutė iš indekso pašalinama.</summary>
public sealed class IndexedMessage
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid ConversationId { get; set; }
    public long Seq { get; set; }
    public Guid SenderId { get; set; }

    /// <summary>Siuntėjo vardas žinutės metu – jei vartotojų projekcijoje jo dar nėra.</summary>
    public required string SenderName { get; set; }

    /// <summary>Tekstas su paminėjimais kaip <c>@Vardas</c> – pagal jį ieškoma ir iš jo daromas fragmentas.</summary>
    public required string Text { get; set; }

    public int EditVersion { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

/// <summary>Pokalbis: CHANNEL (Id = channelId, Name – kanalo pavadinimas) arba DIRECT/GROUP (Name = null).</summary>
public sealed class SearchConversation
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public ConversationType Type { get; set; }
    public string? Name { get; set; }

    /// <summary>channel.updated taikomas tik su didesne versija.</summary>
    public long ChannelVersion { get; set; }
}

/// <summary>DIRECT/GROUP dalyvis – tik pokalbio vardui sudaryti („Ana, Bob“).</summary>
public sealed class SearchParticipant
{
    public Guid ConversationId { get; set; }
    public Guid UserId { get; set; }
}

public sealed class SearchUser
{
    public Guid UserId { get; set; }
    public required string DisplayName { get; set; }
    public int ProfileVersion { get; set; }
}

public sealed class SearchDbContext(DbContextOptions<SearchDbContext> options) : DbContext(options)
{
    public const string Schema = "search";

    public DbSet<IndexedMessage> Messages => Set<IndexedMessage>();
    public DbSet<SearchConversation> Conversations => Set<SearchConversation>();
    public DbSet<SearchParticipant> Participants => Set<SearchParticipant>();
    public DbSet<SearchUser> Users => Set<SearchUser>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<IndexedMessage>(e =>
        {
            e.ToTable("messages");
            e.HasKey(x => x.Id);
            e.Property(x => x.SenderName).HasMaxLength(200);
            e.Property(x => x.Text).HasMaxLength(8000);
            // Paieška visada apribota skaitomais pokalbiais, todėl pagrindinis indeksas – pokalbis + laikas.
            e.HasIndex(x => new { x.ConversationId, x.CreatedAtUtc });
            e.HasIndex(x => x.WorkspaceId);
        });

        modelBuilder.Entity<SearchConversation>(e =>
        {
            e.ToTable("conversations");
            e.HasKey(x => x.Id);
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.ChannelVersion).IsConcurrencyToken();
        });

        modelBuilder.Entity<SearchParticipant>(e =>
        {
            e.ToTable("participants");
            e.HasKey(x => new { x.ConversationId, x.UserId });
        });

        modelBuilder.Entity<SearchUser>(e =>
        {
            e.ToTable("users");
            e.HasKey(x => x.UserId);
            e.Property(x => x.DisplayName).HasMaxLength(200);
            e.Property(x => x.ProfileVersion).IsConcurrencyToken();
        });

        modelBuilder.AddSynqOutbox(Schema);
    }
}

/// <summary>Naudoja tik <c>dotnet ef migrations add</c>.</summary>
public sealed class SearchDbContextDesignFactory : IDesignTimeDbContextFactory<SearchDbContext>
{
    public SearchDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<SearchDbContext>();
        DatabaseSetup.Configure(options, "Host=localhost;Database=synq", SearchDbContext.Schema);
        return new SearchDbContext(options.Options);
    }
}
