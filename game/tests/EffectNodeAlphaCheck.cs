using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Ui.Skills;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/effect_node_alpha.tscn, game data) of SetNodeAlpha (@0x14098b3e0, alphaanimation.cpp:478-545) on
/// a node holding effects:
/// - Two runs of the same effect with the same seed step together; one takes the factor 0.5: each graph mesh without an
///   NiAlphaController draws its material alpha (or the _HO block's ho_emi.w) at half the other's, a mesh with a controller and a
///   particle system's material draw the same (HasAlphaControllerProperty, :414-424; FUN_14098dfc0, :392-395). The factor 1
///   restores them, and a restart drops a factor.
/// - A tail link (PcTails.SetAlpha, CTailEffectObject::SetAlpha, taileffectobject.cpp:372-386) hands the factor to the effect
///   under its node.
/// - The random target (CRandomTargetEffect::SetScale, randomtargeteffect.cpp:243-250) keeps the factor: a shown effect keeps
///   its alpha, the next Create applies it (:175); 1 and Clear drop it.
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when all hold, else 1.
/// </summary>
public partial class EffectNodeAlphaCheck : Node3D
{
    const string Archive = "Resource/Model/Effect";
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static readonly string[] Effects =
    {
        "npc/common/eff_npc_dead_01.nif", "bg/common/eff_cube_change_green.nif", "item/enchant/eff_bladeenchant_level3_type1.nif",
        "item/enchant/eff_largeswordenchant_type1_level0.nif", "npc/skill/balrog/eff_balrog_attack_01_b.nif",
        "npc/skill/yetitwoheadgreen/eff_yetitwoheadgreen_attack_02_h.nif", "bg/common/eff_com_portal_b.nif",
    };
    readonly List<string> fails = new();
    ModelBuilder builder;
    NifSpec spec;
    PackSet packs;

    public override void _Ready()
    {
        try { Run(); }
        catch (Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        foreach (var f in fails) GD.PrintErr("effect node alpha: FAIL " + f);
        GD.Print(fails.Count == 0 ? "effect node alpha: PASS" : $"effect node alpha: FAIL ({fails.Count})");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Expect(bool ok, string what) { if (!ok) fails.Add(what); }

    EffectInstance Make(string nif, Node parent)
    {
        var sc = EffectScene.Load(NifFile.Load(spec, packs.Read(Archive, nif)));
        var fx = new EffectInstance(sc, builder, 3, 1);
        parent.AddChild(fx);
        fx.FileSpace = Transform3D.Identity;
        return fx;
    }

    /// <summary>A mesh state's drawn alpha: ho_emi.w for an _HO block, else the material's alpha.</summary>
    static float AlphaOf(object ms)
    {
        var t = ms.GetType();
        var mat = (ShaderMaterial)t.GetField("Mat", Any).GetValue(ms);
        return t.GetField("Ho", Any).GetValue(ms) != null ? mat.GetShaderParameter("ho_emi").AsVector4().W : mat.GetShaderParameter("alpha").AsSingle();
    }

    static bool Controlled(object ms) => ((EffectMesh)ms.GetType().GetField("Def", Any).GetValue(ms)).Alpha != null;

    static List<object> Meshes(EffectInstance fx)
    {
        var list = new List<object>();
        foreach (var o in (IEnumerable)typeof(EffectInstance).GetField("meshes", Any).GetValue(fx)) list.Add(o);
        return list;
    }

    static List<object> SystemShading(EffectInstance fx)
    {
        var list = new List<object>();
        foreach (var ps in (IEnumerable)typeof(EffectInstance).GetField("systems", Any).GetValue(fx))
            if (ps.GetType().GetField("Shading", Any).GetValue(ps) is { } s) list.Add(s);
        return list;
    }

    void Run()
    {
        packs = PackSet.Shared(Settings.DataDir);
        spec = ModelBuilder.SharedSpec(Settings.NifXml);
        builder = new ModelBuilder(spec, packs) { TextureArchives = new[] { ModelBuilder.TextureArchive, Archive } };
        int halved = 0, kept = 0, systems = 0, restored = 0;
        foreach (var nif in Effects)
        {
            var a = Make(nif, this);
            var b = Make(nif, this);
            a._Process(0.1); b._Process(0.1);
            b.ExternalAlpha = 0.5f;
            Expect(b.ExternalAlpha == 0.5f, $"{nif}: ExternalAlpha {b.ExternalAlpha} after 0.5");
            var ma = Meshes(a); var mb = Meshes(b);
            var sa = SystemShading(a); var sb = SystemShading(b);
            for (int step = 0; step < 12; step++)
            {
                for (int i = 0; i < ma.Count; i++)
                {
                    float va = AlphaOf(ma[i]), vb = AlphaOf(mb[i]);
                    if (Controlled(ma[i]))
                    {
                        kept++;
                        Expect(Math.Abs(va - vb) < 1e-4f, $"{nif} step {step}: mesh {i} with a controller {vb}, other run {va}");
                    }
                    else
                    {
                        halved++;
                        Expect(Math.Abs(va * 0.5f - vb) < 1e-4f, $"{nif} step {step}: mesh {i} {vb}, want half of {va}");
                    }
                }
                for (int i = 0; i < sa.Count; i++)
                {
                    systems++;
                    Expect(Math.Abs(AlphaOf(sa[i]) - AlphaOf(sb[i])) < 1e-4f, $"{nif} step {step}: system material {i} {AlphaOf(sb[i])}, other run {AlphaOf(sa[i])}");
                }
                a._Process(0.1); b._Process(0.1);
            }
            b.ExternalAlpha = 1f;
            for (int i = 0; i < ma.Count; i++)
            {
                restored++;
                Expect(Math.Abs(AlphaOf(ma[i]) - AlphaOf(mb[i])) < 1e-4f, $"{nif}: mesh {i} after the restore {AlphaOf(mb[i])}, other run {AlphaOf(ma[i])}");
            }
            b.ExternalAlpha = 0.5f;
            a.Restart(0); b.Restart(0);
            Expect(b.ExternalAlpha == 1f, $"{nif}: ExternalAlpha {b.ExternalAlpha} after a restart, want 1");
            for (int i = 0; i < ma.Count; i++)
                Expect(Math.Abs(AlphaOf(ma[i]) - AlphaOf(mb[i])) < 1e-4f, $"{nif}: mesh {i} after a restart {AlphaOf(mb[i])}, other run {AlphaOf(ma[i])}");
            a.QueueFree(); b.QueueFree();
        }
        Expect(halved > 0 && kept > 0, $"coverage: {halved} mesh steps without a controller, {kept} with one");
        GD.Print($"effect node alpha: {halved} halved, {kept} kept (controller), {systems} system materials, {restored} restored");

        // a tail link: the effect under its node takes the factor
        var root = new Node3D { Name = "LinkRoot" };
        AddChild(root);
        var stub = new FxStub(root, n => Make(Effects[0], n));
        AddChild(stub);
        var tails = new PcTails(stub, TailEffectTable.Empty);
        int link = tails.Spawn("fx", 1, true, System.Numerics.Vector3.Zero, 0, 1);
        var made = stub.Last;
        Expect(made != null && made.GetParent() == tails.LinkNode(link), "tail link: no effect under the link node");
        if (made != null)
        {
            tails.SetAlpha(link, 0.5f);
            Expect(made.ExternalAlpha == 0.5f, $"tail link: the effect's factor {made.ExternalAlpha} after SetAlpha 0.5");
            tails.SetAlpha(link, 1f);
            Expect(made.ExternalAlpha == 1f, $"tail link: the effect's factor {made.ExternalAlpha} after SetAlpha 1");
        }
        tails.Stop(link);

        // the random target: kept, applied at the next Create
        var pcNode = new Node3D { Name = "Pc" };
        AddChild(pcNode);
        EffectInstance last = null;
        var host = new RandomTargetEffectHost(id => id == 5 ? pcNode : null, (_, anchor, _) => { last = Make(Effects[0], anchor); return 1; }, _ => { });
        host.Create(5, "fx");
        var first = last;
        Expect(first?.ExternalAlpha == 1f, $"random target: first effect's factor {first?.ExternalAlpha}, want 1");
        host.SetAlpha(5, 0.9f);
        Expect(first?.ExternalAlpha == 1f && Math.Abs(host.AlphaOf(5) - 0.9f) < 1e-6f,
            $"random target SetScale 0.9: shown effect {first?.ExternalAlpha} (want 1, kept), kept factor {host.AlphaOf(5)}");
        host.Create(5, "fx");
        Expect(last != first && Math.Abs((last?.ExternalAlpha ?? 0) - 0.9f) < 1e-6f, $"random target Create after 0.9: new effect's factor {last?.ExternalAlpha}");
        host.SetAlpha(5, 1f);
        Expect(host.AlphaOf(5) == 1f, $"random target SetScale 1: kept factor {host.AlphaOf(5)}");
        host.SetAlpha(5, 0.5f);
        host.Clear();
        Expect(host.AlphaOf(5) == 1f, $"random target Clear: kept factor {host.AlphaOf(5)}, want 1");
    }

    /// <summary>An effect service that makes one effect under the request's actor.</summary>
    sealed partial class FxStub : Node, ITailEffects
    {
        readonly Node3D root;
        readonly Func<Node3D, EffectInstance> make;
        public EffectInstance Last;
        public FxStub() { }
        public FxStub(Node3D root, Func<Node3D, EffectInstance> make) { this.root = root; this.make = make; }
        public Node3D LinkRoot => root;
        public int SpawnOn(string effect, Node3D actor, int casterKind) { Last = make(actor); return 1; }
        public void SetVisible(int handle, bool visible) { }
        public void FadeOut(int handle, float seconds) { }
        public void Insert(string effect, Ms2.Formats.Model.Xform at, bool always, int randomIndex, int casterKind) { }
    }
}
