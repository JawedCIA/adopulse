using AdoPulse.Api.Ops;

namespace AdoPulse.Api.Tests.Ops;

/// <summary>Criterion 4: the pool's baseline version and how each agent compares with it.</summary>
public sealed class VersionDriftTests
{
    [Fact]
    public void The_most_common_version_is_the_baseline()
    {
        Assert.Equal("3.230.0", VersionDrift.Baseline(["3.230.0", "3.229.0", "3.230.0", "3.231.0", "3.230.0"]));
    }

    [Fact]
    public void On_a_tie_the_highest_version_is_the_baseline()
    {
        Assert.Equal("3.231.0", VersionDrift.Baseline(["3.230.0", "3.231.0", "3.230.0", "3.231.0"]));
    }

    [Fact]
    public void Versions_compare_number_by_number_not_as_text()
    {
        Assert.Equal("3.10.0", VersionDrift.Baseline(["3.9.0", "3.10.0"]));
        Assert.Equal("newer", VersionDrift.Compare("3.10.0", baseline: "3.9.0"));
        Assert.Equal("older", VersionDrift.Compare("3.9.0", baseline: "3.10.0"));
    }

    [Theory]
    [InlineData("3.230.0", "3.230.0", null)]
    [InlineData("3.229.4", "3.230.0", "older")]
    [InlineData("4.0.0", "3.230.0", "newer")]
    [InlineData("3.230", "3.230.0", null)]
    [InlineData("", "3.230.0", null)]
    [InlineData("unknown", "3.230.0", null)]
    public void Each_agent_is_older_newer_or_level_with_the_baseline(string version, string baseline, string? expected)
    {
        Assert.Equal(expected, VersionDrift.Compare(version, baseline));
    }

    [Fact]
    public void A_pool_with_no_readable_versions_has_no_baseline()
    {
        Assert.Null(VersionDrift.Baseline([]));
        Assert.Null(VersionDrift.Baseline(["", ""]));
    }
}
