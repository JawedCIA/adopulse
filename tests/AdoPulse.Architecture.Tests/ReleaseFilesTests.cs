using System.Diagnostics;
using System.Security.Cryptography;

namespace AdoPulse.Architecture.Tests;

/// <summary>
/// F-082: deploy/release-files.sh, run by the package workflow. `version` turns the tag or branch into the package
/// version (a tag must be [v]X.Y.Z[-suffix]) and refuses a release from a branch; `files` names each target's package
/// with that version and writes its .sha256 beside it. The targets come from deploy/package-targets, which the gate
/// also builds from.
/// </summary>
public sealed class ReleaseFilesTests : IDisposable
{
    private const string Commit = "421cca5b0e3cca0a90280c4a3ef2f00e76dd73ab";
    private readonly string _artifacts = Directory.CreateTempSubdirectory("adopulse-release-").FullName;

    public void Dispose() => Directory.Delete(_artifacts, recursive: true);

    [Theory]
    [InlineData("tag", "v1.2.3", "1.2.3")]
    [InlineData("tag", "1.2.3", "1.2.3")]
    [InlineData("tag", "v2.0.0-rc.1", "2.0.0-rc.1")]
    [InlineData("branch", "main", "0.0.0-421cca5")]
    [InlineData("branch", "feat/F-082-$(id)", "0.0.0-421cca5")]
    public void A_tag_gives_its_version_and_a_branch_the_short_commit(string refType, string refName, string expected)
    {
        var (code, output, _) = Run("version", refType, refName, Commit, "false");

        Assert.Equal(0, code);
        Assert.Equal(expected, output.Trim());
    }

    [Theory]
    [InlineData("1.2")]
    [InlineData("v1.2.3.4")]
    [InlineData("latest")]
    [InlineData("v1.2.3-")]
    [InlineData("v1.2.3;id")]
    [InlineData("v1.2.3 ")]
    [InlineData("v1.2.3-rc/1")]
    public void A_tag_that_is_not_a_version_is_refused_before_building(string tag)
    {
        var (code, output, error) = Run("version", "tag", tag, Commit, "false");

        Assert.NotEqual(0, code);
        Assert.Empty(output);
        Assert.Contains("is not a version", error, StringComparison.Ordinal);
    }

    [Fact]
    public void A_release_from_a_branch_is_refused_at_once()
    {
        var (code, output, error) = Run("version", "branch", "main", Commit, "true");

        Assert.NotEqual(0, code);
        Assert.Empty(output);
        Assert.Contains("only from a tag", error, StringComparison.Ordinal);
    }

    [Fact]
    public void A_release_from_a_tag_is_allowed()
    {
        var (code, output, _) = Run("version", "tag", "v1.0.0", Commit, "true");

        Assert.Equal(0, code);
        Assert.Equal("1.0.0", output.Trim());
    }

    [Fact]
    public void An_unknown_ref_type_or_a_short_commit_is_refused()
    {
        Assert.NotEqual(0, Run("version", "pull", "main", Commit, "false").Code);
        Assert.NotEqual(0, Run("version", "branch", "main", "421cca5", "false").Code);
    }

    [Fact]
    public void Each_target_package_is_named_with_the_version_and_gets_a_checksum()
    {
        var content = "not really a zip"u8.ToArray();
        File.WriteAllBytes(Path.Combine(_artifacts, "AdoPulse-iis-win-x64.zip"), content);

        var (code, _, error) = Run("files", "1.2.3");

        Assert.True(code == 0, error);
        var zip = Path.Combine(_artifacts, "release", "AdoPulse-1.2.3-iis-win-x64.zip");
        Assert.Equal(content, File.ReadAllBytes(zip));
        var hash = Convert.ToHexStringLower(SHA256.HashData(content));
        Assert.Equal($"{hash}  AdoPulse-1.2.3-iis-win-x64.zip\n", File.ReadAllText(zip + ".sha256"));
        Assert.Equal(2, Directory.GetFiles(Path.Combine(_artifacts, "release")).Length);
    }

    [Fact]
    public void A_missing_target_package_fails()
    {
        var (code, _, error) = Run("files", "1.2.3");

        Assert.NotEqual(0, code);
        Assert.Contains("AdoPulse-iis-win-x64.zip", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Files_refuses_a_version_it_did_not_make()
    {
        File.WriteAllBytes(Path.Combine(_artifacts, "AdoPulse-iis-win-x64.zip"), [1]);

        Assert.NotEqual(0, Run("files", "../1.2.3").Code);
    }

    [Fact]
    public void Every_listed_target_has_its_package_script_and_the_gate_builds_from_the_list()
    {
        var targets = File.ReadAllLines(Repository.PathOf("deploy/package-targets"))
            .Where(line => line.Trim().Length > 0 && !line.StartsWith('#'))
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .ToList();

        Assert.Contains(targets, target => target[0] == "iis-win-x64");
        Assert.All(targets, target =>
        {
            Assert.Equal(3, target.Length);
            Assert.True(File.Exists(Repository.PathOf(target[1])), $"{target[1]} is missing");
            Assert.StartsWith("artifacts/", target[2], StringComparison.Ordinal);
        });
        Assert.Contains("deploy/package-targets", File.ReadAllText(Repository.PathOf("verify.sh")), StringComparison.Ordinal);
    }

    private (int Code, string Output, string Error) Run(params string[] arguments)
    {
        var start = new ProcessStartInfo("bash")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Repository.Root,
        };
        start.ArgumentList.Add(Repository.PathOf("deploy/release-files.sh"));
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        start.Environment["ADOPULSE_ARTIFACTS"] = _artifacts;
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        process.WaitForExit();
        return (process.ExitCode, output.Result, error.Result);
    }
}
