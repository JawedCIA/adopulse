using System.Text.RegularExpressions;

namespace AdoPulse.Architecture.Tests;

/// <summary>
/// F-092: the README says what is built today. Its Capabilities section has a row for every page of the sidebar
/// (read from web/src/app/areas.ts, so a new page needs a row) and one for Wall mode, and nothing calls the app
/// unreleased or its capabilities not yet available.
/// </summary>
public sealed partial class ReadmeCapabilitiesTests
{
    private static string Readme() => File.ReadAllText(Repository.PathOf("README.md"));

    private static List<string> SidebarPages() =>
        [.. AreaTitle().Matches(File.ReadAllText(Repository.PathOf("web/src/app/areas.ts"))).Select(match => match.Groups["title"].Value)];

    private static string Capabilities(string readme)
    {
        var start = readme.IndexOf("\n## Capabilities", StringComparison.Ordinal);
        Assert.True(start >= 0, "README has no Capabilities section");
        var end = readme.IndexOf("\n## ", start + 1, StringComparison.Ordinal);
        return end < 0 ? readme[start..] : readme[start..end];
    }

    [Fact]
    public void Capabilities_has_a_row_for_every_sidebar_page_and_the_wall()
    {
        var pages = SidebarPages();
        var capabilities = Capabilities(Readme());

        Assert.True(pages.Count >= 17, $"expected the sidebar's pages, found {pages.Count}");
        Assert.All([.. pages, "Wall mode"], page =>
            Assert.Contains($"| **{page}** |", capabilities, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("not yet available")]
    [InlineData("nothing below is released")]
    public void The_readme_does_not_call_built_pages_planned(string phrase) =>
        Assert.DoesNotContain(phrase, Readme(), StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex("""^\s*title: '(?<title>[^']+)',""", RegexOptions.Multiline)]
    private static partial Regex AreaTitle();
}
