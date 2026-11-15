namespace AdoPulse.Data;

/// <summary>
/// One admin action: who, what, when, and from where (docs/SECURITY.md, Auditing). Append-only:
/// <see cref="AdoPulseDbContext"/> refuses to update or delete entries. Details never hold secrets.
/// </summary>
public sealed class AuditEntry
{
    public long Id { get; set; }

    public DateTimeOffset At { get; set; }

    public required string Actor { get; set; }

    /// <summary>For example connection.created, connection.secret.set.</summary>
    public required string Action { get; set; }

    public required string TargetType { get; set; }

    public string? TargetId { get; set; }

    public string? ClientIp { get; set; }

    public string? Details { get; set; }
}
