namespace AdoPulse.MockAdo.Rest;

// Source: Microsoft Learn, Pushes - List, api-version 7.0, definition GitPush
// https://learn.microsoft.com/en-us/rest/api/azure/devops/git/pushes/list?view=azure-devops-server-rest-7.0
// Fields the mock never sends (_links, commits, refUpdates) are listed under Open questions in docs/MOCK-ADO.md.
public sealed record GitPush(int PushId, DateTimeOffset Date, IdentityRef PushedBy, GitRepository Repository, string Url);
