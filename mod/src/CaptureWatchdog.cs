namespace StsLab;

// Bounds continuous waiting even when Auto was enabled during an animation
// before any bridge dispatch. Alternating wait labels do not reset the clock.
public sealed class CaptureWatchdog
{
    private DateTimeOffset? waitingSince;
    public void Reset() => waitingSince = null;
    public bool Observe(bool active, bool hasDecision, DateTimeOffset now)
    {
        if (!active || hasDecision) { Reset(); return false; }
        waitingSince ??= now;
        return now - waitingSince.Value >= TimeSpan.FromSeconds(30);
    }
}
