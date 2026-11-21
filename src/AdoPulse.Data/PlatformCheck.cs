namespace AdoPulse.Data;

/// <summary>One availability check of a collection by the platform job (F-051): when, how it ended, and how long it took.</summary>
public sealed class PlatformCheck
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public required string Collection { get; set; }

    public DateTimeOffset CheckedAt { get; set; }

    /// <summary>A request outcome: success, clientError, throttled, serverError, timeout, networkError, or circuitOpen.</summary>
    public required string Outcome { get; set; }

    public long DurationMilliseconds { get; set; }

    /// <summary>The server answered the check successfully.</summary>
    public bool Succeeded => Outcome == "success";
}
