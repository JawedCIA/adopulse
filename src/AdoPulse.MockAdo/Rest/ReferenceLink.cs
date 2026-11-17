namespace AdoPulse.MockAdo.Rest;

// One entry of ReferenceLinks, as the Learn samples write it: "self": { "href": "..." }.
// https://learn.microsoft.com/en-us/rest/api/azure/devops/wit/work-items/list?view=azure-devops-rest-7.0
public sealed record ReferenceLink(string Href);
