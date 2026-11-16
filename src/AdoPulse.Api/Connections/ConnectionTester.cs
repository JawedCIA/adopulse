using System.Security.Cryptography;
using AdoPulse.AzureDevOps;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Connections;

/// <summary>The outcome of Test connection, as the API returns it. Never holds a secret.</summary>
public sealed record ConnectionTestResponse(bool Succeeded, string Summary, DateTimeOffset ProbedAt, IReadOnlyList<ProbeAreaResponse> Areas);

/// <summary>
/// Runs the capability probe for a profile with its decrypted secret and saves what it found on the
/// profile (time, summary, areas, and the available areas as capabilities). The secret lives only in
/// memory for the call.
/// </summary>
public sealed class ConnectionTester(AdoPulseDbContext db, SecretProtector secrets, AdoClients clients, TimeProvider time)
{
    public async Task<ConnectionTestResponse?> TestAsync(Guid id, CancellationToken cancellationToken)
    {
        var profile = await db.ConnectionProfiles.SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (profile is null)
        {
            return null;
        }

        var report = await ProbeAsync(profile, cancellationToken);
        var now = time.GetUtcNow();
        profile.ProbedAt = now;
        profile.ProbeSummary = report.Summary;
        profile.ProbeAreas = [.. report.Areas.Select(area => new ProbeArea { Area = area.Area, Status = area.Status })];
        profile.Capabilities = [.. report.Areas.Where(area => area.Status == CapabilityProbe.Available).Select(area => area.Area)];
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Someone saved the profile meanwhile; their change wins and the next test records again.
        }
        return new ConnectionTestResponse(report.Succeeded, report.Summary, now,
            [.. report.Areas.Select(area => new ProbeAreaResponse(area.Area, area.Status))]);
    }

    private async Task<ProbeReport> ProbeAsync(ConnectionProfile profile, CancellationToken cancellationToken)
    {
        string? secret = null;
        if (profile.ProtectedSecret is not null)
        {
            try
            {
                secret = secrets.Unprotect(profile.ProtectedSecret);
            }
            catch (CryptographicException)
            {
                return new ProbeReport(false,
                    "The saved token or password can no longer be decrypted (the encryption keys changed). Edit the connection and enter it again.",
                    [], Error: null);
            }
        }

        try
        {
            using var client = clients.Create(profile, secret);
            return await CapabilityProbe.RunAsync(client, profile.Collections, cancellationToken);
        }
        catch (AdoException error)
        {
            // Raised while building the client, for example an unreadable CA bundle; its message is safe.
            return new ProbeReport(false, error.Message, [], error.Kind);
        }
    }
}
