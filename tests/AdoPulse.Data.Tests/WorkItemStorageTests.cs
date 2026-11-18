using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Data.Tests;

/// <summary>F-040: work item rows, state categories, scan positions, and counts.</summary>
public sealed class WorkItemStorageTests
{
    private static readonly Guid _profile = Guid.Parse("4f7d2c1a-0000-0000-0000-000000000040");
    private static readonly DateTimeOffset _now = new(2026, 11, 18, 9, 0, 0, TimeSpan.Zero);

    private static WorkItemRecord Item(int id, string collection = "DefaultCollection") => new()
    {
        ProfileId = _profile,
        Collection = collection,
        ItemId = id,
        Project = "Platform",
        Type = "Product Backlog Item",
        State = "Ready for QA",
        ChangedDate = _now,
        SeenInPass = Guid.Empty,
    };

    private static WorkItemStateCategory Category(string state = "Ready for QA") => new()
    {
        ProfileId = _profile,
        Collection = "DefaultCollection",
        Project = "Platform",
        Type = "Change Request",
        State = state,
        Category = "InProgress",
    };

    [Fact]
    public async Task Rows_categories_scans_and_counts_round_trip()
    {
        var pass = Guid.NewGuid();
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using (var write = database.NewContext())
        {
            var item = Item(7);
            item.SeenInPass = pass;
            write.WorkItemRecords.Add(item);
            write.WorkItemStateCategories.Add(Category());
            write.WorkItemScans.Add(new WorkItemScan
            {
                ProfileId = _profile,
                Collection = "DefaultCollection",
                Project = "Platform",
                PassId = pass,
                PassStartedAt = _now,
                PassPosition = 7,
                PassScanned = 1,
                FirstPassCompleted = false,
                LastPassCompletedAt = null,
                ChangedSince = _now.AddMinutes(-1),
            });
            write.WorkItemCounts.Add(new WorkItemCount
            {
                ProfileId = _profile,
                Collection = "DefaultCollection",
                Project = "Platform",
                Type = "Product Backlog Item",
                State = "Ready for QA",
                Count = 12,
                ComputedAt = _now,
            });
            await write.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = database.NewContext();
        var stored = await read.WorkItemRecords.SingleAsync(TestContext.Current.CancellationToken);
        var scan = await read.WorkItemScans.SingleAsync(TestContext.Current.CancellationToken);
        var count = await read.WorkItemCounts.SingleAsync(TestContext.Current.CancellationToken);

        Assert.Equal((7, "Product Backlog Item", "Ready for QA", _now, pass), (stored.ItemId, stored.Type, stored.State, stored.ChangedDate, stored.SeenInPass));
        Assert.Equal("InProgress", (await read.WorkItemStateCategories.SingleAsync(TestContext.Current.CancellationToken)).Category);
        Assert.Equal((pass, 7, 1, false, (DateTimeOffset?)null, (DateTimeOffset?)_now.AddMinutes(-1)),
            (scan.PassId, scan.PassPosition, scan.PassScanned, scan.FirstPassCompleted, scan.LastPassCompletedAt, scan.ChangedSince));
        Assert.Equal(12, count.Count);
    }

    [Fact]
    public async Task A_work_item_is_stored_once_per_collection_whatever_its_project()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using var context = database.NewContext();
        var moved = Item(7);
        moved.Project = "Payments";
        context.WorkItemRecords.AddRange(Item(7), moved);

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task The_same_work_item_id_may_appear_in_another_collection()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using var context = database.NewContext();
        context.WorkItemRecords.AddRange(Item(7), Item(7, collection: "Second"));

        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, await context.WorkItemRecords.CountAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_state_has_one_category_per_project_and_type()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using var context = database.NewContext();
        context.WorkItemStateCategories.AddRange(Category(), Category());

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(TestContext.Current.CancellationToken));
    }
}
