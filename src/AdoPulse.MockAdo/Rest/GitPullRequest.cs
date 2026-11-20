namespace AdoPulse.MockAdo.Rest;

// Source: Microsoft Learn, Get Pull Requests By Project and Repositories - List, api-version 7.0, definitions
// GitPullRequest, GitRepository, IdentityRef, IdentityRefWithVote (F-043). Fields the mock never sends are listed
// under Open questions in docs/MOCK-ADO.md.
// https://learn.microsoft.com/en-us/rest/api/azure/devops/git/pull-requests/get-pull-requests-by-project?view=azure-devops-server-rest-7.0

public sealed record GitRepository(
    Guid Id, string Name, string Url, TeamProjectReference Project, string DefaultBranch, long Size,
    string RemoteUrl, string WebUrl, bool IsDisabled, bool IsFork);

public sealed record IdentityRef(string Id, string DisplayName, string UniqueName, string Url);

public sealed record IdentityRefWithVote(
    string Id, string DisplayName, string UniqueName, string Url, string ReviewerUrl, int Vote, bool IsRequired, bool HasDeclined, bool IsFlagged);

public sealed record GitPullRequest(
    int PullRequestId,
    int CodeReviewId,
    string Status,
    IdentityRef CreatedBy,
    DateTimeOffset CreationDate,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? ClosedDate,
    string Title,
    string SourceRefName,
    string TargetRefName,
    string MergeStatus,
    bool IsDraft,
    string Url,
    GitRepository Repository,
    IReadOnlyList<IdentityRefWithVote> Reviewers,
    bool SupportsIterations);
