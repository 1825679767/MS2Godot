using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Net.Packets;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/ride_item_gate.tscn) of the session's facts for MyPC::UseRideeItem (mypc.cpp:4627-4708):
/// - the kept ride-on action (PCBase m_spB00, SetRideOnAction pcbase.cpp:3303 / :3315) is set by the own ride on and goes with
///   the own pc (a new MyPC starts with it null, pcbase.cpp:790), so a ride that is not an item use refuses a mount item
///   (mypc.cpp:4629-4633);
/// - WorldService::FUN_141bcb210's house part (worldservice_1.cpp:5476-5484) reads the cube map's permission 5
///   (CubeMapInformationService::FUN_1410c3cd0(5)): set with value 0 it holds for the own pc, set off it does not.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class RideItemGateCheck : Node
{
    const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    public override void _Ready()
    {
        try { Run(); }
        catch (Exception e) { fails.Add("threw " + (e.InnerException ?? e)); }
        foreach (var f in fails) GD.Print("ride_item_gate FAIL: " + f);
        GD.Print(fails.Count == 0 ? "ride_item_gate OK" : $"ride_item_gate {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Run()
    {
        var live = new LiveSession();
        AddChild(live);
        var t = typeof(LiveSession);
        Check(live.OwnRideAction == null, "a new session keeps a ride-on action");
        var a = new RideOnAction(0, 5005, 77, false, 0, 0, 0, 0);
        // the own ride on before the field is built: SetRideOnAction on the unloaded path (pcbase.cpp:3302-3305)
        t.GetMethod("OwnRideOn", Any).Invoke(live, new object[] { a });
        Check(ReferenceEquals(live.OwnRideAction, a), $"the own ride on kept {live.OwnRideAction}, not its action");
        t.GetMethod("DropOwnPc", Any).Invoke(live, null);
        Check(live.OwnRideAction == null, "the own pc went and its ride-on action stayed");

        var house = t.GetMethod("HouseForbidsRidee", Any);
        Check(!(bool)house.Invoke(live, null), "no house permission set and the house forbids the ride");
        live.CubeMap.SetPermission(LiveSession.RideeHousePermission, true);
        live.CubeMap.SetPermissionValue(LiveSession.RideeHousePermission, 0);
        Check((bool)house.Invoke(live, null), "house permission 5 set (value 0, everyone) and the house does not forbid the ride");
        live.CubeMap.SetPermission(LiveSession.RideeHousePermission, false);
        Check(!(bool)house.Invoke(live, null), "house permission 5 set off and the house still forbids the ride");
        GD.Print("ride_item_gate: kept action and house permission 5 read");
    }
}
