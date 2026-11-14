using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Data;

/// <summary>
/// The app's database. Each provider has a subclass with its own migration set (today only
/// Migrations/Sqlite; SQL Server is deferred, ADR 0005); consumers depend on this base type.
/// </summary>
public abstract class AdoPulseDbContext(DbContextOptions options) : DbContext(options)
{
    public DbSet<AgentSnapshot> AgentSnapshots => Set<AgentSnapshot>();

    public DbSet<CollectorRun> CollectorRuns => Set<CollectorRun>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<AgentSnapshot>(snapshot =>
        {
            snapshot.Property(s => s.Collection).HasMaxLength(256);
            snapshot.Property(s => s.PoolName).HasMaxLength(256);
            snapshot.Property(s => s.AgentName).HasMaxLength(256);
            snapshot.Property(s => s.Status).HasMaxLength(16);
            snapshot.Property(s => s.Version).HasMaxLength(64);
            snapshot.HasIndex(s => s.CapturedAt);
            snapshot.HasIndex(s => new { s.ProfileId, s.Collection, s.PoolId, s.CapturedAt });
        });

        modelBuilder.Entity<CollectorRun>(run =>
        {
            run.Property(r => r.Collection).HasMaxLength(256);
            run.Property(r => r.Job).HasMaxLength(64);
            run.Property(r => r.Error).HasMaxLength(2000);
            run.HasIndex(r => r.StartedAt);
            run.HasIndex(r => new { r.ProfileId, r.Job, r.StartedAt });
        });
    }
}
