using System.Text.Json.Serialization;

namespace AdoPulse.MockAdo.Rest;

// Source: Microsoft Learn, Work Items - List, api-version 7.0, definition WorkItem
// https://learn.microsoft.com/en-us/rest/api/azure/devops/wit/work-items/list?view=azure-devops-rest-7.0
// relations only with $expand=relations or all, _links only with $expand=links or all.
// commentVersionRef is never sent (listed under Open questions).
public sealed record WorkItem(
    int Id,
    int Rev,
    IReadOnlyDictionary<string, object> Fields,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<WorkItemRelation>? Relations,
    [property: JsonPropertyName("_links"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyDictionary<string, ReferenceLink>? Links,
    string Url);
