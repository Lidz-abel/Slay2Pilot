using Godot;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using Sts2Headless;

namespace StsLab;

internal static class LiveSelection
{
    private static object? canceledRoom;

    public static bool Capture(RunSession context, out Decision? decision, out string identity, out bool uiOnly)
    {
        decision = null; identity = ""; uiOnly = false;
        var overlay = NOverlayStack.Instance?.Peek();
        if (overlay is NChooseACardSelectionScreen choose)
        {
            decision = CaptureChoice(context, choose, out identity, out uiOnly);
            return true;
        }
        var hand = NPlayerHand.Instance;
        Node? screen = overlay as Node;
        IReadOnlyList<CardModel> cards;
        IReadOnlyCollection<CardModel> selected;
        CardSelectorPrefs prefs;
        Action<CardModel> click;
        NClickableControl? confirm = null, cancel = null;
        bool preview = false;
        if (overlay is NCardGridSelectionScreen grid &&
            grid is NDeckCardSelectScreen or NDeckUpgradeSelectScreen or NDeckEnchantSelectScreen
                or NDeckTransformSelectScreen or NCombatPileCardSelectScreen or NSimpleCardSelectScreen)
        {
            if (!grid.IsVisibleInTree() || !grid.IsNodeReady()) return true;
            cards = NativeAccess.Read<IReadOnlyList<CardModel>>(grid, "_cards");
            prefs = NativeAccess.Read<CardSelectorPrefs>(grid, "_prefs");
            selected = NativeAccess.Read<HashSet<CardModel>>(grid, "_selectedCards");
            foreach (var path in new[] { "%UpgradeSinglePreviewContainer", "%UpgradeMultiPreviewContainer",
                         "%EnchantSinglePreviewContainer", "%EnchantMultiPreviewContainer", "%PreviewContainer" })
                if (grid.GetNodeOrNull<Control>(path)?.IsVisibleInTree() == true) preview = true;
            // The native click handler takes the model identity, including cards
            // outside the grid's scroll window. Never index virtualized holders.
            click = card => NativeAccess.Call(grid, "OnCardClicked", card);
            var confirms = LiveCapture.Descendants<NConfirmButton>(grid).Where(Enabled).ToList();
            if (confirms.Count > 1) throw new InvalidOperationException("Ambiguous selection confirmation");
            confirm = confirms.SingleOrDefault();
            cancel = grid.GetNodeOrNull<NBackButton>("%Close");
        }
        else if (overlay is null && hand?.IsInCardSelection == true)
        {
            screen = hand;
            if (!hand.IsVisibleInTree()) return true;
            prefs = NativeAccess.Read<CardSelectorPrefs>(hand, "_prefs");
            var filter = NativeAccess.Read<Func<CardModel, bool>?>(hand, "_currentSelectionFilter");
            cards = PileType.Hand.GetPile(RunSession.State.Players[0]).Cards.Where(c => filter?.Invoke(c) ?? true).ToList();
            selected = NativeAccess.Read<List<CardModel>>(hand, "_selectedCards");
            click = card =>
            {
                var holder = hand.ActiveHolders.Single(h => ReferenceEquals(h.CardModel, card));
                holder.EmitSignal(NCardHolder.SignalName.Pressed, holder);
            };
            confirm = hand.GetNodeOrNull<NConfirmButton>("%SelectModeConfirmButton");
            preview = NativeAccess.Read<Control>(hand, "_upgradePreviewContainer").IsVisibleInTree();
        }
        else return false;

        var info = SelectionContextTracker.Current
            ?? throw new InvalidOperationException("Selection purpose unavailable; reopen the run with the Mod loaded");
        int max = Math.Min(prefs.MaxSelect, cards.Count), min = Math.Min(prefs.MinSelect, max);
        if (info.Method == "FromDeckForUpgrade" && max > 0) min = Math.Max(min, 1);
        // Preserve native metadata for the encoder. Upgrade no-cancel/minimum
        // restrictions apply to the policy candidates, not to the observed prefs.
        context.Selecting = new PendingCardChoice(cards, prefs.MinSelect, prefs.MaxSelect, prefs.Cancelable, info);
        context.SelectedIndices = cards.Select((card, i) => (card, i)).Where(x => selected.Contains(x.card)).Select(x => x.i).ToList();
        if (context.SelectedIndices.Count != selected.Count) throw new InvalidOperationException("Selection contains an unknown card");
        identity = $"selection:{screen!.GetInstanceId()}:{preview}:{confirm?.GetInstanceId()}:{Enabled(confirm)}";
        if (preview || selected.Count >= max)
        {
            if (!Enabled(confirm)) return true;
            uiOnly = true;
            decision = new Decision(DecisionKind.CardSelect) { Selected = selected.Count, Context = "UI confirmation" }
                .Add(ActionKind.ConfirmSelection, "Confirm selected cards", () => confirm!.ForceClick());
            return true;
        }
        if (min == max && max == cards.Count && !prefs.Cancelable)
        {
            // Upstream resolves mandatory all-card choices without a policy
            // decision. Native UI may still need sequential clicks/confirmation.
            var required = cards.First(c => !selected.Contains(c));
            uiOnly = true;
            decision = new Decision(DecisionKind.CardSelect) { Selected = selected.Count }
                .Add(ActionKind.SelectCard, "Select required card: " + required.Title, () => click(required), required);
            return true;
        }
        decision = Build(context.Selecting, context.SelectedIndices, click,
            Enabled(confirm) ? () => confirm!.ForceClick() : null,
            Enabled(cancel) && !ReferenceEquals(canceledRoom, RunSession.State.CurrentRoom)
                ? () => { canceledRoom = RunSession.State.CurrentRoom; cancel!.ForceClick(); } : null);
        if (decision.Choices.Count == 0) decision = null;
        return true;
    }

    internal static bool Enabled(NClickableControl? button) => button is not null && button.IsEnabled && button.IsVisibleInTree();

    internal static NClickableControl? SkipButton(NChooseACardSelectionScreen screen) =>
        NativeAccess.Read<bool>(screen, "_canSkip") ? screen.GetNodeOrNull<NClickableControl>("SkipButton") : null;

    // v115 FromChooseACardScreen has no CardSelectorPrefs. Passing a null prompt
    // to its constructor throws. Mirror the command's own limits and source tag.
    internal static Decision? CaptureChoice(RunSession context, NChooseACardSelectionScreen screen,
        out string identity, out bool uiOnly)
    {
        identity = "";
        uiOnly = false;
        if (!screen.IsVisibleInTree() || !screen.IsNodeReady() || screen.IsQueuedForDeletion()
            || NativeAccess.Read<bool>(screen, "_screenComplete") || NativeAccess.Read<bool>(screen, "_cardSelected")
            || Time.GetTicksMsec() - NativeAccess.Read<ulong>(screen, "_openedTicks") <= 350
            || NativeAccess.Read<TaskCompletionSource<IEnumerable<CardModel>>?>(screen, "_completionSource") is not { } done
            || done.Task.IsCompleted) return null;

        var cards = NativeAccess.Read<IReadOnlyList<CardModel>>(screen, "_cards");
        var row = NativeAccess.Read<Control>(screen, "_cardRow");
        var holders = row.GetChildren().OfType<NGridCardHolder>()
            .Where(h => h.IsNodeReady() && !h.IsQueuedForDeletion() && h.IsVisibleInTree() && Enabled(h.Hitbox)).ToList();
        if (cards.Count == 0 || cards.Any(card => holders.Count(h => ReferenceEquals(h.CardModel, card)) != 1)) return null;
        bool canSkip = NativeAccess.Read<bool>(screen, "_canSkip");
        var skip = SkipButton(screen);
        if (canSkip && !Enabled(skip)) return null; // Do not request an incomplete set of actions.
        identity = $"selection:{screen.GetInstanceId()}:choose:{skip?.GetInstanceId()}";
        var info = new SelectInfo(null, null, nameof(CardSelectCmd.FromChooseACardScreen), null);
        context.Selecting = new PendingCardChoice(cards, canSkip ? 0 : 1, 1, false, info);
        context.SelectedIndices = Array.Empty<int>();
        // The upstream selector resolves a mandatory singleton without a policy step.
        uiOnly = !canSkip && cards.Count == 1;
        return Build(context.Selecting, context.SelectedIndices, card =>
        {
            var holder = holders.Single(h => ReferenceEquals(h.CardModel, card));
            if (done.Task.IsCompleted || !Enabled(holder.Hitbox)) throw new InvalidOperationException("Card selection changed");
            holder.EmitSignal(NCardHolder.SignalName.Pressed, holder);
        }, canSkip ? () =>
        {
            if (done.Task.IsCompleted || !Enabled(skip)) throw new InvalidOperationException("Skip selection changed");
            skip!.ForceClick();
        } : null, null);
    }

    // Also exercised offline against upstream selection decisions using the
    // same native CardModel objects and purpose/selected metadata.
    internal static Decision Build(PendingCardChoice pc, IReadOnlyList<int> selected,
        Action<CardModel> click, Action? confirm, Action? cancel)
    {
        int max = Math.Min(pc.Max, pc.Options.Count), min = Math.Min(pc.Min, max);
        if (pc.Info?.Method == "FromDeckForUpgrade" && max > 0) min = Math.Max(1, min);
        var d = new Decision(DecisionKind.CardSelect) { Selected = selected.Count };
        bool upgrade = pc.Info?.Method.Contains("ForUpgrade") == true;
        if (selected.Count < max)
            for (int i = 0; i < pc.Options.Count; i++)
            {
                if (selected.Contains(i)) continue;
                var card = pc.Options[i];
                d.Add(ActionKind.SelectCard, "Select " + card.Id.Entry, () => click(card), card,
                    upgrade ? Observation.UpgradedCopy(card) : null);
            }
        if (selected.Count >= min && confirm is not null)
            d.Add(ActionKind.ConfirmSelection, pc.Info?.Method == nameof(CardSelectCmd.FromChooseACardScreen)
                ? "Skip card selection" : "Confirm selection", confirm);
        if (pc.Cancelable && pc.Info?.Method != "FromDeckForUpgrade" && selected.Count == 0 && cancel is not null)
            d.Add(ActionKind.Leave, "Cancel selection", cancel);
        return d;
    }
}
