using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Documentation;

/// <summary>Criterion 2: the OpenAPI description of every /api endpoint, written at build time.</summary>
[Trait("Category", "Integration")]
public sealed class OpenApiTests
{
    private static JsonElement Document()
    {
        var root = typeof(OpenApiTests).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
            .Cast<System.Reflection.AssemblyMetadataAttribute>().Single(attribute => attribute.Key == "RepositoryRoot").Value!;
        return JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "src/AdoPulse.Api/openapi/v1.json"))).RootElement;
    }

    private static IEnumerable<(string Path, string Method, JsonElement Operation)> Operations() =>
        Document().GetProperty("paths").EnumerateObject().SelectMany(path =>
            path.Value.EnumerateObject().Select(method => (path.Name, method.Name, method.Value)));

    [Fact]
    public void The_committed_document_describes_the_ops_endpoints_and_their_shapes()
    {
        var document = Document();
        var pools = document.GetProperty("paths").GetProperty("/api/ops/pools").GetProperty("get");
        var schemas = document.GetProperty("components").GetProperty("schemas");

        Assert.True(pools.GetProperty("responses").TryGetProperty("200", out _));
        Assert.True(pools.GetProperty("responses").TryGetProperty("400", out _));
        Assert.True(pools.GetProperty("responses").TryGetProperty("404", out _));
        Assert.Equal(
            ["baselineVersion", "busy", "collection", "disabled", "driftedAgents", "idle", "offline", "online", "poolId", "poolName", "total"],
            schemas.GetProperty("PoolSummary").GetProperty("properties").EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Every_operation_has_a_summary_its_role_and_its_sign_in_answers()
    {
        var operations = Operations().ToList();
        Assert.True(operations.Count >= 20);

        Assert.All(operations, item =>
        {
            Assert.False(string.IsNullOrWhiteSpace(item.Operation.TryGetProperty("summary", out var summary) ? summary.GetString() : null),
                $"{item.Method.ToUpperInvariant()} {item.Path} has no summary.");
            var responses = item.Operation.GetProperty("responses");
            if (item.Path == "/api/auth/sign-in")
            {
                Assert.Contains("Anyone", item.Operation.GetProperty("description").GetString(), StringComparison.Ordinal);
                Assert.True(responses.TryGetProperty("401", out _));
                return;
            }
            Assert.Matches("Requires the (Viewer|Operator|Admin) role", item.Operation.GetProperty("description").GetString()!);
            Assert.True(responses.TryGetProperty("401", out _), $"{item.Path} does not describe 401.");
            Assert.True(responses.TryGetProperty("403", out _), $"{item.Path} does not describe 403.");
        });
    }

    [Fact]
    public void Every_api_endpoint_declares_a_summary_and_its_responses()
    {
        using var api = new TestApi(new Dictionary<string, string?> { ["Auth:Mode"] = "LocalAccounts" }, testSignIn: false);

        var endpoints = api.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText?.StartsWith("/api/", StringComparison.Ordinal) == true)
            .ToList();

        Assert.NotEmpty(endpoints);
        Assert.All(endpoints, endpoint =>
        {
            Assert.True(endpoint.Metadata.GetMetadata<IEndpointSummaryMetadata>() is { Summary.Length: > 0 },
                $"{endpoint.RoutePattern.RawText} has no summary (.WithSummary).");
            Assert.NotEmpty(endpoint.Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>());
        });
    }

    [Fact]
    public async Task The_document_is_not_served_outside_development()
    {
        using var api = new TestApi();
        using var client = api.Factory.CreateClientAs("victor", "CONTOSO\\AdoPulse-Viewers");

        using var response = await client.GetAsync("/openapi/v1.json", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task In_development_the_document_is_served_only_to_signed_in_users()
    {
        using var api = new TestApi(environment: "Development");
        using var anonymous = api.Factory.CreateClient();
        using var viewer = api.Factory.CreateClientAs("victor", "CONTOSO\\AdoPulse-Viewers");

        using var signedOut = await anonymous.GetAsync("/openapi/v1.json", TestContext.Current.CancellationToken);
        using var signedIn = await viewer.GetAsync("/openapi/v1.json", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, signedOut.StatusCode);
        Assert.Equal(HttpStatusCode.OK, signedIn.StatusCode);
    }
}
