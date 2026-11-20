using System.Collections.Immutable;

namespace AdoPulse.MockAdo.Simulation;

/// <summary>A Git repository of a project (F-043): the project's own name plus a few suffixed ones.</summary>
public sealed record RepositoryState(Guid Id, string Name, ProjectState Project);

/// <summary>A reviewer and the vote they cast at a share of the pull request's life (F-043).</summary>
public sealed record ReviewerPlan(int User, bool Required, int Vote, double At);

/// <summary>
/// One pull request's whole life, decided when it is opened: when, where, by whom, how long it stays open, how it
/// ends (completed, abandoned, or left open), whether it is a draft or has conflicts, and its reviewers' votes.
/// </summary>
public sealed record PullRequestPlan(
    int Id, RepositoryState Repository, string Title, int Author, DateTimeOffset Created, TimeSpan Lifetime,
    string Outcome, bool Draft, bool Conflicts, ImmutableArray<ReviewerPlan> Reviewers);

/// <summary>A pull request as it stands at a moment: its status, when it closed, and the votes cast so far.</summary>
public sealed record PullRequestView(PullRequestPlan Plan, string Status, DateTimeOffset? Closed, IReadOnlyList<(ReviewerPlan Reviewer, int Vote)> Votes);

/// <summary>
/// Pull requests (F-043), computed on request from the seed and the simulated time, never stored, so every read
/// agrees. Each collection opens <see cref="CollectionScenario.PullRequestsPerHour"/> pull requests, ids rising with
/// time, from <see cref="History"/> before the scenario started. A pull request's life comes from its own random
/// sequence: a repository of a project, a title, a lifetime of 2 hours to 20 days, an outcome (about 85% completed,
/// 10% abandoned, the rest left open for 20 to 100 days and then abandoned, as a cleanup would), about 10% drafts
/// and 8% with merge conflicts, and one to three reviewers who vote over its life (approvals for completed ones,
/// rejections or waiting for author among the others).
/// </summary>
public static class PullRequestCatalog
{
    public static readonly TimeSpan History = TimeSpan.FromDays(120);

    public const string Completed = "completed";
    public const string Abandoned = "abandoned";
    public const string Active = "active";
    private const string StaysOpen = "open";

    private static readonly string[] _suffixes = ["api", "web", "infra"];
    private static readonly string[] _verbs = ["Add", "Fix", "Refactor", "Update", "Remove", "Speed up", "Document", "Harden"];
    private static readonly string[] _things =
        ["retry to orders sync", "null check in billing export", "cache warm-up", "login redirect", "search paging", "report filters",
         "file upload limits", "payment webhooks", "user settings page", "build scripts", "logging", "health checks"];

    private const long RepositorySalt = 0x7265_706f; // "repo"
    private const long PullRequestSalt = 0x7075_6c6c; // "pull"

    /// <summary>The project's repositories: two to four, the first named after the project.</summary>
    public static IReadOnlyList<RepositoryState> Repositories(ProjectState project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var random = Random(project.Id, RepositorySalt);
        var count = 2 + random.Next(3);
        return [.. Enumerable.Range(0, count).Select(index =>
            new RepositoryState(random.NextGuid(), index == 0 ? project.Name : $"{project.Name}-{_suffixes[index - 1]}", project))];
    }

    /// <summary>Every pull request of the collection opened by the state's time, newest first, as it stands then.</summary>
    public static IReadOnlyList<PullRequestView> AsOf(SimulationState state, CollectionState collection)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(collection);
        var rate = collection.Settings.PullRequestsPerHour;
        if (rate <= 0 || collection.Projects.IsEmpty)
        {
            return [];
        }
        var origin = state.StartTime - History;
        var count = (int)Math.Floor((state.Now - origin).TotalHours * rate);
        var repositories = collection.Projects.SelectMany(Repositories).ToList();
        var views = new List<PullRequestView>(count);
        for (var id = count; id >= 1; id--)
        {
            var plan = Plan(state.Seed, collection.Name, id, origin, rate, repositories);
            if (plan.Created <= state.Now)
            {
                views.Add(View(plan, state.Now));
            }
        }
        return views;
    }

    private static PullRequestPlan Plan(int seed, string collection, int id, DateTimeOffset origin, double rate, List<RepositoryState> repositories)
    {
        var random = new SimulationRandom(((long)seed << 32) ^ (StableHash(collection) * 31L) ^ (id * 2_654_435_761L) ^ PullRequestSalt);
        var created = origin + TimeSpan.FromHours((id - 1 + random.NextDouble()) / rate);
        var repository = repositories[random.Next(repositories.Count)];
        var title = $"{_verbs[random.Next(_verbs.Length)]} {_things[random.Next(_things.Length)]}";
        var lifetime = TimeSpan.FromHours(Math.Exp(Math.Log(2) + random.NextDouble() * (Math.Log(480) - Math.Log(2))));
        var draft = random.Chance(0.10);
        var roll = random.NextDouble();
        var outcome = draft && random.Chance(0.5) ? StaysOpen : roll < 0.85 ? Completed : roll < 0.95 ? Abandoned : StaysOpen;
        if (outcome == StaysOpen)
        {
            // Left open for long, then abandoned by a cleanup.
            lifetime = TimeSpan.FromDays(20 + random.NextDouble() * 80);
        }
        var conflicts = random.Chance(0.08);
        var reviewers = ImmutableArray.CreateBuilder<ReviewerPlan>();
        var reviewerCount = 1 + random.Next(3);
        for (var index = 0; index < reviewerCount; index++)
        {
            var vote = outcome switch
            {
                Completed => random.Chance(0.75) ? 10 : random.Chance(0.6) ? 5 : 0,
                Abandoned => random.Chance(0.4) ? -10 : random.Chance(0.5) ? -5 : 0,
                _ => random.Chance(0.3) ? 0 : random.Chance(0.5) ? -5 : random.Chance(0.5) ? 10 : -10,
            };
            reviewers.Add(new ReviewerPlan(1 + random.Next(40), Required: index == 0 && random.Chance(0.6), vote, At: 0.2 + random.NextDouble() * 0.75));
        }
        return new PullRequestPlan(id, repository, title, 1 + random.Next(40), created, lifetime, outcome, draft, conflicts, reviewers.ToImmutable());
    }

    private static PullRequestView View(PullRequestPlan plan, DateTimeOffset now)
    {
        var closes = plan.Created + plan.Lifetime;
        var closed = closes <= now;
        // A pull request left open gets its votes over the first week; the others over their life.
        var span = plan.Outcome == StaysOpen ? TimeSpan.FromDays(7) : plan.Lifetime;
        var votes = plan.Reviewers
            .Select(reviewer => (reviewer, Vote: plan.Created + span * reviewer.At <= now && reviewer.Vote != 0 ? reviewer.Vote : 0))
            .ToList();
        return new PullRequestView(plan, closed ? (plan.Outcome == StaysOpen ? Abandoned : plan.Outcome) : Active, closed ? closes : null, votes);
    }

    private static SimulationRandom Random(Guid id, long salt)
    {
        var bytes = id.ToByteArray();
        return new SimulationRandom(BitConverter.ToInt64(bytes, 0) ^ BitConverter.ToInt64(bytes, 8) ^ salt);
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
