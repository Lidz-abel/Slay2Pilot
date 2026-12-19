namespace StsLab;

// Observe native bool-returning choices without changing game task results.
// Failed/canceled purchases and rest choices are omitted until a success or
// room change, matching the trained adapter's retry restrictions.
public sealed class ChoiceHistory<T> where T : class
{
    private sealed record Attempt(object Scope, T Choice, Task<bool> Task);
    private readonly List<Attempt> pending = new();
    private object? current;
    private readonly HashSet<T> failed = new(ReferenceEqualityComparer.Instance);
    public IReadOnlySet<T> Failed => failed;
    public bool HasSucceeded { get; private set; }
    public bool IsPending => pending.Any(p => ReferenceEquals(p.Scope, current) && !p.Task.IsCompleted);
    public void Track(object scope, T choice, Task<bool> task) => pending.Add(new(scope, choice, task));
    public void Poll(object scope)
    {
        if (!ReferenceEquals(scope, current)) { current = scope; failed.Clear(); HasSucceeded = false; }
        foreach (var p in pending.ToArray())
        {
            if (!p.Task.IsCompleted) continue;
            pending.Remove(p);
            var error = p.Task.Exception?.GetBaseException(); // Observe old faults too.
            if (!ReferenceEquals(p.Scope, current)) continue;
            if (error is not null) throw new InvalidOperationException("Native choice failed", error);
            if (p.Task.IsCanceled) throw new TaskCanceledException(p.Task);
            if (p.Task.Result) { failed.Clear(); HasSucceeded = true; }
            else failed.Add(p.Choice);
        }
    }
}
