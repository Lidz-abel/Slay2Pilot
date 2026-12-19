using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Rooms;

// Minimal context required by the unmodified AlphaDefect encoder. This does
// NOT install a test card selector, replace game UI, or start a headless run.
namespace Sts2Headless;

public sealed class RunSession
{
    public static RunState State => RunManager.Instance.DebugOnlyGetState()
        ?? throw new InvalidOperationException("No live run");
    public bool CombatOnly => false;
    public bool IsVictory => false; // This adapter does not emit terminal frames.
    public int Steps { get; set; }
    public PendingCardChoice? Selecting { get; set; }
    public IReadOnlyList<int> SelectedIndices { get; set; } = Array.Empty<int>();

    // Same public calculation as upstream RunSession.RestHealInfo.
    internal static (int actual, int nominal, int extra) RestHealInfo(Player p)
    {
        int nominal = (int)HealRestSiteOption.GetHealAmount(p);
        int actual = Math.Clamp(nominal, 0, Math.Max(0, p.Creature.MaxHp - p.Creature.CurrentHp));
        int extra = 0;
        foreach (var m in p.RunState.IterateHookListeners(null))
            if (m.ModifyExtraRestSiteHealText(p, Array.Empty<MegaCrit.Sts2.Core.Localization.LocString>()).Count is var n
                && n > 0 && m.ModifyRestSiteHealAmount(p.Creature, 100m) == 100m) extra += n;
        return (actual, nominal, extra);
    }
}

// Metadata read from the visible native screen for the source-linked encoder.
// This class neither creates a fake screen nor advances the minigame.
internal static class FakeScreens
{
    public static MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent.CrystalSphereMinigame? CrystalSphere { get; set; }
}
// Observation metadata only. Never award rewards or advance rooms here:
// those lifecycle effects belong to the original client's own UI.
internal static class UiFlows
{
    public static int CombatsWon { get; private set; }
    private static bool installed;
    public static void Install()
    {
        if (installed) return;
        CombatManager.Instance.CombatWon += OnCombatWon;
        installed = true;
    }
    public static void Dispose()
    {
        if (!installed) return;
        CombatManager.Instance.CombatWon -= OnCombatWon;
        installed = false;
    }
    // Match upstream's process-lifetime counter, including across runs.
    private static void OnCombatWon(CombatRoom room) => CombatsWon++;
}
internal sealed class PendingRewards(RewardsSet set, IReadOnlySet<Reward> attempted)
{
    public RewardsSet Set { get; } = set;
    public List<Reward> Available => RewardsFlow.Unclaimed(Set, attempted, null)
        .Where(r => r is not PotionReward || Set.Player.HasOpenPotionSlots).ToList();
}
internal static class RewardsFlow
{
    public static PendingRewards? Pending { get; set; }
    public static RewardsSet? ActiveSet { get; set; }
    public static Reward? ActiveChoice { get; set; }
    public static IReadOnlySet<Reward>? ActiveAttempted { get; set; }
    public static void Reset() { Pending = null; ActiveSet = null; ActiveChoice = null; ActiveAttempted = null; }
    public static IEnumerable<Reward> Unclaimed(RewardsSet set, IReadOnlySet<Reward>? attempted, Reward? except)
        => set.Rewards.Where(r => !r.SuccessfullySelected && r != except && (attempted is null || !attempted.Contains(r)));
}

// Copied from pinned AlphaDefect RunSessionMap; required for route-summary features.
public static class RunSessionMap
{
    public static IEnumerable<MegaCrit.Sts2.Core.Map.MapPoint> Travelable(RunState s)
    {
        var map = s.Map;
        if (s.VisitedMapCoords.Count == 0) return new[] { map.StartingMapPoint };
        var last = s.VisitedMapCoords[^1];
        if (map.SecondBossMapPoint != null && last == map.BossMapPoint.coord) return new[] { map.SecondBossMapPoint };
        if (last.row == map.GetRowCount() - 1) return new[] { map.BossMapPoint };
        var point = map.GetPoint(last);
        return point == null ? new[] { map.StartingMapPoint } : MegaCrit.Sts2.Core.Map.MapTravel.GetTravelablePointsFrom(s, point);
    }
}
