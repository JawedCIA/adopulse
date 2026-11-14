using System.Net.Http.Headers;
using System.Text;
using AdoPulse.MockAdo.Tests.Simulation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.MockAdo.Tests;

/// <summary>
/// Hosts the mock in memory with a known test PAT, admin key, and one collection, on a clock
/// that only moves when a test moves it.
/// </summary>
public class MockAdoFactory : WebApplicationFactory<Program>
{
    // Obviously fake value, used only by tests.
    public const string TestPat = "example-pat-for-tests-only";
    public const string TestAdminKey = "example-admin-key-for-tests-only";
    public const string AdminKeyHeader = "X-Mock-Admin-Key";
    public const string Collection = "DefaultCollection";
    public const string ThrowPath = "/__test/throw";

    protected virtual string? Pat => TestPat;

    protected virtual string? AdminKey => TestAdminKey;

    public ManualTimeProvider Clock { get; } = new();

    public HttpClient CreateAuthenticatedClient(string username = "someone", string? pat = null)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = BasicHeader(username, pat ?? TestPat);
        return client;
    }

    public static AuthenticationHeaderValue BasicHeader(string username, string password) =>
        new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{username}:{password}")));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.UseSetting("MockAdo:Pat", Pat ?? "");
        builder.UseSetting("MockAdo:AdminKey", AdminKey ?? "");
        builder.UseSetting("MockAdo:Collections:0", Collection);
        builder.UseSetting("MockAdo:Scenario", "default");
        builder.ConfigureServices(services =>
        {
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton<IStartupFilter, ThrowingRouteStartupFilter>();
        });
    }

    /// <summary>Adds a route that throws, only in tests, to prove unexpected errors leak nothing.</summary>
    private sealed class ThrowingRouteStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.Use((HttpContext context, RequestDelegate _) =>
                context.Request.Path == ThrowPath
                    ? throw new InvalidOperationException("secret internal detail at C:\\internal\\path")
                    : Task.CompletedTask);
        };
    }
}
