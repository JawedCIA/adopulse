using AdoPulse.MockAdo.Wiql;

namespace AdoPulse.MockAdo.Tests.Wiql;

public sealed class WiqlParserTests
{
    private static WiqlQuery Parse(string text)
    {
        var result = WiqlParser.Parse(text);
        Assert.Null(result.Error);
        return result.Query!;
    }

    [Fact]
    public void Parses_the_documented_subset()
    {
        var query = Parse("""
            SELECT [System.Id], [System.WorkItemType] FROM WorkItems
            WHERE [System.TeamProject] = @project
              AND [System.WorkItemType] IN ('Bug', 'Task')
              AND [System.State] <> 'Closed'
              AND [System.CreatedDate] >= '2026-01-01'
              AND [System.CreatedDate] < @today - 7
              AND [System.ChangedDate] > @today
              AND [System.AttachedFileCount] >= 1
              AND [System.Id] <= 500
            ORDER BY [System.ChangedDate] DESC, [System.Id] ASC
            """);

        Assert.Equal(["System.Id", "System.WorkItemType"], query.Columns.Select(field => field.ReferenceName));
        Assert.Equal(
            [WiqlOperator.Equal, WiqlOperator.In, WiqlOperator.NotEqual, WiqlOperator.GreaterThanOrEqual, WiqlOperator.LessThan,
                WiqlOperator.GreaterThan, WiqlOperator.GreaterThanOrEqual, WiqlOperator.LessThanOrEqual],
            query.Conditions.Select(condition => condition.Operator));
        Assert.Equal(WiqlValueKind.Project, query.Conditions[0].Values[0].Kind);
        Assert.Equal(["Bug", "Task"], query.Conditions[1].Values.Select(value => value.Text));
        Assert.Equal(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), query.Conditions[3].Values[0].Date);
        Assert.False(query.Conditions[3].Values[0].HasTime);
        Assert.Equal(7, query.Conditions[4].Values[0].DaysBeforeToday);
        Assert.Equal(WiqlValueKind.Today, query.Conditions[5].Values[0].Kind);
        Assert.Equal(0, query.Conditions[5].Values[0].DaysBeforeToday);
        Assert.Equal(1, query.Conditions[6].Values[0].Number);
        Assert.Equal(500, query.Conditions[7].Values[0].Number);
        Assert.Equal([("System.ChangedDate", true), ("System.Id", false)],
            query.OrderBy.Select(sort => (sort.Field.ReferenceName, sort.Descending)));
    }

    [Fact]
    public void Keywords_and_field_names_ignore_case_and_brackets_are_optional()
    {
        var query = Parse("select system.id from workitems where [SYSTEM.STATE] = 'Active' and System.WorkItemType in ('Bug') order by system.id desc");

        Assert.Equal("System.Id", Assert.Single(query.Columns).ReferenceName);
        Assert.Equal(["System.State", "System.WorkItemType"], query.Conditions.Select(condition => condition.Field.ReferenceName));
        Assert.True(Assert.Single(query.OrderBy).Descending);
    }

    [Fact]
    public void Where_and_order_by_are_optional()
    {
        var query = Parse("SELECT [System.Id] FROM WorkItems");

        Assert.Empty(query.Conditions);
        Assert.Empty(query.OrderBy);
    }

    [Fact]
    public void Strings_take_either_quote_and_a_doubled_quote_escapes_it()
    {
        var query = Parse("SELECT [System.Id] FROM WorkItems WHERE [System.State] = 'it''s' AND [System.WorkItemType] = \"say \"\"hi\"\"\"");

        Assert.Equal(["it's", "say \"hi\""], query.Conditions.Select(condition => condition.Values[0].Text));
    }

    [Theory]
    [InlineData("@today-2", 2)]
    [InlineData("@today - 30", 30)]
    [InlineData("@Today", 0)]
    public void Today_takes_an_optional_number_of_days_back(string macro, int days)
    {
        var value = Parse($"SELECT [System.Id] FROM WorkItems WHERE [System.ChangedDate] >= {macro}").Conditions[0].Values[0];

        Assert.Equal(WiqlValueKind.Today, value.Kind);
        Assert.Equal(days, value.DaysBeforeToday);
    }

    [Theory]
    [InlineData("2026-03-04T05:06:07Z", "2026-03-04T05:06:07+00:00")]
    [InlineData("2026-03-04T05:06:07.5Z", "2026-03-04T05:06:07.5+00:00")]
    [InlineData("2026-03-04 05:06", "2026-03-04T05:06:00+00:00")]
    [InlineData("2026-03-04T07:06:07+02:00", "2026-03-04T05:06:07+00:00")]
    public void Dates_with_a_time_are_iso_8601_and_without_a_zone_are_utc(string literal, string expected)
    {
        var value = Parse($"SELECT [System.Id] FROM WorkItems WHERE [System.ChangedDate] >= '{literal}'").Conditions[0].Values[0];

        Assert.Equal(DateTimeOffset.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), value.Date);
        Assert.Equal(TimeSpan.Zero, value.Date.Offset);
        Assert.True(value.HasTime);
    }

    [Theory]
    [InlineData("", "empty")]
    [InlineData("   ", "empty")]
    [InlineData("SELECT * FROM WorkItems", "'*'")]
    [InlineData("SELECT [System.Id] WorkItems", "Expected FROM")]
    [InlineData("SELECT [System.Id] FROM WorkItemLinks", "WorkItemLinks")]
    [InlineData("SELECT [System.Id] FROM Bugs", "Expected WorkItems")]
    [InlineData("SELECT [State] FROM WorkItems", "'State'")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [Microsoft.VSTS.Common.Priority] = 1", "Microsoft.VSTS.Common.Priority")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.Title] = 'x'", "can't be used in WHERE")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.State] = 'A' OR [System.State] = 'B'", "OR")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE NOT [System.State] = 'A'", "NOT")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.State] NOT IN ('A')", "NOT")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE ([System.State] = 'A')", "Parentheses")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.State] CONTAINS 'A'", "CONTAINS")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE EVER [System.State] = 'A'", "EVER")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.State] = 'A' ASOF '2026-01-01'", "ASOF")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.State] != 'A'", "'!'")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.State] == 'A'", "valid value")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.State] = Active", "'Active'")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.State] = 1", "string field")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.AttachedFileCount] > '1'", "whole number field")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.AttachedFileCount] > -1", "whole number field")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.Id] = 99999999999999999999", "too large")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.CreatedDate] > 5", "date field")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.CreatedDate] > '01-18-2025'", "ISO 8601")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.CreatedDate] > '2026-02-30'", "ISO 8601")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.CreatedDate] > 'yesterday'", "ISO 8601")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.CreatedDate] > @today + 1", "@today + N")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.CreatedDate] > @today - 99999", "out of range")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.CreatedDate] > @today - x", "whole number of days")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.CreatedDate] > @StartOfMonth", "@StartOfMonth")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.State] = @today", "@today")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.State] = @project", "@project")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @me", "@me")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @", "macro name")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.State] IN ()", "valid value")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.State] IN ('A'", "Expected ')'")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.State] IN 'A'", "Expected '('")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.State] = 'open", "no closing quote")]
    [InlineData("SELECT [System.Id FROM WorkItems", "no closing ']'")]
    [InlineData("SELECT [] FROM WorkItems", "empty")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE", "end of the query")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.State] =", "missing")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.State] = 'A' AND", "end of the query")]
    [InlineData("SELECT [System.Id] FROM WorkItems ORDER [System.Id]", "Expected BY")]
    [InlineData("SELECT [System.Id] FROM WorkItems ORDER BY [System.Id] DESC [System.State]", "end of the query")]
    [InlineData("SELECT [System.Id] FROM WorkItems; DELETE FROM WorkItems", "';'")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.State] = 'A' -- comment", "end of the query")]
    [InlineData("SELECT [System.Id], FROM WorkItems", "field name")]
    [InlineData("SELECT FROM WorkItems", "field name")]
    public void Rejects_anything_outside_the_subset_with_a_clear_message(string text, string expected)
    {
        var result = WiqlParser.Parse(text);

        Assert.Null(result.Query);
        Assert.Contains(expected, result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Errors_name_the_position_of_the_problem()
    {
        var result = WiqlParser.Parse("SELECT [System.Id] FROM WorkItems WHERE [System.State] = 'A' OR [System.State] = 'B'");

        Assert.Contains("position 62", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Rejects_queries_longer_than_32000_characters()
    {
        var padding = new string(' ', WiqlParser.MaxQueryLength);

        var result = WiqlParser.Parse($"SELECT [System.Id] FROM WorkItems{padding}");

        Assert.Null(result.Query);
        Assert.Contains("32000", result.Error!.Replace(",", "", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void Accepts_a_query_of_exactly_the_maximum_length()
    {
        var text = "SELECT [System.Id] FROM WorkItems";

        var result = WiqlParser.Parse(text + new string(' ', WiqlParser.MaxQueryLength - text.Length));

        Assert.NotNull(result.Query);
    }

    [Fact]
    public void Random_garbage_never_throws()
    {
        var random = new Random(14);
        const string alphabet = "SELECTFROMWHEREANDINORDERBY[]()'\",=<>-+@ .0123456789systemidworkitemstoday\n\t;*!";

        for (var round = 0; round < 2000; round++)
        {
            var chars = Enumerable.Range(0, random.Next(1, 120)).Select(_ => alphabet[random.Next(alphabet.Length)]).ToArray();

            var result = WiqlParser.Parse(new string(chars));

            Assert.True(result.Query is not null ^ result.Error is not null);
        }
    }
}
