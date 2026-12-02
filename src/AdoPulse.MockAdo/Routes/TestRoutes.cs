using System.Globalization;
using System.Text;
using AdoPulse.MockAdo.Protocol;
using AdoPulse.MockAdo.Rest;
using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Routes;

/// <summary>
/// Test runs (F-042). One route serves both Learn pages: with <c>minLastUpdatedDate</c> and
/// <c>maxLastUpdatedDate</c> it is Runs - Query (both mandatory, at most 7 days apart, <c>$top</c> at most 100,
/// paged by continuation token); with neither it is Runs - List (<c>$top</c>, <c>$skip</c>). Runs come from
/// <see cref="TestRunCatalog"/>, ordered by last update then id.
/// </summary>
public static class TestRoutes
{
    public const int MaxTop = 100;
    public static readonly TimeSpan MaxWindow = TimeSpan.FromDays(7);

    public static RouteGroupBuilder MapTestRoutes(this RouteGroupBuilder projectApis)
    {
        ArgumentNullException.ThrowIfNull(projectApis);
        projectApis.MapGet("/test/runs", (string collection, HttpContext context, SimulationEngine engine) => Runs(context, collection, engine));
        return projectApis;
    }

    private static IResult Runs(HttpContext context, string collection, SimulationEngine engine)
    {
        var query = context.Request.Query;
        var state = engine.Current;
        var target = state.Collections.First(candidate => string.Equals(candidate.Name, collection, StringComparison.OrdinalIgnoreCase));
        var project = (ProjectState)context.Items[ProjectFilter.ItemKey]!;
        var request = context.Request;
        var scope = new BuildScope($"{request.Scheme}://{request.Host}{request.PathBase}", collection, target, project, state.Pools);

        if (!TryInt(query, "$top", 1, int.MaxValue, out var top) || !TryInt(query, "$skip", 0, int.MaxValue, out var skip))
        {
            return AdoErrors.InvalidParameter("$top and $skip must be whole numbers ($top at least 1).");
        }
        var runs = target.CompletedBuilds.Values
            .Where(build => build.ProjectId == project.Id)
            .Select(build => TestRunCatalog.For(target, build))
            .OfType<TestRunResult>();

        string? minText = query["minLastUpdatedDate"], maxText = query["maxLastUpdatedDate"];
        if (minText is null && maxText is null)
        {
            // Runs - List.
            var listed = runs.OrderByDescending(run => run.Id).Skip(skip ?? 0).Take(top ?? MaxTop).Select(run => Map(run, scope)).ToList();
            return Results.Json(new ListEnvelope<TestRun>(listed.Count, listed));
        }

        // Runs - Query.
        if (!TryDate(minText, out var min) || !TryDate(maxText, out var max))
        {
            return AdoErrors.InvalidParameter("minLastUpdatedDate and maxLastUpdatedDate are both mandatory and must be dates.");
        }
        if (max < min || max - min > MaxWindow)
        {
            return AdoErrors.InvalidParameter("The difference between minLastUpdatedDate and maxLastUpdatedDate can be at most 7 days.");
        }
        if (top is > MaxTop)
        {
            return AdoErrors.InvalidParameter($"$top can be at most {MaxTop}.");
        }
        var matching = runs
            .Where(run => run.Build.FinishTime >= min && run.Build.FinishTime <= max)
            .Where(run => query["isAutomated"].ToString() is not "false")
            .OrderBy(run => run.Build.FinishTime).ThenBy(run => run.Id)
            .AsEnumerable();
        if (query["continuationToken"].ToString() is { Length: > 0 } token)
        {
            if (Decode(token) is not { } after)
            {
                return AdoErrors.InvalidPaging("The continuation token is not valid.");
            }
            matching = matching.Where(run => run.Build.FinishTime > after.Finish || (run.Build.FinishTime == after.Finish && run.Id > after.Id));
        }
        var page = matching.Take((top ?? MaxTop) + 1).ToList();
        if (page.Count > (top ?? MaxTop))
        {
            page.RemoveAt(page.Count - 1);
            var last = page[^1];
            context.Response.Headers[ListResult.ContinuationHeader] = Encode(last.Build.FinishTime!.Value, last.Id);
        }
        var mapped = page.Select(run => Map(run, scope)).ToList();
        return Results.Json(new ListEnvelope<TestRun>(mapped.Count, mapped));
    }

    private static TestRun Map(TestRunResult run, BuildScope scope)
    {
        var build = run.Build;
        var finish = build.FinishTime!.Value;
        var started = build.StartTime ?? finish;
        var id = run.Id.ToString(CultureInfo.InvariantCulture);
        return new TestRun(
            run.Id,
            $"{build.DefinitionName} {build.BuildNumber}",
            $"{scope.ProjectApis}/test/Runs/{id}",
            $"{scope.BaseUrl}/{Uri.EscapeDataString(scope.CollectionName)}/{Uri.EscapeDataString(scope.Project.Name)}/_TestManagement/Runs?runId={id}",
            new ShallowReference(id, build.BuildNumber, $"{scope.ProjectApis}/build/builds/{id}"),
            new ShallowReference(scope.Project.Id.ToString(), scope.Project.Name, $"{scope.BaseUrl}/{Uri.EscapeDataString(scope.CollectionName)}/_apis/projects/{scope.Project.Id}"),
            new PipelineReference(build.DefinitionId),
            IsAutomated: true,
            State: "Completed",
            run.Total, run.Passed, run.Failed, IncompleteTests: 0, NotApplicableTests: 0,
            CreatedDate: started, StartedDate: started, CompletedDate: finish, LastUpdatedDate: finish, Revision: 1);
    }

    private static bool TryInt(IQueryCollection query, string name, int minimum, int maximum, out int? value)
    {
        value = null;
        if (query[name].ToString() is not { Length: > 0 } text)
        {
            return true;
        }
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) && parsed >= minimum && parsed <= maximum)
        {
            value = parsed;
            return true;
        }
        return false;
    }

    private static bool TryDate(string? text, out DateTimeOffset value) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out value);

    private static string Encode(DateTimeOffset finish, int id) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{finish.UtcTicks}:{id}")));

    private static (DateTimeOffset Finish, int Id)? Decode(string token)
    {
        try
        {
            var parts = Encoding.UTF8.GetString(Convert.FromBase64String(token)).Split(':');
            return parts.Length == 2
                && long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
                && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                && ticks <= DateTimeOffset.MaxValue.UtcTicks
                ? (new DateTimeOffset(ticks, TimeSpan.Zero), id)
                : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
