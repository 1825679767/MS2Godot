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
    /// <summary>The local player (MyPC: both passes walk it too, m_0e8 holds it and UpdateZoneFading tests it first), null when none.</summary>
    public Func<Player> OwnPlayer = () => null;
    /// <summary>The local player's AdditionalCliList::ComputeAlphaBlending, 1 without one.</summary>
    public Func<float> OwnBuffAlpha = () => 1f;
    /// <summary>The local player's SetAlpha(alpha, false) (GameObject::vfunc_42 / PC::vfunc_42 not forced): its visual and tails.</summary>
    public Action<float> OwnSetAlpha;

    readonly AutoHideZones bushes;
    bool sightBandOn;
    uint hitVisibleTick;
    float groupAlpha;
    /// <summary>The local player the own state below belongs to; a new one (each field) starts from MyPC's constructed state.</summary>
    Player ownOn;
    /// <summary>The own pc's band memo (PCBase m_unk_c0c and the alpha pair, as <see cref="Remote.Sight"/>).</summary>
    readonly SightMemo ownSight = new();
    /// <summary>The own pc's IsFaded (PC m_b1204) and fade delay (m_n1200, MyPC::vfunc_113 calls PC::vfunc_113, pc.cpp:1943).</summary>
    bool ownFaded;
    uint ownHitTick;
    /// <summary>The war fog (WorldService m_a80), made on the first update with the property and dropped with it.</summary>
    WarFog warFog;
    WarFogRing.RayCast warFogRay;
    readonly RayQuery warFogRayQuery = RayQuery.CastRay(WarFogRing.RayMask);
    Player warFogSelf;
    /// <summary>The world's space state for this update's refit rays, read once by the first ray (null between updates).</summary>
    PhysicsDirectSpaceState3D warFogSpace;

    /// <summary>A damage record on the own pc (the target or a dot's target is the own object): its bush fade delay.</summary>
    void OwnHit(uint now)
    {
        ownHitTick = Math.Max(1u, now);
#if MS2_TESTHOOKS
        OwnHitCount++;
#endif
    }
#if MS2_TESTHOOKS
    /// <summary>For checks: the own pc's hit function calls so far (one vfunc_113 per record on the own object).</summary>
    internal int OwnHitCount;
#endif

    /// <summary>UpdateNpcVisibility's SetAlpha on another player (worldservice_1.cpp:7897-7937, <see cref="FieldSightBand.Alpha"/>):
    /// the body and its tails take min(buff alpha, fade) in the edge band and min(buff alpha, 1) on the way in, walked only when
    /// the value or the buff list's alpha changed. The state is kept for the next frame (FUN_141679090).</summary>
    void SightAlpha(Remote r, int state, bool had, bool special, float fade)
    {
        if (SightFade.Step(r.Buffs?.ComputeAlphaBlending() ?? 1f, r.Sight, state, had, special, fade, out float alpha)) SetBodyAlpha(r, alpha);
    }

    /// <summary>The body alpha as PC::vfunc_42 sets it: the visual and the tail loop (pc.cpp:4564-4568).</summary>
    void SetBodyAlpha(Remote r, float alpha)
    {
        NodeFade.SetCached(r.Visual, r.SightMeshes, alpha);
        PartsAlpha(r, alpha);
    }

    /// <summary>The rest of PC::vfunc_42 after the tree (pc.cpp:4564-4570): the tail loop and the random target's SetScale.</summary>
    static void PartsAlpha(Remote r, float alpha)
    {
        r.Body?.Tails?.Set.SetAlpha(alpha);
        LiveSession.Instance?.RandomTargetAlpha(r.ObjectId, alpha);
    }

    /// <summary>A bush write goes into the band memo too: the band's next edge-band write (every frame in the client) then
    /// lands over it, as UpdateNpcVisibility's SetAlpha runs before UpdateZoneFading each frame (worldservice_1.cpp:9818-9819).</summary>
    static void Remember(SightMemo m, float alpha, float buff) { m.Alpha = alpha; m.Buff = buff; }

    /// <summary>
    /// WorldService::FUN_141bd6810 (worldservice_1.cpp:7783, the world update at :9818) then UpdateZoneFading @0x141bd7390
    /// (:8064-8146) for the own pc, the other players and the npcs.
    /// The sight band: from the own pc's viewer point (<see cref="FieldSightBand.Viewer"/>) every player and npc outside the
    /// band takes the hide reason 7 and every one inside loses it. The own pc is one of them: m_0e8 holds MyPC
    /// (AddObject, :3149) and UpdateNpcVisibility skips only a ClonePC (FUN_1417dfaa0), so the own pc takes the hide reason
    /// 7 when it is dead or observing (:7884-7929) and the edge fade when its own height off the viewer point leaves the band.
    /// The client leaves the reason set when the property goes away (it returns before the loop, :7786-7792); here every
    /// object is shown again then.
    /// The bushes: another player in a bush other than the own pc's (or in one while the own pc is in none) takes the hide
    /// reason 6, unless its mount disables it, it is in the state 0x10, or it was hit in the last AutoHideGroupHitVisibleTick
    /// (3000 ms by default, ClientConstants +0xe310). Any pc in a bush, the own one included and whatever bush the own pc is
    /// in, fades to min(buff alpha, AutoHideGroupAlpha) (0.6, +0xe2b8) on the frame it goes in and back to its buff alpha
    /// on the frame it leaves (or is hit, or enters the state 0x10); the own pc unforced (SetAlpha(a, false), :8080/:8087),
    /// the others forced (:8122/:8131). Npcs never fade or hide in a bush.
    /// RemoveTracked (:8120/:8129) stops a tracked CAlphaAnimation of the faded pc; a pc only gets one from the local camera's
    /// near fade (FUN_141bd9e60, vfunc_40, :8639), which is instant here (RemoteLayer.LocalCamera.cs), so nothing is tracked
    /// to stop. Pets do not follow: m_118 holds only PCs (DynamicCast&lt;PC&gt;, :3152-3154) and CPet is a CNpc, and
    /// PC::vfunc_42 sets the PC's own node and tails only (pc.cpp:4546-4568).
    /// The band's edge fade (the alpha of the other players and the npcs) is ported; the name highlight (SetEntityHighlight)
    /// is dead in the client: it needs WorldService m_a98, which only FUN_141bd7350 sets, and that has no caller in the
    /// recovered source (m_a98 is cleared at :7790 and :10138).
    /// The war fog: <see cref="UpdateWarFog"/>.
    /// For an object whose entity is not loaded yet (FUN_14123bea0, GameObject m_unk_b4, set by vfunc_10, gameobject.cpp:247-250)
    /// the client reads the state queued for it instead (m_unk_c48, worldservice_1.cpp:7879): PCBase::vfunc_59 keeps a state
    /// change there until the load (pcbase.cpp:1098-1104) and FUN_1416795e0 enters it then (:3557-3567). Here an object has
    /// its states from its creation (a remote pc from its spawn, an npc from its add; ApplySightBand reads its death), so a change is entered
    /// at once and the current state read is the one the client would hold queued.
    /// </summary>
    void UpdateFieldHides(uint now)
    {
        var p = OwnPlayer?.Invoke();
        if (!ReferenceEquals(p, ownOn))
        {
            ownOn = p;
            ownFaded = false;
            ownHitTick = 0;
            ownSight.State = 0; ownSight.Alpha = 1f; ownSight.Buff = 1f;
        }
        var own = npcs.OwnPosition();
        var band = SightBand?.Invoke();
        if (band == null && warFog != null) DropWarFog();   // m_a80 = 0 without the property (worldservice_1.cpp:7787-7790)
        if (band != null && own is { } me)
        {
            sightBandOn = true;
            float above = OwnGroundDistance();
            var ground = above == float.MaxValue ? System.Numerics.Vector3.Zero : me - new System.Numerics.Vector3(0, 0, above);
            int ownState = OwnStateId();
            var viewer = FieldSightBand.Viewer(me, ground, ownState, out bool close);
            UpdateWarFog(band, viewer, close, now, p);
            float sight = FieldSightBand.Sight(band.Range, close);
            if (p != null)
            {
                int state = FieldSightBand.State(viewer, me, sight, band.B, band.C, band.D, out float fade);
                bool had = p.HasHideReason(FieldSightBand.HideReason);
                p.SetHideReason(FieldSightBand.HideReason, FieldSightBand.HidesObject(state, ownState, false));
                if (SightFade.Step(OwnBuffAlpha(), ownSight, state, had, ownState is FieldSightBand.StateDead or FieldSightBand.StateObserver, fade, out float a))
                    OwnSetAlpha?.Invoke(a);
            }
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
            if (p != null)
            {
                p.SetHideReason(FieldSightBand.HideReason, false);
                float buff = OwnBuffAlpha();
                if (SightFade.End(buff, ownSight, out float a))
                {
                    a = AutoHideZones.FadeAlpha(ownFaded, a, groupAlpha);   // a pc still in its bush keeps the bush cap
                    OwnSetAlpha?.Invoke(a);
                    if (ownFaded) Remember(ownSight, a, buff);
                }
            }
            foreach (var r in users.Values)
            {
                if (r.Pc == null) continue;
                r.Pc.SetHideReason(FieldSightBand.HideReason, false);
                float buff = r.Buffs?.ComputeAlphaBlending() ?? 1f;
                if (SightFade.End(buff, r.Sight, out float alpha))   // the edge fade ends with the band
                {
                    alpha = AutoHideZones.FadeAlpha(r.BushFaded, alpha, groupAlpha);
                    SetBodyAlpha(r, alpha);
                    if (r.BushFaded) Remember(r.Sight, alpha, buff);
                }
            }
            npcs.ClearSightBand();
        }

        if (bushes == null || bushes.Count == 0 || own is not { } at) return;
        if (hitVisibleTick == 0)
        {
            var constants = World.FieldContents.Constants(packs);
            hitVisibleTick = (uint)Math.Max(1, constants?.Int("AutoHideGroupHitVisibleTick", 3000) ?? 3000);
            groupAlpha = constants?.Float("AutoHideGroupAlpha", AutoHideZones.GroupAlphaDefault) ?? AutoHideZones.GroupAlphaDefault;
        }
        int zone = bushes.ZoneAt(at);
        if (p != null)
        {
            bool recent = ownHitTick != 0 && unchecked(ownHitTick + hitVisibleTick) > now;
            bool fades = AutoHideZones.Fades(zone, OwnStateId(), recent);
            if (fades != ownFaded)
            {
                ownFaded = fades;
                float buff = OwnBuffAlpha();
                float a = AutoHideZones.FadeAlpha(fades, buff, groupAlpha);
                OwnSetAlpha?.Invoke(a);
                Remember(ownSight, a, buff);
            }
        }
        int survival = SurvivalKind();
        var party = survival == Ms2.Ui.Skills.SurvivalFieldRules.Squad && LiveSession.Instance?.Party is { PartyId: not 0 } squad ? squad : null;
        foreach (var r in users.Values)
        {
            if (r.Pc == null) continue;
            bool recent = r.HitTick != 0 && unchecked(r.HitTick + hitVisibleTick) > now;
            bool rideOff = r.Ridee?.Mount?.Data is { DisableHideOnBush: true };
            int otherZone = bushes.ZoneAt(r.Pc.Position);
            int state = r.Pc.States.Cur;
            bool fades = AutoHideZones.Fades(otherZone, state, recent);
            if (fades != r.BushFaded)
            {
                r.BushFaded = fades;   // RemoveTracked first: nothing is tracked on a pc here (see above)
                float buff = r.Buffs?.ComputeAlphaBlending() ?? 1f;
                float a = AutoHideZones.FadeAlpha(fades, buff, groupAlpha);
                SetBodyAlpha(r, a);
                Remember(r.Sight, a, buff);
            }
            r.Pc.SetHideReason(AutoHideZones.HideReason, AutoHideZones.HidesOther(zone, otherZone, rideOff, state, recent,
                Ms2.Ui.Skills.SurvivalFieldRules.SquadMate(survival, party?.Find(r.CharacterId) != null)));
        }
    }

    /// <summary>
    /// FUN_141bd6810's war fog (worldservice_1.cpp:7814-7816): made once (new CWarFogEffect), then FUN_141b73530 with the
    /// property and the viewer point and SetVisible(closeEnough), every world update with the property and the own pc.
    /// </summary>
    void UpdateWarFog(Ms2.Net.Packets.FieldProperty.SightRange band, System.Numerics.Vector3 viewer, bool close, uint now, Player own)
    {
        if (warFog == null)
        {
            warFog = new WarFog();
            AddChild(warFog);
        }
        warFogRay ??= WarFogRayCast;
        warFogSelf = own;
        warFog.Update(band.Range, band.E, band.AlphaPercent, band.G, viewer, close, now, warFogRay);
        warFogSpace = null;
    }

    void DropWarFog()
    {
        if (IsInstanceValid(warFog)) warFog.QueueFree();
        warFog = null;
    }

    /// <summary>The refit's CPhysXHelper::CastRay (warfogeffect.cpp:96-103) in client space, the map's groups past the own body.</summary>
    bool WarFogRayCast(System.Numerics.Vector3 from, System.Numerics.Vector3 dir, float length, out System.Numerics.Vector3 hit)
    {
        hit = default;
        var to = from + dir * length;
        var a = new Vector3(from.X, from.Z, -from.Y);
        var b = new Vector3(to.X, to.Z, -to.Y);
        var self = warFogSelf != null && IsInstanceValid(warFogSelf) ? warFogSelf.GetRid() : default;
        warFogSpace ??= GetWorld3D().DirectSpaceState;
        if (warFogRayQuery.Nearest(warFogSpace, a, b, self, WarFogRing.RayMask) is not { } h) return false;
        hit = new System.Numerics.Vector3(h.Position.X, -h.Position.Z, h.Position.Y);
        return true;
    }
}
