using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Events.Custom;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using MegaCrit.Sts2.Core.Runs;
using Sts2Headless;
using RunSession = Sts2Headless.RunSession;

namespace StsLab;

internal static class LiveShop
{
    private static readonly ChoiceHistory<MerchantEntry> history = new();
    private static Harmony? observer;
    private static readonly ShopVisit visit = new();

    // A closed rug means "open" only before the first visit. Back, including
    // one pressed by the player, leaves the merchant's Proceed button in front.
    internal sealed class ShopVisit
    {
        private object? room;
        private bool viewed;
        public bool ShouldProceed(object currentRoom, bool isOpen, bool purchased)
        {
            if (!ReferenceEquals(room, currentRoom)) { room = currentRoom; viewed = false; }
            viewed |= isOpen || purchased;
            return !isOpen && viewed;
        }
    }
    public static void Install()
    {
        if (observer is not null) return;
        observer = new Harmony("stslab.shop-tasks");
        observer.Patch(typeof(MerchantSynchronizer).GetMethod(nameof(MerchantSynchronizer.PurchaseLocalEntry))!,
            postfix: new HarmonyMethod(typeof(LiveShop), nameof(Purchase)));
    }
    private static void Purchase(MerchantEntry __0, Task<bool> __result) => history.Track(RunSession.State.CurrentRoom!, __0, __result);
    public static void Close() { observer?.UnpatchAll("stslab.shop-tasks"); observer = null; }

    public static bool Capture(out Decision? d, out string identity, out string source)
    {
        d = null; identity = ""; source = "policy";
        NMerchantInventory? ui; NClickableControl? open; NProceedButton? proceed; Node node;
        bool fake = false;
        if (NMerchantRoom.Instance is { } shop && shop.IsVisibleInTree())
        { ui = shop.Inventory; open = shop.MerchantButton; proceed = shop.ProceedButton; node = shop; }
        else if (NEventRoom.Instance is { } ev && ev.IsVisibleInTree()
                 && RunManager.Instance.EventSynchronizer.GetLocalEvent() is FakeMerchant { StartedFight: false })
        {
            var fm = LiveCapture.Descendants<NFakeMerchant>(ev).SingleOrDefault();
            if (fm is null || !fm.IsNodeReady()) return true;
            ui = fm.Inventory; open = fm.MerchantButton;
            proceed = NativeAccess.Read<NProceedButton>(fm, "_proceedButton"); node = fm; fake = true;
        }
        else return false;
        var currentRoom = RunSession.State.CurrentRoom!;
        history.Poll(currentRoom);
        if (ui is null || !ui.IsNodeReady()) return true;
        bool leaving = visit.ShouldProceed(currentRoom, ui.IsOpen, history.HasSucceeded);
        if (history.IsPending) return true;
        identity = $"shop:{node.GetInstanceId()}:{ui.IsOpen}:{leaving}";
        if (!ui.IsOpen)
        {
            source = "ui";
            if (leaving)
            {
                if (LiveSelection.Enabled(proceed)) d = new Decision(DecisionKind.Shop).Add(ActionKind.Leave, "Proceed from shop", () => proceed!.ForceClick());
            }
            else if (LiveSelection.Enabled(open)) d = new Decision(DecisionKind.Shop).Add(ActionKind.Leave, "Open shop inventory", () => open!.ForceClick());
            return true;
        }
        if (NativeAccess.Read<bool>(ui, "_isInputBlocked")) return true;
        var inventory = ui.Inventory;
        if (inventory is null) return true;
        var slots = ui.GetAllSlots().Where(s => (bool)NativeAccess.Call(s, "get_IsInitialized")!).ToList();
        var back = BackButton(ui);
        if (!LiveSelection.Enabled(back)) return true;
        d = Build(inventory, history.Failed, entry =>
        {
            var slot = slots.SingleOrDefault(s => ReferenceEquals(s.Entry, entry));
            if (slot is null || !entry.IsStocked || !LiveSelection.Enabled(slot.Hitbox)) throw new InvalidOperationException("Stocked item has no enabled native purchase control");
            return (Task)NativeAccess.Call(slot, "OnSelected")!;
        }, () => back.ForceClick(), fake);
        // Initialization/animations may temporarily disable a stocked slot.
        foreach (var choice in d.Choices.Where(c => c.Kind == ActionKind.Buy))
        {
            if (!slots.Any(s => MatchesStock(s.Entry, choice.A) && LiveSelection.Enabled(s.Hitbox)))
            { d = null; return true; }
        }
        return true;
    }

    internal static NBackButton BackButton(NMerchantInventory ui) => NativeAccess.Read<NBackButton>(ui, "_backButton");

    // ClearAfterPurchase nulls the card's CreationResult but retains the
    // merchant entry. Never project that empty slot back to a model object.
    internal static bool MatchesStock(MerchantEntry? entry, object? offered) =>
        entry is { IsStocked: true } && ReferenceEquals(EntryObject(entry), offered);

    internal static object EntryObject(MerchantEntry entry) => entry switch
    {
        MerchantCardEntry c => c.CreationResult?.Card ?? throw new InvalidOperationException("Stocked card has no creation result"),
        MerchantRelicEntry { Model: { } r } => r,
        MerchantPotionEntry { Model: { } p } => p,
        _ => entry,
    };
    internal static Decision Build(MerchantInventory inventory, IReadOnlySet<MerchantEntry> failed,
        Func<MerchantEntry, Task> purchase, Action leave, bool fake = false)
    {
        var d = new Decision(DecisionKind.Shop);
        var player = RunSession.State.Players[0];
        foreach (var entry in inventory.AllEntries)
        {
            if (entry.IsStocked && !entry.EnoughGold && !failed.Contains(entry) && entry is not MerchantCardRemovalEntry { Used: true })
                d.Locked.Add((EntryObject(entry), entry.Cost));
            if (!entry.IsStocked || !entry.EnoughGold || failed.Contains(entry)
                || entry is MerchantPotionEntry && !player.HasOpenPotionSlots || entry is MerchantCardRemovalEntry { Used: true }) continue;
            d.Add(ActionKind.Buy, $"Buy {EntryObject(entry)} ({entry.Cost} gold)", () => purchase(entry), EntryObject(entry), f0: entry.Cost);
        }
        d.Add(ActionKind.Leave, "Leave shop", leave);
        LivePotions.AddOutsideCombat(d);
        if (!fake && !player.HasOpenPotionSlots)
        {
            if (inventory.AllEntries.Any(e => e is MerchantPotionEntry && e.IsStocked && e.EnoughGold && !failed.Contains(e))) LivePotions.AddDiscards(d);
            foreach (var e in inventory.AllEntries.OfType<MerchantPotionEntry>().Where(e => e.IsStocked && e.Model is not null))
                d.Shown.Add((e.Model!, Zone.Offer, e.Cost));
        }
        return d;
    }
}
