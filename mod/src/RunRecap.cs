using System.Runtime.CompilerServices;
using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace StsLab;

internal static class RunRecap
{
    private sealed class Session(RunState run)
    {
        internal readonly RunState Run = run;
        internal readonly bool Practice = PracticeRun.Active;
        internal bool Partial = run.TotalFloor > 1;
        internal bool Finished;
        // The weak keys avoid retaining an entire combat scene or a reference
        // chain to previous encounters for the rest of the run.
        internal readonly ConditionalWeakTable<Creature, object> Killed = new();
        internal int Elites, Monsters, Bosses, Decisions, AutoActions, Interventions;
        internal double TotalInferenceMs;
    }

    private const string Id = "stslab.recap115";
    private static Harmony? hooks;
    private static Session? current;
    private static string? path;
    public static RunSummary? Last { get; private set; }
    public static int Revision { get; private set; }

    private static string modelPrecision = "";

    public static void Install(string precision)
    {
        modelPrecision = precision;
        InstallHooks(OS.GetUserDataDir());
    }

    private static void InstallHooks(string directory)
    {
        if (hooks is not null) return;
        path = Path.Combine(directory, "slay2pilot-recap-v1.json");
        try
        {
            if (File.Exists(path) && new FileInfo(path).Length <= 8192 &&
                JsonSerializer.Deserialize<RunSummary>(File.ReadAllBytes(path)) is
                    { MaxHp: > 0, Hp: >= 0, Seconds: >= 0, Floor: >= 0, ModelPrecision: "fp32" or "int8" } saved)
                Last = saved;
        }
        catch (Exception ex) { Warn("read", ex); }

        hooks = new Harmony(Id);
        try
        {
            hooks.Patch(AccessTools.DeclaredMethod(typeof(Creature), nameof(Creature.InvokeDiedEvent)),
                prefix: new HarmonyMethod(typeof(RunRecap), nameof(OnDeath)));
            hooks.Patch(AccessTools.DeclaredMethod(typeof(RunManager), nameof(RunManager.OnEnded)),
                prefix: new HarmonyMethod(typeof(RunRecap), nameof(OnEnded)));
        }
        catch (Exception ex) { Warn("install", ex); Close(); }
    }

    public static void Close()
    {
        try { hooks?.UnpatchAll(Id); }
        catch (Exception ex) { Warn("close", ex); }
        hooks = null;
        current = null;
        Last = null;
        Revision = 0;
        path = null;
    }

    public static void Observe(RunState? run)
    {
        if (hooks is null || ReferenceEquals(current?.Run, run)) return;
        current = null;
        try
        {
            if (run is { Players.Count: 1 } && run.Players[0].Character is Ironclad)
                current = new Session(run);
        }
        catch (Exception ex) { Warn("observe", ex); }
    }

    // These metrics describe accepted policy replies, excluding UI-only
    // confirmations, defaults and any responses discarded as stale.
    public static void Advice(PolicyReply reply)
    {
        if (current is not { Finished: false } s) return;
        s.Decisions++;
        s.TotalInferenceMs += reply.InferenceMs;
    }

    // Count automatic gameplay dispatches, excluding navigation-only clicks.
    public static void AutomaticDispatch()
    {
        if (current is { Finished: false } s) s.AutoActions++;
    }

    public static void Intervention()
    {
        if (current is { Finished: false } s) s.Interventions++;
    }

    // CreatureCmd invokes this event after ShouldDie, before any subscribers
    // can detach the creature or clear the powers that identify minions.
    private static void OnDeath(Creature __instance)
    {
        try
        {
            if (current is not { Finished: false } s ||
                __instance is not { IsEnemy: true, IsMonster: true, IsDead: true, CombatState: { } combat } ||
                !ReferenceEquals(combat.RunState, s.Run) || combat.EscapedCreatures.Contains(__instance) ||
                !s.Killed.TryAdd(__instance, new object())) return;
            var encounter = combat.Encounter;
            // The encounter defines difficulty. Initial primary enemies are
            // distinguished from their secondary enemies and reinforcements.
            var kind = __instance.IsPrimaryEnemy && encounter is { HaveMonstersBeenGenerated: true }
                && encounter.MonstersWithSlots.Any(x => ReferenceEquals(x.Item1, __instance.Monster))
                ? encounter.RoomType : RoomType.Monster;
            if (kind == RoomType.Elite) s.Elites++;
            else if (kind == RoomType.Boss) s.Bosses++;
            else s.Monsters++;
        }
        catch (Exception ex)
        {
            if (current != null) current.Partial = true;
            Warn("death", ex);
        }
    }

    // v115 WinRun calls OnEnded(true) *before* GuaranteeKillAllPlayers.
    // Reading the game-over screen later would record zero HP even for a win.
    private static void OnEnded(RunManager __instance, bool __0)
    {
        try
        {
            if (__instance.HasRunEnded) return;
            Observe(__instance.DebugOnlyGetState());
            if (current is not { Finished: false } s) return;
            var player = s.Run.Players[0];
            var gained = s.Run.MapPointHistory.SelectMany(act => act).SelectMany(point => point.PlayerStats)
                .Where(entry => entry.PlayerId == player.NetId).Sum(entry => entry.GoldGained);
            Last = new RunSummary
            {
                Victory = __0, Abandoned = __instance.IsAbandoned, Practice = s.Practice, Partial = s.Partial,
                Ascension = s.Run.AscensionLevel, Floor = s.Run.TotalFloor, Seconds = __instance.RunTime,
                Hp = player.Creature.CurrentHp, MaxHp = player.Creature.MaxHp,
                Gold = player.Gold, GoldGained = gained,
                EliteKills = s.Elites, MonsterKills = s.Monsters, BossKills = s.Bosses,
                Decisions = s.Decisions, AutoActions = s.AutoActions, Interventions = s.Interventions,
                ModelPrecision = modelPrecision, CompletedUtc = DateTimeOffset.UtcNow,
                MeanInferenceMs = s.Decisions > 0 ? s.TotalInferenceMs / s.Decisions : 0
            };
            s.Finished = true;
            Revision++;
            DesktopFiles.AppendSummary(Last);
            if (path is not null) Save(Last, path);
        }
        catch (Exception ex) { Warn("finish", ex); }
    }

    private static void Save(RunSummary summary, string destination)
    {
        var temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(summary));
            File.Move(temp, destination, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static void Warn(string action, Exception ex) =>
        System.Diagnostics.Trace.TraceWarning($"[Slay2Pilot] Recap {action}: {ex.Message}");
}
