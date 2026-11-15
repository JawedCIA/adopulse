using AdoPulse.Data;

namespace AdoPulse.Api.Audit;

/// <summary>Adds audit entries to the current unit of work, so they are saved together with the change they describe.</summary>
public sealed class AuditWriter(AdoPulseDbContext db, TimeProvider time)
{
    public void Add(string actor, string? clientIp, string action, string targetType, string? targetId, string? details = null) =>
        db.AuditEntries.Add(new AuditEntry
        {
            At = time.GetUtcNow(),
            Actor = actor,
            ClientIp = clientIp,
            Action = action,
            TargetType = targetType,
            TargetId = targetId,
            Details = details,
        });
}
