using System.Text.Json;

namespace Slay2Pilot.Bridge;

// A new engine can bind to the same address and use the same model between
// heartbeats. Keep exactly one long-lived handle in the engine. Clients only
// probe for existence, never wait on the mutex or keep the old session alive.
internal readonly record struct EngineSession(Guid Id)
{
    private string Name => "Slay2Pilot-Engine-" + Id.ToString("N");
    public Mutex Hold() => new(false, Name);

    public bool IsAlive
    {
        get
        {
            if (Id == Guid.Empty) return false;
            try
            {
                if (!Mutex.TryOpenExisting(Name, out var handle)) return false;
                handle.Dispose();
                return true;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
            { return false; }
        }
    }

    public static EngineSession Read(JsonElement response)
    {
        if (!response.TryGetProperty("engine_instance", out var value) ||
            !value.TryGetGuid(out var id) || id == Guid.Empty)
            throw new InvalidOperationException("Missing local engine identity");
        return new(id);
    }
}
