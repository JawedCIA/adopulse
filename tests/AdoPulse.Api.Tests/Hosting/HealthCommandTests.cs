using AdoPulse.Api.Health;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Hosting;

/// <summary>F-075: `AdoPulse.Api health`, Docker's health check in an image with no shell or curl.</summary>
public sealed class HealthCommandTests : IAsyncDisposable
{
    private readonly StringWriter _output = new();
    private readonly StringWriter _errors = new();
    private WebApplication? _app;

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }
        await _output.DisposeAsync();
        await _errors.DisposeAsync();
    }

    /// <summary>A real listener on a free loopback port that answers the readiness path as given.</summary>
    private async Task<int> ServeAsync(int status, string body)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _app = builder.Build();
        _app.MapGet(HealthEndpoints.ReadyPath, (HttpContext context) =>
        {
            context.Response.StatusCode = status;
            return context.Response.WriteAsync(body);
        });
        await _app.StartAsync(TestContext.Current.CancellationToken);
        var address = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        return new Uri(address).Port;
    }

    private Task<int> RunAsync(string[] args, string? httpPorts = null) =>
        HealthCommand.RunAsync(args, name => name == "ASPNETCORE_HTTP_PORTS" ? httpPorts : null, _output, _errors,
            TestContext.Current.CancellationToken);

    [Fact]
    public async Task Is_healthy_when_the_readiness_probe_says_healthy_on_the_port_the_app_listens_on()
    {
        var port = await ServeAsync(200, "Healthy");

        Assert.Equal(0, await RunAsync([], httpPorts: $"{port};9999"));
        Assert.Contains("Healthy", _output.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(503, "Unhealthy")]
    [InlineData(200, "Degraded")]
    [InlineData(500, "")]
    public async Task Is_unhealthy_for_any_other_answer(int status, string body)
    {
        var port = await ServeAsync(status, body);

        Assert.Equal(1, await RunAsync(["--port", $"{port}"]));
        Assert.Contains("not ready", _errors.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Is_unhealthy_when_nothing_answers()
    {
        var port = await ServeAsync(200, "Healthy");
        await _app!.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, await RunAsync(["--port", $"{port}"]));
        Assert.Contains("did not answer", _errors.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Uses_port_8080_when_the_app_names_none()
    {
        Assert.Equal(8080, HealthCommand.PortFrom(_ => null));
        Assert.Equal(5000, HealthCommand.PortFrom(name => name == "ASPNETCORE_HTTP_PORTS" ? "5000" : null));
    }

    [Theory]
    [InlineData("--port", "0")]
    [InlineData("--port", "70000")]
    [InlineData("--port", "x")]
    [InlineData("--url", "http://example.com/health/ready")]
    public async Task Refuses_anything_but_a_port_on_this_machine(string option, string value)
    {
        Assert.Equal(1, await RunAsync([option, value]));
        Assert.Contains("Usage: AdoPulse.Api health", _errors.ToString(), StringComparison.Ordinal);
    }
}
