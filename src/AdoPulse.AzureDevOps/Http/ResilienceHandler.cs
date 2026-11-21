using System.Net;

namespace AdoPulse.AzureDevOps.Http;

/// <summary>
/// The outermost handler: the circuit breaker, a timeout per attempt, and retries with exponential
/// backoff and jitter for reads that failed in a way worth retrying (network errors, timeouts, 429,
/// 502, 503, 504). Retry-After is honored up to a limit. Client errors are never retried.
/// </summary>
public sealed class ResilienceHandler(
    AdoClientOptions options,
    CircuitBreaker breaker,
    TimeProvider time,
    AdoClientHooks? hooks,
    HttpMessageHandler inner) : DelegatingHandler(inner)
{
    private static readonly HttpStatusCode[] _retryableStatuses =
        [HttpStatusCode.TooManyRequests, HttpStatusCode.BadGateway, HttpStatusCode.ServiceUnavailable, HttpStatusCode.GatewayTimeout];

    private readonly Func<TimeSpan, CancellationToken, Task> _delay = hooks?.Delay ?? ((wait, cancel) => Task.Delay(wait, time, cancel));
    private readonly Func<double> _jitter = hooks?.Jitter ?? Random.Shared.NextDouble;

    /// <summary>Marks a request that only reads (a WIQL query sent as POST), so it is retried like a GET.</summary>
    public static readonly HttpRequestOptionsKey<bool> ReadOnlyRequest = new("AdoPulse.ReadOnly");

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!breaker.AllowsRequests)
        {
            throw new AdoException(AdoErrorKind.Unavailable,
                "Calls to Azure DevOps are paused for a moment after repeated failures. They resume shortly.")
            { CircuitOpen = true };
        }

        // GET and HEAD, and a POST the client marked as a read (a WIQL query), are safe to send again.
        var canRetry = request.Method == HttpMethod.Get || request.Method == HttpMethod.Head
            || (request.Options.TryGetValue(ReadOnlyRequest, out var readOnly) && readOnly);
        for (var attempt = 1; ; attempt++)
        {
            var last = !canRetry || attempt >= options.MaxAttempts;
            HttpResponseMessage response;
            using (var attemptTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                attemptTimeout.CancelAfter(options.Timeout);
                try
                {
                    response = await base.SendAsync(request, attemptTimeout.Token);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    if (last)
                    {
                        breaker.RecordFailure();
                        throw new AdoException(AdoErrorKind.Timeout, $"Azure DevOps did not answer within {options.Timeout.TotalSeconds:0.#} seconds.");
                    }
                    await _delay(Backoff(attempt), cancellationToken);
                    continue;
                }
                catch (HttpRequestException error) when (error.HttpRequestError == HttpRequestError.SecureConnectionError)
                {
                    throw new AdoException(AdoErrorKind.TlsFailed,
                        "The server's certificate is not trusted. Check the base URL, or add the internal CA as a trusted CA bundle.");
                }
                catch (HttpRequestException)
                {
                    if (last)
                    {
                        breaker.RecordFailure();
                        throw new AdoException(AdoErrorKind.Unavailable, "Azure DevOps could not be reached.");
                    }
                    await _delay(Backoff(attempt), cancellationToken);
                    continue;
                }
            }

            var status = response.StatusCode;
            var retryAfter = RetryAfter(response);
            if (status == HttpStatusCode.TooManyRequests && retryAfter > options.MaxRetryAfter)
            {
                response.Dispose();
                throw new AdoException(AdoErrorKind.RateLimited,
                    "Azure DevOps asked AdoPulse to wait longer than it will. Try again later.", status, retryAfter);
            }
            if (!last && _retryableStatuses.Contains(status))
            {
                response.Dispose();
                await _delay(status == HttpStatusCode.TooManyRequests && retryAfter is { } wait ? wait : Backoff(attempt), cancellationToken);
                continue;
            }

            // A server that answers, even with 401 or 404, is healthy; only 5xx and 429 count against it.
            if ((int)status >= 500 || status == HttpStatusCode.TooManyRequests)
            {
                breaker.RecordFailure();
            }
            else
            {
                breaker.RecordSuccess();
            }
            return response;
        }
    }

    private TimeSpan Backoff(int attempt) =>
        options.BaseDelay * Math.Pow(2, attempt - 1) * (0.5 + (_jitter() * 0.5));

    private TimeSpan? RetryAfter(HttpResponseMessage response) => response.Headers.RetryAfter switch
    {
        { Delta: { } delta } => delta,
        { Date: { } date } => date - time.GetUtcNow() is var wait && wait > TimeSpan.Zero ? wait : TimeSpan.Zero,
        _ => null,
    };
}
