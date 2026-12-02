using AdoPulse.Data;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Live;

/// <summary>
/// Sends <see cref="LiveHub.DataChanged"/> once for every collector run that finishes (F-026). It reads the
/// CollectorRuns table every <see cref="LiveOptions.IntervalSeconds"/>, so it works the same whether the collector
/// runs in this process or as its own service. The first look is one interval after startup; runs that finished
/// before startup are not sent. Not while the build generates the OpenAPI document.
/// </summary>
public sealed partial class LiveChangeWatcher : BackgroundService
{
    /// <summary>
    /// How far back each look reaches before the newest finish already seen. Runs going on at the same time can save
    /// their finish out of order, and a standalone collector's clock may differ a little from this one.
    /// </summary>
    public static readonly TimeSpan Lookback = TimeSpan.FromMinutes(2);

    /// <summary>The longest a run can take (the collector's largest allowed run timeout), to search by the indexed start time.</summary>
    private static readonly TimeSpan _longestRun = TimeSpan.FromHours(1);

    private readonly IServiceScopeFactory _scopes;
    private readonly IHubContext<LiveHub> _hub;
    private readonly IOptions<LiveOptions> _options;
    private readonly TimeProvider _time;
    private readonly ILogger<LiveChangeWatcher> _logger;
    private readonly DateTimeOffset _startedAt;
    private readonly Dictionary<long, DateTimeOffset> _sent = [];
    private DateTimeOffset _newestFinish;

    public LiveChangeWatcher(
        IServiceScopeFactory scopes, IHubContext<LiveHub> hub, IOptions<LiveOptions> options, TimeProvider time, ILogger<LiveChangeWatcher> logger)
    {
        ArgumentNullException.ThrowIfNull(time);
        _scopes = scopes;
        _hub = hub;
        _options = options;
        _time = time;
        _logger = logger;
        _startedAt = time.GetUtcNow();
        _newestFinish = _startedAt;
    }

    /// <summary>Sends one message for each run finished since the last look and not sent yet; returns how many were sent.</summary>
    public async Task<int> PublishFinishedRunsAsync(CancellationToken cancellationToken)
    {
        var from = _newestFinish - Lookback;
        if (from < _startedAt)
        {
            from = _startedAt;
        }
        var startedFrom = from - _longestRun;

        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
        var runs = await db.CollectorRuns.AsNoTracking()
            .Where(run => run.StartedAt >= startedFrom && run.FinishedAt != null && run.FinishedAt >= from)
            .OrderBy(run => run.FinishedAt).ThenBy(run => run.Id)
            .Select(run => new { run.Id, run.ProfileId, run.Collection, run.Job, FinishedAt = run.FinishedAt!.Value })
            .ToListAsync(cancellationToken);

        var sent = 0;
        foreach (var run in runs.Where(run => !_sent.ContainsKey(run.Id)))
        {
            await _hub.Clients.Group(LiveHub.GroupName(run.ProfileId))
                .SendAsync(LiveHub.DataChanged, new LiveChange(run.ProfileId, run.Collection == CollectorRun.AllCollections ? null : run.Collection, run.Job, run.FinishedAt), cancellationToken);
            _sent[run.Id] = run.FinishedAt;
            sent++;
            if (run.FinishedAt > _newestFinish)
            {
                _newestFinish = run.FinishedAt;
            }
        }
        Forget(_newestFinish - Lookback);
        return sent;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Value.Enabled || Documentation.OpenApiDocumentGeneration.IsRunning)
        {
            return;
        }
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(_options.Value.IntervalSeconds), _time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await PublishFinishedRunsAsync(stoppingToken);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Failed(_logger, error.GetType().Name);
            }
        }
    }

    /// <summary>Runs that finished before the next look's reach can never be read again, so they need not be remembered.</summary>
    private void Forget(DateTimeOffset before)
    {
        foreach (var id in _sent.Where(entry => entry.Value < before).Select(entry => entry.Key).ToList())
        {
            _sent.Remove(id);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Looking for finished collector runs failed ({Error}); it tries again at the next interval.")]
    private static partial void Failed(ILogger logger, string error);
}
