using System;
using System.Collections.Generic;
using Godot;
using Ms2.Net.Packets;

namespace Ms2Godot.Net;

// The pet-taming miss effect of a skill damage packet (PCBase::FUN_141671c20's other arm, pcbase.cpp:3940-3953).
public sealed partial class RemoteLayer
{
    readonly List<int> tamingMisses = new();
    Func<int, int> mainTypeOf;
    string tamingMissEffect;

    /// <summary>One <see cref="Ms2.Ui.Hud.DamageNumbers.TamingMisses"/> effect per type 2 hit of a no-damage main type 0x12 attack,
    /// inserted on the target (SetActor) with NoticeMessage's default object kind.</summary>
    void PlayTamingMisses(SkillDamage d)
    {
        tamingMisses.Clear();
        isObject ??= Tracker.HasObject;
        mainTypeOf ??= id => Ms2.Ui.GameTables.Shared(packs, Ms2Godot.GameOptions.StringLanguage).Skills.GetSkillData((uint)id)?.MainType ?? 0;
        // a mode 5 packet ends at a tag 0x1d npc with no anchors (scenestategame.cpp:7793-7820): no vfunc_35 from there on
        Ms2.Ui.Hud.DamageNumbers.TamingMisses(d, SkillDamage, mainTypeOf, isObject, tamingMisses, RegionSkillOf, RecordsReached(d));
        if (tamingMisses.Count == 0) return;
        tamingMissEffect ??= Ms2.Ui.FeatureElements.Constants(packs).String(Ms2.Ui.Hud.DamageNumbers.TamingMissKey, Ms2.Ui.Hud.DamageNumbers.TamingMissDefault);
        foreach (int id in tamingMisses)
            if (NodeOf(id) is { } node)
                combat.PlayEffectOn(tamingMissEffect, node, Ms2.Ui.Hud.DamageNumbers.TamingMissKind);
    }

    /// <summary>The taming layer's pet of an object id (FindPetById): a field pet of the npc layer, with its CPet height
    /// (FUN_141670390: OffsetNpcHpbar and its bar's m_f174), its FieldAddPet taming rank (CPet::SetGrade) and owner.</summary>
    LiveTamingBars.Target? TamingTarget(int objectId)
    {
        if (npcs.PetAddOf(objectId) is not { } pet || npcs.RootOf(objectId) is not { } root) return null;
        var anchor = npcs.AnchorOf(objectId);
        return new(root, anchor, () => npcs.IsDead(objectId), () => bars.NpcHpBarHeight(root), pet.TamingRank, pet.OwnerId);
    }

    /// <summary>CPet::SetTamingPoint (@0x140b10a10): ShowSystemNotice(GetStringCommonByKey(s_pet_msg_taming_max_point), 1, 1)
    /// for the local tamer.</summary>
    static void TamingMaxNotice()
    {
        string text = Ms2.Ui.Hud.MessageBoxData.CommonByKey("s_pet_msg_taming_max_point");
        if (!string.IsNullOrEmpty(text)) LiveSession.Instance?.SystemNoticeSink?.Invoke(text);
    }
}
