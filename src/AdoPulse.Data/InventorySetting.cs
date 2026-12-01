namespace AdoPulse.Data;

/// <summary>The inventory's one Admin setting (F-076): how many commits in 6 months make a team project active.</summary>
public sealed class InventorySetting
{
    /// <summary>Always 1: the setting applies to the whole app.</summary>
    public int Id { get; set; } = 1;

    public int ActiveCommitThreshold { get; set; } = 5;

    /// <summary>Changes with every save; a save carrying an older version is refused (409).</summary>
    public Guid Version { get; set; } = Guid.NewGuid();
}
