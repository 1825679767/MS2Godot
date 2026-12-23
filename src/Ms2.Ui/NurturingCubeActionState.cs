using System;
using System.Collections.Generic;
using System.Numerics;
using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Ui;

/// <summary>
/// NurturingCubeAction (action key 3, actionkeyobject.cpp:524, :2685-2755) and the ride part of CNurturingCubeObject::vfunc_8
/// (@0x14122bc30, functioncubeobject.cpp:1903-1921): polls the growing pets' nests, outlines each one the key can use, keeps the
/// nearest, and gets off the ride first when riding.
/// </summary>
public sealed class NurturingCubeActionState
{
    readonly List<FunctionCubes.Cube> lit = new();

    /// <summary>m_str18: the id of the nearest usable nest, null when none.</summary>
    public string CurrentId { get; private set; }
    /// <summary>m_n30 (FUN_14122c340): the nearest nest has its gift ready.</summary>
    public bool GiftReady { get; private set; }

    /// <summary>
    /// NurturingCubeAction::vfunc_1 (@0x14095e4d0, actionkeyobject.cpp:2690-2720): a nest is usable when it is closer than
    /// <paramref name="range"/>, <paramref name="canUse"/> passes (FUN_14122bda0, which shows the refusal's notice, so it is
    /// asked for every nest in range, before the layer) and it is on the player's layer (FUN_1408a1360). A nest whose usable
    /// state changed switches its outline (FUN_1412277d0). No allocation once the list has grown.
    /// </summary>
    public bool Poll(FunctionCubes cubes, Vector3 player, float range, bool ownHome, Func<FunctionCubes.Cube, bool> canUse,
        Action<int, bool> highlight)
    {
        CurrentId = null;
        GiftReady = false;
        var nests = cubes?.Nests;
        if (nests == null) return false;
        cubes.SwitchOffGone(lit, highlight);
        FunctionCubes.Cube nearest = null;
        float best = float.MaxValue;
        for (int i = 0; i < nests.Count; i++)
        {
            var c = nests[i];
            if (c.Kind != 0xd) continue;
            float dist = Vector3.Distance(player, c.Position);
            bool usable = dist < range && canUse(c);
            if (!FunctionCubes.SameCubeLayer(player, c.Position)) usable = false;
            if (c.Highlighted != usable)
            {
                c.Highlighted = usable;
                if (usable) lit.Add(c);
                else lit.Remove(c);
                highlight?.Invoke(c.CellKey, usable);
            }
            if (usable && dist < best) { best = dist; nearest = c; }
        }
        if (nearest == null) return false;
        CurrentId = nearest.Id;
        GiftReady = FunctionCubes.IsGiftReady(nearest, ownHome);
        return true;
    }

    /// <summary>NurturingCubeAction::vfunc_3 (@0x14095eac0, actionkeyobject.cpp:2747-2751) forgets the nest. The outlines go too:
    /// an action of a lower key ends the walk before this one's poll could switch them off (as
    /// <see cref="HomemadeCubeActionState.Clear"/>).</summary>
    public void Clear(Action<int, bool> highlight)
    {
        for (int i = 0; i < lit.Count; i++)
        {
            lit[i].Highlighted = false;
            highlight?.Invoke(lit[i].CellKey, false);
        }
        lit.Clear();
        CurrentId = null;
        GiftReady = false;
    }

    /// <summary>vfunc_8's ride branch (functioncubeobject.cpp:1910-1914): SendRequestRideMode1 with a RideOffActionNurturing of
    /// the nest's id, so a battle or object mount refuses with the s_action_cant_ride notice and sends nothing.</summary>
    public static RideOff.Outcome RequestRideOff(string cubeId, bool hasRideeData, int rideeType, bool enableRideOffUi, Action<IOutPacket> send)
    {
        var action = new RideOffNurturing(0, cubeId, 0);
        return RideOff.Request(true, hasRideeData, rideeType, enableRideOffUi, action.Type, allowsBattleMount: false,
            new RideOffSkillRequest(action), send);
    }
}
