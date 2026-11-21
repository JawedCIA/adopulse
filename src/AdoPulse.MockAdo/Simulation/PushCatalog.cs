namespace AdoPulse.MockAdo.Simulation;

/// <summary>A push to a repository (F-050): its id, when, by which mock user, into which repository.</summary>
public sealed record PushPlan(int Id, RepositoryState Repository, int User, DateTimeOffset Date);

/// <summary>
/// Pushes (F-050), computed on request from the seed and the simulated time, never stored, like pull requests. Each
/// collection takes <see cref="CollectionScenario.PushesPerHour"/> pushes across its repositories, ids rising with
/// time from <see cref="PullRequestCatalog.History"/> before the scenario started, each by one of the mock's users
/// (<see cref="WorkItemFactory.UserCount"/>), so the people who push are the people who change work items.
/// </summary>
public static class PushCatalog
{
    private const long PushSalt = 0x7075_7368; // "push"

    /// <summary>Every push of the collection made by the state's time, newest first.</summary>
    public static IReadOnlyList<PushPlan> AsOf(SimulationState state, CollectionState collection)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(collection);
        var rate = collection.Settings.PushesPerHour;
        if (rate <= 0 || collection.Projects.IsEmpty)
        {
            return [];
        }
        var origin = state.StartTime - PullRequestCatalog.History;
        var count = (int)Math.Floor((state.Now - origin).TotalHours * rate);
        var repositories = collection.Projects.SelectMany(PullRequestCatalog.Repositories).ToList();
        var hash = StableHash(collection.Name);
        var pushes = new List<PushPlan>(count);
        for (var id = count; id >= 1; id--)
        {
            var random = new SimulationRandom(((long)state.Seed << 32) ^ (hash * 31L) ^ (id * 2_654_435_761L) ^ PushSalt);
            // Ids run only up to the simulated time, so every push is in the past.
            var date = origin + TimeSpan.FromHours((id - 1 + random.NextDouble()) / rate);
            pushes.Add(new PushPlan(id, repositories[random.Next(repositories.Count)], 1 + random.Next(WorkItemFactory.UserCount), date));
        }
        return pushes;
    }

    private static long StableHash(string text)
    {
        long hash = 1_469_598_103_934_665_603;
        foreach (var character in text)
        {
            hash = (hash ^ char.ToUpperInvariant(character)) * 1_099_511_628_211;
        }
        return hash;
    }
}
