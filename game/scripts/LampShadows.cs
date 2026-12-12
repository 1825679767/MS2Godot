using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.World;

namespace Ms2Godot;

/// <summary>
/// The raster's lamp shadows (our addition; the client has no night): the few grid lamps (<see cref="LampGrid"/>) that light
/// the camera's target most (<see cref="LampShadowSlots"/>, at most <see cref="Settings.LampShadows"/>) each get an engine
/// omni light with a shadow map, at the lamp and to its reach. field_lit.gdshader's light() reads the lamp and the slot's
/// fade from the light's colour and takes the shadowed share off that lamp's grid light (ms2_lamps.gdshaderinc), so a wall
/// or a signal's housing between it and a surface shades the surface as the path tracer's lamps do. The other lamps stay
/// unshadowed. The engine's own light from these omnis is not used (no other field shader reads non-directional lights).
/// <para>The lamps' own models (FieldBuilder.OwnShadowFree, left off <see cref="StaticLayer"/>) cast none: the grid light already
/// holds their shut-in (LampGrid.Sight), which the light() keeps; a cycling object's housing casts, its light standing at the
/// lens outside it. Off by day (no lamp light), under the path tracer and with no shadow casters built: then every light
/// hides and no map renders.</para>
/// </summary>
public sealed partial class LampShadows : Node3D
{
    /// <summary>The render layer bit of the field's static batches (FieldBuilder's drawn copies and their shadow casters),
    /// the only geometry the lamp omnis light and take shadows from. The engine redraws an omni's shadow map in any frame a
    /// shadow caster it lights moves (RendererSceneCull::_update_instance marks the light dirty for each caster paired by
    /// its cull mask), so a character, an NPC or an animated prop under a lamp would redraw all six cube faces every frame;
    /// with only static casters paired, the maps render once and stay until a slot changes lamp.</summary>
    public const uint StaticLayer = 1u << 14;

    /// <summary>The static batches' layers: the cameras' default layer and <see cref="StaticLayer"/>.</summary>
    public const uint StaticLayers = 1u | StaticLayer;

    /// <summary>The omni lights' energy: any, as light() reads only the colour's ratios; small, so a shader with the
    /// engine's own lighting (none in the field) would gain next to nothing.</summary>
    const float Energy = 0.05f;

    readonly Field field;
    readonly LampGrid grid;
    readonly LampShadowSlots slots;
    readonly OmniLight3D[] lights;
    readonly int[] shownLamp;
    readonly float[] shownFade;
    readonly Vec3[] shownAt;
    readonly bool[] shown;

    public LampShadows(Field field, LampGrid grid, int cap)
    {
        this.field = field;
        this.grid = grid;
        slots = new LampShadowSlots(cap);
        lights = new OmniLight3D[slots.Cap];
        shownLamp = new int[slots.Cap];
        shownFade = new float[slots.Cap];
        shownAt = new Vec3[slots.Cap];
        shown = new bool[slots.Cap];
        for (int k = 0; k < slots.Cap; k++)
        {
            lights[k] = new OmniLight3D
            {
                Name = $"LampShadow{k}",
                Visible = false,
                LightEnergy = Energy,
                LightSpecular = 0f,
                LightIndirectEnergy = 0f,
                LightVolumetricFogEnergy = 0f,
                LightBakeMode = Light3D.BakeMode.Disabled,
                OmniAttenuation = 0f,
                OmniShadowMode = OmniLight3D.ShadowMode.Cube,
                ShadowEnabled = true,
                LightCullMask = StaticLayer,
                ShadowCasterMask = StaticLayer,
            };
            shownLamp[k] = -1;
            AddChild(lights[k]);
        }
    }

    /// <summary>The colour that codes lamp <paramref name="id"/> at fade <paramref name="fade"/> for light()
    /// (<see cref="LampShadowSlots.Code"/>), written as the sRGB colour the engine turns back into it.</summary>
    static Color Code(int id, float fade)
    {
        var (r, g, b) = LampShadowSlots.Code(id, fade);
        return new Color(r, g, b).LinearToSrgb();
    }

    public override void _Process(double delta)
    {
        // the focus: the camera's target, else the camera (a scripted shot with no own character)
        Vector3? focus = field.CameraTarget ?? GetViewport().GetCamera3D()?.GlobalPosition;
        if (FieldLights.LampDim <= 0f || field.PathTraced || focus is not Vector3 g)
        {
            slots.Clear();
            for (int k = 0; k < lights.Length; k++) { Show(k, false); shownLamp[k] = -1; }
            return;
        }
        slots.Step(grid.Lights, new Vec3(g.X, g.Y, g.Z), (float)delta);
        for (int k = 0; k < lights.Length; k++)
        {
            int id = slots.Lamp[k];
            if (id < 0 || id >= grid.Lights.Count) { Show(k, false); shownLamp[k] = -1; continue; }
            var l = grid.Lights[id];
            var node = lights[k];
            if (shownLamp[k] != id || shownAt[k] != l.At)
            {
                node.Position = new Vector3((float)l.At.X, (float)l.At.Y, (float)l.At.Z);
                node.OmniRange = l.Range;
                shownAt[k] = l.At;
            }
            float fade = slots.Fade[k];
            if (shownLamp[k] != id || shownFade[k] != fade)
            {
                node.LightColor = Code(id, fade);
                shownLamp[k] = id;
                shownFade[k] = fade;
            }
            Show(k, true);
        }
    }

    void Show(int k, bool on)
    {
        if (shown[k] == on) return;
        shown[k] = on;
        lights[k].Visible = on;
    }
}
