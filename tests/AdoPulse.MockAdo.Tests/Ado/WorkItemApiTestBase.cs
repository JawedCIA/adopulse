using System.Net;
using System.Text;
using System.Text.Json;
using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Tests.Ado;

/// <summary>Helpers for the work item routes (F-014) on top of <see cref="AdoApiTestBase"/>.</summary>
public abstract class WorkItemApiTestBase : AdoApiTestBase
{
    protected const string ProjectWiql = "/DefaultCollection/Platform/_apis/wit/wiql";

    protected WorkItemStore Store => Engine.Current.Collections[0].WorkItems;

    protected async Task<HttpResponseMessage> PostWiqlAsync(string query, string path = ProjectWiql, string parameters = "")
    {
        using var body = new StringContent(JsonSerializer.Serialize(new { query }), Encoding.UTF8, "application/json");
        return await PostAsync($"{path}?api-version=7.0{parameters}", body);
    }

    protected async Task<HttpResponseMessage> PostAsync(string url, HttpContent body)
    {
        using var client = Factory.CreateAuthenticatedClient();
        return await client.PostAsync(url, body, TestContext.Current.CancellationToken);
    }

    protected async Task<JsonElement> WiqlJsonAsync(string query, string path = ProjectWiql, string parameters = "")
    {
        using var response = await PostWiqlAsync(query, path, parameters);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    protected async Task<int[]> WiqlIdsAsync(string query, string path = ProjectWiql, string parameters = "") =>
        [.. (await WiqlJsonAsync(query, path, parameters)).GetProperty("workItems").EnumerateArray().Select(item => item.GetProperty("id").GetInt32())];

    protected static DateTimeOffset Date(JsonElement value) =>
        DateTimeOffset.Parse(value.GetString()!, System.Globalization.CultureInfo.InvariantCulture);

    protected static string Iso(DateTimeOffset value) =>
        value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", System.Globalization.CultureInfo.InvariantCulture);
}
