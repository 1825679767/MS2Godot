using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.World;

namespace Ms2Godot.World;

/// <summary>
/// WorldService::FadeEntity (@0x141bd8e30, worldservice_1.cpp:8393-8424) for the field's trigger meshes, called by
/// TriggerObjectMesh::vfunc_2 (triggeractioncli.cpp:651) with the event's Fade times 0.1 seconds. Showing makes a
/// CEntityShower (alpha 0 to 1) unless one runs for the entity; hiding a CEntityHider (1 to 0) unless one runs.
/// FUN_141bd8860 (worldservice_1.cpp:8299-8330) and FUN_141bd8ae0 (:8346-8388) start it: a running fade the other way is
/// dropped and its alpha becomes the new one's start (CEntityShower::SetAlpha, alphaanimation.cpp:660, sets the
/// interpolator's from). WorldService's tick (worldservice_1.cpp:9633-9646) runs the hiders, then the showers;
/// CEntityShower::vfunc_2 / CEntityHider::vfunc_2 (alphaanimation.cpp:627-657, 674-699) take the alpha from a
/// TLinearInterpolator (elapsed += delta; past the duration the end value, alphaanimation.h:108-118), set it on the scene
/// graph (SetNodeAlpha: the material alpha times it, blending on) and finish once the game time is past the start plus
/// the duration, after setting that frame's alpha. Here a fading mesh's drawn instances leave their MultiMesh and draw
/// alone with a blended copy of their material whose material alpha is the mesh's own times the fade (no vertex colour
/// swap and no alpha test change, which SetNodeAlpha does not make); a finished hider leaves every instance hidden
/// (zero basis), a finished shower puts every instance back. A trigger object drawn as an animated prop (world/FieldProps,
/// FieldTriggers.UseProps) fades the same way: each of its prop meshes draws with that blended copy as its material override
/// while the fade runs, a shower shows the prop's node at its start and a finished hider hides it, as SetNodeAlpha walks
/// the entity's scene graph whatever draws it. A mesh whose material has an NiAlphaController of its own is left as it is
/// (HasAlphaControllerProperty, alphaanimation.cpp:412-424, used at :497: no alpha, no blending set; the same for a node flagged
/// 0x400, :391-395): it draws with its own material through the whole fade and goes, or stays, with the fade's end. A heat
/// haze (a shimmer mesh) does the same on the shimmer's layer; the one that has no such controller takes the fade there.
/// The node ticks only while a fade runs.
/// STILL-OPEN: the start gates read property 0xa0b6b179 (set while the entity is out of its instancing) and the
/// instancing's hidden state (0x23f9860e, HardwareInstancingService); here a hide starts only on a shown mesh and a show
/// only on a hidden one, so a show of a shown mesh does not fade it in again from 0. The blend mode of a mesh with
/// blending off whose NiAlphaProperty's destination is ONE (SetNodeAlpha only turns blending on) follows
/// ModelBuilder.FadeMaterial's choice.
/// </summary>
public sealed partial class TriggerFade : Node
{
    /// <summary>The name of a fading draw's own node.</summary>
    public const string CopyName = "trigger_fade";
    static readonly StringName ReceiveParam = "ms2_receive";
    static readonly StringName LightOffParam = "ms2_light_off";
    static readonly Basis Zero = new(Vector3.Zero, Vector3.Zero, Vector3.Zero);

    /// <summary>
    /// One trigger mesh: every instance with its own transform (drawn and shadow), the drawn ones a fade draws alone, and
    /// whether it is shown (the entity's state, as the client keeps it on the entity rather than reading its instances).
    /// </summary>
    public sealed class Target
    {
        public readonly List<(MultiMesh Mm, int Index, Transform3D Xf)> All = new();
        public readonly List<FieldBuilder.FadeDraw> Draws = new();
        /// <summary>The entity's attached effects (FieldTriggers.BindAttached): children of its scene root, shown with it.</summary>
        public readonly List<Node3D> Attached = new();
        public bool Shown = true;
        /// <summary>The prop draw of an object FieldProps draws (null: drawn by <see cref="All"/>): a switch shows or hides its
        /// node, a fade overrides its meshes' materials.</summary>
        public FieldProps Props;
        public FieldEntity PropEntity;
        /// <summary>The instancing whose shared particle systems the entity draws as copy <see cref="Copy"/>
        /// (FieldTriggers.BindInstancedParticles; null: none). A hide's start and a show's end take the copy out and put it
        /// back (EntityInstancing::HideEntity / ShowEntity).</summary>
        public FieldInstancedParticles Batch;
        public int Copy;
        /// <summary>The last mesh record stopped the entity's own controllers at time 0 (TriggerObjectMesh::vfunc_2,
        /// triggeractioncli.cpp:643-686; FieldTriggers.Animate): a fade's copies stand there and its effects do not run.</summary>
        public bool Stopped;
        /// <summary><see cref="All"/> and <see cref="Draws"/> are the stopped draws' (world/TriggerMeshAnimation).</summary>
        public bool InStopped;

        /// <summary>The entity's effects drawn or not; those of a stopped entity stand as they are.</summary>
        internal void ShowEffects(bool show)
        {
            foreach (var fx in Attached)
            {
                if (fx is Net.EffectInstance ei) ei.Stopped = Stopped;   // kept when its range from the camera shows it again
                FieldEffects.Show(fx, show);
            }
        }
    }

    /// <summary>A fading draw: a MultiMesh instance's own copy (<see cref="Draw"/>), or a prop mesh whose material it overrides.</summary>
    sealed class Part
    {
        public FieldBuilder.FadeDraw Draw; public MultiMeshInstance3D Node; public ModelMesh Model;
        /// <summary>The blended copy the fade weakens; null: the mesh keeps its own material (<see cref="KeepsAlpha"/>).</summary>
        public ShaderMaterial Mat;
        public MeshInstance3D Prop; public Material Was;
        public GeometryInstance3D.ShadowCastingSetting WasShadow;
        /// <summary>The copy's transform as last written (one-instance copies are never read back).</summary>
        public Transform3D Xf;
        /// <summary><see cref="Was"/> is a camera fade's shell (world/FieldFade).</summary>
        public bool WasShell;

        /// <summary>The fade's draw goes: the copy is freed, or the prop mesh's override and shadow mode are put back (unless replaced since).
        /// A camera fade's shell goes back only while that fade still holds the mesh, which then takes it off itself; one
        /// it has let go meanwhile would stay on for good, so the mesh gets no override.</summary>
        public void Free()
        {
            if (Node != null) Node.QueueFree();
            else if (GodotObject.IsInstanceValid(Prop))
            {
                Prop.CastShadow = WasShadow;
                CastChanged?.Invoke(Prop);
                if (Mat != null && Prop.MaterialOverride == Mat)
                    Prop.MaterialOverride = WasShell && !ModelBuilder.IsFadeShell(Was) ? null : Was;
            }
        }
    }

    sealed class Run
    {
        public Target Target;
        public float Alpha, From, To, Duration, Elapsed, End;
        public readonly List<Part> Parts = new();

        /// <summary>TLinearInterpolator&lt;float&gt;::Get (alphaanimation.h:108-118).</summary>
        public float Get(float delta)
        {
            Elapsed += delta;
            if (Elapsed >= Duration) return To;      // also a fade of no time at no time (0 / 0)
            float ratio = Elapsed / Duration;
            return From * (1f - ratio) + To * ratio;
        }
    }

    readonly Dictionary<int, Run> showers = new(), hiders = new();
    readonly List<int> done = new();
    float clock;

    public TriggerFade()
    {
        Name = "TriggerFade";
        SetProcess(false);
    }

    /// <summary>Whether a fade runs for the object.</summary>
    public bool Fading(int id) => showers.ContainsKey(id) || hiders.ContainsKey(id);

    /// <summary>Shows or hides every instance of the mesh at once: its own transform, or a zero basis.</summary>
    public static void Switch(Target t, bool show)
    {
        foreach (var (mm, i, xf) in t.All) Place(mm, i, xf, show);
        t.Props?.SetShown(t.PropEntity, show);
        foreach (var fx in t.Attached)
        {
            if (fx is Net.EffectInstance ei && GodotObject.IsInstanceValid(ei)) ei.ExternalAlpha = show ? 1f : 0f;
        }
        t.ShowEffects(show);
        t.Batch?.Set(t.Copy, show);
        t.Shown = show;
    }

    /// <summary>One instance drawn at its transform, or hidden (a zero basis): <see cref="Switch"/>'s and TriggerMeshAnimation's write.</summary>
    internal static void Place(MultiMesh mm, int i, in Transform3D xf, bool show)
    {
        InstanceRows.SetTransform(mm, i, show ? xf : new Transform3D(Zero, xf.Origin));
        var set = hidden.GetOrCreateValue(mm);
        if (show) set.Remove(i); else set.Add(i);
        Switched?.Invoke(mm, i);
    }

    /// <summary>The target's controllers stopped or started (<see cref="Target.Stopped"/>) while a fade may run for it: the
    /// fade's copies follow.</summary>
    public void SetStopped(int id, Target t)
    {
        Run run = showers.TryGetValue(id, out var a) ? a : hiders.TryGetValue(id, out var b) ? b : null;
        if (run == null) return;
        foreach (var p in run.Parts)
            if (p.Mat != null) { if (p.Model.HasOwnControllers) ModelBuilder.SetStopped(p.Mat, p.Model, t.Stopped); }
            else if (p.Draw != null) p.Node.Multimesh.Mesh = p.Draw.Mm.Mesh;   // the draw moved to its batch's stopped or running mesh
        SetAlpha(run);
    }

    /// <summary>
    /// Raised for each instance a <see cref="Switch"/> or a fade's start sets. The camera fade (world/FieldFade) holding the
    /// instance in a copy of its own drops that copy, without putting its transform back: the switch decided what the instance
    /// draws (else a hidden prop kept its faded copy, and a shown one drew in both).
    /// </summary>
    public static event Action<MultiMesh, int> Switched;

    /// <summary>
    /// Raised for a prop mesh whose cast a fade took, or gave back at its end: the shadow-only copy a camera fade
    /// (world/FieldFade) holds of it follows, else a prop a trigger hides kept its shadow through the whole fade.
    /// </summary>
    public static event Action<MeshInstance3D> CastChanged;

    // the instances a switch left hidden, by MultiMesh: what the slot holds without reading it back from the renderer (the
    // headless one keeps no instance transforms)
    static readonly ConditionalWeakTable<MultiMesh, HashSet<int>> hidden = new();

    /// <summary>Whether a <see cref="Switch"/> left the instance hidden.</summary>
    public static bool Hidden(MultiMesh mm, int index) => mm != null && hidden.TryGetValue(mm, out var set) && set.Contains(index);

    /// <summary>FadeEntity: true when a fade starts.</summary>
    public bool FadeEntity(int id, Target t, bool show, float fade)
    {
        var mine = show ? showers : hiders;
        var other = show ? hiders : showers;
        if (mine.ContainsKey(id)) return false;
        var run = new Run { Target = t, From = show ? 0f : 1f, To = show ? 1f : 0f, Duration = fade, End = clock + fade };
        run.Alpha = run.From;
        if (other.Remove(id, out var was))
        {
            run.From = run.Alpha = was.Alpha;     // CEntityShower::SetAlpha(the other's GetAlpha)
            run.Parts.AddRange(was.Parts);
        }
        else if (t.Shown != show)
        {
            Begin(run);
            // a hide's start takes the entity out of its instancing (WorldService, worldservice_1.cpp:8377-8379); a show
            // puts it back only at its end (CEntityShower::vfunc_2, alphaanimation.cpp:640, through Switch)
            if (!show) t.Batch?.Set(t.Copy, false);
            // SetNodeAlpha runs over the whole scene graph, attached effects included: show at fade start and ramp their ExternalAlpha
            if (show) t.ShowEffects(true);
        }
        else return false;
        mine[id] = run;
        SetProcess(true);
        return true;
    }

    /// <summary>
    /// The target's transforms in <see cref="Target.All"/> changed (a moving breakable, world/FieldBreakables): each instance is
    /// written again as it stands, and a running fade's copy of it goes to the new place while the instance stays hidden.
    /// </summary>
    public void Moved(int id, Target t)
    {
        foreach (var (mm, i, xf) in t.All) Place(id, t, mm, i, xf);
    }

    /// <summary>
    /// One of the target's instances drawn at <paramref name="xf"/> (a vibrate object's pose, world/FieldVibrateDraws, whose
    /// <see cref="Target.All"/> stays the rest): a running fade's copy of it goes there while the instance stays hidden, else
    /// the instance goes there when the target is shown.
    /// </summary>
    public void Place(int id, Target t, MultiMesh mm, int index, Transform3D xf)
    {
        var copy = CopyOf(id, mm, index);
        if (copy != null) { copy.Xf = xf; copy.Node.Multimesh.SetInstanceTransform(0, xf); }
        InstanceRows.SetTransform(mm, index, t.Shown && !Fading(id) ? xf : new Transform3D(Zero, xf.Origin));
    }

    /// <summary>Where a running fade draws its copy of the instance (null: no fade copies it).</summary>
    public Transform3D? CopyAt(int id, MultiMesh mm, int index) => CopyOf(id, mm, index)?.Xf;

    Part CopyOf(int id, MultiMesh mm, int index)
    {
        Run run = showers.TryGetValue(id, out var a) ? a : hiders.TryGetValue(id, out var b) ? b : null;
        if (run == null) return null;
        foreach (var p in run.Parts) if (p.Draw != null && p.Draw.Mm == mm && p.Draw.Index == index) return p;
        return null;
    }

    /// <summary>Drops any fade of the object and shows or hides it at once (a breakable's state change, world/FieldBreakables).</summary>
    public void Stop(int id, Target t, bool show)
    {
        if (showers.Remove(id, out var a)) foreach (var p in a.Parts) p.Free();
        if (hiders.Remove(id, out var b)) foreach (var p in b.Parts) p.Free();
        Switch(t, show);
    }

    /// <summary>SetNodeAlpha skips the mesh: its material's alpha is driven by its own controller, or its node is a particle
    /// system's (alphaanimation.cpp:491, :497).</summary>
    static bool KeepsAlpha(ModelMesh m) => m.HasAlphaController || (m.Flags & 0x400) != 0;

    void Begin(Run run)
    {
        foreach (var d in run.Target.Draws)
        {
            var mesh = d.Mm.Mesh;
            var colour = (ShaderMaterial)mesh.SurfaceGetMaterial(0);
            if (colour.NextPass is ShaderMaterial next && colour.Shader != next.Shader) colour = next;   // a fluid shell's colour pass
            // a haze is drawn by the shimmer pass alone: the fade is in its own form's material alpha
            var mat = KeepsAlpha(d.Mesh) ? null : d.Haze ? MaterialCopy.Of(colour) : ModelBuilder.FadeMaterial(colour, d.Mesh);
            if (!d.Haze) mat?.SetShaderParameter(ShaderParam.FadeVcSwap, false);
            if (mat != null && run.Target.Stopped && d.Mesh.HasOwnControllers) ModelBuilder.SetStopped(mat, d.Mesh, true);
            Transform3D xf = default;
            foreach (var (mm, i, x) in run.Target.All) if (mm == d.Mm && i == d.Index) { xf = x; break; }
            var one = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = mesh, InstanceCount = 1 };
            one.SetInstanceTransform(0, xf);
            one.SetInstanceColor(0, InstanceRows.Color(d.Mm, d.Index));
            var node = new MultiMeshInstance3D { Name = CopyName, Multimesh = one, Layers = 1u | Field.KeyLit(d.Mesh), MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            if (d.NotReceiving) node.SetInstanceShaderParameter(ReceiveParam, 0f);
            if (d.LightOff != 0) node.SetInstanceShaderParameter(LightOffParam, (float)d.LightOff);   // nor the lights its draw does not take (as FieldFade's copy)
            if (d.Haze) node.Layers = Field.ShimmerLayer;
            d.Parent.AddChild(node, forceReadableName: true);   // the name stays findable beside its siblings
            if (d.Haze) ShimmerPass.Watch(node, new Transform3D(xf.Basis, xf.Origin) * mesh.GetAabb(), new[] { xf.Origin });
            var part = new Part { Draw = d, Node = node, Mat = mat, Model = d.Mesh, Xf = xf };
            run.Parts.Add(part);
        }
        // Drop both drawn and shadow-only instances from their MultiMeshes while fading so the fading mesh casts no shadow
        foreach (var (mm, i, xf) in run.Target.All)
        {
            InstanceRows.SetTransform(mm, i, new Transform3D(Zero, xf.Origin));
            Switched?.Invoke(mm, i);
        }
        if (run.Target.Props != null) BeginProp(run);
        SetAlpha(run);
    }

    /// <summary>
    /// A prop-drawn target's meshes take the blended copy as their material override (as FieldFade fades a prop mesh), its
    /// node shown first when the fade shows it. A prop not built yet has no meshes: its fade only switches at the end.
    /// </summary>
    static void BeginProp(Run run)
    {
        var t = run.Target;
        if (run.To > 0f) t.Props.SetShown(t.PropEntity, true);
        foreach (var pm in t.Props.MeshesOf(t.PropEntity))
        {
            // left as it is; hidden with the prop's node at the fade's end, its shadow gone from the start as the others'
            if (GodotObject.IsInstanceValid(pm.Node) && KeepsAlpha(pm.Mesh))
            {
                run.Parts.Add(new Part { Model = pm.Mesh, Prop = pm.Node, WasShadow = pm.Node.CastShadow });
                pm.Node.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                CastChanged?.Invoke(pm.Node);
                continue;
            }
            if (!GodotObject.IsInstanceValid(pm.Node) || pm.Node.Mesh?.SurfaceGetMaterial(0) is not ShaderMaterial colour) continue;
            if (colour.NextPass is ShaderMaterial next && colour.Shader != next.Shader) colour = next;
            var mat = ModelBuilder.FadeMaterial(colour, pm.Mesh);
            mat.SetShaderParameter(ShaderParam.FadeVcSwap, false);
            if (t.Stopped && pm.Mesh.HasOwnControllers) ModelBuilder.SetStopped(mat, pm.Mesh, true);
            // a camera fade's shell (world/FieldFade) goes back at the end only if that fade still holds the mesh (Part.Free)
            var was = pm.Node.MaterialOverride;
            run.Parts.Add(new Part { Mat = mat, Model = pm.Mesh, Prop = pm.Node, Was = was, WasShadow = pm.Node.CastShadow, WasShell = ModelBuilder.IsFadeShell(was) });
            pm.Node.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            pm.Node.MaterialOverride = mat;
            CastChanged?.Invoke(pm.Node);
        }
    }

    static void SetAlpha(Run run)
    {
        foreach (var p in run.Parts) p.Mat?.SetShaderParameter(p.Draw is { Haze: true } ? ShaderParam.MatAlpha : ShaderParam.FadeAlpha, (run.Target.Stopped ? p.Model.AlphaAtStart : p.Model.MaterialAlpha) * run.Alpha);
        foreach (var fx in run.Target.Attached)
            if (fx is Net.EffectInstance ei && GodotObject.IsInstanceValid(ei)) ei.ExternalAlpha = run.Alpha;
    }

    public override void _ExitTree()
    {
        foreach (var run in showers.Values) CleanupRun(run);
        foreach (var run in hiders.Values) CleanupRun(run);
        showers.Clear();
        hiders.Clear();
        SetProcess(false);
    }

    static void CleanupRun(Run run)
    {
        foreach (var p in run.Parts) p.Free();
        foreach (var fx in run.Target.Attached)
            if (fx is Net.EffectInstance ei && GodotObject.IsInstanceValid(ei)) ei.ExternalAlpha = 1f;
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        clock += dt;
        Tick(hiders, dt, false);
        Tick(showers, dt, true);
        if (showers.Count == 0 && hiders.Count == 0) SetProcess(false);
    }

    void Tick(Dictionary<int, Run> runs, float dt, bool show)
    {
        done.Clear();
        foreach (var (id, run) in runs)
        {
            run.Alpha = run.Get(dt);
            SetAlpha(run);
            if (clock > run.End) done.Add(id);
        }
        foreach (int id in done)
        {
            runs.Remove(id, out var run);
            Switch(run.Target, show);
            foreach (var p in run.Parts) p.Free();
        }
    }
}
