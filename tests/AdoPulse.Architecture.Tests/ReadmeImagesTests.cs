using System.Text.RegularExpressions;

namespace AdoPulse.Architecture.Tests;

/// <summary>
/// F-092: the README's screenshot tour. Every image it shows has alt text and, unless it is a status badge, exists, and stays small (each under
/// 400 KB, docs/images under 8 MB together), every page and the wall are in it, and docs/SCREENSHOTS.md, which says
/// how to retake them, lists the same files.
/// </summary>
public sealed partial class ReadmeImagesTests
{
    private const long MaxImageBytes = 400 * 1024;
    private const long MaxTotalBytes = 8 * 1024 * 1024;

    /// <summary>One screenshot per page of the sidebar, then the wall's main screen and a focus scene.</summary>
    public static readonly TheoryData<string> TourImages =
    [
        "overview", "agents", "queue", "pipelines", "failures", "alerts",
        "work-items", "attachments", "tests", "pull-requests", "trends", "environments", "usage", "tasks",
        "platform", "access", "settings",
        "wall", "wall-scene",
    ];

    private static string Readme() => File.ReadAllText(Repository.PathOf("README.md"));

    private static List<(string Source, string Alt)> Images(string markdown) =>
    [
        .. HtmlImage().Matches(markdown).Select(match =>
            (match.Groups["src"].Value, AltOf(match.Value))),
        .. MarkdownImage().Matches(markdown).Select(match =>
            (match.Groups["src"].Value, match.Groups["alt"].Value)),
    ];

    private static string AltOf(string tag)
    {
        var alt = AltAttribute().Match(tag);
        return alt.Success ? alt.Groups["alt"].Value : "";
    }

    [Fact]
    public void Every_image_the_readme_shows_exists_with_alt_text()
    {
        var images = Images(Readme());

        Assert.NotEmpty(images);
        Assert.All(images, image =>
        {
            Assert.False(string.IsNullOrWhiteSpace(image.Alt), $"{image.Source} has no alt text");
            // Status badges come from GitHub; every other image is a file in the repository.
            if (!image.Source.StartsWith("https://", StringComparison.Ordinal))
            {
                Assert.True(File.Exists(Repository.PathOf(image.Source)), $"{image.Source} does not exist");
            }
        });
    }

    [Fact]
    public void Each_image_is_under_400_KB_and_all_are_under_8_MB()
    {
        var files = Directory.EnumerateFiles(Repository.PathOf("docs/images")).Select(path => new FileInfo(path)).ToList();

        Assert.All(files, file => Assert.True(file.Length <= MaxImageBytes, $"{file.Name} is {file.Length / 1024} KB"));
        Assert.True(files.Sum(file => file.Length) <= MaxTotalBytes, $"docs/images is {files.Sum(file => file.Length) / 1024} KB");
    }

    [Theory]
    [MemberData(nameof(TourImages))]
    public void The_tour_shows_every_page_and_the_wall(string page)
    {
        var source = $"docs/images/{page}.webp";

        Assert.Contains(Images(Readme()), image => image.Source == source);
        Assert.Contains(source, File.ReadAllText(Repository.PathOf("docs/SCREENSHOTS.md")), StringComparison.Ordinal);
    }

    [Fact]
    public void The_checks_find_html_and_markdown_images_and_a_missing_alt()
    {
        var images = Images("""<img alt="The wall" src="docs/images/wall.webp" width="900"> ![Agents](docs/images/agents.webp) <img src="docs/images/x.webp">""");

        Assert.Equal(
            [("docs/images/wall.webp", "The wall"), ("docs/images/x.webp", ""), ("docs/images/agents.webp", "Agents")],
            images);
    }

    [GeneratedRegex("""<img\b[^>]*\bsrc="(?<src>[^"]+)"[^>]*>""")]
    private static partial Regex HtmlImage();

    [GeneratedRegex("""\balt="(?<alt>[^"]*)""")]
    private static partial Regex AltAttribute();

    [GeneratedRegex("""!\[(?<alt>[^\]]*)\]\((?<src>[^)\s]+)\)""")]
    private static partial Regex MarkdownImage();
}
