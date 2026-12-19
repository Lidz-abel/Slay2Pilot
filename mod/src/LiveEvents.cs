using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Events;
using Sphere = MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent.CrystalSphereMinigame;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Events.Custom.CrystalSphere;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Runs;
using Sts2Headless;
using RunSession = Sts2Headless.RunSession;

namespace StsLab;

internal static class LiveEvents
{
    private static Harmony? observer;
    private static Task? optionTask;
    public static void Install()
    {
        if (observer is not null) return;
        observer = new Harmony("stslab.event-tasks");
        observer.Patch(typeof(EventOption).GetMethod(nameof(EventOption.Chosen))!,
            postfix: new HarmonyMethod(typeof(LiveEvents), nameof(Chosen)));
    }
    private static void Chosen(Task __result) => optionTask = __result;
    public static void Close() { observer?.UnpatchAll("stslab.event-tasks"); observer = null; optionTask = null; }
    public static void NewRun() => optionTask = null;

    // NRun.CombatRoom also returns an event's embedded battle scene. Until
    // that layout actually enters combat, its own event options own input.
    internal static bool IsEventBackdrop(NEventRoom? room, NCombatRoom combat) =>
        room?.Layout is NCombatEventLayout { HasCombatStarted: false } layout &&
        ReferenceEquals(layout.EmbeddedCombatRoom, combat);

    public static bool CaptureSphere(out Decision? d, out string identity, out string source)
    {
        d = null; identity = ""; source = "policy";
        if (NOverlayStack.Instance?.Peek() is not NCrystalSphereScreen screen) return false;
        if (!screen.IsNodeReady() || !screen.IsVisibleInTree()) return true;
        var model = NativeAccess.Read<Sphere>(screen, "_entity");
        FakeScreens.CrystalSphere = model;
        identity = $"sphere:{screen.GetInstanceId()}:{model.DivinationCount}:{model.IsFinished}";
        if (model.IsFinished)
        {
            var proceed = NativeAccess.Read<NClickableControl>(screen, "_proceedButton");
            if (!LiveSelection.Enabled(proceed)) return true;
            source = "ui";
            d = new Decision(DecisionKind.Minigame).Add(ActionKind.Leave, "Finish divination", () => proceed.ForceClick());
            return true;
        }
        var small = NativeAccess.Read<NClickableControl>(screen, "_smallDivinationButton");
        var big = NativeAccess.Read<NClickableControl>(screen, "_bigDivinationButton");
        if (!LiveSelection.Enabled(small) || !LiveSelection.Enabled(big)) return true;
        var cells = LiveCapture.Descendants<NCrystalSphereCell>(screen).ToList();
        if (cells.Where(c => c.Entity.IsHidden).Any(c => !LiveSelection.Enabled(c))) return true;
        d = BuildSphere(model, (x, y, tool) =>
        {
            (tool == 0 ? small : big).ForceClick();
            var cell = cells.Single(c => c.Entity.X == x && c.Entity.Y == y);
            // Same async callback used by the Released signal; observe its task.
            return (Task)NativeAccess.Call(screen, "OnCellClicked", cell)!;
        });
        return true;
    }

    public static bool Capture(out Decision? d, out string identity, out string source)
    {
        d = null; identity = ""; source = "policy";
        var screen = NEventRoom.Instance;
        if (screen is null || !screen.IsVisibleInTree()) return false;
        if (!screen.IsNodeReady()) return true;
        var ev = RunManager.Instance.EventSynchronizer.GetLocalEvent();
        if (ev is null) return true;
        if (ev is FakeMerchant { StartedFight: false }) return false; // Shop adapter owns this room.
        identity = $"event:{screen.GetInstanceId()}:{ev.Id.Entry}";
        if (!ev.IsFinished && screen.Layout is NAncientEventLayout ancient)
        {
            var dialogue = NativeAccess.Read<NAncientDialogueHitbox>(ancient, "_dialogueHitbox");
            if (LiveSelection.Enabled(dialogue))
            {
                if (NativeAccess.Read<bool>(dialogue, "_isAnimating")) return true;
                identity += ":dialogue:" + NativeAccess.Read<int>(ancient, "_currentDialogueLine");
                source = "ui";
                d = new Decision(DecisionKind.Event).Add(ActionKind.Leave, "Continue dialogue", () => dialogue.ForceClick());
                return true;
            }
        }
        if (optionTask?.IsFaulted == true) throw new InvalidOperationException("Native event option failed", optionTask.Exception);
        if (optionTask is { IsCompleted: false }) return true;
        // NEventRoom.SetOptions replaces the finished model's empty CurrentOptions
        // with a UI-only Proceed option. It is absent from the headless action list.
        if (ev.IsFinished)
        {
            if (screen.Layout is not { } layout || !layout.IsNodeReady()) return true;
            var visible = layout.OptionButtons.Where(b => !b.IsQueuedForDeletion() && b.IsNodeReady()
                && LiveSelection.Enabled(b)).ToList();
            d = BuildProceed(ev, visible, b => b.ForceClick());
            if (d is null) return true;
            identity += $":proceed:{visible[0].GetInstanceId()}";
            source = "ui";
            return true;
        }
        var buttons = LiveCapture.Descendants<NEventOptionButton>(screen).Where(b =>
            !b.IsQueuedForDeletion() && b.IsNodeReady() && LiveSelection.Enabled(b) &&
            ReferenceEquals(b.Event, ev) && b.MouseFilter != Control.MouseFilterEnum.Ignore).ToList();
        var choices = ev.CurrentOptions.Where(o => !o.IsLocked && o.TextKey != "TRIAL.pages.REJECT.options.DOUBLE_DOWN").ToList();
        if (choices.Count == 0 || choices.Any(o => buttons.Count(b => ReferenceEquals(b.Option, o)) != 1)) return true;
        // A dialogue can present successive equivalent one-choice policy frames.
        // Bind each step to the currently rendered controls, including the
        // model-owned final Proceed, without treating it as a UI-only click.
        if (screen.Layout is NCombatEventLayout)
            identity += ":options:" + string.Join(",", buttons.Select(b => b.GetInstanceId()));
        d = Build(ev, opt =>
        {
            var button = buttons.Single(b => ReferenceEquals(b.Option, opt));
            if (!LiveSelection.Enabled(button) || button.IsQueuedForDeletion() || opt.IsLocked ||
                !ev.CurrentOptions.Any(o => ReferenceEquals(o, opt)))
                throw new InvalidOperationException("Event changed during selection");
            button.ForceClick();
        });
        return true;
    }

    internal static Decision? BuildProceed(EventModel ev, IReadOnlyList<NEventOptionButton> visible,
        Action<NEventOptionButton> click)
    {
        if (!ev.IsFinished || visible.Count != 1) return null;
        var button = visible[0];
        if (!ReferenceEquals(button.Event, ev) || button.Option is not { IsProceed: true, IsLocked: false } option)
            return null;
        return new Decision(DecisionKind.Event).Add(ActionKind.Leave, "Continue after event",
            () => click(button), option);
    }

    internal static Decision Build(EventModel ev, Action<EventOption> choose)
    {
        var d = new Decision(DecisionKind.Event) { Context = ev.Id.Entry };
        foreach (var opt in ev.CurrentOptions)
            if (!opt.IsLocked && opt.TextKey != "TRIAL.pages.REJECT.options.DOUBLE_DOWN")
                d.Add(ActionKind.EventOption, opt.TextKey, () => choose(opt), opt, HoverObject(opt));
        LivePotions.AddOutsideCombat(d);
        return d;
    }
    internal static object? HoverObject(EventOption opt)
    {
        if (opt.HoverTips is null) return null;
        foreach (var tip in opt.HoverTips)
        {
            object? m = tip is CardHoverTip card ? card.Card : tip is HoverTip other ? other.CanonicalModel : null;
            if (m is CardModel or PotionModel || m is RelicModel relic && relic.Id != opt.Relic?.Id) return m;
        }
        return null;
    }
    internal static Decision BuildSphere(Sphere model, Func<int, int, int, Task> choose)
    {
        var d = new Decision(DecisionKind.Minigame);
        for (int x = 0; x < model.GridSize.X; x++)
            for (int y = 0; y < model.GridSize.Y; y++)
            {
                if (!model.cells[x, y].IsHidden) continue;
                int cx = x, cy = y;
                d.Add(ActionKind.MinigameCell, $"Small tool ({x},{y})", () => choose(cx, cy, 0), f0: x, f1: y, f2: 0);
                d.Add(ActionKind.MinigameCell, $"Large tool ({x},{y})", () => choose(cx, cy, 1), f0: x, f1: y, f2: 1);
            }
        return d;
    }
}
