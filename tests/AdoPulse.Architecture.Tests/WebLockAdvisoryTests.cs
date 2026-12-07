using System.Text.Json;

namespace AdoPulse.Architecture.Tests;

/// <summary>
/// F-094: the web build tools stay clear of the five advisories Dependabot raised on 2026-12-07. No copy of
/// cross-spawn or minimatch in web/package-lock.json may fall in an affected range, so a downgrade or an older
/// transitive copy fails the gate instead of reopening the alerts.
/// </summary>
public sealed class WebLockAdvisoryTests
{
    /// <summary>The affected ranges, from each advisory: from (inclusive) to (exclusive).</summary>
    private static readonly (string Package, string Advisory, Version From, Version To)[] _affected =
    [
        ("cross-spawn", "GHSA-ghv9-86vm-4v8m", new(0, 0, 0), new(6, 0, 7)),
        ("cross-spawn", "GHSA-ghv9-86vm-4v8m", new(7, 0, 0), new(7, 1, 0)),
        ("cross-spawn", "GHSA-m6qr-m48x-3xhh", new(6, 0, 6), new(6, 0, 7)),
        ("cross-spawn", "GHSA-m6qr-m48x-3xhh", new(7, 0, 4), new(7, 1, 0)),
        ("cross-spawn", "GHSA-w3gc-668g-rf8f", new(0, 0, 0), new(6, 0, 8)),
        ("cross-spawn", "GHSA-w3gc-668g-rf8f", new(7, 0, 0), new(7, 1, 1)),
        ("minimatch", "GHSA-g3hv-75wg-m249", new(7, 0, 0), new(11, 0, 1)),
        ("minimatch", "GHSA-c859-jr93-m5j4", new(7, 4, 0), new(11, 0, 8)),
    ];

    private static List<(string Path, string Package, Version Version)> Copies()
    {
        using var lockFile = JsonDocument.Parse(File.ReadAllText(Repository.PathOf("web/package-lock.json")));
        var copies = new List<(string, string, Version)>();
        foreach (var entry in lockFile.RootElement.GetProperty("packages").EnumerateObject())
        {
            var at = entry.Name.LastIndexOf("node_modules/", StringComparison.Ordinal);
            if (at < 0)
            {
                continue; // the root project itself
            }
            var name = entry.Name[(at + "node_modules/".Length)..];
            if (_affected.Any(range => range.Package == name)
                && entry.Value.TryGetProperty("version", out var version))
            {
                copies.Add((entry.Name, name, ParseVersion(version.GetString()!)));
            }
        }
        return copies;
    }

    private static Version ParseVersion(string text)
    {
        var release = text.Split('-', '+')[0];
        return Version.Parse(release);
    }

    [Fact]
    public void No_copy_of_cross_spawn_or_minimatch_is_in_an_affected_range()
    {
        var copies = Copies();

        Assert.Contains(copies, copy => copy.Package == "cross-spawn");
        Assert.Contains(copies, copy => copy.Package == "minimatch");
        Assert.All(copies, copy =>
        {
            var hits = _affected.Where(range => range.Package == copy.Package && copy.Version >= range.From && copy.Version < range.To)
                .Select(range => range.Advisory).Distinct().ToList();
            Assert.True(hits.Count == 0, $"{copy.Path} {copy.Version} is affected by {string.Join(", ", hits)}");
        });
    }

    [Theory]
    [InlineData("7.0.6", true)]
    [InlineData("7.1.0", true)]
    [InlineData("7.1.1", false)]
    [InlineData("7.1.2", false)]
    [InlineData("6.0.7", true)]
    [InlineData("6.0.8", false)]
    public void The_cross_spawn_ranges_match_the_advisories(string version, bool affected) =>
        Assert.Equal(affected, _affected.Any(range => range.Package == "cross-spawn"
            && ParseVersion(version) >= range.From && ParseVersion(version) < range.To));

    [Theory]
    [InlineData("10.2.6", true)]
    [InlineData("11.0.7", true)]
    [InlineData("11.0.8", false)]
    [InlineData("11.0.10", false)]
    [InlineData("5.1.9", false)]
    [InlineData("3.1.5", false)]
    public void The_minimatch_ranges_match_the_advisories(string version, bool affected) =>
        Assert.Equal(affected, _affected.Any(range => range.Package == "minimatch"
            && ParseVersion(version) >= range.From && ParseVersion(version) < range.To));
}
