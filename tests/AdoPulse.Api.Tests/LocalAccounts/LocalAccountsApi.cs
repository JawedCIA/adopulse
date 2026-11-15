using System.Net;
using System.Net.Http.Json;
using AdoPulse.Api.Security;
using AdoPulse.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.LocalAccounts;

/// <summary>
/// The API in LocalAccounts mode on its own database, with a clock tests can move. Clients talk
/// https, so the Secure session cookie is sent back, and carry the antiforgery header.
/// </summary>
internal sealed class LocalAccountsApi : IDisposable
{
    public const string Password = "correct horse battery staple";
    public const string SignIn = "/api/auth/sign-in";
    public const string SignOut = "/api/auth/sign-out";
    public const string ChangePassword = "/api/me/password";
    public const string Users = "/api/admin/users";

    private readonly TestApi _api;

    public LocalAccountsApi(
        IReadOnlyDictionary<string, string?>? settings = null,
        string environment = "Production",
        Action<IServiceCollection>? services = null)
    {
        var all = new Dictionary<string, string?>(settings ?? new Dictionary<string, string?>())
        {
            ["Auth:Mode"] = "LocalAccounts",
        };
        _api = new TestApi(all, environment, testSignIn: false);
        Factory = _api.Factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(collection =>
        {
            collection.AddSingleton<TimeProvider>(Clock);
            services?.Invoke(collection);
        }));
    }

    public TestClock Clock { get; } = new(new DateTimeOffset(2026, 11, 15, 9, 0, 0, TimeSpan.Zero));

    public WebApplicationFactory<Program> Factory { get; }

    public HttpClient Client(string scheme = "https")
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri($"{scheme}://localhost"),
            AllowAutoRedirect = false,
        });
        client.DefaultRequestHeaders.Add(AntiforgeryHeader.Name, AntiforgeryHeader.Value);
        return client;
    }

    /// <summary>Stores a user directly, hashing the password with the app's hasher.</summary>
    public async Task<AppUser> AddUserAsync(
        string username, string role = "Viewer", bool mustChangePassword = false, bool enabled = true,
        string password = Password, IPasswordHasher<AppUser>? hasher = null)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            Username = username,
            PasswordHash = "",
            Role = role,
            Enabled = enabled,
            MustChangePassword = mustChangePassword,
            SecurityStamp = Guid.NewGuid(),
            Version = Guid.NewGuid(),
            CreatedAt = Clock.GetUtcNow(),
            UpdatedAt = Clock.GetUtcNow(),
        };
        user.PasswordHash = (hasher ?? scope.ServiceProvider.GetRequiredService<IPasswordHasher<AppUser>>()).HashPassword(user, password);
        db.Users.Add(user);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return user;
    }

    public async Task<AppUser> UserAsync(string username)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().Users.AsNoTracking()
            .SingleAsync(user => user.Username == username, TestContext.Current.CancellationToken);
    }

    public async Task UpdateUserAsync(string username, Action<AppUser> change)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
        change(await db.Users.SingleAsync(user => user.Username == username, TestContext.Current.CancellationToken));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    public async Task<List<AuditEntry>> AuditAsync()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().AuditEntries.AsNoTracking()
            .OrderBy(entry => entry.Id).ToListAsync(TestContext.Current.CancellationToken);
    }

    public static Task<HttpResponseMessage> SignInAsync(HttpClient client, string? username, string? password = Password) =>
        client.PostAsJsonAsync(SignIn, new { username, password }, TestContext.Current.CancellationToken);

    /// <summary>A client with a session for <paramref name="username"/>.</summary>
    public async Task<HttpClient> SignedInAsync(string username, string password = Password)
    {
        var client = Client();
        using var response = await SignInAsync(client, username, password);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        return client;
    }

    public void Dispose()
    {
        Factory.Dispose();
        _api.Dispose();
    }
}
