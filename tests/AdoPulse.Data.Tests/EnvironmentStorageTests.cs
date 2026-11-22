using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Data.Tests;

/// <summary>F-067: deployments to environments, where the environments job stands per environment, and their retention.</summary>
public sealed class EnvironmentStorageTests
{
    private static readonly Guid _profile = Guid.Parse("4f7d2c1a-0000-0000-0000-000000000067");
    private static readonly DateTimeOffset _now = new(2026, 11, 21, 9, 0, 0, TimeSpan.Zero);

    private static EnvironmentDeployment Deployment(long recordId, DateTimeOffset finished, int environmentId = 4) => new()
    {
        ProfileId = _profile,
        Collection = "DefaultCollection",
        Project = "Payments",
        EnvironmentId = environmentId,
        Environment = "Production",
        RecordId = recordId,
        PipelineId = 12,
        Pipeline = "Payments deploy",
        StageName = "Deploy to Production",
        Result = "succeeded",
        QueueTime = finished.AddMinutes(-12),
        StartTime = finished.AddMinutes(-10),
        FinishTime = finished,
    };

    [Fact]
    public async Task Deployments_and_scans_round_trip()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using (var write = database.NewContext())
        {
            write.EnvironmentDeployments.Add(Deployment(9_000_000_001, _now));
            write.EnvironmentScans.Add(new EnvironmentScan
            {
                ProfileId = _profile,
                Collection = "DefaultCollection",
                Project = "Payments",
                EnvironmentId = 4,
                Environment = "Production",
                BacklogOpen = false,
                ReadAt = _now,
            });
            await write.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = database.NewContext();
        var deployment = await read.EnvironmentDeployments.SingleAsync(TestContext.Current.CancellationToken);
        var scan = await read.EnvironmentScans.SingleAsync(TestContext.Current.CancellationToken);

        Assert.Equal(("Payments", 4, "Production", 9_000_000_001L, (int?)12, "Payments deploy", "Deploy to Production", "succeeded"),
            (deployment.Project, deployment.EnvironmentId, deployment.Environment, deployment.RecordId, deployment.PipelineId, deployment.Pipeline,
            deployment.StageName, deployment.Result));
        Assert.Equal(((DateTimeOffset?)_now.AddMinutes(-12), (DateTimeOffset?)_now.AddMinutes(-10), _now),
            (deployment.QueueTime, deployment.StartTime, deployment.FinishTime));
        Assert.Equal((false, (DateTimeOffset?)_now), (scan.BacklogOpen, scan.ReadAt));
        Assert.True(new EnvironmentScan { Collection = "c", Project = "p", Environment = "e" }.BacklogOpen);
    }

    [Fact]
    public async Task A_record_is_stored_once_per_environment_and_a_scan_once_per_environment()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using var context = database.NewContext();
        context.EnvironmentDeployments.AddRange(Deployment(1, _now), Deployment(1, _now));
        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(TestContext.Current.CancellationToken));

        await using var other = database.NewContext();
        other.EnvironmentDeployments.AddRange(Deployment(1, _now), Deployment(1, _now, environmentId: 5), Deployment(2, _now));
        await other.SaveChangesAsync(TestContext.Current.CancellationToken);

        await using var scans = database.NewContext();
        EnvironmentScan Scan() => new() { ProfileId = _profile, Collection = "DefaultCollection", Project = "Payments", EnvironmentId = 4, Environment = "Production" };
        scans.EnvironmentScans.AddRange(Scan(), Scan());
        await Assert.ThrowsAsync<DbUpdateException>(() => scans.SaveChangesAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_yaml_environment_and_a_release_stage_with_the_same_id_are_kept_apart_and_a_project_has_one_release_position()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using (var write = database.NewContext())
        {
            var release = Deployment(1, _now);
            release.Kind = EnvironmentKinds.Release;
            write.EnvironmentDeployments.AddRange(Deployment(1, _now), release);
            write.EnvironmentScans.AddRange(
                new EnvironmentScan { ProfileId = _profile, Collection = "DefaultCollection", Project = "Payments", EnvironmentId = 4, Environment = "Production" },
                new EnvironmentScan
                {
                    ProfileId = _profile,
                    Collection = "DefaultCollection",
                    Project = "Payments",
                    Kind = EnvironmentKinds.Release,
                    EnvironmentId = 4,
                    Environment = "PROD",
                    Rank = 3,
                    ReleasePipelineId = 7,
                    ReleasePipeline = "Payments Release",
                });
            write.ReleaseScans.Add(new ReleaseScan { ProfileId = _profile, Collection = "DefaultCollection", Project = "Payments", ReadFrom = _now.AddDays(-90) });
            await write.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = database.NewContext();
        Assert.Equal([EnvironmentKinds.Release, EnvironmentKinds.Yaml],
            (await read.EnvironmentDeployments.Select(deployment => deployment.Kind).ToListAsync(TestContext.Current.CancellationToken)).Order());
        var stage = await read.EnvironmentScans.SingleAsync(scan => scan.Kind == EnvironmentKinds.Release, TestContext.Current.CancellationToken);
        Assert.Equal(((int?)3, (int?)7, "Payments Release"), (stage.Rank, stage.ReleasePipelineId, stage.ReleasePipeline));
        Assert.Equal(_now.AddDays(-90), (await read.ReleaseScans.SingleAsync(TestContext.Current.CancellationToken)).ReadFrom);
        Assert.Equal(EnvironmentKinds.Yaml, new EnvironmentDeployment { Collection = "c", Project = "p", Environment = "e", Pipeline = "x", Result = "r" }.Kind);

        await using var twice = database.NewContext();
        twice.ReleaseScans.Add(new ReleaseScan { ProfileId = _profile, Collection = "DefaultCollection", Project = "Payments", ReadFrom = _now });
        await Assert.ThrowsAsync<DbUpdateException>(() => twice.SaveChangesAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Retention_removes_deployments_finished_before_their_window_which_defaults_to_90_days()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using (var seed = database.NewContext())
        {
            seed.EnvironmentDeployments.AddRange(Deployment(1, _now.AddDays(-10)), Deployment(2, _now.AddDays(-2)));
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        await using var context = database.NewContext();
        var service = new RetentionService(context, new FakeClock(_now), Options.Create(new DatabaseOptions
        {
            Provider = "Sqlite",
            ConnectionString = "Data Source=:memory:",
            Retention = { DeploymentDays = 7 },
        }));

        var result = await service.PurgeAsync(TestContext.Current.CancellationToken);

        Assert.Equal(90, new RetentionOptions().DeploymentDays);
        Assert.Equal(1, result.DeploymentsDeleted);
        Assert.Equal(2, (await context.EnvironmentDeployments.SingleAsync(TestContext.Current.CancellationToken)).RecordId);
        var options = new DatabaseOptions { Provider = "Sqlite", ConnectionString = "Data Source=:memory:" };
        options.Retention.DeploymentDays = 0;
        Assert.Contains(options.Validate(), error => error.Contains("Database:Retention:DeploymentDays", StringComparison.Ordinal));
    }
}
