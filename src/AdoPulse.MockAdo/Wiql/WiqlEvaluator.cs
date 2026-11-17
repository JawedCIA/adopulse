using System.Globalization;
using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Wiql;

/// <summary>
/// Runs a parsed query over a collection's work items. Choices the docs leave open (docs/MOCK-ADO.md):
/// string comparisons ignore case; <c>@today</c> is midnight UTC of the simulated day; without
/// <c>timePrecision</c>, dates compare by UTC day and a literal with a time of day is rejected; results
/// without ORDER BY come in id order, and ties in ORDER BY are broken by id.
/// </summary>
public static class WiqlEvaluator
{
    /// <param name="project">The project in the request route, or null for a collection-level request.</param>
    public static WiqlRunResult Run(
        WiqlQuery query, IEnumerable<WorkItemState> items, string? project, DateTimeOffset now, bool timePrecision)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(items);

        if (Validate(query, project, timePrecision) is { } error)
        {
            return new WiqlRunResult(null, error);
        }

        var today = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
        var matches = items
            .Where(item => query.Conditions.All(condition => Matches(item, condition, project, today, timePrecision)))
            .ToList();
        matches.Sort((left, right) => Compare(left, right, query.OrderBy));
        return new WiqlRunResult(matches, null);
    }

    private static string? Validate(WiqlQuery query, string? project, bool timePrecision)
    {
        var values = query.Conditions.SelectMany(condition => condition.Values).ToList();
        if (project is null && values.Any(value => value.Kind == WiqlValueKind.Project))
        {
            return "@project needs a project: post the query to {collection}/{project}/_apis/wit/wiql.";
        }
        if (!timePrecision && values.FirstOrDefault(value => value.Kind == WiqlValueKind.Date && value.Date.TimeOfDay != TimeSpan.Zero) is { } timed)
        {
            return string.Create(CultureInfo.InvariantCulture,
                $"The date {timed.Date.UtcDateTime:yyyy'-'MM'-'dd'T'HH':'mm':'ss'Z'} has a time of day. Dates compare by day unless timePrecision=true is passed.");
        }
        return null;
    }

    private static bool Matches(WorkItemState item, WiqlCondition condition, string? project, DateTimeOffset today, bool timePrecision)
    {
        var actual = WorkItemValues.Get(item, condition.Field);
        return condition.Operator == WiqlOperator.In
            ? condition.Values.Any(value => CompareTo(actual, value, project, today, timePrecision) == 0)
            : Holds(condition.Operator, CompareTo(actual, condition.Values[0], project, today, timePrecision));
    }

    private static bool Holds(WiqlOperator op, int comparison) => op switch
    {
        WiqlOperator.Equal => comparison == 0,
        WiqlOperator.NotEqual => comparison != 0,
        WiqlOperator.GreaterThan => comparison > 0,
        WiqlOperator.GreaterThanOrEqual => comparison >= 0,
        WiqlOperator.LessThan => comparison < 0,
        WiqlOperator.LessThanOrEqual => comparison <= 0,
        _ => throw new ArgumentOutOfRangeException(nameof(op), op, "IN is handled by the caller."),
    };

    /// <summary>Compares the field value with the condition value: negative, zero, or positive.</summary>
    private static int CompareTo(object actual, WiqlValue value, string? project, DateTimeOffset today, bool timePrecision) =>
        (actual, value.Kind) switch
        {
            (string text, WiqlValueKind.Text) => string.Compare(text, value.Text, StringComparison.OrdinalIgnoreCase),
            (string text, WiqlValueKind.Project) => string.Compare(text, project, StringComparison.OrdinalIgnoreCase),
            (int number, WiqlValueKind.Number) => ((long)number).CompareTo(value.Number),
            (DateTimeOffset date, WiqlValueKind.Date) => CompareDates(date, value.Date, timePrecision),
            (DateTimeOffset date, WiqlValueKind.Today) => CompareDates(date, today.AddDays(-value.DaysBeforeToday), timePrecision),
            _ => throw new InvalidOperationException($"The parser let a {value.Kind} value through for a {actual.GetType().Name} field."),
        };

    private static int CompareDates(DateTimeOffset actual, DateTimeOffset expected, bool timePrecision) =>
        timePrecision
            ? actual.UtcDateTime.CompareTo(expected.UtcDateTime)
            : actual.UtcDateTime.Date.CompareTo(expected.UtcDateTime.Date);

    private static int Compare(WorkItemState left, WorkItemState right, IReadOnlyList<WiqlSort> orderBy)
    {
        foreach (var sort in orderBy)
        {
            var comparison = CompareValues(WorkItemValues.Get(left, sort.Field), WorkItemValues.Get(right, sort.Field));
            if (comparison != 0)
            {
                return sort.Descending ? -comparison : comparison;
            }
        }
        return left.Id.CompareTo(right.Id);
    }

    private static int CompareValues(object left, object right) => (left, right) switch
    {
        (string a, string b) => string.Compare(a, b, StringComparison.OrdinalIgnoreCase),
        (int a, int b) => a.CompareTo(b),
        (DateTimeOffset a, DateTimeOffset b) => a.CompareTo(b),
        _ => throw new InvalidOperationException("Sort values of one field have one type."),
    };
}
