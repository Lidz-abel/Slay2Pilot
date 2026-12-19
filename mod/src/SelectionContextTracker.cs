using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Models;
using Sts2Headless;

namespace StsLab;

// Observe the public selection purpose/source at the native command boundary.
// No argument, result, selector, screen, or game rule is replaced.
internal static class SelectionContextTracker
{
    internal sealed class Entry(SelectInfo info)
    {
        public SelectInfo Info { get; } = info;
        public Task? Task;
    }
    private static readonly List<Entry> active = new();
    private sealed class PotionEntry(PotionModel potion) { public PotionModel Potion = potion; public Task? Task; }
    private static readonly List<PotionEntry> potions = new();
    private static Harmony? harmony;
    public static SelectInfo? Current
    {
        get
        {
            active.RemoveAll(e => e.Task?.IsCompleted == true);
            return active.LastOrDefault()?.Info;
        }
    }
    public static void Install()
    {
        if (harmony is not null) return;
        harmony = new Harmony("stslab.selection-context");
        foreach (var method in typeof(CardSelectCmd).GetMethods(BindingFlags.Public | BindingFlags.Static)
                     .Where(m => !m.ContainsGenericParameters && typeof(Task).IsAssignableFrom(m.ReturnType)))
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(SelectionContextTracker), nameof(Begin)),
                postfix: new HarmonyMethod(typeof(SelectionContextTracker), nameof(Returned)),
                finalizer: new HarmonyMethod(typeof(SelectionContextTracker), nameof(Failed)));
        harmony.Patch(typeof(PotionModel).GetMethod(nameof(PotionModel.OnUseWrapper))!,
            prefix: new HarmonyMethod(typeof(SelectionContextTracker), nameof(PotionBegin)),
            postfix: new HarmonyMethod(typeof(SelectionContextTracker), nameof(PotionReturned)),
            finalizer: new HarmonyMethod(typeof(SelectionContextTracker), nameof(PotionFailed)));
    }
    public static void SyncPotion()
    {
        potions.RemoveAll(e => e.Task?.IsCompleted == true);
        AgentCardSelector.UsingPotion = potions.LastOrDefault()?.Potion;
    }
    public static void Close()
    {
        harmony?.UnpatchAll("stslab.selection-context"); harmony = null; active.Clear(); potions.Clear();
        AgentCardSelector.UsingPotion = null;
    }
    private static void Begin(object[] __args, MethodBase __originalMethod, out Entry __state)
    {
        var prefs = __args.OfType<CardSelectorPrefs>().FirstOrDefault();
        var ps = __originalMethod.GetParameters();
        int si = Array.FindIndex(ps, p => p.Name == "source");
        __state = new(new SelectInfo(prefs.Prompt?.LocTable, prefs.Prompt?.LocEntryKey, __originalMethod.Name,
            __args.OfType<EnchantmentModel>().FirstOrDefault(), si >= 0 ? __args[si] as AbstractModel : null));
        active.Add(__state);
    }
    private static void Returned(Task __result, Entry __state) => __state.Task = __result;
    private static Exception? Failed(Exception? __exception, Entry __state)
    {
        if (__exception is not null) active.Remove(__state);
        return __exception;
    }
    private static void PotionBegin(PotionModel __instance, out PotionEntry __state)
    { __state = new(__instance); potions.Add(__state); }
    private static void PotionReturned(Task __result, PotionEntry __state) => __state.Task = __result;
    private static Exception? PotionFailed(Exception? __exception, PotionEntry __state)
    { if (__exception is not null) potions.Remove(__state); return __exception; }
}
