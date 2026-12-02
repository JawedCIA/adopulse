using AdoPulse.Api.Live;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Tests.Live;

/// <summary>F-026 criterion 2: one dataChanged message per finished collector run, to that connection's group, never repeated.</summary>
[Trait("Category", "Integration")]
public sealed class LiveChangeWatcherTests : IDisposable
{
    private static readonly DateTimeOffset _start = new(2026, 11, 24, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid _first = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly Guid _second = Guid.Parse("bbbbbbbb-0000-4000-8000-000000000002");

    private readonly TestClock _clock = new(_start);
    private readonly TestApi _api = new();
    private readonly FakeHubContext _hub = new();
    private readonly LiveChangeWatcher _watcher;

    public LiveChangeWatcherTests() =>
        _watcher = new LiveChangeWatcher(
            _api.Factory.Services.GetRequiredService<IServiceScopeFactory>(), _hub,
            Options.Create(new LiveOptions()), _clock, NullLogger<LiveChangeWatcher>.Instance);

    public void Dispose()
    {
        _watcher.Dispose();
        _api.Dispose();
    }

    [Fact]
    public async Task Each_finished_run_is_sent_once_to_its_connections_group()
    {
        await StoreAsync(
            Run(_first, "agents", finishedAfterSeconds: 2),
            Run(_second, "builds", finishedAfterSeconds: 3),
            Run(_first, "queue", finishedAfterSeconds: null));
        _clock.Advance(TimeSpan.FromSeconds(5));

        var sent = await _watcher.PublishFinishedRunsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, sent);
        Assert.Collection(_hub.Sent,
            message => Assert.Equal(new SentMessage(LiveHub.GroupName(_first), LiveHub.DataChanged, message.Arguments), message),
            message => Assert.Equal(new SentMessage(LiveHub.GroupName(_second), LiveHub.DataChanged, message.Arguments), message));
        Assert.Equal(new LiveChange(_first, null, "agents", _start.AddSeconds(2)), Assert.Single(_hub.Sent[0].Arguments));
        Assert.Equal(new LiveChange(_second, "DefaultCollection", "builds", _start.AddSeconds(3)), Assert.Single(_hub.Sent[1].Arguments));
    }

    [Fact]
    public async Task A_run_is_never_sent_twice_and_a_run_finishing_later_is_sent_then()
    {
        var unfinished = Run(_first, "queue", finishedAfterSeconds: null);
        await StoreAsync(Run(_first, "agents", finishedAfterSeconds: 1), unfinished);
        _clock.Advance(TimeSpan.FromSeconds(3));
        await _watcher.PublishFinishedRunsAsync(TestContext.Current.CancellationToken);
        _clock.Advance(TimeSpan.FromSeconds(3));

        var again = await _watcher.PublishFinishedRunsAsync(TestContext.Current.CancellationToken);
        await FinishAsync(unfinished.Id, _start.AddSeconds(7));
        _clock.Advance(TimeSpan.FromSeconds(3));
        var afterFinish = await _watcher.PublishFinishedRunsAsync(TestContext.Current.CancellationToken);
        var afterThat = await _watcher.PublishFinishedRunsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(0, again);
        Assert.Equal(1, afterFinish);
        Assert.Equal(0, afterThat);
        Assert.Equal(["agents", "queue"], _hub.Sent.Select(message => ((LiveChange)message.Arguments[0]!).Job));
    }

    [Fact]
    public async Task A_run_saved_after_a_later_one_was_sent_is_still_sent()
    {
        await StoreAsync(Run(_first, "builds", finishedAfterSeconds: 5));
        _clock.Advance(TimeSpan.FromSeconds(6));
        await _watcher.PublishFinishedRunsAsync(TestContext.Current.CancellationToken);

        await StoreAsync(Run(_first, "agents", finishedAfterSeconds: 4));
        var sent = await _watcher.PublishFinishedRunsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, sent);
        Assert.Equal(["builds", "agents"], _hub.Sent.Select(message => ((LiveChange)message.Arguments[0]!).Job));
    }

    [Fact]
    public async Task Runs_that_finished_before_the_watcher_started_are_not_sent()
    {
        await StoreAsync(Run(_first, "agents", finishedAfterSeconds: -1));

        var sent = await _watcher.PublishFinishedRunsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(0, sent);
        Assert.Empty(_hub.Sent);
    }

    [Fact]
    public void The_message_carries_no_data_only_what_changed()
    {
        var properties = typeof(LiveChange).GetProperties().Select(property => property.Name).Order(StringComparer.Ordinal);

        Assert.Equal(["Collection", "ConnectionId", "FinishedAt", "Job"], properties);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("61")]
    public async Task An_interval_outside_1_to_60_seconds_fails_startup(string seconds)
    {
        var error = await StartupProbe.StartAsync(new Dictionary<string, string?> { ["Live:IntervalSeconds"] = seconds });

        Assert.NotNull(error);
        Assert.Contains("Live:IntervalSeconds must be between 1 and 60.", error.Message, StringComparison.Ordinal);
    }

    // Agents and queue are server-wide jobs (F-081): their runs are recorded under all collections.
    private static CollectorRun Run(Guid profile, string job, int? finishedAfterSeconds) => new()
    {
        ProfileId = profile,
        Collection = job is "agents" or "queue" ? CollectorRun.AllCollections : "DefaultCollection",
        Job = job,
        StartedAt = _start.AddSeconds((finishedAfterSeconds ?? 0) - 1),
        FinishedAt = finishedAfterSeconds is { } seconds ? _start.AddSeconds(seconds) : null,
        Outcome = finishedAfterSeconds is null ? null : CollectorRun.Succeeded,
    };

    private async Task StoreAsync(params CollectorRun[] runs)
    {
        await using var scope = _api.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
        db.CollectorRuns.AddRange(runs);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private async Task FinishAsync(long runId, DateTimeOffset finishedAt)
    {
        await using var scope = _api.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
        var run = await db.CollectorRuns.SingleAsync(candidate => candidate.Id == runId, TestContext.Current.CancellationToken);
        run.FinishedAt = finishedAt;
        run.Outcome = CollectorRun.Succeeded;
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }
}
