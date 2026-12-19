using System.Security.Cryptography;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Runs;
using Sts2Headless;

namespace StsLab;

public sealed record LiveFrame(byte[] Raw, string StateId, string ContentId, Decision Decision,
    string UiIdentity = "", string DecisionSource = "policy")
{
    public string ControlId => StateId + ":" + UiIdentity;
    public bool UiOnly => DecisionSource != "policy";
}

public static class LiveCapture
{
    private static readonly RunSession context = new();
    public static int Steps { get => context.Steps; set => context.Steps = value; }

    public static void Configure(string directory)
    {
        Vocab.Load(Path.Combine(directory, "vocab.txt"));
        if (Vocab.Count < 100) throw new InvalidOperationException("Missing vocabulary");
        Observation.FormatOverride = 29;
        Observation.Privileged = false;
        Observation.FutureContent = false;
        Observation.Oracle = false;
        Observation.RouteSummary = true;
        UiFlows.Install();
        SelectionContextTracker.Install();
        LiveRewards.Configure(directory);
        LiveEvents.Install();
        LiveShop.Install();
        LiveRest.Install();
    }

    public static void Close() { UiFlows.Dispose(); SelectionContextTracker.Close(); LiveEvents.Close(); LiveShop.Close(); LiveRest.Close(); }
    public static void NewRun() { context.Steps = 0; LiveEvents.NewRun(); }

    public static IEnumerable<T> Descendants<T>(Node node) where T : Node
    {
        if (node is T found) yield return found;
        foreach (Node child in node.GetChildren())
            foreach (T descendant in Descendants<T>(child)) yield return descendant;
    }

    public static LiveFrame? Capture(out string status)
    {
        status = "Waiting for a supported stable decision";
        if (!RunManager.Instance.IsInProgress) return null;
        var run = RunSession.State;
        if (run.Players.Count != 1 || run.Players[0].Character.Id.Entry != "IRONCLAD")
            throw new NotSupportedException("Only single-player Ironclad is supported");
        if (run.IsGameOver) { status = "Run ended"; return null; }
        if (RunManager.Instance.IsPaused) { status = "Game paused: resume the game before requesting advice"; return null; }
        bool changingRooms = RunManager.Instance.IsChangingRooms || RunManager.Instance.IsCleaningUp;
        context.Selecting = null;
        context.SelectedIndices = Array.Empty<int>();
        FakeScreens.CrystalSphere = null;
        SelectionContextTracker.SyncPotion();
        if (LiveTransitions.Capture(out var tutorial, out var tutorialIdentity, out var tutorialStatus))
        {
            status = tutorialStatus;
            return tutorial is null ? null : Encode(tutorial, tutorialIdentity, "ui");
        }
        if (!changingRooms && LiveMap.Capture(out var mapDecision, out var mapIdentity, out var mapStatus))
        {
            status = mapStatus;
            return mapDecision is null ? null : Encode(mapDecision, mapIdentity);
        }
        LiveRewards.UpdateContext();
        if (LiveSelection.Capture(context, out var selection, out var identity, out var uiOnly))
        {
            status = selection is null ? "Waiting for selection settlement" : "Card selection";
            return selection is null ? null : Encode(selection, identity, uiOnly ? "ui" : "policy");
        }
        if (LiveRewards.Capture(out var rewards, out identity, out var origin))
        {
            status = rewards is null ? "Waiting for reward settlement" :
                identity.EndsWith(":complete", StringComparison.Ordinal) ? "Rewards complete" : "Rewards";
            return rewards is null ? null : Encode(rewards, identity, origin);
        }
        if (LiveEvents.CaptureSphere(out var sphere, out identity, out origin))
        {
            status = sphere is null ? "Waiting for event settlement" : "Divination";
            return sphere is null ? null : Encode(sphere, identity, origin);
        }
        if (LiveTreasure.CaptureSelection(out var relicChoice, out identity))
        {
            status = relicChoice is null ? "Waiting for treasure settlement" : "Relic selection";
            return relicChoice is null ? null : Encode(relicChoice, identity);
        }
        if (NOverlayStack.Instance?.Peek() is not null)
        { status = "Unsupported overlay: pause and complete manually"; return null; }
        // Entering a room can itself await a native selection/reward overlay.
        // Capture those first, but never dispatch an old room/map during travel.
        if (changingRooms) { status = "Waiting for room transition"; return null; }
        if (!CombatManager.Instance.IsInProgress && NCombatRoom.Instance is { } completedCombat &&
            completedCombat.IsVisibleInTree() && !LiveEvents.IsEventBackdrop(NEventRoom.Instance, completedCombat))
        {
            status = "Waiting for combat settlement";
            var proceed = completedCombat.ProceedButton;
            if (!LiveSelection.Enabled(proceed)) return null;
            return Encode(new Decision(DecisionKind.Rewards).Add(ActionKind.Leave, "Continue after combat", () => proceed.ForceClick()),
                $"combat-proceed:{completedCombat.GetInstanceId()}", "ui");
        }
        var player = run.Players[0];
        Decision decision;
        if (CombatManager.Instance.IsInProgress)
        {
            var pcs = player.PlayerCombatState;
            var hand = NCombatRoom.Instance?.Ui?.Hand;
            if (pcs?.Phase != PlayerTurnPhase.Play || CombatManager.Instance.PlayerActionsDisabled || hand is null || hand.InCardPlay
                || CombatManager.Instance.DebugOnlyGetState()?.CurrentSide != CombatSide.Player
                || CombatManager.Instance.IsExecutingCardOrPotionEffect(player))
            { status = "Waiting for combat settlement"; return null; }
            if (hand.CurrentMode != NPlayerHand.Mode.Play)
            { status = "Card selection: pause and complete manually (not implemented yet)"; return null; }
            var combat = player.Creature.CombatState!;
            decision = new Decision(DecisionKind.Combat);
            var targets = new List<Creature?> { null };
            targets.AddRange(combat.Creatures.Where(c => c.IsAlive));
            // Same ordering and legality predicates as upstream RunSession.CombatDecision.
            foreach (var card in PileType.Hand.GetPile(player).Cards)
            {
                if (!card.CanPlay(out _, out _)) continue;
                foreach (var target in targets)
                    if (card.CanPlayTargeting(target))
                        decision.Add(ActionKind.PlayCard, $"Play {card.Title}{Target(target)}",
                            () => RunManager.Instance.ActionQueueSynchronizer.RequestEnqueue(new PlayCardAction(card, target)), card, target);
            }
            if (player.CanUseOrRemovePotions && !player.Creature.IsDead)
                foreach (var potion in player.Potions.Where(p => !p.IsQueued && p.PassesCustomUsabilityCheck &&
                             (p.Usage == PotionUsage.AnyTime || p.Usage == PotionUsage.CombatOnly)))
                    foreach (var target in targets)
                        if (potion.IsValidTarget(target))
                            decision.Add(ActionKind.UsePotion, $"Use {potion.Title}{Target(target)}",
                                () => potion.EnqueueManualUse(target), potion, target);
            int turn = pcs.TurnNumber;
            decision.Add(ActionKind.EndTurn, "End turn",
                () => RunManager.Instance.ActionQueueSynchronizer.RequestEnqueue(new EndPlayerTurnAction(player, turn)));
        }
        else if (LiveRest.Capture(out var restDecision, out identity, out origin))
        {
            status = restDecision is null ? "Waiting for rest settlement" : "Rest site";
            return restDecision is null ? null : Encode(restDecision, identity, origin);
        }
        else if (LiveTreasure.CaptureRoom(out var treasure, out identity, out origin))
        {
            status = treasure is null ? "Waiting for treasure settlement" : "Treasure";
            return treasure is null ? null : Encode(treasure, identity, origin);
        }
        else if (LiveShop.Capture(out var shopDecision, out identity, out origin))
        {
            status = shopDecision is null ? "Waiting for shop settlement" : "Shop";
            return shopDecision is null ? null : Encode(shopDecision, identity, origin);
        }
        else if (LiveEvents.Capture(out var eventDecision, out identity, out origin))
        {
            status = eventDecision is null ? "Waiting for event settlement" :
                identity.Contains(":proceed:", StringComparison.Ordinal) ? "Event complete" : "Event";
            return eventDecision is null ? null : Encode(eventDecision, identity, origin);
        }
        else
        {
            status = "Room not implemented yet: complete manually, then resume";
            return null;
        }
        status = decision.Kind.ToString();
        return Encode(decision);
    }

    private static LiveFrame Encode(Decision decision, string uiIdentity = "", string source = "policy")
    {
        var raw = Observation.Build(context, decision, labels: true).Serialize();
        var content = (byte[])raw.Clone();
        Array.Clear(content, 13 * 4, 8); // Local step and unknown-key counters are not game progress.
        return new LiveFrame(raw, Hash(raw), Hash(content) + ":" + uiIdentity, decision, uiIdentity, source);
    }

    private static string Target(Creature? target) => target is null ? "" : target.IsPlayer ? " -> Self" : $" -> {target.Monster?.Title}";
    public static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
}
