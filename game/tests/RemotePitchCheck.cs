using System;
using System.Collections.Generic;
using Godot;
using Ms2.Net.Packets;
using Ms2.Ui.Skills;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/remote_pitch.tscn) that another PC's effect owner carries that PC's sound pitch
/// (PCBase::GetSoundPitch through NoticeMessage::GetObjectCode, noticemessageaccessors.cpp:47-53): a node registered with a buff list
/// of a held soundPitch effect gives <see cref="EffectOwners.Of"/> that pitch for the node, an unregistered node and a place give 0,
/// and a sound part's parent without a model (no skeleton, no dummies) is the actor itself
/// (<see cref="EffectAttach.SoundParent"/>, soundeventmgr.cpp:514-534). An effect dummy with nothing on it stops following
/// after two frames unless a sound holds it (<see cref="EffectDummyNode3D.Hold"/>), and a hold wakes a stopped one.
/// Quits with 0 when it holds, else 1.
/// </summary>
public partial class RemotePitchCheck : Node
{
    readonly List<string> fails = new();
    int frames;
    Node3D owner;
    EffectDummyNode3D held, loose;

    public override void _Ready()
    {
        try { Run(); }
        catch (Exception e) { fails.Add(e.ToString()); }
    }

    void Expect(string what, object got, object want)
    {
        bool ok = Equals(got, want);
        GD.Print($"remote pitch: {what} = {got} want {want} {(ok ? "ok" : "WRONG")}");
        if (!ok) fails.Add($"{what}: {got}, want {want}");
    }

    void Run()
    {
        var level = new AdditionalLevelData { SoundPitch = 3 };
        var buffs = new AdditionalBuffList((_, _) => level);
        Expect("held buff", buffs.Add(new BuffPacket(BuffPacket.Add, 5, 1, 5, 0, new BuffState(0, 1000, 1, 1, 1, 1), 0)), true);
        var body = new Node3D();
        var visual = new Node3D();
        var other = new Node3D();
        AddChild(body); AddChild(visual); AddChild(other);
        EffectOwners.Register(buffs, body, visual, gender: 1, jobCode: 30);
        var onBody = EffectOwners.Of(3, body);
        var onVisual = EffectOwners.Of(3, visual);
        var onOther = EffectOwners.Of(5, other);
        var atPlace = EffectOwners.Of(0, null);
        Expect("pitch on the PC's body", onBody.SoundPitch, 3);
        Expect("gender on the PC's body", onBody.Gender, 1);
        Expect("job on the PC's body", onBody.JobCode, 30);
        Expect("pitch on the PC's visual", onVisual.SoundPitch, 3);
        Expect("gender on the PC's visual", onVisual.Gender, 1);
        Expect("job on the PC's visual", onVisual.JobCode, 30);
        Expect("pitch on another node", onOther.SoundPitch, 0);
        Expect("non-PC gender on another node", onOther.Gender, 2);
        Expect("non-PC job on another node", onOther.JobCode, 2);
        Expect("pitch at a place", atPlace.SoundPitch, 0);
        Expect("non-PC gender at a place", atPlace.Gender, 2);
        Expect("non-PC job at a place", atPlace.JobCode, 2);
        Expect("sound parent without a model, named node", EffectAttach.SoundParent(body, "Bip01 R Hand") == body, true);
        Expect("sound parent, no name", EffectAttach.SoundParent(body, "") == body, true);
        Expect("sound parent, no actor", EffectAttach.SoundParent(null, "Scene Root") == null, true);
        body.Free(); visual.Free(); other.Free();
        owner = new Node3D();
        AddChild(owner);
        held = new EffectDummyNode3D(owner, owner, Transform3D.Identity, false, false);
        loose = new EffectDummyNode3D(owner, owner, Transform3D.Identity, false, false);
        owner.AddChild(held); owner.AddChild(loose);
    }

    public override void _Process(double delta)
    {
        if (held == null) { if (++frames >= 3) Finish(); return; }
        held.Hold();   // as FieldAudio.FollowVoices does for a playing sound that follows it
        if (++frames == 5)
        {
            Expect("a dummy a sound holds still follows", held.IsProcessing(), true);
            Expect("a dummy nothing holds stopped", loose.IsProcessing(), false);
            loose.Hold();
            Expect("a hold wakes a stopped dummy", loose.IsProcessing(), true);
        }
        if (frames < 6) return;
        owner.Free();
        Finish();
    }

    void Finish()
    {
        foreach (var f in fails) GD.PrintErr("remote pitch: FAIL " + f);
        GD.Print(fails.Count == 0 ? "remote pitch: ok" : "remote pitch: FAILED");
        SetProcess(false);
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
