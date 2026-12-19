using System.Text.Json;
using System.Runtime.CompilerServices;
using System.Collections;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Ancients;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Rooms;
using Sts2Headless;
using StsLab;

// Supply native node plumbing without requiring the proprietary scene resources.
// Button signal, click handler and room OptionButtonClicked all remain intact.
public partial class TCombat : NCombatRoom
{
    public override void _EnterTree() { }
    public override void _Ready() { }
    public override void _ExitTree() { }
}
public partial class TEventRoom : NEventRoom
{
    public override void _EnterTree() { }
    public override void _Ready() { }
    public override void _ExitTree() { }
}
public partial class TLayout : NCombatEventLayout
{
    public override void _EnterTree() { }
    public override void _Ready() { }
    public override void _ExitTree() { }
}
public partial class TChoice : NEventOptionButton
{
    public override void _EnterTree() { }
    public override void _Ready() { }
    public override void _ExitTree() { }
}
public partial class ArchitectProbe : Node
{
    static readonly Type Adapter = typeof(BridgeController).Assembly.GetType("StsLab.LiveEvents")!;
    static readonly TaskCompletionSource PlayLine = new();
    static readonly TaskCompletionSource Win = new();
    static readonly List<string> Clicks = new(), Chosen = new();
    static int wins, advances, syncCalls;
    static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        GD.Print("PASS ", label);
    }
    static T Empty<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    static void Set(object obj, string name, object? value) => AccessTools.Field(obj.GetType(), name).SetValue(obj, value);
    static object? AdapterCall(string name, params object?[] args) => AccessTools.Method(Adapter, name).Invoke(null, args);
    static (Decision? d, string id, string source) Capture()
    {
        object?[] args = { null, null, null };
        if (!(bool)AdapterCall("Capture", args)!) throw new Exception("event not routed");
        return ((Decision?)args[0], (string)args[1]!, (string)args[2]!);
    }
    static bool HoldLine(ref Task __result) { advances++; __result = PlayLine.Task; return false; }
    static bool HoldWin(ref Task __result) { wins++; __result = Win.Task; return false; }
    static bool SkipPlayerAttack(ref Task<bool> __result) { __result = Task.FromResult(false); return false; }
    static bool SkipCounter(ref Task __result) { __result = Task.CompletedTask; return false; }
    static bool TextStub(ref string __result) { __result = "fixture"; return false; }
    static bool Localize(string __0, string __1, ref LocString __result) { __result = new LocString(__0, __1); return false; }
    static void SeeSync(int __0) { if (__0 != 0) throw new Exception("Wrong local option index"); syncCalls++; }
    static void SeeRoom(EventOption __0, int __1) { if (__1 != 0) throw new Exception("Invalid index"); Clicks.Add(__0.TextKey); }
    static void SeeChosen(EventOption __instance) => Chosen.Add(__instance.TextKey);
    static readonly string? Fixtures = System.Environment.GetEnvironmentVariable("ARCHITECT_FRAMES");
    // The live encoder needs the complete tower state. Only the optional engine
    // mode substitutes a user-supplied observation here. Capture and dispatch
    // still pass through the controller and the actual room option callbacks.
    static bool ReplayObservation(Decision __0, string __1, string __2, ref LiveFrame __result)
    {
        if (__0.Kind != DecisionKind.Event || __2 != "policy" || __0.Choices.Count != 1) throw new Exception("Unexpected decision");
        string id = __0.Choices.Single().Label switch
        {
            "THE_ARCHITECT.dialogue.0" => "dialogue.bin",
            "PROCEED" => "proceed.bin",
            _ => throw new Exception("Unexpected option")
        };
        var raw = File.ReadAllBytes(Path.Combine(Fixtures!, id));
        if (!System.Text.Encoding.UTF8.GetString(raw).EndsWith(JsonSerializer.Serialize(new[] { __0.Choices.Single().Label })))
            throw new Exception("Recorded option mismatch");
        var content = (byte[])raw.Clone();
        Array.Clear(content, 52, 8);
        __result = new LiveFrame(raw, LiveCapture.Hash(raw), LiveCapture.Hash(content) + ":" + __1, __0, __1, __2);
        return false;
    }
    static T Get<T>(object obj, string name) => (T)AccessTools.Field(obj.GetType(), name).GetValue(obj)!;
    static object? Call(object obj, string name, params object[] args) => AccessTools.Method(obj.GetType(), name).Invoke(obj, args);
    static void Attach()
    {
        var h = new Harmony("slay2pilot.test.architect");
        void Before(Type t, string name, string callback) => h.Patch(AccessTools.Method(t, name), prefix: new HarmonyMethod(typeof(ArchitectProbe), callback));
        // Control animation completion to exercise duplicate suppression.
        // Stop the final manager call before persistence or scene changes.
        Before(typeof(TheArchitect), "PlayCurrentLine", nameof(HoldLine));
        Before(typeof(TheArchitect), "AnimPlayerAttackIfNecessary", nameof(SkipPlayerAttack));
        Before(typeof(TheArchitect), "AnimArchitectAttackIfNecessary", nameof(SkipCounter));
        Before(typeof(RunManager), "WinRun", nameof(HoldWin));
        Before(typeof(LocString), "GetIfExists", nameof(Localize));
        Before(typeof(LocString), "GetFormattedText", nameof(TextStub));
        // These three prefixes only observe. Every callback runs in the original DLL.
        Before(typeof(EventSynchronizer), "ChooseLocalOption", nameof(SeeSync));
        Before(typeof(NEventRoom), "OptionButtonClicked", nameof(SeeRoom));
        Before(typeof(EventOption), "Chosen", nameof(SeeChosen));
        if (Fixtures != null) Before(typeof(LiveCapture), "Encode", nameof(ReplayObservation));
        AdapterCall("Install");
    }
    public override async void _Ready()
    {
        try
        {
            // Create only the player and event state needed by the actual
            // EventSynchronizer. The probe never starts or resumes a save.
            Attach();
            var p = Empty<Player>();
            var state = Empty<RunState>();
            var manager = RunManager.Instance;
            var iron = Empty<Ironclad>();
            Set(iron, "<Id>k__BackingField", new ModelId("CHARACTER", "IRONCLAD"));
            Set(p, "<Character>k__BackingField", iron);
            Set(p, "<NetId>k__BackingField", 13UL);
            Set(p, "_runState", state);
            var body = Empty<Creature>();
            Set(body, "_currentHp", 50);
            Set(body, "_maxHp", 80);
            Set(p, "<Creature>k__BackingField", body);
            Set(state, "_players", new List<Player> { p });
            Set(state, "_currentRooms", new List<AbstractRoom> { Empty<EventRoom>() });
            Set(manager, "<State>k__BackingField", state);
            LocalContext.NetId = 13UL;
            var net = new NetSingleplayerGameService();
            var buffer = new RunLocationTargetedMessageBuffer(net);
            var sync = new EventSynchronizer(buffer, net, state, state, localPlayerId: 13UL, seed: 1UL);
            Set(manager, "<EventSynchronizer>k__BackingField", sync);
            var ev = Empty<TheArchitect>();
            Set(ev, "<IsMutable>k__BackingField", true);
            Set(ev, "<Id>k__BackingField", new ModelId("EVENT", "THE_ARCHITECT"));
            Set(ev, "<Owner>k__BackingField", p);
            var dialogue = Empty<AncientDialogue>();
            Set(dialogue, "<Lines>k__BackingField", new[] { Empty<AncientDialogueLine>(), Empty<AncientDialogueLine>() });
            Set(ev, "_dialogue", dialogue);
            var first = (EventOption)AccessTools.Method(typeof(TheArchitect), "CreateOptionForCurrentLine").Invoke(ev, null)!;
            Set(ev, "_currentOptions", new List<EventOption> { first });
            Set(sync, "_canonicalEvent", ev);
            var players = (IList)AccessTools.Field(typeof(EventSynchronizer), "_playerEvents").GetValue(sync)!;
            var pe = RuntimeHelpers.GetUninitializedObject(players.GetType().GetGenericArguments()[0]);
            Set(pe, "eventModel", ev);
            players.Add(pe);
            Check(ReferenceEquals(sync.GetLocalEvent(), ev) && LocalContext.IsMe(p), "Game synchronizer resolves the local Architect event");
            Check(first.TextKey == "THE_ARCHITECT.dialogue.0" && !first.IsProceed && !first.IsLocked, "Native Architect option factory created dialogue.0");
            var game = new NGame();
            var run = new NRun();
            var room = new TEventRoom();
            var layout = new TLayout();
            var gameScenes = new NSceneContainer();
            var rooms = new NSceneContainer();
            var layouts = new NSceneContainer();
            var box = new VBoxContainer();
            var singleton = AccessTools.Field(typeof(NGame), "<Instance>k__BackingField");
            singleton.SetValue(null, game);
            Set(game, "<RootSceneContainer>k__BackingField", gameScenes);
            Set(gameScenes, "_currentScene", run);
            Set(run, "_roomContainer", rooms);
            Set(rooms, "_currentScene", room);
            Set(room, "_event", ev);
            Set(room, "_eventContainer", layouts);
            Set(layouts, "_currentScene", layout);
            Set(layout, "_event", ev);
            Set(layout, "_optionsContainer", box);
            var global = new NGlobalUi();
            Set(run, "<GlobalUi>k__BackingField", global);
            var backdrop = new TCombat();
            var combatUi = new NCombatUi();
            Set(backdrop, "<Ui>k__BackingField", combatUi);
            Set(layout, "<EmbeddedCombatRoom>k__BackingField", backdrop);
            room.AddChild(layout);
            layout.AddChild(box);
            layout.AddChild(backdrop);
            AddChild(room);
            Check(ReferenceEquals(NCombatRoom.Instance, backdrop) && backdrop.IsVisibleInTree() && !layout.HasCombatStarted, "The native room exposes the visible combat backdrop before combat begins");
            TChoice AddChoice(EventOption opt)
            {
                var b = new TChoice();
                Set(b, "<Event>k__BackingField", ev);
                Set(b, "<Option>k__BackingField", opt);
                b.MouseFilter = Control.MouseFilterEnum.Stop;
                box.AddChild(b);
                return b;
            }
            var one = AddChoice(first);
            Check(ReferenceEquals(NEventRoom.Instance?.Layout, layout) && room.IsNodeReady() && one.IsNodeReady() && one.IsEnabled, "Visible native combat-event layout with an enabled choice");
            one.Hide();
            Check(Capture().d == null, "A hidden dialogue button is ineligible");
            one.Show();
            one.MouseFilter = Control.MouseFilterEnum.Ignore;
            Check(Capture().d == null, "A button ignoring input is ineligible");
            one.MouseFilter = Control.MouseFilterEnum.Stop;
            var other = AddChoice(first);
            Check(Capture().d == null, "Ambiguous duplicate dialogue buttons block dispatch");
            box.RemoveChild(other);
            other.Free();
            var cfg = Fixtures == null
                ? new Dictionary<string, string>()
                : JsonSerializer.Deserialize<Dictionary<string, string>>(
                    File.ReadAllBytes(System.Environment.GetEnvironmentVariable("ARCHITECT_CONFIG")!))!;
            var c = new BridgeController(cfg, GetTree());
            var gate = Get<DecisionGate>(c, "gate");
            var tracker = Get<DispatchTracker>(c, "dispatch");
            var layer = new CanvasLayer();
            if (Fixtures != null)
            {
                Call(c, "BuildPanel", layer, OS.GetUserDataDir());
                Call(c, "BeginListening", layer);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                var actual = LiveCapture.Capture(out var status);
                Check(actual?.Decision.Choices.Single().Label == first.TextKey && status == "Event", "Full capture routes the first screen to the event adapter");
            }
            void Tick()
            {
                Set(c, "elapsed", 1d);
                Call(c, "Tick");
                var log = Path.Combine(OS.GetUserDataDir(), "slay2pilot-errors.jsonl");
                if (File.Exists(log)) throw new Exception("Controller recorded an integration error");
            }
            async Task Until(Func<bool> done)
            {
                for (int t = 0; t < 250 && !done(); t++)
                {
                    Tick();
                    await ToSignal(GetTree().CreateTimer(.02), SceneTreeTimer.SignalName.Timeout);
                }
                if (!done()) throw new TimeoutException("Controller timed out at " + Get<Label>(c, "message").Text + " [" + Get<string>(c, "lastCaptureStatus") + "]");
            }
            async Task Dispatch((Decision? d, string id, string source) frame)
            {
                var d = frame.d!; var id = frame.id;
                Check(frame.source == "policy" && d is { Kind: DecisionKind.Event, Choices.Count: 1 } && d.Choices[0].Kind == ActionKind.EventOption, "Policy-owned single option: " + d.Choices[0].Label);
                var consumed = Clicks.Count;
                if (Fixtures != null)
                {
                    if (consumed == 0)
                    {
                        await Until(() => gate.Shown.HasValue);
                        Check(!gate.Automatic && Clicks.Count == 0 && gate.Shown?.Recommended == 0, "The engine recommendation alone did not submit a choice");
                        var automatic = Get<Button>(c, "automatic");
                        Check(!automatic.Disabled, "The start-automatic control is available");
                        automatic.EmitSignal(BaseButton.SignalName.Pressed);
                        Check(gate.Automatic, "One panel press started automatic operation");
                    }
                    await Until(() => Clicks.Count > consumed);
                    Check(gate.Automatic && gate.RequestId == consumed + 1 && LiveCapture.Steps == consumed + 1, "One inference request and one automatic execution: " + d.Choices[0].Label);
                    for (int t = 0; t < 4; t++) Tick();
                    Check(gate.Automatic && Clicks.Count == consumed + 1 && gate.RequestId == consumed + 1, "Four extra controller ticks produce no duplicate click: " + d.Choices[0].Label);
                }
                else
                {
                    if (!gate.Automatic) gate.StartAutomatic();
                    var f = new LiveFrame([], "same-raw", "same-content:" + id, d, id, frame.source);
                    gate.Observe(f.ControlId);
                    var q = gate.Request();
                    Check(!tracker.WaitingForChange(f.ContentId) && gate.Accept(q.requestId, q.revision, f.ControlId, 0, 1), "Fresh permission: " + d.Choices[0].Label);
                    var grant = gate.Take(f.ControlId, 1)!.Value;
                    Call(c, "Execute", f, grant);
                    var result = tracker.Poll(DateTimeOffset.UtcNow).Single();
                    if (result.Error != null) throw result.Error;
                    Check(grant.Source == "auto" && gate.Take(f.ControlId, 1) == null && tracker.WaitingForChange(f.ContentId) && LiveCapture.Steps == consumed + 1, "A second grant is denied: " + d.Choices[0].Label);
                }
            }
            var a = Capture();
            Check(a.id.Contains(":THE_ARCHITECT:options:") && ReferenceEquals(a.d?.Choices[0].A, first) && Clicks.Count == 0, "Adapter binds the first native control without clicking it");
            await Dispatch(a);
            Check(Clicks.SequenceEqual(new[] { first.TextKey }) && Chosen.SequenceEqual(Clicks) && advances == 1 && wins == 0 && syncCalls == 1, "Room and EventOption handlers reached exactly once for dialogue");
            Check(box.GetChildCount() == 0, "Native room cleared the original button");
            Check(Capture().d == null && tracker.WaitingForChange(null), "An unfinished dialogue blocks further dispatch");
            PlayLine.SetResult();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var next = ev.CurrentOptions.Single();
            Check(next.TextKey == "PROCEED" && !next.IsProceed && !ev.IsFinished, "Native AdvanceDialogue produced model-owned PROCEED");
            var stale = AddChoice(first);
            Check(Capture().d == null, "The old dialogue button cannot submit the replacement option");
            box.RemoveChild(stale);
            stale.Free();
            AddChoice(next);
            var b = Capture();
            Check(b.id != a.id && ReferenceEquals(b.d?.Choices[0].A, next), "The second option is bound to a new control identity");
            await Dispatch(b);
            Check(wins == 1 && Clicks.SequenceEqual(new[] { "THE_ARCHITECT.dialogue.0", "PROCEED" }) && Chosen.SequenceEqual(Clicks), "WinRun received exactly one request after two native choices");
            Check(Capture().d == null && tracker.WaitingForChange(null), "Pending run completion blocks another click");
            Win.SetResult();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check(ev.IsFinished && ev.CurrentOptions.Count == 0 && Capture().d == null, "The event finished without another visible action");
            Check(Clicks.Count == 2 && Chosen.Count == 2 && wins == 1 && advances == 1 && syncCalls == 2, "No duplicate native callbacks");
            GD.Print("COUNTS " + JsonSerializer.Serialize(new
            {
                room_callbacks = Clicks,
                chosen_callbacks = Chosen,
                dialogue_advances = advances,
                intercepted_run_manager_wins = wins,
                event_synchronizer_calls = syncCalls,
                granted_choices = LiveCapture.Steps,
                permission_requests = gate.RequestId
            }));
            if (Fixtures != null) Call(c, "Close");
            else { layer.Free(); AdapterCall("Close"); }
            singleton.SetValue(null, null);
            foreach (var node in new Node[] { room, combatUi, global, layouts, rooms, run, gameScenes, game }) node.Free();
            GD.Print("ARCHITECT_OK");
            GetTree().Quit();
        }
        catch (Exception e) { GD.PrintErr(e.ToString()); GetTree().Quit(1); }
    }
}
