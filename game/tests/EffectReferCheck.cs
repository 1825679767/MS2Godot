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
/// Headless check (res://tests/effect_refer.tscn, game data) of the nif parts' myReferCount and otherReferCount
/// (EffectInstance.For; CNifLoadingService::Load @0x141551ea0, nifeffectparam.cpp:2404-2422): the fourth own fire tornado hit
/// takes the first one's copy and keeps nothing of it, the other casters have a ring of their own, a part without a count is
/// never taken, the older effect's stop or visibility does not reach the copy it lost, and neither a freed host nor a field
/// change leaves a dead copy behind; a caster that leaves in the frame of the next play takes no copy along, and a thousand hits
/// leave no node or material behind. Then it counts a crowded fight, the own PC and ten others hitting one boss, with and
/// without the counts. Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when all hold, else 1.
/// </summary>
public partial class EffectReferCheck : Node3D
{
    const string Tornado = "ch/skill/wizard/eff_wizard_firetornado_hit_01.xml";      // one nif, 3 own and 2 others
    const string Multishot = "ch/skill/ranger/eff_ranger_multishot_hit_01.xml";      // bow hit a 1 and 1, b 3 and 1
    const string Powershot = "ch/skill/ranger/eff_ranger_powerstrikeshot_hit_01.xml"; // one nif on the actor, 1 and 1
    const string Lucky = "ch/skill/assassin/eff_assassin_luckyseven_hit_01.xml";     // its first nif has no count
    const int Own = 1, Other = 3;
    int fails;

    void Want(bool ok, string what) { if (ok) return; fails++; GD.PrintErr("effect refer: FAIL " + what); }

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

    static int Draws(Node n)
    {
        if (n.IsQueuedForDeletion() || n is Node3D { Visible: false }) return 0;
        int d = n is MeshInstance3D ? 1 : n is MultiMeshInstance3D { Multimesh: { VisibleInstanceCount: not 0 } } ? 1 : 0;
        for (int i = 0; i < n.GetChildCount(); i++) d += Draws(n.GetChild(i));
        return d;
    }

    static void Step(Node root, double dt) { foreach (var fx in Live(root)) fx._Process(dt); }

    public override void _Ready()
    {
        try { Run(); }
        catch (Exception e) { fails++; GD.PrintErr($"effect refer: FAIL {e}"); }
        GD.Print(fails == 0 ? "effect refer: PASS" : $"effect refer: FAIL ({fails})");
        GetTree().Quit(fails == 0 ? 0 : 1);
    }

    Node3D Host(string name) { var n = new Node3D { Name = name, ProcessMode = ProcessModeEnum.Disabled }; AddChild(n); return n; }

    void Run()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var table = EffectTable.For(packs);
        var field = Host("Field");
        var combat = new CombatLayer(packs, builder, table, field);

        // the own ring: three copies, the fourth play is the first one's copy with nothing of it left
        for (int i = 0; i < 3; i++) combat.PlayEffect(Tornado, new Vector3(100 * i, 0, 0), 0.5f, Own);
        Step(field, 0.2);
        var three = Live(field);
        Want(three.Count == 3, $"three own plays show {three.Count} copies, want 3");
        var first = three[0];
        first.ExternalAlpha = 0.3f; first.OffFadeOut = false; first.StartFadeOut(5f); first.Visible = false; first.Scale = Vector3.One * 7;
        first.SetOpacityGroup(EffectOpacityGroup.Party);
        combat.PlayEffect(Tornado, new Vector3(900, 0, 0), 0f, Own);
        var now = Live(field);
        Want(now.Count == 3, $"the fourth own play shows {now.Count} copies, want 3");
        Want(now.All(f => f.Position.X != 0), "the first play still shows");
        var last = now.Single(f => f.Position.X == 900);
        Want(last == first, "the fourth play did not take the oldest copy");
        Want(last.Clock == 0 && last.Drawn && last.Visible && last.ExternalAlpha == 1f && last.OpacityGroup == EffectOpacityGroup.Full && last.Scale.IsEqualApprox(Vector3.One),
            $"the copy kept something: clock {last.Clock}, drawn {last.Drawn}, visible {last.Visible}, alpha {last.ExternalAlpha}, group {last.OpacityGroup}, scale {last.Scale}");
        Step(field, 0.9);
        Want(Live(field).Contains(last), "the copy ended on the older effect's time");   // the others were at 0.2 of 1 s
        Want(Live(field).Count == 1, $"{Live(field).Count} copies past the older plays' end, want 1");
        Step(field, 0.2);
        Want(Live(field).Count == 0, "the copy outlived its own duration");

        // the other casters' ring, apart from the own one
        for (int i = 0; i < 5; i++) { combat.PlayEffect(Tornado, new Vector3(i, 0, 0), 0, Own); combat.PlayEffect(Tornado, new Vector3(i, 50, 0), 0, i % 2 == 0 ? Other : 5); }
        now = Live(field);
        Want(now.Count(f => f.Position.Y == 0) == 3 && now.Count(f => f.Position.Y == 50) == 2, $"own {now.Count(f => f.Position.Y == 0)} and others {now.Count(f => f.Position.Y == 50)}, want 3 and 2");
        Want(now.Where(f => f.Position.Y == 0).Select(f => f.Position.X).OrderBy(x => x).SequenceEqual(new float[] { 2, 3, 4 }), "the newest own plays are not the ones shown");
        Step(field, 1.1);

        // a nif without a count is never taken over
        for (int i = 0; i < 6; i++) combat.PlayEffect(Lucky, new Vector3(i, 0, 0), 0, Other);
        Want(Live(field).Count == 6 + 2, $"six lucky seven hits of others show {Live(field).Count} nifs, want 6 uncounted and 1 each of two counted");
        Step(field, 1.1);

        // the host goes with its copies: the next plays build anew
        for (int i = 0; i < 2; i++) combat.PlayEffect(Tornado, Vector3.Zero, 0, Other);
        foreach (var fx in Live(field)) fx.Free();
        for (int i = 0; i < 2; i++) combat.PlayEffect(Tornado, Vector3.Zero, 0, Other);
        Want(Live(field).Count == 2, $"{Live(field).Count} copies after the old ones were freed, want 2");

        // the kept effects of a skill: the older handle has no hold on the copy it lost
        var skills = new RegionSkills(packs, builder) { ProcessMode = ProcessModeEnum.Disabled };
        AddChild(skills);
        Node3D a = Host("A"), b = Host("B");
        b.Position = new Vector3(500, 0, 0);
        int h1 = skills.SpawnOn(Multishot, a, Other), h2 = skills.SpawnOn(Multishot, b, Other);
        var shown = Live(this).Where(f => !field.IsAncestorOf(f)).ToList();
        Want(shown.Count == 2, $"two multishot hits of others show {shown.Count} nifs, want 2");
        skills.SetVisible(h1, false);
        Want(shown.All(f => f.Visible), "hiding the older effect hid the newer one's copy");
        skills.FadeOut(h1, 0);
        Want(shown.All(f => !f.IsQueuedForDeletion() && !f.Finished), "stopping the older effect stopped the newer one's copy");
        skills.FadeOut(h2, 0);
        Want(shown.All(f => f.IsQueuedForDeletion()), "the newer effect does not hold its copy");

        // a caster that leaves the map in the frame of the next play: the copy it held goes on on the other one
        foreach (var host in new[] { a, b }) host.SetMeta(EffectAttach.PlainNodeMeta, true);
        int h3 = skills.SpawnOn(Powershot, a, Other);
        var held = Live(a);
        a.QueueFree();
        int h4 = skills.SpawnOn(Powershot, b, Other);
        Want(held.Count == 1 && held.All(f => b.IsAncestorOf(f)), $"{held.Count} copies of a leaving caster, {held.Count(f => b.IsAncestorOf(f))} of them on the next one");
        a.Free();
        Want(held.All(IsInstanceValid), "the leaving caster took the next play's copies along");
        skills.FadeOut(h3, 0); skills.FadeOut(h4, 0);
        foreach (var fx in held) if (IsInstanceValid(fx)) fx.Free();
        a = Host("A2");
        a.SetMeta(EffectAttach.PlainNodeMeta, true);

        // a thousand hits of the own pc and of two others, some stopped, some run out
        long Objects() => (long)Performance.GetMonitor(Performance.Monitor.ObjectCount);
        static void Sweep(Node n)
        {
            for (int c = n.GetChildCount() - 1; c >= 0; c--) { var k = n.GetChild(c); if (k.IsQueuedForDeletion()) k.Free(); else if (k is not EffectInstance) Sweep(k); }
        }
        void Hits(int from, int to)
        {
            for (int i = from; i < to; i++)
            {
                int k = skills.SpawnOn(i % 3 == 0 ? Multishot : i % 3 == 1 ? Tornado : Powershot, i % 2 == 0 ? a : b, i % 5 == 0 ? Own : Other);
                foreach (var fx in Live(this).Where(f => !field.IsAncestorOf(f))) fx._Process(i % 7 == 0 ? 0.6 : 0.05);
                if (i % 4 == 0) skills.FadeOut(k, i % 8 == 0 ? 0 : 0.2f);
                foreach (var host in new[] { a, b, (Node)skills }) Sweep(host);
            }
        }
        Hits(0, 100);
        long objects = Objects();
        Hits(100, 1100);
        Want(Math.Abs(Objects() - objects) < 60, $"a thousand hits left {Objects() - objects} objects");
        GD.Print($"effect refer: a thousand hits: {objects} objects before, {Objects()} after");

        // a field change: nothing of the old field is counted
        skills.SpawnOn(Multishot, a, Other);
        long taken = EffectInstance.ReferTaken;
        RemoveChild(skills); skills.Free();
        var next = new RegionSkills(packs, builder) { ProcessMode = ProcessModeEnum.Disabled };
        AddChild(next);
        Want(next.SpawnOn(Multishot, b, Other) != 0 && EffectInstance.ReferTaken == taken, "a play in the new field took a copy of the old one");

        Crowd(packs, builder, table);
    }

    /// <summary>The own PC and ten others hit one boss for three seconds, each twice a second with its class's hit effects.</summary>
    void Crowd(PackSet packs, ModelBuilder builder, EffectTable table)
    {
        string[] hits = { Lucky, Multishot, Tornado, "ch/weapon/sword/eff_sword_hit_01.xml", "ch/weapon/largesword/eff_largesword_hit_01.xml", "ch/weapon/blade/eff_blade_hit_01.xml",
            "ch/weapon/knuckle/eff_knuckle_hit_01.xml", "ch/weapon/dagger/eff_dagger_hit_01.xml", "ch/weapon/star/eff_star_hit_01.xml", "ch/weapon/bow/eff_bow_hit_01.xml", "ch/weapon/sceptre/eff_sceptre_hit_01.xml" };
        var counts = new Dictionary<EffectPart, (int, int)>();
        foreach (var x in hits)
            foreach (var p in table.Get(x) ?? throw new InvalidOperationException(x)) counts[p] = (p.MyReferCount, p.OtherReferCount);
        (int fx, int draws) Fight(string name)
        {
            var field = Host(name);
            var combat = new CombatLayer(packs, builder, table, field);
            int peakFx = 0, peakDraws = 0;
            for (int f = 0; f < 180; f++)
            {
                for (int pc = 0; pc <= 10; pc++)
                    if ((f + pc * 7) % 30 == 0) combat.PlayEffect(hits[pc], new Vector3(pc, 100, 0), 0, pc == 0 ? Own : Other);
                Step(field, 1 / 60.0);
                peakFx = Math.Max(peakFx, Live(field).Count);
                if (f % 10 == 0) peakDraws = Math.Max(peakDraws, Draws(field));
            }
            field.Free();
            return (peakFx, peakDraws);
        }
        var with = Fight("Counted");
        foreach (var p in counts.Keys) p.MyReferCount = p.OtherReferCount = 0;
        var without = Fight("Uncounted");
        foreach (var (p, c) in counts) (p.MyReferCount, p.OtherReferCount) = c;
        GD.Print($"effect refer: a boss hit by 11 players twice a second each: {without.fx} effects and {without.draws} draws at the peak without the counts, {with.fx} and {with.draws} with them");
        Want(with.fx < without.fx && with.draws < without.draws, "the counts save nothing");
    }
}
