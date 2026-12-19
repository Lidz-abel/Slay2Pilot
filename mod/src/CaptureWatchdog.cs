namespace StsLab;

// Bounds continuous waiting even when Auto was enabled during an animation
// before any bridge dispatch. Alternating wait labels do not reset the clock.
public sealed class CaptureWatchdog
{
    private DateTimeOffset? waitingSince, failureSince;
    private string? lastError;

    public void StopWaiting() => waitingSince = null;
    public void Reset()
    {
        StopWaiting();
        failureSince = null;
        lastError = null;
    }

    public bool Observe(bool active, bool hasDecision, DateTimeOffset now)
    {
        if (hasDecision) { Reset(); return false; }
        if (!active) { StopWaiting(); return false; }
        waitingSince ??= now;
        return now - waitingSince.Value >= TimeSpan.FromSeconds(30);
    }

    // Keep log deduplication independent of the grace period. A scene may
    // alternate between several exceptions while its controls are changing.
    public (bool Expired, bool Changed) ObserveFailure(bool active, string id, DateTimeOffset now)
    {
        bool waitedTooLong = Observe(active, false, now);
        failureSince ??= now;
        bool changed = lastError != id;
        lastError = id;
        return (waitedTooLong || now - failureSince.Value >= TimeSpan.FromSeconds(1.2), changed);
    }
}
