using System.Net;
using System.Text.Json;

namespace AdoPulse.MockAdo.Tests;

internal static class AdoErrorAssert
{
    public static readonly string[] Fields =
        ["$id", "innerException", "message", "typeName", "typeKey", "errorCode", "eventId"];

    /// <summary>Asserts the status code and that the body is an ADO-style error; returns the body.</summary>
    public static async Task<JsonElement> IsAdoErrorAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var root = JsonDocument.Parse(body).RootElement.Clone();
        Assert.Equal(Fields.Order(StringComparer.Ordinal), root.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(JsonValueKind.Null, root.GetProperty("innerException").ValueKind);
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("message").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("typeKey").GetString()));
        return root;
    }
}
