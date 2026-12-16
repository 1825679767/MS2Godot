using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2Godot.Net;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless scene check (res://tests/region_skill_port_bugs.tscn, KMS and GMS2 data) for RegionSkills port bugs:
/// - B1: ground telegraphs fade out material alpha over RegionSkillFadeOutDuration (CNifEffect::vfunc_6 / vfunc_9),
///   offFadeOut="1" ignores fade, and 100 fade casts leak 0 nodes;
/// - B2: RegionSkills.Apply passes !OptimalHidden(ownerId) as local (CRegionSkillObject::Init, COptimizer::FUN_14161ce60),
///   suppressing hidden players' non-ignoreOptimalHide region skills;
/// - B3: RegionSkills.FadeOut(h, 0) keeps non-looping notForceStop="1" nif parts alive to play to their end (and
///   detaches attachType 1 parts onto the world root keeping world placement, CNifEffect::vfunc_5 / vfunc_11), stops
///   looping notForceStop="1" and normal parts immediately, and 100 lingering stops leak 0 nodes.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class RegionSkillPortBugsCheck : Node3D
{
    static readonly StringName ParamAlpha = "alpha";
    static readonly StringName ParamHoEmi = "ho_emi";

    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception e) { fails.Add($"{e.GetType().Name}: {e.Message}\n{e.StackTrace}"); }
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "region skill port bugs: ok" : $"region skill port bugs: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async Task WaitFrames(int count = 2)
    {
        for (int i = 0; i < count; i++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    static List<EffectInstance> FindEffects(Node root)
    {
        var list = new List<EffectInstance>();
        Collect(root, list);
        return list;

        static void Collect(Node n, List<EffectInstance> into)
        {
            for (int i = 0; i < n.GetChildCount(); i++)
            {
                var c = n.GetChild(i);
                if (c is EffectInstance ei) into.Add(ei);
                else Collect(c, into);
            }
        }
    }

    static bool TryReadMaterialAlpha(Node root, out float alpha)
    {
        for (int i = 0; i < root.GetChildCount(); i++)
        {
            var c = root.GetChild(i);
            if (c is MeshInstance3D mi && mi.MaterialOverride is ShaderMaterial sm && TryReadParam(sm, out alpha))
                return true;
            if (c is MultiMeshInstance3D mmi && mmi.Multimesh?.Mesh is QuadMesh qm && qm.Material is ShaderMaterial psm && TryReadParam(psm, out alpha))
                return true;
            if (TryReadMaterialAlpha(c, out alpha))
                return true;
        }
        alpha = -1f;
        return false;
    }

    static bool TryReadParam(ShaderMaterial sm, out float alpha)
    {
        using var vAlpha = sm.GetShaderParameter(ParamAlpha);
        if (vAlpha.VariantType is Variant.Type.Float or Variant.Type.Int)
        {
            alpha = (float)vAlpha;
            return true;
        }
        using var vHo = sm.GetShaderParameter(ParamHoEmi);
        if (vHo.VariantType == Variant.Type.Vector4)
        {
            alpha = ((Vector4)vHo).W;
            return true;
        }
        alpha = -1f;
        return false;
    }

    async Task Run()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var fx = new RegionSkills(packs, builder);
        AddChild(fx);
        fx.ViewerOf = () => System.Numerics.Vector3.Zero;

        var skills = SkillTable.For(packs);
        var effects = EffectTable.For(packs);
        float fadeSec = RegionSkillObjects.FadeOutDuration(packs);
        Check(fadeSec > 0f, $"fade duration {fadeSec} <= 0");

        // --- B1: Region skill ground telegraph fades material alpha over RegionSkillFadeOutDuration ---
        // Pick a real region skill with a static/controller material alpha > 0 (70000018/1 = BG/Common/Eff_Recovery.xml)
        int b1Skill = 70000018;
        short b1Level = 1;
        var b1Attr = skills.RegionMotion(b1Skill, b1Level);
        Check(b1Attr != null && !string.IsNullOrEmpty(b1Attr.MotionEffect), "B1: missing test region skill 70000018");
        var pts = new[] { new System.Numerics.Vector3(0, 0, 0) };
        fx.Apply(new RegionSkillMessage.Add(100, 1, 0, pts, b1Skill, b1Level, 0, 0));
        var spawned = FindEffects(fx);
        Check(spawned.Count > 0, $"B1: expected spawned EffectInstance, got {spawned.Count}");
        if (spawned.Count > 0)
        {
            var ei = spawned[0];
            ei._Process(0.016);
            bool hasAlpha = TryReadMaterialAlpha(ei, out float a0);
            Check(hasAlpha && a0 > 0f, $"B1: initial material alpha missing or <= 0 ({a0})");

            fx.Apply(new RegionSkillMessage.Remove(100));
            Check(ei.IsFading, "B1: Remove did not start EffectInstance fade");
            Check(Mathf.IsEqualApprox(ei.FadeScale, 1f), $"B1: initial FadeScale {ei.FadeScale} != 1");

            ei._Process(fadeSec * 0.5);
            Check(!ei.Finished, "B1: EffectInstance finished at half fade duration");
            Check(ei.FadeScale > 0.35f && ei.FadeScale < 0.65f, $"B1: mid FadeScale {ei.FadeScale} not ~0.5");
            TryReadMaterialAlpha(ei, out float aMid);
            Check(aMid > 0f && aMid < a0 * 0.75f, $"B1: mid material alpha {aMid} did not ramp down from {a0}");

            ei._Process(fadeSec * 0.6);
            Check(ei.Finished, "B1: EffectInstance did not finish after fade duration");
            await WaitFrames(2);
            Check(!IsInstanceValid(ei), "B1: finished fading EffectInstance was not freed");
        }

        // B1 offFadeOut="1" check (ch/skill/priest/eff_priest_holyspiritsplash_cast_01.xml)
        const string offFadeXml = "ch/skill/priest/eff_priest_holyspiritsplash_cast_01.xml";
        if (effects.Get(offFadeXml) != null)
        {
            int hOff = fx.Spawn(offFadeXml, new Xform(new Vec3(0, 0, 0), Xform.Identity.R, 1), true, 1, 1);
            Check(hOff != 0, "B1 offFadeOut: failed to spawn");
            var offList = FindEffects(fx);
            var offFx = offList.FirstOrDefault(e => e.OffFadeOut);
            Check(offFx != null, "B1 offFadeOut: spawned EffectInstance did not have OffFadeOut=true");
            if (offFx != null)
            {
                fx.FadeOut(hOff, fadeSec);
                Check(!offFx.IsFading && offFx.FadeScale == 1f, "B1 offFadeOut: FadeOut started fade despite offFadeOut=1");
                offFx.QueueFree();
            }
            await WaitFrames(2);
        }

        // B1 100-cast node leak check
        int baseChildren = fx.GetChildCount();
        for (int i = 0; i < 100; i++)
        {
            int id = 1000 + i;
            fx.Apply(new RegionSkillMessage.Add(id, 1, 0, pts, b1Skill, b1Level, 0, 0));
            fx.Apply(new RegionSkillMessage.Remove(id));
            var list = FindEffects(fx);
            foreach (var ei in list) ei._Process(fadeSec + 0.05);
        }
        await WaitFrames(3);
        Check(fx.GetChildCount() == baseChildren, $"B1 100-cast leak: child count {fx.GetChildCount()} != {baseChildren}");

        // --- B2: Optimizer hide passes !OptimalHidden(ownerId) as local ---
        int normalSkill = 0, ignoreSkill = 0;
        short normalLevel = 1, ignoreLevel = 1;
        foreach (int sid in skills.Ids.Order())
        {
            foreach (var row in skills.Levels(sid))
            {
                var m = skills.RegionMotion(sid, row.Level);
                if (m == null || string.IsNullOrEmpty(m.MotionEffect) || m.SplashCastEffectStartDelay || effects.Get(m.MotionEffect) == null) continue;
                if (normalSkill == 0 && !m.IgnoreOptimalHideCastEffect) { normalSkill = sid; normalLevel = (short)row.Level; }
                if (ignoreSkill == 0 && m.IgnoreOptimalHideCastEffect) { ignoreSkill = sid; ignoreLevel = (short)row.Level; }
                if (normalSkill != 0 && ignoreSkill != 0) break;
            }
            if (normalSkill != 0 && ignoreSkill != 0) break;
        }
        Check(normalSkill != 0 && ignoreSkill != 0, $"B2: failed to find test skills (normal={normalSkill}, ignore={ignoreSkill})");
        if (normalSkill != 0 && ignoreSkill != 0)
        {
            fx.OptimalHiddenOf = ownerId => ownerId == 555;
            fx.Apply(new RegionSkillMessage.Add(201, 555, 0, pts, normalSkill, normalLevel, 0, 0));
            Check(fx.Objects.Objects.TryGetValue(201, out var hiddenObj) && !hiddenObj.Local && hiddenObj.Effects.Count == 0,
                $"B2: hidden owner region skill should have Local=false and 0 effects (local={hiddenObj?.Local}, effects={hiddenObj?.Effects.Count})");

            fx.Apply(new RegionSkillMessage.Add(202, 556, 0, pts, normalSkill, normalLevel, 0, 0));
            Check(fx.Objects.Objects.TryGetValue(202, out var visObj) && visObj.Local && visObj.Effects.Count > 0,
                $"B2: visible owner region skill should have Local=true and >0 effects (local={visObj?.Local}, effects={visObj?.Effects.Count})");

            fx.Apply(new RegionSkillMessage.Add(203, 555, 0, pts, ignoreSkill, ignoreLevel, 0, 0));
            Check(fx.Objects.Objects.TryGetValue(203, out var ignObj) && !ignObj.Local && ignObj.Effects.Count > 0,
                $"B2: hidden owner ignoreOptimalHideCastEffect skill should still spawn (local={ignObj?.Local}, effects={ignObj?.Effects.Count})");

            fx.Apply(new RegionSkillMessage.Remove(201));
            fx.Apply(new RegionSkillMessage.Remove(202));
            fx.Apply(new RegionSkillMessage.Remove(203));
            foreach (var ei in FindEffects(fx)) ei._Process(fadeSec + 0.05);
            fx.OptimalHiddenOf = null;
            await WaitFrames(3);
        }

        // --- B3: notForceStop="1" survives stop, attachType 1 detaches to world root, looping stops, 100-cast 0 leak ---
        const string nfsAttach0 = "additional/etc/eff_common_firenova_additional.xml";
        int h0 = fx.Spawn(nfsAttach0, new Xform(new Vec3(0, 0, 0), Xform.Identity.R, 1), true, 1, 1);
        Check(h0 != 0, "B3 attach0: failed to spawn notForceStop effect");
        var nfs0List = FindEffects(fx).Where(e => e.NotForceStop && !e.LoopPart).ToList();
        Check(nfs0List.Count > 0, "B3 attach0: no non-looping NotForceStop EffectInstance found");
        if (nfs0List.Count > 0)
        {
            var ei = nfs0List[0];
            fx.FadeOut(h0, 0);   // stop (FUN_1411a6060 -> CNifEffect::vfunc_5)
            await WaitFrames(2);
            Check(IsInstanceValid(ei) && !ei.Finished, "B3 attach0: non-looping notForceStop part was killed by stop");
            ei._Process(3.0);    // past duration=2.0s
            await WaitFrames(2);
            Check(!IsInstanceValid(ei), "B3 attach0: surviving notForceStop part was not freed at end of duration");
        }

        // B3 attachType 1: splits onto world root (fx) keeping world transform
        const string nfsAttach1 = "ch/common/eff_trophy_start.xml";
        var actor = new Node3D { Name = "ActorStub", Position = new Vector3(10, 0, 5) };
        actor.SetMeta(EffectAttach.PlainNodeMeta, true);
        AddChild(actor);
        int h1 = fx.SpawnOn(nfsAttach1, actor, 1);
        Check(h1 != 0, "B3 attach1: failed to spawn attach1 notForceStop effect");
        var nfs1List = FindEffects(actor).Where(e => e.NotForceStop && !e.LoopPart && e.AttachNode).ToList();
        Check(nfs1List.Count > 0, "B3 attach1: no attach1 NotForceStop EffectInstance found under actor");
        if (nfs1List.Count > 0)
        {
            var ei = nfs1List[0];
            Vector3 worldBefore = ei.GlobalPosition;
            fx.FadeOut(h1, 0);   // stop -> CNifEffect::vfunc_5 -> vfunc_11 moves under fx
            actor.Position = new Vector3(99, 0, 99);
            await WaitFrames(2);
            Check(IsInstanceValid(ei) && !ei.Finished, "B3 attach1: attach1 notForceStop part was killed by stop");
            Check(ei.GetParent() == fx, $"B3 attach1: parent after stop is {ei.GetParent()?.Name}, expected RegionSkills");
            Check(ei.GlobalPosition.DistanceTo(worldBefore) < 0.01f,
                $"B3 attach1: world position drifted from {worldBefore} to {ei.GlobalPosition} after actor moved");
            ei._Process(6.0);    // past duration=5.0s
            await WaitFrames(2);
            Check(!IsInstanceValid(ei), "B3 attach1: detached notForceStop part was not freed at end of duration");
        }
        actor.QueueFree();
        await WaitFrames(2);

        // B3 looping notForceStop="1" still stops on FadeOut(h, 0) (vfunc_11 returns 0 for looping)
        string loopNfsXml = null;
        foreach (var entry in packs.List("Xml")
                     .Where(e => e.StartsWith("effect/", StringComparison.Ordinal) && e.EndsWith(".xml", StringComparison.Ordinal))
                     .OrderBy(e => e, StringComparer.Ordinal))
        {
            string rel = entry["effect/".Length..];
            var parts = effects.Get(rel);
            if (parts != null && parts.Any(p => string.Equals(p.Type, "nif", StringComparison.OrdinalIgnoreCase)
                    && p.NotForceStop && p.Loop && !string.IsNullOrEmpty(p.FilePath) && p.AttachKind == 0))
            {
                loopNfsXml = rel;
                break;
            }
        }
        Check(loopNfsXml != null, "B3 loop: failed to find a looping notForceStop attach0 nif in game data");
        if (loopNfsXml != null)
        {
            int hLoop = fx.Spawn(loopNfsXml, new Xform(new Vec3(0, 0, 0), Xform.Identity.R, 1), true, 1, 1);
            Check(hLoop != 0, $"B3 loop: failed to spawn {loopNfsXml}");
            var loopNodes = FindEffects(fx).Where(e => e.NotForceStop && e.LoopPart).ToList();
            Check(loopNodes.Count > 0, $"B3 loop: no looping NotForceStop EffectInstance in {loopNfsXml}");
            fx.FadeOut(hLoop, 0);
            await WaitFrames(2);
            foreach (var ln in loopNodes)
                Check(!IsInstanceValid(ln), "B3 loop: looping notForceStop part survived stop");
            foreach (var rem in FindEffects(fx)) rem.QueueFree();
            await WaitFrames(2);
        }

        // B3 normal (non-notForceStop) part still stops immediately
        int hNorm = fx.Spawn(b1Attr.MotionEffect, new Xform(new Vec3(0, 0, 0), Xform.Identity.R, 1), true, 1, 1);
        var normList = FindEffects(fx);
        Check(hNorm != 0 && normList.Count > 0, "B3 normal: failed to spawn");
        fx.FadeOut(hNorm, 0);
        await WaitFrames(2);
        foreach (var nn in normList)
            Check(!IsInstanceValid(nn), "B3 normal: non-notForceStop part survived stop");

        // B3 100-cast lingering node leak check
        int baseB3 = fx.GetChildCount();
        for (int i = 0; i < 100; i++)
        {
            int h = fx.Spawn(nfsAttach0, new Xform(new Vec3(0, 0, 0), Xform.Identity.R, 1), true, i, 1);
            fx.FadeOut(h, 0);
            foreach (var ei in FindEffects(fx)) ei._Process(3.0);
        }
        await WaitFrames(3);
        Check(fx.GetChildCount() == baseB3, $"B3 100-cast leak: child count {fx.GetChildCount()} != {baseB3}");

        // --- Review LOW 1: EffectObjectNode.MoveUnder must not destroy its EffectObject via _ExitTree ---
        var eoModel = EffectObjectModel.Get(packs, builder, "11001560_M_Vision");
        Check(eoModel != null, "LOW1: failed to load 11001560_M_Vision");
        if (eoModel != null)
        {
            var eoWorld = new EffectObjectWorld();
            var eoHost = new Node3D { Name = "EoHost", Position = new Vector3(5, 0, 7) };
            AddChild(eoHost);
            var eoPart = new EffectPart { Type = "nif", EffectObjectKfm = "11001560_M_Vision", Duration = 5f, NotForceStop = true, AttachToNode = true };
            var eo = new EffectObjectNode(packs, builder, eoModel, eoPart, null, 5f, eoWorld);
            eoHost.AddChild(eo);
            eo.Step(0.016f);
            var liveObj = eo.Object;
            Check(liveObj != null && !liveObj.Freed && eoWorld.Find(liveObj.Id) == liveObj,
                "LOW1: EffectObject was not created before MoveUnder");
            if (liveObj != null)
            {
                eo.MoveUnder(fx);
                Check(eo.GetParent() == fx, "LOW1: MoveUnder did not reparent EffectObjectNode under RegionSkills");
                Check(!liveObj.Freed && eoWorld.Find(liveObj.Id) == liveObj,
                    $"LOW1: MoveUnder destroyed EffectObject via _ExitTree (Freed={liveObj.Freed}, inWorld={eoWorld.Find(liveObj.Id) != null})");
                eo.QueueFree();
                await WaitFrames(2);
                Check(liveObj.Freed && eoWorld.Find(liveObj.Id) == null,
                    "LOW1: QueueFree after MoveUnder did not destroy EffectObject");
            }
            eoHost.QueueFree();
            await WaitFrames(2);
        }

        // --- Review LOW 2: EffectInstance.Restart must restore static-alpha shader uniforms after a fade ---
        int hPool = fx.Spawn(b1Attr.MotionEffect, new Xform(new Vec3(0, 0, 0), Xform.Identity.R, 1), true, 1, 1);
        var poolList = FindEffects(fx);
        Check(hPool != 0 && poolList.Count > 0, "LOW2: failed to spawn pooled test effect");
        if (poolList.Count > 0)
        {
            var ei = poolList[0];
            ei.Release = _ => { };   // pooled mode: stays alive instead of QueueFree on finish
            ei._Process(0.016);
            bool got0 = TryReadMaterialAlpha(ei, out float a0);
            Check(got0 && a0 > 0f, $"LOW2: initial alpha missing ({a0})");
            ei.StartFadeOut(fadeSec);
            ei._Process(fadeSec * 0.5);
            TryReadMaterialAlpha(ei, out float aMid);
            Check(aMid > 0f && aMid < a0 * 0.75f, $"LOW2: mid fade alpha {aMid} did not drop from {a0}");
            ei._Process(fadeSec * 0.6);
            Check(ei.Finished, "LOW2: pooled EffectInstance did not finish fade");
            ei.Restart(0f);
            TryReadMaterialAlpha(ei, out float aAfter);
            Check(Mathf.IsEqualApprox(aAfter, a0, 1e-3f),
                $"LOW2: Restart did not restore static material alpha (got {aAfter}, expected {a0}, was {aMid})");
            ei.Release = null;
            ei.QueueFree();
            await WaitFrames(2);
        }

        // --- Review LOW 3: WindowEffects.Play must propagate OffFadeOut onto spawned EffectInstance ---
        if (effects.Get(offFadeXml) != null)
        {
            var we = new WindowEffects(packs, builder.Spec);
            AddChild(we);
            var weActor = new Node3D { Name = "WeActor" };
            weActor.SetMeta(EffectAttach.PlainNodeMeta, true);
            AddChild(weActor);
            int hw = we.SpawnOn(offFadeXml, weActor, 1);
            Check(hw != 0, "LOW3: WindowEffects.SpawnOn failed for offFadeOut xml");
            var weFx = FindEffects(we).Concat(FindEffects(weActor)).FirstOrDefault();
            Check(weFx != null, "LOW3: no EffectInstance found for WindowEffects offFadeOut spawn");
            if (weFx != null)
            {
                Check(weFx.OffFadeOut, "LOW3: WindowEffects.Play did not propagate OffFadeOut=true");
                we.FadeOut(hw, fadeSec);
                Check(!weFx.IsFading && weFx.FadeScale == 1f,
                    $"LOW3: WindowEffects.FadeOut started fade despite offFadeOut=1 (IsFading={weFx.IsFading}, FadeScale={weFx.FadeScale})");
            }
            we.QueueFree();
            weActor.QueueFree();
            await WaitFrames(2);
        }
    }
}
