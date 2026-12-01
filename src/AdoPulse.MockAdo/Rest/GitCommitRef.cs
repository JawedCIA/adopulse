namespace AdoPulse.MockAdo.Rest;

// Source: Microsoft Learn, Commits - Get Commits, api-version 7.0, definitions GitCommitRef and GitUserDate
// https://learn.microsoft.com/en-us/rest/api/azure/devops/git/commits/get-commits?view=azure-devops-server-rest-7.0
// Fields the mock never sends are listed under Open questions in docs/MOCK-ADO.md.
public sealed record GitCommitRef(
    string CommitId, GitUserDate Author, GitUserDate Committer, string Comment, bool CommentTruncated, string Url, string RemoteUrl);

public sealed record GitUserDate(string Name, string Email, DateTimeOffset Date);
