using AdoPulse.Api.Ops;

namespace AdoPulse.Api.Insights;

/// <summary>Files attached in the window: how many, their total size, on how many work items, and how many of those are test cases.</summary>
public sealed record AttachmentSummary(int Attachments, long Bytes, int WorkItems, int TestCases);

/// <summary>Files attached to work items of one type in the window.</summary>
public sealed record AttachmentsByType(string Type, bool IsTestCase, int Attachments, long Bytes);

/// <summary>One UTC day of the window.</summary>
public sealed record AttachmentsByDay(string Date, int Attachments, long Bytes);

/// <summary>A work item with files attached in the window: how many, their size, the newest file names, and a link to it.</summary>
public sealed record RecentAttachments(
    string Collection, string Project, int WorkItemId, string Type, bool IsTestCase, string Title, int Attachments, long Bytes,
    DateTimeOffset LastAttached, IReadOnlyList<string> FileNames, string Url);

/// <summary>GET /api/insights/attachments (F-041).</summary>
public sealed record AttachmentsResponse(
    Guid ConnectionId,
    IReadOnlyList<CollectionFreshness> Freshness,
    string Window,
    AttachmentSummary Summary,
    IReadOnlyList<AttachmentsByType> Types,
    IReadOnlyList<AttachmentsByDay> Days,
    IReadOnlyList<RecentAttachments> Recent,
    IReadOnlyList<string> Projects);
