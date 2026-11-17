namespace AdoPulse.MockAdo.Rest;

// Source: Microsoft Learn, Work Items - List and Updates - List, api-version 7.0, definition WorkItemRelation
// https://learn.microsoft.com/en-us/rest/api/azure/devops/wit/work-items/list?view=azure-devops-rest-7.0
// The mock's only relation is "AttachedFile", with the attribute set of the Learn samples.
public sealed record WorkItemRelation(string Rel, string Url, IReadOnlyDictionary<string, object> Attributes);
