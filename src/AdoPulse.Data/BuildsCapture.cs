namespace AdoPulse.Data;

/// <summary>
/// One run of the builds job for a profile and collection (F-032): when it captured running builds
/// and how many, so "nothing running" can be told apart from "not collected yet".
/// </summary>
public sealed class BuildsCapture
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public required string Collection { get; set; }

    public DateTimeOffset CapturedAt { get; set; }

    public int Running { get; set; }
}
