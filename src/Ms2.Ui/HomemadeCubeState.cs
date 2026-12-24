using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Hud;

namespace Ms2.Ui;

/// <summary>
/// HomemadeCubeAction (action key 2, actionkeyobject.cpp:523, :2600-2683) and CHomemadeCubeObject::vfunc_8
/// (@0x141228810, functioncubeobject.cpp:1265-1316): polls nearby usable breeding (kind 7) and farming (kind 8)
/// cubes within MasteryObjectInteractionDistance on the same 150-unit cube Z layer (0 B per poll), toggles each
/// cube's entity highlight (FUN_1412277d0), formats the counted caption ("{name} x{count}" in CAtlMap order), and
/// decides whether Space starts StateHomemade (0x37), dismounts first via RideOffActionHomemade (16), or refuses
/// with s_mastery_error_lack_meso.
/// </summary>
public sealed class HomemadeCubeActionState
{
    /// <summary>HomemadeCubeAction::vfunc_5 (@0x14095e0f0, actionkeyobject.cpp:2673).</summary>
    public const int ActionKey = 2;
    /// <summary>HomemadeCubeAction::vfunc_6 (@0x14095e110, actionkeyobject.cpp:2660): GetActionCaption(0x634, text).</summary>
    public const int CaptionPrefixId = 0x634;
    /// <summary>Client::Constants MasteryObjectInteractionDistance default.</summary>
    public const float DefaultInteractionDistance = 300f;
    /// <summary>CHomemadeCubeObject::vfunc_8 (functioncubeobject.cpp:1280): notice key when state 0 lacks recipe meso.</summary>
    public const string LackMesoNoticeKey = "s_mastery_error_lack_meso";

    public enum UseOutcome { None, EnterState, RideOff, LackMeso, Shutdown }

    public readonly record struct UseDecision(UseOutcome Outcome, int SubState = 0, RideOffHomemade RideOff = null);

    readonly List<FunctionCubes.Cube> scratch = new();
    readonly List<FunctionCubes.Cube> usable = new();
    readonly List<int> captionItems = new();
    GameTables cachedCaptionTables;
    string cachedCaption;

    /// <summary>m_str18: id of the nearest usable homemade cube, "" when none.</summary>
    public string CurrentId { get; private set; } = "";
    /// <summary>Cached reference to the nearest usable homemade cube.</summary>
    public FunctionCubes.Cube Current { get; private set; }
    /// <summary>m_cubes: all usable homemade cubes currently in reach on the same Z layer.</summary>
    public IReadOnlyList<FunctionCubes.Cube> UsableCubes => usable;

    /// <summary>
    /// HomemadeCubeAction::vfunc_1 (@0x14095dd20, actionkeyobject.cpp:2604-2637):
    /// collects homemade cubes for <paramref name="accountId"/>, checks distance &lt; <paramref name="interactionDistance"/>,
    /// same 150-unit Z layer (FUN_1408a1360), and CHomemadeCubeObject::FUN_141229000(1), updates entity highlights
    /// (FUN_1412277d0), records every usable cube in <see cref="UsableCubes"/>, and keeps the nearest in
    /// <see cref="CurrentId"/>. Zero allocations per poll.
    /// </summary>
    public bool Poll(FunctionCubes cubes, Vector3 playerPos, float interactionDistance, long accountId,
        bool designMode, Func<int, uint> masteryExpOf, Func<int, uint> requiredMasteryOf, Action<int, bool> highlight = null)
    {
        cubes?.SwitchOffGone(usable, highlight);
        usable.Clear();
        CurrentId = "";
        Current = null;
        if (cubes == null || cubes.Count == 0) return false;

        cubes.CollectHomemade(scratch, accountId);
        float nearest = float.MaxValue;
        FunctionCubes.Cube best = null;
        for (int i = 0; i < scratch.Count; i++)
        {
            var c = scratch[i];
            float dist = Vector3.Distance(playerPos, c.Position);
            bool ok = dist < interactionDistance
                && FunctionCubes.SameCubeLayer(playerPos, c.Position)
                && FunctionCubes.CanUseHomemade(c, watchCooldown: true, designMode,
                    masteryExpOf?.Invoke(c.MasteryType) ?? 0u,
                    requiredMasteryOf?.Invoke(c.RecipeId) ?? 0u);
            if (c.Highlighted != ok)
            {
                c.Highlighted = ok;
                highlight?.Invoke(c.CellKey, ok);
            }
            if (!ok) continue;
            usable.Add(c);
            if (dist < nearest)
            {
                nearest = dist;
                best = c;
            }
        }
        if (best == null) return false;
        CurrentId = best.Id;
        Current = best;
        return true;
    }

    /// <summary>Clears cached poll state and turns off any active cube highlights (used when preempted by another
    /// action, Build Mode, Fishing, Death, or field leave / disconnect).</summary>
    public void Clear(Action<int, bool> highlight = null)
    {
        for (int i = 0; i < usable.Count; i++)
        {
            var c = usable[i];
            if (!c.Highlighted) continue;
            c.Highlighted = false;
            highlight?.Invoke(c.CellKey, false);
        }
        scratch.Clear();
        usable.Clear();
        captionItems.Clear();
        cachedCaptionTables = null;
        cachedCaption = null;
        CurrentId = "";
        Current = null;
    }

    /// <summary>
    /// Zero-allocation tooltip caption overload taking <see cref="GameTables"/> directly (avoids allocating method-group
    /// delegates on every 100 ms ActionTooltip refresh).
    /// </summary>
    public string Caption(GameTables tables)
    {
        if (usable.Count == 0) return "";
        if (cachedCaption != null && ReferenceEquals(tables, cachedCaptionTables) && CaptionItemsMatch())
            return cachedCaption;
        cachedCaptionTables = tables;
        return BuildCaption(tables != null ? tables.Common(CaptionPrefixId) : "", tables, null);
    }

    /// <summary>
    /// HomemadeCubeAction::vfunc_6 (@0x14095e110, actionkeyobject.cpp:2640-2661):
    /// groups <see cref="UsableCubes"/> by item display name, formats each as "{0} x{1}" joined by ", " in CAtlMap
    /// key order, and wraps with GetActionCaption(0x634, text). Cached while the item-id list is unchanged (0 B).
    /// </summary>
    public string Caption(Func<int, string> commonById, Func<int, string> itemName)
    {
        if (usable.Count == 0) return "";
        if (cachedCaption != null && cachedCaptionTables == null && CaptionItemsMatch())
            return cachedCaption;
        cachedCaptionTables = null;
        return BuildCaption(commonById?.Invoke(CaptionPrefixId) ?? "", null, itemName);
    }

    bool CaptionItemsMatch()
    {
        if (captionItems.Count != usable.Count) return false;
        for (int i = 0; i < usable.Count; i++)
            if (captionItems[i] != usable[i].ItemId) return false;
        return true;
    }

    string BuildCaption(string prefix, GameTables tables, Func<int, string> itemName)
    {
        captionItems.Clear();
        var names = new List<string>(usable.Count);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < usable.Count; i++)
        {
            int itemId = usable[i].ItemId;
            captionItems.Add(itemId);
            string name = (tables != null ? tables.ItemName(itemId) : itemName?.Invoke(itemId)) ?? "";
            names.Add(name);
            counts[name] = counts.TryGetValue(name, out int n) ? n + 1 : 1;
        }
        var text = new StringBuilder();
        foreach (string name in QuestLog.AtlStringMapOrder(names))
        {
            if (text.Length != 0) text.Append(", ");
            text.Append(ClientFormat.Format("{0} x{1}", name, counts[name]));
        }
        return cachedCaption = ActionCaption.Of(prefix ?? "", text.ToString());
    }

    /// <summary>
    /// HomemadeCubeAction::vfunc_2 (@0x14095e0d0) -> FunctionCubeAction::vfunc_2 (@0x14095b280) ->
    /// CHomemadeCubeObject::vfunc_8 (@0x141228810, functioncubeobject.cpp:1265-1316):
    /// checks FUN_141229000(1); for state 0 checks meso &gt;= recipe price then requests sub 0x8e (or RideOffHomemade);
    /// for state 2 requests sub 0x8f (or RideOffHomemade), skipping when already in StateHomemade (0x37).
    /// The global client's vfunc_2 (@0x1404fe1f0) first refuses with the shut down notice while
    /// <see cref="ContentShutdownState.HomemadeCubeShutdown"/> (<paramref name="shutdown"/>) and the home is not the player's own
    /// (<paramref name="ownHome"/>, FUN_1410d5640); the Korean one has no such check.
    /// </summary>
    public UseDecision DecideUse(FunctionCubes cubes, string cubeId, bool designMode, uint masteryExp, uint requiredMastery,
        bool hasRecipe, long recipeMeso, long playerMeso, bool riding, int curStateId, bool shutdown = false, bool ownHome = true)
    {
        if (shutdown && !ownHome) return new UseDecision(UseOutcome.Shutdown);
        string id = string.IsNullOrEmpty(cubeId) ? CurrentId : cubeId;
        var c = cubes?.Find(id);
        if (!FunctionCubes.CanUseHomemade(c, watchCooldown: true, designMode, masteryExp, requiredMastery))
            return new UseDecision(UseOutcome.None);
        int recipeId = c.RecipeId;
        if (c.State == 0)
        {
            if (!hasRecipe) return new UseDecision(UseOutcome.None);
            if (playerMeso < recipeMeso) return new UseDecision(UseOutcome.LackMeso);
            if (riding)
                return new UseDecision(UseOutcome.RideOff, HomemadeState.SubFeed,
                    new RideOffHomemade(0, id, recipeId, (ushort)c.MasteryType, HomemadeState.SubFeed));
            return new UseDecision(UseOutcome.EnterState, HomemadeState.SubFeed);
        }
        if (c.State == 2)
        {
            if (riding)
                return new UseDecision(UseOutcome.RideOff, HomemadeState.SubHarvest,
                    new RideOffHomemade(0, id, recipeId, (ushort)c.MasteryType, HomemadeState.SubHarvest));
            if (curStateId == HomemadeState.StateId) return new UseDecision(UseOutcome.None);
            return new UseDecision(UseOutcome.EnterState, HomemadeState.SubHarvest);
        }
        return new UseDecision(UseOutcome.None);
    }
}

/// <summary>
/// PC state 0x37 StateHomemade (client/ms2/statehomemade.cpp:151-399; GMS2 0x1406b89e0-0x1406b9830): plays
/// Object_React_C (0x8f) / Breed_End_A (0x90) / Breed_End_B (0x91) / Breed_Idle_A (other), opens casting bar 0x4e72
/// with MasteryReduce.Apply(HarvestDuration) and s_action_harvesting on sub 0x8f, collects usable homemade cubes within
/// MasteryObjectInteractionDistance on the same cube Z layer (FUN_141229000(0)), sends FunctionCube mode 4 on enter and
/// mode 5 on cast completion (GMS2: nothing on enter, one mode 4 per cube on completion), cancels on move input
/// (vfunc_8 -> Walk) or hit (vfunc_7), and on animation end for sub != 0x8f (EndOfSequence) transitions to sub 0x92
/// (SubWait) when HasCubeInReach(0) holds with the Auto-Gathering Badge (PCGemEquip slot 9) worn, then re-enters sub
/// 0x8f in vfunc_8 once HasCubeInReach(1) holds.
/// </summary>
public sealed class HomemadeState : ICastingEventListener
{
    public const int StateId = 0x37;
    /// <summary>StateHomemade m_n10 sub-states (statehomemade.cpp:296-305, functioncubeobject.cpp:1288-1312, :2514, :2549).</summary>
    public const int SubFeed = 0x8e, SubHarvest = 0x8f, SubSuccess = 0x90, SubFail = 0x91, SubWait = 0x92;
    /// <summary>StateHomemade::FillCastingInfo (@0x140ca4f30, statehomemade.cpp:312).</summary>
    public const string CastLabelKey = "s_action_harvesting";
    /// <summary>Client::Constants HarvestDuration default (unit_1402ab440_constantsblocks.cpp:1058, 3000 ms).</summary>
    public const uint DefaultHarvestDurationMs = 3000u;

    /// <summary>Outcome of <see cref="OnSequenceEnded"/> (StateHomemade::EndOfSequence, statehomemade.cpp:268-280).</summary>
    public enum SequenceEndAction { Stay, Wait, ExitToIdle }

    readonly List<FunctionCubes.Cube> scratch = new();
    readonly List<FunctionCubes.Cube> activeCubes = new();
    readonly List<string> sendIds = new();

    public bool Active { get; private set; }
    public int Sub { get; private set; }
    /// <summary>StateHomemade::m_spHarvest != 0 (statehomemade.cpp:156, :213, :251): set on Enter, cleared on Exit.</summary>
    public bool HasHarvestData { get; private set; }
    public bool CastFinished { get; private set; }
    public bool CastCancelled { get; private set; }
    public IReadOnlyList<FunctionCubes.Cube> ActiveCubes => activeCubes;

    /// <summary>StateHomemade::GetActionAnimation (@0x140ca4e50, statehomemade.cpp:296-305).</summary>
    public static string ActionAnimation(int sub) => sub switch
    {
        SubHarvest => "Object_React_C",
        SubSuccess => "Breed_End_A",
        SubFail => "Breed_End_B",
        _ => "Breed_Idle_A",
    };

    /// <summary>StateHomemade::GetHarvestDuration (@0x140ca4e00, statehomemade.cpp:288-292): HarvestDuration scaled by MasteryReduce.</summary>
    public static int HarvestDurationMs(uint baseDurationMs, MasteryReduceRule reduce) =>
        (int)(reduce != null ? reduce.Apply(baseDurationMs) : baseDurationMs);

    /// <summary>
    /// StateHomemade::vfunc_4 (@0x140ca4460, statehomemade.cpp:151-188): for sub 0x8f collects homemade cubes passing
    /// FUN_141229000(0) within <paramref name="interactionDistance"/> (inclusive: fDist &gt; dist skips, :178) and on the
    /// same cube Z layer (FUN_1408a1360, :180), returning their ids in <paramref name="mode4Ids"/> (a reused list).
    /// Non-0x8f subs (0x8e, 0x90, 0x91) leave <paramref name="mode4Ids"/> empty.
    /// </summary>
    public void Enter(int sub, Vector3 playerPos, float interactionDistance, long accountId, FunctionCubes cubes,
        Func<FunctionCubes.Cube, bool> canUseNoWatch, out IReadOnlyList<string> mode4Ids)
    {
        Active = true;
        Sub = sub;
        HasHarvestData = true;
        CastFinished = false;
        CastCancelled = false;
        activeCubes.Clear();
        sendIds.Clear();
        if (sub == SubHarvest && cubes != null)
        {
            cubes.CollectHomemade(scratch, accountId);
            for (int i = 0; i < scratch.Count; i++)
            {
                var c = scratch[i];
                if (canUseNoWatch != null && !canUseNoWatch(c)) continue;
                if (Vector3.Distance(playerPos, c.Position) > interactionDistance) continue;
                if (!FunctionCubes.SameCubeLayer(playerPos, c.Position)) continue;
                activeCubes.Add(c);
                sendIds.Add(c.Id);
            }
        }
        mode4Ids = sendIds;
    }

    /// <summary>StateHomemade::OnCastingFinished (@0x140ca4d30, statehomemade.cpp:264).</summary>
    public void OnCastingFinished()
    {
        if (Active) CastFinished = true;
    }

    public void OnCastingCancelled()
    {
        if (Active) CastCancelled = true;
    }

    /// <summary>
    /// StateHomemade::vfunc_3 (@0x140ca49d0, statehomemade.cpp:229-240) + SendFunctionCubeMode5 (@0x140ca54f0, :367-386):
    /// when casting finished on KMS, fills <paramref name="mode5Ids"/> with cubes in <see cref="ActiveCubes"/> still passing
    /// FUN_141229000(0) and returns true. Zero allocations.
    /// </summary>
    public bool TryComplete(Func<FunctionCubes.Cube, bool> canUseNoWatch, out IReadOnlyList<string> mode5Ids)
    {
        if (!Active || !CastFinished)
        {
            mode5Ids = null;
            return false;
        }
        sendIds.Clear();
        for (int i = 0; i < activeCubes.Count; i++)
        {
            var c = activeCubes[i];
            if (canUseNoWatch == null || canUseNoWatch(c)) sendIds.Add(c.Id);
        }
        mode5Ids = sendIds;
        return true;
    }

    /// <summary>
    /// GMS2 StateHomemade::vfunc_3 (0x1406b8e00-0x1406b915e): at cast completion collects homemade cubes via
    /// CollectHomemadeCubes (0x1409b0a90), filtering by <paramref name="canUseWatch"/> (0x1409a91e0, watchCooldown: true),
    /// distance &lt;= <paramref name="interactionDistance"/> (0x1406b8fa0), and SameCubeLayer (0x1404b70f0), returning their
    /// ids in a reused list (0 B allocated).
    /// </summary>
    public bool TryCompleteGms2(Vector3 playerPos, float interactionDistance, long accountId, FunctionCubes cubes,
        Func<FunctionCubes.Cube, bool> canUseWatch, out IReadOnlyList<string> mode4Ids)
    {
        if (!Active || !CastFinished)
        {
            mode4Ids = null;
            return false;
        }
        sendIds.Clear();
        if (cubes != null)
        {
            cubes.CollectHomemade(scratch, accountId);
            for (int i = 0; i < scratch.Count; i++)
            {
                var c = scratch[i];
                if (canUseWatch != null && !canUseWatch(c)) continue;
                if (Vector3.Distance(playerPos, c.Position) > interactionDistance) continue;
                if (!FunctionCubes.SameCubeLayer(playerPos, c.Position)) continue;
                sendIds.Add(c.Id);
            }
        }
        mode4Ids = sendIds;
        return true;
    }

    /// <summary>
    /// StateHomemade::HasCubeInReach (@0x140ca4fd0, statehomemade.cpp:318-346; GMS2 @0x1406b9570):
    /// returns true when the local PC wears a usable Auto-Gathering Badge (PCGemEquip::FUN_141270740(9)) and at least
    /// one homemade cube collected for <paramref name="accountId"/> passes:
    /// when <paramref name="watchReady"/> is true (nMode != 0), <paramref name="canUseWatch"/> (FUN_141229000(1));
    /// 3D distance &lt;= <paramref name="interactionDistance"/>; same 150-unit cube Z layer (FUN_1408a1360);
    /// cube has FunctionCubeData; and CMasteryTable::LimitState(recipeId) != 3. Zero allocations.
    /// </summary>
    public bool HasCubeInReach(bool watchReady, bool hasAutoGatherBadge, Vector3 playerPos, float interactionDistance,
        long accountId, FunctionCubes cubes, Func<FunctionCubes.Cube, bool> canUseWatch, Func<int, int> limitStateOf)
    {
        if (!hasAutoGatherBadge || cubes == null) return false;
        cubes.CollectHomemade(scratch, accountId);
        for (int i = 0; i < scratch.Count; i++)
        {
            var c = scratch[i];
            if (watchReady && canUseWatch != null && !canUseWatch(c)) continue;
            if (Vector3.Distance(playerPos, c.Position) > interactionDistance) continue;
            if (!FunctionCubes.SameCubeLayer(playerPos, c.Position)) continue;
            if (c.Data == null) continue;
            if (limitStateOf == null || limitStateOf(c.RecipeId) == 3) continue;
            return true;
        }
        return false;
    }

    /// <summary>
    /// StateHomemade::EndOfSequence (@0x140ca4d50, statehomemade.cpp:268-280; GMS2 @0x1406b9370):
    /// does nothing while harvesting (0x8f). For any other sub (0x8e, 0x90, 0x91, 0x92), checks HasCubeInReach(0):
    /// if true, transitions Sub to SubWait (0x92) and returns <see cref="SequenceEndAction.Wait"/> (caller plays action 0);
    /// else returns <see cref="SequenceEndAction.ExitToIdle"/>. Zero allocations.
    /// </summary>
    public SequenceEndAction OnSequenceEnded(bool hasAutoGatherBadge, Vector3 playerPos, float interactionDistance,
        long accountId, FunctionCubes cubes, Func<int, int> limitStateOf)
    {
        if (!Active || Sub == SubHarvest) return SequenceEndAction.Stay;
        if (HasCubeInReach(watchReady: false, hasAutoGatherBadge, playerPos, interactionDistance, accountId, cubes,
                canUseWatch: null, limitStateOf))
        {
            Sub = SubWait;
            return SequenceEndAction.Wait;
        }
        return SequenceEndAction.ExitToIdle;
    }

    /// <summary>
    /// StateHomemade::vfunc_8 (@0x140ca4ad0, statehomemade.cpp:251-255; GMS2 @0x1406b91d0):
    /// while waiting in SubWait (0x92) with active harvest data, returns true when HasCubeInReach(1) holds so the caller
    /// re-enters StateHomemade (0x37) with SubHarvest (0x8f). Zero allocations.
    /// </summary>
    public bool ShouldRestartHarvest(bool hasAutoGatherBadge, Vector3 playerPos, float interactionDistance,
        long accountId, FunctionCubes cubes, Func<FunctionCubes.Cube, bool> canUseWatch, Func<int, int> limitStateOf)
    {
        if (!Active || Sub != SubWait || !HasHarvestData) return false;
        return HasCubeInReach(watchReady: true, hasAutoGatherBadge, playerPos, interactionDistance, accountId, cubes,
            canUseWatch, limitStateOf);
    }

    /// <summary>StateHomemade::vfunc_5 (@0x140ca4930, statehomemade.cpp:204-219): resets state on exit.</summary>
    public void Exit()
    {
        Active = false;
        Sub = 0;
        HasHarvestData = false;
        CastFinished = false;
        CastCancelled = false;
        activeCubes.Clear();
        sendIds.Clear();
    }
}
