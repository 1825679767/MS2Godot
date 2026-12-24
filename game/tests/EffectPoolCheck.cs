using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/effect_pool.tscn, game data) of the finished effects a hit plays again (EffectPool): an effect played
/// again after a fade, a hide, a scale and another opacity group draws at each step what one just built draws; an effect in
/// play is never taken, neither by the pool nor by the ring it was counted in before; the pool keeps no more than its cap; an effect on an actor outside its layer ends well after the layer went; the
/// layer frees what it kept; a thousand hits leave no object behind and make next to no garbage.
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when all hold, else 1.
/// </summary>
public partial class EffectPoolCheck : Node3D
{
    static readonly string[] Hits = { "ch/skill/assassin/eff_assassin_luckyseven_hit_01.xml", "ch/weapon/sword/eff_sword_hit_01.xml",
        "ch/weapon/largesword/eff_largesword_hit_01.xml", "ch/weapon/blade/eff_blade_hit_01.xml", "ch/weapon/knuckle/eff_knuckle_hit_01.xml" };
    const string Tornado = "ch/skill/wizard/eff_wizard_firetornado_hit_01.xml";   // one nif, 3 own and 2 others
    const int Own = EffectOwner.KindMyPc, Other = 3;
    const double Frame = 1 / 60.0;
    int fails;

    void Want(bool ok, string what) { if (ok) return; fails++; GD.PrintErr("effect pool: FAIL " + what); }

    static List<EffectInstance> Live(Node root)
    {
        var found = new List<EffectInstance>();
        void Walk(Node n)
        {
            if (n.IsQueuedForDeletion()) return;
            if (n is EffectInstance { Finished: false } fx) found.Add(fx);
            for (int i = 0; i < n.GetChildCount(); i++) Walk(n.GetChild(i));
        }
        Walk(root);
        return found;
    }

    static void Step(Node root, double dt) { foreach (var fx in Live(root)) fx._Process(dt); }

    /// <summary>What an effect's meshes draw: place, visibility and the numbers of their materials. Particles are left out (their
    /// random stream differs between any two plays).</summary>
    static List<string> Drawn(EffectInstance fx)
    {
        var rows = new List<string>();
        static string N(float f) => Mathf.Snapped(f, 0.001f).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        void Walk(Node n, bool shown)
        {
            if (n is Node3D d) shown &= d.Visible;
            if (n is MeshInstance3D m)
            {
                var w = m.GlobalTransform;
                string row = $"{m.Name} {string.Join(' ', new[] { w.Basis.X, w.Basis.Y, w.Basis.Z, w.Origin }.Select(v => $"{N(v.X)},{N(v.Y)},{N(v.Z)}"))}";
                if (shown && m.MaterialOverride is ShaderMaterial s)
                    foreach (var p in s.Shader.GetShaderUniformList())
                    {
                        string name = (string)p.AsGodotDictionary()["name"];
                        var v = s.GetShaderParameter(name);
                        if (v.VariantType == Variant.Type.Nil && name == "fx_opacity_group") v = 0;   // the shader's own default
                        if (v.VariantType is Variant.Type.Float) row += $" {name}={N((float)v)}";
                        else if (v.VariantType is Variant.Type.Color or Variant.Type.Vector4 or Variant.Type.Vector3 or Variant.Type.Vector2 or Variant.Type.Bool or Variant.Type.Int) row += $" {name}={v}";
                    }
                if (shown) rows.Add(row);   // an effect played again may hold more hidden meshes of ended particles
            }
            for (int i = 0; i < n.GetChildCount(); i++) Walk(n.GetChild(i), shown);
        }
        Walk(fx, true);
        return rows;
    }

    public override void _Ready()
    {
        try { Run(); }
        catch (Exception e) { fails++; GD.PrintErr($"effect pool: FAIL {e}"); }
        GD.Print(fails == 0 ? "effect pool: PASS" : $"effect pool: FAIL ({fails})");
        GetTree().Quit(fails == 0 ? 0 : 1);
    }

    Node3D Host(string name) { var n = new Node3D { Name = name, ProcessMode = ProcessModeEnum.Disabled }; AddChild(n); return n; }

    void Run()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var table = EffectTable.For(packs);
        CombatLayer Layer(Node3D host) => new(packs, builder, table, host);

        GD.Seed(1600);   // the effects' own random streams come from it
        // the counts of the hits are the process's: without them the two layers here do not take each other's copies
        var counts = new Dictionary<EffectPart, (int, int)>();
        foreach (var hit in Hits)
            foreach (var p in table.Get(hit) ?? throw new InvalidOperationException(hit)) { counts[p] = (p.MyReferCount, p.OtherReferCount); p.MyReferCount = p.OtherReferCount = 0; }

        // played again: the same as one just built, whatever happened to it in its last play
        int rows = 0, random = 0, compared = 0;
        foreach (var hit in Hits)
        {
            Node3D old = Host("Old"), fresh = Host("Fresh"), second = Host("Second");
            CombatLayer a = Layer(old), b = Layer(fresh), c = Layer(second);
            a.PlayEffect(hit, new Vector3(-300, 40, 0), 2f, Other);
            Step(old, 0.1);
            var first = Live(old);
            foreach (var fx in first) { fx.ExternalAlpha = 0.3f; fx.StartFadeOut(0.5f); fx.Scale = Vector3.One * 7; fx.SetOpacityGroup(EffectOpacityGroup.Party); }
            Step(old, 0.1);
            foreach (var fx in first) fx.Visible = false;
            for (int i = 0; i < 1000 && Live(old).Count > 0; i++) Step(old, 0.1);
            int kept = a.Pool.Count;
            Want(Live(old).Count == 0, $"{hit}: a play did not end");
            a.PlayEffect(hit, new Vector3(100, 20, 5), 0.7f, Other);
            b.PlayEffect(hit, new Vector3(100, 20, 5), 0.7f, Other);
            c.PlayEffect(hit, new Vector3(100, 20, 5), 0.7f, Other);
            Want(a.Pool.Reused == kept && a.Pool.Count == 0, $"{hit}: {a.Pool.Reused} of {kept} kept effects were played again");
            List<EffectInstance> again = Live(old), made = Live(fresh), other = Live(second);
            Want(again.Count == made.Count, $"{hit}: {again.Count} effects again, {made.Count} new");
            Want(again.Count(first.Contains) == kept, $"{hit}: {again.Count(first.Contains)} of the {kept} kept effects show");
            for (int f = 0; f < 40; f++)
            {
                Step(old, Frame); Step(fresh, Frame); Step(second, Frame);
                for (int i = 0; i < Math.Min(again.Count, made.Count); i++)
                {
                    if (again[i].Finished != made[i].Finished) { Want(false, $"{hit} part {i}: step {f}: ended {again[i].Finished}, new {made[i].Finished}"); f = 40; break; }
                    if (made[i].Finished) continue;
                    if (again[i].Clock != made[i].Clock || again[i].OpacityGroup != made[i].OpacityGroup || again[i].ExternalAlpha != made[i].ExternalAlpha || again[i].FadeScale != made[i].FadeScale)
                    { Want(false, $"{hit} part {i}: step {f}: clock {again[i].Clock}/{made[i].Clock}, group {again[i].OpacityGroup}/{made[i].OpacityGroup}, alpha {again[i].ExternalAlpha}/{made[i].ExternalAlpha}"); f = 40; break; }
                    List<string> x = Drawn(again[i]), y = Drawn(made[i]), z = Drawn(other[i]);
                    compared++;
                    // a mesh that two new effects draw apart is a particle's: its place is random
                    bool Same(int k) => k < x.Count && k < y.Count && (x[k] == y[k] || k < z.Count && y[k] != z[k]);
                    for (int k = 0; k < y.Count; k++) if (k < z.Count && y[k] == z[k]) rows++; else random++;
                    int bad = Enumerable.Range(0, Math.Max(x.Count, y.Count)).FirstOrDefault(k => !Same(k), -1);
                    if (bad >= 0) { Want(false, $"{hit} part {i}: step {f}: mesh {bad} draws\n  {x.ElementAtOrDefault(bad)}\n  new:\n  {y.ElementAtOrDefault(bad)}"); f = 40; break; }
                }
            }
            old.Free(); fresh.Free(); second.Free();
        }
        GD.Print($"effect pool: {compared} steps of {Hits.Length} hits, {rows} mesh rows the same as of a new effect, {random} of particles");
        Want(rows > 100, $"only {rows} mesh rows compared");

        // an effect in play is never taken, and no more than the cap is kept
        var field = Host("Field");
        var combat = Layer(field);
        int plays = EffectPool.Cap + 20;
        for (int i = 0; i < plays; i++) combat.PlayEffect(Hits[1], new Vector3(i, 0, 0), 0f, Other);
        int built = combat.Pool.Built, inPlay = Live(field).Count;
        Want(combat.Pool.Reused == 0 && inPlay >= plays, $"{inPlay} effects of {plays} plays show, {combat.Pool.Reused} taken from a play under way");
        for (int i = 0; i < 1000 && Live(field).Count > 0; i++) Step(field, 0.1);
        Want(combat.Pool.Count == EffectPool.Cap && combat.Pool.Dropped == built - EffectPool.Cap, $"{combat.Pool.Count} kept and {combat.Pool.Dropped} dropped of {built}, want {EffectPool.Cap} kept");

        // counted effects are played again too: an ended copy's place in its ring does not name the later play that got it
        foreach (var (p, c) in counts) (p.MyReferCount, p.OtherReferCount) = c;
        {
            var ring = Host("Ring");
            var counted = Layer(ring);
            counted.PlayEffect(Tornado, Vector3.Zero, 0f, Own);
            var one = Live(ring).Single();
            for (int i = 0; i < 1000 && Live(ring).Count > 0; i++) Step(ring, 0.1);
            Want(counted.Pool.Count == 1, $"{counted.Pool.Count} ended counted copies kept, want 1");
            counted.PlayEffect(Tornado, new Vector3(0, 50, 0), 0f, Other);
            Want(Live(ring).SingleOrDefault() == one && counted.Pool.Reused == 1, "the ended copy was not played again");
            for (int i = 1; i <= 3; i++) counted.PlayEffect(Tornado, new Vector3(100 * i, 0, 0), 0f, Own);   // the third is the ended copy's turn
            Want(one.Position.Y == 50 && Live(ring).Count == 4, $"the own ring took the other caster's effect: {one.Position}, {Live(ring).Count} show, want 4");
            counted.PlayEffect(Tornado, new Vector3(400, 0, 0), 0f, Own);
            Want(Live(ring).Count == 4 && Live(ring).All(f => f.Position.X != 100), $"{Live(ring).Count} show after the fourth own play, want 4 without the first");
            ring.Free();
        }

        // a thousand hits: no object left, next to no garbage
        void Fight(int count)
        {
            for (int i = 0; i < count; i++)
            {
                combat.PlayEffect(Hits[i % Hits.Length], new Vector3(i % 50, 0, 0), 0f, Other);
                foreach (var fx in Live(field)) fx._Process(0.05);
                for (int c = field.GetChildCount() - 1; c >= 0; c--) if (field.GetChild(c).IsQueuedForDeletion()) field.GetChild(c).Free();
            }
        }
        Fight(300);
        long objects = (long)Performance.GetMonitor(Performance.Monitor.ObjectCount);
        Fight(1000);
        long left = (long)Performance.GetMonitor(Performance.Monitor.ObjectCount) - objects;
        Want(Math.Abs(left) < 60, $"a thousand hits left {left} objects");
        for (int i = 0; i < 1000 && Live(field).Count > 0; i++) Step(field, 0.1);
        long bytes = 0;
        const int Garbage = 100;
        for (int i = 0; i < Garbage; i++)
        {
            long b0 = GC.GetAllocatedBytesForCurrentThread();
            combat.PlayEffect(Hits[1], new Vector3(i, 0, 0), 0f, Other);
            bytes += GC.GetAllocatedBytesForCurrentThread() - b0;
            for (int k = 0; k < 1000 && Live(field).Count > 0; k++) Step(field, 0.1);
        }
        GD.Print($"effect pool: {left} objects after a thousand hits, {bytes / Garbage} B a hit played again");
        Want(bytes / Garbage < 2500, $"a hit played again makes {bytes / Garbage} B");

        // an effect on an actor of its own ends after its layer went; the layer's node takes the kept ones along
        var actor = Host("Actor");
        actor.SetMeta(EffectAttach.PlainNodeMeta, true);
        var hung = table.Get(Hits[1]);
        var toNode = hung.Select(p => p.AttachToNode).ToArray();
        foreach (var p in hung) { p.AttachToNode = true; p.MyReferCount = p.OtherReferCount = 0; }
        combat.PlayEffectOn(Hits[1], actor, Other);
        for (int i = 0; i < hung.Count; i++) (hung[i].AttachToNode, hung[i].MyReferCount, hung[i].OtherReferCount) = (toNode[i], counts[hung[i]].Item1, counts[hung[i]].Item2);
        var on = Live(actor);
        var pool = combat.Pool;
        Want(on.Count > 0, "no effect on the actor");
        field.Free();
        Want(!IsInstanceValid(pool), "the pool outlives its layer's node");
        for (int i = 0; i < 1000 && Live(actor).Count > 0; i++) Step(actor, 0.1);
        Want(on.All(f => !IsInstanceValid(f) || f.IsQueuedForDeletion()), "an effect on the actor stays after its end");
        Want(Live(actor).Count == 0, "an effect on the actor did not end");
    }
}
