namespace AdoPulse.Core.Agents;

/// <summary>
/// An agent's operating system family (F-098). The <c>Agent.OS</c> system capability decides first: Microsoft Learn's
/// predefined variables page lists its values for Azure DevOps Server 2022 as <c>Windows_NT</c>, <c>Darwin</c>, and
/// <c>Linux</c>. Without one of those, the start of the agent's <c>osDescription</c> decides. Anything else, or
/// nothing, is <see cref="Other"/>: an agent is never dropped for its operating system.
/// </summary>
public static class AgentOs
{
    public const string Windows = "windows";
    public const string Linux = "linux";
    public const string MacOs = "macos";
    public const string Other = "other";

    /// <summary>The longest <c>osDescription</c> or <c>Agent.OS</c> kept with a snapshot.</summary>
    public const int MaxLength = 256;

    public static string FamilyOf(string? agentOs, string? osDescription) =>
        FromAgentOs(agentOs) ?? FromDescription(osDescription) ?? Other;

    private static string? FromAgentOs(string? agentOs) => agentOs?.Trim() switch
    {
        "Windows_NT" => Windows,
        "Linux" => Linux,
        "Darwin" => MacOs,
        _ => null,
    };

    private static string? FromDescription(string? description)
    {
        var text = description?.TrimStart() ?? string.Empty;
        if (text.StartsWith("Microsoft Windows", StringComparison.Ordinal))
        {
            return Windows;
        }

        if (text.StartsWith("Linux", StringComparison.Ordinal))
        {
            return Linux;
        }

        return text.StartsWith("Darwin", StringComparison.Ordinal) ? MacOs : null;
    }
}
