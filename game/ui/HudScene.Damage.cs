using System;
using Ms2.Ui.Hud;
using Ms2Godot.World;

namespace Ms2Godot.Ui;

// The live damage numbers: the skill damage records of the field through UIDamageText.
public partial class HudScene
{
    Action unwatchDamage;

    /// <summary>
    /// PCBase::vfunc_111 (@0x141674c60, pcbase.cpp:2844) finds UIDamageText (0x4e32) and calls FUN_141911e90 with the
    /// target: an npc's number goes to <see cref="DamageText.OnNpc"/>, another player's to <see cref="DamageText.OnPc"/>,
    /// the own player's to <see cref="DamageText.OnPlayer"/>; the caster is the local player when it is the own object.
    /// The gains: OnExpUp's exp (an npc's at the end of its death sequence), a picked meso or type 3 item (CDropItem::SetState(3)) to DamageText's OnExp / OnMeso / OnItem.
    /// vfunc_111's UIDPSDialog::AddDamage feeds only the developer DPS dialog (uidpsdialog.cpp; its movie ships only in
    /// GfxDebug.m2d, not in the retail KMS2 or GMS2 data), so it has nothing to port; the retail damage meters (individual,
    /// party, chaos: HudScene.IndividualDps.cs, HudScene.PartyDps.cs, HudScene.ChaosDps.cs) are ported.
    /// </summary>
    void WatchDamageNumbers()
    {
        unwatchDamage?.Invoke();
        if (Net.LiveSession.Instance is not { } live) return;
        Action<DamageNumber, FieldNpcs.Placed, DamageTarget> on = (n, npc, pc) =>
        {
            if (damageText == null) return;
            bool casterMe = n.CasterId == live.SelfObjectId;
            bool targetMe = n.TargetId == live.SelfObjectId;
            // bMySummon (uidamagetext.cpp:339-342): the caster is a pet whose owner is the local player; read only where it
            // counts, a number that is not the own damage (:409-418)
            bool mySummon = !casterMe && !targetMe && live.PetOwnerOf(n.CasterId) is var owner and not 0 && owner == live.SelfObjectId;
            // bGem (uidamagetext.cpp:354, :399-407): a PC caster's usable type 2 gem (FUN_141270740(2)) for a damage grade
            // on another target; the font shows only once loaded (DamageText.Spawn)
            int gem = DamageTextNames.GemShows(n.Grade, targetMe) ? World.NpcEmoticons.Live?.WornGemId(n.CasterId, 2) ?? 0 : 0;
            if (targetMe) damageText.OnPlayer(n.Value, n.Grade);
            else if (npc != null) damageText.OnNpc(npc, n.Value, n.Grade, casterMe, gem, mySummon, n.HitPos);
            else if (pc != null) damageText.OnPc(pc, n.Value, n.Grade, casterMe, gem, TargetUser(live, n.TargetId, n.CasterId, casterMe), mySummon);
        };
        Action<int> font = id => damageText?.LoadDamageFont(id);
        Action<long, int> exp = (v, type) => damageText?.OnExp(v, type);
        Action<FieldNpcs.Placed, long> npcExp = (npc, v) => damageText?.OnNpcExp(npc, v);
        Action<DamageTarget, long> meso = (pc, v) => damageText?.OnMeso(pc, v);
        Action<DamageTarget, int, string> item = (pc, n, icon) => damageText?.OnItem(pc, n, icon);
        live.DamageNumbered += on;
        live.ExpGained += exp;
        live.NpcExpShown += npcExp;
        live.MesoGained += meso;
        live.ItemGained += item;
        World.NpcEmoticons.DamageFontAsked += font;
        unwatchDamage = () => { World.NpcEmoticons.DamageFontAsked -= font; live.DamageNumbered -= on; live.ExpGained -= exp; live.NpcExpShown -= npcExp; live.MesoGained -= meso; live.ItemGained -= item; };
    }
    /// <summary>
    /// The bUser of a number on another player (uidamagetext.cpp:356-373, <see cref="DamageTextNames.TargetUser"/>): the
    /// caster found as a PC (WorldService::FUN_141bd1200, GetTargetKind 0), the own PC or another player, then the target's
    /// PC::vfunc_122 on it (<see cref="Ms2.Ui.Skills.SkillHit.PcHostile"/> with the field's pkMode), the caster's
    /// forceApplyTarget, and observer mode's observed caster override (m_bObserver / m_nObservedId, :367-372); a caster that
    /// is no PC of the field gives User.
    /// </summary>
    bool TargetUser(Net.LiveSession live, int targetId, int casterId, bool casterMe)
    {
        if (!live.TryPcCandidate(targetId, out var target)) return true;
        Ms2.Ui.Skills.HitCandidate caster;
        if (casterMe) caster = OwnPcRelation(live);
        else if (!live.TryPcCandidate(casterId, out caster)) return true;
        bool hostile = Ms2.Ui.Skills.SkillHit.PcHostile(target, caster, (slotField?.PkMode ?? 0) != 0);
        long casterCharId = damageText.Observer ? live.CharacterIdOfObject(casterId) : 0;
        return DamageTextNames.TargetUser(false, true, hostile, caster.ForceApplyTarget,
            damageText.Observer, damageText.ObservedId, casterCharId);
    }
}
