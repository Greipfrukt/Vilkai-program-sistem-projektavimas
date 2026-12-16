using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Synq.Common.Contracts;
using Synq.Common.Data;
using Synq.Common.Events.Outbox;

namespace Synq.Notification.Data;

// Notification serviso duomenys (schema "notification", A-08).

/// <summary>In-app pranešimas vienam gavėjui. Unikalus (RecipientUserId, SourceEventId) – vienas įvykis sukuria jį vieną kartą.</summary>
public sealed class NotificationRecord
{
    public Guid Id { get; set; }
    public Guid RecipientUserId { get; set; }
    public NotificationType Type { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid ConversationId { get; set; }
    public Guid MessageId { get; set; }
    public Guid ActorUserId { get; set; }
    public required string ActorDisplayName { get; set; }
    public required string Preview { get; set; }
    public bool Read { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public Guid SourceEventId { get; set; }
}

/// <summary>Pokalbio tipas iš <c>conversation.created</c> – DIRECT/GROUP žinutės kuria DIRECT_MESSAGE pranešimus.</summary>
public sealed class KnownConversation
{
    public Guid Id { get; set; }
    public ConversationType Type { get; set; }
}

/// <summary>Vartotojų vardai iš <c>user.profile-updated</c> – peržiūroje <c>&lt;@id&gt;</c> keičiamas į <c>@Vardas</c>.</summary>
public sealed class KnownUser
{
    public Guid UserId { get; set; }
    public required string DisplayName { get; set; }
    public int ProfileVersion { get; set; }
}

public sealed class NotificationDbContext(DbContextOptions<NotificationDbContext> options) : DbContext(options)
{
    public const string Schema = "notification";

    public DbSet<NotificationRecord> Notifications => Set<NotificationRecord>();
    public DbSet<KnownConversation> Conversations => Set<KnownConversation>();
    public DbSet<KnownUser> Users => Set<KnownUser>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<NotificationRecord>(e =>
        {
            e.ToTable("notifications");
            e.HasKey(x => x.Id);
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ActorDisplayName).HasMaxLength(200);
            e.Property(x => x.Preview).HasMaxLength(200);
            e.HasIndex(x => new { x.RecipientUserId, x.SourceEventId }).IsUnique();
            e.HasIndex(x => new { x.RecipientUserId, x.WorkspaceId, x.CreatedAtUtc });
            e.HasIndex(x => x.MessageId);
        });

        modelBuilder.Entity<KnownConversation>(e =>
        {
            e.ToTable("conversations");
            e.HasKey(x => x.Id);
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(20);
        });

        modelBuilder.Entity<KnownUser>(e =>
        {
            e.ToTable("users");
            e.HasKey(x => x.UserId);
            e.Property(x => x.DisplayName).HasMaxLength(200);
        });

        modelBuilder.AddSynqOutbox(Schema);
    }
}

/// <summary>Naudoja tik <c>dotnet ef migrations add</c>.</summary>
public sealed class NotificationDbContextDesignFactory : IDesignTimeDbContextFactory<NotificationDbContext>
{
    public NotificationDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<NotificationDbContext>();
        DatabaseSetup.Configure(options, "Host=localhost;Database=synq", NotificationDbContext.Schema);
        return new NotificationDbContext(options.Options);
    }
}
