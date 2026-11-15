namespace AdoPulse.Api.Security;

/// <summary>
/// The custom header every state-changing request must send. A cross-site form cannot set custom
/// headers, and with CORS off a cross-origin script cannot either, so its presence proves the
/// request came from the app itself (docs/SECURITY.md).
/// </summary>
public static class AntiforgeryHeader
{
    public const string Name = "X-AdoPulse-Request";
    public const string Value = "1";

    /// <summary>Requires the header on this endpoint; the endpoint-policy test checks every POST, PUT, PATCH, and DELETE has it.</summary>
    public static TBuilder RequireAntiforgeryHeader<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.AddEndpointFilter(new AntiforgeryHeaderFilter());
        builder.WithMetadata(new AntiforgeryHeaderMetadata());
        return builder;
    }
}
