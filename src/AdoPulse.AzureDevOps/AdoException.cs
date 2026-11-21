using System.Net;

namespace AdoPulse.AzureDevOps;

/// <summary>What went wrong talking to Azure DevOps.</summary>
public enum AdoErrorKind
{
    /// <summary>401: the credentials were refused.</summary>
    AuthFailed,

    /// <summary>403: signed in, but not allowed to read this.</summary>
    Forbidden,

    /// <summary>404: no such collection, project, pool, or API on this server.</summary>
    NotFound,

    /// <summary>429 with a wait too long to honor, or still limited after the last attempt.</summary>
    RateLimited,

    /// <summary>5xx, a network failure, or the circuit is open.</summary>
    Unavailable,

    /// <summary>The server's certificate is not trusted, or the CA bundle cannot be used.</summary>
    TlsFailed,

    /// <summary>No answer within the timeout, on every attempt.</summary>
    Timeout,

    /// <summary>The request was for a host other than the profile's; it was never sent.</summary>
    HostNotAllowed,

    /// <summary>The response was larger than the cap.</summary>
    ResponseTooLarge,

    /// <summary>A redirect, a 400, or a body the client cannot read.</summary>
    InvalidResponse,
}

/// <summary>
/// A failed call to Azure DevOps. The message is written by the client and never contains a secret,
/// a header, or the response body; no inner exception is kept, so nothing from below leaks through.
/// </summary>
public sealed class AdoException : Exception
{
    public AdoException(AdoErrorKind kind, string message, HttpStatusCode? statusCode = null, TimeSpan? retryAfter = null)
        : base(message)
    {
        Kind = kind;
        StatusCode = statusCode;
        RetryAfter = retryAfter;
    }

    public AdoErrorKind Kind { get; }

    public HttpStatusCode? StatusCode { get; }

    /// <summary>For <see cref="AdoErrorKind.RateLimited"/>: how long the server asked to wait, when it said.</summary>
    public TimeSpan? RetryAfter { get; }

    /// <summary>Not sent: the circuit breaker was open after repeated failures (F-051).</summary>
    public bool CircuitOpen { get; init; }
}
