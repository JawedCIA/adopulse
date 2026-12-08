using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests;

/// <summary>
/// Starts the real API host (through <see cref="ApiHost"/>, exactly as Program.cs does) on Kestrel at
/// a free loopback port. <see cref="StartAsync"/> reports the startup exception, if any: tests that
/// expect startup to fail use it because WebApplicationFactory's deferred host sometimes reports
/// ObjectDisposedException instead of the real startup error. <see cref="RunAsync"/> keeps the host
/// running for tests that need real server behavior the in-memory TestServer lacks, such as body size limits.
/// </summary>
public static class StartupProbe
{
    public static async Task<Exception?> StartAsync(
        IReadOnlyDictionary<string, string?>? settings = null, string environment = "Production")
    {
        using var database = new TestDatabaseFile();
        return await StartAsync(database, settings, environment);
    }

    /// <summary>As <see cref="StartAsync(IReadOnlyDictionary{string, string?}?, string)"/>, on a database the test prepared.</summary>
    public static async Task<Exception?> StartAsync(
        TestDatabaseFile database, IReadOnlyDictionary<string, string?>? settings = null, string environment = "Production")
    {
        try
        {
            await using var app = Build(database, settings, environment);
            await app.StartAsync(TestContext.Current.CancellationToken);
            await app.StopAsync(TestContext.Current.CancellationToken);
            return null;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return error;
        }
    }

    public static async Task<RunningApi> RunAsync(
        IReadOnlyDictionary<string, string?>? settings = null, string environment = "Production")
    {
        var database = new TestDatabaseFile();
        var app = Build(database, settings, environment);
        await app.StartAsync(TestContext.Current.CancellationToken);
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        return new RunningApi(app, database, new Uri(address));
    }

    private static WebApplication Build(
        TestDatabaseFile database, IReadOnlyDictionary<string, string?>? settings, string environment)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = environment,
            ApplicationName = typeof(Program).Assembly.GetName().Name,
            ContentRootPath = AppContext.BaseDirectory,
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Database:Provider"] = "Sqlite",
            ["ConnectionStrings:AdoPulse"] = database.ConnectionString,
            ["Database:MigrateOnStartup"] = "true",
            ["DataProtection:KeysPath"] = Path.Combine(database.Folder, "keys"),
            ["DataProtection:CertificatePath"] = TestCertificate.PfxPath,
            ["Auth:Mode"] = "Negotiate",
            ["Collector:Mode"] = "Disabled",
        });
        if (settings is not null)
        {
            builder.Configuration.AddInMemoryCollection(settings);
        }
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        ApiHost.ConfigureServices(builder);
        var app = builder.Build();
        ApiHost.ConfigurePipeline(app);
        return app;
    }

    /// <summary>A started host and its database; disposing stops the host and deletes the database.</summary>
    public sealed class RunningApi(WebApplication app, TestDatabaseFile database, Uri address) : IAsyncDisposable
    {
        public Uri Address { get; } = address;

        public IServiceProvider Services => app.Services;

        public HttpClient CreateClient() => new() { BaseAddress = Address };

        public async ValueTask DisposeAsync()
        {
            await app.StopAsync(CancellationToken.None);
            await app.DisposeAsync();
            database.Dispose();
        }
    }
}
