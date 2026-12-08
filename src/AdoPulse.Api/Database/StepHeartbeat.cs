namespace AdoPulse.Api.Database;

/// <summary>
/// While one migration runs, a line every <see cref="Interval"/> says it is still working and for how long (F-095),
/// so a long step on a large database never looks like a hang. Disposing stops it.
/// </summary>
public sealed class StepHeartbeat : IDisposable
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    private readonly TimeProvider _time;
    private readonly TextWriter _output;
    private readonly string _name;
    private readonly DateTimeOffset _started;
    private readonly ITimer _timer;

    public StepHeartbeat(TimeProvider time, TextWriter output, string name)
    {
        ArgumentNullException.ThrowIfNull(time);
        _time = time;
        _output = output;
        _name = name;
        _started = time.GetUtcNow();
        _timer = time.CreateTimer(_ => Tick(), null, Interval, Interval);
    }

    private void Tick() =>
        _output.WriteLine(
            $"Still applying {_name}, {MigrationMessages.Duration(_time.GetUtcNow() - _started)} so far. Large databases take longer; do not stop it.");

    public void Dispose() => _timer.Dispose();
}
