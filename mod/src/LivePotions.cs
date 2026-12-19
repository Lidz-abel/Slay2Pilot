using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Runs;
using Sts2Headless;
using RunSession = Sts2Headless.RunSession;

namespace StsLab;

internal static class LivePotions
{
    public static void AddOutsideCombat(Decision d)
    {
        var p = RunSession.State.Players[0];
        if (!p.CanUseOrRemovePotions || p.Creature.IsDead) return;
        foreach (var potion in p.Potions.Where(x => !x.IsQueued && x.PassesCustomUsabilityCheck && x.Usage == PotionUsage.AnyTime))
            if (potion.IsValidTarget(p.Creature) || potion.IsValidTarget(null))
                d.Add(ActionKind.UsePotion, "Use " + potion.Title, () => potion.EnqueueManualUse(null), potion);
    }
    public static void AddDiscards(Decision d)
    {
        var p = RunSession.State.Players[0];
        if (!p.CanUseOrRemovePotions) return;
        for (int i = 0; i < p.PotionSlots.Count; i++)
            if (p.PotionSlots[i] is { IsQueued: false } potion)
            {
                uint slot = (uint)i;
                d.Add(ActionKind.DiscardPotion, "Discard " + potion.Title,
                    () => RunManager.Instance.ActionQueueSynchronizer.RequestEnqueue(new DiscardPotionGameAction(p, slot, CombatManager.Instance.IsInProgress)), potion);
            }
    }
}
