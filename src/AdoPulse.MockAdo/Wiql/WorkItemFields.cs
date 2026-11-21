namespace AdoPulse.MockAdo.Wiql;

/// <summary>The fields the mock serves. Reference names match case-insensitively, like ADO.</summary>
public static class WorkItemFields
{
    public const string Id = "System.Id";
    public const string Rev = "System.Rev";
    public const string Title = "System.Title";
    public const string State = "System.State";
    public const string WorkItemType = "System.WorkItemType";
    public const string TeamProject = "System.TeamProject";
    public const string AreaPath = "System.AreaPath";
    public const string IterationPath = "System.IterationPath";
    public const string CreatedDate = "System.CreatedDate";
    public const string ChangedDate = "System.ChangedDate";
    public const string AttachedFileCount = "System.AttachedFileCount";
    public const string ChangedBy = "System.ChangedBy";

    public static IReadOnlyList<WorkItemField> All { get; } =
    [
        new(Id, "ID", WiqlFieldKind.WholeNumber, InWiql: true),
        new(Title, "Title", WiqlFieldKind.Text, InWiql: true),
        new(State, "State", WiqlFieldKind.Text, InWiql: true),
        new(WorkItemType, "Work Item Type", WiqlFieldKind.Text, InWiql: true),
        new(TeamProject, "Team Project", WiqlFieldKind.Text, InWiql: true),
        new(CreatedDate, "Created Date", WiqlFieldKind.DateTime, InWiql: true),
        new(ChangedDate, "Changed Date", WiqlFieldKind.DateTime, InWiql: true),
        new(AttachedFileCount, "Attached File Count", WiqlFieldKind.WholeNumber, InWiql: true),
        new(Rev, "Rev", WiqlFieldKind.WholeNumber, InWiql: false),
        new(AreaPath, "Area Path", WiqlFieldKind.Text, InWiql: false),
        new(IterationPath, "Iteration Path", WiqlFieldKind.Text, InWiql: false),
        // F-050: sent only when asked for by fields; an identity, so not selectable or filterable in WIQL here.
        new(ChangedBy, "Changed By", WiqlFieldKind.Text, InWiql: false),
    ];

    /// <summary>Fields a WHERE clause may filter on: the documented subset in docs/MOCK-ADO.md.</summary>
    public static IReadOnlySet<string> Filterable { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Id, TeamProject, WorkItemType, State, CreatedDate, ChangedDate, AttachedFileCount,
    };

    public static WorkItemField? Find(string referenceName) =>
        All.FirstOrDefault(field => field.ReferenceName.Equals(referenceName, StringComparison.OrdinalIgnoreCase));
}
