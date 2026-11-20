namespace AdoPulse.Data;

/// <summary>
/// A file attached to a work item (F-041), recorded once: the work item (id, project, type, whether its type is a
/// test case, title at most 200 characters), the file name (at most 200 characters), its size, and when it was
/// attached. Who attached it is not kept. F-045 adds the real type read from the file's first bytes.
/// </summary>
public sealed class AttachmentRecord
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public required string Collection { get; set; }

    /// <summary>The attachment's GUID from its relation url; unique per profile and collection.</summary>
    public required string AttachmentKey { get; set; }

    public int WorkItemId { get; set; }

    public required string Project { get; set; }

    public required string Type { get; set; }

    /// <summary>The work item's type has the reference name Microsoft.VSTS.WorkItemTypes.TestCase.</summary>
    public bool IsTestCase { get; set; }

    public required string Title { get; set; }

    public required string FileName { get; set; }

    public long Size { get; set; }

    public DateTimeOffset AttachedDate { get; set; }

    /// <summary>
    /// The file's real type from its first bytes (F-045, a value of <c>AdoPulse.Core.Files.FileTypes</c>), or null
    /// until the content has been inspected. Nothing of the content itself is kept.
    /// </summary>
    public string? RealType { get; set; }

    /// <summary>The file name's extension does not fit its real type, as <c>FileSignature.Mismatch</c> decides (F-045).</summary>
    public bool NameMismatch { get; set; }
}
