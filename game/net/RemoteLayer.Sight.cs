using System;
using Godot;
using Ms2.Ui;

namespace Ms2Godot.Net;

// The world update's two hide passes over the other players and the npcs: the field's sight band (hide reason 7) and the
// bush volumes (hide reason 6). Both run once per frame per object, allocation free.
public partial class RemoteLayer
{
    /// <summary>The field property 6 (FieldPropertySightRange) as a whole, null without one.</summary>
    public Func<Ms2.Net.Packets.FieldProperty.SightRange> SightBand;
    /// <summary>The local player's current state id (PCBase::GetCurStateId), 0 when none.</summary>
    public Func<int> OwnStateId = () => 0;
    /// <summary>The local player's height over its ground point (PCBase::FUN_141678710): 0 on the ground,
    /// <see cref="float.MaxValue"/> with no ground below.</summary>
    public Func<float> OwnGroundDistance = () => 0f;

    readonly AutoHideZones bushes;
    bool sightBandOn;
    uint hitVisibleTick;

    /// <summary>UpdateNpcVisibility's SetAlpha on another player (worldservice_1.cpp:7897-7937, <see cref="FieldSightBand.Alpha"/>):
    /// the body and its tails take min(buff alpha, fade) in the edge band and min(buff alpha, 1) on the way in, walked only when
    /// the value or the buff list's alpha changed. The state is kept for the next frame (FUN_141679090).</summary>
    void SightAlpha(Remote r, int state, bool had, bool special, float fade)
    {
        float buff = r.Buffs?.ComputeAlphaBlending() ?? 1f;
        if (FieldSightBand.Alpha(state, r.SightState, had, special, fade, buff, out float alpha) && (alpha != r.SightAlpha || buff != r.SightBuff))
        {
            r.SightAlpha = alpha; r.SightBuff = buff;   // the buff list's own SetAlpha on a change of it is put right again
            SetBodyAlpha(r, alpha);
        }
        r.SightState = state;
    }

    /// <summary>The body alpha as PC::vfunc_42 sets it: the visual and the tail loop (pc.cpp:4564-4568).</summary>
    void SetBodyAlpha(Remote r, float alpha)
    {
        NodeFade.Set(r.Visual, alpha, true);
        r.Body?.Tails?.Set.SetAlpha(alpha);
    }

    /// <summary>
    /// WorldService::FUN_141bd6810 (worldservice_1.cpp:7783, the world update at :9818) then UpdateZoneFading @0x141bd7390
    /// (:8064-8143) for the other players and the npcs.
    /// The sight band: from the own pc's viewer point (<see cref="FieldSightBand.Viewer"/>) every player and npc outside the
    /// band takes the hide reason 7 and every one inside loses it. The client leaves the reason set when the property goes
    /// away (it returns before the loop, :7786-7792); here every object is shown again then.
    /// The bushes: another player in a bush other than the own pc's (or in one while the own pc is in none) takes the hide
    /// reason 6, unless its mount disables it, it is in the state 0x10, or it was hit in the last AutoHideGroupHitVisibleTick
    /// (3000 ms by default, ClientConstants +0xe310). Npcs never take it.
    /// The band's edge fade (the alpha of the other players and the npcs) is ported; the name highlight (SetEntityHighlight)
    /// is dead in the client: it needs WorldService m_a98, which only FUN_141bd7350 sets, and that has no caller in the
    /// recovered source (m_a98 is cleared at :7790 and :10138).
    /// STILL-OPEN: the bush's AutoHideGroupAlpha fade on the own pc and on the others, the war fog, RemoveTracked of the faded pc's effects, the own pc's own band test, pets and the
    /// m_unk_c48 state the client reads before the state machine has one (FUN_14123bea0).
    /// </summary>
    void UpdateFieldHides(uint now)
    {
        var own = npcs.OwnPosition();
        if (SightBand?.Invoke() is { } band && own is { } me)
        {
            sightBandOn = true;
            float above = OwnGroundDistance();
            var ground = above == float.MaxValue ? System.Numerics.Vector3.Zero : me - new System.Numerics.Vector3(0, 0, above);
            var viewer = FieldSightBand.Viewer(me, ground, OwnStateId(), out bool close);
            float sight = FieldSightBand.Sight(band.Range, close);
            foreach (var r in users.Values)
            {
                if (r.Pc == null) continue;
                int state = FieldSightBand.State(viewer, r.Pc.Position, sight, band.B, band.C, band.D, out float fade);
                int objState = r.Pc.States.Cur;
                bool had = r.Pc.HasHideReason(FieldSightBand.HideReason);
                r.Pc.SetHideReason(FieldSightBand.HideReason, FieldSightBand.HidesObject(state, objState, false));
                SightAlpha(r, state, had, objState is FieldSightBand.StateDead or FieldSightBand.StateObserver, fade);
            }
            npcs.ApplySightBand(viewer, sight, band.B, band.C, band.D);
        }
        else if (sightBandOn)
        {
            sightBandOn = false;
            foreach (var r in users.Values)
            {
                if (r.Pc == null) continue;
                r.Pc.SetHideReason(FieldSightBand.HideReason, false);
                r.SightState = 0;
                if (r.SightAlpha != 1f) { r.SightAlpha = 1f; SetBodyAlpha(r, r.Buffs?.ComputeAlphaBlending() ?? 1f); }   // the edge fade ends with the band
            }
            npcs.ClearSightBand();
        }

        if (bushes == null || bushes.Count == 0 || own is not { } at) return;
        if (hitVisibleTick == 0)
            hitVisibleTick = (uint)Math.Max(1, World.FieldContents.Constants(packs)?.Int("AutoHideGroupHitVisibleTick", 3000) ?? 3000);
        int zone = bushes.ZoneAt(at);
        foreach (var r in users.Values)
        {
            if (r.Pc == null) continue;
            bool recent = r.HitTick != 0 && unchecked(r.HitTick + hitVisibleTick) > now;
            bool rideOff = r.Ridee?.Mount?.Data is { DisableHideOnBush: true };
            r.Pc.SetHideReason(AutoHideZones.HideReason,
                AutoHideZones.HidesOther(zone, bushes.ZoneAt(r.Pc.Position), rideOff, r.Pc.States.Cur, recent));
        }
    }
}
