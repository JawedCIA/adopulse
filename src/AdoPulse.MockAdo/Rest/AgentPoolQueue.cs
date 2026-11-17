using System.Diagnostics.CodeAnalysis;

namespace AdoPulse.MockAdo.Rest;

// Source: Microsoft Learn, Builds - List, api-version 7.0, definition AgentPoolQueue
// https://learn.microsoft.com/en-us/rest/api/azure/devops/build/builds/list?view=azure-devops-server-rest-7.0
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "Named after the ADO definition.")]
public sealed record AgentPoolQueue(int Id, string Name, TaskAgentPoolReference Pool);
