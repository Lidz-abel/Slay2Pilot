namespace Slay2Pilot;

// Enabling a Mod can restart the Steam process. Keep the selected engine
// available while the game disappears briefly, and expire old handshakes.
internal sealed class SteamLifetime
{
    internal enum Stage { Waiting, Playing, Restarting, Exited, LaunchTimeout }
    private bool seen;
    private long start, lastSeen;
    public void Start(bool reconnect, long now)
    {
        start = lastSeen = now;
        seen = reconnect;
    }

    public Stage Poll(bool running, long now)
    {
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
