namespace AdoPulse.AzureDevOps;

/// <summary>How a request to Azure DevOps ended (F-051).</summary>
public enum RequestOutcome
{
    /// <summary>An answer below 400.</summary>
    Success,

    /// <summary>4xx other than 429: the server answered, so it is up, but refused this request.</summary>
    ClientError,

    /// <summary>429, retried until it worked or the wait asked for was too long.</summary>
    Throttled,

    /// <summary>5xx on the last attempt.</summary>
    ServerError,

    /// <summary>No answer within the timeout on the last attempt.</summary>
    Timeout,

    /// <summary>The server could not be reached, or its certificate was not trusted.</summary>
    NetworkError,

    /// <summary>Not sent: the circuit breaker was open after repeated failures.</summary>
    CircuitOpen,
}

/// <summary>
/// One request to Azure DevOps (F-051): the API area it went to (<c>core</c>, <c>distributedtask</c>, <c>build</c>,
/// <c>wit</c>, <c>test</c>, <c>git</c>, <c>analytics</c>, or <c>other</c>), how it ended, and how long it took from
/// the first send to the last answer, retries included. Nothing else about the request is kept: no URL, query, or body.
/// </summary>
public sealed record RequestObservation(string Area, RequestOutcome Outcome, TimeSpan Duration);

/// <summary>Receives a <see cref="RequestObservation"/> for every request a client sends. Must be quick and must not throw.</summary>
public interface IRequestObserver
{
    void Observe(RequestObservation observation);
}
