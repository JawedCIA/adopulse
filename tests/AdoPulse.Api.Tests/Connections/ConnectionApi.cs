using System.Net.Http.Json;
using AdoPulse.Api.Security;

namespace AdoPulse.Api.Tests.Connections;

/// <summary>Helpers for calling the connection endpoints as a given user.</summary>
internal static class ConnectionApi
{
    public const string Admins = "CONTOSO\\AdoPulse-Admins";
    public const string Viewers = "CONTOSO\\AdoPulse-Viewers";
    public const string Admin = "/api/admin/connections";

    public static object NewProfile(string name = "Mock ADO", string? secret = "example-pat-for-tests-only") => new
    {
        name,
        kind = "Server",
        baseUrl = "https://ado.example.local",
        collections = new[] { "DefaultCollection" },
        apiVersion = "7.0",
        authMode = "Pat",
        secret,
    };

    public static HttpClient AdminClient(this TestApi api)
    {
        var client = api.Factory.CreateClientAs("alice", Admins);
        client.DefaultRequestHeaders.Add(AntiforgeryHeader.Name, AntiforgeryHeader.Value);
        return client;
    }

    public static async Task<ProfileJson> CreateAsync(HttpClient client, object profile)
    {
        using var response = await client.PostAsJsonAsync(Admin, profile, TestContext.Current.CancellationToken);
        Assert.Equal(System.Net.HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ProfileJson>(TestContext.Current.CancellationToken))!;
    }
}

internal sealed record ProfileJson(
    Guid Id, string Name, string Kind, string BaseUrl, string[] Collections, string ApiVersion, string AuthMode,
    bool HasSecret, string? TrustedCaBundlePath, string[] Capabilities, Guid Version, string? Username = null);
