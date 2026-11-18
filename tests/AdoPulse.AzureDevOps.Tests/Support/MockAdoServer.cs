using AdoPulse.MockAdo;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AdoPulse.AzureDevOps.Tests.Support;

/// <summary>
/// The real mock Azure DevOps Server on Kestrel at a free loopback port, default scenario, for
/// contract tests: the client talks to it over a real socket, exactly as it would to ADO.
/// </summary>
public sealed class MockAdoServer : IAsyncLifetime
{
    public const string Pat = "example-pat-for-client-tests";
    public const string Collection = "DefaultCollection";

    private WebApplication? _app;

    public Uri BaseUrl { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Production",
            ApplicationName = typeof(MockHost).Assembly.GetName().Name,
            ContentRootPath = AppContext.BaseDirectory,
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["MockAdo:Pat"] = Pat,
            ["MockAdo:AdminKey"] = "example-admin-key-for-client-tests",
            ["MockAdo:Scenario"] = "default",
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        MockHost.ConfigureServices(builder);
        _app = builder.Build();
        MockHost.ConfigurePipeline(_app);
        await _app.StartAsync();
        BaseUrl = new Uri(_app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single() + "/");
    }

    /// <summary>Moves the mock's simulated time forward through its control endpoint.</summary>
    public async Task AdvanceAsync(TimeSpan by)
    {
        using var http = new HttpClient { BaseAddress = BaseUrl };
        using var request = new HttpRequestMessage(HttpMethod.Post, $"_mock/advance?seconds={(int)by.TotalSeconds}");
        request.Headers.Add("X-Mock-Admin-Key", "example-admin-key-for-client-tests");
        using var response = await http.SendAsync(request, TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
    }

    public AdoConnection Connection(string? pat = Pat) => new()
    {
        BaseUrl = BaseUrl,
        AuthMode = AdoAuthMode.Pat,
        Secret = pat,
    };

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }
}
