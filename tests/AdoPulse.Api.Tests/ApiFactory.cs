using AdoPulse.Api.Database;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AdoPulse.Api.Tests;

/// <summary>Hosts the API in memory on its own SQLite file, with database settings a test can change.</summary>
public sealed class ApiFactory(TestDatabaseFile database, IReadOnlyDictionary<string, string?>? settings = null)
    : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.UseSetting("Database:Provider", "Sqlite");
        builder.UseSetting("ConnectionStrings:AdoPulse", database.ConnectionString);
        foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
        {
            builder.UseSetting(key, value);
        }
    }

    public static Task<int> MigrateAsync(TestDatabaseFile database, params string[] extraArgs) =>
        MigrateCommand.RunAsync(
            ["--Database:Provider=Sqlite", $"--ConnectionStrings:AdoPulse={database.ConnectionString}", .. extraArgs],
            TextWriter.Null, TextWriter.Null, TestContext.Current.CancellationToken);
}
