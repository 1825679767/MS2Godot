using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2Godot.Movement;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/own_cast_leave.tscn, game data) of the own pc's casting states through LiveSession:
/// - A skill that starts leaves the summon (0x26), the recall (0x2c) and the reactor state (0x3d), as State::FUN_1417b9460
///   (state.cpp:984) and CStateManager::ChangeState do: a cast left this way must not finish later.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class OwnCastLeaveCheck : Node3D
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    RemoteLayer layer;
    LiveSession session;
    Player pc;
    readonly NxController.FaceGrids faceGrids = new();
    int frame;

    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var field = new FieldStub(packs);
        AddChild(field);
        layer = new RemoteLayer(field, builder, 1);
        var (visual, anim, md, bodyDir) = Ms2Godot.Look.PlayerLook.Build(builder, packs);
        pc = Player.Create(visual, anim, faceGrids);
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        AddChild(pc);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        session = new LiveSession();
        Set("player", pc);
        Set("remote", layer);
        Set("selfObject", 9);
        layer._Process(0);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (++frame != 10) return;
        SkillLeavesTheCasts();
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "own cast leave: ok" : $"own cast leave: {fails.Count} FAILED");
        session.Free();
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void SkillLeavesTheCasts()
    {
        session.SummonState.Start(1, false, null);
        Check(session.SummonState.IsCasting, "the summon did not start");
        session.CancelInteractForCast();
        Check(!session.SummonState.IsCasting, "a skill leaves the summon running");

        session.RecallCast.Start(1, 5000, "");
        Check(session.RecallCast.IsCasting, "the recall did not start");
        session.CancelInteractForCast();
        Check(!session.RecallCast.IsCasting, "a skill leaves the recall running");

        session.React.Begin(ReactState.KindCreate, new ReactorTable.Reactor { Id = 1 }, "reactor");
        Check(session.React.Active, "the reactor state did not start");
        session.CancelInteractForCast();
        Check(!session.React.Active, "a skill leaves the reactor state running");
    }

    void Set(string field, object value) => typeof(LiveSession).GetField(field, Private).SetValue(session, value);
}
