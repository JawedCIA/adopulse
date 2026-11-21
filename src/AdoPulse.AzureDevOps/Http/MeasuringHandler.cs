using System.Net;

namespace AdoPulse.AzureDevOps.Http;

/// <summary>
/// The outermost handler (F-051): reports each request, once however often it was retried, to an
/// <see cref="IRequestObserver"/>: its area from the URL path, how it ended, and how long it took.
/// </summary>
public sealed class MeasuringHandler(IRequestObserver observer, CircuitBreaker breaker, TimeProvider time, HttpMessageHandler inner)
    : DelegatingHandler(inner)
{
    private static readonly HashSet<string> _areas = new(StringComparer.Ordinal) { "distributedtask", "build", "wit", "test", "git" };

    /// <summary>The API area of a request from its path: the segment after <c>_apis</c>, or analytics for <c>_odata</c>.</summary>
    public static string AreaOf(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (var index = 0; index < segments.Length; index++)
        {
            if (segments[index].Equals("_odata", StringComparison.OrdinalIgnoreCase))
            {
                return "analytics";
            }
            if (segments[index].Equals("_apis", StringComparison.OrdinalIgnoreCase) && index + 1 < segments.Length)
            {
                var area = segments[index + 1].ToLowerInvariant();
                return area == "projects" ? "core" : _areas.Contains(area) ? area : "other";
            }
        }
        return "other";
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var area = request.RequestUri is { } uri ? AreaOf(uri) : "other";
        if (!breaker.AllowsRequests)
        {
            Report(area, RequestOutcome.CircuitOpen, TimeSpan.Zero);
            return await base.SendAsync(request, cancellationToken);
        }
        var started = time.GetTimestamp();
        try
        {
            var response = await base.SendAsync(request, cancellationToken);
            Report(area, OutcomeOf(response.StatusCode), time.GetElapsedTime(started));
            return response;
        }
        catch (AdoException error)
        {
            Report(area, OutcomeOf(error), time.GetElapsedTime(started));
            throw;
        }
    }

    /// <summary>How a request that failed with <paramref name="error"/> ended.</summary>
    public static RequestOutcome OutcomeOf(AdoException error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error.CircuitOpen ? RequestOutcome.CircuitOpen : error.Kind switch
        {
            AdoErrorKind.Timeout => RequestOutcome.Timeout,
            AdoErrorKind.RateLimited => RequestOutcome.Throttled,
            AdoErrorKind.Unavailable when error.StatusCode is { } status && (int)status >= 500 => RequestOutcome.ServerError,
            AdoErrorKind.Unavailable or AdoErrorKind.TlsFailed => RequestOutcome.NetworkError,
            _ => RequestOutcome.ClientError,
        };
    }

    private static RequestOutcome OutcomeOf(HttpStatusCode status) => (int)status switch
    {
        429 => RequestOutcome.Throttled,
        >= 500 => RequestOutcome.ServerError,
        >= 400 => RequestOutcome.ClientError,
        _ => RequestOutcome.Success,
    };

    private void Report(string area, RequestOutcome outcome, TimeSpan duration)
    {
        try
        {
            observer.Observe(new RequestObservation(area, outcome, duration));
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Measuring must never break a request.
        }
    }
}
