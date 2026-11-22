using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Data.Tests;

/// <summary>F-060: the pipelines marked as deployments, and the version of each connection's set.</summary>
public sealed class DeploymentStorageTests
{
    private static readonly Guid _profile = Guid.Parse("4f7d2c1a-0000-0000-0000-000000000060");
    private static readonly DateTimeOffset _now = new(2026, 11, 22, 9, 0, 0, TimeSpan.Zero);

    private static DeploymentPipeline Pipeline(int id, string collection = "DefaultCollection") => new()
    {
        ProfileId = _profile,
        Collection = collection,
        Project = "Platform",
        DefinitionId = id,
        DefinitionName = $"Deploy {id}",
    };

    [Fact]
    public async Task Marked_pipelines_and_the_set_version_round_trip()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        var version = Guid.NewGuid();
        await using (var write = database.NewContext())
        {
            write.DeploymentPipelines.Add(Pipeline(7));
            write.DeploymentPipelineSets.Add(new DeploymentPipelineSet { ProfileId = _profile, Version = version, UpdatedAt = _now, UpdatedBy = "alice" });
            await write.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = database.NewContext();
        var pipeline = await read.DeploymentPipelines.SingleAsync(TestContext.Current.CancellationToken);
        var set = await read.DeploymentPipelineSets.SingleAsync(TestContext.Current.CancellationToken);

        Assert.Equal(("Platform", 7, "Deploy 7"), (pipeline.Project, pipeline.DefinitionId, pipeline.DefinitionName));
        Assert.Equal((version, _now, "alice"), (set.Version, set.UpdatedAt, set.UpdatedBy));
    }

    [Fact]
    public async Task A_pipeline_is_marked_once_per_collection()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using var context = database.NewContext();
        context.DeploymentPipelines.AddRange(Pipeline(7), Pipeline(7));

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(TestContext.Current.CancellationToken));

        await using var other = database.NewContext();
        other.DeploymentPipelines.AddRange(Pipeline(7), Pipeline(8), Pipeline(7, "Second"));
        await other.SaveChangesAsync(TestContext.Current.CancellationToken);
    }
}
