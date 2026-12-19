using Godot;
using MegaCrit.Sts2.Core.Entities.CardRewardAlternatives;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Rewards;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Rewards;
using Sts2Headless;

namespace StsLab;

internal static class LiveRewards
{
    private static HashSet<string> noDownside = new();
    public static void Configure(string directory) => noDownside = File.ReadAllLines(Path.Combine(directory, "no_downside_relics.txt"))
        .Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).ToHashSet();
    internal static bool IsNoDownside(RelicModel relic) => noDownside.Contains(relic.Id.Entry);
    internal static NProceedButton ProceedButton(NRewardsScreen screen) =>
        NativeAccess.Read<NProceedButton>(screen, "_proceedButton");

    // In 0.115 UpdateScreenState fades the reward list and marks it complete
    // before the player presses Proceed. Only the terminal overlay stays open.
    internal static NRewardsScreen? ParentRewards(IOverlayScreen? top, IEnumerable<IOverlayScreen> overlays) =>
        top as NRewardsScreen ?? overlays.OfType<NRewardsScreen>().LastOrDefault(s => !s.IsComplete);

    internal static bool ReadyToProceed(NRewardsScreen screen, NProceedButton button) =>
        NativeAccess.Read<bool>(screen, "_isTerminal") &&
        !NativeAccess.Read<bool>(screen, "_disableProceedForever") &&
        NativeAccess.Read<List<Control>>(screen, "_rewardButtons").Count == 0 &&
        !button.IsSkip && LiveSelection.Enabled(button);

    public static void UpdateContext()
    {
        RewardsFlow.Reset();
        var stack = NOverlayStack.Instance;
        if (stack is null) return;
        var top = stack.Peek();
        var rewards = ParentRewards(top, NativeAccess.Read<List<IOverlayScreen>>(stack, "_overlays"));
        if (rewards is null || !rewards.IsNodeReady()) return;
        var set = NativeAccess.Read<RewardsSet>(rewards, "_rewardsSet");
        var skipped = NativeAccess.Read<List<Control>>(rewards, "_skippedRewardButtons").OfType<NRewardButton>()
            .Select(b => b.Reward).OfType<Reward>().ToHashSet();
        RewardsFlow.ActiveAttempted = skipped;
        if (top is NCardRewardSelectionScreen cards && cards.IsNodeReady())
        {
            var options = NativeAccess.Read<IReadOnlyList<CardCreationResult>>(cards, "_options");
            RewardsFlow.ActiveSet = set;
            RewardsFlow.ActiveChoice = set.Rewards.OfType<CardReward>().SingleOrDefault(r => r.Cards.Any(c => options.Any(o => ReferenceEquals(c, o.Card))));
            if (RewardsFlow.ActiveChoice is null) throw new InvalidOperationException("Card reward has no matching parent reward");
        }
        else if (ReferenceEquals(top, rewards)) RewardsFlow.Pending = new PendingRewards(set, skipped);
    }

    public static bool Capture(out Decision? d, out string identity, out string source)
    {
        d = null; identity = ""; source = "policy";
        var overlay = NOverlayStack.Instance?.Peek();
        if (overlay is not (NRewardsScreen or NCardRewardSelectionScreen or NChooseABundleSelectionScreen)) return false;
        var node = (Control)overlay;
        if (!node.IsNodeReady() || !node.IsVisibleInTree()) return true;
        identity = $"reward:{node.GetInstanceId()}";
        if (overlay is NRewardsScreen screen)
        {
            if (RewardsFlow.Pending is not { } pending ||
                !ReferenceEquals(pending.Set, NativeAccess.Read<RewardsSet>(screen, "_rewardsSet"))) return true;
            var proceed = ProceedButton(screen);
            if (screen.IsComplete)
            {
                if (!ReadyToProceed(screen, proceed) || pending.Available.Count != 0) return true;
                identity += ":complete";
                // The simulator still offers Leave at index zero plus eligible
                // potions. Retain the Leave option even when it is the only choice.
                d = BuildRewards(pending, _ => throw new InvalidOperationException("Completed rewards changed"),
                    () => proceed.ForceClick());
                return true;
            }
            var buttons = LiveCapture.Descendants<NRewardButton>(screen).Where(b => LiveSelection.Enabled(b) && b.Reward is not null).ToList();
            if (pending.Available.Any(r => !buttons.Any(b => ReferenceEquals(b.Reward, r)))) return true;
            Action Take(Reward r)
            {
                var button = buttons.SingleOrDefault(b => ReferenceEquals(b.Reward, r))
                    ?? throw new InvalidOperationException("Reward has no enabled native button");
                return () => button.ForceClick();
            }
            // Match frozen training defaults explicitly, never label them learned.
            var automatic = pending.Available.FirstOrDefault(r => r is GoldReward)
                ?? pending.Available.FirstOrDefault(r => r is RelicReward rr && rr.ParentRewardSet is null && rr.Relic is not null && noDownside.Contains(rr.Relic.Id.Entry));
            if (automatic is not null)
            {
                source = "default";
                d = new Decision(DecisionKind.Rewards).Add(ActionKind.TakeReward, "Collect " + automatic.Description, Take(automatic), automatic);
                return true;
            }
            // Mandatory rewards disable Skip but their reward buttons are still actionable.
            bool canLeave = !pending.Set.DisallowSkipping || pending.Available.Count == 0;
            if (canLeave && !LiveSelection.Enabled(proceed)) return true;
            d = BuildRewards(pending, Take, canLeave ? () => proceed.ForceClick() : null);
        }
        else if (overlay is NCardRewardSelectionScreen cards)
        {
            if (NativeAccess.Read<TaskCompletionSource<int?>?>(cards, "_completionSource") is not { } tcs || tcs.Task.IsCompleted) return true;
            var options = NativeAccess.Read<IReadOnlyList<CardCreationResult>>(cards, "_options");
            var alternatives = NativeAccess.Read<IReadOnlyList<CardRewardAlternative>>(cards, "_extraOptions");
            var holders = LiveCapture.Descendants<NCardHolder>(NativeAccess.Read<Control>(cards, "_cardRow")).ToList();
            var buttons = NativeAccess.Read<Control>(cards, "_rewardAlternativesContainer").GetChildren().OfType<NCardRewardAlternativeButton>().ToList();
            if (buttons.Count != alternatives.Count) throw new InvalidOperationException("Reward alternative/button count mismatch");
            if (holders.Count != options.Count || holders.Any(h => !LiveSelection.Enabled(h.Hitbox)) || buttons.Any(b => !LiveSelection.Enabled(b))) return true;
            d = BuildCards(options, alternatives, card =>
            {
                var holder = holders.Single(h => ReferenceEquals(h.CardModel, card));
                holder.EmitSignal(NCardHolder.SignalName.Pressed, holder);
            }, i => buttons[i].ForceClick());
        }
        else if (overlay is NChooseABundleSelectionScreen bundle)
        {
            if (NativeAccess.Read<TaskCompletionSource<IEnumerable<IReadOnlyList<CardModel>>>>(bundle, "_completionSource").Task.IsCompleted) return true;
            if (NativeAccess.Read<Control>(bundle, "_bundlePreviewContainer").IsVisibleInTree())
            {
                var confirm = NativeAccess.Read<NConfirmButton>(bundle, "_previewConfirmButton");
                if (!LiveSelection.Enabled(confirm)) return true;
                source = "ui"; identity += ":preview";
                d = new Decision(DecisionKind.Bundle).Add(ActionKind.ConfirmSelection, "Confirm selected bundle", () => confirm.ForceClick());
            }
            else
            {
                var bundles = NativeAccess.Read<IReadOnlyList<IReadOnlyList<CardModel>>>(bundle, "_bundles");
                var nodes = LiveCapture.Descendants<NCardBundle>(bundle).Where(b => LiveSelection.Enabled(b.Hitbox)).ToList();
                if (nodes.Count != bundles.Count) return true;
                d = BuildBundles(bundles, i => nodes.Single(n => n.Bundle.SequenceEqual(bundles[i])).Hitbox.ForceClick());
            }
        }
        if (d?.Choices.Count == 0) d = null;
        return true;
    }

    internal static void ShowCards(Decision d, RewardsSet set, CardReward reward)
    {
        var zone = Observation.RewardZone(set, reward);
        foreach (var card in reward.Cards) d.Shown.Add((card, zone, 0));
    }
    internal static Decision BuildRewards(PendingRewards pending, Func<Reward, Action> take, Action? proceed)
    {
        var d = new Decision(DecisionKind.Rewards);
        foreach (var r in pending.Available) d.Add(ActionKind.TakeReward, "Collect " + r.Description, take(r), r);
        foreach (var r in pending.Available.OfType<CardReward>()) ShowCards(d, pending.Set, r);
        if (proceed is not null && (!pending.Set.DisallowSkipping || pending.Available.Count == 0)) d.Add(ActionKind.Leave, "Proceed", proceed);
        LivePotions.AddOutsideCombat(d);
        if (!pending.Set.Player.HasOpenPotionSlots && pending.Set.Rewards.Any(r => r is PotionReward && !r.SuccessfullySelected))
        {
            LivePotions.AddDiscards(d);
            foreach (var r in pending.Set.Rewards.OfType<PotionReward>().Where(r => r.Potion is not null && !r.SuccessfullySelected))
                d.Shown.Add((r, Zone.Offer, 0));
        }
        return d;
    }
    internal static Decision BuildCards(IReadOnlyList<CardCreationResult> cards, IReadOnlyList<CardRewardAlternative> alternatives,
        Action<CardModel> select, Action<int> alternative)
    {
        var d = new Decision(DecisionKind.CardReward);
        if (RewardsFlow.ActiveSet is { } set)
            foreach (var r in RewardsFlow.Unclaimed(set, RewardsFlow.ActiveAttempted, RewardsFlow.ActiveChoice))
            { d.Shown.Add((r, Zone.Offer, 0)); if (r is CardReward cr) ShowCards(d, set, cr); }
        foreach (var result in cards)
        { var card = result.Card; d.Add(ActionKind.PickCardReward, "Take " + card.Title, () => select(card), card); }
        for (int i = 0; i < alternatives.Count; i++)
        { int k = i; d.Add(ActionKind.CardRewardAlt, alternatives[i].OptionId, () => alternative(k), key: Vocab.Alt(alternatives[i].OptionId)); }
        return d;
    }
    internal static Decision BuildBundles(IReadOnlyList<IReadOnlyList<CardModel>> bundles, Action<int> select)
    {
        var d = new Decision(DecisionKind.Bundle);
        for (int i = 0; i < bundles.Count; i++)
        {
            int k = i;
            foreach (var c in bundles[i]) d.Shown.Add((c, i == 0 ? Zone.Pack1 : Zone.Pack2, 0));
            d.Add(ActionKind.PickBundle, "Take bundle " + (i + 1), () => select(k), bundles[i].FirstOrDefault(), f0: i);
        }
        return d;
    }
}
