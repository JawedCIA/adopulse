namespace AdoPulse.Api.Security;

/// <summary>Rejects a request without <see cref="AntiforgeryHeader.Name"/>: <see cref="AntiforgeryHeader.Value"/> with a 400 problem.</summary>
public sealed class AntiforgeryHeaderFilter : IEndpointFilter
{
    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var headers = context.HttpContext.Request.Headers;
        if (headers.TryGetValue(AntiforgeryHeader.Name, out var value) && value == AntiforgeryHeader.Value)
        {
            return next(context);
        }
        return ValueTask.FromResult<object?>(Results.Problem(
            title: "Missing request header",
            detail: $"Requests that change data must send the {AntiforgeryHeader.Name} header.",
            statusCode: StatusCodes.Status400BadRequest));
    }
}
