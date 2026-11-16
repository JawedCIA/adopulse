namespace AdoPulse.Data;

/// <summary>One area the capability probe checked (F-021), and what it found.</summary>
public sealed class ProbeArea
{
    /// <summary>For example "core" or "distributedTask".</summary>
    public required string Area { get; set; }

    /// <summary>"available", "notPermitted", or "notAvailable".</summary>
    public required string Status { get; set; }
}
