using System.Text.Json.Serialization;

namespace AdoPulse.MockAdo.Rest;

// Source: Microsoft Learn, Timeline - Get, api-version 7.0, definition TimelineRecord
// https://learn.microsoft.com/en-us/rest/api/azure/devops/build/timeline/get?view=azure-devops-server-rest-7.0
public sealed record TimelineRecord(
    Guid Id,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ParentId,
    string Type,
    string Name,
    int Order,
    string State,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Result,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? StartTime,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? FinishTime,
    DateTimeOffset LastModified,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? WorkerName,
    int ErrorCount,
    int WarningCount,
    int Attempt,
    IReadOnlyList<Issue> Issues,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TaskReference? Task);

// Source: Microsoft Learn, Timeline - Get, api-version 7.0, definition TaskReference (F-085)
public sealed record TaskReference(Guid Id, string Name, string Version);
