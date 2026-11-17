using System.Collections.Immutable;

namespace AdoPulse.MockAdo.Simulation;

/// <summary>
/// A work item and its full history. Current values are derived from the revisions, so the fields,
/// the WIQL view, and the updates list can never disagree.
/// </summary>
public sealed record WorkItemState(
    int Id,
    Guid ProjectId,
    string ProjectName,
    string Type,
    string Title,
    ImmutableArray<WorkItemRevision> Revisions)
{
    public int Rev => Revisions.Length;

    public DateTimeOffset CreatedDate => Revisions[0].ChangedDate;

    public DateTimeOffset ChangedDate => Revisions[^1].ChangedDate;

    public string State => StateAt(Revisions.Length);

    public int AttachedFileCount => Revisions.Count(revision => revision.Attachment is not null);

    public IEnumerable<WorkItemAttachment> Attachments =>
        Revisions.Where(revision => revision.Attachment is not null).Select(revision => revision.Attachment!);

    /// <summary>The state after the first <paramref name="revisions"/> revisions.</summary>
    public string StateAt(int revisions)
    {
        for (var index = revisions - 1; index >= 0; index--)
        {
            if (Revisions[index].State is { } state)
            {
                return state;
            }
        }
        throw new InvalidOperationException($"Work item {Id} has no state in its first revision.");
    }

    /// <summary>The work item as it was at <paramref name="asOf"/>, or null if it did not exist yet.</summary>
    public WorkItemState? AsOf(DateTimeOffset asOf)
    {
        var count = 0;
        while (count < Revisions.Length && Revisions[count].ChangedDate <= asOf)
        {
            count++;
        }
        return count == 0 ? null : count == Revisions.Length ? this : this with { Revisions = Revisions[..count] };
    }

    public WorkItemState Append(DateTimeOffset changedDate, int userIndex, string? state, WorkItemAttachment? attachment) =>
        this with { Revisions = Revisions.Add(new WorkItemRevision(Rev + 1, changedDate, userIndex, state, attachment)) };
}
