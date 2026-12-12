using System.Text.RegularExpressions;

namespace AdoPulse.Architecture.Tests;

/// <summary>
/// F-082, F-083: the GitHub Actions workflows. The package workflow runs only by hand, builds in the dev container behind
/// the full gate, and writes only to a draft release from its own job. The CI workflow runs the full gate on every push
/// and on pull requests to main, only reads, and publishes nothing. Every workflow uses only GitHub's own actions,
/// pinned by commit, no secret but the built-in token, and never puts an expression inside a script (inputs and ref
/// names reach scripts through env:, so they cannot inject commands). F-075: the package workflow also builds the
/// container images behind the gate, checks them on amd64 and on the arm64 runner, and pushes them only from the
/// release job, with the docker CLI alone. Plain text checks: no YAML library.
/// </summary>
public sealed partial class WorkflowTests
{
    private const string PackageWorkflow = ".github/workflows/package.yml";
    private const string CiWorkflow = ".github/workflows/ci.yml";

    private static readonly string[] _allowedActions = ["actions/checkout", "actions/upload-artifact", "actions/download-artifact"];

    public static TheoryData<string> Workflows()
    {
        var folder = Repository.PathOf(".github/workflows");
        var data = new TheoryData<string>();
        foreach (var file in Directory.EnumerateFiles(folder).Where(file => file.EndsWith(".yml", StringComparison.Ordinal) || file.EndsWith(".yaml", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            data.Add(".github/workflows/" + Path.GetFileName(file));
        }
        return data;
    }

    [Fact]
    public void The_package_workflow_runs_only_when_started_by_hand()
    {
        var lines = Lines(PackageWorkflow);

        var triggers = Children(lines, lines.FindIndex(line => line.Text == "on:"));
        Assert.Equal(["workflow_dispatch"], triggers.Where(line => line.Indent == triggers[0].Indent).Select(line => Key(line.Text)));
        var inputs = Children(lines, lines.FindIndex(line => line.Text == "inputs:"));
        Assert.Equal(["release"], inputs.Where(line => line.Indent == inputs[0].Indent).Select(line => Key(line.Text)));
    }

    [Fact]
    public void The_package_workflow_builds_in_the_dev_container_behind_the_full_gate()
    {
        var steps = RunScripts(Lines(PackageWorkflow));

        var build = steps.FindIndex(script => script.Contains("docker compose -f compose.dev.yaml build dev", StringComparison.Ordinal));
        var gate = steps.FindIndex(script => script.Contains("run --rm -T dev ./verify.sh", StringComparison.Ordinal));
        var files = steps.FindIndex(script => script.Contains("./deploy/release-files.sh files", StringComparison.Ordinal));
        Assert.True(build >= 0 && build < gate && gate < files, "the image is built, then the gate runs, then the files are named");
        Assert.DoesNotContain("--quick", steps[gate], StringComparison.Ordinal);
        Assert.DoesNotContain("--offline", steps[gate], StringComparison.Ordinal);
        Assert.Contains(steps, script => script.Contains("./deploy/release-files.sh version", StringComparison.Ordinal));
        Assert.DoesNotContain("iis-win-x64", File.ReadAllText(Repository.PathOf(PackageWorkflow)), StringComparison.Ordinal);
    }

    [Fact]
    public void The_package_workflow_keeps_its_files_30_days_and_releases_only_drafts()
    {
        var text = File.ReadAllText(Repository.PathOf(PackageWorkflow));

        Assert.Contains("retention-days: 30", text, StringComparison.Ordinal);
        Assert.Contains("if-no-files-found: error", text, StringComparison.Ordinal);
        var releases = RunScripts(Lines(PackageWorkflow)).Where(script => script.Contains("gh release", StringComparison.Ordinal)).ToList();
        var release = Assert.Single(releases);
        Assert.Contains("gh release create", release, StringComparison.Ordinal);
        Assert.Contains("--draft", release, StringComparison.Ordinal);
        Assert.Contains("--verify-tag", release, StringComparison.Ordinal);
        Assert.DoesNotContain("--draft=false", release, StringComparison.Ordinal);
        Assert.DoesNotContain("gh release edit", release, StringComparison.Ordinal);
    }

    [Fact]
    public void The_package_workflow_reads_only_and_writes_contents_only_from_its_release_job()
    {
        var lines = Lines(PackageWorkflow);

        var blocks = lines.Select((line, index) => (line, index)).Where(item => Key(item.line.Text) == "permissions").ToList();
        Assert.Equal(2, blocks.Count);
        var (top, topIndex) = blocks[0];
        Assert.Equal(0, top.Indent);
        Assert.Equal(["contents: read"], Children(lines, topIndex).Select(line => line.Text));

        var (job, jobIndex) = blocks[1];
        Assert.Equal(["contents: write", "packages: write"], Children(lines, jobIndex).Select(line => line.Text));
        var owner = lines.Take(jobIndex).Last(line => line.Indent == 2);
        Assert.Equal("release:", owner.Text);
        Assert.Contains(Children(lines, lines.IndexOf(owner)), line => line.Text == "if: inputs.release");
    }

    [Fact]
    public void The_package_workflow_builds_and_checks_the_container_images_behind_the_gate()
    {
        var lines = Lines(PackageWorkflow);
        var build = Children(lines, lines.FindIndex(line => line.Text == "build:" && line.Indent == 2));
        var steps = RunScripts(build);

        int Step(string text) => steps.FindIndex(script => script.Contains(text, StringComparison.Ordinal));
        var gate = Step("run --rm -T dev ./verify.sh");
        var files = Step("./deploy/release-files.sh files");
        var stage = Step("run --rm -T dev ./deploy/container/build.sh");
        var writable = Step("run --rm -T dev chmod -R a+rwX artifacts");
        var images = Step("./deploy/container/images.sh build");
        var smoke = Step("./deploy/container/images.sh smoke \"$VERSION\" \"$REPOSITORY\" amd64");
        Assert.True(gate >= 0 && gate < files && files < stage && stage < writable && writable < images && images < smoke,
            "the gate runs, the packages are named, then the images are staged, the runner may write artifacts/, and the images are built and smoke tested");
        Assert.DoesNotContain("--skip-scan", steps[smoke], StringComparison.Ordinal);
        Assert.DoesNotContain(steps, script => script.Contains("docker push", StringComparison.Ordinal) || script.Contains("images.sh push", StringComparison.Ordinal));
        Assert.Contains(build, line => line.Text == "name: images-${{ steps.version.outputs.version }}");
    }

    [Fact]
    public void The_arm64_images_are_smoke_tested_on_the_arm64_runner_before_the_release()
    {
        var lines = Lines(PackageWorkflow);
        var check = Children(lines, lines.FindIndex(line => line.Text == "check-arm64:" && line.Indent == 2));
        var release = Children(lines, lines.FindIndex(line => line.Text == "release:" && line.Indent == 2));

        Assert.Contains(check, line => line.Text == "runs-on: ubuntu-24.04-arm");
        Assert.Contains(check, line => line.Text == "needs: build");
        var script = Assert.Single(RunScripts(check));
        Assert.Contains("./deploy/container/images.sh load arm64", script, StringComparison.Ordinal);
        Assert.Contains("./deploy/container/images.sh smoke \"$VERSION\" \"$REPOSITORY\" arm64", script, StringComparison.Ordinal);
        Assert.DoesNotContain(check, line => Key(line.Text) == "permissions");
        Assert.Contains(release, line => line.Text == "needs: [build, check-arm64]");
    }

    [Fact]
    public void Only_the_release_job_pushes_images_signing_in_with_the_built_in_token_on_standard_input()
    {
        var lines = Lines(PackageWorkflow);
        var release = Children(lines, lines.FindIndex(line => line.Text == "release:" && line.Indent == 2));

        var pushes = RunScripts(lines).Where(script => script.Contains("images.sh push", StringComparison.Ordinal)).ToList();
        var push = Assert.Single(pushes);
        Assert.Contains(push, RunScripts(release));
        Assert.Contains("docker login ghcr.io -u \"$ACTOR\" --password-stdin", push, StringComparison.Ordinal);
        Assert.DoesNotContain("-p ", push, StringComparison.Ordinal);
        Assert.DoesNotContain("--password ", push, StringComparison.Ordinal);
        Assert.True(push.IndexOf("docker login", StringComparison.Ordinal) < push.IndexOf("images.sh push", StringComparison.Ordinal));
        Assert.Contains("docker logout ghcr.io", push, StringComparison.Ordinal);
        Assert.Contains(release, line => line.Text == "GH_TOKEN: ${{ secrets.GITHUB_TOKEN }}");
        Assert.DoesNotContain(RunScripts(lines), script => script.Contains("docker push", StringComparison.Ordinal));
    }

    [Fact]
    public void The_ci_workflow_runs_on_every_push_and_on_pull_requests_to_main()
    {
        var lines = Lines(CiWorkflow);

        var triggers = Children(lines, lines.FindIndex(line => line.Text == "on:"));
        Assert.Equal(["push", "pull_request"], triggers.Where(line => line.Indent == triggers[0].Indent).Select(line => Key(line.Text)));
        Assert.Equal("push:", triggers[0].Text);
        Assert.Equal(["branches: [main]"], Children(triggers, triggers.FindIndex(line => line.Text == "pull_request:")).Select(line => line.Text));
        var concurrency = Children(lines, lines.FindIndex(line => line.Text == "concurrency:"));
        Assert.Contains(concurrency, line => line.Text == "cancel-in-progress: true");
    }

    [Fact]
    public void The_ci_workflow_runs_the_full_gate_in_the_dev_container_and_publishes_nothing()
    {
        var lines = Lines(CiWorkflow);
        var steps = RunScripts(lines);

        var build = steps.FindIndex(script => script.Contains("docker compose -f compose.dev.yaml build dev", StringComparison.Ordinal));
        var gate = steps.FindIndex(script => script.Contains("run --rm -T dev ./verify.sh", StringComparison.Ordinal));
        Assert.True(build >= 0 && build < gate, "the image is built, then the gate runs");
        Assert.DoesNotContain("--quick", steps[gate], StringComparison.Ordinal);
        Assert.DoesNotContain("--offline", steps[gate], StringComparison.Ordinal);
        var text = File.ReadAllText(Repository.PathOf(CiWorkflow));
        Assert.DoesNotContain("upload-artifact", text, StringComparison.Ordinal);
        Assert.DoesNotContain("gh release", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_ci_workflow_only_reads_and_uses_only_checkout()
    {
        var lines = Lines(CiWorkflow);

        var blocks = lines.Select((line, index) => (line, index)).Where(item => Key(item.line.Text) == "permissions").ToList();
        var (top, topIndex) = Assert.Single(blocks);
        Assert.Equal(0, top.Indent);
        Assert.Equal(["contents: read"], Children(lines, topIndex).Select(line => line.Text));
        Assert.DoesNotContain(lines, line => line.Text.EndsWith(": write", StringComparison.Ordinal));
        var uses = lines.Where(line => Key(line.Text.TrimStart('-', ' ')) == "uses").Select(line => Value(line.Text.TrimStart('-', ' ')));
        Assert.All(uses, use => Assert.StartsWith("actions/checkout@", use, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("ci.yml", "CI")]
    [InlineData("package.yml", "Package")]
    public void The_readme_shows_a_status_badge_for_each_workflow(string file, string label)
    {
        var readme = File.ReadAllText(Repository.PathOf("README.md"));
        var workflows = "https://github.com/JawedCIA/adopulse/actions/workflows/" + file;

        Assert.True(File.Exists(Repository.PathOf(".github/workflows/" + file)), $"{file} is missing");
        Assert.Contains($"<a href=\"{workflows}\"><img alt=\"{label} status\" src=\"{workflows}/badge.svg", readme, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Workflows))]
    public void Every_action_is_githubs_own_and_pinned_by_full_commit(string workflow)
    {
        var uses = Lines(workflow).Where(line => Key(line.Text.TrimStart('-', ' ')) == "uses").Select(line => Value(line.Text.TrimStart('-', ' '))).ToList();

        Assert.NotEmpty(uses);
        Assert.All(uses, use =>
        {
            var match = PinnedAction().Match(use);
            Assert.True(match.Success, $"'{use}' is not an action pinned by a full commit SHA");
            Assert.Contains(match.Groups["name"].Value, _allowedActions);
        });
    }

    [Theory]
    [MemberData(nameof(Workflows))]
    public void No_secret_is_used_but_the_built_in_token(string workflow)
    {
        var text = File.ReadAllText(Repository.PathOf(workflow));

        Assert.All(SecretUse().Matches(text), match => Assert.Equal("GITHUB_TOKEN", match.Groups["name"].Value));
        Assert.DoesNotContain("write-all", text, StringComparison.Ordinal);
        Assert.DoesNotContain("pull_request_target", text, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Workflows))]
    public void Scripts_never_hold_an_expression(string workflow)
    {
        Assert.All(RunScripts(Lines(workflow)), script => Assert.DoesNotContain("${{", script, StringComparison.Ordinal));
    }

    [Fact]
    public void The_checks_find_an_expression_inside_a_script()
    {
        var lines = Parse(
            """
            jobs:
              build:
                steps:
                  - name: Echo
                    run: |
                      echo "${{ github.ref_name }}"
                  - run: echo ok
            """);

        var scripts = RunScripts(lines);

        Assert.Equal(2, scripts.Count);
        Assert.Contains("${{", scripts[0], StringComparison.Ordinal);
    }

    private sealed record Line(int Indent, string Text);

    private static List<Line> Lines(string workflow) => Parse(File.ReadAllText(Repository.PathOf(workflow)));

    /// <summary>Non-blank, non-comment lines with their indentation.</summary>
    private static List<Line> Parse(string text) =>
        [.. text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')
            .Where(line => line.Trim().Length > 0 && !line.TrimStart().StartsWith('#'))
            .Select(line => new Line(line.Length - line.TrimStart().Length, line.Trim()))];

    /// <summary>The lines nested under the line at <paramref name="index"/>.</summary>
    private static List<Line> Children(List<Line> lines, int index)
    {
        Assert.True(index >= 0, "the block is missing");
        var indent = lines[index].Indent;
        return [.. lines.Skip(index + 1).TakeWhile(line => line.Indent > indent)];
    }

    /// <summary>Every run: script, one-line or block, as one string.</summary>
    private static List<string> RunScripts(List<Line> lines)
    {
        var scripts = new List<string>();
        for (var i = 0; i < lines.Count; i++)
        {
            var text = lines[i].Text.TrimStart('-', ' ');
            if (Key(text) != "run")
            {
                continue;
            }
            var value = Value(text);
            scripts.Add(value is "|" or ">" or "|-" or ">-"
                ? string.Join('\n', lines.Skip(i + 1).TakeWhile(line => line.Indent > lines[i].Indent + (lines[i].Text.StartsWith('-') ? 2 : 0)).Select(line => line.Text))
                : value);
        }
        return scripts;
    }

    private static string Key(string text) => text.Split(':', 2)[0].Trim();

    private static string Value(string text) => text.Split(':', 2) is [_, var value] ? value.Split(" #", 2)[0].Trim() : "";

    [GeneratedRegex(@"^(?<name>[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+)@[0-9a-f]{40}$")]
    private static partial Regex PinnedAction();

    [GeneratedRegex(@"secrets\.(?<name>[A-Za-z0-9_]+)")]
    private static partial Regex SecretUse();
}
