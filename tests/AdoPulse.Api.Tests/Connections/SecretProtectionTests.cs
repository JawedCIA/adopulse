using System.Net.Http.Json;
using AdoPulse.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Tests.Connections;

[Trait("Category", "Integration")]
public sealed class SecretProtectionTests : IDisposable
{
    private const string Sentinel = "sentinel-pat-value-never-shown";
    private static readonly string[] _oneCollection = ["x"];

    private readonly TestApi _api = new();
    private readonly CapturingLogger _logs = new();

    public void Dispose() => _api.Dispose();

    private async Task<ConnectionProfile> StoredAsync(Guid id)
    {
        await using var scope = _api.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().ConnectionProfiles
            .AsNoTracking().SingleAsync(profile => profile.Id == id, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Secrets_are_stored_encrypted_and_never_returned()
    {
        using var client = _api.AdminClient();

        var created = await ConnectionApi.CreateAsync(client, ConnectionApi.NewProfile(secret: Sentinel));
        var body = await client.GetStringAsync($"{ConnectionApi.Admin}/{created.Id}", TestContext.Current.CancellationToken);
        var list = await client.GetStringAsync(ConnectionApi.Admin, TestContext.Current.CancellationToken);
        var stored = await StoredAsync(created.Id);

        Assert.True(created.HasSecret);
        Assert.DoesNotContain(Sentinel, body, StringComparison.Ordinal);
        Assert.DoesNotContain(Sentinel, list, StringComparison.Ordinal);
        Assert.False(System.Text.Json.JsonDocument.Parse(body).RootElement.TryGetProperty("secret", out _));
        Assert.False(System.Text.Json.JsonDocument.Parse(body).RootElement.TryGetProperty("protectedSecret", out _));
        Assert.NotNull(stored.ProtectedSecret);
        Assert.DoesNotContain(Sentinel, stored.ProtectedSecret, StringComparison.Ordinal);
        await using var scope = _api.Factory.Services.CreateAsyncScope();
        Assert.Equal(Sentinel, scope.ServiceProvider.GetRequiredService<AdoPulse.Api.Connections.SecretProtector>().Unprotect(stored.ProtectedSecret!));
    }

    [Fact]
    public async Task Omitting_the_secret_keeps_it_and_clear_secret_removes_it()
    {
        using var client = _api.AdminClient();
        var created = await ConnectionApi.CreateAsync(client, ConnectionApi.NewProfile(secret: Sentinel));
        var original = (await StoredAsync(created.Id)).ProtectedSecret;

        using var keep = await client.PutAsJsonAsync($"{ConnectionApi.Admin}/{created.Id}", new
        {
            name = "Mock ADO",
            kind = "Server",
            baseUrl = created.BaseUrl,
            collections = created.Collections,
            apiVersion = "7.0",
            authMode = "Pat",
            version = created.Version,
        }, TestContext.Current.CancellationToken);
        var kept = await keep.Content.ReadFromJsonAsync<ProfileJson>(TestContext.Current.CancellationToken);
        var afterKeep = (await StoredAsync(created.Id)).ProtectedSecret;
        using var clear = await client.PutAsJsonAsync($"{ConnectionApi.Admin}/{created.Id}", new
        {
            name = "Mock ADO",
            kind = "Server",
            baseUrl = created.BaseUrl,
            collections = created.Collections,
            apiVersion = "7.0",
            authMode = "Integrated",
            clearSecret = true,
            version = kept!.Version,
        }, TestContext.Current.CancellationToken);
        var cleared = await clear.Content.ReadFromJsonAsync<ProfileJson>(TestContext.Current.CancellationToken);

        Assert.True(kept.HasSecret);
        Assert.Equal(original, afterKeep);
        Assert.False(cleared!.HasSecret);
        Assert.Null((await StoredAsync(created.Id)).ProtectedSecret);
    }

    [Fact]
    public async Task Secrets_never_reach_logs_responses_or_the_audit_log()
    {
        using var factory = _api.Factory.WithWebHostBuilder(builder => builder.ConfigureLogging(logging =>
            logging.AddProvider(_logs).SetMinimumLevel(LogLevel.Trace)));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(TestSignInHandler.UserHeader, "alice");
        client.DefaultRequestHeaders.Add(TestSignInHandler.GroupsHeader, ConnectionApi.Admins);
        client.DefaultRequestHeaders.Add(AdoPulse.Api.Security.AntiforgeryHeader.Name, AdoPulse.Api.Security.AntiforgeryHeader.Value);

        var responses = new List<string>();
        using (var create = await client.PostAsJsonAsync(ConnectionApi.Admin, ConnectionApi.NewProfile(secret: Sentinel), TestContext.Current.CancellationToken))
        {
            responses.Add(await create.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }
        using (var invalid = await client.PostAsJsonAsync(ConnectionApi.Admin, new
        {
            name = "",
            kind = "Server",
            baseUrl = "nonsense",
            collections = _oneCollection,
            apiVersion = "7.0",
            authMode = "Integrated",
            secret = Sentinel,
        }, TestContext.Current.CancellationToken))
        {
            responses.Add(await invalid.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }
        await using var scope = factory.Services.CreateAsyncScope();
        var audit = await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().AuditEntries.ToListAsync(TestContext.Current.CancellationToken);

        Assert.NotEmpty(_logs.Messages);
        Assert.DoesNotContain(_logs.Messages, message => message.Contains(Sentinel, StringComparison.Ordinal));
        Assert.DoesNotContain(responses, response => response.Contains(Sentinel, StringComparison.Ordinal));
        Assert.DoesNotContain(audit, entry => (entry.Details ?? "").Contains(Sentinel, StringComparison.Ordinal));
    }

    [Fact]
    public void Keys_are_persisted_encrypted_at_rest()
    {
        using var client = _api.AdminClient();
        _ = _api.Factory.Services.GetRequiredService<AdoPulse.Api.Connections.SecretProtector>().Protect("warm-up-value");

        var keysFolder = _api.Factory.Services.GetRequiredService<IOptions<AdoPulse.Api.Connections.DataProtectionSettings>>().Value.KeysPath!;
        var keyFiles = Directory.GetFiles(keysFolder, "key-*.xml");

        Assert.NotEmpty(keyFiles);
        Assert.All(keyFiles, file =>
        {
            var xml = File.ReadAllText(file);
            Assert.Contains("encryptedSecret", xml, StringComparison.Ordinal);
            Assert.DoesNotContain("<masterKey", xml, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Startup_refuses_unprotected_keys_outside_development()
    {
        var error = await StartupProbe.StartAsync(new Dictionary<string, string?> { ["DataProtection:CertificatePath"] = "" });

        var validation = Assert.IsType<OptionsValidationException>(error);
        Assert.Contains("DataProtection:CertificatePath", validation.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Development_allows_unprotected_keys()
    {
        using var api = new TestApi(new Dictionary<string, string?> { ["DataProtection:CertificatePath"] = "" }, environment: "Development");

        using var client = api.Factory.CreateClient();

        Assert.NotNull(client);
    }

    private sealed class CapturingLogger : ILoggerProvider
    {
        public List<string> Messages { get; } = [];

        public ILogger CreateLogger(string categoryName) => new Logger(Messages);

        public void Dispose()
        {
        }

        private sealed class Logger(List<string> messages) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                lock (messages)
                {
                    messages.Add(formatter(state, exception) + exception);
                }
            }
        }
    }
}
