using System.Globalization;
using System.Text.Json;
using AdoPulse.MockAdo.Protocol;
using AdoPulse.MockAdo.Rest;
using AdoPulse.MockAdo.Simulation;
using AdoPulse.MockAdo.Wiql;

namespace AdoPulse.MockAdo.Routes;

/// <summary>Work items, WIQL, and work item updates (wit area, api-version 7.0, F-014).</summary>
public static class WorkItemRoutes
{
    /// <summary>Work Items - List: "Maximum 200 ids allowed".</summary>
    public const int MaxIds = 200;

    /// <summary>Microsoft Learn, work tracking limits: "Query results: 20,000 items".</summary>
    public const int MaxQueryResults = 20_000;

    // A 32,000-character query, even with every character escaped in JSON, fits well within this.
    private const int MaxBodyBytes = 256 * 1024;

    private static readonly string[] _expandValues = ["none", "relations", "fields", "links", "all"];
    private static readonly string[] _errorPolicies = ["fail", "omit"];
    private static readonly string[] _dateFormats =
        ["yyyy'-'MM'-'dd", "yyyy'-'MM'-'dd'T'HH':'mm':'ssK", "yyyy'-'MM'-'dd'T'HH':'mm':'ss.FFFFFFFK"];

    public static RouteGroupBuilder MapWorkItemRoutes(this RouteGroupBuilder collectionApis)
    {
        ArgumentNullException.ThrowIfNull(collectionApis);

        collectionApis.MapPost("/wit/wiql", (string collection, HttpContext context, SimulationEngine engine) =>
            QueryAsync(context, collection, project: null, engine));

        collectionApis.MapGet("/wit/workitems", (string collection, HttpContext context, SimulationEngine engine) =>
            ListWorkItems(context, collection, engine));

        collectionApis.MapGet("/wit/workItems/{id}/updates", (string collection, string id, HttpContext context, SimulationEngine engine) =>
            ListUpdates(context, collection, id, engine));

        // F-045: Attachments - Get, the content of an attachment (Learn: application/octet-stream).
        collectionApis.MapGet("/wit/attachments/{id}", (string collection, string id, SimulationEngine engine) =>
        {
            var attachment = Guid.TryParse(id, out var fileId)
                ? Collection(engine.Current, collection).WorkItems.Items.SelectMany(item => item.Attachments).FirstOrDefault(candidate => candidate.FileId == fileId)
                : null;
            return attachment is null
                ? AdoErrors.AttachmentNotFound(id)
                : Results.Bytes(AttachmentContent.For(attachment), "application/octet-stream");
        });

        return collectionApis;
    }

    public static RouteGroupBuilder MapWorkItemProjectRoutes(this RouteGroupBuilder projectApis)
    {
        ArgumentNullException.ThrowIfNull(projectApis);

        projectApis.MapPost("/wit/wiql", (string collection, HttpContext context, SimulationEngine engine) =>
            QueryAsync(context, collection, (ProjectState)context.Items[ProjectFilter.ItemKey]!, engine));

        // F-040: the project's work item types and each type's states with their categories.
        projectApis.MapGet("/wit/workitemtypes", (string collection, HttpContext context, SimulationEngine engine) =>
        {
            var (process, project, baseUrl) = ProcessOf(context, collection, engine);
            var types = process.Select(type => TypeInfo(type, baseUrl, collection, project)).ToList();
            return Results.Json(new ListEnvelope<WorkItemTypeInfo>(types.Count, types));
        });

        projectApis.MapGet("/wit/workitemtypes/{type}/states", (string collection, string type, HttpContext context, SimulationEngine engine) =>
        {
            var (process, _, _) = ProcessOf(context, collection, engine);
            if (WorkItemProcess.Lookup(process, type) is not { } found)
            {
                return AdoErrors.WorkItemTypeNotFound(type);
            }
            var states = StatesOf(found);
            return Results.Json(new ListEnvelope<WorkItemStateColor>(states.Count, states));
        });

        return projectApis;
    }

    private static async Task<IResult> QueryAsync(HttpContext context, string collection, ProjectState? project, SimulationEngine engine)
    {
        var request = context.Request;
        int? top = null;
        if (Query(request, "$top") is { } topText)
        {
            if (!int.TryParse(topText, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed < 1)
            {
                return AdoErrors.InvalidParameter($"The value '{topText}' for $top is not valid. Use a whole number of at least 1.");
            }
            top = parsed;
        }
        if (!TryFlag(request, "timePrecision", out var timePrecision))
        {
            return AdoErrors.InvalidParameter($"The value '{Query(request, "timePrecision")}' for timePrecision is not valid. Use true or false.");
        }

        var (text, bodyError) = await ReadQueryAsync(request, context.RequestAborted);
        if (bodyError is not null)
        {
            return AdoErrors.InvalidParameter(bodyError);
        }
        var parsedQuery = WiqlParser.Parse(text);
        if (parsedQuery.Query is not { } query)
        {
            return AdoErrors.WiqlNotSupported(parsedQuery.Error!);
        }

        // One snapshot for the whole request, so @today, asOf, and the results agree.
        var state = engine.Current;
        var run = WiqlEvaluator.Run(query, Collection(state, collection).WorkItems.Items, project?.Name, state.Now, timePrecision);
        if (run.Items is not { } matches)
        {
            return AdoErrors.WiqlNotSupported(run.Error!);
        }

        var returned = top is { } limit && limit < matches.Count ? matches.Take(limit).ToList() : matches;
        if (returned.Count > MaxQueryResults)
        {
            return AdoErrors.WiqlTooManyResults(returned.Count);
        }

        var apis = ApisUrl(request, collection);
        return Results.Json(new WorkItemQueryResult(
            "flat",
            "workItem",
            state.Now,
            [.. query.Columns.Select(field => WorkItemMapper.Field(apis, field))],
            [.. query.OrderBy.Select(sort => new WorkItemQuerySortColumn(WorkItemMapper.Field(apis, sort.Field), sort.Descending))],
            [.. returned.Select(item => new WorkItemReference(item.Id, WorkItemMapper.WorkItemUrl(apis, item.Id)))]));
    }

    private static IResult ListWorkItems(HttpContext context, string collection, SimulationEngine engine)
    {
        var request = context.Request;
        var idsText = Query(request, "ids");
        if (string.IsNullOrWhiteSpace(idsText))
        {
            return AdoErrors.InvalidParameter("The ids parameter is required: a comma-separated list of up to 200 work item ids.");
        }
        var idTexts = idsText.Split(',', StringSplitOptions.TrimEntries);
        if (idTexts.Length > MaxIds)
        {
            return AdoErrors.TooManyWorkItemIds(idTexts.Length);
        }
        var ids = new List<int>(idTexts.Length);
        foreach (var idText in idTexts)
        {
            if (!int.TryParse(idText, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            {
                return AdoErrors.InvalidParameter($"The value '{idText}' in ids is not a valid work item id.");
            }
            ids.Add(id);
        }

        var expand = Query(request, "$expand") ?? "none";
        if (!_expandValues.Contains(expand, StringComparer.OrdinalIgnoreCase))
        {
            return AdoErrors.InvalidParameter($"The value '{expand}' for $expand is not valid. Use none, relations, fields, links, or all.");
        }
        var errorPolicy = Query(request, "errorPolicy") ?? "fail";
        if (!_errorPolicies.Contains(errorPolicy, StringComparer.OrdinalIgnoreCase))
        {
            return AdoErrors.InvalidParameter($"The value '{errorPolicy}' for errorPolicy is not valid. Use fail or omit.");
        }
        DateTimeOffset? asOf = null;
        if (Query(request, "asOf") is { } asOfText)
        {
            if (!DateTimeOffset.TryParseExact(asOfText, _dateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
            {
                return AdoErrors.InvalidParameter($"The value '{asOfText}' for asOf is not valid. Use an ISO 8601 UTC date and time.");
            }
            asOf = parsed;
        }

        var all = expand.Equals("fields", StringComparison.OrdinalIgnoreCase) || expand.Equals("all", StringComparison.OrdinalIgnoreCase);
        var fields = all ? WorkItemFields.All : WorkItemMapper.DefaultFields;
        if (Query(request, "fields") is { } fieldsText)
        {
            var requested = new List<WorkItemField>();
            foreach (var name in fieldsText.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                if (WorkItemFields.Find(name) is not { } field)
                {
                    return AdoErrors.InvalidParameter($"The field '{name}' in fields is not supported. Use: {string.Join(", ", WorkItemFields.All.Select(known => known.ReferenceName))}.");
                }
                requested.Add(field);
            }
            fields = [.. requested.Distinct()];
        }

        var relations = expand.Equals("relations", StringComparison.OrdinalIgnoreCase) || expand.Equals("all", StringComparison.OrdinalIgnoreCase);
        var links = expand.Equals("links", StringComparison.OrdinalIgnoreCase) || expand.Equals("all", StringComparison.OrdinalIgnoreCase);
        var omit = errorPolicy.Equals("omit", StringComparison.OrdinalIgnoreCase);

        var store = Collection(engine.Current, collection).WorkItems;
        var apis = ApisUrl(request, collection);
        var items = new List<WorkItem>(ids.Count);
        foreach (var id in ids)
        {
            var item = store.Find(id);
            if (item is not null && asOf is { } when)
            {
                item = item.AsOf(when);
            }
            if (item is null)
            {
                if (omit)
                {
                    continue;
                }
                return AdoErrors.WorkItemNotFound(id.ToString(CultureInfo.InvariantCulture));
            }
            items.Add(WorkItemMapper.WorkItem(apis, item, fields, relations, links, store.Users));
        }
        return Results.Json(new ListEnvelope<WorkItem>(items.Count, items));
    }

    private static IResult ListUpdates(HttpContext context, string collection, string idText, SimulationEngine engine)
    {
        var request = context.Request;
        if (!TryCount(request, "$top", minimum: 1, out var top) || !TryCount(request, "$skip", minimum: 0, out var skip))
        {
            return AdoErrors.InvalidParameter("$top must be a whole number of at least 1 and $skip a whole number of 0 or more.");
        }

        var store = Collection(engine.Current, collection).WorkItems;
        if (!int.TryParse(idText, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || store.Find(id) is not { } item)
        {
            return AdoErrors.WorkItemNotFound(idText);
        }

        var updates = WorkItemMapper.Updates(ApisUrl(request, collection), item, store.Users)
            .Skip(skip ?? 0)
            .Take(top ?? int.MaxValue)
            .ToList();
        return Results.Json(new ListEnvelope<WorkItemUpdate>(updates.Count, updates));
    }

    private static async Task<(string? Query, string? Error)> ReadQueryAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        const string Usage = "Send a JSON body like {\"query\": \"SELECT [System.Id] FROM WorkItems WHERE ...\"}.";
        using var body = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await request.Body.ReadAsync(buffer, cancellationToken)) > 0)
        {
            body.Write(buffer, 0, read);
            if (body.Length > MaxBodyBytes)
            {
                return (null, "The request body is too large.");
            }
        }

        try
        {
            using var document = JsonDocument.Parse(body.ToArray());
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return (null, $"The request body must be a JSON object. {Usage}");
            }
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.Name.Equals("query", StringComparison.OrdinalIgnoreCase))
                {
                    return property.Value.ValueKind == JsonValueKind.String
                        ? (property.Value.GetString(), null)
                        : (null, $"The query property must be a string. {Usage}");
                }
            }
            return (null, $"The request body has no query property. {Usage}");
        }
        catch (JsonException)
        {
            return (null, $"The request body is not valid JSON. {Usage}");
        }
    }

    private static CollectionState Collection(SimulationState state, string name) =>
        state.Collections.First(candidate => string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));

    private static (IReadOnlyList<WorkItemType> Process, ProjectState Project, string BaseUrl) ProcessOf(
        HttpContext context, string collection, SimulationEngine engine)
    {
        var project = (ProjectState)context.Items[ProjectFilter.ItemKey]!;
        var settings = Collection(engine.Current, collection).Settings.WorkItems;
        var request = context.Request;
        return (WorkItemProcess.For(settings, project.Name), project, $"{request.Scheme}://{request.Host}{request.PathBase}");
    }

    // Colors of states are the mock's choice, by category; Learn's states sample uses these for New, Active,
    // Resolved, and Closed.
    private static readonly Dictionary<string, string> _stateColors = new(StringComparer.Ordinal)
    {
        ["Proposed"] = "b2b2b2",
        ["InProgress"] = "007acc",
        ["Resolved"] = "ff9d00",
        ["Completed"] = "339933",
        ["Removed"] = "ffffff",
    };

    private static List<WorkItemStateColor> StatesOf(WorkItemType type) =>
        [.. type.States.Select(state => new WorkItemStateColor(
            state, state == "Ready for QA" ? "5688E0" : _stateColors[type.Categories[state]], type.Categories[state]))];

    private static WorkItemTypeInfo TypeInfo(WorkItemType type, string baseUrl, string collection, ProjectState project) =>
        new(
            type.Name,
            type.ReferenceName,
            $"{type.Name} work items.",
            type.Color,
            new WorkItemIcon(
                $"icon_{type.ReferenceName.Split('.')[^1].ToLowerInvariant()}",
                $"{baseUrl}/{collection}/_apis/wit/workItemIcons/icon_{type.ReferenceName.Split('.')[^1].ToLowerInvariant()}?color={type.Color}&v=2"),
            IsDisabled: false,
            StatesOf(type),
            $"{baseUrl}/{collection}/{project.Id}/_apis/wit/workItemTypes/{Uri.EscapeDataString(type.Name)}");

    private static string ApisUrl(HttpRequest request, string collection) =>
        $"{request.Scheme}://{request.Host}{request.PathBase}/{Uri.EscapeDataString(collection)}/_apis";

    private static string? Query(HttpRequest request, string name) =>
        request.Query.TryGetValue(name, out var values) && values.Count > 0 ? values[0] : null;

    private static bool TryFlag(HttpRequest request, string name, out bool value)
    {
        value = false;
        var text = Query(request, name);
        return text is null || bool.TryParse(text, out value);
    }

    private static bool TryCount(HttpRequest request, string name, int minimum, out int? value)
    {
        value = null;
        if (Query(request, name) is not { } text)
        {
            return true;
        }
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed < minimum)
        {
            return false;
        }
        value = parsed;
        return true;
    }
}
