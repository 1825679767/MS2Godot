using System.Collections;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/ridee_effect_keys.tscn, game data) of another player's mount playing the effect keys of its
/// own sequences through the real remote layer: the Ridee's text keys reach PCBase::TextKeyEvent (its CallbackObject slot,
/// vftable 0x142f5bb20 slot 4 = 0x14166bf40), whose effect_ branch (pcbase.cpp:1009-1018) inserts the effect at the ridee.
/// Riding row 21000021's Run_A carries an effect_ step key (NPC/Skill/Ovis/Eff_Ovis_Step_Grass.xml): the ridee playing
/// Run_A hands it to its insert, and the layer wired that insert. Quits with 0 when all hold, else 1.
/// </summary>
public partial class RideeEffectKeysCheck : Node3D
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    const int RideId = 21000021;
    const string Sequence = "Run_A", Expected = "NPC/Skill/Ovis/Eff_Ovis_Step_Grass.xml";
    readonly System.Collections.Generic.List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var field = new FieldStub(packs);
        AddChild(field);
        var layer = new RemoteLayer(field, builder, 1);
        var u = new FieldAddUser { ObjectId = 5, User = new UserBlock { Name = "r5", CharacterId = 105, Gender = 1 } };
        u.Stats[0].Health = 100; u.Stats[2].Health = 100;
        layer.Tracker.Events.Enqueue(new UserAddedEvent(0, u, false));
        layer._Process(0);
        var users = (IDictionary)typeof(RemoteLayer).GetField("users", Private).GetValue(layer);
        var r = users[5];
        var pc = (RemotePc)r.GetType().GetField("Pc").GetValue(r);
        Check(pc != null, "the player is missing");
        if (pc == null) { Done(); return; }
        layer.OnRide(new ResponseRide(0, 5, new RideOnAction(0, RideId, 5005, false, 0, 0, 0, 0), null, 0, 0, 0, 0, false));
        layer._Process(0.016f);
        var ridee = pc.Ridee;
        Check(ridee != null, $"riding {RideId} was not made");
        if (ridee == null) { Done(); return; }

        var insert = ridee.EffectKeys.Insert;
        Check(insert != null && ridee.EffectKeys.Spawn != null && ridee.EffectKeys.Remove != null && ridee.EffectKeys.Layer != null,
            "the ridee's effect keys are not wired (insert/spawn/remove/layer)");
        var seen = new System.Collections.Generic.List<string>();
        ridee.EffectKeys.Insert = fx => { seen.Add(fx); insert?.Invoke(fx); };

        string key = ridee.Mount.SequenceKey(Sequence);
        Check(key != null, $"riding {RideId} has no {Sequence}");
        if (key == null) { Done(); return; }
        typeof(RemotePc).GetMethod("PlayKey", Private).Invoke(ridee, new object[] { key, 1f });
        var textKeys = typeof(RemotePc).GetMethod("TextKeys", Private);
        double length = ridee.Anim.GetAnimation(key)?.Length ?? 0;
        for (double t = 0; t <= length + 0.1; t += 0.05)
        {
            ridee.Anim.Advance(0.05);
            textKeys.Invoke(ridee, null);
        }
        Check(seen.Contains(Expected), $"{Sequence} ({length:0.###} s) inserted [{string.Join(", ", seen)}], expected {Expected}");
        GD.Print($"ridee effect keys: riding {RideId} {Sequence} inserted [{string.Join(", ", seen)}]");
        Done();
    }

    void Done()
    {
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "ridee effect keys: ok" : $"ridee effect keys: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
