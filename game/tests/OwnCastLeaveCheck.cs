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
/// - An instant interaction and an instant reactor flush the own movement records before their request
///   (MyPC::FUN_14152e0c0, mypc.cpp:3641; actionkeyobject.cpp:1597, 2932), so the server checks the place the pc is at.
/// - The enchant dialog's result keeps its effect on the talking pc until the next phase or the talk's end
///   (StateTalk::vfunc_9 and vfunc_5, statetalk.cpp:142-197).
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
        field.AddChild(new RegionSkills(packs, builder) { Name = "RegionSkills" });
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
        InstantUseFlushesTheMovement();
        TheEnchantResultShowsOnTheTalkingPc();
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

    void InstantUseFlushesTheMovement()
    {
        int sent = 0;
        pc.Live = true;
        pc.StateSyncOut += list => sent += list.Count;

        Record();
        var host = (IInteractHost)System.Activator.CreateInstance(typeof(LiveSession).GetNestedType("InteractHost", BindingFlags.NonPublic),
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new object[] { session, 0 }, null);
        Check(sent == 0, "the record went out by itself");
        host.FlushPlayerState();
        Check(sent == 1, $"an instant interaction sent {sent} movement records first, not 1");

        Record();
        sent = 0;
        var reactors = new FieldReactors(new ReactorTable(
            System.Xml.Linq.XDocument.Parse("<ms2><reactorState id='1'/></ms2>"),
            System.Xml.Linq.XDocument.Parse("<ms2><reactor id='40' reactorStateList='1' reactDistance='150' reactTimeMSec='0'/></ms2>")));
        reactors.Add(new Ms2.Net.Packets.ReactorAdd(7, "reactor", 40, default, default, new Ms2.Net.Packets.ReactorState(0, 0, new long[0], 0)), out _);
        Set("reactors", reactors);
        Set("polledReactor", 7);
        session.UseReactor();
        Check(sent == 1, $"an instant reactor sent {sent} movement records first, not 1");
    }

    void TheEnchantResultShowsOnTheTalkingPc()
    {
        var u = new Ms2.Net.Packets.FieldAddUser { ObjectId = 9, User = new Ms2.Net.Packets.UserBlock { Name = "a" } };
        u.Stats[0].Health = 500; u.Stats[2].Health = 500;
        session.Me.Apply(u);
        void Tick() => typeof(LiveSession).GetMethod("TickOwnStateExit", Private).Invoke(session, new object[] { 0.016 });
        session.SelectOwnTalkBranch(1);
        Tick();
        Check(session.OwnTalkEffectId == 0, "a result effect outside the talk");
        session.Me.ApplyUserState(9, 0x16);
        Tick();
        Check(session.OwnTalkEffectId == 0 && session.OwnTalkPhase == OwnStateExit.TalkPhaseNone, $"the talk starts in phase 0x{session.OwnTalkPhase:x}, effect {session.OwnTalkEffectId}");
        int last = 0;
        foreach (var (result, phase) in new[] { (1, 0x4a), (2, 0x4b) })
        {
            session.SelectOwnTalkBranch(result);
            Tick();
            int fx = session.OwnTalkEffectId;
            Check(session.OwnTalkPhase == phase && fx != 0 && fx != last && session.IsKeptEffect(fx), $"result {result}: phase 0x{session.OwnTalkPhase:x}, effect {fx} {session.LastOwnTalkEffect}");
            Check(last == 0 || !session.IsKeptEffect(last), "the last result's effect stays");
            Tick();
            Check(session.OwnTalkEffectId == fx, "the effect starts again");
            last = fx;
        }
        session.Me.ApplyUserState(9, 1);
        Tick();
        Check(session.OwnTalkEffectId == 0 && !session.IsKeptEffect(last), "the effect outlives the talk");
    }

    /// <summary>One movement record made and not sent yet.</summary>
    void Record() => typeof(Player).GetMethod("StateSync", Private).Invoke(pc, new object[] { 0.001f, true });

    void Set(string field, object value) => typeof(LiveSession).GetField(field, Private).SetValue(session, value);
}
