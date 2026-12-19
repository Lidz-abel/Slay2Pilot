using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;
using MegaCrit.Sts2.Core.Saves.Validation;

namespace StsLab;

/// <summary>Opt-in, one-shot practice for the verified 0.115.0 build. The lobby and its
/// persisted ascension preferences are never overridden. No hooks on loaded runs.</summary>
public static class PracticeRun
{
    private sealed record Session(SaveManager Saves, ProgressState Original, ProgressState Copy, Player Owner);
    private static Session? current;
    private static int? armedProfile;
    private static bool installed;
    private static string note = "";
    private static long refreshAt;
    private static string menuBlock = "";

    public static bool Active => current != null;
    public static bool Armed => armedProfile.HasValue;
    public static bool AtMenu
    {
        get
        {
            try
            {
                var game = NGame.Instance;
                return game != null && Godot.GodotObject.IsInstanceValid(game)
                    && game.RootSceneContainer is { } root && Godot.GodotObject.IsInstanceValid(root)
                    && game.MainMenu is { } menu && Godot.GodotObject.IsInstanceValid(menu)
                    && menu.SubmenuStack is { SubmenusOpen: false } stack && Godot.GodotObject.IsInstanceValid(stack)
                    && !RunManager.Instance.IsInProgress;
            }
            // A Godot scene can be disposed between the UI's frame callbacks.
            catch (Exception) { return false; }
        }
    }

    private static string Blocked(SaveManager saves)
    {
        if (!installed) return "练习模式未加载。";
        if (Active || RunManager.Instance.IsInProgress) return "当前对局不受影响，请先返回主菜单。";
        if (!saves.IsProfileInitialized || saves.CurrentRunSaveTask != null) return "档案正在加载或保存，请稍后再试。";
        if (saves.HasRunSave || saves.HasMultiplayerRunSave) return "已有可继续的对局，请先完成该局。练习不会覆盖存档。";
        return "";
    }

    // The overlay polls every frame. Only cache the read-only hint, never permission to start.
    private static string MenuBlock()
    {
        long now = Environment.TickCount64;
        if (now < refreshAt) return menuBlock;
        refreshAt = now + 1000;
        try { return menuBlock = Blocked(SaveManager.Instance); }
        catch (Exception) { return menuBlock = "暂时无法核对存档，练习已禁用。"; }
    }

    public static bool CanArm => AtMenu && MenuBlock() == "";
    public static string Status
    {
        get
        {
            if (Active) return "A10 练习中 · 本局不能续玩，不计入进度。";
            if (Armed) return "已开启一次 A10 练习。选单人标准模式的铁甲战士，界面仍显示原难度。再次点击可取消。";
            if (AtMenu && MenuBlock() is { Length: > 0 } reason) return reason;
            return note.Length > 0 ? note : "仅下一局单人标准铁甲战士。练习局不保存，不解锁进阶。";
        }
    }

    public static string Toggle()
    {
        if (Armed)
        {
            armedProfile = null;
            refreshAt = 0;
            return note = "已取消 A10 练习，按原难度开局。";
        }
        if (!AtMenu) return "请在主菜单开启练习。";
        refreshAt = 0;
        try
        {
            var saves = SaveManager.Instance;
            string reason = Blocked(saves);
            if (reason.Length > 0) return reason;
            armedProfile = saves.CurrentProfileId;
            note = "";
            return Status;
        }
        catch (Exception) { return note = "暂时无法核对存档，未开启练习。"; }
    }

    public static void Install(Harmony harmony)
    {
        if (installed) return;
        HarmonyMethod Hook(string name) => new(typeof(PracticeRun), name);
        // Install isolation and cleanup before the only hook that can start a practice run.
        harmony.Patch(AccessTools.DeclaredMethod(typeof(ProgressSaveManager), nameof(ProgressSaveManager.SaveProgress)),
            prefix: Hook(nameof(AllowProgressWrite)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(RunManager), nameof(RunManager.CleanUp)),
            prefix: Hook(nameof(BeforeCleanup)), finalizer: Hook(nameof(AfterCleanup)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(RunManager), nameof(RunManager.SetUpNewSingleplayer)),
            postfix: Hook(nameof(AfterSetup)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(NGame), nameof(NGame.StartNewMultiplayerRun)),
            prefix: Hook(nameof(Disarm)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(SaveManager), nameof(SaveManager.SwitchProfileId)),
            prefix: Hook(nameof(Disarm)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(NGame), nameof(NGame.StartNewSingleplayerRun)),
            prefix: Hook(nameof(BeforeStart)), postfix: Hook(nameof(AfterStart)));
        installed = true;
    }

    private static void Disarm()
    {
        refreshAt = 0;
        if (Armed) note = "未进入单人标准铁甲战士，已取消练习。";
        armedProfile = null;
    }

    private static bool BeforeStart(Player player, ref bool shouldSave, IReadOnlyList<ModifierModel> modifiers,
        GameMode gameMode, bool isCustomGame, ref int ascensionLevel, DateTimeOffset? dailyTime,
        ref Task<RunState> __result, out Session? __state)
    {
        __state = null;
        if (!installed || armedProfile is not int profile) return true;
        Disarm();
        if (!shouldSave || isCustomGame || dailyTime.HasValue || gameMode != GameMode.Standard
            || modifiers.Count != 0 || player.Character is not Ironclad) return true;
        try
        {
            var saves = SaveManager.Instance;
            string reason = Blocked(saves);
            if (reason.Length != 0 || profile != saves.CurrentProfileId)
                throw new InvalidOperationException(reason.Length != 0 ? reason : "档案已切换。");

            // ToSerializable alone keeps references to mutable character stats and epochs.
            // Round-trip in memory so even discoveries made before the end of a run are isolated.
            ProgressState original = saves.Progress;
            var clone = SaveManager.FromJson<SerializableProgress>(SaveManager.ToJson(original.ToSerializable()));
            if (!clone.Success || clone.SaveData == null) throw new InvalidOperationException("不能建立临时进度。");
            var copy = ProgressState.FromSerializable(clone.SaveData, new DeserializationContext());
            current = __state = new Session(saves, original, copy, player);
            saves.Progress = copy;
            shouldSave = false;
            // NGame now constructs the RunState. InitializeNewRun applies the normal A10 effects.
            ascensionLevel = 10;
            note = "";
            return true;
        }
        catch (Exception error)
        {
            if (__state != null) Restore(__state);
            __state = null;
            note = "练习未启动，已取消本次开局。请检查可继续的对局或重新载入档案。";
            __result = Task.FromException<RunState>(new InvalidOperationException(note, error));
            return false;
        }
    }

    private static bool AllowProgressWrite(ProgressSaveManager __instance) =>
        current is not { } session || !ReferenceEquals(__instance.Progress, session.Copy);

    private static void AfterSetup(RunManager __instance, RunState state)
    {
        if (current is { } session && state.Players.Count == 1 && ReferenceEquals(state.Players[0], session.Owner))
            __instance.CombatReplayWriter.IsEnabled = false;
    }

    private static void AfterStart(Session? __state, ref Task<RunState> __result)
    {
        if (__state != null) __result = ObserveStart(__result, __state);
    }

    private static async Task<RunState> ObserveStart(Task<RunState> task, Session session)
    {
        try { return await task; }
        catch
        {
            // If the native run was already constructed, keep its progress isolated until cleanup.
            if (!RunManager.Instance.IsInProgress) Restore(session);
            note = "练习开局失败，请返回主菜单重试。";
            throw;
        }
    }

    // A no-op cleanup before native setup must not drop the temporary progress object.
    private static void BeforeCleanup(RunManager __instance, out Session? __state)
    {
        __state = null;
        if (current is not { } session) return;
        var state = __instance.DebugOnlyGetState();
        if (state?.Players.Count == 1 && ReferenceEquals(state.Players[0], session.Owner)) __state = session;
    }

    private static void AfterCleanup(Session? __state)
    {
        if (__state != null && !RunManager.Instance.IsInProgress) Restore(__state);
    }

    private static void Restore(Session session)
    {
        if (!ReferenceEquals(current, session)) return;
        if (ReferenceEquals(session.Saves.Progress, session.Copy)) session.Saves.Progress = session.Original;
        current = null;
        refreshAt = 0;
        note = "练习已结束，下一局恢复原难度。";
    }
}
