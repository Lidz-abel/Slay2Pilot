namespace StsLab;

// Tick and callbacks run on the Godot thread. A response from a previous
// connection must never authorize actions after a request failure or shutdown.
internal sealed class ServicePulse
{
    internal const int HealthyMs = 5_000, RetryMs = 2_500;
    private long nextAt, sequence;
    private long? active;
    private bool closed;

    public long? Begin(long now, bool immediate = false)
    {
        if (closed || active.HasValue || (!immediate && now < nextAt)) return null;
        return active = ++sequence;
    }

    public bool Finish(long id, long now, bool success)
    {
        if (active != id) return false;
        active = null;
        nextAt = now + (success ? HealthyMs : RetryMs);
        return true;
    }

    public void Disconnect(long now)
    {
        active = null;
        nextAt = now + RetryMs;
    }

    public void Close()
    {
        closed = true;
        active = null;
    }
}
