using System.Text.Json.Serialization;

namespace AdoPulse.MockAdo.Rest;

// Source: Microsoft Learn, Projects - List, api-version 7.0, definition TeamProjectReference
// https://learn.microsoft.com/en-us/rest/api/azure/devops/core/projects/list?view=azure-devops-server-rest-7.0
// Fields the mock never sends are listed under Open questions in docs/MOCK-ADO.md.
public sealed record TeamProjectReference(
    Guid Id,
    string Name,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Description,
    string Url,
    string State,
    long Revision,
    string Visibility,
    DateTimeOffset LastUpdateTime);
