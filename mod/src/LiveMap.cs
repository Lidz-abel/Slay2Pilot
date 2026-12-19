using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using Sts2Headless;

namespace StsLab;

internal static class LiveMap
{
    public static bool Capture(out Decision? decision, out string identity, out string status)
    {
        decision = null; identity = ""; status = "Waiting for map settlement";
        var map = NMapScreen.Instance;
        if (map is null || !map.IsOpen) return false;
        if (!map.IsNodeReady() || !map.IsVisibleInTree() || map.IsTraveling) return true;
        if (!map.IsTravelEnabled)
        { status = "Map inspection: close the map before resuming"; return true; }
        var points = LiveCapture.Descendants<NMapPoint>(map).Where(p => p.State == MapPointState.Travelable).ToList();
        if (points.Count == 0) return true;
        var expected = RunSessionMap.Travelable(RunSession.State).ToHashSet();
        if (!expected.SetEquals(points.Select(p => p.Point)))
            throw new InvalidOperationException("Native map travelability differs from encoded public routes");
        identity = $"map:{map.GetInstanceId()}:{RunSession.State.CurrentActIndex}:{RunSession.State.TotalFloor}";
        decision = Build(points.Select(p => p.Point), p => map.OnMapPointSelectedLocally(points.Single(n => ReferenceEquals(n.Point, p))));
        return true;
    }
    internal static Decision Build(IEnumerable<MapPoint> points, Action<MapPoint> choose)
    {
        var d = new Decision(DecisionKind.Map);
        foreach (var p in points.OrderBy(p => p.coord.col))
            d.Add(ActionKind.MapMove, $"Travel to ({p.coord.col},{p.coord.row}) {p.PointType}", () => choose(p), p);
        LivePotions.AddOutsideCombat(d);
        return d;
    }
}
