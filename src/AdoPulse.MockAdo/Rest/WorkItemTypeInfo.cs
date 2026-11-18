namespace AdoPulse.MockAdo.Rest;

// Source: Microsoft Learn, Work Item Types - List, api-version 7.0, definitions WorkItemType and WorkItemIcon
// https://learn.microsoft.com/en-us/rest/api/azure/devops/wit/work-item-types/list?view=azure-devops-rest-7.0
// Fields the mock never sends (_links, fields, fieldInstances, transitions, xmlForm) are listed under Open
// questions in docs/MOCK-ADO.md.
public sealed record WorkItemTypeInfo(
    string Name,
    string ReferenceName,
    string Description,
    string Color,
    WorkItemIcon Icon,
    bool IsDisabled,
    IReadOnlyList<WorkItemStateColor> States,
    string Url);

public sealed record WorkItemIcon(string Id, string Url);

// Source: Microsoft Learn, Work Item Type States - List, api-version 7.0, definition WorkItemStateColor
// https://learn.microsoft.com/en-us/rest/api/azure/devops/wit/work-item-type-states/list?view=azure-devops-rest-7.0
public sealed record WorkItemStateColor(string Name, string Color, string Category);
