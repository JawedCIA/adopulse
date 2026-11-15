using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace AdoPulse.Data;

/// <summary>
/// SQLite flavor. SQLite cannot compare or sort DateTimeOffset in queries, so times are stored as
/// UTC ticks (INTEGER): they compare and sort correctly and read back as UTC.
/// </summary>
public sealed class SqliteAdoPulseDbContext(DbContextOptions<SqliteAdoPulseDbContext> options) : AdoPulseDbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        // Profile names and usernames are unique, and found, regardless of case.
        modelBuilder.Entity<ConnectionProfile>().Property(profile => profile.Name).UseCollation("NOCASE");
        modelBuilder.Entity<AppUser>().Property(user => user.Username).UseCollation("NOCASE");
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<UtcTicksConverter>();
    }

    private sealed class UtcTicksConverter() : ValueConverter<DateTimeOffset, long>(
        value => value.UtcTicks,
        ticks => new DateTimeOffset(ticks, TimeSpan.Zero));
}
