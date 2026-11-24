using AdoPulse.Api.Database;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Connections.Features;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests;

/// <summary>
/// Hosts the API in memory on its own SQLite file. Settings, environment, and a test-only sign-in
/// (headers X-Test-User and X-Test-Groups) can be chosen per test. Auth defaults to Negotiate mode.
/// </summary>
public sealed class ApiFactory(
    TestDatabaseFile database,
    IReadOnlyDictionary<string, string?>? settings = null,
    string environment = "Production",
    bool testSignIn = false,
    Action<IServiceCollection>? testServices = null)
    : WebApplicationFactory<Program>
{
    public const string ThrowPath = "/__test/throw";

    /// <summary>The client address every in-memory request comes from (a documentation address, RFC 5737).</summary>
    public static readonly System.Net.IPAddress ClientAddress = System.Net.IPAddress.Parse("192.0.2.10");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        builder.UseSetting("Database:Provider", "Sqlite");
        builder.UseSetting("ConnectionStrings:AdoPulse", database.ConnectionString);
        builder.UseSetting("DataProtection:KeysPath", System.IO.Path.Combine(database.Folder, "keys"));
        builder.UseSetting("DataProtection:CertificatePath", TestCertificate.PfxPath);
        builder.UseSetting("Auth:Mode", "Negotiate");
        // Tests never collect in the background unless they ask to, with a stand-in for Azure DevOps.
        builder.UseSetting("Collector:Mode", "Disabled");
        // Nor do they evaluate alerts on a timer: alert tests run the evaluator themselves.
        builder.UseSetting("Alerting:Enabled", "false");
        // Nor do they watch for finished collector runs on a timer: live tests run the watcher themselves (F-026).
        builder.UseSetting("Live:Enabled", "false");
        builder.UseSetting("Auth:Roles:Viewer:0", "CONTOSO\\AdoPulse-Viewers");
        builder.UseSetting("Auth:Roles:Operator:0", "CONTOSO\\AdoPulse-Operators");
        builder.UseSetting("Auth:Roles:Admin:0", "CONTOSO\\AdoPulse-Admins");
        builder.UseSetting("Auth:Roles:Admin:1", "S-1-5-21-1000-1000-1000-5000");
        foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureServices(services =>
        {
            services.AddSingleton<IStartupFilter, ThrowingRouteStartupFilter>();
            if (testSignIn)
            {
                services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, TestSignInHandler>(TestSignInHandler.SchemeName, null);
                services.PostConfigure<AuthenticationOptions>(options =>
                {
                    options.DefaultScheme = TestSignInHandler.SchemeName;
                    options.DefaultAuthenticateScheme = TestSignInHandler.SchemeName;
                    options.DefaultChallengeScheme = TestSignInHandler.SchemeName;
                });
            }
        });
        if (testServices is not null)
        {
            builder.ConfigureTestServices(testServices);
        }
    }

    /// <summary>A client signed in through the test handler as <paramref name="user"/> with the given groups.</summary>
    public HttpClient CreateClientAs(string user, params string[] groups)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Add(TestSignInHandler.UserHeader, user);
        client.DefaultRequestHeaders.Add(TestSignInHandler.GroupsHeader, string.Join(';', groups));
        return client;
    }

    public static Task<int> MigrateAsync(TestDatabaseFile database, params string[] extraArgs) =>
        MigrateCommand.RunAsync(
            ["--Database:Provider=Sqlite", $"--ConnectionStrings:AdoPulse={database.ConnectionString}", .. extraArgs],
            TextWriter.Null, TextWriter.Null, TestContext.Current.CancellationToken);

    /// <summary>
    /// Test-host plumbing: gives each request the per-connection item store and client address Kestrel
    /// provides (Negotiate and auditing need them; the in-memory TestServer lacks them), and adds a route that throws,
    /// only in tests, to prove error responses leak nothing.
    /// </summary>
    private sealed class ThrowingRouteStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((HttpContext context, RequestDelegate nextMiddleware) =>
            {
                context.Features.Set<IConnectionItemsFeature>(context.Features.Get<IConnectionItemsFeature>() ?? new ConnectionItems());
                context.Connection.RemoteIpAddress ??= ClientAddress;
                return nextMiddleware(context);
            });
            next(app);
            app.Use((HttpContext context, RequestDelegate nextMiddleware) =>
                context.Request.Path == ThrowPath
                    ? throw new InvalidOperationException("secret internal detail at C:\\internal\\path")
                    : nextMiddleware(context));
        };
    }

    private sealed class ConnectionItems : IConnectionItemsFeature
    {
        public IDictionary<object, object?> Items { get; set; } = new LenientItems();
    }

    /// <summary>Like Kestrel's connection items: reading a missing key returns null instead of throwing.</summary>
    private sealed class LenientItems : IDictionary<object, object?>
    {
        private readonly Dictionary<object, object?> _items = [];

        public object? this[object key]
        {
            get => _items.TryGetValue(key, out var value) ? value : null;
            set => _items[key] = value;
        }

        public ICollection<object> Keys => _items.Keys;

        public ICollection<object?> Values => _items.Values;

        public int Count => _items.Count;

        public bool IsReadOnly => false;

        public void Add(object key, object? value) => _items.Add(key, value);

        public void Add(KeyValuePair<object, object?> item) => _items.Add(item.Key, item.Value);

        public void Clear() => _items.Clear();

        public bool Contains(KeyValuePair<object, object?> item) => ((ICollection<KeyValuePair<object, object?>>)_items).Contains(item);

        public bool ContainsKey(object key) => _items.ContainsKey(key);

        public void CopyTo(KeyValuePair<object, object?>[] array, int arrayIndex) =>
            ((ICollection<KeyValuePair<object, object?>>)_items).CopyTo(array, arrayIndex);

        public IEnumerator<KeyValuePair<object, object?>> GetEnumerator() => _items.GetEnumerator();

        public bool Remove(object key) => _items.Remove(key);

        public bool Remove(KeyValuePair<object, object?> item) => ((ICollection<KeyValuePair<object, object?>>)_items).Remove(item);

        public bool TryGetValue(object key, out object? value) => _items.TryGetValue(key, out value);

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
