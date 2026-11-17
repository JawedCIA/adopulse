namespace AdoPulse.MockAdo.Rest;

// Source: Microsoft Learn, Updates - List, api-version 7.0, definition IdentityReference
// https://learn.microsoft.com/en-us/rest/api/azure/devops/wit/updates/list?view=azure-devops-rest-7.0
// The four properties of the first revisedBy in the Learn sample; the rest are listed under Open questions.
public sealed record IdentityReference(string DisplayName, string Url, Guid Id, string UniqueName);
