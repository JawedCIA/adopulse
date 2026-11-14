using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace AdoPulse.Data;

// Used only by `dotnet ef migrations add`. The connection strings are placeholders: generating
// migrations never connects. Real connections come from configuration at runtime.

internal sealed class SqliteDesignTimeFactory : IDesignTimeDbContextFactory<SqliteAdoPulseDbContext>
{
    public SqliteAdoPulseDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<SqliteAdoPulseDbContext>().UseSqlite("Data Source=design-time.db").Options);
}
