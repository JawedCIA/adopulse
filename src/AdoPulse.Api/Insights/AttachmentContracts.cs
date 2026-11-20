using AdoPulse.Api.Ops;

namespace AdoPulse.Api.Insights;

/// <summary>
/// Files attached in the window: how many, their total size, on how many work items, and how many of those are test
/// cases; how many have a name that does not fit their content, and how many have not been checked yet (F-045).
/// </summary>
public sealed record AttachmentSummary(int Attachments, long Bytes, int WorkItems, int TestCases, int Mismatches, int Unchecked);

/// <summary>
/// One attached file: its name, its real type from its first bytes (null until checked; "unknown" when it could not be
/// told or read) with a readable name, and why its name does not fit, or null (F-045).
/// </summary>
public sealed record AttachedFile(string Name, string? RealType, string? RealTypeName, string? Mismatch);

/// <summary>Files attached to work items of one type in the window.</summary>
public sealed record AttachmentsByType(string Type, bool IsTestCase, int Attachments, long Bytes);

/// <summary>One UTC day of the window.</summary>
public sealed record AttachmentsByDay(string Date, int Attachments, long Bytes);

/// <summary>
/// A work item with files attached in the window: how many, their size, how many have a name that does not fit, up to
/// three files (those first, then the newest), and a link to it.
/// </summary>
public sealed record RecentAttachments(
    string Collection, string Project, int WorkItemId, string Type, bool IsTestCase, string Title, int Attachments, long Bytes,
    int Mismatches, DateTimeOffset LastAttached, IReadOnlyList<AttachedFile> Files, string Url);

/// <summary>GET /api/insights/attachments (F-041, F-045).</summary>
public sealed record AttachmentsResponse(
    Guid ConnectionId,
    IReadOnlyList<CollectionFreshness> Freshness,
    string Window,
    AttachmentSummary Summary,
    IReadOnlyList<AttachmentsByType> Types,
    IReadOnlyList<AttachmentsByDay> Days,
    IReadOnlyList<RecentAttachments> Recent,
    IReadOnlyList<string> Projects);
