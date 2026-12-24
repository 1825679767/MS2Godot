using System;
using System.Collections.Generic;
using System.Numerics;
using Ms2.Formats.World;

namespace Ms2.Ui;

/// <summary>
/// The field's sight band (the field property 6, FieldPropertySightRange: range m_f18, up m_f1c, down m_f20, edge m_f24,
/// fieldproperty.cpp:150-199). Each world update WorldService::FUN_141bd6810 (worldservice_1.cpp:7783) takes the viewer
/// point from the own pc and runs WorldService::UpdateNpcVisibility @0x141bd6c40 (:7839-7945) on every object, which sets or
/// clears the hide reason 7 on each PCBase (players and npcs). Allocation free: it runs per object per frame.
/// </summary>
public static class FieldSightBand
{
    /// <summary>The PCBase hide reason the band sets (AddHideReason(7), worldservice_1.cpp:7894).</summary>
    public const int HideReason = 7;
    /// <summary>The sight used while the own pc is 1500 or more above its ground point (worldservice_1.cpp:7823).</summary>
    public const float FarSight = 38400f;
    /// <summary>The dead state (0xc) and the observer state (0x3f) of UpdateNpcVisibility's special test (:7884).</summary>
    public const int StateDead = 0xc, StateObserver = 0x3f;

    /// <summary>UpdateNpcVisibility's three results: 0 hidden, 1 shown, 2 shown in the edge band.</summary>
    public const int Hidden = 0, Shown = 1, Fading = 2;

    /// <summary>
    /// FUN_141bd6810's viewer point: the own pc's position <paramref name="own"/>; in the states 0x1b / 0x1c 75 higher; in
    /// the states 5, 6 and 7 the ground point <paramref name="ground"/> (PCBase::FUN_141678710, the shadow's ground point)
    /// when the pc is less than 225 above it. <paramref name="closeEnough"/> is own.z - ground.z &lt; 1500 (the war fog, <see cref="WarFogRing"/>, is
    /// drawn then, and the property's range is the sight).
    /// </summary>
    public static Vector3 Viewer(Vector3 own, Vector3 ground, int ownState, out bool closeEnough)
    {
        float above = own.Z - ground.Z;
        closeEnough = above < 1500f;
        switch (ownState)
        {
            case 0x1b:
            case 0x1c:
                return new Vector3(own.X, own.Y, own.Z + 75f);
            case 5:
            case 6:
            case 7:
                if (above < 225f) return ground;
                break;
        }
        return own;
    }

    /// <summary>The sight radius: the property's range, or <see cref="FarSight"/> when the own pc is not close enough to its ground.</summary>
    public static float Sight(float range, bool closeEnough) => closeEnough ? range : FarSight;

    /// <summary>
    /// UpdateNpcVisibility's band test (:7849-7872) of the object at <paramref name="obj"/> seen from <paramref name="viewer"/>:
    /// farther than <paramref name="sight"/> on the ground plane, higher than <paramref name="up"/> or lower than
    /// <paramref name="down"/> is <see cref="Hidden"/>, or <see cref="Fading"/> with <paramref name="fade"/> 1 - past/edge when
    /// it is less than <paramref name="edge"/> past the limit (FUN_141bd71e0 @0x141bd71e0); inside all three is <see cref="Shown"/>.
    /// </summary>
    public static int State(Vector3 viewer, Vector3 obj, float sight, float up, float down, float edge, out float fade)
    {
        fade = 1f;
        var d = obj - viewer;
        float horiz = MathF.Sqrt(d.X * d.X + d.Y * d.Y);
        float past;
        if (horiz > sight) past = horiz - sight;
        else if (d.Z > up) past = d.Z - up;
        else if (d.Z < -down) past = -down - d.Z;
        else return Shown;
        if (past >= edge) return Hidden;
        fade = 1f - past / edge;
        return Fading;
    }

    /// <summary>
    /// Whether UpdateNpcVisibility leaves the hide reason 7 set (:7889-7940): always for <see cref="Hidden"/>; in the band, set
    /// for a dead or observer (<paramref name="objState"/> 0xc / 0x3f) player and cleared for an npc in those states
    /// (DynamicCast&lt;CNpc&gt;) and for anything else.
    /// </summary>
    public static bool HidesObject(int state, int objState, bool isNpc) =>
        state == Hidden || (objState is StateDead or StateObserver && !isNpc);

    /// <summary>
    /// UpdateNpcVisibility's alpha step (:7897-7937) for an object the band shows. <paramref name="state"/> is this frame's
    /// <see cref="State"/> result, <paramref name="lastState"/> the one the object kept from the frame before
    /// (PCBase m_unk_c0c, FUN_141679090 stores it every frame, 0 at the start), <paramref name="hadReason"/> whether the hide
    /// reason 7 was set before this frame and <paramref name="special"/> a dead or observer object (<see cref="StateDead"/>,
    /// <see cref="StateObserver"/>), which the client leaves alone. In the edge band (<see cref="Fading"/>) the body alpha is
    /// min(<paramref name="buffAlpha"/>, <paramref name="fade"/>) on every frame; inside the band (<see cref="Shown"/>) it is
    /// min(buffAlpha, 1) once, on the frame the object comes in (the reason was set, or the last state was not Shown).
    /// True when SetAlpha is called, with the value in <paramref name="alpha"/>.
    /// </summary>
    public static bool Alpha(int state, int lastState, bool hadReason, bool special, float fade, float buffAlpha, out float alpha)
    {
        alpha = 1f;
        if (special || state == Hidden) return false;
        if (state == Fading) { alpha = MathF.Min(buffAlpha, fade); return true; }
        if (!hadReason && lastState == Shown) return false;
        alpha = MathF.Min(buffAlpha, 1f);
        return true;
    }
}

/// <summary>
/// The field's bush volumes (WorldService m_1f8): each MS2MapProperties entity (model 0x2ea80520) with a non-zero
/// AutoHideGroupID (0xbf7d3061) puts its group in the cell of its Position (FUN_1408a13d0, worldservice_1.cpp:10310-10320).
/// WorldService::UpdateZoneFading @0x141bd7390 (:8064-8143) looks a pc's cell up with FUN_1408a14c0 and sets the hide reason 6
/// on another pc whose group differs from the own pc's.
/// </summary>
public sealed class AutoHideZones
{
    /// <summary>The PCBase hide reason of a pc in another bush (AddHideReason(6), :8139).</summary>
    public const int HideReason = 6;
    /// <summary>The pc state that never fades (GetCurStateId() == 0x10, :8081 and :8123).</summary>
    public const int StateNoFade = 0x10;

    readonly Dictionary<int, int> cells = new();

    public int Count => cells.Count;
    public void Clear() => cells.Clear();

    /// <summary>MakeCellKey @0x1408a0370 (ugcmapdata_1.cpp:113): x, y and z each in a byte.</summary>
    public static int CellKey(int x, int y, int z) => (x & 0xff) + ((y & 0xff) << 8) + ((z & 0xff) << 16);

    /// <summary>FUN_1408a13d0 (ugcmapdata_1.cpp:272): a placed entity's cell, each axis cut toward zero over 150.</summary>
    public static int EntityCell(Vector3 p) => CellKey((int)(p.X / 150f), (int)(p.Y / 150f), (int)(p.Z / 150f));

    /// <summary>FUN_1408a14c0 (ugcmapdata_1.cpp:282) then FUN_1408a03c0: a pc's cell, x and y rounded to the nearest 150 away
    /// from zero, z cut and one lower below zero.</summary>
    public static int PcCell(Vector3 p)
    {
        int x = (int)((MathF.Abs(p.X) + 75f) / 150f);
        int y = (int)((MathF.Abs(p.Y) + 75f) / 150f);
        int z = (int)(p.Z / 150f);
        if (p.X < 0f) x = -x;
        if (p.Y < 0f) y = -y;
        if (p.Z < 0f) z--;
        return CellKey(x, y, z);
    }

    /// <summary>One entity's group at its position; a later one in the same cell takes it (the map's operator[] store).
    /// Group 0 is no bush and is skipped.</summary>
    public void Add(Vector3 entityPos, int group)
    {
        if (group != 0) cells[EntityCell(entityPos)] = group;
    }

    /// <summary>The field load's fill (worldservice_1.cpp:10310-10320): every entity with the MS2MapProperties model and a
    /// non-zero AutoHideGroupID, at its Position. Clears the cells first.</summary>
    public void Fill(IReadOnlyList<FieldEntity> entities)
    {
        cells.Clear();
        foreach (var e in entities)
        {
            if (!e.HasMixin("MS2MapProperties")) continue;
            int group = (int)e.Number("AutoHideGroupID");
            if (group == 0) continue;
            var p = e.Position;
            Add(new Vector3((float)p.X, (float)p.Y, (float)p.Z), group);
        }
    }

    /// <summary>The group a cell (<see cref="CellKey"/>) holds, 0 for none.</summary>
    public int ZoneAtCell(int cell) => cells.TryGetValue(cell, out var g) ? g : 0;

    /// <summary>The bush group at a pc's position, 0 outside every bush.</summary>
    public int ZoneAt(Vector3 pcPos) => cells.TryGetValue(PcCell(pcPos), out var g) ? g : 0;

    /// <summary>
    /// UpdateZoneFading's rule for another pc (:8100-8141): it is hidden when the own pc is outside every bush and it is in
    /// one, or both are in different bushes, unless its mount's basic disableHideOnBush is set, it is in the state 0x10, or
    /// it was hit within AutoHideGroupHitVisibleTick (<paramref name="recentlyHit"/>, its fade delay m_n1200). The global client
    /// keeps the own squad in view too (<paramref name="squadMate"/>, @gms 0x140ee66e0); its fade stays.
    /// </summary>
    public static bool HidesOther(int ownZone, int otherZone, bool rideDisablesHide, int otherState, bool recentlyHit, bool squadMate = false)
    {
        if (otherZone == 0 || rideDisablesHide || squadMate || otherState == StateNoFade || recentlyHit) return false;
        return ownZone != otherZone;
    }

    /// <summary>The ClientConstants AutoHideGroupAlpha default (+0xe2b8): a faded pc's alpha cap.</summary>
    public const float GroupAlphaDefault = 0.6f;

    /// <summary>
    /// UpdateZoneFading's fade test of one pc (worldservice_1.cpp:8077-8090 for the own pc, :8118-8134 for another): a pc in
    /// a bush (its own <paramref name="zone"/>, whatever bush the viewer is in) is faded unless it is in the state 0x10 or was
    /// hit within AutoHideGroupHitVisibleTick. The client writes the alpha only when this differs from the pc's IsFaded flag
    /// (<see cref="FadeAlpha"/>), then flips the flag.
    /// </summary>
    public static bool Fades(int zone, int state, bool recentlyHit) => zone != 0 && state != StateNoFade && !recentlyHit;

    /// <summary>The alpha UpdateZoneFading writes on a flip: min(buff alpha, AutoHideGroupAlpha) into the fade, the buff
    /// alpha (AdditionalCliList::ComputeAlphaBlending) out of it.</summary>
    public static float FadeAlpha(bool faded, float buffAlpha, float groupAlpha) => faded ? MathF.Min(buffAlpha, groupAlpha) : buffAlpha;
}
