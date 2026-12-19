using Godot;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Ftue;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using Sts2Headless;

namespace StsLab;

// These single-button instructions live outside the ordinary overlay stack.
// An arbitrary modal (e.g. abandon-run confirmation) must never be acknowledged.
internal static class LiveTransitions
{
    internal static string? TutorialLabel(NFtue modal) => modal switch
    {
        NMapSelectFtue => "Confirm map tutorial",
        NCombatRewardFtue => "Confirm reward tutorial",
        NRelicRewardFtue => "Confirm relic tutorial",
        NObtainPotionFtue => "Confirm potion tutorial",
        _ => null
    };

    internal static NButton? Confirm(NFtue modal)
    {
        if (TutorialLabel(modal) is null || !GodotObject.IsInstanceValid(modal) || modal.IsQueuedForDeletion()
            || !modal.IsNodeReady() || !modal.IsVisibleInTree()) return null;
        var button = NativeAccess.Read<NButton?>(modal, "_confirmButton");
        return button is not null && GodotObject.IsInstanceValid(button) && button.IsNodeReady()
            && !button.IsQueuedForDeletion() && modal.IsAncestorOf(button) && LiveSelection.Enabled(button) ? button : null;
    }

    internal static bool Capture(out Decision? decision, out string identity, out string status)
    {
        decision = null;
        identity = "";
        status = "Unsupported overlay: pause and complete manually";
        var top = NModalContainer.Instance?.OpenModal;
        if (top is null) return false;
        if (top is not NFtue modal || TutorialLabel(modal) is not string label) return true;
        status = "Waiting for tutorial";
        if (Confirm(modal) is not { } button) return true;
        status = "Tutorial";
        identity = $"tutorial:{modal.GetInstanceId()}:{button.GetInstanceId()}";
        var kind = modal is NMapSelectFtue ? DecisionKind.Map : DecisionKind.Rewards;
        decision = new Decision(kind).Add(ActionKind.Leave, label, () =>
        {
            if (!ReferenceEquals(NModalContainer.Instance?.OpenModal, modal) || !ReferenceEquals(Confirm(modal), button))
                throw new InvalidOperationException("Tutorial changed during confirmation");
            button.ForceClick();
        });
        return true;
    }

    // The first Skip can synchronously open a tutorial instead of leaving.
    // No simulator move has been made. Offer the original decision again after confirmation.
    internal static bool OpenedRewardTutorial(Decision decision, int action) =>
        decision.Kind == DecisionKind.Rewards && decision.Choices[action].Kind == ActionKind.Leave
        && NModalContainer.Instance?.OpenModal is NCombatRewardFtue;
}
