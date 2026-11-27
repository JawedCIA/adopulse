using System.Net;
using AdoPulse.Api.Health;
using AdoPulse.Api.Hosting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Hosting;

/// <summary>
/// F-064 criterion 1: one site serves everything. The API serves the built web app from its web root: hashed assets
/// cached long, index.html never cached, app routes falling back to index.html, and /api, /hubs, /health, /openapi,
/// and missing files never falling back. The web app's files hold no data and are served without sign-in.
/// </summary>
[Trait("Category", "Integration")]
public sealed class WebAppHostingTests : IDisposable
{
    private static readonly string[] _getAndHead = ["GET", "HEAD"];
    private const string IndexHtml = "<!doctype html><title>AdoPulse</title><div id=\"root\"></div>";
    private readonly string _webRoot = Directory.CreateTempSubdirectory("adopulse-webroot-").FullName;
    private readonly TestApi _api;

    public WebAppHostingTests()
    {
        File.WriteAllText(Path.Combine(_webRoot, "index.html"), IndexHtml);
        Directory.CreateDirectory(Path.Combine(_webRoot, "assets"));
        File.WriteAllText(Path.Combine(_webRoot, "assets", "index-B4x9Qz.js"), "console.log('app');");
        Directory.CreateDirectory(Path.Combine(_webRoot, "brand"));
        File.WriteAllText(Path.Combine(_webRoot, "brand", "favicon.svg"), "<svg xmlns=\"http://www.w3.org/2000/svg\"/>");
        // Signed out: Negotiate with no test sign-in, as a browser's first request is.
        _api = new TestApi(new Dictionary<string, string?> { ["webroot"] = _webRoot }, testSignIn: false);
    }

    public void Dispose()
    {
        _api.Dispose();
        Directory.Delete(_webRoot, recursive: true);
    }

    private async Task<HttpResponseMessage> GetAsync(string path, HttpMethod? method = null)
    {
        using var client = _api.Factory.CreateClient();
        using var request = new HttpRequestMessage(method ?? HttpMethod.Get, path);
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/agents")]
    [InlineData("/settings/alerts")]
    [InlineData("/Agents")]
    public async Task App_routes_get_index_html_without_sign_in_and_never_cached(string path)
    {
        using var response = await GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(IndexHtml, await TestApi.BodyAsync(response));
        Assert.Equal("no-cache", response.Headers.CacheControl?.ToString());
        // The security headers apply to the page itself.
        Assert.True(response.Headers.Contains("Content-Security-Policy"));
        Assert.True(response.Headers.Contains("X-Content-Type-Options"));
    }

    [Fact]
    public async Task Hashed_assets_are_cached_for_a_year_and_other_files_are_revalidated()
    {
        using var asset = await GetAsync("/assets/index-B4x9Qz.js");
        using var icon = await GetAsync("/brand/favicon.svg");
        using var index = await GetAsync("/index.html");

        Assert.Equal(HttpStatusCode.OK, asset.StatusCode);
        Assert.Equal("public, max-age=31536000, immutable", asset.Headers.CacheControl?.ToString());
        Assert.Equal(HttpStatusCode.OK, icon.StatusCode);
        Assert.Equal("no-cache", icon.Headers.CacheControl?.ToString());
        Assert.Equal("no-cache", index.Headers.CacheControl?.ToString());
    }

    [Theory]
    [InlineData("/api/nothing-here")]
    [InlineData("/API/nothing-here")]
    [InlineData("/api")]
    [InlineData("/hubs/nothing-here")]
    [InlineData("/health/nothing-here")]
    [InlineData("/openapi/v1.json")]
    [InlineData("/assets/missing-file.js")]
    [InlineData("/robots.txt")]
    public async Task Reserved_paths_and_missing_files_never_fall_back_to_the_app(string path)
    {
        using var response = await GetAsync(path);

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("<!doctype html>", await TestApi.BodyAsync(response), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Api_calls_still_require_sign_in()
    {
        using var response = await GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task The_app_answers_only_get_and_head(string method)
    {
        using var response = await GetAsync("/agents", new HttpMethod(method));
        using var head = await GetAsync("/agents", HttpMethod.Head);

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("<!doctype html>", await TestApi.BodyAsync(response), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.OK, head.StatusCode);
    }

    [Fact]
    public void The_app_fallback_is_the_only_anonymous_endpoint_besides_the_health_probes()
    {
        var endpoints = _api.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();

        var anonymous = endpoints
            .Where(endpoint => endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            .Select(endpoint => endpoint.RoutePattern.RawText)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(
            new[] { HealthEndpoints.LivePath, HealthEndpoints.ReadyPath, WebAppHosting.FallbackRoute }.Order(StringComparer.Ordinal),
            anonymous);
        var fallback = endpoints.Single(endpoint => endpoint.RoutePattern.RawText == WebAppHosting.FallbackRoute);
        Assert.Equal(_getAndHead, fallback.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.HttpMethodMetadata>()?.HttpMethods);
    }

    [Fact]
    public async Task Without_a_built_app_nothing_is_served_or_mapped()
    {
        var empty = Directory.CreateTempSubdirectory("adopulse-empty-webroot-").FullName;
        try
        {
            using var api = new TestApi(new Dictionary<string, string?> { ["webroot"] = empty }, testSignIn: false);
            using var client = api.Factory.CreateClient();

            using var response = await client.GetAsync("/agents", TestContext.Current.CancellationToken);

            // Unknown paths stay closed: signed out, the fallback authorization policy answers 401.
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.DoesNotContain(
                api.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>(),
                endpoint => endpoint.RoutePattern.RawText == WebAppHosting.FallbackRoute);
        }
        finally
        {
            Directory.Delete(empty, recursive: true);
        }
    }
}
