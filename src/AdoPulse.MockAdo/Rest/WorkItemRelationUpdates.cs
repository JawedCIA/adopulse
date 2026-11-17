namespace AdoPulse.MockAdo.Rest;

// Source: Microsoft Learn, Updates - List, api-version 7.0, definition WorkItemRelationUpdates
// https://learn.microsoft.com/en-us/rest/api/azure/devops/wit/updates/list?view=azure-devops-rest-7.0
// Simulated attachments are only ever added, so removed and updated are never sent (Open questions).
public sealed record WorkItemRelationUpdates(IReadOnlyList<WorkItemRelation> Added);
