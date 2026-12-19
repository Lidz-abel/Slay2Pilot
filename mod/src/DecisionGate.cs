namespace StsLab;

// The displayed choice, explicit permission and eventual dispatch share one
// ticket. A fresh capture is still required immediately before calling the game.
public sealed class DecisionGate
{
    public readonly record struct Display(long RequestId, long Revision, string StateId,
        int Count, int Recommended, int? Selection);
    public readonly record struct Permission(long RequestId, int Action, int Recommended, string Source);

    public long Revision { get; private set; }
    public string? StateId { get; private set; }
    public bool Automatic { get; private set; }
    public bool Armed => permission.HasValue;
    public int? Recommended => Shown?.Recommended;
    public long RequestId { get; private set; }
    public Display? Shown { get; private set; }
    private Permission? permission;
    private bool consumed;
    private bool requested;

    private void Clear()
    {
        requested = false;
        Shown = null;
        permission = null;
    }

    public void Observe(string? stateId)
    {
        if (stateId == StateId) return;
        StateId = stateId;
        Revision++;
        consumed = false;
        Clear();
    }

    public (long requestId, long revision, string stateId) Request()
    {
        if (StateId is null || consumed) throw new InvalidOperationException("No fresh decision");
        Clear();
        requested = true;
        return (++RequestId, Revision, StateId);
    }

    public bool Accept(long requestId, long revision, string stateId, int action, int count)
    {
        if (!requested || requestId != RequestId || revision != Revision || stateId != StateId ||
            consumed || count is < 1 or > 4096 || action < 0 || action >= count)
            return false;
        requested = false;
        Shown = new(requestId, revision, stateId, count, action, null);
        return true;
    }

    public bool Select(Display display, int index)
    {
        if (Shown != display || Automatic || Armed || index < 0 || index >= display.Count) return false;
        Shown = display with { Selection = index };
        return true;
    }

    public bool ArmSelection(Display display)
    {
        if (Shown != display || Automatic || Armed || display.Selection is not int i) return false;
        permission = new(display.RequestId, i, display.Recommended, "player");
        return true;
    }

    public bool ArmStep()
    {
        if (Automatic || Armed || Shown is not Display display) return false;
        permission = new(display.RequestId, display.Recommended, display.Recommended, "step");
        return true;
    }

    public void StartAutomatic()
    {
        if (Armed) return;
        Automatic = true;
        if (Shown is Display d) Shown = d with { Selection = null };
    }

    public enum PauseSource { System, GameInput, PauseButton, AutoOff, Refresh }

    // A manual takeover is a transition out of automatic mode. An input can
    // arrive twice (window input and a control signal), so consume it once.
    public bool Pause(PauseSource source = PauseSource.System)
    {
        bool intervention = Automatic && source != PauseSource.System;
        Automatic = false;
        Clear();
        Revision++;
        return intervention;
    }

    public Permission? Take(string currentId, int legalCount)
    {
        if (consumed || currentId != StateId || Shown is not Display d || d.Count != legalCount)
            return null;
        var next = Automatic ? new Permission(d.RequestId, d.Recommended, d.Recommended, "auto") : permission;
        if (next is not Permission grant || grant.RequestId != RequestId ||
            grant.Action < 0 || grant.Action >= legalCount) return null;
        consumed = true;
        Clear();
        return grant;
    }

    public int? Consume(string currentId, int legalCount) => Take(currentId, legalCount)?.Action;
}
