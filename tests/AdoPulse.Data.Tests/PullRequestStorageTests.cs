using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Data.Tests;

/// <summary>F-043: pull requests, the pull requests scan, and their retention.</summary>
public sealed class PullRequestStorageTests
{
    private static readonly Guid _profile = Guid.Parse("4f7d2c1a-0000-0000-0000-000000000043");
    private static readonly DateTimeOffset _now = new(2026, 11, 19, 9, 0, 0, TimeSpan.Zero);

    private static PullRequestRecord PullRequest(int id, string status = "active", DateTimeOffset? closed = null, string collection = "DefaultCollection") => new()
    {
        ProfileId = _profile,
        Collection = collection,
        PullRequestId = id,
        Project = "Platform",
        Repository = "Platform-api",
        TargetBranch = "refs/heads/main",
        Status = status,
        Title = "Add retry to orders sync",
        IsDraft = false,
        MergeStatus = "succeeded",
        CreatedDate = _now.AddDays(-3),
        ClosedDate = closed,
        Approvals = 1,
        Rejections = 0,
        WaitingForAuthor = 1,
        RequiredWithoutVote = 0,
        SeenAt = _now,
    };

    [Fact]
    public async Task Pull_requests_and_scans_round_trip()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using (var write = database.NewContext())
        {
            write.PullRequestRecords.Add(PullRequest(7));
            write.PullRequestScans.Add(new PullRequestScan
            {
                ProfileId = _profile,
                Collection = "DefaultCollection",
                Project = "Platform",
                ClosedReadThrough = _now.AddDays(-30),
                ReadAt = _now,
            });
            await write.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = database.NewContext();
        var stored = await read.PullRequestRecords.SingleAsync(TestContext.Current.CancellationToken);
        var scan = await read.PullRequestScans.SingleAsync(TestContext.Current.CancellationToken);

        Assert.Equal((7, "Platform-api", "active", "Add retry to orders sync", 1, 1, (DateTimeOffset?)null),
            (stored.PullRequestId, stored.Repository, stored.Status, stored.Title, stored.Approvals, stored.WaitingForAuthor, stored.ClosedDate));
        Assert.Equal((_now.AddDays(-30), (DateTimeOffset?)_now), (scan.ClosedReadThrough, scan.ReadAt));
    }

    [Fact]
    public async Task A_pull_request_is_stored_once_per_collection()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using var context = database.NewContext();
        context.PullRequestRecords.AddRange(PullRequest(7), PullRequest(7));

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(TestContext.Current.CancellationToken));

        await using var other = database.NewContext();
        other.PullRequestRecords.AddRange(PullRequest(7), PullRequest(7, collection: "Second"));
        await other.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Retention_removes_closed_pull_requests_older_than_their_window_and_keeps_open_ones()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using (var seed = database.NewContext())
        {
            seed.PullRequestRecords.AddRange(
                PullRequest(1, "completed", _now.AddDays(-25)), PullRequest(2, "abandoned", _now.AddDays(-15)), PullRequest(3));
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        await using var context = database.NewContext();
        var service = new RetentionService(context, new FakeClock(_now), Options.Create(new DatabaseOptions
        {
            Provider = "Sqlite",
            ConnectionString = "Data Source=:memory:",
            Retention = { PullRequestDays = 20 },
        }));

        var result = await service.PurgeAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, result.PullRequestsDeleted);
        Assert.Equal([2, 3], await context.PullRequestRecords.OrderBy(pr => pr.PullRequestId).Select(pr => pr.PullRequestId).ToListAsync(TestContext.Current.CancellationToken));
        Assert.Equal(90, new RetentionOptions().PullRequestDays);
        var options = new DatabaseOptions { Provider = "Sqlite", ConnectionString = "Data Source=:memory:" };
        options.Retention.PullRequestDays = 0;
        Assert.Contains(options.Validate(), error => error.Contains("Database:Retention:PullRequestDays", StringComparison.Ordinal));
    }
}
