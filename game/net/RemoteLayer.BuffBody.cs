using Godot;
using Ms2.Ui.Skills;

namespace Ms2Godot.Net;

public sealed partial class RemoteLayer
{
    /// <summary>Another player's body as its buff list's alpha pass sets it (AdditionalCliList::ComputeAlphaBlending /
    /// FUN_140972770): the shadow, hide reason 3 with the name tag it takes, and the node alpha of its visual.</summary>
    sealed class PcBuffBody : IBuffBody
    {
        readonly RemoteLayer layer; readonly Remote r;
        public PcBuffBody(RemoteLayer layer, Remote r) { this.layer = layer; this.r = r; }
        public bool IsPc => true;
        public bool IsLocalPlayer => false;
        public bool IsDead => r.Pc.States.Dead;
        // PC::vfunc_122 of the local player (pc.cpp:4461) or the PC's PvP info having a point (additionalcli_2.cpp:501-506)
        public bool HiddenFromLocal => layer.PcHostileToOwn(r) || r.Pvp.HasPoint;
        public void SetShadow(bool on) => FieldShadows.SetShadowEnabled(r.Pc.Body, on);
        public void SetHideReason3(bool on)
        {
            r.Pc.SetHideReason(BuffHideReason, on);
            layer.tags.SetHidden(r.Root, r.Pc.BarCulled);
        }
        public void SetAlpha(float alpha)
        {
            NodeFade.Set(r.Visual, alpha, true);
            PartsAlpha(r, alpha);   // PC::vfunc_42's tail loop and random target (pc.cpp:4564-4570)
        }
        /// <summary>PC::m_mapTail1280, made with the first tail.</summary>
        public PcTails Tails;
        public void ApplyCostumeSet(uint costumeSetId)
        {
            if (r.Costume.Apply(costumeSetId, r.Gender, layer.CostumeSets(), layer.CostumeItemExists) && r.GearDressed)
                layer.Redress(r);
        }
        public void RemoveCostumeSet(uint costumeSetId)
        {
            if (r.Costume.Remove(costumeSetId) && r.GearDressed)
                layer.Redress(r);
        }
        public void ClearCostumeSet()
        {
            if (r.Costume.Clear() && r.GearDressed)
                layer.Redress(r);
        }
        public void AddTail(uint additionalId, int tailId, int overlapCount) => MakeTails().Set.Add(additionalId, tailId, overlapCount);
        /// <summary>The PC's own tail of the survival fields (<see cref="Ms2.Ui.Skills.BuffTailSet.SetOwn"/>).</summary>
        public void SetOwnTail(Ms2.Ui.Skills.SurvivalSkins skins) { if (Tails != null || skins.TailCount > 0) MakeTails().Set.SetOwn(skins); }
        PcTails MakeTails()
        {
            if (Tails != null) return Tails;
            Tails = layer.NewTails();
            Tails.Set.SetVisible(r.Visual.Visible);
            return Tails;
        }
        public void SetTailCount(uint additionalId, int overlapCount) => Tails?.Set.SetCount(additionalId, overlapCount);
        public void RemoveTail(uint additionalId) => Tails?.Set.Remove(additionalId);
        public void ClearTails() => Tails?.Set.Clear();   // ~PC (pc.cpp:785-789)
        public bool IsBattleRiding => r.Ridee?.Mount?.Data.Type == Ms2.Ui.RideOff.TypeBattle;   // PCBase::IsBattleRiding (pcbase.cpp:3182-3187)
        public void SetListHidden(bool hidden)
        {
            layer.tags.SetBuffHidden(r.Root, hidden);
            layer.FeedHud(r);
        }
        public void SetScale(float multiplier, float dt)
        {
            r.Pc.ScaleA8 = multiplier;
            if (r.Pc.BuffRatio == multiplier) return;
            r.Pc.BuffRatio = BuffScale.Ease(r.Pc.BuffRatio, multiplier, dt);
            r.Visual.Scale = Vector3.One * r.Pc.BuffRatio;
        }
    }

    /// <summary>A field npc's body as its buff list's alpha pass sets it, as <see cref="PcBuffBody"/>.</summary>
    sealed class NpcBuffBody : IBuffBody
    {
        readonly RemoteLayer layer; readonly int id;
        public NpcBuffBody(RemoteLayer layer, int id) { this.layer = layer; this.id = id; }
        public bool IsPc => false;
        public bool IsLocalPlayer => false;
        public bool IsDead => layer.npcs.IsDead(id);
        public bool HiddenFromLocal => false;
        public void SetShadow(bool on) => FieldShadows.SetShadowEnabled(layer.npcs.RootOf(id), on);
        public void SetHideReason3(bool on) => layer.npcs.SetHideReason(id, BuffHideReason, on);
        public void SetAlpha(float alpha) => NodeFade.Set(layer.npcs.RootOf(id), alpha, true);
        public void RemoveTracked() => layer.npcs.StopFade(id);
        public void SetListHidden(bool hidden) => layer.tags.SetBuffHidden(layer.npcs.RootOf(id), hidden);
        public void SetScale(float multiplier, float dt) => layer.npcs.SetBuffScale(id, multiplier, dt);
    }

    /// <summary>The hide reason of a fully faded buff owner (AdditionalCliList::FUN_140972770: AddHideReason(3)).</summary>
    internal const int BuffHideReason = 3;
}
