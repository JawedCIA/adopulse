using System.Text.Json;
using System.Text.Json.Nodes;
using AdoPulse.MockAdo.Simulation;
using AdoPulse.MockAdo.Tests.Simulation;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.MockAdo.Tests.Ado;

/// <summary>A fresh mock per test, with helpers to shape the simulated world and call the ADO routes.</summary>
public abstract class AdoApiTestBase : IDisposable
{
    protected const string Collection = "/DefaultCollection/_apis";

    protected MockAdoFactory Factory { get; } = new();

    protected SimulationEngine Engine => Factory.Services.GetRequiredService<SimulationEngine>();

    public void Dispose()
    {
        Factory.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>Loads the small test scenario, optionally changed, into the running mock.</summary>
    protected void LoadScenario(Action<JsonNode>? change = null) =>
        Engine.Load(ScenarioLoader.Parse(TestScenarios.With(change ?? (_ => { }))));

    protected async Task<HttpResponseMessage> GetAsync(string url)
    {
        using var client = Factory.CreateAuthenticatedClient();
        var separator = url.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        return await client.GetAsync($"{url}{separator}api-version=7.0", TestContext.Current.CancellationToken);
    }

    protected async Task<JsonElement> GetJsonAsync(string url)
    {
        using var response = await GetAsync(url);
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).RootElement.Clone();
    }

    protected static JsonElement[] Values(JsonElement envelope)
    {
        var values = envelope.GetProperty("value").EnumerateArray().ToArray();
        Assert.Equal(values.Length, envelope.GetProperty("count").GetInt32());
        return values;
    }

    protected PoolState Pool(string name) =>
        Engine.Current.Collections[0].Pools.Single(pool => pool.Name == name);
}
