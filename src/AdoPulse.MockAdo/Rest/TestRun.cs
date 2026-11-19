namespace AdoPulse.MockAdo.Rest;

// Source: Microsoft Learn, Runs - Query and Runs - List, api-version 7.0, definitions TestRun, ShallowReference,
// PipelineReference (F-042). Fields the mock never sends are listed under Open questions in docs/MOCK-ADO.md.
// https://learn.microsoft.com/en-us/rest/api/azure/devops/test/runs/query?view=azure-devops-server-rest-7.0

public sealed record TestRun(
    int Id,
    string Name,
    string Url,
    string WebAccessUrl,
    ShallowReference Build,
    ShallowReference Project,
    PipelineReference PipelineReference,
    bool IsAutomated,
    string State,
    int TotalTests,
    int PassedTests,
    int UnanalyzedTests,
    int IncompleteTests,
    int NotApplicableTests,
    DateTimeOffset CreatedDate,
    DateTimeOffset StartedDate,
    DateTimeOffset CompletedDate,
    DateTimeOffset LastUpdatedDate,
    int Revision);

public sealed record ShallowReference(string Id, string Name, string Url);

public sealed record PipelineReference(int PipelineId);
