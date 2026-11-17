namespace AdoPulse.MockAdo.Rest;

// Source: Microsoft Learn, Builds - List, api-version 7.0, definition TaskAgentPoolReference
// https://learn.microsoft.com/en-us/rest/api/azure/devops/build/builds/list?view=azure-devops-server-rest-7.0
public sealed record TaskAgentPoolReference(int Id, string Name, bool IsHosted);
