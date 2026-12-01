using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Synq.Auth.Data.Entities;
using Synq.Common.Data;
using Synq.Common.Events.Outbox;

namespace Synq.Auth.Data;

/// <summary>EF Core kontekstas, schema "auth" (P-05).</summary>
public sealed class AuthDbContext(DbContextOptions<AuthDbContext> options) : DbContext(options)
{
    public const string Schema = "auth";

    public DbSet<User> Users => Set<User>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<WorkspaceMembershipProjection> WorkspaceMemberships => Set<WorkspaceMembershipProjection>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<User>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Email).HasMaxLength(254);
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.DisplayName).HasMaxLength(200);
            e.Property(x => x.PasswordHash).HasMaxLength(200);
            e.Property(x => x.ProfileVersion).IsConcurrencyToken();
        });

        modelBuilder.Entity<Session>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => x.UserId);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<WorkspaceMembershipProjection>(e =>
        {
            e.ToTable("workspace_membership");
            e.HasKey(x => new { x.WorkspaceId, x.UserId });
            e.HasIndex(x => x.UserId);
        });

        modelBuilder.AddSynqOutbox(Schema);
    }
}

/// <summary>Naudoja tik <c>dotnet ef migrations add</c> (be veikiančios DB ir konfigūracijos).</summary>
public sealed class AuthDbContextDesignFactory : IDesignTimeDbContextFactory<AuthDbContext>
{
    public AuthDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<AuthDbContext>();
        DatabaseSetup.Configure(options, "Host=localhost;Database=synq", AuthDbContext.Schema);
        return new AuthDbContext(options.Options);
    }
}
