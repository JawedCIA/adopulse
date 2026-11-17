using AdoPulse.MockAdo.Simulation;
using AdoPulse.MockAdo.Wiql;

namespace AdoPulse.MockAdo.Tests.Wiql;

public sealed class WiqlEvaluatorTests
{
    private static readonly DateTimeOffset _now = new(2026, 6, 15, 10, 30, 0, TimeSpan.Zero);

    // Ids 1-5 across two projects, created on consecutive days ending yesterday morning.
    private static readonly WorkItemState[] _items =
    [
        Item(1, "Platform", "Bug", "Closed", created: _now.AddDays(-5).AddHours(-2), attachments: 2),
        Item(2, "Platform", "Task", "Active", created: _now.AddDays(-4)),
        Item(3, "Payments", "Bug", "New", created: _now.AddDays(-3), attachments: 1),
        Item(4, "Platform", "User Story", "Resolved", created: _now.AddDays(-2)),
        Item(5, "payments", "Epic", "New", created: _now.AddDays(-1).AddHours(-9)),
    ];

    private static WorkItemState Item(int id, string project, string type, string state, DateTimeOffset created, int attachments = 0)
    {
        var item = new WorkItemState(id, Guid.Empty, project, type, $"{type} {id}", [new WorkItemRevision(1, created, 0, state, null)]);
        for (var index = 0; index < attachments; index++)
        {
            item = item.Append(created.AddMinutes(index + 1), 0, null,
                new WorkItemAttachment(index + 1, Guid.Empty, "file.txt", 10, created, created));
        }
        return item;
    }

    private static int[] Run(string where, string? project = "Platform", bool timePrecision = false, string orderBy = "")
    {
        var query = WiqlParser.Parse($"SELECT [System.Id] FROM WorkItems {where} {orderBy}").Query!;
        var result = WiqlEvaluator.Run(query, _items, project, _now, timePrecision);
        Assert.Null(result.Error);
        return [.. result.Items!.Select(item => item.Id)];
    }

    private static string RunError(string where, string? project = "Platform", bool timePrecision = false)
    {
        var query = WiqlParser.Parse($"SELECT [System.Id] FROM WorkItems {where}").Query!;
        var result = WiqlEvaluator.Run(query, _items, project, _now, timePrecision);
        Assert.Null(result.Items);
        return result.Error!;
    }

    [Theory]
    [InlineData("WHERE [System.Id] = 3", new[] { 3 })]
    [InlineData("WHERE [System.Id] <> 3", new[] { 1, 2, 4, 5 })]
    [InlineData("WHERE [System.Id] > 3", new[] { 4, 5 })]
    [InlineData("WHERE [System.Id] >= 3", new[] { 3, 4, 5 })]
    [InlineData("WHERE [System.Id] < 3", new[] { 1, 2 })]
    [InlineData("WHERE [System.Id] <= 3", new[] { 1, 2, 3 })]
    [InlineData("WHERE [System.Id] IN (5, 1, 9)", new[] { 1, 5 })]
    [InlineData("WHERE [System.AttachedFileCount] >= 1", new[] { 1, 3 })]
    [InlineData("WHERE [System.AttachedFileCount] = 2", new[] { 1 })]
    [InlineData("WHERE [System.State] = 'New'", new[] { 3, 5 })]
    [InlineData("WHERE [System.State] <> 'New'", new[] { 1, 2, 4 })]
    [InlineData("WHERE [System.WorkItemType] IN ('Bug', 'Epic')", new[] { 1, 3, 5 })]
    [InlineData("WHERE [System.WorkItemType] = 'Bug' AND [System.State] = 'Closed'", new[] { 1 })]
    [InlineData("WHERE [System.TeamProject] = 'Payments'", new[] { 3, 5 })]
    [InlineData("WHERE [System.TeamProject] > 'Pb'", new[] { 1, 2, 4 })]
    [InlineData("", new[] { 1, 2, 3, 4, 5 })]
    public void Conditions_filter_with_each_operator(string where, int[] expected)
    {
        Assert.Equal(expected, Run(where));
    }

    [Fact]
    public void String_comparisons_ignore_case()
    {
        Assert.Equal([2], Run("WHERE [System.State] = 'ACTIVE'"));
        Assert.Equal([3, 5], Run("WHERE [System.TeamProject] = 'PAYMENTS'"));
    }

    [Fact]
    public void Project_macro_is_the_route_project()
    {
        Assert.Equal([1, 2, 4], Run("WHERE [System.TeamProject] = @project"));
        Assert.Equal([3, 5], Run("WHERE [System.TeamProject] = @project", project: "Payments"));
    }

    [Fact]
    public void Project_macro_needs_a_project_in_the_route()
    {
        Assert.Contains("@project", RunError("WHERE [System.TeamProject] = @project", project: null), StringComparison.Ordinal);
    }

    [Fact]
    public void Without_time_precision_dates_compare_by_utc_day()
    {
        // Item 5 was created at 01:30 the day before; item 4 at 10:30 two days before.
        Assert.Equal([5], Run("WHERE [System.CreatedDate] = '2026-06-14'"));
        Assert.Equal([4, 5], Run("WHERE [System.CreatedDate] >= '2026-06-13'"));
        Assert.Equal([1, 2, 3], Run("WHERE [System.CreatedDate] < '2026-06-13'"));
        Assert.Equal([5], Run("WHERE [System.CreatedDate] > '2026-06-13T00:00:00Z'"));
    }

    [Fact]
    public void Without_time_precision_a_time_of_day_is_rejected()
    {
        Assert.Contains("timePrecision", RunError("WHERE [System.CreatedDate] > '2026-06-13T12:00:00Z'"), StringComparison.Ordinal);
    }

    [Fact]
    public void With_time_precision_dates_compare_exactly()
    {
        Assert.Equal([5], Run("WHERE [System.CreatedDate] > '2026-06-13T12:00:00Z'", timePrecision: true));
        Assert.Equal([4, 5], Run("WHERE [System.CreatedDate] >= '2026-06-13T10:30:00Z'", timePrecision: true));
        Assert.Equal([5], Run("WHERE [System.CreatedDate] > '2026-06-13T10:30:00Z'", timePrecision: true));
        Assert.Equal([2, 3, 4, 5], Run("WHERE [System.CreatedDate] > '2026-06-11'", timePrecision: true));
    }

    [Fact]
    public void Today_is_midnight_utc_of_the_simulated_day()
    {
        Assert.Equal([5], Run("WHERE [System.CreatedDate] >= @today - 1"));
        Assert.Empty(Run("WHERE [System.CreatedDate] >= @today"));
        Assert.Equal([4, 5], Run("WHERE [System.CreatedDate] >= @today - 2"));
        Assert.Equal([5], Run("WHERE [System.CreatedDate] > @today - 2"));
        Assert.Equal([4, 5], Run("WHERE [System.CreatedDate] > @today - 2", timePrecision: true));
        Assert.Equal([1], Run("WHERE [System.ChangedDate] < @today - 4"));
    }

    [Fact]
    public void Changed_date_is_the_last_revision()
    {
        Assert.Equal([1], Run("WHERE [System.ChangedDate] > '2026-06-10T08:30:00Z' AND [System.ChangedDate] < '2026-06-10T08:33:00Z'", timePrecision: true));
    }

    [Fact]
    public void Results_come_in_id_order_without_order_by()
    {
        Assert.Equal([1, 2, 3, 4, 5], Run(""));
    }

    [Fact]
    public void Order_by_sorts_by_each_field_then_by_id()
    {
        Assert.Equal([5, 4, 3, 2, 1], Run("", orderBy: "ORDER BY [System.CreatedDate] DESC"));
        Assert.Equal([2, 1, 5, 3, 4], Run("", orderBy: "ORDER BY [System.State], [System.Id] DESC"));
        Assert.Equal([1, 3, 5, 2, 4], Run("", orderBy: "ORDER BY [System.WorkItemType] ASC"));
        Assert.Equal([3, 5, 1, 2, 4], Run("", orderBy: "ORDER BY [System.TeamProject]"));
        Assert.Equal([1, 3, 2, 4, 5], Run("", orderBy: "ORDER BY [System.AttachedFileCount] DESC"));
    }
}
