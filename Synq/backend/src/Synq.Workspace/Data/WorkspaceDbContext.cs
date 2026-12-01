using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Synq.Common.Data;
using Synq.Common.Events.Outbox;
using Synq.Workspace.Data.Entities;

namespace Synq.Workspace.Data;

/// <summary>EF Core kontekstas, schema "workspace" (P-06 – P-09).</summary>
public sealed class WorkspaceDbContext(DbContextOptions<WorkspaceDbContext> options) : DbContext(options)
{
    public const string Schema = "workspace";

    public DbSet<WorkspaceEntity> Workspaces => Set<WorkspaceEntity>();
    public DbSet<Membership> Memberships => Set<Membership>();
    public DbSet<UserProfile> UserProfiles => Set<UserProfile>();
    public DbSet<MembershipVersion> MembershipVersions => Set<MembershipVersion>();
    public DbSet<Invitation> Invitations => Set<Invitation>();
    public DbSet<Channel> Channels => Set<Channel>();
    public DbSet<ChannelParticipant> ChannelParticipants => Set<ChannelParticipant>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<WorkspaceEntity>(e =>
        {
            e.ToTable("workspaces");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(256);
        });

        modelBuilder.Entity<Membership>(e =>
        {
            e.ToTable("members");
            e.HasKey(x => new { x.WorkspaceId, x.UserId });
            e.HasIndex(x => x.UserId);
            e.Property(x => x.Role).HasConversion<string>().HasMaxLength(20);
            e.HasOne(x => x.Workspace).WithMany(w => w.Members).HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UserProfile>(e =>
        {
            e.ToTable("user_profiles");
            e.HasKey(x => x.UserId);
            e.Property(x => x.DisplayName).HasMaxLength(200);
            e.Property(x => x.Email).HasMaxLength(254);
            e.HasIndex(x => x.Email);
        });

        modelBuilder.Entity<MembershipVersion>(e =>
        {
            e.ToTable("membership_versions");
            e.HasKey(x => new { x.ScopeId, x.UserId });
        });

        modelBuilder.Entity<Invitation>(e =>
        {
            e.ToTable("invitations");
            e.HasKey(x => x.Id);
            e.Property(x => x.Email).HasMaxLength(254);
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => new { x.WorkspaceId, x.Email });
            e.HasIndex(x => x.Email);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.HasOne(x => x.Workspace).WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Channel>(e =>
        {
            e.ToTable("channels");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.NameKey).HasMaxLength(200);
            e.HasIndex(x => new { x.WorkspaceId, x.NameKey }).IsUnique();
            e.Property(x => x.Visibility).HasConversion<string>().HasMaxLength(20);
            e.HasOne<WorkspaceEntity>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ChannelParticipant>(e =>
        {
            e.ToTable("channel_participants");
            e.HasKey(x => new { x.ChannelId, x.UserId });
            e.HasIndex(x => x.UserId);
            e.HasOne(x => x.Channel).WithMany(c => c.Participants).HasForeignKey(x => x.ChannelId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.AddSynqOutbox(Schema);
    }

    /// <summary>
    /// Sekanti membershipVersion reikšmė porai (scope, user) – atominis upsert su RETURNING,
    /// todėl dvi lygiagrečios operacijos niekada negauna tos pačios versijos.
    /// </summary>
    public async Task<long> NextMembershipVersionAsync(Guid scopeId, Guid userId, CancellationToken ct)
    {
        // ToListAsync, o ne SingleAsync: EF tada nevynioja SQL į subquery (Postgres neleidžia INSERT subquery'je).
        var result = await Database.SqlQuery<long>($"""
            INSERT INTO workspace.membership_versions (scope_id, user_id, version)
            VALUES ({scopeId}, {userId}, 1)
            ON CONFLICT (scope_id, user_id) DO UPDATE SET version = membership_versions.version + 1
            RETURNING version AS "Value"
            """).ToListAsync(ct);
        return result[0];
    }
}

/// <summary>Naudoja tik <c>dotnet ef migrations add</c>.</summary>
public sealed class WorkspaceDbContextDesignFactory : IDesignTimeDbContextFactory<WorkspaceDbContext>
{
    public WorkspaceDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<WorkspaceDbContext>();
        DatabaseSetup.Configure(options, "Host=localhost;Database=synq", WorkspaceDbContext.Schema);
        return new WorkspaceDbContext(options.Options);
    }
}
