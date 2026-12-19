using System.Collections.Generic;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/remote_entry_states.tscn, game data) for GitHub issue #218 (other players stuck in the
/// falling animation after loading into a town on a GMS2 server). Other players with real looks of both bodies are added
/// on the floor, just above it and in mid-air (a remote enters view in the fall clip until its first record lands it), on
/// a GMS2 connection, then get the non-movement record kinds the GMS2 recordings show for players who stand in a town
/// (plain movement, states 0x2 and 0x10, is left out): idle, emotion idle loops, interaction dances, emotions, sit, glide,
/// grab, couple emotion, and the instrument records of every recorded instrument and sub (state 0x2f with the instrument
/// id as the record's string, StatePlayInstrumentData::vfunc_1 @0x1407555f0, no item id in bit 0), first while
/// still falling and then as 1 s heartbeats. At the end each must stand on the floor, out of the fall state, and show no
/// fall or jump sequence; an instrument player shows the instrument's Music_ sequence (StatePlayInstrument::vfunc_4
/// @0x1407558f0 plays the row's ready animation). Before the fix the instrument remotes kept jump_fall_a: the GMS2 record's
/// instrument id was never read, so no row and no animation replaced the fall clip. Quits with 0 when all hold, else 1.
/// </summary>
public partial class RemoteEntryStatesCheck : Node3D
{
    RemoteLayer layer;
    int frame, addedAt = -1, settledAt = -1;
    PackSet packs;
    int nextBeat;
    // physics frames (60 a second), not wall time: 192 bodies load slowly, and the records and sequences run on frames
    const int Beats = 10, BeatEvery = 60, SettleFrames = 180;

    // state, sub, flag1 (skill or emotion id), animation string: the non-movement record kinds the GMS2 recordings carry for
    // remotes; the instrument rows cover every recorded instrument (3 is the one row with an equip item) and sub (125, 127-129)
    static readonly (byte St, byte Sub, int F1, string Anim)[] Kinds =
    {
        (1, 1, 0, null), (4, 134, 0, null), (5, 0, 0, null), (6, 33, 0, null), (0xb, 0, 90200011, null), (0xc, 0, 0, null),
        (0xd, 0, 0, null), (0xf, 111, 90200047, null), (0xf, 112, 90200041, null), (0x12, 64, 0, null), (0x16, 73, 0, null),
        (0x18, 0, 0, null), (0x19, 138, 10000934, "Emotion_Dance_F"), (0x19, 138, 10000958, "Object_React_A"),
        (0x1e, 100, 80010001, null), (0x2b, 0, 0, null), (0x3a, 150, 90220015, null),
        (0x2f, 125, 0, "67"), (0x2f, 127, 0, "24"), (0x2f, 128, 0, "35"), (0x2f, 129, 0, "3"), (0x2f, 129, 0, "33"),
        (0x2f, 125, 0, "33"), (0x2f, 129, 0, "67"),
    };
    static readonly float[] Heights = { 0f, 1f, 60f, 300f };
    readonly List<(int Id, int Kind, float H)> all = new();

    public override void _Ready()
    {
        packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var field = new FieldStub(packs);
        AddChild(field);
        var floor = new StaticBody3D { CollisionLayer = 1u << 0, Position = new Vector3(0, -50, 0) };
        floor.SetMeta(FieldBuilder.GroupMeta, 0);
        var fs = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(20000, 100, 20000) } };
        FieldBuilder.TagGround(fs, "stone");
        floor.AddChild(fs);
        AddChild(floor);
        layer = new RemoteLayer(field, builder, 1) { ItemExists = _ => true };
        layer.Tracker.Profile = ProtocolProfile.Gms2;
    }

    static System.Numerics.Vector3 At(int id) => new((id % 20) * 200f, (id / 20) * 300f, 0);

    void Add(int id, int g, float h)
    {
        var u = new FieldAddUser { ObjectId = id, User = new UserBlock { Name = "r" + id, CharacterId = 100 + id, Gender = (byte)g, Job = 10 } };
        u.Stats[0].Health = 100; u.Stats[2].Health = 100;
        var (items, _) = Look.StarterLook.Build(packs, g, 10, new Dictionary<string, int>(), 0);
        for (int i = 0; i < items.Count; i++) items[i].Uid = id * 100 + i + 1;
        u.Equips.AddRange(items);
        var p = At(id);
        u.Position = new System.Numerics.Vector3(p.X, p.Y, h);
        layer.Tracker.Events.Enqueue(new UserAddedEvent(0, u, false));
    }

    // a GMS2 record as the tracker reads it off the wire (StateSync.ReadGms2), so SyncRecord.From sees the GMS2 meaning
    void Beat(int id, int kind)
    {
        var k = Kinds[kind];
        var p = At(id);
        var s = new StateSync { State = k.St, SubState = k.Sub, Position = new Vector3S((short)p.X, (short)p.Y, 1), Gms2Wire = true };
        if (k.F1 != 0) { s.Flags |= StateSync.Flag.Flag1; s.Flag1Value = k.F1; s.Flag3Value = 1; }
        if (k.Anim != null) { s.Flags |= StateSync.Flag.Animation; s.AnimationName = k.Anim; }
        if (k.St == 0x2b) s.Flags |= StateSync.Flag.Flag5;
        if (k.St == 0x3a) s.Flags |= StateSync.Flag.Flag6;
        layer.Tracker.Events.Enqueue(new UserMovedEvent(0, id, false, new System.Numerics.Vector3(p.X, p.Y, 1), 0, s));
    }

    public override void _PhysicsProcess(double delta)
    {
        if (layer == null) return;
        frame++;
        if (frame == 2)
        {
            addedAt = frame;
            int id = 1;
            for (int k = 0; k < Kinds.Length; k++)
                foreach (float h in Heights)
                    foreach (int g in new[] { 0, 1 })
                    {
                        all.Add((id, k, h));
                        Add(id, g, h);
                        id++;
                    }
        }
        if (addedAt < 0 || frame < addedAt + 15) return;
        // the first records while the bodies still fall, then heartbeats; the end once every body is built and the last
        // record had time to play out
        if (nextBeat < Beats && frame >= addedAt + 15 + nextBeat * BeatEvery)
        {
            nextBeat++;
            foreach (var (id, k, _) in all) Beat(id, k);
        }
        if (nextBeat < Beats) return;
        if (settledAt < 0)
        {
            if (frame < addedAt + 3600) foreach (var (id, _, _) in all) if (layer.PcOf(id)?.Anim == null) return;
            settledAt = frame;
        }
        if (frame < settledAt + SettleFrames) return;
        int bad = 0;
        foreach (var (id, k, h) in all)
        {
            var pc = layer.PcOf(id);
            var kind = Kinds[k];
            if (pc == null) { GD.PrintErr($"FAIL r{id}: missing"); bad++; continue; }
            var s = pc.Baked;
            if (pc.Anim == null && s is not { Baked: true }) { GD.PrintErr($"FAIL r{id} (0x{kind.St:x}/{kind.Sub}/{kind.F1}/{kind.Anim}) h{h}: no anim"); bad++; continue; }
            string shown = s is { Baked: true } ? s.Key : pc.Anim?.AssignedAnimation;
            string lo = (shown ?? "").ToLowerInvariant();
            // a glider stays in the air while its records say it glides
            bool grounded = kind.St == RemotePcStates.StateGlide || pc.Body.GlobalPosition.Y < 5;
            bool ok = grounded && !string.IsNullOrEmpty(lo) && !lo.Contains("fall") && !lo.Contains("jump")
                && pc.States.Cur != RemotePcStates.StateFall;
            if (kind.St == RemotePcStates.StatePlayInstrument) ok &= pc.States.Cur == kind.St && lo.StartsWith("music_");
            if (!ok)
            {
                bad++;
                GD.PrintErr($"FAIL r{id} (0x{kind.St:x}/{kind.Sub}/{kind.F1}/{kind.Anim}) h{h}: st 0x{pc.States.Cur:x} y {pc.Body.GlobalPosition.Y:0.#} shown {shown}");
            }
        }
        GD.Print(bad == 0 ? $"PASS remote entry states: {all.Count} remotes landed and out of the fall clip"
            : $"FAIL remote entry states: {bad} of {all.Count}");
        layer = null;
        GetTree().Quit(bad == 0 ? 0 : 1);
    }
}
