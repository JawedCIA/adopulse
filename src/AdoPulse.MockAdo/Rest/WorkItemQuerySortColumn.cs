namespace AdoPulse.MockAdo.Rest;

// Source: Microsoft Learn, Wiql - Query By Wiql, api-version 7.0, definition WorkItemQuerySortColumn
// https://learn.microsoft.com/en-us/rest/api/azure/devops/wit/wiql/query-by-wiql?view=azure-devops-rest-7.0
public sealed record WorkItemQuerySortColumn(WorkItemFieldReference Field, bool Descending);
