using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Data.Tests;

public sealed class CollectorRunStorageTests
{
    [Fact]
    public async Task A_run_is_stored_without_an_outcome_while_running_and_with_one_when_finished()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        var started = new DateTimeOffset(2026, 11, 16, 9, 0, 0, TimeSpan.Zero);
        var run = Snapshots.Run(started, finishedAt: null);
        await using (var write = database.NewContext())
        {
            write.CollectorRuns.Add(run);
            await write.SaveChangesAsync(TestContext.Current.CancellationToken);
            Assert.Null((await write.CollectorRuns.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).Outcome);

            run.FinishedAt = started.AddSeconds(2);
            run.Outcome = CollectorRun.Skipped;
            run.Error = "Agents and pools are not permitted for this account.";
            await write.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = database.NewContext();
        var stored = await read.CollectorRuns.SingleAsync(TestContext.Current.CancellationToken);

        Assert.Equal("skipped", stored.Outcome);
        Assert.Equal(started.AddSeconds(2), stored.FinishedAt);
        Assert.Equal("Agents and pools are not permitted for this account.", stored.Error);
    }

    [Fact]
    public void The_outcomes_are_the_documented_words()
    {
        Assert.Equal(["succeeded", "failed", "stopped", "skipped"],
            new[] { CollectorRun.Succeeded, CollectorRun.Failed, CollectorRun.Stopped, CollectorRun.Skipped });
    }
}
