using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/own_mount_effect_keys.tscn, game data) of the own PC's mount playing the effect keys of its own
/// sequences: the Ridee's text keys reach PCBase::TextKeyEvent (its CallbackObject slot, vftable 0x142f5bb20 slot 4 =
/// 0x14166bf40), whose effect_ branch (pcbase.cpp:1009-1018) inserts the effect at the ridee. Riding row 21000021's Run_A
/// carries an effect_ step key (NPC/Skill/Ovis/Eff_Ovis_Step_Grass.xml): the own player riding it with Run_A playing on the
/// mount hands that key to <see cref="Player.MountEffectKeys"/> while it reads its body keys; riding off removes a kept
/// ani_eff_ effect of the mount and forgets its key sequence. Quits with 0 when all hold, else 1.
/// </summary>
public partial class OwnMountEffectKeysCheck : Node3D
{
    const int RideId = 21000021;
    const string Sequence = "Run_A", Expected = "NPC/Skill/Ovis/Eff_Ovis_Step_Grass.xml";
    readonly NxController.FaceGrids faceGrids = new();
    readonly System.Collections.Generic.List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }
    int frames;

    public override void _Process(double delta)
    {
        if (++frames != 3) return;
        SetProcess(false);
        try { Run(); }
        catch (System.Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "own mount effect keys: ok" : $"own mount effect keys: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Run()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        var (visual, anim, md, bodyDir) = Ms2Godot.Look.PlayerLook.Build(builder, packs);
        var pc = Player.Create(visual, anim, faceGrids);
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        AddChild(pc);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        pc.ScriptDriven = true;
        var m = Mount.Load(packs, builder, RideId);
        pc.RideOn(m);
        Check(pc.Mount == m, $"riding {RideId} did not take");
        var seen = new System.Collections.Generic.List<string>();
        pc.MountEffectKeys.Insert = fx => seen.Add(fx);
        Check(m.PlaySequence(Sequence), $"riding {RideId} has no {Sequence}");
        if (fails.Count > 0) return;
        var bodyKeys = typeof(Player).GetMethod("BodyTextKeys", BindingFlags.Instance | BindingFlags.NonPublic);
        double length = m.Anim.GetAnimation(m.Current)?.Length ?? 0;
        for (double t = 0; t <= length + 0.1; t += 0.05)
        {
            m.Anim.Advance(0.05);
            bodyKeys.Invoke(pc, null);
        }
        Check(seen.Contains(Expected), $"{Sequence} ({length:0.###} s) inserted [{string.Join(", ", seen)}], expected {Expected}");
        GD.Print($"own mount effect keys: riding {RideId} {Sequence} inserted [{string.Join(", ", seen)}]");

        // the ridee's ~PCBase (FUN_141679e90, pcbase.cpp:831; ~Ridee, ridee.cpp:402-406): riding off removes the mount's
        // kept ani_eff_ effects, and the next mount's sequence is a new activation even under the same name
        var removed = new System.Collections.Generic.List<int>();
        pc.MountEffectKeys.Spawn = _ => 77;
        pc.MountEffectKeys.Remove = removed.Add;
        pc.MountEffectKeys.Key("ani_eff_NPC/Skill/Ovis/Eff_Ovis_Step_Grass.xml", m.Current);
        Check(pc.MountEffectKeys.KeptCount == 1, $"ani_eff_ on {m.Current}: kept {pc.MountEffectKeys.KeptCount}, want 1");
        pc.RideOff();
        Check(pc.MountEffectKeys.KeptCount == 0 && removed.Contains(77),
            $"ride off: kept {pc.MountEffectKeys.KeptCount}, removed [{string.Join(", ", removed)}] (want 0 kept, 77 removed)");
        var keyAnim = typeof(Player).GetField("mountKeyAnim", BindingFlags.Instance | BindingFlags.NonPublic);
        Check(keyAnim.GetValue(pc) == null, $"ride off: the mount's key sequence {keyAnim.GetValue(pc)} left (want none)");
    }
}
