namespace AdoPulse.AzureDevOps.Http;

/// <summary>
/// One per profile, shared by every client for it. After <c>threshold</c> consecutive failed
/// requests it opens and requests fail at once for <c>openFor</c>; then requests go through again,
/// a success closes it, and another failure opens it again.
/// </summary>
public sealed class CircuitBreaker(TimeProvider time, int threshold = 5, TimeSpan? openFor = null)
{
    private readonly Lock _lock = new();
    private readonly TimeSpan _openFor = openFor ?? TimeSpan.FromSeconds(30);
    private int _failures;
    private DateTimeOffset? _openUntil;

    /// <summary>False while the circuit is open.</summary>
    public bool AllowsRequests
    {
        get
        {
            lock (_lock)
            {
                return _openUntil is not { } until || time.GetUtcNow() >= until;
            }
        }
    }

    public void RecordSuccess()
    {
        lock (_lock)
        {
            _failures = 0;
            _openUntil = null;
        }
    }

    public void RecordFailure()
    {
        lock (_lock)
        {
            _failures++;
            if (_failures >= threshold)
            {
                _openUntil = time.GetUtcNow() + _openFor;
            }
        }
    }
}
