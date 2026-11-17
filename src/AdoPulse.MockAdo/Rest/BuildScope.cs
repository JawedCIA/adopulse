using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Rest;

/// <summary>Where build resources live: the mock's base URL, the collection as the client named it, and the project.</summary>
public sealed record BuildScope(string BaseUrl, string CollectionName, CollectionState Collection, ProjectState Project)
{
    public string ProjectApis => $"{BaseUrl}/{Uri.EscapeDataString(CollectionName)}/{Project.Id}/_apis";
}
