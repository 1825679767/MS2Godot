using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2Godot.Net;

namespace Ms2Godot;

public partial class Field
{
    /// <summary>
    /// The path tracer's lights of glowing skill and attack effects (our own option, Settings.PtEffectGlow; the rule is
    /// Ms2.Formats.World.EffectGlow, the sampling EffectInstance.Glow): turned on as the driver lights the field, stepped every
    /// traced frame with the room the tracer's light buffer has left beside the sun, the field's and effect lights, the lamps and
    /// the own light, and off at <see cref="Restore"/>. Its lights are a pool of <see cref="EffectGlow.Cap"/> omni lights under
    /// the driver's lights node, each made the first time it is needed, then moved, set and hidden. With the option off nothing
    /// is made and no step runs.
    /// </summary>
    sealed partial class PtDriver : EffectGlow.ISink
    {
        readonly OmniLight3D[] glowNodes = new OmniLight3D[EffectGlow.Cap];
        bool glowOn;
        static readonly StringName GlowShadowRenderers = "shadow_renderers";
        const int GlowShadowPathTracer = 2;

        void GlowStart()
        {
            if (glowOn || !Settings.PtEffectGlow) return;
            glowOn = true;
            EffectInstance.GlowPacks = field.Packs;
            EffectInstance.Glowing.On = true;
            // the effects already playing (they entered the tree before the tracer lit the field) join as they are next played
        }

        void GlowFrame()
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            int others = 1;   // the sun
            foreach (var n in lightCopies.Nodes) if (n != null && n.Visible) others++;
            if (lampNodes != null) foreach (var n in lampNodes) if (n != null && n.Visible) others++;
            if (own != null && own.Visible) others++;
            var cam = field.camera.GlobalPosition;
            int budget = EffectInstance.GlowLightsHidden ? 0 : EffectGlow.Budget(others);
            EffectInstance.Glowing.Frame(this, new Vec3(cam.X, cam.Y, cam.Z), budget, FieldLights.WorldUnit);
            EffectInstance.GlowTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
        }

        void GlowStop()
        {
            if (!glowOn) return;
            glowOn = false;
            EffectInstance.Glowing.Clear(this);
            EffectInstance.Glowing.Forget();
            EffectInstance.GlowPacks = null;
            System.Array.Clear(glowNodes);   // freed with the lights node
        }

        void EffectGlow.ISink.Make(int slot)
        {
            if (lights == null) field.AddChild(lights = new Node3D { Name = "PathTracedLights" });
            var o = new OmniLight3D { Name = "EffectGlow" + slot, OmniAttenuation = 2f, ShadowEnabled = true, Visible = false };
            o.Set(GlowShadowRenderers, GlowShadowPathTracer);
            lights.AddChild(o);
            glowNodes[slot] = o;
        }

        void EffectGlow.ISink.Show(int slot, in EffectGlow.Light l)
        {
            var o = glowNodes[slot];
            if (o == null) return;
            o.GlobalPosition = new Vector3((float)l.At.X, (float)l.At.Y, (float)l.At.Z);
            o.LightColor = new Color(l.R, l.G, l.B).LinearToSrgb();
            o.LightEnergy = l.Energy;
            o.OmniRange = l.Range;
            o.LightSize = l.Size;
            o.Visible = true;
        }

        void EffectGlow.ISink.Hide(int slot)
        {
            var o = glowNodes[slot];
            if (o != null) o.Visible = false;
        }
    }
}
