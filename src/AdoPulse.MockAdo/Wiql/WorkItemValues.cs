using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Wiql;

/// <summary>
/// Field values of a simulated work item, by reference name. Area and iteration paths are the project
/// root, as in the Learn sample for Work Items - List ("System.AreaPath": "Fabrikam-Fiber-Git").
/// </summary>
public static class WorkItemValues
{
    public static object Get(WorkItemState item, WorkItemField field)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(field);

        return field.ReferenceName switch
        {
            WorkItemFields.Id => item.Id,
            WorkItemFields.Rev => item.Rev,
            WorkItemFields.Title => item.Title,
            WorkItemFields.State => item.State,
            WorkItemFields.WorkItemType => item.Type,
            WorkItemFields.TeamProject => item.ProjectName,
            WorkItemFields.AreaPath => item.ProjectName,
            WorkItemFields.IterationPath => item.ProjectName,
            WorkItemFields.CreatedDate => item.CreatedDate,
            WorkItemFields.ChangedDate => item.ChangedDate,
            WorkItemFields.AttachedFileCount => item.AttachedFileCount,
            _ => throw new ArgumentOutOfRangeException(nameof(field), field.ReferenceName, "Not a field the mock serves."),
        };
    }
}
