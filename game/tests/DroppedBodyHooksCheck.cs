using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/dropped_body_hooks.tscn): the hooks LiveSession.BindPlayer put on a body are safe after the
/// session dropped that body (DropOwnPc of a field change, OnConnectionLost). The old field's body stays in the tree for some
/// frames after the drop and can still change state, end an emotion or leave a seat; the session's player is null then, or the
/// next field's body. A dropped body's hooks do not throw and keep no effect, with the next body bound or not, and the bound
/// body's still do. Quits with 0 when clean, else 1. The state change line needs MS2_LIVE_CHECK_LOG=1.
/// </summary>
public partial class DroppedBodyHooksCheck : Node3D
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    readonly List<string> fails = new();
    LiveSession session;

    public override void _Ready()
    {
        try { Run(); }
        catch (Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        if (LiveSession.Instance == session) typeof(LiveSession).GetProperty(nameof(LiveSession.Instance)).SetValue(null, null);
        GD.Print($"dropped body hooks: {fails.Count} failures");
        foreach (var f in fails) GD.PrintErr("dropped body hooks: FAIL " + f);
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Run()
    {
        if (!LiveSession.LiveCheck) fails.Add("setup: run it with MS2_LIVE_CHECK_LOG=1");
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        session = new LiveSession { Name = "LiveSession", ProcessMode = ProcessModeEnum.Disabled };
        AddChild(session);
        typeof(LiveSession).GetProperty(nameof(LiveSession.Instance)).SetValue(null, session);
        var field = new FieldStub(packs);
        AddChild(field);
        // the layer adds itself to the field and finds its effect service beside it there
        var layer = new RemoteLayer(field, builder, 1) { ProcessMode = ProcessModeEnum.Disabled };
        field.AddChild(new RegionSkills(packs, builder) { Name = "RegionSkills", ProcessMode = ProcessModeEnum.Disabled });
        typeof(LiveSession).GetField("remote", Any).SetValue(session, layer);
        var bind = typeof(LiveSession).GetMethod("BindPlayer", Any);
        var drop = typeof(LiveSession).GetMethod("DropOwnPc", Any);

        const string fx = "ch/common/eff_trophy_start.xml";
        var first = Body("First");
        bind.Invoke(session, new object[] { first });
        int bound = first.StartFurnitureEffect(fx);
        if (bound == 0) fails.Add($"bound body: {fx} was not kept");

        drop.Invoke(session, new object[] { false });
        Hooks(first, fx, "dropped, no next body");
        var second = Body("Second");
        bind.Invoke(session, new object[] { second });
        Hooks(first, fx, "dropped, the next body bound");
        if (second.StartFurnitureEffect(fx) == 0) fails.Add($"next body: {fx} was not kept");
    }

    Player Body(string name)
    {
        var visual = new Node3D { Name = "Visual" };
        var p = new Player { Name = name, Visual = visual };
        p.AddChild(visual);
        AddChild(p);
        p.SetProcess(false);
        p.SetPhysicsProcess(false);
        return p;
    }

    void Hooks(Player p, string fx, string when)
    {
        void Try(string what, Action a)
        {
            try { a(); }
            catch (Exception e) { fails.Add($"{when}: {what}: {(e.InnerException ?? e).GetType().Name}"); }
        }
        // a state the server put the current character into is not left for a state of the old body
        var state = typeof(Ms2.Net.Packets.MyCharacter).GetProperty(nameof(Ms2.Net.Packets.MyCharacter.State));
        state.SetValue(session.Me, 0x21);
        Try("state change", () => RaiseState(p));
        if (session.Me.State != 0x21) fails.Add($"{when}: the old body's state change left the character's server state");
        state.SetValue(session.Me, 0);
        Try("state effect", () => { if (p.StateEffects.Spawn(fx) != 0) fails.Add($"{when}: a state effect was kept"); });
        Try("seat effect", () => { if (p.StartFurnitureEffect(fx) != 0) fails.Add($"{when}: a seat effect was kept"); });
        Try("seat end effect", () => p.InsertFurnitureEffect(fx));
    }

    static void RaiseState(Player p) =>
        ((Action<int>)typeof(Player).GetField("MoveStateEntered", Any).GetValue(p))?.Invoke(1);
}
