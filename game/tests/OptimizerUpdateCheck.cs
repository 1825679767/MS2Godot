using System.Collections.Generic;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/optimizer_update.tscn, game data) of the field's COptimizer update switch as the npc layer drives
/// it (<see cref="Ms2.Ui.Hud.OptimizerUpdate"/>):
/// - a boss of class 5 (CNpcData::IsBoss, npcdata.cpp:819) joins the suppressor set and leaves the update on;
/// - a boss of class 3 or 4 turns it off (CNpc::vfunc_10, unit_14108e1e0_npcactorandvibrate.cpp:535-537);
/// - a class 3 npc that is friendly (no boss) changes nothing;
/// - a boss's death keeps it in the set; its body's timed release (CNpc::vfunc_14 :614, RemoveSuppressor) takes it out, and the
///   update comes back on only when the set is empty (optimizer.cpp:625-636);
/// - a FieldAddNpc of a placed boss's id replaces it: the old object leaves the set, the new one joins;
/// - the field's showHitEffect 0 keeps it off (m_nUpdateOn2).
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class OptimizerUpdateCheck : Node3D
{
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    RemoteLayer layer;

    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var field = new FieldStub(packs);
        AddChild(field);
        layer = new RemoteLayer(field, builder, 1);
        layer.Tracker.Entered(5);
        var table = new Ms2.Formats.World.NpcTable(packs);
        int boss3 = 0, boss4 = 0, boss5 = 0, friendly3 = 0;
        foreach (var r in table.Rows)
        {
            if (r.Friendly == 0 && r.Class == 3 && (boss3 == 0 || r.Id < boss3)) boss3 = r.Id;
            if (r.Friendly == 0 && r.Class == 4 && (boss4 == 0 || r.Id < boss4)) boss4 = r.Id;
            if (r.Friendly == 0 && r.Class >= 5 && (boss5 == 0 || r.Id < boss5)) boss5 = r.Id;
            if (r.Friendly != 0 && r.Class == 3 && (friendly3 == 0 || r.Id < friendly3)) friendly3 = r.Id;
        }
        GD.Print($"optimizer update: boss npcs class 3 {boss3}, class 4 {boss4}, class 5+ {boss5}, friendly class 3 {friendly3}");
        Check(boss3 != 0 && boss5 != 0, "the npc table has no class 3 or class 5 boss");
        var o = layer.Optimizer;
        Check(o.Enabled && !o.Suppressed, "a new field's switch is not on and empty");

        if (friendly3 != 0)
        {
            Add(30, friendly3);
            Check(o.Enabled && !o.Suppressed, "a friendly class 3 npc changed the switch");
            Remove(30, false); Release();
        }
        Add(31, boss5);
        Check(o.Enabled && o.Suppressed, $"a class 5 boss: enabled {o.Enabled} suppressed {o.Suppressed}, not on and suppressed");
        Add(32, boss3);
        Check(!o.Enabled, "a class 3 boss left the update on");
        Remove(32, true); Release();
        Check(!o.Enabled && o.Suppressed, "a dead class 3 boss (body kept) turned the update on");
        Remove(32, false); Release();
        Check(!o.Enabled && o.Suppressed, "the class 3 boss's release with the class 5 boss left turned the update on");
        Remove(31, false);
        Check(!o.Enabled, "the class 5 boss's removal turned the update on before its body's release");
        Release();
        Check(o.Enabled && !o.Suppressed, "the last boss's release did not turn the update on");

        if (boss4 != 0)
        {
            Add(33, boss4);
            Check(!o.Enabled, "a class 4 boss left the update on");
            Add(33, boss4);                  // FieldAddNpc of the same id: the old object goes at once, the new one joins
            Check(!o.Enabled && o.Suppressed, "the replaced class 4 boss emptied the set");
            Remove(33, false); Release();
            Check(o.Enabled && !o.Suppressed, "the replacing class 4 boss's release did not turn the update on");
        }
        o.FieldShowHitEffect = false;
        Check(!o.Enabled, "the field's showHitEffect 0 left the update on");

        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "optimizer update: ok" : $"optimizer update: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Add(int obj, int npcId)
    {
        var n = new FieldAddNpc { ObjectId = obj, NpcId = npcId, Position = new System.Numerics.Vector3(100 * obj, 0, 10) };
        n.Stats[0].Health = 100; n.Stats[2].Health = 100;
        layer.Tracker.Events.Enqueue(new NpcAddedEvent(0, n));
        layer._Process(0);
    }

    void Remove(int obj, bool dead)
    {
        layer.Tracker.Events.Enqueue(new NpcRemovedEvent(0, obj, dead));
        layer._Process(0);
    }

    /// <summary>Frames past the removed bodies' stay (NpcSpawnFade.RemovedStay), one release a frame.</summary>
    void Release()
    {
        for (int k = 0; k < 8; k++) layer._Process(0.2);
    }
}
