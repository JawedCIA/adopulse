using System.Globalization;
using AdoPulse.MockAdo.Simulation;
using AdoPulse.MockAdo.Wiql;

namespace AdoPulse.MockAdo.Rest;

/// <summary>
/// Turns simulated work items into the REST shapes of the Learn 7.0 samples. URLs point at the mock
/// (formats are listed under Open questions in docs/MOCK-ADO.md).
/// </summary>
public static class WorkItemMapper
{
    public const string AttachedFile = "AttachedFile";

    /// <summary>The revisedDate of a revision nobody has replaced yet, as in the Learn samples.</summary>
    public static readonly DateTimeOffset NotRevised = new(9999, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>The fields of a work item without a <c>fields</c> parameter, as in the Learn sample for Work Items - List.</summary>
    public static IReadOnlyList<WorkItemField> DefaultFields { get; } =
    [
        .. new[]
        {
            WorkItemFields.AreaPath, WorkItemFields.TeamProject, WorkItemFields.IterationPath, WorkItemFields.WorkItemType,
            WorkItemFields.State, WorkItemFields.CreatedDate, WorkItemFields.ChangedDate, WorkItemFields.Title,
        }.Select(name => WorkItemFields.Find(name)!),
    ];

    private static readonly string[] _createdFields =
    [
        WorkItemFields.Id, WorkItemFields.Rev, WorkItemFields.WorkItemType, WorkItemFields.State, WorkItemFields.CreatedDate,
        WorkItemFields.ChangedDate, WorkItemFields.TeamProject, WorkItemFields.AreaPath, WorkItemFields.IterationPath, WorkItemFields.Title,
    ];

    public static string WorkItemUrl(string apis, int id) =>
        string.Create(CultureInfo.InvariantCulture, $"{apis}/wit/workItems/{id}");

    public static WorkItemFieldReference Field(string apis, WorkItemField field)
    {
        ArgumentNullException.ThrowIfNull(field);
        return new(field.ReferenceName, field.Name, $"{apis}/wit/fields/{field.ReferenceName}");
    }

    /// <param name="apis">The collection's API root, <c>{base}/{collection}/_apis</c>.</param>
    /// <param name="users">The collection's users, for <c>System.ChangedBy</c> (F-050): the last revision's author.</param>
    public static WorkItem WorkItem(
        string apis, WorkItemState item, IReadOnlyList<WorkItemField> fields, bool relations, bool links, IReadOnlyList<WorkItemUser> users)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(users);

        var values = fields.ToDictionary(
            field => field.ReferenceName,
            field => field.ReferenceName == WorkItemFields.ChangedBy ? Identity(apis, users[item.Revisions[^1].UserIndex]) : WorkItemValues.Get(item, field),
            StringComparer.Ordinal);
        var url = WorkItemUrl(apis, item.Id);
        var attachedFiles = relations
            ? item.Revisions.Where(revision => revision.Attachment is not null).Select(revision => Attachment(apis, revision)).ToList()
            : null;
        var referenceLinks = links
            ? new Dictionary<string, ReferenceLink>(StringComparer.Ordinal)
            {
                ["self"] = new(url),
                ["workItemUpdates"] = new($"{url}/updates"),
            }
            : null;
        // The mock leaves relations out when there are none (open question), like other empty optional properties.
        return new WorkItem(item.Id, item.Rev, values, attachedFiles is { Count: > 0 } ? attachedFiles : null, referenceLinks, url);
    }

    /// <summary>A user as an identity, as revisedBy and System.ChangedBy carry it.</summary>
    public static IdentityReference Identity(string apis, WorkItemUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return new IdentityReference(user.DisplayName, $"{apis}/Identities/{user.Id}", user.Id, user.UniqueName);
    }

    /// <summary>One update per revision: what changed, who changed it, and until when the revision stood.</summary>
    public static IReadOnlyList<WorkItemUpdate> Updates(string apis, WorkItemState item, IReadOnlyList<WorkItemUser> users)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(users);

        var updates = new List<WorkItemUpdate>(item.Revisions.Length);
        for (var index = 0; index < item.Revisions.Length; index++)
        {
            var revision = item.Revisions[index];
            var revisedDate = index + 1 < item.Revisions.Length ? item.Revisions[index + 1].ChangedDate : NotRevised;
            var fields = index == 0
                ? CreatedFields(item, revisedDate)
                : ChangedFields(item, index, revisedDate);
            var relations = revision.Attachment is null ? null : new WorkItemRelationUpdates([Attachment(apis, revision)]);
            var user = users[revision.UserIndex];
            updates.Add(new WorkItemUpdate(
                index + 1, item.Id, revision.Rev,
                Identity(apis, user),
                revisedDate, fields, relations,
                string.Create(CultureInfo.InvariantCulture, $"{ProjectApis(apis, item)}/wit/workItems/{item.Id}/updates/{index + 1}")));
        }
        return updates;
    }

    private static Dictionary<string, WorkItemFieldUpdate> CreatedFields(WorkItemState item, DateTimeOffset revisedDate)
    {
        var first = item with { Revisions = [item.Revisions[0]] };
        var fields = _createdFields.ToDictionary(
            name => name, name => new WorkItemFieldUpdate(null, WorkItemValues.Get(first, WorkItemFields.Find(name)!)), StringComparer.Ordinal);
        fields["System.AuthorizedDate"] = new WorkItemFieldUpdate(null, first.ChangedDate);
        fields["System.RevisedDate"] = new WorkItemFieldUpdate(null, revisedDate);
        return fields;
    }

    // The fields the Learn sample shows changing on every revision (Rev, AuthorizedDate, RevisedDate,
    // ChangedDate), plus State when the revision changes it.
    private static Dictionary<string, WorkItemFieldUpdate> ChangedFields(WorkItemState item, int index, DateTimeOffset revisedDate)
    {
        var previous = item.Revisions[index - 1];
        var revision = item.Revisions[index];
        var fields = new Dictionary<string, WorkItemFieldUpdate>(StringComparer.Ordinal)
        {
            [WorkItemFields.Rev] = new(previous.Rev, revision.Rev),
            ["System.AuthorizedDate"] = new(previous.ChangedDate, revision.ChangedDate),
            ["System.RevisedDate"] = new(revision.ChangedDate, revisedDate),
            [WorkItemFields.ChangedDate] = new(previous.ChangedDate, revision.ChangedDate),
        };
        if (revision.State is { } state)
        {
            fields[WorkItemFields.State] = new(item.StateAt(index), state);
        }
        return fields;
    }

    private static WorkItemRelation Attachment(string apis, WorkItemRevision revision)
    {
        var attachment = revision.Attachment!;
        return new WorkItemRelation(AttachedFile, $"{apis}/wit/attachments/{attachment.FileId}",
            new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["authorizedDate"] = revision.ChangedDate,
                ["id"] = attachment.Id,
                ["resourceCreatedDate"] = attachment.ResourceCreatedDate,
                ["resourceModifiedDate"] = attachment.ResourceModifiedDate,
                ["revisedDate"] = NotRevised,
                ["resourceSize"] = attachment.Size,
                ["name"] = attachment.Name,
            });
    }

    // {base}/{collection}/{projectId}/_apis, as in the update urls of the Learn sample.
    private static string ProjectApis(string apis, WorkItemState item) =>
        $"{apis[..^"/_apis".Length]}/{item.ProjectId}/_apis";
}
