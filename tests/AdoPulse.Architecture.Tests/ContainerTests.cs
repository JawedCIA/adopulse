using System.Text.RegularExpressions;

namespace AdoPulse.Architecture.Tests;

/// <summary>
/// F-075: the container images and compose files. Every base image is pinned by digest; images run as a non-root user,
/// add nothing from the network, and declare no secret; AdoPulse's image never holds the mock; every compose service
/// runs with a read-only filesystem, all Linux capabilities dropped, and no privilege escalation; plain HTTP is published
/// on 127.0.0.1 only; secrets reach the containers as files, never as environment variables. Plain text checks.
/// </summary>
public sealed partial class ContainerTests
{
    private const string AppDockerfile = "deploy/container/Dockerfile";
    private const string MockDockerfile = "deploy/container/mock.Dockerfile";

    public static TheoryData<string> Dockerfiles() => [AppDockerfile, MockDockerfile];

    public static TheoryData<string> ComposeFiles() => ["compose.yaml", "compose.https.yaml", "compose.demo.yaml"];

    private static string[] Instructions(string path) =>
        [.. File.ReadAllLines(Repository.PathOf(path)).Select(line => line.Trim()).Where(line => line.Length > 0 && !line.StartsWith('#'))];

    [Theory]
    [MemberData(nameof(Dockerfiles))]
    public void Base_images_are_pinned_by_digest(string dockerfile)
    {
        var from = Instructions(dockerfile).Where(line => line.StartsWith("FROM ", StringComparison.Ordinal)).ToList();

        Assert.NotEmpty(from);
        Assert.All(from, line => Assert.Matches(PinnedImage(), line));
    }

    [Theory]
    [MemberData(nameof(Dockerfiles))]
    public void Images_run_as_a_non_root_user_and_add_nothing_from_the_network(string dockerfile)
    {
        var lines = Instructions(dockerfile);

        var user = Assert.Single(lines, line => line.StartsWith("USER ", StringComparison.Ordinal));
        Assert.Equal("USER 1654", user);
        Assert.Equal(lines.Length - 1, Array.IndexOf(lines, lines.Last(line => line.StartsWith("ENTRYPOINT ", StringComparison.Ordinal))));
        Assert.True(Array.IndexOf(lines, user) < Array.FindIndex(lines, line => line.StartsWith("ENTRYPOINT ", StringComparison.Ordinal)));
        Assert.DoesNotContain(lines, line => line.StartsWith("ADD ", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.StartsWith("RUN ", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => Regex.IsMatch(line, "https?://", RegexOptions.IgnoreCase) && !line.StartsWith("FROM ", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Dockerfiles))]
    public void Images_declare_no_secret(string dockerfile)
    {
        // ENV and ARG lines, and their continuation lines, never name a secret.
        Assert.DoesNotContain(Instructions(dockerfile), line => !line.StartsWith("FROM ", StringComparison.Ordinal) && SecretName().IsMatch(line));
    }

    [Fact]
    public void The_adopulse_image_checks_its_own_health_and_never_holds_the_mock()
    {
        var lines = Instructions(AppDockerfile);

        Assert.Contains(lines, line => line.Contains("CMD [\"dotnet\", \"/app/AdoPulse.Api.dll\", \"health\"]", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.Contains("MockAdo", StringComparison.Ordinal));
        Assert.DoesNotContain("AdoPulse.MockAdo", File.ReadAllText(Repository.PathOf("deploy/container/build.sh")).Split("Publishing the mock")[0], StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(ComposeFiles))]
    public void Every_compose_service_is_hardened(string compose)
    {
        var text = File.ReadAllText(Repository.PathOf(compose));
        var services = Services(text);

        if (compose == "compose.https.yaml")
        {
            // An overlay: it adds HTTPS to compose.yaml's adopulse service, which is hardened there.
            Assert.Equal(["adopulse"], services);
            return;
        }
        Assert.Contains("read_only: true", text, StringComparison.Ordinal);
        Assert.Contains("- ALL", text, StringComparison.Ordinal);
        Assert.Contains("- no-new-privileges:true", text, StringComparison.Ordinal);
        Assert.Equal(services.Count, Regex.Count(text, @"^    <<: \*hardening$", RegexOptions.Multiline));
        Assert.DoesNotContain("privileged", text, StringComparison.Ordinal);
        Assert.DoesNotContain("network_mode: host", text, StringComparison.Ordinal);
        Assert.DoesNotContain("docker.sock", text, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(ComposeFiles))]
    public void Plain_http_is_published_on_this_machine_only(string compose)
    {
        var published = Regex.Matches(File.ReadAllText(Repository.PathOf(compose)), "^      - \"(?<mapping>[^\"]+)\"$", RegexOptions.Multiline)
            .Select(match => match.Groups["mapping"].Value)
            .Where(mapping => mapping.Contains(':', StringComparison.Ordinal))
            .ToList();

        Assert.All(published.Where(mapping => mapping.EndsWith(":8080", StringComparison.Ordinal)),
            mapping => Assert.StartsWith("127.0.0.1:", mapping, StringComparison.Ordinal));
        Assert.All(published, mapping => Assert.True(mapping.EndsWith(":8080", StringComparison.Ordinal) || mapping.EndsWith(":8443", StringComparison.Ordinal), mapping));
    }

    [Theory]
    [MemberData(nameof(ComposeFiles))]
    public void Secrets_reach_the_containers_as_files_never_as_environment_variables(string compose)
    {
        var environment = Regex.Matches(File.ReadAllText(Repository.PathOf(compose)), @"^      (?<name>[A-Za-z_][A-Za-z0-9_]*):", RegexOptions.Multiline)
            .Select(match => match.Groups["name"].Value);

        Assert.DoesNotContain(environment, name => SecretName().IsMatch(name)
            && !name.EndsWith("Path", StringComparison.Ordinal) && !name.EndsWith("Directory", StringComparison.Ordinal));
    }

    [Fact]
    public void The_example_settings_hold_no_secret()
    {
        var names = File.ReadAllLines(Repository.PathOf(".env.example"))
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .Select(line => line.Split('=')[0]);

        Assert.DoesNotContain(names, name => SecretName().IsMatch(name));
    }

    [Fact]
    public void The_checks_find_an_unpinned_image_and_a_secret_name()
    {
        Assert.DoesNotMatch(PinnedImage(), "FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled");
        Assert.Matches(PinnedImage(), "FROM mcr.microsoft.com/dotnet/aspnet:10.0.15-noble-chiseled@sha256:" + new string('a', 64));
        Assert.Matches(SecretName(), "DataProtection__CertificatePassword");
        Assert.Matches(SecretName(), "MockAdo__Pat");
        Assert.DoesNotMatch(SecretName(), "ADOPULSE_HTTP_PORT");
        Assert.Equal(["migrate", "adopulse"], Services("services:\n  migrate:\n    image: x\n  adopulse:\n    image: x\nvolumes:\n  data:\n"));
    }

    private static List<string> Services(string compose)
    {
        // The lines after "services:" up to the next top-level key.
        var start = Regex.Match(compose, @"^services:\n", RegexOptions.Multiline);
        var block = compose[(start.Index + start.Length)..];
        var end = Regex.Match(block, @"^\S", RegexOptions.Multiline);
        block = end.Success ? block[..end.Index] : block;
        return [.. Regex.Matches(block, @"^  (?<name>[a-z][a-z0-9-]*):$", RegexOptions.Multiline).Select(match => match.Groups["name"].Value)];
    }

    [GeneratedRegex(@"^FROM [a-z0-9./-]+:[A-Za-z0-9._-]+@sha256:[0-9a-f]{64}( AS [a-z]+)?$")]
    private static partial Regex PinnedImage();

    [GeneratedRegex("password|secret|token|(^|_)pat($|_)|apikey|adminkey", RegexOptions.IgnoreCase)]
    private static partial Regex SecretName();
}
