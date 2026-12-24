using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Net;

/// <summary>
/// HomemadeCubeAction (action key 2, actionkeyobject.cpp:523, :2600-2683), CHomemadeCubeObject::vfunc_8
/// (functioncubeobject.cpp:1265-1316), StateHomemade (PC state 0x37, statehomemade.cpp:151-399), and
/// FunctionCube modes 9/10 (LifeSkillSuccess / LifeSkillFail, functioncubeobject.cpp:2492-2553).
/// </summary>
public partial class LiveSession
{
    readonly HomemadeCubeActionState homemadeCubeAction = new();
    Player homemadePlayer;
    float? homemadeInteractDist;
    uint? harvestDurationMs;
    Func<int, uint> homemadeMasteryExpFn;
    Func<int, uint> homemadeRequiredMasteryFn;
    Func<FunctionCubes.Cube, bool> homemadeLoopAllowed;
    Func<FunctionCubes.Cube, bool> homemadeCanUseNoWatchFn;
    Func<FunctionCubes.Cube, bool> homemadeCanUseWatchFn;
    Func<int, int> homemadeLimitStateFn;

    /// <summary>CFunctionCubeService::FUN_14122f270 case 9 (functioncubeobject.cpp:2522-2524): mastery type whose
    /// recipe list needs SetPendingSub in UIMasteryDialog (0x4f1e) after a homemade harvest succeeds.</summary>
    public event Action<int> HomemadeMasteryPending;

    float HomemadeInteractionDistance => homemadeInteractDist ??=
        Constants()?.Float("MasteryObjectInteractionDistance", HomemadeCubeActionState.DefaultInteractionDistance)
        ?? HomemadeCubeActionState.DefaultInteractionDistance;

    uint HarvestBaseDurationMs => harvestDurationMs ??=
        (uint)(Constants()?.Int("HarvestDuration", (int)HomemadeState.DefaultHarvestDurationMs)
        ?? (int)HomemadeState.DefaultHarvestDurationMs);

    uint RequiredMasteryForRecipe(int recipeId) =>
        recipeId != 0 && MasteryRecipesNow.Find(recipeId) is { } r ? r.RequireMastery : 0u;

    bool CanUseHomemadeCube(FunctionCubes.Cube c, bool watchCooldown) =>
        FunctionCubes.CanUseHomemade(c, watchCooldown, CubeMap?.PlotMode == 1,
            MasteryExpOf(c.MasteryType), RequiredMasteryForRecipe(c.RecipeId));

    bool CanUseHomemadeNoWatch(FunctionCubes.Cube c) => CanUseHomemadeCube(c, watchCooldown: false);
    bool CanUseHomemadeWatch(FunctionCubes.Cube c) => CanUseHomemadeCube(c, watchCooldown: true);

    /// <summary>True outside a home field or inside the local account's own home; false inside another player's home.
    /// Matches server MasteryManager.GatherSuccessRate (homeField.OwnerId == session.AccountId ? 1 : 0); the original
    /// client's CLua::CalcGatheringObjectgSuccessProp always passes 1. An owner not known yet (no cube map, owner 0 right
    /// after entering, or no own account id) counts as own, so entering the own house never flashes the visitor rate.
    /// Zero allocations (CurrentFieldData caches per FieldId).</summary>
    public bool GatheringMyHome => HomeOptionRows.GatheringMyHome(CurrentFieldData()?.MapType == 3, CubeMap?.Owner ?? 0, OwnAccountId);

    int HomemadeLimitState(int recipeId)
    {
        bool myHome = GatheringMyHome;
        return MasteryRecipesNow.LimitState(recipeId, Mastery.GatheringFor(MasteryRecipesNow.Type(recipeId), myHome), myHome);
    }

    bool CanPlayHomemadeLoopSound(FunctionCubes.Cube c) =>
        FunctionCubes.CanPlayHomemadeLoopSound(c, selfObject >= 0 && player != null && IsInstanceValid(player),
            CubeMap?.PlotMode == 1, OwnAccountId, MasteryExpOf(c.MasteryType), RequiredMasteryForRecipe(c.RecipeId));

    /// <summary>Binds CHomemadeCubeObject::FUN_141229120 predicate on the field's FunctionCubes before Sounds attach.</summary>
    void BindHomemadeLoopSounds(FunctionCubes functions)
    {
        if (functions == null) return;
        functions.HomemadeLoopSoundAllowed = homemadeLoopAllowed ??= CanPlayHomemadeLoopSound;
    }

    /// <summary>CFunctionCubeService::FUN_141232260 (@0x141232260, functioncubeobject.cpp:2925-2934): refreshes every
    /// homemade cube's second/reactable loop sound on mastery 5/6 changes or local player bind.</summary>
    public void RefreshHomemadeCubeSounds() => FieldCubeCells()?.Functions.RefreshHomemadeSounds();

    /// <summary>CSmartPushAutoFunctionCubeObject::vfunc_6 + FUN_140dd4230 (@0x140dd40a0 / @0x140dd4230,
    /// smartpush.cpp:1261-1320): nearby breeding (5 -> kind 7) or farming (6 -> kind 8) cube recipe inside own home
    /// when not in cube mode and usable (FUN_141229000(1)), or 0.</summary>
    public int FindNearbyFunctionCubeRecipeForSmartPush(int masteryKind)
    {
        if (selfObject < 0 || player == null || !IsInstanceValid(player)) return 0;
        if (CubeCraft.InCubeMode) return 0;
        if (!HomeOptionRows.CanChange(CurrentFieldData()?.MapType == 3, CubeMap.PlotMode == 1, CubeMap.Owner, OwnAccountId)) return 0;
        int cubeKind = masteryKind == 5 ? 7 : masteryKind == 6 ? 8 : 0;
        if (cubeKind == 0) return 0;
        var cubes = FieldCubeCells()?.Functions;
        if (cubes == null || cubes.Count == 0) return 0;
        var g = player.GlobalPosition;
        var pos = new System.Numerics.Vector3(g.X, -g.Z, g.Y);
        var c = cubes.FindNearestCubeOfKind(pos, FunctionCubeDistance, OwnAccountId, cubeKind);
        if (c == null || !CanUseHomemadeCube(c, watchCooldown: true)) return 0;
        return c.RecipeId;
    }

    /// <summary>CSmartPushAutoFunctionCubeObject::vfunc_14 / FUN_140dd4230 (@0x140dd41b0 / @0x140dd4230,
    /// smartpush.cpp:1286-1320): nearest breeding (5 -> kind 7) or farming (6 -> kind 8) cube recipe within
    /// FunctionCubeDistance without cooldown or home-change filters.</summary>
    internal int FindNearestFunctionCubeRecipeRaw(int masteryKind)
    {
        if (selfObject < 0 || player == null || !IsInstanceValid(player)) return 0;
        int cubeKind = masteryKind == 5 ? 7 : masteryKind == 6 ? 8 : 0;
        if (cubeKind == 0) return 0;
        var cubes = FieldCubeCells()?.Functions;
        if (cubes == null || cubes.Count == 0) return 0;
        var g = player.GlobalPosition;
        var pos = new System.Numerics.Vector3(g.X, -g.Z, g.Y);
        var c = cubes.FindNearestCubeOfKind(pos, FunctionCubeDistance, OwnAccountId, cubeKind);
        return c?.RecipeId ?? 0;
    }

    /// <summary>Hooks StateHomemade's enter, complete, sequence-end, wait-restart, and exit events onto the local player once per Player instance.</summary>
    void WireHomemadePlayer(Player p)
    {
        if (p == null || ReferenceEquals(homemadePlayer, p)) return;
        homemadePlayer = p;
        p.HomemadeEntered += sub => OnHomemadeEntered(p, sub);
        p.HomemadeCompleted += () => OnHomemadeCompleted(p);
        p.HomemadeSequenceEnded += () => OnHomemadeSequenceEnded(p);
        p.HomemadeShouldRestart += () => OnHomemadeShouldRestart(p);
        p.HomemadeExited += () => OnHomemadeExited(p);
    }

    /// <summary>CStateManager::ChangeState (statemanager.cpp:297-301): any server state leaves StateHomemade (vfunc_25 returns false).</summary>
    void LeaveHomemadeForServerState(int state) => player?.LeaveHomemade();

    /// <summary>Clears any in-progress homemade harvest state, highlights, and casting bar on field leave, disconnect, or relogin.</summary>
    internal void ResetHomemadeOnLeave()
    {
        homemadeCubeAction.Clear(FunctionCubeHighlight);
        if (homemadePlayer != null && IsInstanceValid(homemadePlayer) && homemadePlayer.State == Player.MoveState.Homemade)
            homemadePlayer.LeaveHomemade();
        else if (homemadePlayer != null && IsInstanceValid(homemadePlayer) && homemadePlayer.Homemade.Active)
            OnHomemadeExited(homemadePlayer);
    }

    /// <summary>Turns off active homemade cube highlights and clears cached poll state when preempted by another action,
    /// Build Mode, Fishing, or Death.</summary>
    public void ClearHomemadeCubePoll() => homemadeCubeAction.Clear(FunctionCubeHighlight);

    /// <summary>HomemadeCubeAction::vfunc_1 (@0x14095dd20, actionkeyobject.cpp:2604-2637): polls usable breeding (7)
    /// and farming (8) cubes within MasteryObjectInteractionDistance on the same cube Z layer. Zero allocations.</summary>
    public bool PollHomemadeCube(Vec3 playerMs2)
    {
        var cubes = FieldCubeCells()?.Functions;
        if (selfObject < 0 || OwnPlayer == null || Me.Dead || cubes == null || cubes.Count == 0)
        {
            ClearHomemadeCubePoll();
            return false;
        }
        homemadeMasteryExpFn ??= MasteryExpOf;
        homemadeRequiredMasteryFn ??= RequiredMasteryForRecipe;
        var pos = new System.Numerics.Vector3((float)playerMs2.X, (float)playerMs2.Y, (float)playerMs2.Z);
        return homemadeCubeAction.Poll(cubes, pos, HomemadeInteractionDistance, OwnAccountId,
            CubeMap?.PlotMode == 1, homemadeMasteryExpFn, homemadeRequiredMasteryFn, FunctionCubeHighlight);
    }

    /// <summary>HomemadeCubeAction::vfunc_6 (@0x14095e110, actionkeyobject.cpp:2640-2661): tooltip caption (0 B on cache hit).</summary>
    string HomemadeCubeCaption() => homemadeCubeAction.Caption(CaptionTables());

    /// <summary>HomemadeCubeAction::vfunc_2 -> CHomemadeCubeObject::vfunc_8 (@0x141228810, functioncubeobject.cpp:1265-1316):
    /// checks meso for state 0, dismounts via RideOffActionHomemade (16) if riding, or enters StateHomemade (0x37).</summary>
    public bool UseHomemadeCube(string cubeId = null)
    {
        if (player == null || !IsInstanceValid(player) || Me.Dead) return false;
        var cubes = FieldCubeCells()?.Functions;
        if (cubes == null) return false;
        string id = string.IsNullOrEmpty(cubeId) ? homemadeCubeAction.CurrentId : cubeId;
        var c = cubes.Find(id);
        if (c == null) return false;
        var recipe = c.RecipeId != 0 ? MasteryRecipesNow.Find(c.RecipeId) : null;
        var d = homemadeCubeAction.DecideUse(cubes, id, CubeMap?.PlotMode == 1,
            MasteryExpOf(c.MasteryType), recipe?.RequireMastery ?? 0u,
            recipe != null, recipe?.RequireMeso ?? 0L, Me.Meso,
            player.Mount != null, OwnCurStateIdNow, ContentShutdown.HomemadeCubeShutdown,
            CubeMap != null && HomeOptionRows.CanChange(CurrentFieldData()?.MapType == 3, CubeMap.PlotMode == 1, CubeMap.Owner, OwnAccountId));
        switch (d.Outcome)
        {
            case HomemadeCubeActionState.UseOutcome.Shutdown:
                SystemNoticeSink?.Invoke(MessageBoxData.Common(ContentShutdownState.ShutdownNotice));
                return false;
            case HomemadeCubeActionState.UseOutcome.LackMeso:
                if (MessageBoxData.CommonByKey(HomemadeCubeActionState.LackMesoNoticeKey) is { Length: > 0 } msg)
                    SystemNoticeSink?.Invoke(msg);
                return false;
            case HomemadeCubeActionState.UseOutcome.RideOff:
            {
                var ride = player.Mount?.Data;
                if (game != null && RideOff.Request(true, ride != null, ride?.Type ?? 0, ride?.EnableRideOffUI ?? false,
                        d.RideOff.Type, false, new RideOffSkillRequest(d.RideOff), Send) == RideOff.Outcome.CantRide)
                    SystemNoticeSink?.Invoke(MessageBoxData.Common(RideOff.CantRideNoticeId));
                return false;
            }
            case HomemadeCubeActionState.UseOutcome.EnterState:
                WireHomemadePlayer(player);
                return player.EnterHomemade(d.SubState);
            default:
                return false;
        }
    }

    /// <summary>MyPC::vfunc_121 case 0x10 (mypc.cpp:3495-3504): after dismounting for RideOffActionHomemade, enters
    /// StateHomemade (0x37) with m_n38.</summary>
    void HomemadeAfterRideOff(RideOffHomemade hm)
    {
        if (player == null || !IsInstanceValid(player) || Me.Dead) return;
        WireHomemadePlayer(player);
        player.EnterHomemade(hm.Value38);
    }

    void OnHomemadeEntered(Player p, int sub)
    {
        var cubes = FieldCubeCells()?.Functions;
        var g = p.GlobalPosition;
        var pos = new System.Numerics.Vector3(g.X, -g.Z, g.Y);
        p.Homemade.Enter(sub, pos, HomemadeInteractionDistance, OwnAccountId, cubes,
            homemadeCanUseNoWatchFn ??= CanUseHomemadeNoWatch, out var mode4Ids);
        if (sub != HomemadeState.SubHarvest) return;
        if (CastingBar == null)
        {
            p.LeaveHomemade();
            return;
        }
        int durationMs = HomemadeState.HarvestDurationMs(HarvestBaseDurationMs, MasteryReduce);
        string label = CaptionTables().Common(HomemadeState.CastLabelKey) ?? "";
        CastingBar.StartCastingText(p.Homemade, label, durationMs, showTime: false, activeBar: true, endText: "");
        if (game != null && mode4Ids.Count > 0)
            FunctionCubeHomemadeRequest.SendBegin(mode4Ids, game.Profile, Send);
    }

    void OnHomemadeCompleted(Player p)
    {
        IReadOnlyList<string> ids;
        if (game?.Profile.IsGms2 == true)
        {
            var g = p.GlobalPosition;
            var pos = new System.Numerics.Vector3(g.X, -g.Z, g.Y);
            if (!p.Homemade.TryCompleteGms2(pos, HomemadeInteractionDistance, OwnAccountId, FieldCubeCells()?.Functions,
                homemadeCanUseWatchFn ??= CanUseHomemadeWatch, out ids)) return;
        }
        else
        {
            if (!p.Homemade.TryComplete(homemadeCanUseNoWatchFn ??= CanUseHomemadeNoWatch, out ids)) return;
        }
        CastingBar?.Cancel();
        if (game != null)
            FunctionCubeHomemadeRequest.SendEnd(ids, game.Profile, Send);
    }

    /// <summary>StateHomemade::EndOfSequence (@0x140ca4d50, statehomemade.cpp:268-280): checks HasCubeInReach(0) with
    /// slot-9 Auto-Gathering Badge and recipe LimitState. Zero allocations.</summary>
    HomemadeState.SequenceEndAction OnHomemadeSequenceEnded(Player p)
    {
        var g = p.GlobalPosition;
        var pos = new System.Numerics.Vector3(g.X, -g.Z, g.Y);
        return p.Homemade.OnSequenceEnded(HasOwnGem(GemEquip.AutoMasteryType), pos, HomemadeInteractionDistance,
            OwnAccountId, FieldCubeCells()?.Functions, homemadeLimitStateFn ??= HomemadeLimitState);
    }

    /// <summary>StateHomemade::vfunc_8 (@0x140ca4ad0, statehomemade.cpp:251-255): while in SubWait (0x92), checks
    /// HasCubeInReach(1) to restart sub 0x8f harvest. Zero allocations.</summary>
    bool OnHomemadeShouldRestart(Player p)
    {
        var g = p.GlobalPosition;
        var pos = new System.Numerics.Vector3(g.X, -g.Z, g.Y);
        return p.Homemade.ShouldRestartHarvest(HasOwnGem(GemEquip.AutoMasteryType), pos, HomemadeInteractionDistance,
            OwnAccountId, FieldCubeCells()?.Functions, homemadeCanUseWatchFn ??= CanUseHomemadeWatch,
            homemadeLimitStateFn ??= HomemadeLimitState);
    }

    void OnHomemadeExited(Player p)
    {
        CastingBar?.Cancel();
        p.Homemade.Exit();
    }

    /// <summary>CFunctionCubeService::FUN_14122f270 cases 9 and 10 (functioncubeobject.cpp:2492-2553): enters StateHomemade
    /// sub 0x90 (success) or 0x91 (fail); on success adds <paramref name="count"/> to the shared daily gather counts
    /// (g_143ab3150) and notifies UIMasteryDialog's pending sub-tab.</summary>
    void OnHomemadeResult(FunctionCubes.Cube c, bool success, int count)
    {
        if (c == null || player == null || !IsInstanceValid(player)) return;
        WireHomemadePlayer(player);
        player.EnterHomemade(success ? HomemadeState.SubSuccess : HomemadeState.SubFail);
        if (!success) return;
        if (c.RecipeId != 0)
        {
            Mastery.AddGathering(c.RecipeId, count, GatheringMyHome);
            if (MasteryRecipesNow.Find(c.RecipeId) is { } r)
                HomemadeMasteryPending?.Invoke(r.Type);
        }
    }
}
