using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/npc_anim_effect_key.tscn) of an npc sequence's effect text keys in NpcLayer
/// (PCBase::TextKeyEvent @0x14166bf40, pcbase.cpp:1009-1031, for CNpc too, which does not override it):
/// - the griffon boss's Regen_A key "effect_NPC/Skill/GriffonIndianBoss/Eff_GriffonIndian02_Regen_A.xml" (t 0) plays that
///   effect once on the body with the boss's object kind 6 as the sequence starts, and again when it is played again;
/// - a wood doll's Dead_A key plays its dead effect as the death plays that sequence, with object kind 5;
/// - a sequence without effect keys plays none.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class NpcAnimEffectKeyCheck : Node3D
{
    const string GriffonRegen = "NPC/Skill/GriffonIndianBoss/Eff_GriffonIndian02_Regen_A.xml";
    const string WoodDollDead = "NPC/Skill/WoodDollFat/Eff_WoodDoll_Dead_01.xml";

    public override void _Ready()
    {
        // an exception is a failure too (it would otherwise skip the quit and hang the run)
        try { Run(); }
        catch (System.Exception e) { GD.Print($"npc anim effect key: FAIL\n  {e.GetType().Name}: {e.Message}"); GetTree().Quit(1); }
    }

    void Run()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var table = new Ms2.Formats.World.NpcTable(packs);
        var npcs = new NpcLayer(packs, builder, table, this);
        var fails = new System.Collections.Generic.List<string>();
        void Check(bool ok, string what) { if (!ok) fails.Add(what); }
        var inserted = new System.Collections.Generic.List<(string Fx, Node3D On, int Kind)>();
        npcs.InsertOn = (fx, on, kind) => inserted.Add((fx, on, kind));
        npcs.SpawnKept = (_, _, _) => 0;
        bool OnBody(Node3D on, int id) => on != null && npcs.RootOf(id) is { } root && (on == root || root.IsAncestorOf(on));
        void Frames(int n) { for (int f = 0; f < n; f++) npcs.Process(1f / 60f); }
        int Count(string fx) => inserted.Count(e => e.Fx == fx);

        var griffon = table.Find(23000020);
        var doll = table.Rows.OrderBy(r => r.Id).FirstOrDefault(r => r.Kfm != null && r.Kfm.Contains("wooddollfat01", System.StringComparison.OrdinalIgnoreCase));
        Check(griffon != null && doll != null, "no griffon 23000020 or wood doll row");
        if (fails.Count > 0) { Finish(fails); return; }

        // the griffon's regen sequence throws its effect key at t 0
        npcs.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = 1, NpcId = griffon.Id }));
        Frames(2);
        npcs.PlaySequence(1, "Idle_A");   // off whatever the spawn played, so Regen_A starts anew
        Frames(2);
        inserted.Clear();
        Check(npcs.PlaySequence(1, "Regen_A") != null, "the griffon did not play Regen_A");
        Frames(3);
        Check(Count(GriffonRegen) == 1, $"Regen_A's effect key played {Count(GriffonRegen)} times: {string.Join(",", inserted.Select(e => e.Fx))}");
        var g = inserted.FirstOrDefault(e => e.Fx == GriffonRegen);
        Check(g.Fx == null || (OnBody(g.On, 1) && g.Kind == npcs.CasterKind(1) && g.Kind == Ms2.Audio.SoundMusicEffectState.CasterBoss),
            $"the regen effect's actor or kind ({g.Kind})");
        Frames(30);
        Check(Count(GriffonRegen) == 1, "the key played again within the sequence");
        // a sequence without effect keys throws none; the regen played again throws it again
        int before = inserted.Count;
        Check(npcs.PlaySequence(1, "Idle_A") != null, "the griffon did not play Idle_A");
        Frames(10);
        Check(inserted.Count == before, $"Idle_A played effects: {string.Join(",", inserted.Skip(before).Select(e => e.Fx))}");
        npcs.PlaySequence(1, "Regen_A");
        Frames(3);
        Check(Count(GriffonRegen) == 2, $"the second Regen_A played its key {Count(GriffonRegen) - 1} times");

        // the wood doll's death plays its dead sequence, whose key plays its dead effect as an npc's
        npcs.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = 2, NpcId = doll.Id }));
        Frames(2);
        inserted.Clear();
        npcs.Die(2, true);
        Frames(5);
        var d = inserted.FirstOrDefault(e => e.Fx == WoodDollDead);
        Check(d.Fx != null && OnBody(d.On, 2) && d.Kind == npcs.CasterKind(2), $"the doll's dead key ({npcs.PlayingSequence(2)}): {string.Join(",", inserted.Select(e => e.Fx))}");
        Finish(fails);
    }

    void Finish(System.Collections.Generic.List<string> fails)
    {
        if (fails.Count == 0) { GD.Print("npc anim effect key: PASS"); GetTree().Quit(0); return; }
        GD.Print("npc anim effect key: FAIL\n  " + string.Join("\n  ", fails));
        GetTree().Quit(1);
    }
}
