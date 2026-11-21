using System.Collections.Immutable;
using System.Globalization;

namespace AdoPulse.MockAdo.Simulation;

/// <summary>
/// Shared pieces of work item generation, used by the seeder and the step. Work items draw from their own
/// random streams, derived from the scenario seed (and the step number), not from the engine's shared source:
/// that keeps them deterministic without shifting the sequences other steps draw from.
/// </summary>
internal static class WorkItemFactory
{
    public const int UserCount = 12;

    /// <summary>Microsoft Learn (work tracking limits): the default maximum attachment size on Azure DevOps Server is 4 MB.</summary>
    private const int MaxAttachmentBytes = 4 * 1024 * 1024;

    private const ulong SeedMultiplier = 0x9E3779B97F4A7C15UL;
    private const ulong StepMultiplier = 0xD1B54A32D192ED03UL;
    private const ulong SeederSalt = 0x5EED_0000_0000_0F14UL;
    private const ulong StepSalt = 0x57E9_0000_0000_0F14UL;

    private static readonly string[] _attachmentNames =
        ["screenshot.png", "repro-steps.txt", "build.log", "design-notes.pdf", "test-results.trx", "Book1.xlsx", "diagram.png", "trace.zip"];

    public static SimulationRandom SeederRandom(int seed, int collectionIndex) =>
        new(unchecked((long)(((ulong)seed * SeedMultiplier) ^ ((ulong)collectionIndex * StepMultiplier) ^ SeederSalt)));

    public static SimulationRandom StepRandom(int seed, long step) =>
        new(unchecked((long)(((ulong)seed * SeedMultiplier) ^ ((ulong)step * StepMultiplier) ^ StepSalt)));

    public static ImmutableArray<WorkItemUser> Users(SimulationRandom random)
    {
        var users = ImmutableArray.CreateBuilder<WorkItemUser>(UserCount);
        for (var number = 1; number <= UserCount; number++)
        {
            var suffix = number.ToString("00", CultureInfo.InvariantCulture);
            // The draw keeps every later random value where it was; the id is the mock's shared identity (F-050).
            _ = random.NextGuid();
            users.Add(new WorkItemUser(MockIdentity.Id(number), MockIdentity.DisplayName(number), MockIdentity.UniqueName(number)));
        }
        return users.MoveToImmutable();
    }

    /// <summary>Projects weighted 1, 1/2, 1/3, ...: the first project of a collection holds the most work, as real ones tend to.</summary>
    public static ProjectState PickProject(ImmutableArray<ProjectState> projects, SimulationRandom random)
    {
        var total = 0.0;
        for (var index = 0; index < projects.Length; index++)
        {
            total += 1.0 / (index + 1);
        }
        var ticket = random.NextDouble() * total;
        for (var index = 0; index < projects.Length; index++)
        {
            ticket -= 1.0 / (index + 1);
            if (ticket < 0)
            {
                return projects[index];
            }
        }
        return projects[^1];
    }

    public static WorkItemState Create(int id, ProjectState project, WorkItemType type, DateTimeOffset createdDate, int userIndex) =>
        new(id, project.Id, project.Name, type.Name, string.Create(CultureInfo.InvariantCulture, $"{type.Name} {id}"),
            [new WorkItemRevision(1, createdDate, userIndex, type.FirstState, null)]);

    public static WorkItemAttachment Attachment(int id, DateTimeOffset addedAt, SimulationRandom random)
    {
        var name = _attachmentNames[random.Next(_attachmentNames.Length)];
        var size = 1024 + random.Next(MaxAttachmentBytes - 1024);
        var uploaded = addedAt.AddSeconds(-(1 + random.Next(120)));
        var modified = uploaded.AddMinutes(-random.Next(90 * 24 * 60));
        return new WorkItemAttachment(id, random.NextGuid(), name, size, uploaded, modified);
    }

    /// <summary>Times are kept to whole milliseconds, like the dates in the Learn samples.</summary>
    public static DateTimeOffset Milliseconds(DateTimeOffset time) =>
        new(time.Ticks - (time.Ticks % TimeSpan.TicksPerMillisecond), time.Offset);
}
