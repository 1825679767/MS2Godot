using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The decisions CSceneStateGame::OnMastery (scenestategame.cpp:3920) and the damage paths make for the mastery dialog:
/// which of the dialog, its tabs and the game menu's 0x4f1e count are redone, whether a hit cancels the craft, and which
/// damage records the own player's OnDamagedMyPC gets. The HUD and the live session call these, so the rules are tested
/// without a movie or a field.
/// </summary>
public static class MasteryEvents
{
    /// <summary>What one Mastery message redraws (UIMasteryDialog::FUN_140eb4c10 / FUN_140eb4be0, UIGameMenuDialog::
    /// FUN_141938190). <see cref="LevelGuide"/> is the reward's AddLevelGuide.</summary>
    public readonly record struct Update(bool Dialog, bool Tabs, bool GameMenu, bool LevelGuide, int Type = -1, int Grade = -1)
    {
        /// <summary>The field object kind whose state effects are redone after the dialog (WorldService::FUN_141bc5e20); 0 none.</summary>
        public int FieldObjects { get; init; }
        /// <summary>True for breeding (5) and farming (6): refreshes homemade cube loop sounds (CFunctionCubeService::FUN_141232260, scenestategame.cpp:3987-3988).</summary>
        public bool HomemadeCubeSounds { get; init; }
        /// <summary>True for fishing (1): an open fishing book redoes SetFisher (UIFishingBookDialog @0x140f41a10, scenestategame.cpp:3945-3948).</summary>
        public bool FisherBook { get; init; }
        /// <summary>True for instrument (2): an open instrument dialog redoes UpdateMasteryBar (scenestategame.cpp:3950-3954).</summary>
        public bool InstrumentBar { get; init; }
    }

    /// <summary>The field object kind a production mastery's change redoes: 6, the gathering objects (scenestategame.cpp:3998).</summary>
    public const int ProductionFieldObjects = 6;

    /// <summary>
    /// Mode 0 (the exp change): the mastery dialog's own types only — 1 (fishing), 2 (instrument) and 0xb (pet taming)
    /// are other systems' and skip it; the tabs are redone only on a grade up and the game menu's count then too. Types
    /// 5 (breeding) and 6 (farming) refresh homemade cube loop sounds (CFunctionCubeService::FUN_141232260,
    /// scenestategame.cpp:3987-3988), and a production type (3 to 6, CMasteryManager::IsProductionType) then redoes the
    /// field's category 6 objects' state effects (WorldService::FUN_141bc5e20(6), scenestategame.cpp:3998-3999,
    /// worldservice_1.cpp:4530).
    /// </summary>
    public static Update OnExpChanged(int type, bool gradeUp) =>
        type is 1 or 2 or 0xb ? new Update(false, false, false, false) { FisherBook = type == 1, InstrumentBar = type == 2 }
            : new(true, gradeUp, gradeUp, false)
            {
                FieldObjects = MasteryRecipeTable.IsProductionType(type) ? ProductionFieldObjects : 0,
                HomemadeCubeSounds = type is 5 or 6,
            };

    /// <summary>One system chat line of OnMastery mode 0: the common string key, its one argument and the line's kind.</summary>
    public readonly record struct ExpNotice(string Key, object Arg, int Kind);

    /// <summary>The subType of a pet taming exp change (type 0xb) that asks the pet mastery event rate; any other asks the pet taming
    /// event rate (scenestategame.cpp:3965).</summary>
    public const int PetMasterySubType = 0xc80;

    /// <summary>OnMastery mode 0's system chat line (FUN_1412751b0(text, kind), scenestategame.cpp:3934-3982), or null for none.
    /// Type 1 (fishing) on a grade up: s_fishing_grade_up with the new grade's name, s_fishing_grade_up_max on the last grade, as a
    /// user notice (kind 10, :3940-3951). Type 2 (instrument): s_play_instrument_mastery with the gain when there is one and the
    /// old grade was not 4, kind 0x14 (:3957-3961). Type 0xb (pet taming): always a line with the gain, kind 0x14 —
    /// s_pettaming_mastery_event when the event for its subType runs (subType 0xc80: IsPetMasteryEventActive, any other:
    /// CGameRule::FUN_14047f300; <see cref="GameRuleSales"/>), else s_pettaming_mastery (:3962-3982). The other types have no line.</summary>
    public static ExpNotice? OnExpNotice(int type, uint gain, int oldGrade, bool gradeUp, int newGrade, int maxGrade, Func<int, string> fishingGradeName,
        int subType = 0, GameRuleSales rule = null)
    {
        if (type == 1 && gradeUp)
            return new(newGrade == maxGrade ? "s_fishing_grade_up_max" : "s_fishing_grade_up", fishingGradeName(newGrade), TalkKind.UserNotice);
        if (type == 2 && gain > 0 && oldGrade != 4) return new("s_play_instrument_mastery", gain, TalkKind.SystemNotice);
        if (type == 0xb)
        {
            bool running = rule != null && (subType == PetMasterySubType ? rule.PetMasteryEventActive : rule.PetTamingEventActive);
            return new(running ? "s_pettaming_mastery_event" : "s_pettaming_mastery", gain, TalkKind.SystemNotice);
        }
        return null;
    }

    /// <summary>Mode 1 (a grade reward): AddLevelGuide, then FUN_140eb4be0 (the tabs, no pending sub); the game menu's
    /// count is always redone.</summary>
    public static Update OnRewardReceived(uint rewardId) =>
        new(true, true, true, true, MasteryRecipeTable.TypeFromID(rewardId), MasteryRecipeTable.GradeFromID(rewardId));

    /// <summary>Mode 2 (a craft done): SetPendingSub, no redraw of the tabs.</summary>
    public static Update OnCrafted(int type) => new(true, false, false, false);

    /// <summary>OnDamagedMyPC (@0x140eb5320): a negative total damage (a hit) cancels the craft.</summary>
    public static bool CancelsCraft(long totalDamage) => totalDamage < 0;

    /// <summary>
    /// The damage records of a SkillDamage (0x3D) that hit the own player, one total per target record (MyPC::vfunc_113
    /// posts NotifyDamagedMyPC for each). The client's path drops a mode 3 record whose caster is not a PCBase in the field
    /// (OnDotDamage: FUN_141bd1200 of the object hit, the second int, == 0: FindObjectById then DynamicCast&lt;PCBase&gt; — players, npcs and pets),
    /// a mode 5 packet when the region skill object is gone (OnRegionSkillDamage: GetRegionSkillObject(nRegionId) == 0),
    /// and a mode 6 record whose own object (the record's id, the port's HitTarget) is not in the field (OnSplashDamage:
    /// FindObjectById(nOwnerId) == 0, a test per record); mode 1 has no such test. Mode 0 is a cast, not damage, and the
    /// undecoded modes are dropped. Only the first <paramref name="maxTargets"/> targets have a record: a mode 5 packet ends at
    /// an npc with property tag 0x1d and no collision anchors (OnRegionSkillDamage, scenestategame.cpp:7793-7820, returns
    /// before FUN_14146bc80, so no vfunc_35 and no vfunc_113 for it or any target after it; HitRecordGate.Reached).
    /// </summary>
    public static List<long> SelfRecords(SkillDamage d, int selfObject, Func<int, bool> isPcBaseObject, Func<int, bool> objectExists,
        Func<int, bool> isRegionSkill, int maxTargets = int.MaxValue)
    {
        var totals = new List<long>();
        if (d == null || d.Raw != null || selfObject <= 0) return totals;
        switch (d.Mode)
        {
            case 1:
                break;
            case 3:
                if (isPcBaseObject == null || !isPcBaseObject(d.TargetId)) return totals;   // FUN_141bd1200 on the object hit
                break;
            case 5:
                if (isRegionSkill == null || !isRegionSkill(d.RegionId)) return totals;
                break;
            case 6:
                // one record per target: its own object is the record's id (the reader sets no owner for the mode)
                for (int i = 0, n = Math.Min(d.Targets.Count, maxTargets); i < n; i++)
                    if (d.Targets[i] is var t && t.TargetId == selfObject && (objectExists == null || objectExists(t.TargetId)))
                        totals.Add(t.Hits.Sum(h => h.Damage));
                return totals;
            default:
                return totals;
        }
        for (int i = 0, n = Math.Min(d.Targets.Count, maxTargets); i < n; i++)
            if (d.Targets[i] is var t && t.TargetId == selfObject)
                totals.Add(t.Hits.Sum(h => h.Damage));
        return totals;
    }
}
