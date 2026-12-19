using System.Runtime.CompilerServices;
using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using Sts2Headless;
using StsLab;

// The fixture supplies the resource-owned nodes and signal connections. The
// release Mod clicks the holders and the game's own selection handlers run.
public partial class PotionScreen : NChooseACardSelectionScreen
{
    public override void _Ready() { }
    public override void _ExitTree() { }
}
public partial class PotionHolder : NGridCardHolder
{
    public override void _Ready() { }
    public override void _ExitTree() { }
}
public partial class PotionButton : NButton
{
    public override void _EnterTree() { }
    public override void _Ready() { }
    public override void _ExitTree() { }
    protected override void OnRelease() { }
}

public partial class SelectionProbe : Node
{
    static int checks, encodes, holderPresses, skipReleases;
    static byte[] raw = [];
    static CardModel[] cards = [];
    static readonly TaskCompletionSource<IEnumerable<CardModel>> Result = new();
    static T Blank<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    static void Set(object o, string name, object? value) => AccessTools.Field(o.GetType(), name).SetValue(o, value);
    static T Get<T>(object o, string name) => (T)AccessTools.Field(o.GetType(), name).GetValue(o)!;
    static void Call(object o, string name, params object[] args) => AccessTools.Method(o.GetType(), name).Invoke(o, args);
    static void Check(bool pass, string name)
    {
        if (!pass) throw new InvalidOperationException(name);
        checks++;
    }
    static CardModel Card<T>(string name) where T : CardModel
    {
        var card = Blank<T>();
        Set(card, "<Id>k__BackingField", new ModelId("CARD", name));
        return card;
    }

    // Only this boundary is substituted. Never give the engine the recorded
    // frame if a native card, its original index, or the Skip action changed.
    static bool Encode(Decision __0, string __1, string __2, ref LiveFrame __result)
    {
        var choices = __0.Choices;
        var session = (RunSession)AccessTools.Field(typeof(LiveCapture), "context").GetValue(null)!;
        int n = BitConverter.ToInt32(raw, 8);
        int labelsOffset = 140 + (37 * n + 25 * 4) * 4;
        var labels = JsonSerializer.Deserialize<string[]>(raw.AsSpan(labelsOffset))!;
        if (__0.Kind != DecisionKind.CardSelect || __2 != "policy" || !__1.Contains(":choose:")
            || choices.Count != 4 || labels.Length != 4 || labels[3] != "确认"
            || session.Selecting is not { Min: 0, Max: 1, Cancelable: false, Info.Method: "FromChooseACardScreen" }
            || session.SelectedIndices.Count != 0 || choices[3].Kind != ActionKind.ConfirmSelection
            || choices[3].Label != "Skip card selection")
            throw new InvalidOperationException("Unexpected optional selection");
        for (int i = 0; i < 3; i++)
            if (choices[i].Kind != ActionKind.SelectCard || !ReferenceEquals(choices[i].A, cards[i])
                || labels[i] != "选 " + cards[i].Id.Entry)
                throw new InvalidOperationException("Card identity/order mismatch");
        encodes++;
        var content = (byte[])raw.Clone();
        Array.Clear(content, 52, 8);
        __result = new LiveFrame(raw, LiveCapture.Hash(raw), LiveCapture.Hash(content) + ":" + __1, __0, __1, __2);
        return false;
    }

    PotionScreen Screen()
    {
        var screen = new PotionScreen();
        var row = new Control();
        var skip = new PotionButton { Name = "SkipButton" };
        Set(screen, "_cards", cards);
        Set(screen, "_canSkip", true);
        Set(screen, "_cardRow", row);
        Set(screen, "_completionSource", Result);
        Set(screen, "_openedTicks", unchecked(Time.GetTicksMsec() - 2000));
        foreach (var card in cards)
        {
            var holder = new PotionHolder();
            var hitbox = new PotionButton();
            Set(holder, "_baseCard", card);
            Set(holder, "_hitbox", hitbox);
            holder.AddChild(hitbox);
            row.AddChild(holder);
            holder.Connect(NCardHolder.SignalName.Pressed, Callable.From<NCardHolder>(h =>
            {
                holderPresses++;
                Call(screen, "SelectHolder", h);
            }));
        }
        skip.Connect(NButton.SignalName.Released, Callable.From<NButton>(b =>
        {
            skipReleases++;
            Call(screen, "OnSkipButtonReleased", b);
        }));
        screen.AddChild(row);
        screen.AddChild(skip);
        AddChild(screen);
        return screen;
    }

    public override async void _Ready()
    {
        try
        {
            string Env(string name) => System.Environment.GetEnvironmentVariable(name) ?? throw new Exception(name);
            string mode = Env("SELECTION_MODE");
            bool power = Env("SELECTION_PROMPT") == "power";
            raw = File.ReadAllBytes(Path.Combine(Env("ARCHITECT_FRAMES"), Env("SELECTION_PROMPT") + ".bin"));
            cards = power
                ? [Card<Cruelty>("CRUELTY"), Card<Inferno>("INFERNO"), Card<DemonForm>("DEMON_FORM")]
                : [Card<TrueGrit>("TRUE_GRIT"), Card<OneTwoPunch>("ONE_TWO_PUNCH"), Card<PrimalForce>("PRIMAL_FORCE")];
            var patch = new Harmony("slay2pilot.test.selection");
            patch.Patch(AccessTools.Method(typeof(LiveCapture), "Encode"), prefix: new HarmonyMethod(typeof(SelectionProbe), nameof(Encode)));
            var state = Blank<RunState>();
            var player = Blank<Player>();
            var iron = Blank<Ironclad>();
            var body = Blank<Creature>();
            Set(iron, "<Id>k__BackingField", new ModelId("CHARACTER", "IRONCLAD"));
            Set(player, "<Character>k__BackingField", iron);
            Set(player, "<NetId>k__BackingField", 13UL);
            Set(player, "_runState", state);
            Set(body, "_currentHp", BitConverter.ToInt32(raw, 32));
            Set(body, "_maxHp", BitConverter.ToInt32(raw, 36));
            Set(player, "<Creature>k__BackingField", body);
            Set(state, "_players", new List<Player> { player });
            Set(state, "_currentRooms", new List<AbstractRoom> { Blank<CombatRoom>() });
            Set(RunManager.Instance, "<State>k__BackingField", state);
            LocalContext.NetId = 13UL;
            var game = new NGame();
            var run = new NRun();
            var scenes = new NSceneContainer();
            var rooms = new NSceneContainer();
            var global = new NGlobalUi();
            var stack = new NOverlayStack();
            var singleton = AccessTools.Field(typeof(NGame), "<Instance>k__BackingField");
            singleton.SetValue(null, game);
            Set(game, "<RootSceneContainer>k__BackingField", scenes);
            Set(scenes, "_currentScene", run);
            Set(run, "_roomContainer", rooms);
            Set(run, "<GlobalUi>k__BackingField", global);
            Set(global, "<Overlays>k__BackingField", stack);
            var screen = Screen();
            Get<List<IOverlayScreen>>(stack, "_overlays").Add(screen);
            Check(ReferenceEquals(NOverlayStack.Instance?.Peek(), screen), "Native overlay routing");
            var cfg = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllBytes(Env("ARCHITECT_CONFIG")))!;
            var controller = new BridgeController(cfg, GetTree());
            var gate = Get<DecisionGate>(controller, "gate");
            var layer = new CanvasLayer();
            Call(controller, "BuildPanel", layer, OS.GetUserDataDir());
            Call(controller, "BeginListening", layer);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            void Tick()
            {
                Set(controller, "elapsed", 1d);
                Call(controller, "Tick");
                if (File.Exists(Path.Combine(OS.GetUserDataDir(), "slay2pilot-errors.jsonl")))
                    throw new Exception("Controller recorded an integration error");
            }
            var skip = screen.GetNode<PotionButton>("SkipButton");
            skip.Hide();
            Check(LiveCapture.Capture(out var status) == null && status == "Waiting for selection settlement",
                "Hidden Skip cannot silently remove a legal option");
            skip.Show();
            Check(LiveCapture.Capture(out status)?.Decision.Choices.Count == 4 && status == "Card selection",
                "Native capture with all four choices");
            for (int t = 0; t < 250 && gate.Shown == null; t++)
            {
                Tick();
                await ToSignal(GetTree().CreateTimer(.02), SceneTreeTimer.SignalName.Timeout);
            }
            int best = power ? 2 : 0;
            Check(gate.Shown is { Count: 4, Selection: null } && gate.Recommended == best, "Unexpected engine recommendation");
            var reply = Get<PolicyReply>(Get<object>(controller, "advice"), "reply");
            Check(reply.Probabilities.Count == 4 && reply.Action == best && reply.StateId == LiveCapture.Hash(raw),
                "Panel displays the matching engine response");
            bool Untouched() => holderPresses == 0 && skipReleases == 0 && !Result.Task.IsCompleted && LiveCapture.Steps == 0;
            for (int i = 0; i < 4; i++) Tick();
            Check(!gate.Armed && !gate.Automatic && Untouched() && gate.RequestId == 1, "No dispatch in advice mode");
            Button ButtonFor(string id) => Get<Button>(controller, id);
            void Press(string id)
            {
                var button = ButtonFor(id);
                if (button.Disabled || !button.IsVisibleInTree()) throw new Exception("Unavailable panel button " + id);
                button.EmitSignal(BaseButton.SignalName.ButtonDown);
                if (!Untouched() || gate.Armed || gate.Automatic) throw new Exception("Pointer-down issued permission");
                button.EmitSignal(BaseButton.SignalName.Pressed);
            }
            if (mode == "skip")
            {
                Check(ButtonFor("play").Disabled, "Player choice initially disabled");
                Press(power ? "next" : "previous");
                var selected = Get<Label>(controller, "selection").Text;
                Check(gate.Shown?.Selection == 3 && gate.Recommended == best && selected.Contains("跳过选牌")
                    && selected.Contains(PolicyReply.Percent(reply.Probability(3))), "Skip and its probability selected");
                Tick();
                Check(Untouched() && !gate.Armed && !gate.Automatic, "Browsing never dispatches");
                Press("play");
            }
            else Press(mode == "step" ? "step" : "automatic");
            Check(Untouched() && gate.Automatic == (mode == "automatic") && gate.Armed == (mode != "automatic"),
                "Explicit panel authorization before dispatch");
            int before = encodes;
            Tick();
            Check(encodes == before + 1 && LiveCapture.Steps == 1 && Result.Task.IsCompletedSuccessfully,
                "One fresh capture and one completed dispatch");
            var returned = Result.Task.Result.ToArray();
            bool skipped = mode == "skip";
            Check(skipped ? returned.Length == 0 : returned.Length == 1 && ReferenceEquals(returned[0], cards[best]),
                "Game returned the intended native card or empty selection");
            Check(holderPresses == (skipped ? 0 : 1) && skipReleases == (skipped ? 1 : 0),
                "Exactly the expected native callback");
            for (int i = 0; i < 4; i++) Tick();
            Check(LiveCapture.Capture(out status) == null && status == "Waiting for selection settlement",
                "Resolved overlay no longer offers a decision");
            Check(holderPresses + skipReleases == 1 && LiveCapture.Steps == 1 && gate.RequestId == 1
                && gate.Shown == null && !gate.Armed && gate.Automatic == (mode == "automatic"),
                "No duplicate request or callback after four extra ticks");
            Call(controller, "Close");
            singleton.SetValue(null, null);
            foreach (var node in new Node[] { screen, stack, global, rooms, run, scenes, game }) node.Free();
            GD.Print("SELECTION_OK " + JsonSerializer.Serialize(new
            {
                checks, recommended = best, probabilities = reply.Probabilities,
                holder_presses = holderPresses, skip_releases = skipReleases,
                returned = skipped ? "Skip" : returned[0].Id.Entry
            }));
            GetTree().Quit();
        }
        catch (Exception e) { GD.PrintErr(e); GetTree().Quit(1); }
    }
}
