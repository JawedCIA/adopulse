using System.Net;
using AdoPulse.Api.Health;
using AdoPulse.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Security;

[Trait("Category", "Integration")]
public sealed class HealthAndEndpointTests : IDisposable
{
    private static readonly string[] _stateChangingMethods = ["POST", "PUT", "PATCH", "DELETE"];
    private static readonly string[] _anonymousRoutes = [HealthEndpoints.LivePath, HealthEndpoints.ReadyPath];

    private readonly TestApi _api = new(testSignIn: false);

    public void Dispose() => _api.Dispose();

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Health_probes_are_anonymous_and_return_only_a_status(string path)
    {
        using var client = _api.Factory.CreateClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await TestApi.BodyAsync(response));
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Health_probes_never_answer_state_changing_methods(string path)
    {
        using var client = _api.Factory.CreateClient();

        using var response = await client.PostAsync(path, content: null, TestContext.Current.CancellationToken);

        // The probe only maps GET and HEAD; ASP.NET's "method not allowed" endpoint is not anonymous,
        // so the fail-closed fallback policy answers an anonymous POST with 401 before anything else.
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain("Healthy", await TestApi.BodyAsync(response), StringComparison.Ordinal);
    }

    [Fact]
    public void Every_endpoint_has_an_explicit_policy_and_only_health_probes_are_anonymous()
    {
        var endpoints = Endpoints();
        Assert.NotEmpty(endpoints);

        foreach (var endpoint in endpoints)
        {
            var route = endpoint.RoutePattern.RawText ?? "";
            var anonymous = endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null;
            var policies = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(data => data.Policy).ToList();

            if (anonymous)
            {
                Assert.Contains(route, _anonymousRoutes);
            }
            else
            {
                Assert.True(policies.Count > 0 && policies.All(policy => !string.IsNullOrEmpty(policy)),
                    $"Endpoint '{route}' has no explicit authorization policy.");
            }
        }
    }

    [Fact]
    public void Every_state_changing_endpoint_requires_the_antiforgery_header()
    {
        var stateChanging = Endpoints().Where(endpoint =>
            endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Any(method => _stateChangingMethods.Contains(method)) ?? true);

        Assert.All(stateChanging, endpoint =>
            Assert.True(endpoint.Metadata.GetMetadata<AntiforgeryHeaderMetadata>() is not null,
                $"Endpoint '{endpoint.RoutePattern.RawText}' changes state but does not require {AntiforgeryHeader.Name}."));
    }

    private List<RouteEndpoint> Endpoints() =>
        _api.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();
}
