using AdoPulse.AzureDevOps;
using AdoPulse.AzureDevOps.Http;
using AdoPulse.Collector.Platform;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Collector.Jobs;

/// <summary>
/// Platform health (F-051), per collection. Each run saves the connection's finished minutes of request totals
/// (taking them is atomic, so a minute is saved by one run only, and a minute seen again is merged into its row), checks that the collection answers with a one-project
/// read (Projects - List, $top=1) and records how that went, then, when it answered, replaces the list of projects
/// in the new, createPending, and deleting states (Projects - List stateFilter). A failed check is recorded, not a
/// failed run. Skipped for a connection never tested. The item count is the pending projects found.
/// </summary>
public sealed class PlatformJob(IOptions<CollectorOptions> options, PlatformMetrics metrics, TimeProvider time) : ICollectorJob
{
    public const string JobName = "platform";

    /// <summary>Project states that mean the project is not ready: being created, queued for creation, or being deleted.</summary>
    public static readonly IReadOnlyList<string> PendingStates = ["new", "createPending", "deleting"];

    public string Name => JobName;

    public JobSettings Settings => options.Value.Jobs.Platform;

    public string? SkipReason(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.ProbeAreas.Count == 0 ? "Not tested yet: run Test connection on this connection first." : null;
    }

    public async Task<int> RunAsync(CollectorJobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        await SaveMinutesAsync(context, cancellationToken);

        var started = time.GetTimestamp();
        var outcome = RequestOutcome.Success;
        try
        {
            await context.Client.CheckReachableAsync(context.Collection, cancellationToken);
        }
        catch (AdoException error)
        {
            outcome = MeasuringHandler.OutcomeOf(error);
        }
        context.Db.PlatformChecks.Add(new PlatformCheck
        {
            ProfileId = context.Profile.Id,
            Collection = context.Collection,
            CheckedAt = context.Now,
            Outcome = PlatformMetrics.Name(outcome),
            DurationMilliseconds = outcome == RequestOutcome.CircuitOpen ? 0 : (long)time.GetElapsedTime(started).TotalMilliseconds,
        });
        await context.Db.SaveChangesAsync(cancellationToken);
        if (outcome != RequestOutcome.Success)
        {
            return 0;
        }

        var found = new List<PendingProject>();
        try
        {
            foreach (var state in PendingStates)
            {
                foreach (var project in await context.Client.GetProjectsInStateAsync(context.Collection, state, cancellationToken))
                {
                    found.Add(new PendingProject
                    {
                        ProfileId = context.Profile.Id,
                        Collection = context.Collection,
                        ProjectId = Truncate(project.Id.ToString(), 64),
                        Name = Truncate(project.Name ?? "", 256),
                        State = state,
                        LastUpdateTime = project.LastUpdateTime,
                        SeenAt = context.Now,
                    });
                }
            }
        }
        catch (AdoException)
        {
            // The list from the last run that read it stays.
            return 0;
        }
        await context.Db.PendingProjects
            .Where(project => project.ProfileId == context.Profile.Id && project.Collection == context.Collection)
            .ExecuteDeleteAsync(cancellationToken);
        context.Db.PendingProjects.AddRange(found.DistinctBy(project => project.ProjectId));
        await context.Db.SaveChangesAsync(cancellationToken);
        return found.Count;
    }

    private async Task SaveMinutesAsync(CollectorJobContext context, CancellationToken cancellationToken)
    {
        foreach (var minute in metrics.TakeFinished(context.Profile.Id))
        {
            var stored = await context.Db.PlatformMinutes.SingleOrDefaultAsync(
                row => row.ProfileId == minute.ProfileId && row.Minute == minute.Minute && row.Area == minute.Area, cancellationToken);
            if (stored is null)
            {
                context.Db.PlatformMinutes.Add(minute);
            }
            else
            {
                PlatformMetrics.Merge(stored, minute);
            }
        }
        await context.Db.SaveChangesAsync(cancellationToken);
    }

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];
}
