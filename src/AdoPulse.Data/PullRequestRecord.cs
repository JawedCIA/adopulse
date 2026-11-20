namespace AdoPulse.Data;

/// <summary>
/// A pull request (F-043): where it targets, its status and dates, whether it is a draft or has conflicts, its title
/// (at most 200 characters), and its review state as counts. No author or reviewer names are kept.
/// </summary>
public sealed class PullRequestRecord
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public required string Collection { get; set; }

    /// <summary>Unique per profile and collection.</summary>
    public int PullRequestId { get; set; }

    public required string Project { get; set; }

    public required string Repository { get; set; }

    public required string TargetBranch { get; set; }

    /// <summary>active, completed, or abandoned.</summary>
    public required string Status { get; set; }

    public required string Title { get; set; }

    public bool IsDraft { get; set; }

    /// <summary>PullRequestAsyncStatus: conflicts, succeeded, and so on.</summary>
    public required string MergeStatus { get; set; }

    public DateTimeOffset CreatedDate { get; set; }

    public DateTimeOffset? ClosedDate { get; set; }

    /// <summary>Reviewers who approved (vote 10) or approved with suggestions (5).</summary>
    public int Approvals { get; set; }

    /// <summary>Reviewers who rejected (vote -10).</summary>
    public int Rejections { get; set; }

    /// <summary>Reviewers waiting for the author (vote -5).</summary>
    public int WaitingForAuthor { get; set; }

    /// <summary>Required reviewers who have not voted (vote 0).</summary>
    public int RequiredWithoutVote { get; set; }

    /// <summary>When the pull requests job last read this pull request.</summary>
    public DateTimeOffset SeenAt { get; set; }
}
