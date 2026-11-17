namespace AdoPulse.MockAdo.Rest;

// Source: Microsoft Learn, Timeline - Get, api-version 7.0, definition Timeline
// https://learn.microsoft.com/en-us/rest/api/azure/devops/build/timeline/get?view=azure-devops-server-rest-7.0
public sealed record Timeline(Guid Id, DateTimeOffset LastChangedOn, IReadOnlyList<TimelineRecord> Records, string Url);
