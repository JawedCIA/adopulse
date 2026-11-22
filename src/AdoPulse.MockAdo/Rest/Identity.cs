using System.Text.Json.Serialization;

namespace AdoPulse.MockAdo.Rest;

// Source: Microsoft Learn, Identities - Read Identities, api-version 7.0, definition Identity and its samples
// https://learn.microsoft.com/en-us/rest/api/azure/devops/ims/identities/read-identities?view=azure-devops-server-rest-7.0
// descriptor, members, and memberOf are strings, as in the samples (the definition says IdentityDescriptor objects);
// isContainer is left out for a person, as in the user sample. Fields never sent are listed under Open questions.
public sealed record Identity(
    Guid Id,
    string Descriptor,
    string SubjectDescriptor,
    string ProviderDisplayName,
    bool IsActive,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? IsContainer,
    IReadOnlyList<string> Members,
    IReadOnlyList<string> MemberOf,
    IReadOnlyList<string> MemberIds,
    IReadOnlyDictionary<string, PropertyValue> Properties,
    int ResourceVersion,
    int MetaTypeId);

/// <summary>A value in an identity's property bag, as in the Learn samples: its .NET type and value.</summary>
public sealed record PropertyValue([property: JsonPropertyName("$type")] string Type, [property: JsonPropertyName("$value")] string Value);

// Source: Microsoft Learn, Teams - Get Teams, api-version 7.0, definition WebApiTeam
// https://learn.microsoft.com/en-us/rest/api/azure/devops/core/teams/get-teams?view=azure-devops-server-rest-7.0
public sealed record WebApiTeam(Guid Id, string Name, string Url, string Description, string IdentityUrl, Guid ProjectId, string ProjectName);

// Source: Microsoft Learn, Teams - Get Team Members With Extended Properties, api-version 7.0, definition TeamMember
public sealed record TeamMember(IdentityRef Identity, bool IsTeamAdmin);
