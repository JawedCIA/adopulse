using AdoPulse.Core.Agents;

namespace AdoPulse.Core.Tests;

/// <summary>F-098 criterion 2: each agent's operating system family, from Agent.OS first, then osDescription.</summary>
public sealed class AgentOsTests
{
    [Theory]
    [InlineData("Windows_NT", AgentOs.Windows)]
    [InlineData("Linux", AgentOs.Linux)]
    [InlineData("Darwin", AgentOs.MacOs)]
    public void Agent_os_names_the_family(string agentOs, string family) =>
        Assert.Equal(family, AgentOs.FamilyOf(agentOs, osDescription: null));

    [Theory]
    [InlineData("Microsoft Windows 10.0.20348", AgentOs.Windows)]
    [InlineData("Linux 6.8.0-1017-azure #17~22.04.1-Ubuntu SMP", AgentOs.Linux)]
    [InlineData("Darwin 23.6.0 Darwin Kernel Version 23.6.0", AgentOs.MacOs)]
    public void Without_agent_os_the_start_of_the_description_names_the_family(string description, string family) =>
        Assert.Equal(family, AgentOs.FamilyOf(agentOs: null, description));

    [Fact]
    public void Agent_os_wins_when_the_two_disagree() =>
        Assert.Equal(AgentOs.Linux, AgentOs.FamilyOf("Linux", "Microsoft Windows 10.0.20348"));

    [Theory]
    [InlineData("FreeBSD", null)]
    [InlineData(null, "FreeBSD 14.1-RELEASE")]
    [InlineData("", "")]
    [InlineData("   ", "Windows 11")]
    public void Anything_else_is_other(string? agentOs, string? description) =>
        Assert.Equal(AgentOs.Other, AgentOs.FamilyOf(agentOs, description));

    [Fact]
    public void An_agent_without_either_value_is_other() =>
        Assert.Equal(AgentOs.Other, AgentOs.FamilyOf(agentOs: null, osDescription: null));

    [Fact]
    public void An_unknown_agent_os_falls_back_to_the_description() =>
        Assert.Equal(AgentOs.Windows, AgentOs.FamilyOf("Plan9", "Microsoft Windows 10.0.17763"));
}
