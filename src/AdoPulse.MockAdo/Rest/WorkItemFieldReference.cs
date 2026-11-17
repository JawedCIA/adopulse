namespace AdoPulse.MockAdo.Rest;

// Source: Microsoft Learn, Wiql - Query By Wiql, api-version 7.0, definition WorkItemFieldReference
// https://learn.microsoft.com/en-us/rest/api/azure/devops/wit/wiql/query-by-wiql?view=azure-devops-rest-7.0
public sealed record WorkItemFieldReference(string ReferenceName, string Name, string Url);
