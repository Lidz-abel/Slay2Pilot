using Godot;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Relics;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic;
using MegaCrit.Sts2.Core.Runs;
using Sts2Headless;

namespace StsLab;

internal static class LiveTreasure
{
    public static bool CaptureSelection(out Decision? decision, out string identity)
    {
        decision = null; identity = "";
        if (NOverlayStack.Instance?.Peek() is not NChooseARelicSelection screen) return false;
        if (!screen.IsNodeReady() || !screen.IsVisibleInTree() || NativeAccess.Read<bool>(screen, "_screenComplete")) return true;
        var relics = NativeAccess.Read<IReadOnlyList<RelicModel>>(screen, "_relics");
        var holders = LiveCapture.Descendants<NRelicBasicHolder>(screen).ToList();
        if (relics.Any(r => !holders.Any(h => ReferenceEquals(h.Relic.Model, r) && LiveSelection.Enabled(h)))) return true;
        var skip = NativeAccess.Read<NClickableControl>(screen, "_skipButton");
        identity = $"relic-selection:{screen.GetInstanceId()}";
        // This native screen has no separate upstream decision kind. Use the
        // existing relic-candidate representation; never choose by list order.
        // No outside potion actions: the overlay does not expose those controls.
        decision = Build(relics, r => holders.Single(h => ReferenceEquals(h.Relic.Model, r)).ForceClick(),
            LiveSelection.Enabled(skip) ? () => skip.ForceClick() : null, outsidePotions: false);
        return true;
    }

    public static bool CaptureRoom(out Decision? decision, out string identity, out string source)
    {
        decision = null; identity = ""; source = "ui";
        if (RunSession.State.CurrentRoom is not MegaCrit.Sts2.Core.Rooms.TreasureRoom) return false;
        var tree = (SceneTree)Godot.Engine.GetMainLoop();
        var room = LiveCapture.Descendants<NTreasureRoom>(tree.Root).SingleOrDefault(r => r.IsVisibleInTree());
        if (room is null || !room.IsNodeReady()) return true;
        bool opened = NativeAccess.Read<bool>(room, "_isRelicCollectionOpen");
        var chest = NativeAccess.Read<NClickableControl>(room, "_chestButton");
        var proceed = room.ProceedButton;
        identity = $"treasure:{room.GetInstanceId()}:{opened}:{proceed.IsSkip}";
        if (!opened)
        {
            if (LiveSelection.Enabled(chest))
                decision = new Decision(DecisionKind.Treasure).Add(ActionKind.Leave, "Open chest", () => chest.ForceClick());
            else if (LiveSelection.Enabled(proceed) && !proceed.IsSkip)
                decision = new Decision(DecisionKind.Treasure).Add(ActionKind.Leave, "Proceed from treasure", () => proceed.ForceClick());
            return true;
        }
        var collection = NativeAccess.Read<NTreasureRoomRelicCollection>(room, "_relicCollection");
        if (!collection.IsVisibleInTree() || !collection.IsNodeReady()
            || collection.RelicPickingFinished().IsCompleted
            || Time.GetTicksMsec() - NativeAccess.Read<ulong>(collection, "_openedTicks") <= 200) return true;
        var relics = RunManager.Instance.TreasureRoomRelicSynchronizer.CurrentRelics;
        if (relics is null || relics.Count == 0) return true; // Native empty-chest flow finishes asynchronously.
        var holders = collection.HoldersInUse;
        if (relics.Any(r => !holders.Any(h => ReferenceEquals(h.Relic.Model, r) && LiveSelection.Enabled(h)))) return true;
        void Pick(RelicModel r) => holders.Single(h => ReferenceEquals(h.Relic.Model, r)).ForceClick();
        if (relics.Count == 1 && LiveRewards.IsNoDownside(relics[0]))
        {
            source = "default";
            decision = new Decision(DecisionKind.Treasure).Add(ActionKind.PickRelic, "Collect " + relics[0].Title.GetFormattedText(), () => Pick(relics[0]), relics[0]);
        }
        else
        {
            // Native skip unlocks after its animation. Wait for the complete
            // trained candidate set instead of recommending from a partial set.
            if (!LiveSelection.Enabled(proceed) || !proceed.IsSkip) return true;
            source = "policy";
            decision = Build(relics, Pick, () => proceed.ForceClick());
        }
        return true;
    }

    internal static Decision Build(IReadOnlyList<RelicModel> relics, Action<RelicModel> choose, Action? skip, bool outsidePotions = true)
    {
        var d = new Decision(DecisionKind.Treasure);
        foreach (var relic in relics)
            d.Add(ActionKind.PickRelic, "Take " + relic.Title.GetFormattedText(), () => choose(relic), relic);
        if (skip is not null) d.Add(ActionKind.SkipRelic, "Skip relic", skip);
        if (outsidePotions) LivePotions.AddOutsideCombat(d);
        return d;
    }
}
