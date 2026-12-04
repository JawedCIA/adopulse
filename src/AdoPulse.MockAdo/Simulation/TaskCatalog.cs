using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace AdoPulse.MockAdo.Simulation;

/// <summary>A task definition a timeline Task record refers to (F-085): the mock's own id, the task's name, and its version.</summary>
public sealed record TaskRef(Guid Id, string Name, string Version);

/// <summary>
/// The tasks a pipeline's timeline refers to (F-085), chosen from its definition id and name alone, so every run of a
/// pipeline uses the same ones. The task names are those of well-known Azure Pipelines tasks; the ids are the mock's own
/// (<c>a0f0000x-…</c>), never a real server's. Each pipeline belongs to a family by its id (.NET, Node, Java), and one in
/// four uses an older major version of its family's build tool, under the same task id. Every pipeline checks out with
/// Checkout. Initialize job and Finalize Job carry no reference: they are steps of the job itself.
/// </summary>
public static partial class TaskCatalog
{
    private static TaskRef Task(int number, string name, string version) =>
        new(Guid.Parse($"a0f0{number:x4}-0000-4000-8000-00000000{number:x4}"), name, version);

    private static readonly TaskRef _nuGet = Task(1, "NuGetCommand", "2.247.1");
    private static readonly TaskRef _dotNet = Task(2, "DotNetCoreCLI", "2.247.1");
    private static readonly TaskRef _dotNetOld = _dotNet with { Version = "1.238.0" };
    private static readonly TaskRef _vsTest = Task(3, "VSTest", "2.247.2");
    private static readonly TaskRef _publishBuild = Task(4, "PublishBuildArtifacts", "1.247.0");
    private static readonly TaskRef _npm = Task(5, "Npm", "1.247.1");
    private static readonly TaskRef _npmOld = _npm with { Version = "0.231.0" };
    private static readonly TaskRef _testResults = Task(6, "PublishTestResults", "2.247.1");
    private static readonly TaskRef _publishPipeline = Task(7, "PublishPipelineArtifact", "1.247.0");
    private static readonly TaskRef _maven = Task(8, "Maven", "4.247.0");
    private static readonly TaskRef _mavenOld = _maven with { Version = "3.242.0" };
    private static readonly TaskRef _copyFiles = Task(9, "CopyFiles", "2.247.0");
    private static readonly TaskRef _powerShell = Task(10, "PowerShell", "2.247.1");
    private static readonly TaskRef _bash = Task(11, "Bash", "3.247.0");
    private static readonly TaskRef _cmdLine = Task(12, "CmdLine", "2.247.0");
    private static readonly TaskRef _checkout = Task(13, "Checkout", "1.0.0");

    /// <summary>Every task and version the mock uses.</summary>
    public static readonly ImmutableArray<TaskRef> All =
    [
        _nuGet, _dotNet, _dotNetOld, _vsTest, _publishBuild, _npm, _npmOld, _testResults, _publishPipeline,
        _maven, _mavenOld, _copyFiles, _powerShell, _bash, _cmdLine, _checkout,
    ];

    [GeneratedRegex(@" \d+$")]
    private static partial Regex TrailingNumber();

    /// <summary>
    /// The references of a pipeline's tasks, in <see cref="BuildTimeline.TaskNames"/> order (null for a step with none).
    /// </summary>
    public static IReadOnlyList<TaskRef?> For(int definitionId, string definitionName)
    {
        ArgumentNullException.ThrowIfNull(definitionName);
        var kind = TrailingNumber().Replace(definitionName, "");
        bool Is(string candidate) => kind.EndsWith(" " + candidate, StringComparison.Ordinal);
        var older = definitionId % 4 == 0;
        var (restore, build, tests, publish) = (definitionId % 3) switch
        {
            0 => (_nuGet, older ? _dotNetOld : _dotNet, _vsTest, _publishBuild),
            1 => (older ? _npmOld : _npm, older ? _npmOld : _npm, _testResults, _publishPipeline),
            _ => (older ? _mavenOld : _maven, older ? _mavenOld : _maven, _testResults, _copyFiles),
        };
        if (Is("Docs"))
        {
            build = _powerShell;
        }
        if (Is("Deploy") || Is("Release"))
        {
            publish = _powerShell;
        }
        var test = Is("Security scan") ? _bash : TestRunCatalog.RunsTests(definitionName) ? tests : _cmdLine;
        return [null, _checkout, restore, build, test, publish, null];
    }
}
