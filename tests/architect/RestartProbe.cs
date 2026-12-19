using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using Godot;
using StsLab;

// Use the released controller with an isolated panel. No game or run is
// created. The supervisor replaces its own local engine between two polls.
public partial class RestartProbe : Node
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    static T Field<T>(BridgeController c, string name) =>
        (T)typeof(BridgeController).GetField(name, Hidden)!.GetValue(c)!;
    static object? Call(BridgeController c, string name, params object[] args) =>
        typeof(BridgeController).GetMethod(name, Hidden)!.Invoke(c, args);
    static void Check(bool ok, string description)
    {
        if (!ok) throw new Exception(description);
        GD.Print("PASS ", description);
    }

    public override async void _Ready()
    {
        try
        {
            string config = System.Environment.GetEnvironmentVariable("ARCHITECT_CONFIG")!;
            var cfg = JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllBytes(config))!;
            var controller = new BridgeController(cfg, GetTree());
            var panel = new CanvasLayer();
            AddChild(panel);
            Call(controller, "BuildPanel", panel, OS.GetUserDataDir());
            var queue = Field<ConcurrentQueue<Action>>(controller, "healthUpdates");
            var gate = Field<DecisionGate>(controller, "gate");
            bool Healthy() => Field<bool>(controller, "healthy");
            async Task WaitFor(Func<bool> done)
            {
                for (int i = 0; !done() && i < 500; i++)
                    await ToSignal(GetTree().CreateTimer(.02), SceneTreeTimer.SignalName.Timeout);
                if (!done()) throw new TimeoutException("No engine transition");
            }
            async Task Connect()
            {
                Call(controller, "CheckService", true);
                await WaitFor(() => !queue.IsEmpty);
                while (queue.TryDequeue(out var callback)) callback();
                Check(Healthy() && !gate.Automatic && !gate.Armed, "Connected in advice mode");
            }
            await Connect();
            gate.Observe("same-state");
            var ticket = gate.Request();
            Check(gate.Accept(ticket.requestId, ticket.revision, ticket.stateId, 0, 1),
                  "Pending legal choice");
            bool step = cfg["model_precision"] == "int8";
            if (step) gate.ArmStep(); else gate.StartAutomatic();
            Check(gate.Armed == step && gate.Automatic != step, "Granted " + (step ? "step" : "autoplay"));
            File.WriteAllText(config + ".ready", "ready");
            await WaitFor(() => File.Exists(config + ".rebound"));
            Check(Healthy() && queue.IsEmpty, "No health probe or failed HTTP request during restart");
            Check(!(bool)Call(controller, "EngineAvailable")! && !Healthy() &&
                !gate.Automatic && !gate.Armed && gate.Shown is null && gate.Take("same-state", 1) is null,
                "A replacement on the same port invalidates the old permission before dispatch");
            await Connect();
            Check(gate.Take("same-state", 1) is null, "Reconnect cannot restore a previous permission");
            GD.Print("RESTART_OK");
            GetTree().Quit();
        }
        catch (Exception e) { GD.PrintErr(e); GetTree().Quit(1); }
    }
}
