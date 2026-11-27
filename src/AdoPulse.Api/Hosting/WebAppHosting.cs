using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Net.Http.Headers;

namespace AdoPulse.Api.Hosting;

/// <summary>
/// The built web app, served by the API from its web root (F-064), so one site serves everything. Its files are
/// scripts, styles, and icons with no data, served without sign-in so the LocalAccounts sign-in page can load; every
/// API call still requires sign-in. Hashed assets (Vite's <c>/assets/</c>) are cached for a year; everything else,
/// index.html included, is revalidated so a new version shows at once. App routes fall back to index.html, but
/// <c>/api</c>, <c>/hubs</c>, <c>/health</c>, <c>/openapi</c>, and paths that name a file never do. Without a built
/// app (development, where Vite serves it) nothing is served or mapped.
/// </summary>
public static class WebAppHosting
{
    /// <summary>The fallback's route: any path the <see cref="WebAppRouteConstraint"/> accepts.</summary>
    public const string FallbackRoute = "{*path:" + WebAppRouteConstraint.Name + "}";

    private const string IndexFile = "index.html";
    private const string HashedAssets = "/assets/";

    public static IServiceCollection AddAdoPulseWebApp(this IServiceCollection services) =>
        services.Configure<RouteOptions>(options =>
            options.SetParameterPolicy<WebAppRouteConstraint>(WebAppRouteConstraint.Name));

    /// <summary>Serves the app's files, before authentication so they need no sign-in.</summary>
    public static void UseAdoPulseWebApp(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (HasWebApp(app.Environment))
        {
            app.UseStaticFiles(FileOptions());
        }
    }

    /// <summary>Sends app routes to index.html (GET and HEAD only).</summary>
    public static void MapAdoPulseWebApp(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (HasWebApp(app.Environment))
        {
            app.MapFallbackToFile(FallbackRoute, IndexFile, FileOptions())
                .WithMetadata(new HttpMethodMetadata([HttpMethods.Get, HttpMethods.Head]))
                .AllowAnonymous();
        }
    }

    private static bool HasWebApp(IWebHostEnvironment environment) =>
        environment.WebRootFileProvider.GetFileInfo(IndexFile).Exists;

    private static StaticFileOptions FileOptions() => new()
    {
        OnPrepareResponse = context =>
        {
            var hashed = context.Context.Request.Path.StartsWithSegments(HashedAssets.TrimEnd('/'), StringComparison.Ordinal)
                && !string.Equals(context.File.Name, IndexFile, StringComparison.OrdinalIgnoreCase);
            context.Context.Response.Headers[HeaderNames.CacheControl] =
                hashed ? "public, max-age=31536000, immutable" : "no-cache";
        },
        ContentTypeProvider = new FileExtensionContentTypeProvider(),
    };
}

/// <summary>
/// Accepts the paths that belong to the web app: not under <c>/api</c>, <c>/hubs</c>, <c>/health</c>, or
/// <c>/openapi</c> (ignoring case), and not naming a file (a last segment with a dot), so a missing script is a 404
/// rather than the app's page.
/// </summary>
public sealed class WebAppRouteConstraint : IRouteConstraint
{
    public const string Name = "webapp";

    private static readonly string[] _reserved = ["api", "hubs", "health", "openapi"];

    public bool Match(HttpContext? httpContext, IRouter? route, string routeKey, RouteValueDictionary values, RouteDirection routeDirection)
    {
        ArgumentNullException.ThrowIfNull(values);
        var path = values.TryGetValue(routeKey, out var value) ? value?.ToString() ?? "" : "";
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
        {
            return true;
        }
        return !_reserved.Contains(segments[0], StringComparer.OrdinalIgnoreCase) && !segments[^1].Contains('.', StringComparison.Ordinal);
    }
}
