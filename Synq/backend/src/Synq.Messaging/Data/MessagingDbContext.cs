using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Synq.Common.Data;
using Synq.Common.Events.Outbox;
using Synq.Messaging.Data.Entities;

namespace Synq.Messaging.Data;

/// <summary>EF Core kontekstas, schema "messaging" (R-01).</summary>
public sealed class MessagingDbContext(DbContextOptions<MessagingDbContext> options) : DbContext(options)
{
    public const string Schema = "messaging";

    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<ConversationParticipant> Participants => Set<ConversationParticipant>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<MessageMention> Mentions => Set<MessageMention>();
    public DbSet<Reaction> Reactions => Set<Reaction>();
    public DbSet<AuditRecord> AuditRecords => Set<AuditRecord>();
    public DbSet<UserProjection> Users => Set<UserProjection>();
    public DbSet<WorkspaceMemberProjection> WorkspaceMembers => Set<WorkspaceMemberProjection>();
    public DbSet<ChannelMembershipVersion> ChannelMembershipVersions => Set<ChannelMembershipVersion>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<Conversation>(e =>
        {
            e.ToTable("conversations");
            e.HasKey(x => x.Id);
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ChannelVisibility).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.DirectKey).HasMaxLength(80);
            e.HasIndex(x => new { x.WorkspaceId, x.DirectKey }).IsUnique().HasFilter("direct_key IS NOT NULL");
            e.HasIndex(x => x.WorkspaceId);
            // Dvi instancijos konkuruoja dėl messaging.events: senesnis įvykis negali perrašyti naujesnio.
            e.Property(x => x.ChannelVersion).IsConcurrencyToken();
        });

        modelBuilder.Entity<ConversationParticipant>(e =>
        {
            e.ToTable("conversation_participants");
            e.HasKey(x => new { x.ConversationId, x.UserId });
            e.HasIndex(x => x.UserId);
            e.HasOne(x => x.Conversation).WithMany(c => c.Participants).HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Message>(e =>
        {
            e.ToTable("messages");
            e.HasKey(x => x.Id);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.DeletedBy).HasConversion<string>().HasMaxLength(20);
            // Seq – vienintelis tvarkos raktas; unikalumas garantuoja „be dublių“ net jei užraktas kada nors būtų pamirštas.
            e.HasIndex(x => new { x.ConversationId, x.Seq }).IsUnique();
            // Idempotencija: pakartotas clientRequestId → ta pati žinutė (NULL'ai Postgres'e nesikerta).
            e.HasIndex(x => new { x.ConversationId, x.ClientRequestId }).IsUnique();
            e.HasIndex(x => new { x.ParentMessageId, x.Seq });
            e.HasOne<Conversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Mentions).WithOne().HasForeignKey(x => x.MessageId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MessageMention>(e =>
        {
            e.ToTable("message_mentions");
            e.HasKey(x => new { x.MessageId, x.UserId });
            e.HasIndex(x => x.UserId);
        });

        modelBuilder.Entity<Reaction>(e =>
        {
            e.ToTable("reactions");
            e.HasKey(x => new { x.MessageId, x.UserId, x.Emoji });
            e.Property(x => x.Emoji).HasMaxLength(32);
            e.HasOne<Message>().WithMany().HasForeignKey(x => x.MessageId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AuditRecord>(e =>
        {
            e.ToTable("audit_records");
            e.HasKey(x => x.Id);
            e.Property(x => x.Action).HasMaxLength(50);
            e.Property(x => x.Reason).HasMaxLength(200);
            e.HasIndex(x => x.MessageId);
        });

        modelBuilder.Entity<UserProjection>(e =>
        {
            e.ToTable("users");
            e.HasKey(x => x.UserId);
            e.Property(x => x.DisplayName).HasMaxLength(200);
            e.Property(x => x.ProfileVersion).IsConcurrencyToken();
        });

        modelBuilder.Entity<WorkspaceMemberProjection>(e =>
        {
            e.ToTable("workspace_members");
            e.HasKey(x => new { x.WorkspaceId, x.UserId });
            e.HasIndex(x => x.UserId);
            e.Property(x => x.Role).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.MembershipVersion).IsConcurrencyToken();
        });

        modelBuilder.Entity<ChannelMembershipVersion>(e =>
        {
            e.ToTable("channel_membership_versions");
            e.HasKey(x => new { x.ChannelId, x.UserId });
            e.Property(x => x.Version).IsConcurrencyToken();
        });

        modelBuilder.AddSynqOutbox(Schema);
    }
}

/// <summary>Naudoja tik <c>dotnet ef migrations add</c>.</summary>
public sealed class MessagingDbContextDesignFactory : IDesignTimeDbContextFactory<MessagingDbContext>
{
    public MessagingDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<MessagingDbContext>();
        DatabaseSetup.Configure(options, "Host=localhost;Database=synq", MessagingDbContext.Schema);
        return new MessagingDbContext(options.Options);
    }
}
