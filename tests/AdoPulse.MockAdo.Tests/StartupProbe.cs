using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;

namespace AdoPulse.MockAdo.Tests;

/// <summary>
/// Starts the real mock host (through <see cref="MockHost"/>, exactly as Program.cs does) and reports
/// the startup exception, if any. Used for tests that expect startup to fail: WebApplicationFactory's
/// deferred host sometimes reports ObjectDisposedException instead of the real startup error.
/// </summary>
public static class StartupProbe
{
    public static async Task<Exception?> StartAsync(string? pat, string? adminKey, string? secretsDirectory = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Production",
            ApplicationName = typeof(Program).Assembly.GetName().Name,
            ContentRootPath = AppContext.BaseDirectory,
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["MockAdo:Pat"] = pat ?? "",
            ["MockAdo:AdminKey"] = adminKey ?? "",
            ["MockAdo:Scenario"] = "default",
            ["Secrets:Directory"] = secretsDirectory,
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        try
        {
            MockHost.ConfigureServices(builder);
            await using var app = builder.Build();
            MockHost.ConfigurePipeline(app);
            await app.StartAsync(TestContext.Current.CancellationToken);
            await app.StopAsync(TestContext.Current.CancellationToken);
            return null;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return error;
        }
    }
}
