using AdoPulse.AzureDevOps;
using AdoPulse.Data;

namespace AdoPulse.Collector;

/// <summary>
/// One kind of data the collector gathers. It runs once per profile and collection every interval, or once per
/// profile for a server-wide job (<see cref="ServerWide"/>); the scheduler records each run and keeps one profile's
/// failure from touching another's.
/// </summary>
public interface ICollectorJob
{
    /// <summary>Recorded on each CollectorRun, for example "agents".</summary>
    string Name { get; }

    JobSettings Settings { get; }

    /// <summary>
    /// The job reads data that belongs to the server, not a collection (agent pools, F-081): it runs once per profile
    /// and reads through the profile's collections itself; its runs are recorded under <see cref="CollectorRun.AllCollections"/>.
    /// </summary>
    bool ServerWide => false;

    /// <summary>Why the job does not apply to this profile (recorded as a skipped run), or null to run it.</summary>
    string? SkipReason(ConnectionProfile profile);

    /// <summary>Collects and saves; returns how many items it wrote.</summary>
    Task<int> RunAsync(CollectorJobContext context, CancellationToken cancellationToken);
}

/// <summary>
/// What a run works with: the profile, one collection (<see cref="CollectorRun.AllCollections"/> for a server-wide
/// job), a client, and its own database context.
/// </summary>
public sealed record CollectorJobContext(
    ConnectionProfile Profile, string Collection, AdoClient Client, AdoPulseDbContext Db, DateTimeOffset Now);

/// <summary>
/// Supplies a client for a profile, its secret decrypted. The host provides it (the API's Data
/// Protection keys), so the collector never handles secret storage.
/// </summary>
public interface IAdoClientFactory
{
    /// <summary>Throws <see cref="AdoException"/> when a client cannot be built, for example an unreadable secret.</summary>
    AdoClient Create(ConnectionProfile profile);
}
