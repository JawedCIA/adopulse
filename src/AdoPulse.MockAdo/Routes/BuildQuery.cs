using System.Buffers.Text;
using System.Globalization;
using System.Text;
using AdoPulse.MockAdo.Protocol;
using AdoPulse.MockAdo.Rest;
using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Routes;

/// <summary>
/// The Builds - List query: filters, order, and keyset paging. The continuation token names the last build
/// returned (its order time and id), so builds that arrive between pages never shift or repeat a page.
/// minTime and maxTime apply to the time the order uses (queue, start, or finish time), as the reference says;
/// a build without that time is left out when either is given. Choices the reference does not settle are listed
/// under Open questions in docs/MOCK-ADO.md.
/// </summary>
public sealed class BuildQuery
{
    public const int DefaultPageSize = 1000;
    private const string TokenPrefix = "build:";

    private static readonly string[] _orders =
        ["queueTimeDescending", "queueTimeAscending", "startTimeDescending", "startTimeAscending", "finishTimeDescending", "finishTimeAscending"];

    private readonly List<Func<BuildState, bool>> _filters = [];
    private Func<BuildState, DateTimeOffset?> _orderTime = build => build.QueueTime;
    private bool _ascending;
    private DateTimeOffset? _minTime;
    private DateTimeOffset? _maxTime;
    private int _pageSize = DefaultPageSize;
    private Key? _after;

    private BuildQuery()
    {
    }

    /// <summary>Reads the query string. Returns null and sets <paramref name="error"/> when a parameter is not valid.</summary>
    public static BuildQuery? Parse(IQueryCollection query, out IResult? error)
    {
        ArgumentNullException.ThrowIfNull(query);
        var result = new BuildQuery();
        error = result.ReadFilters(query) ?? result.ReadOrder(query) ?? result.ReadPaging(query);
        return error is null ? result : null;
    }

    /// <summary>One page of matching builds in order, and the token for the next page (null on the last page).</summary>
    public (IReadOnlyList<BuildState> Page, string? ContinuationToken) Run(IEnumerable<BuildState> builds)
    {
        ArgumentNullException.ThrowIfNull(builds);

        var comparer = Comparer<Key>.Create(Compare);
        var matching = builds
            .Where(build => _filters.TrueForAll(filter => filter(build)) && InTimeRange(build))
            .Select(build => (Build: build, Key: KeyOf(build)))
            .Where(item => _after is not { } after || comparer.Compare(item.Key, after) > 0)
            .OrderBy(item => item.Key, comparer)
            .Take(_pageSize + 1)
            .ToList();

        var page = matching.Take(_pageSize).ToList();
        var next = matching.Count > _pageSize ? Encode(page[^1].Key) : null;
        return ([.. page.Select(item => item.Build)], next);
    }

    private IResult? ReadFilters(IQueryCollection query)
    {
        if (Value(query, "definitions") is { } definitions)
        {
            if (IdSet(definitions) is not { } ids)
            {
                return AdoErrors.InvalidParameter($"The value '{definitions}' for definitions is not valid. Use a comma-separated list of definition ids.");
            }
            _filters.Add(build => ids.Contains(build.DefinitionId));
        }

        if (Value(query, "buildIds") is { } buildIds)
        {
            if (IdSet(buildIds) is not { } ids)
            {
                return AdoErrors.InvalidParameter($"The value '{buildIds}' for buildIds is not valid. Use a comma-separated list of build ids.");
            }
            _filters.Add(build => ids.Contains(build.Id));
        }

        if (Value(query, "statusFilter") is { } status)
        {
            if (StatusFilter(status) is not { } filter)
            {
                return AdoErrors.InvalidParameter($"The value '{status}' for statusFilter is not valid.");
            }
            _filters.Add(filter);
        }

        if (Value(query, "resultFilter") is { } result)
        {
            if (ResultFilter(result) is not { } filter)
            {
                return AdoErrors.InvalidParameter($"The value '{result}' for resultFilter is not valid.");
            }
            _filters.Add(filter);
        }

        if (Value(query, "minTime") is { } min)
        {
            if (Time(min) is not { } time)
            {
                return AdoErrors.InvalidParameter($"The value '{min}' for minTime is not a valid date and time.");
            }
            _minTime = time;
        }

        if (Value(query, "maxTime") is { } max)
        {
            if (Time(max) is not { } time)
            {
                return AdoErrors.InvalidParameter($"The value '{max}' for maxTime is not a valid date and time.");
            }
            _maxTime = time;
        }
        return null;
    }

    private IResult? ReadOrder(IQueryCollection query)
    {
        if (Value(query, "queryOrder") is not { } order)
        {
            return null;
        }

        var known = _orders.FirstOrDefault(candidate => candidate.Equals(order, StringComparison.OrdinalIgnoreCase));
        if (known is null)
        {
            return AdoErrors.InvalidParameter($"The value '{order}' for queryOrder is not valid.");
        }

        _ascending = known.EndsWith("Ascending", StringComparison.Ordinal);
        _orderTime = known.StartsWith("queue", StringComparison.Ordinal) ? build => build.QueueTime
            : known.StartsWith("start", StringComparison.Ordinal) ? build => build.StartTime
            : build => build.FinishTime;
        return null;
    }

    private IResult? ReadPaging(IQueryCollection query)
    {
        if (Value(query, "$top") is { } top
            && (!int.TryParse(top, NumberStyles.None, CultureInfo.InvariantCulture, out _pageSize) || _pageSize < 1))
        {
            return AdoErrors.InvalidPaging($"The value '{top}' for $top is not valid. Use a whole number of at least 1.");
        }
        // A page never holds more than the default page size; the rest comes through the continuation token.
        _pageSize = Math.Min(_pageSize, DefaultPageSize);

        if (Value(query, "continuationToken") is { } token)
        {
            if (Decode(token) is not { } after)
            {
                return AdoErrors.InvalidPaging("The continuation token is not valid.");
            }
            _after = after;
        }
        return null;
    }

    private bool InTimeRange(BuildState build)
    {
        if (_minTime is null && _maxTime is null)
        {
            return true;
        }
        return _orderTime(build) is { } time && (_minTime is null || time >= _minTime) && (_maxTime is null || time < _maxTime);
    }

    private Key KeyOf(BuildState build) =>
        _orderTime(build) is { } time ? new Key(true, time.UtcTicks, build.Id) : new Key(false, 0, build.Id);

    /// <summary>Builds with the order's time come first, by time then id; builds without it come last, by id.</summary>
    private int Compare(Key left, Key right)
    {
        if (left.HasTime != right.HasTime)
        {
            return left.HasTime ? -1 : 1;
        }
        var byTime = left.Ticks.CompareTo(right.Ticks);
        var natural = byTime != 0 ? byTime : left.Id.CompareTo(right.Id);
        return _ascending ? natural : -natural;
    }

    private static Func<BuildState, bool>? StatusFilter(string value) => value.ToUpperInvariant() switch
    {
        "NOTSTARTED" => build => build.Status == BuildStatus.NotStarted,
        "INPROGRESS" => build => build.Status == BuildStatus.InProgress,
        "COMPLETED" => build => build.Status == BuildStatus.Completed,
        "ALL" => _ => true,
        // Valid values the simulation never produces.
        "NONE" or "CANCELLING" or "POSTPONED" => _ => false,
        _ => null,
    };

    private static Func<BuildState, bool>? ResultFilter(string value) => value.ToUpperInvariant() switch
    {
        "SUCCEEDED" or "PARTIALLYSUCCEEDED" or "FAILED" or "CANCELED" =>
            build => string.Equals(BuildMapper.ResultName(build), value, StringComparison.OrdinalIgnoreCase),
        "NONE" => _ => false,
        _ => null,
    };

    internal static HashSet<int>? IdSet(string value)
    {
        var ids = new HashSet<int>();
        foreach (var part in value.Split(','))
        {
            if (!int.TryParse(part.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            {
                return null;
            }
            ids.Add(id);
        }
        return ids;
    }

    private static DateTimeOffset? Time(string value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time) ? time : null;

    private static string? Value(IQueryCollection query, string name) =>
        query.TryGetValue(name, out var values) && values.Count > 0 ? values[0] : null;

    private static string Encode(Key key) => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(string.Create(
        CultureInfo.InvariantCulture, $"{TokenPrefix}{(key.HasTime ? 1 : 0)}:{key.Ticks}:{key.Id}")));

    private static Key? Decode(string token)
    {
        if (token.Length == 0 || !Base64Url.IsValid(token))
        {
            return null;
        }
        var text = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(token));
        if (!text.StartsWith(TokenPrefix, StringComparison.Ordinal))
        {
            return null;
        }
        var parts = text[TokenPrefix.Length..].Split(':');
        return parts.Length == 3
            && parts[0] is "0" or "1"
            && long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
            && int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? new Key(parts[0] == "1", ticks, id)
            : null;
    }

    private readonly record struct Key(bool HasTime, long Ticks, int Id);
}
