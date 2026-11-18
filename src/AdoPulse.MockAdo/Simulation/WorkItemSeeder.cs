using System.Collections.Immutable;

namespace AdoPulse.MockAdo.Simulation;

/// <summary>
/// Generates each collection's work items when a scenario loads: <c>workItems.count</c> items created over
/// the past two years in id order, spread over the projects (the first project gets the most), with types and
/// states drawn from <see cref="WorkItemProcess"/>. Each item gets the history that leads to its state: created
/// in its type's first state, then one revision per state change, plus, for a share of items equal to
/// <c>attachmentRate</c>, one to three revisions that each add an attachment, all within 90 days of creation.
/// </summary>
public static class WorkItemSeeder
{
    public static readonly TimeSpan History = TimeSpan.FromDays(730);

    public static readonly TimeSpan ActivityWindow = TimeSpan.FromDays(90);

    public const int MaxSeededAttachments = 3;

    public static SimulationState Seed(SimulationState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var collections = state.Collections
            .Select((collection, index) => collection with
            {
                WorkItems = SeedCollection(collection, state.Now, WorkItemFactory.SeederRandom(state.Seed, index)),
            });
        return state with { Collections = [.. collections] };
    }

    private static WorkItemStore SeedCollection(CollectionState collection, DateTimeOffset now, SimulationRandom random)
    {
        var users = WorkItemFactory.Users(random);
        var settings = collection.Settings.WorkItems;
        var items = ImmutableList.CreateBuilder<WorkItemState>();
        var nextAttachmentId = 1;

        for (var index = 0; index < settings.Count; index++)
        {
            // One slot of the history per item, with a random point inside it, so ids rise with creation time.
            var offset = History * ((index + random.NextDouble()) / settings.Count);
            var created = WorkItemFactory.Milliseconds(now - History + offset);
            var project = WorkItemFactory.PickProject(collection.Projects, random);
            var type = WorkItemProcess.PickType(WorkItemProcess.For(settings, project.Name), random);
            var item = WorkItemFactory.Create(index + 1, project, type, created, random.Next(users.Length));

            var events = new List<string?>(type.StepsTo(WorkItemProcess.PickState(type, random)));
            var attachments = random.Chance(settings.AttachmentRate) ? 1 + random.Next(MaxSeededAttachments) : 0;
            for (var count = 0; count < attachments; count++)
            {
                events.Insert(random.Next(events.Count + 1), null);
            }

            var end = created + ActivityWindow < now ? created + ActivityWindow : now;
            var times = events
                .Select(_ => WorkItemFactory.Milliseconds(created + ((end - created) * random.NextDouble())))
                .Order()
                .ToList();
            for (var position = 0; position < events.Count; position++)
            {
                var time = times[position];
                var attachment = events[position] is null
                    ? WorkItemFactory.Attachment(nextAttachmentId++, time, random)
                    : null;
                item = item.Append(time, random.Next(users.Length), events[position], attachment);
            }
            items.Add(item);
        }

        return new WorkItemStore(items.ToImmutable(), users, nextAttachmentId);
    }
}
