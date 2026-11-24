using System.Net;
using System.Text.Json;
using AdoPulse.Api.Alerting;
using AdoPulse.Api.Tests.Alerting.Support;
using AdoPulse.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AdoPulse.Api.Tests.Alerting;

/// <summary>F-061 criteria 5 and 6: the webhook posts a documented JSON body, with its secret, within the delivery rules.</summary>
[Trait("Category", "Integration")]
public sealed class WebhookChannelTests : IAsyncLifetime
{
    private const string Secret = "example-webhook-secret-for-tests";

    private readonly AlertCertificates _certificates = new();
    private WebApplication? _hooks;
    private string _base = "";
    private int _failures;

    public List<(string? Secret, string Body)> Received { get; } = [];

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(_certificates.Server)));
        _hooks = builder.Build();
        _hooks.MapPost("/hook", async (HttpContext context) =>
        {
            using var reader = new StreamReader(context.Request.Body);
            lock (Received)
            {
                Received.Add((context.Request.Headers["X-AdoPulse-Webhook-Secret"].FirstOrDefault(), reader.ReadToEndAsync().Result));
            }
            return Results.Ok();
        });
        _hooks.MapPost("/moved", () => Results.Redirect("https://localhost/elsewhere"));
        _hooks.MapPost("/flaky", () => Interlocked.Increment(ref _failures) == 1 ? Results.StatusCode(503) : Results.Ok());
        _hooks.MapPost("/down", () => Results.StatusCode(500));
        _hooks.MapPost("/slow", async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5));
            return Results.Ok();
        });
        await _hooks.StartAsync(TestContext.Current.CancellationToken);
        _base = _hooks.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single().Replace("127.0.0.1", "localhost", StringComparison.Ordinal);
    }

    public async ValueTask DisposeAsync()
    {
        if (_hooks is not null)
        {
            await _hooks.DisposeAsync();
        }
        _certificates.Dispose();
    }

    private AlertSettings Settings(string path, string? bundle = "use") => new()
    {
        WebhookUrl = $"{_base}{path}",
        WebhookProtectedSecret = "protected",
        TrustedCaBundlePath = bundle == "use" ? _certificates.CaBundlePath : bundle,
    };

    private static WebhookChannel Webhook(TimeSpan? timeout = null) => new(new FixedSecrets(Secret), timeout ?? TimeSpan.FromSeconds(10));

    private static AlertMessage Message() => new(AlertEngine.Resolved, new Alert
    {
        Id = 42,
        Condition = AlertConditions.FailedRuns,
        SubjectKey = "",
        Subject = "Pipeline runs",
        Summary = "2 failed runs in the last hour",
        OpenedAt = new DateTimeOffset(2026, 11, 23, 9, 0, 0, TimeSpan.Zero),
        ResolvedAt = new DateTimeOffset(2026, 11, 23, 9, 30, 0, TimeSpan.Zero),
    }, "Prod ADO", []);

    [Fact]
    public async Task The_webhook_posts_the_alert_as_json_with_its_secret_header()
    {
        await Webhook().SendAsync(Message(), Settings("/hook"), TestContext.Current.CancellationToken);

        var (secret, body) = Assert.Single(Received);
        Assert.Equal(Secret, secret);
        var json = JsonDocument.Parse(body).RootElement;
        Assert.Equal(("resolved", "Prod ADO"), (json.GetProperty("event").GetString(), json.GetProperty("connection").GetString()));
        var alert = json.GetProperty("alert");
        Assert.Equal((42, "failedRuns", "Pipeline runs", "2 failed runs in the last hour"),
            (alert.GetProperty("id").GetInt64(), alert.GetProperty("condition").GetString(), alert.GetProperty("subject").GetString(), alert.GetProperty("summary").GetString()));
        Assert.Equal(new DateTimeOffset(2026, 11, 23, 9, 30, 0, TimeSpan.Zero), alert.GetProperty("resolvedAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task A_redirect_is_not_followed_and_a_server_error_is_retried_once()
    {
        var moved = await Assert.ThrowsAsync<AlertDeliveryException>(() => Webhook().SendAsync(Message(), Settings("/moved"), TestContext.Current.CancellationToken));
        await Webhook().SendAsync(Message(), Settings("/flaky"), TestContext.Current.CancellationToken);
        var down = await Assert.ThrowsAsync<AlertDeliveryException>(() => Webhook().SendAsync(Message(), Settings("/down"), TestContext.Current.CancellationToken));

        Assert.Contains("redirect", moved.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(2, _failures);
        Assert.Contains("500", down.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_slow_hook_times_out_and_an_untrusted_certificate_is_refused()
    {
        var slow = await Assert.ThrowsAsync<AlertDeliveryException>(() => Webhook(TimeSpan.FromSeconds(1)).SendAsync(Message(), Settings("/slow"), TestContext.Current.CancellationToken));
        var untrusted = await Assert.ThrowsAsync<AlertDeliveryException>(() => Webhook().SendAsync(Message(), Settings("/hook", bundle: null), TestContext.Current.CancellationToken));

        Assert.Contains("did not answer", slow.Message, StringComparison.Ordinal);
        Assert.Contains("TLS", untrusted.Message, StringComparison.Ordinal);
        Assert.Empty(Received);
    }

    [Fact]
    public void Only_an_https_url_is_set_up()
    {
        var webhook = Webhook();

        Assert.True(webhook.IsConfigured(new AlertSettings { WebhookUrl = "https://hooks.example.local/adopulse" }));
        Assert.False(webhook.IsConfigured(new AlertSettings { WebhookUrl = "http://hooks.example.local/adopulse" }));
        Assert.False(webhook.IsConfigured(new AlertSettings()));
        Assert.True(webhook.IsOn(new AlertRule { Condition = "platform", Webhook = true }));
    }

    private sealed class FixedSecrets(string value) : IAlertSecrets
    {
        public string Protect(string secret) => "protected";

        public string Unprotect(string protectedSecret) => value;
    }
}
