namespace Slay2Pilot;

// Enabling a Mod can restart the Steam process. Keep the selected engine
// available while the game disappears briefly, and expire old handshakes.
internal sealed class SteamLifetime
{
    internal enum Stage { Waiting, Playing, Restarting, Exited, LaunchTimeout }
    private bool seen;
    private long start, lastSeen;
    private long? waitingSince;
    public bool HandshakeDelayed { get; private set; }

    public void Start(bool reconnect, long now)
    {
        start = lastSeen = now;
        seen = reconnect;
        waitingSince = reconnect ? now : null;
        HandshakeDelayed = false;
    }

    public Stage Poll(bool running, long now, bool connected = false)
    {
        if (!running || connected) waitingSince = null;
        else waitingSince ??= now;
        HandshakeDelayed = waitingSince is long since && now - since >= 30_000;
        if (running)
        {
            seen = true;
            lastSeen = now;
            return Stage.Playing;
        }
        if (!seen) return now - start >= 180_000 ? Stage.LaunchTimeout : Stage.Waiting;
        return now - lastSeen >= 45_000 ? Stage.Exited : Stage.Restarting;
    }
}
