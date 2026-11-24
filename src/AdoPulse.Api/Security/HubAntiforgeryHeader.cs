namespace AdoPulse.Api.Security;

/// <summary>
/// The antiforgery check for a SignalR hub (F-026), whose endpoints take no endpoint filters. Every request must
/// send <see cref="AntiforgeryHeader.Name"/>, negotiation included, except a GET that names a negotiated connection
/// (<c>?id=</c>): a browser cannot add headers to a WebSocket or EventSource request, and the id is known only to the
/// page that negotiated it, which needed the header. A GET without an id, which would open a connection without
/// negotiating, is refused.
/// </summary>
public static class HubAntiforgeryHeader
{
    private const string ConnectionIdParameter = "id";

    public static TBuilder RequireHubAntiforgeryHeader<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Add(endpoint =>
        {
            endpoint.Metadata.Add(new AntiforgeryHeaderMetadata());
            var inner = endpoint.RequestDelegate;
            if (inner is null)
            {
                return;
            }
            endpoint.RequestDelegate = context => IsAllowed(context.Request) ? inner(context) : RefuseAsync(context);
        });
        return builder;
    }

    private static bool IsAllowed(HttpRequest request) =>
        (request.Headers.TryGetValue(AntiforgeryHeader.Name, out var value) && value == AntiforgeryHeader.Value)
        || (HttpMethods.IsGet(request.Method) && !string.IsNullOrEmpty(request.Query[ConnectionIdParameter]));

    private static Task RefuseAsync(HttpContext context) =>
        Results.Problem(
                title: "Missing request header",
                detail: $"Hub requests must send the {AntiforgeryHeader.Name} header, or name a negotiated connection.",
                statusCode: StatusCodes.Status400BadRequest)
            .ExecuteAsync(context);
}
