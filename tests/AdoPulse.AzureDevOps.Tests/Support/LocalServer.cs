using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AdoPulse.AzureDevOps.Tests.Support;

/// <summary>
/// A real Kestrel server on a free loopback port, plain HTTP or HTTPS with a given certificate, for
/// behavior only a real socket shows: redirects, authentication challenges, and TLS.
/// </summary>
public sealed class LocalServer : IAsyncDisposable
{
    private readonly WebApplication _app;

    private LocalServer(WebApplication app, Uri address)
    {
        _app = app;
        Address = address;
    }

    public Uri Address { get; }

    /// <summary>Every Authorization header the server received, in order (null when absent).</summary>
    public List<string?> AuthorizationHeaders { get; } = [];

    public List<string> Paths { get; } = [];

    public static async Task<LocalServer> StartAsync(Action<IEndpointRouteBuilder> routes, X509Certificate2? certificate = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(System.Net.IPAddress.Loopback, 0, listen =>
        {
            if (certificate is not null)
            {
                listen.UseHttps(certificate);
            }
        }));
        var app = builder.Build();
        LocalServer? server = null;
        app.Use(async (context, next) =>
        {
            lock (server!.Paths)
            {
                server.Paths.Add(context.Request.Path + context.Request.QueryString);
                server.AuthorizationHeaders.Add(context.Request.Headers.Authorization.FirstOrDefault());
            }
            await next(context);
        });
        routes(app);
        await app.StartAsync(TestContext.Current.CancellationToken);
        var bound = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single());
        // Kestrel reports 127.0.0.1; certificates in these tests name "localhost".
        var address = new UriBuilder(bound) { Host = certificate is null ? bound.Host : "localhost", Path = "/tfs/" }.Uri;
        server = new LocalServer(app, address);
        return server;
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync(CancellationToken.None);
        await _app.DisposeAsync();
    }
}
