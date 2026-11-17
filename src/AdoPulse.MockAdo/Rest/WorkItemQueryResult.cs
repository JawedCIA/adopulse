namespace AdoPulse.MockAdo.Rest;

// Source: Microsoft Learn, Wiql - Query By Wiql, api-version 7.0, definition WorkItemQueryResult
// https://learn.microsoft.com/en-us/rest/api/azure/devops/wit/wiql/query-by-wiql?view=azure-devops-rest-7.0
// Flat queries only, so workItemRelations is never sent (listed under Open questions).
public sealed record WorkItemQueryResult(
    string QueryType,
    string QueryResultType,
    DateTimeOffset AsOf,
    IReadOnlyList<WorkItemFieldReference> Columns,
    IReadOnlyList<WorkItemQuerySortColumn> SortColumns,
    IReadOnlyList<WorkItemReference> WorkItems);
