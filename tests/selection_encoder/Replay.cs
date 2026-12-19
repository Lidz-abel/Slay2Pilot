extern alias release;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using Sts2Headless;
using Client = release::StsLab;
using Adapter = release::Sts2Headless;

// The simulator and the Mod each define Sts2Headless.*. Only game objects
// (cards, potion, RunManager state) may cross that assembly boundary directly.
static class Replay
{
    static int step = -1;
    sealed class Mismatch(string message) : Exception(message);
    static void Require(bool condition, string name)
    {
        if (!condition) throw new Mismatch(name);
    }

    static int Main(string[] args)
    {
        try
        {
            GameAssemblies.Register();
            Run(args[0], args[1]);
            return 0;
        }
        catch (Exception ex)
        {
            var cause = ex.GetBaseException();
            // Do not include upstream exception messages, run data or local paths.
            string reason = cause is Mismatch ? cause.Message :
                $"{cause.GetType().Name} at {cause.TargetSite?.DeclaringType?.Name}.{cause.TargetSite?.Name}";
            Console.WriteLine($"REPLAY_FAILED step={step} {reason}");
            return 1;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run(string catalog, string frames)
    {
        AppContext.SetData("Sts2GameVersion", "v0.115.0");
        AppContext.SetData("Sts2Vocab", Path.Combine(catalog, "vocab.txt"));
        AppContext.SetData("Sts2NoDownsideRelics", Path.Combine(catalog, "no_downside_relics.txt"));
        Bootstrap.Init();
        Vocab.Load();
        Observation.FormatOverride = 29;
        Observation.RouteSummary = true;
        Observation.Privileged = Observation.FutureContent = Observation.Oracle = false;
        // Install each release-side tracker before any gameplay decisions.
        Client.LiveCapture.Configure(catalog);
        Adapter.Observation.DrawTop.Install(new Harmony("slay2pilot.probe.drawtop"));
        using var meta = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(frames, "report.json")));
        using var session = RunSession.Start("IRONCLAD", 10, meta.RootElement.GetProperty("seed").GetString()!);
        var paths = Directory.GetFiles(frames, "frame-*.bin").Order(StringComparer.Ordinal).ToArray();
        using var trace = File.ReadLines(Path.Combine(frames, "trace.jsonl")).GetEnumerator();
        var results = new List<object>();
        string previous = "";
        for (step = 0; step <= 554; step++)
        {
            Require(trace.MoveNext(), "short trace");
            using var entry = JsonDocument.Parse(trace.Current);
            int action = entry.RootElement.GetProperty("action").GetInt32();
            var decision = session.GetDecision();
            var recorded = File.ReadAllBytes(paths[step]);
            Require(step == entry.RootElement.GetProperty("step").GetInt32() && step == session.Steps
                && Client.LiveCapture.Hash(recorded) == entry.RootElement.GetProperty("state").GetString(),
                "recording order or digest");
            Require(action >= 0 && action < decision.Choices.Count, "illegal replay action");
            // Prove the game actually reached each state before inspecting the Mod.
            var expected = Observation.Build(session, decision, true).Serialize();
            Exact(recorded, expected, "simulator");
            if (step == 364 || step == 554)
                results.Add(Inspect(session, decision, previous, recorded));
            if (step == 554) break;
            previous = decision.Choices[action].Label;
            session.Choose(decision, action);
        }
        Console.WriteLine("REPLAY_OK " + JsonSerializer.Serialize(new
        {
            actions_replayed = step, simulator_frames_checked = step + 1, prompts = results
        }));
    }

    static void Exact(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, string label)
    {
        if (a.SequenceEqual(b)) return;
        int first = 0, count = Math.Abs(a.Length - b.Length);
        for (int j = 0; j < Math.Min(a.Length, b.Length); j++)
            if (a[j] != b[j]) count++;
        while (first < Math.Min(a.Length, b.Length) && a[first] == b[first]) first++;
        throw new Mismatch($"{label} differs at byte {first}, {count} differing bytes, lengths {a.Length}/{b.Length}");
    }

    static object Inspect(RunSession session, Decision source, string previous, byte[] recorded)
    {
        var dll = typeof(Client.LiveCapture).Assembly;
        Type ClientType(string name) => dll.GetType(name, throwOnError: true)!;
        var tracker = ClientType("StsLab.SelectionContextTracker");
        AccessTools.Method(tracker, "SyncPotion").Invoke(null, null);
        var tracked = (Adapter.SelectInfo?)AccessTools.Property(tracker, "Current").GetValue(null);
        var potion = AgentCardSelector.UsingPotion;
        var pending = session.Selector.Pending ?? throw new Mismatch("missing native selector");
        string id = step == 364 ? "POWER_POTION" : "SKILL_POTION";
        Require(previous == "用 " + id + " → 自己" && potion?.Id.Entry == id
            && ReferenceEquals(Adapter.AgentCardSelector.UsingPotion, potion), "potion source tracking");
        Require(source.Kind == DecisionKind.CardSelect && source.Choices.Count == 4 && source.Selected == 0
            && pending is { Min: 0, Max: 1, Cancelable: false, Options.Count: 3 }
            && pending.Info is { Method: "FromChooseACardScreen", PromptKey: null, PromptTable: null, Source: null, Enchantment: null }
            && tracked is { Method: "FromChooseACardScreen", PromptKey: null, PromptTable: null, Source: null, Enchantment: null },
            "native selection purpose and limits");
        var context = (Adapter.RunSession)AccessTools.Field(typeof(Client.LiveCapture), "context").GetValue(null)!;
        Require(ReferenceEquals(Adapter.RunSession.State, RunSession.State), "unshared game state");
        // Supply the screen metadata that the native overlay probe verifies.
        // No recorded tensor, label, or probability is passed to the encoder.
        context.Selecting = new Adapter.PendingCardChoice(pending.Options, pending.Min, pending.Max,
            pending.Cancelable, tracked);
        context.SelectedIndices = Array.Empty<int>();
        Client.LiveCapture.Steps = session.Steps;
        var build = AccessTools.Method(ClientType("StsLab.LiveSelection"), "Build");
        Action<CardModel> click = _ => throw new Mismatch("unexpected card click");
        Action confirm = () => throw new Mismatch("unexpected Skip callback");
        var actual = (Adapter.Decision)build.Invoke(null, [context.Selecting, context.SelectedIndices, click, confirm, null])!;
        Require(actual.Choices.Count == 4 && actual.Choices[3].Label == "Skip card selection"
            && actual.Choices[3].Kind == Adapter.ActionKind.ConfirmSelection, "missing Skip");
        for (int i = 0; i < 4; i++)
        {
            var a = actual.Choices[i];
            var b = source.Choices[i];
            Require((int)a.Kind == (int)b.Kind && ReferenceEquals(a.A, b.A) && ReferenceEquals(a.B, b.B),
                $"candidate {i} type or identity");
            if (i < 3) Require(ReferenceEquals(a.A, pending.Options[i])
                && a.Label == "Select " + pending.Options[i].Id.Entry, $"candidate {i} label");
        }

        var encode = AccessTools.Method(typeof(Client.LiveCapture), "Encode");
        Require(Harmony.GetPatchInfo(encode) == null, "unexpected patch on release Encode");
        var frame = (Client.LiveFrame)encode.Invoke(null, [actual, "selection:fixture", "policy"])!;
        Require(!frame.UiOnly && ReferenceEquals(frame.Decision, actual)
            && frame.StateId == Client.LiveCapture.Hash(frame.Raw), "release frame identity");
        int n = BitConverter.ToInt32(recorded, 8);
        int m = BitConverter.ToInt32(recorded, 12);
        int numeric = 136 + 4 * (37 * n + 25 * m);
        Require(m == 4 && frame.Raw.Length >= numeric + 4, "v29 payload length");
        Exact(recorded.AsSpan(0, numeric), frame.Raw.AsSpan(0, numeric), "Mod numeric payload");
        var labels = JsonSerializer.Deserialize<string[]>(frame.Raw.AsSpan(numeric + 4))!;
        Require(BitConverter.ToInt32(frame.Raw, numeric) == frame.Raw.Length - numeric - 4
            && labels.SequenceEqual(actual.Choices.Select(c => c.Label)), "release display labels");
        return new
        {
            step, potion = id, tokens = n,
            candidates = pending.Options.Select(c => c.Id.Entry).Append("Skip").ToArray(),
            numeric_bytes_compared = numeric, different_numeric_bytes = 0,
            private_slots_zero = frame.Raw.AsSpan(136 + 4 * 35 * n, 8 * n).IndexOfAnyExcept((byte)0) < 0
        };
    }
}
