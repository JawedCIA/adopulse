namespace AdoPulse.MockAdo.Simulation;

/// <summary>
/// Work items over time, once per step and per collection (F-014):
/// 1. creations: new work items at <c>workItems.createdPerHour</c> (Poisson), in their type's first state;
/// 2. changes: <c>workItems.changesPerHour</c> (Poisson) changes to recent work items (the newest fifth, at
///    least 50); each adds an attachment with chance <c>attachmentRate</c>, otherwise moves the item one state
///    forward, and does nothing to an item that is already finished.
/// Draws from its own stream derived from the seed and step number, so it is deterministic and leaves the
/// engine's shared random source alone. A step with nothing to do returns the state unchanged.
/// </summary>
public sealed class WorkItemStep : ISimulationStep
{
    public const int MinRecentWindow = 50;

    private const double PoissonChunk = 30;

    public SimulationState Apply(SimulationState state, SimulationRandom random)
    {
        ArgumentNullException.ThrowIfNull(state);

        var stepRandom = WorkItemFactory.StepRandom(state.Seed, state.Step);
        var collections = state.Collections;
        for (var index = 0; index < collections.Length; index++)
        {
            var updated = ApplyToCollection(collections[index], state.Now, state.StepDuration, stepRandom);
            if (!ReferenceEquals(updated, collections[index]))
            {
                collections = collections.SetItem(index, updated);
            }
        }
        return collections == state.Collections ? state : state with { Collections = collections };
    }

    private static CollectionState ApplyToCollection(CollectionState collection, DateTimeOffset now, TimeSpan step, SimulationRandom random)
    {
        var settings = collection.Settings.WorkItems;
        var store = collection.WorkItems;
        var creations = Poisson(settings.CreatedPerHour * step.TotalHours, random);
        var changes = Poisson(settings.ChangesPerHour * step.TotalHours, random);
        if ((creations == 0 && changes == 0) || store.Users.IsEmpty || collection.Projects.IsEmpty)
        {
            return collection;
        }

        var items = store.Items.ToBuilder();
        var nextAttachmentId = store.NextAttachmentId;
        for (var count = 0; count < creations; count++)
        {
            var project = WorkItemFactory.PickProject(collection.Projects, random);
            var type = WorkItemProcess.PickType(WorkItemProcess.For(settings, project.Name), random);
            items.Add(WorkItemFactory.Create(items.Count + 1, project, type, now, random.Next(store.Users.Length)));
        }

        for (var count = 0; count < changes && items.Count > 0; count++)
        {
            var window = Math.Min(items.Count, Math.Max(MinRecentWindow, items.Count / 5));
            var index = items.Count - 1 - random.Next(window);
            var item = items[index];
            var user = random.Next(store.Users.Length);
            if (random.Chance(settings.AttachmentRate))
            {
                items[index] = item.Append(now, user, null, WorkItemFactory.Attachment(nextAttachmentId++, now, random));
            }
            else if (WorkItemProcess.Find(WorkItemProcess.For(settings, item.ProjectName), item.Type).Next(item.State) is { } next)
            {
                items[index] = item.Append(now, user, next, null);
            }
        }

        return collection with { WorkItems = store with { Items = items.ToImmutable(), NextAttachmentId = nextAttachmentId } };
    }

    /// <summary>Poisson-distributed count (Knuth), taken in chunks so large means stay exact.</summary>
    private static int Poisson(double mean, SimulationRandom random)
    {
        var count = 0;
        while (mean > 0)
        {
            var chunk = Math.Min(mean, PoissonChunk);
            mean -= chunk;
            var limit = Math.Exp(-chunk);
            var product = random.NextDouble();
            while (product > limit)
            {
                count++;
                product *= random.NextDouble();
            }
        }
        return count;
    }
}
