using System;
using System.Collections.Generic;
using Godot;
using Ms2.Net.Packets;
using Ms2.Net.Replay;

namespace Ms2Godot.Net;

/// <summary>
/// Another player's gear read ahead of its dress (<see cref="EquipApplier.Prepare"/>): the prep starts as the FieldAddUser
/// is read (<see cref="FieldTracker.UserAdded"/>), and <see cref="Drain"/> holds the queue at the add until the workers are
/// done, so the events keep their order and the frame goes on drawing meanwhile. A prep that takes longer than
/// <see cref="GearHoldMs"/>, or an add a packet catches up to (<see cref="CatchUp"/>), is taken at once (the rest is read on
/// the main thread as before).
/// </summary>
public sealed partial class RemoteLayer
{
    /// <summary>The longest the queue waits at an add for its gear prep. Past it the dress waits for the workers on the main
    /// thread (the frame stops), so it is long enough for a prep on a loaded machine (measured past half a second with every
    /// core busy); a prep usually ends in a few frames.</summary>
    public const double GearHoldMs = 1000;
    /// <summary>Off: every add dresses with the main thread's reads (the shape before, for checks).</summary>
    public static bool GearPrepOff;
    /// <summary>Adds taken at <see cref="GearHoldMs"/> with their workers still on them (for logs and checks).</summary>
    public static int GearHoldTimeouts;

    readonly Dictionary<UserAddedEvent, EquipApplier.GearPrep> gearPreps = new(ReferenceEqualityComparer.Instance);
    int mainThread;

    void HookGearPrep()
    {
        mainThread = System.Environment.CurrentManagedThreadId;
        Tracker.UserAdded = e => { if (System.Environment.CurrentManagedThreadId == mainThread) StartGearPrep(e); };
    }

    /// <summary>PC::CanUseItem of the added PC (pc.cpp:4683): the add record's PC bang grade (scenestategame.cpp:11151),
    /// premium time and wedding state (m_n1190 / m_n1220) and character id; the bind and the PCBang / VIP tags of
    /// FUN_1411e46b0 read it.</summary>
    Ms2.Ui.Hud.PcItemUse.WornRule RuleOf(FieldAddUser u, out Ms2.Ui.Hud.PcItemUse.Pc itemUse)
    {
        var pc = itemUse = new Ms2.Ui.Hud.PcItemUse.Pc { PcBangGrade = u.User.PcBangGrade, PremiumTime = u.PremiumTime, WeddingState = u.WeddingState,
            CharacterId = u.User.CharacterId, ServerTime = () => ServerNow() };
        return Ms2.Ui.Hud.PcItemUse.WornRule.Of(LiveSession.ItemDataOf, () => pc);
    }

    /// <summary>The items the add's dress wears (<see cref="Spawn"/>'s look).</summary>
    IEnumerable<EquipItem> WornOf(FieldAddUser u) => WornEquips.Look(u.Equips, u.Outfit2, OutfitShown(u.SkinTabStart, u.SkinTabEnd));

    void StartGearPrep(UserAddedEvent e)
    {
        if (GearPrepOff || e.User.User.CharacterId == selfCharacter || gearPreps.ContainsKey(e) || !IsInsideTree()) return;
        gearPreps[e] = equip.Prepare(WornOf(e.User), e.User.User.Gender, RuleOf(e.User, out _));
    }

    /// <summary>The queue's head add may run: its prep is done, or past <see cref="GearHoldMs"/>, or <paramref name="force"/>.</summary>
    bool GearReady(UserAddedEvent e, bool force)
    {
        if (GearPrepOff || e.User.User.CharacterId == selfCharacter) return true;
        if (!gearPreps.TryGetValue(e, out var p)) { StartGearPrep(e); if (!gearPreps.TryGetValue(e, out p)) return true; }
        if (equip.Advance(p, false) || force) return true;
        if (p.Ms < GearHoldMs) return false;
        GearHoldTimeouts++;
        return true;
    }

    /// <summary>The add's prep, taken for its dress (null without one).</summary>
    EquipApplier.GearPrep TakeGear(UserAddedEvent e)
    {
        if (!gearPreps.Remove(e, out var p)) return null;
        equip.Take(p);
        return p;
    }

    void DropGearPreps()
    {
        foreach (var p in gearPreps.Values) EquipApplier.Drop(p);
        gearPreps.Clear();
    }
}
