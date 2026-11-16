namespace AdoPulse.AzureDevOps.Http;

/// <summary>
/// Refuses, before anything is sent, a request whose scheme, host, or port differs from the
/// connection's base URL. Enforced here, in the pipeline, not only when the profile is saved.
/// </summary>
public sealed class HostAllowlistHandler(Uri baseUrl, HttpMessageHandler inner) : DelegatingHandler(inner)
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var target = request.RequestUri;
        if (target is null
            || !target.IsAbsoluteUri
            || !string.Equals(target.Scheme, baseUrl.Scheme, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(target.IdnHost, baseUrl.IdnHost, StringComparison.OrdinalIgnoreCase)
            || target.Port != baseUrl.Port)
        {
            throw new AdoException(AdoErrorKind.HostNotAllowed,
                "The request was for a host other than this connection's, so it was not sent.");
        }
        return base.SendAsync(request, cancellationToken);
    }
}
