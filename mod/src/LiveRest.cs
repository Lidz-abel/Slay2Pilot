using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Runs;
using Sts2Headless;
using RunSession = Sts2Headless.RunSession;

namespace StsLab;

internal static class LiveRest
{
    private static readonly ChoiceHistory<RestSiteOption> history = new();
    private static Harmony? observer;
    public static void Install()
    {
        if (observer is not null) return;
        observer = new Harmony("stslab.rest-tasks");
        observer.Patch(typeof(RestSiteSynchronizer).GetMethod(nameof(RestSiteSynchronizer.ChooseLocalOption))!,
            prefix: new HarmonyMethod(typeof(LiveRest), nameof(Before)), postfix: new HarmonyMethod(typeof(LiveRest), nameof(After)));
    }
    private static void Before(RestSiteSynchronizer __instance, int __0, out RestSiteOption __state) => __state = __instance.GetLocalOptions()[__0];
    private static void After(RestSiteOption __state, Task<bool> __result) => history.Track(RunSession.State.CurrentRoom!, __state, __result);
    public static void Close() { observer?.UnpatchAll("stslab.rest-tasks"); observer = null; }
    public static bool Capture(out Decision? d, out string identity, out string source)
    {
        d = null; identity = ""; source = "policy";
        var screen = NRestSiteRoom.Instance;
        if (screen is null || !screen.IsVisibleInTree()) return false;
        if (!screen.IsNodeReady()) return true;
        history.Poll(RunSession.State.CurrentRoom!);
        if (history.IsPending || NativeAccess.Read<bool>(screen, "_roomExiting")) return true;
        var options = RunManager.Instance.RestSiteSynchronizer.GetLocalOptions();
        var buttons = LiveCapture.Descendants<NRestSiteButton>(screen).Where(LiveSelection.Enabled).ToList();
        bool canProceed = LiveSelection.Enabled(screen.ProceedButton);
        identity = $"rest:{screen.GetInstanceId()}:{canProceed}";
        d = Build(options, history.Failed, option => buttons.Single(b => ReferenceEquals(b.Option, option)).ForceClick(),
            canProceed ? () => screen.ProceedButton.ForceClick() : null);
        if (d.Choices.Any(c => c.Kind == ActionKind.RestOption && !buttons.Any(b => ReferenceEquals(b.Option, c.A))))
        {
            // After a successful ordinary rest, stale option models can remain
            // while native UI hides the choices and enables Proceed.
            if (!buttons.Any() && canProceed)
            { d = new Decision(DecisionKind.RestSite).Add(ActionKind.Leave, "Proceed from rest site", () => screen.ProceedButton.ForceClick()); source = "ui"; }
            else d = null;
        }
        if (d?.Choices.Count == 1 && d.Choices[0].Kind == ActionKind.Leave) source = "ui";
        if (d?.Choices.Count == 0) d = null;
        return true;
    }
    internal static Decision Build(IReadOnlyList<RestSiteOption> options, IReadOnlySet<RestSiteOption> failed,
        Action<RestSiteOption> choose, Action? leave)
    {
        var d = new Decision(DecisionKind.RestSite);
        var player = RunSession.State.Players[0];
        bool canSmith = options.Any(o => o is SmithRestSiteOption && o.IsEnabled && !failed.Contains(o));
        foreach (var option in options)
        {
            if (!option.IsEnabled || failed.Contains(option)) continue;
            if (option is HealRestSiteOption && canSmith && RunSession.RestHealInfo(player) is { actual: 0, extra: 0 }) continue;
            d.Add(ActionKind.RestOption, option.Title.GetFormattedText(), () => choose(option), option);
        }
        if (leave is not null) d.Add(ActionKind.Leave, "Leave rest site", leave);
        if (d.Choices.Any(c => c.Kind == ActionKind.RestOption)) LivePotions.AddOutsideCombat(d);
        return d;
    }
}
