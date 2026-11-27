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
    // The web app's fallback (F-064) serves only index.html, GET and HEAD, and is mapped only when the app is built.
    private static readonly string[] _anonymousRoutes =
        [HealthEndpoints.LivePath, HealthEndpoints.ReadyPath, AdoPulse.Api.Hosting.WebAppHosting.FallbackRoute];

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

    [Theory]
    [InlineData("Negotiate")]
    [InlineData("LocalAccounts")]
    public void Every_endpoint_has_an_explicit_policy_and_only_health_probes_and_sign_in_are_anonymous(string mode)
    {
        using var api = new TestApi(new Dictionary<string, string?> { ["Auth:Mode"] = mode }, testSignIn: false);
        var endpoints = Endpoints(api);
        Assert.NotEmpty(endpoints);
        // Sign-in is the one anonymous endpoint besides the health probes, and only in LocalAccounts mode.
        string[] allowedAnonymous = mode == "LocalAccounts" ? [.. _anonymousRoutes, SignInRoute] : _anonymousRoutes;

        foreach (var endpoint in endpoints)
        {
            var route = endpoint.RoutePattern.RawText ?? "";
            var anonymous = endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null;
            var policies = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(data => data.Policy).ToList();

            if (anonymous)
            {
                Assert.Contains(route, allowedAnonymous);
            }
            else
            {
                Assert.True(policies.Count > 0 && policies.All(policy => !string.IsNullOrEmpty(policy)),
                    $"Endpoint '{route}' has no explicit authorization policy.");
            }
        }
        Assert.Equal(mode == "LocalAccounts", endpoints.Any(endpoint => endpoint.RoutePattern.RawText == SignInRoute));
    }

    [Theory]
    [InlineData("Negotiate")]
    [InlineData("LocalAccounts")]
    public void Every_state_changing_endpoint_requires_the_antiforgery_header(string mode)
    {
        using var api = new TestApi(new Dictionary<string, string?> { ["Auth:Mode"] = mode }, testSignIn: false);
        var stateChanging = Endpoints(api).Where(endpoint =>
            endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Any(method => _stateChangingMethods.Contains(method)) ?? true);

        Assert.All(stateChanging, endpoint =>
            Assert.True(endpoint.Metadata.GetMetadata<AntiforgeryHeaderMetadata>() is not null,
                $"Endpoint '{endpoint.RoutePattern.RawText}' changes state but does not require {AntiforgeryHeader.Name}."));
    }

    private const string SignInRoute = "/api/auth/sign-in";

    private static List<RouteEndpoint> Endpoints(TestApi api) =>
        api.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();
}
