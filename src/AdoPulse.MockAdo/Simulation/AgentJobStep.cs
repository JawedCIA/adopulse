using System.Collections.Immutable;
using System.Globalization;

namespace AdoPulse.MockAdo.Simulation;

/// <summary>
/// Agents and jobs, applied once per step in a fixed order:
/// 1. availability: agents go offline and come back, get disabled and re-enabled; an agent that
///    goes offline mid-job ends that job as abandoned;
/// 2. arrivals: new jobs at the collection's buildsPerHour, over its build definitions;
/// 3. lifecycle: due jobs finish with their planned outcome, then queued jobs go first-in first-out
///    to idle, enabled, online agents of their pool; a disabled agent finishes its job but takes no new one;
/// 4. trimming: each pool keeps its queued and running jobs and the most recent finished ones.
/// </summary>
public sealed class AgentJobStep : ISimulationStep
{
    public const int FinishedJobsKeptPerPool = 100;

    private const int MinOfflineMinutes = 5;
    private const int MaxOfflineMinutes = 60;
    private const int MinDisabledMinutes = 30;
    private const int MaxDisabledMinutes = 240;
    private const double PoissonChunk = 30;

    public SimulationState Apply(SimulationState state, SimulationRandom random)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(random);

        var counters = new Counters(state.NextRequestId, state.NextBuildId);
        var collections = ImmutableArray.CreateBuilder<CollectionState>(state.Collections.Length);
        foreach (var collection in state.Collections)
        {
            collections.Add(ApplyToCollection(collection, state.Now, state.StepDuration, random, counters));
        }

        return state with
        {
            Collections = collections.MoveToImmutable(),
            NextRequestId = counters.NextRequestId,
            NextBuildId = counters.NextBuildId,
        };
    }

    private static CollectionState ApplyToCollection(
        CollectionState collection, DateTimeOffset now, TimeSpan step, SimulationRandom random, Counters counters)
    {
        var settings = collection.Settings;
        var pools = collection.Pools.Select(pool => new PoolWork(pool)).ToArray();

        var offlineChance = PerStep(settings.AgentOfflineChancePerHour, step);
        var disableChance = PerStep(settings.AgentDisableChancePerHour, step);
        foreach (var pool in pools)
        {
            UpdateAvailability(pool, now, offlineChance, disableChance, random);
        }

        AddArrivals(collection, pools, now, step, random, counters);

        foreach (var pool in pools)
        {
            FinishDueJobs(pool, now);
            AssignQueuedJobs(pool, now);
            TrimFinishedJobs(pool);
        }

        return collection with { Pools = [.. pools.Select(pool => pool.ToState())] };
    }

    private static void UpdateAvailability(
        PoolWork pool, DateTimeOffset now, double offlineChance, double disableChance, SimulationRandom random)
    {
        for (var index = 0; index < pool.Agents.Count; index++)
        {
            var agent = pool.Agents[index];

            if (agent.Status == AgentStatus.Offline)
            {
                if (agent.OfflineUntil <= now)
                {
                    agent = agent with { Status = AgentStatus.Online, OfflineUntil = null, StatusChangedOn = now };
                }
            }
            else if (random.Chance(offlineChance))
            {
                if (agent.AssignedRequestId is long requestId)
                {
                    var abandoned = pool.Finish(requestId, now, JobOutcome.Abandoned);
                    agent = agent with { AssignedRequestId = null, LastCompletedRequest = abandoned };
                }
                var minutes = MinOfflineMinutes + random.Next(MaxOfflineMinutes - MinOfflineMinutes + 1);
                agent = agent with { Status = AgentStatus.Offline, StatusChangedOn = now, OfflineUntil = now.AddMinutes(minutes) };
            }

            if (!agent.Enabled)
            {
                if (agent.DisabledUntil <= now)
                {
                    agent = agent with { Enabled = true, DisabledUntil = null };
                }
            }
            else if (random.Chance(disableChance))
            {
                var minutes = MinDisabledMinutes + random.Next(MaxDisabledMinutes - MinDisabledMinutes + 1);
                agent = agent with { Enabled = false, DisabledUntil = now.AddMinutes(minutes) };
            }

            pool.Agents[index] = agent;
        }
    }

    private static void AddArrivals(
        CollectionState collection, PoolWork[] pools, DateTimeOffset now, TimeSpan step, SimulationRandom random, Counters counters)
    {
        if (collection.Definitions.IsEmpty)
        {
            return;
        }

        var settings = collection.Settings;
        var arrivals = Poisson(settings.BuildsPerHour * step.TotalHours, random);
        for (var i = 0; i < arrivals; i++)
        {
            var definition = collection.Definitions[random.Next(collection.Definitions.Length)];
            var pool = pools.First(candidate => candidate.Id == definition.PoolId);
            var minSeconds = settings.JobMinutes[0] * 60;
            var maxSeconds = settings.JobMinutes[1] * 60;
            var duration = TimeSpan.FromSeconds(minSeconds + random.Next(maxSeconds - minSeconds + 1));
            var outcome = PickOutcome(settings.Outcomes, random);
            var buildId = counters.NextBuildId++;

            pool.Jobs.Add(new JobRequestState(
                counters.NextRequestId++, pool.Id, definition.ProjectId, definition.Id, definition.Name, buildId,
                string.Create(CultureInfo.InvariantCulture, $"{now:yyyyMMdd}.{buildId}"),
                random.NextGuid(), random.NextGuid(), now, duration, outcome));
        }
    }

    private static void FinishDueJobs(PoolWork pool, DateTimeOffset now)
    {
        for (var index = 0; index < pool.Jobs.Count; index++)
        {
            var job = pool.Jobs[index];
            if (job.AssignTime is not { } assigned || job.FinishTime is not null || assigned + job.Duration > now)
            {
                continue;
            }

            var finished = job with { FinishTime = assigned + job.Duration, Result = job.PlannedOutcome };
            pool.Jobs[index] = finished;
            var agentIndex = pool.AgentIndex(job.AgentId!.Value);
            pool.Agents[agentIndex] = pool.Agents[agentIndex] with { AssignedRequestId = null, LastCompletedRequest = finished };
        }
    }

    private static void AssignQueuedJobs(PoolWork pool, DateTimeOffset now)
    {
        // Jobs are appended in request-id order with non-decreasing queue times, so list order is first-in first-out.
        var agentIndex = 0;
        for (var jobIndex = 0; jobIndex < pool.Jobs.Count; jobIndex++)
        {
            var job = pool.Jobs[jobIndex];
            if (job.AssignTime is not null)
            {
                continue;
            }

            while (agentIndex < pool.Agents.Count && !IsIdle(pool.Agents[agentIndex]))
            {
                agentIndex++;
            }
            if (agentIndex == pool.Agents.Count)
            {
                return;
            }

            var agent = pool.Agents[agentIndex];
            pool.Jobs[jobIndex] = job with { AssignTime = now, AgentId = agent.Id };
            pool.Agents[agentIndex] = agent with { AssignedRequestId = job.RequestId };
        }
    }

    private static bool IsIdle(AgentState agent) =>
        agent is { Status: AgentStatus.Online, Enabled: true, AssignedRequestId: null };

    private static void TrimFinishedJobs(PoolWork pool)
    {
        var finished = pool.Jobs.Count(job => job.FinishTime is not null);
        if (finished <= FinishedJobsKeptPerPool)
        {
            return;
        }

        var drop = pool.Jobs
            .Where(job => job.FinishTime is not null)
            .OrderBy(job => job.FinishTime)
            .ThenBy(job => job.RequestId)
            .Take(finished - FinishedJobsKeptPerPool)
            .Select(job => job.RequestId)
            .ToHashSet();
        pool.Jobs.RemoveAll(job => drop.Contains(job.RequestId));
    }

    /// <summary>Converts a chance per hour into the chance per step, so rates hold for any step length.</summary>
    private static double PerStep(double chancePerHour, TimeSpan step) =>
        chancePerHour >= 1 ? 1 : 1 - Math.Pow(1 - chancePerHour, step.TotalHours);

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

    internal static JobOutcome PickOutcome(OutcomeRates rates, SimulationRandom random)
    {
        var roll = random.NextDouble();
        if ((roll -= rates.Succeeded) < 0)
        {
            return JobOutcome.Succeeded;
        }
        if ((roll -= rates.PartiallySucceeded) < 0)
        {
            return JobOutcome.SucceededWithIssues;
        }
        return roll - rates.Failed < 0 ? JobOutcome.Failed : JobOutcome.Canceled;
    }

    private sealed class Counters(long nextRequestId, int nextBuildId)
    {
        public long NextRequestId { get; set; } = nextRequestId;

        public int NextBuildId { get; set; } = nextBuildId;
    }

    /// <summary>Mutable working copy of one pool for the duration of a step.</summary>
    private sealed class PoolWork(PoolState pool)
    {
        public int Id => pool.Id;

        public List<AgentState> Agents { get; } = [.. pool.Agents];

        public List<JobRequestState> Jobs { get; } = [.. pool.Jobs];

        public int AgentIndex(int agentId) => Agents.FindIndex(agent => agent.Id == agentId);

        public JobRequestState Finish(long requestId, DateTimeOffset now, JobOutcome outcome)
        {
            var index = Jobs.FindIndex(job => job.RequestId == requestId);
            var finished = Jobs[index] with { FinishTime = now, Result = outcome };
            Jobs[index] = finished;
            return finished;
        }

        public PoolState ToState() => pool with { Agents = [.. Agents], Jobs = [.. Jobs] };
    }
}
