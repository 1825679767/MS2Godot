using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Net.Packets;
using Ms2.Ui.Skills;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/holder_of_own.tscn) that RemoteLayer.HolderOf resolves the local player as another
/// player's holder (PC::FUN_141660120, pc.cpp:2967-2988; AdditionalCliList::FUN_1409713b0, additionalcli_2.cpp:788-797):
/// when another player holds onto the local player's mount, HolderOf(SelfObjectId, 2) reports IsPc=true, Rides from
/// Me.RidesRidee, and EventBuff from OwnBuffList.HasEnabledWithEventBuffType(2). Quits with 0 when all hold, else 1.
/// </summary>
public partial class HolderOfOwnCheck : Node
{
    readonly List<string> fails = new();

    public override void _Ready()
    {
        try { Run(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        foreach (var f in fails) GD.PrintErr("holder own: FAIL " + f);
        GD.Print(fails.Count == 0 ? "holder own: ok" : "holder own: FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Expect(string what, object got, object want)
    {
        bool ok = Equals(got, want);
        GD.Print($"holder own: {what} = {got} want {want} {(ok ? "ok" : "WRONG")}");
        if (!ok) fails.Add($"{what}: {got}, want {want}");
    }

    void Run()
    {
        // Minimal RemoteLayer instance (HolderOf reads users, HeldAdd, and LiveSession.Instance).
        var remote = (RemoteLayer)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(RemoteLayer));
        typeof(RemoteLayer).GetField("users", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(remote, Activator.CreateInstance(typeof(RemoteLayer).GetField("users", BindingFlags.NonPublic | BindingFlags.Instance)!.FieldType));
        var heldField = typeof(RemoteLayer).GetField("heldUsers", BindingFlags.NonPublic | BindingFlags.Instance);
        if (heldField != null)
            heldField.SetValue(remote, Activator.CreateInstance(heldField.FieldType));

        var ls = new LiveSession();
        var instance = typeof(LiveSession).GetProperty(nameof(LiveSession.Instance))!;
        var wasInstance = instance.GetValue(null);
        try
        {
            instance.SetValue(null, ls);
            typeof(LiveSession).GetField("selfObject", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(ls, 42);
            bool riding = false;
            ls.Me.RidesRidee = () => riding;

            var level = new AdditionalLevelData { EventBuffType = 2 };
            var buffs = new AdditionalBuffList((_, _) => level);
            ls.OwnBuffList = buffs;

            Expect("unmatched id", remote.HolderOf(99, 2), (false, false, false));
            Expect("own id, not riding, no buff", remote.HolderOf(42, 2), (true, false, false));

            riding = true;
            Expect("own id, riding, no buff", remote.HolderOf(42, 2), (true, true, false));

            buffs.Add(new BuffPacket(BuffPacket.Add, 42, 1, 700, 0, new BuffState(0, 1000, 1, 1, 1, 1), 0));
            Expect("own id, riding, event buff 2", remote.HolderOf(42, 2), (true, true, true));
            Expect("own id, riding, wrong event buff type", remote.HolderOf(42, 3), (true, true, false));

            // Clear on buff removal / dismount (reset path)
            buffs.ClearAll();
            riding = false;
            Expect("own id after clear & dismount", remote.HolderOf(42, 2), (true, false, false));
        }
        finally
        {
            instance.SetValue(null, wasInstance);
            ls.Free();
        }
    }
}
