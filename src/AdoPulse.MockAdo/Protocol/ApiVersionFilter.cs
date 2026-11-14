using Microsoft.Net.Http.Headers;

namespace AdoPulse.MockAdo.Protocol;

/// <summary>
/// Requires an api-version, from the <c>api-version</c> query parameter or the <c>Accept</c> header
/// (<c>application/json; api-version=7.0</c>), as ADO accepts both. Only 7.0 is supported.
/// </summary>
public sealed class ApiVersionFilter : IEndpointFilter
{
    public const string SupportedVersion = "7.0";

    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var version = FromQuery(context.HttpContext.Request) ?? FromAcceptHeader(context.HttpContext.Request);
        if (version is null)
        {
            return ValueTask.FromResult<object?>(AdoErrors.ApiVersionMissing());
        }

        return version == SupportedVersion
            ? next(context)
            : ValueTask.FromResult<object?>(AdoErrors.ApiVersionUnsupported(version));
    }

    private static string? FromQuery(HttpRequest request) =>
        request.Query.TryGetValue("api-version", out var values) ? values[0] ?? "" : null;

    private static string? FromAcceptHeader(HttpRequest request)
    {
        if (!MediaTypeHeaderValue.TryParseList(request.Headers.Accept, out var mediaTypes))
        {
            return null;
        }

        return mediaTypes
            .SelectMany(mediaType => mediaType.Parameters)
            .Where(parameter => parameter.Name.Equals("api-version", StringComparison.OrdinalIgnoreCase))
            .Select(parameter => parameter.Value.ToString())
            .FirstOrDefault();
    }
}
