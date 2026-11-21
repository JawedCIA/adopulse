namespace AdoPulse.Data;

/// <summary>
/// How many times one person did one kind of thing in one project in one hour (F-050), from documented Azure DevOps
/// fields: a work item's System.ChangedBy, a build's requestedFor, a pull request's createdBy, a push's pushedBy. The
/// person is kept as their identity id, display name, and account name only. Personal data: Viewers see counts, only
/// Admins see names, and rows are kept Database:Retention:ActivityDays days.
/// </summary>
public sealed class UserActivity
{
    public const string WorkItem = "workItem";
    public const string Build = "build";
    public const string PullRequest = "pullRequest";
    public const string Push = "push";

    public static readonly IReadOnlyList<string> Kinds = [WorkItem, Build, PullRequest, Push];

    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public required string Collection { get; set; }

    public required string Project { get; set; }

    /// <summary>The start of the hour, UTC.</summary>
    public DateTimeOffset Hour { get; set; }

    /// <summary>One of <see cref="Kinds"/>.</summary>
    public required string Kind { get; set; }

    /// <summary>The identity id from Azure DevOps.</summary>
    public required string PersonId { get; set; }

    public required string DisplayName { get; set; }

    /// <summary>The account name (uniqueName), for example DOMAIN\user.</summary>
    public required string Account { get; set; }

    public int Count { get; set; }
}
