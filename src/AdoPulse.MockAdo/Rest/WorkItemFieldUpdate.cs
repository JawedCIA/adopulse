using System.Text.Json.Serialization;

namespace AdoPulse.MockAdo.Rest;

// Source: Microsoft Learn, Updates - List, api-version 7.0, definition WorkItemFieldUpdate
// https://learn.microsoft.com/en-us/rest/api/azure/devops/wit/updates/list?view=azure-devops-rest-7.0
// oldValue is left out when the field had no value before, as in the Learn sample.
public sealed record WorkItemFieldUpdate(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object? OldValue,
    object NewValue);
