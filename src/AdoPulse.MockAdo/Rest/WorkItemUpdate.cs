using System.Text.Json.Serialization;

namespace AdoPulse.MockAdo.Rest;

// Source: Microsoft Learn, Updates - List, api-version 7.0, definition WorkItemUpdate
// https://learn.microsoft.com/en-us/rest/api/azure/devops/wit/updates/list?view=azure-devops-rest-7.0
// fields and relations are left out when the update has none, as in the Learn sample; _links is never sent.
public sealed record WorkItemUpdate(
    int Id,
    int WorkItemId,
    int Rev,
    IdentityReference RevisedBy,
    DateTimeOffset RevisedDate,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, WorkItemFieldUpdate>? Fields,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorkItemRelationUpdates? Relations,
    string Url);
