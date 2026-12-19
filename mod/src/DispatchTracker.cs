namespace StsLab;

// A native action may await a nested choice. Its pending Task must not block
// capture of that choice. Identical content, however, must never be dispatched
// twice just because observation metadata (e.g. local steps) changed.
public sealed class DispatchTracker
{
    public sealed record Completion(long Id, double Milliseconds, Exception? Error, bool PreviousRun);
    private sealed record Pending(long Id, Task Task, DateTimeOffset Started, long Epoch);
    private readonly List<Pending> pending = new();
    private long epoch, nextId;
    private string? awaiting;
    private DateTimeOffset dispatched;

    public long Begin(string contentId, Task task, DateTimeOffset now)
    {
        awaiting = contentId;
        dispatched = now;
        var id = ++nextId;
        pending.Add(new(id, task, now, epoch));
        return id;
    }

    public bool WaitingForChange(string? contentId)
    {
        if (awaiting is null) return false;
        if (contentId is null) return true; // Animations are not proof of progress.
        if (contentId == awaiting) return true;
        awaiting = null;
        return false;
    }

    public bool TimedOut(DateTimeOffset now) => awaiting is not null && now - dispatched >= TimeSpan.FromSeconds(10);

    public IEnumerable<Completion> Poll(DateTimeOffset now)
    {
        foreach (var p in pending.ToArray())
        {
            if (!p.Task.IsCompleted) continue;
            pending.Remove(p);
            Exception? error = p.Task.IsCanceled ? new TaskCanceledException(p.Task) : p.Task.Exception?.GetBaseException();
            yield return new(p.Id, (now - p.Started).TotalMilliseconds, error, p.Epoch != epoch);
        }
    }

    public void NewRun()
    {
        epoch++;
        awaiting = null;
        // Retain old tasks to observe their eventual exceptions, never cancel
        // the game's own task or let its completion alter the new run.
    }
}
