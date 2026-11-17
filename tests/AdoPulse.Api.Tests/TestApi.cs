namespace AdoPulse.Api.Tests;

/// <summary>A migrated API on its own database, disposed together.</summary>
public sealed class TestApi : IDisposable
{
    private readonly TestDatabaseFile _database = new();

    public TestApi(
        IReadOnlyDictionary<string, string?>? settings = null, string environment = "Production", bool testSignIn = true,
        Action<Microsoft.Extensions.DependencyInjection.IServiceCollection>? testServices = null)
    {
        var all = new Dictionary<string, string?>(settings ?? new Dictionary<string, string?>())
        {
            ["Database:MigrateOnStartup"] = "true",
        };
        Factory = new ApiFactory(_database, all, environment, testSignIn, testServices);
    }

    public ApiFactory Factory { get; }

    public static async Task<string> BodyAsync(HttpResponseMessage response) =>
        await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

    public void Dispose()
    {
        Factory.Dispose();
        _database.Dispose();
    }
}
