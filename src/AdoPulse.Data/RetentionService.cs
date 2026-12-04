using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Data;

/// <summary>Deletes history older than the configured windows, in batches, with the cutoff taken from TimeProvider.</summary>
public sealed class RetentionService(AdoPulseDbContext db, TimeProvider time, IOptions<DatabaseOptions> options)
{
    public async Task<RetentionResult> PurgeAsync(CancellationToken cancellationToken)
    {
        var retention = options.Value.Retention;
        var now = time.GetUtcNow();

        var snapshotCutoff = now.AddDays(-retention.AgentSnapshotDays);
        var snapshots = await DeleteInBatchesAsync(
            db.AgentSnapshots.Where(snapshot => snapshot.CapturedAt < snapshotCutoff).OrderBy(snapshot => snapshot.Id),
            retention.BatchSize, cancellationToken);
        // The agents' hourly summary (F-084) is kept as long as the snapshots it sums up: an hour goes once it has ended before the cutoff.
        var hourCutoff = AgentHour.HourOf(snapshotCutoff);
        var agentHours = await DeleteInBatchesAsync(
            db.AgentHours.Where(hour => hour.Hour < hourCutoff).OrderBy(hour => hour.Id),
            retention.BatchSize, cancellationToken);

        var runCutoff = now.AddDays(-retention.CollectorRunDays);
        var runs = await DeleteInBatchesAsync(
            db.CollectorRuns.Where(run => run.StartedAt < runCutoff).OrderBy(run => run.Id),
            retention.BatchSize, cancellationToken);

        var queueCutoff = now.AddDays(-retention.QueueSnapshotDays);
        var queues = await DeleteInBatchesAsync(
            db.QueueSnapshots.Where(queue => queue.CapturedAt < queueCutoff).OrderBy(queue => queue.Id),
            retention.BatchSize, cancellationToken);

        var waitCutoff = now.AddDays(-retention.JobWaitDays);
        var waits = await DeleteInBatchesAsync(
            db.JobWaits.Where(wait => wait.AssignedAt < waitCutoff).OrderBy(wait => wait.Id),
            retention.BatchSize, cancellationToken);

        var buildCutoff = now.AddDays(-retention.CompletedBuildDays);
        var completed = await DeleteInBatchesAsync(
            db.CompletedBuilds.Where(build => build.FinishTime < buildCutoff).OrderBy(build => build.Id),
            retention.BatchSize, cancellationToken);
        // The tasks a pipeline uses (F-085) go with the run they were read from.
        var taskUsages = await DeleteInBatchesAsync(
            db.TaskUsages.Where(usage => usage.FinishTime < buildCutoff).OrderBy(usage => usage.Id),
            retention.BatchSize, cancellationToken);
        var taskUsageReads = await DeleteInBatchesAsync(
            db.TaskUsageReads.Where(read => read.FinishTime < buildCutoff).OrderBy(read => read.Id),
            retention.BatchSize, cancellationToken);

        var runningCutoff = now.AddDays(-retention.RunningBuildDays);
        var running = await DeleteInBatchesAsync(
            db.RunningBuilds.Where(build => build.CapturedAt < runningCutoff).OrderBy(build => build.Id),
            retention.BatchSize, cancellationToken);
        var captures = await DeleteInBatchesAsync(
            db.BuildsCaptures.Where(capture => capture.CapturedAt < runningCutoff).OrderBy(capture => capture.Id),
            retention.BatchSize, cancellationToken);
        // Snapshots of deployments in progress (F-088) last as long as those of running builds.
        var activeDeployments = await DeleteInBatchesAsync(
            db.ActiveDeployments.Where(deployment => deployment.CapturedAt < runningCutoff).OrderBy(deployment => deployment.Id),
            retention.BatchSize, cancellationToken);
        var activeDeploymentScans = await DeleteInBatchesAsync(
            db.ActiveDeploymentScans.Where(scan => scan.TriedAt < runningCutoff).OrderBy(scan => scan.Id),
            retention.BatchSize, cancellationToken);

        var testRunCutoff = now.AddDays(-retention.TestRunDays);
        var testRuns = await DeleteInBatchesAsync(
            db.TestRunRecords.Where(run => run.CompletedDate < testRunCutoff).OrderBy(run => run.Id),
            retention.BatchSize, cancellationToken);

        var pullRequestCutoff = now.AddDays(-retention.PullRequestDays);
        var pullRequests = await DeleteInBatchesAsync(
            db.PullRequestRecords.Where(pr => pr.ClosedDate != null && pr.ClosedDate < pullRequestCutoff).OrderBy(pr => pr.Id),
            retention.BatchSize, cancellationToken);

        var attachmentCutoff = now.AddDays(-retention.AttachmentDays);
        var attachments = await DeleteInBatchesAsync(
            db.AttachmentRecords.Where(attachment => attachment.AttachedDate < attachmentCutoff).OrderBy(attachment => attachment.Id),
            retention.BatchSize, cancellationToken);

        var platformCutoff = now.AddDays(-retention.PlatformDays);
        var platformMinutes = await DeleteInBatchesAsync(
            db.PlatformMinutes.Where(minute => minute.Minute < platformCutoff).OrderBy(minute => minute.Id),
            retention.BatchSize, cancellationToken);
        var platformChecks = await DeleteInBatchesAsync(
            db.PlatformChecks.Where(check => check.CheckedAt < platformCutoff).OrderBy(check => check.Id),
            retention.BatchSize, cancellationToken);

        var activityCutoff = now.AddDays(-retention.ActivityDays);
        var activities = await DeleteInBatchesAsync(
            db.UserActivities.Where(activity => activity.Hour < activityCutoff).OrderBy(activity => activity.Id),
            retention.BatchSize, cancellationToken);

        var deploymentCutoff = now.AddDays(-retention.DeploymentDays);
        var deployments = await DeleteInBatchesAsync(
            db.EnvironmentDeployments.Where(deployment => deployment.FinishTime < deploymentCutoff).OrderBy(deployment => deployment.Id),
            retention.BatchSize, cancellationToken);

        // Notifications go with their alerts (cascade).
        var alertCutoff = now.AddDays(-retention.AlertDays);
        var alerts = await DeleteInBatchesAsync(
            db.Alerts.Where(alert => alert.ResolvedAt != null && alert.ResolvedAt < alertCutoff).OrderBy(alert => alert.Id),
            retention.BatchSize, cancellationToken);

        return new RetentionResult(snapshots, runs, queues, waits, completed, running, captures, testRuns, pullRequests, attachments,
            platformMinutes, platformChecks, activities, deployments, alerts, agentHours, taskUsages, taskUsageReads,
            activeDeployments, activeDeploymentScans);
    }

    private static async Task<int> DeleteInBatchesAsync<T>(IQueryable<T> expired, int batchSize, CancellationToken cancellationToken)
    {
        var total = 0;
        int deleted;
        do
        {
            deleted = await expired.Take(batchSize).ExecuteDeleteAsync(cancellationToken);
            total += deleted;
        }
        while (deleted == batchSize);
        return total;
    }
}
