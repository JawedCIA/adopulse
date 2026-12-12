using System.Diagnostics;

namespace AdoPulse.Architecture.Tests;

/// <summary>
/// F-075: deploy/container/images.sh, run by the package workflow on the runner. It refuses a bad version, repository,
/// or architecture before calling docker; builds both images for amd64 and arm64 with an archive of the AdoPulse image
/// per architecture; and pushes only a tag's version, combining the architectures, with latest only for a version
/// without a suffix. A stand-in docker records the calls, so no docker is needed.
/// </summary>
public sealed class ContainerImagesScriptTests : IDisposable
{
    private readonly string _artifacts = Directory.CreateTempSubdirectory("adopulse-images-").FullName;
    private readonly string _bin = Directory.CreateTempSubdirectory("adopulse-docker-").FullName;
    private string Calls => Path.Combine(_bin, "calls.txt");

    public ContainerImagesScriptTests()
    {
        // Records each call; `save -o <file>` writes the file and `save` alone writes to standard output.
        var docker = Path.Combine(_bin, "docker");
        File.WriteAllText(docker, """
            #!/usr/bin/env bash
            echo "$*" >> "$(dirname "$0")/calls.txt"
            if [[ "$1" == "save" && "$2" == "-o" ]]; then echo image > "$3"; elif [[ "$1" == "save" ]]; then echo image; fi
            exit 0
            """.Replace("\r\n", "\n", StringComparison.Ordinal));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(docker, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    public void Dispose()
    {
        Directory.Delete(_artifacts, recursive: true);
        Directory.Delete(_bin, recursive: true);
    }

    [Theory]
    [InlineData("build", "1.2", "ghcr.io/owner")]
    [InlineData("build", "v1.2.3", "ghcr.io/owner")]
    [InlineData("build", "1.2.3;id", "ghcr.io/owner")]
    [InlineData("build", "1.2.3", "owner")]
    [InlineData("build", "1.2.3", "ghcr.io/owner;id")]
    [InlineData("build", "1.2.3", "ghcr.io/../owner")]
    [InlineData("push", "1.2.3", "ghcr.io/owner/")]
    public void A_bad_version_or_repository_is_refused_before_docker_is_called(string command, string version, string repository)
    {
        var (code, _, error) = Run(command, version, repository);

        Assert.NotEqual(0, code);
        Assert.Matches("is not a version|is not an image repository", error);
        Assert.False(File.Exists(Calls));
    }

    [Fact]
    public void A_branch_build_is_never_pushed()
    {
        var (code, _, error) = Run("push", "0.0.0-421cca5", "ghcr.io/owner");

        Assert.NotEqual(0, code);
        Assert.Contains("only a tag's version is pushed", error, StringComparison.Ordinal);
        Assert.False(File.Exists(Calls));
    }

    [Theory]
    [InlineData("load", "x86")]
    [InlineData("smoke", "1.2.3", "ghcr.io/owner", "x86")]
    [InlineData("smoke", "1.2.3", "ghcr.io/owner", "amd64", "--no-scan")]
    [InlineData("build", "1.2.3")]
    [InlineData("deploy")]
    public void Unknown_architectures_and_usage_errors_are_refused(params string[] arguments)
    {
        var (code, _, error) = Run(arguments);

        Assert.NotEqual(0, code);
        Assert.StartsWith("images: ", error, StringComparison.Ordinal);
        Assert.False(File.Exists(Calls));
    }

    [Fact]
    public void Build_without_staged_contents_says_to_stage_them_first()
    {
        var (code, _, error) = Run("build", "1.2.3", "ghcr.io/owner");

        Assert.NotEqual(0, code);
        Assert.Contains("deploy/container/build.sh", error, StringComparison.Ordinal);
        Assert.False(File.Exists(Calls));
    }

    [Fact]
    public void Build_makes_both_images_for_both_architectures_and_an_archive_per_architecture()
    {
        Directory.CreateDirectory(Path.Combine(_artifacts, "container/adopulse/app"));
        Directory.CreateDirectory(Path.Combine(_artifacts, "container/mock/app"));

        var (code, _, error) = Run("build", "1.2.3", "ghcr.io/Owner");

        Assert.True(code == 0, error);
        var calls = File.ReadAllLines(Calls);
        foreach (var arch in new[] { "amd64", "arm64" })
        {
            Assert.Contains(calls, call => call.StartsWith("build ", StringComparison.Ordinal) && call.Contains($"--platform linux/{arch}", StringComparison.Ordinal)
                && call.Contains($"-t ghcr.io/owner/adopulse:1.2.3-{arch}", StringComparison.Ordinal));
            Assert.Contains(calls, call => call.StartsWith("build ", StringComparison.Ordinal) && call.Contains($"--platform linux/{arch}", StringComparison.Ordinal)
                && call.Contains($"-t ghcr.io/owner/adopulse-demo-mock:1.2.3-{arch}", StringComparison.Ordinal));
            Assert.True(File.Exists(Path.Combine(_artifacts, $"images/adopulse-{arch}.tar")));
            Assert.True(File.Exists(Path.Combine(_artifacts, $"images/adopulse-demo-mock-{arch}.tar")));
            var archive = Path.Combine(_artifacts, $"release/AdoPulse-1.2.3-docker-{arch}.tar.gz");
            Assert.True(File.Exists(archive));
            Assert.EndsWith($"  AdoPulse-1.2.3-docker-{arch}.tar.gz", File.ReadAllText(archive + ".sha256").TrimEnd(), StringComparison.Ordinal);
        }
        // Plain images without attestations: an attestation's blobs did not survive docker save and load, so the release
        // job's push failed with "unknown blob".
        Assert.All(calls.Where(call => call.StartsWith("build ", StringComparison.Ordinal)), call =>
        {
            Assert.Contains("--provenance=false", call, StringComparison.Ordinal);
            Assert.Contains("--sbom=false", call, StringComparison.Ordinal);
        });
        // The archive holds the image under the name compose uses, and only the AdoPulse image.
        Assert.Equal(2, calls.Count(call => call == "save ghcr.io/owner/adopulse:1.2.3"));
        Assert.DoesNotContain(calls, call => call.StartsWith("push", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("1.2.3", true)]
    [InlineData("2.0.0-rc.1", false)]
    public void Push_combines_the_architectures_and_tags_latest_only_without_a_suffix(string version, bool latest)
    {
        var (code, _, error) = Run("push", version, "ghcr.io/owner");

        Assert.True(code == 0, error);
        var calls = File.ReadAllLines(Calls);
        foreach (var image in new[] { "adopulse", "adopulse-demo-mock" })
        {
            Assert.Contains($"push -q ghcr.io/owner/{image}:{version}-amd64", calls);
            Assert.Contains($"push -q ghcr.io/owner/{image}:{version}-arm64", calls);
            var combine = Assert.Single(calls, call => call.StartsWith("buildx imagetools create", StringComparison.Ordinal) && call.Contains($"-t ghcr.io/owner/{image}:{version} ", StringComparison.Ordinal));
            Assert.EndsWith($"ghcr.io/owner/{image}:{version}-amd64 ghcr.io/owner/{image}:{version}-arm64", combine, StringComparison.Ordinal);
            Assert.Equal(latest, combine.Contains($"-t ghcr.io/owner/{image}:latest", StringComparison.Ordinal));
        }
    }

    private (int Code, string Output, string Error) Run(params string[] arguments)
    {
        var start = new ProcessStartInfo("bash")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Repository.Root,
        };
        start.ArgumentList.Add(Repository.PathOf("deploy/container/images.sh"));
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        start.Environment["ADOPULSE_ARTIFACTS"] = _artifacts;
        start.Environment["PATH"] = _bin + ":" + Environment.GetEnvironmentVariable("PATH");
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        process.WaitForExit();
        return (process.ExitCode, output.Result, error.Result);
    }
}
