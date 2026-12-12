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

    /// <summary>The shadow atlas quadrants' subdivision while the lamp shadows live: four slots in each, so each quadrant
    /// holds <see cref="OmnisPerQuadrant"/> omnis (an omni takes two neighbouring slots) and the four hold
    /// <see cref="Settings.MaxLampShadows"/>, all in slots of one size. With the engine's default quadrants (4, 4, 16 and 64
    /// slots) only four omnis fit the largest size their screen coverage asks for (LightStorage::shadow_atlas_update_light),
    /// and a fifth takes the slots of one not yet drawn this pass whenever the 500 ms realloc tolerance has passed, that one
    /// then another's: every move redraws both cube maps. With one size every light keeps the slot it got.</summary>
    const Viewport.PositionalShadowAtlasQuadrantSubdiv AtlasQuadrant = Viewport.PositionalShadowAtlasQuadrantSubdiv.Subdiv4;

    /// <summary>The omnis one <see cref="AtlasQuadrant"/> quadrant holds.</summary>
    public const int OmnisPerQuadrant = 2;

    readonly Viewport.PositionalShadowAtlasQuadrantSubdiv[] atlasBefore = new Viewport.PositionalShadowAtlasQuadrantSubdiv[4];
    Viewport atlasOf;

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

    public override void _EnterTree()
    {
        // the viewport the field renders in: its quadrants in one size while the maps live, as they were once they go
        InTree = true;
        var vp = atlasOf = GetViewport();
        for (int q = 0; q < 4; q++) atlasBefore[q] = vp.GetPositionalShadowAtlasQuadrantSubdiv(q);
        for (int q = 0; q < 4; q++) vp.SetPositionalShadowAtlasQuadrantSubdiv(q, AtlasQuadrant);
    }

    public override void _ExitTree()
    {
        InTree = false;
        ModelBuilder.LampShadowForm = false;
        ModelBuilder.StepLampShadowForm(int.MaxValue);
        if (atlasOf == null) return;
        if (GodotObject.IsInstanceValid(atlasOf))
            for (int q = 0; q < 4; q++) atlasOf.SetPositionalShadowAtlasQuadrantSubdiv(q, atlasBefore[q]);
        atlasOf = null;
    }

    /// <summary>The colour that codes lamp <paramref name="id"/> at fade <paramref name="fade"/> for light()
    /// (<see cref="LampShadowSlots.Code"/>), written as the sRGB colour the engine turns back into it.</summary>
    static Color Code(int id, float fade)
    {
        var (r, g, b) = LampShadowSlots.Code(id, fade);
        return new Color(r, g, b).LinearToSrgb();
    }

    /// <summary>The field materials moved to the other form per frame while the lamps are faint or out
    /// (<see cref="ModelBuilder.StepLampShadowForm"/>; all ~300 of Kerning in one frame held it ~25 ms), and the lamp
    /// strength (ms2_lamp_dim) above which the rest move at once.</summary>
    const int FormStep = 8;
    const float FaintLamps = 0.02f;

    /// <summary>Set by <see cref="PipelineWarmup"/>'s second pass: the field materials hold the lamp-shadow form by day too and
    /// the omnis show at the lamps nearest the focus, so their pipelines compile under the warm-up's cover and not at the first
    /// dusk. <see cref="InTree"/>: a field has lamp shadows (the warm-up's second pass runs only then).</summary>
    internal static bool Warm, InTree;

    public override void _Process(double delta)
    {
        // the focus: the camera's target, else the camera (a scripted shot with no own character)
        Vector3? focus = field.CameraTarget ?? GetViewport().GetCamera3D()?.GlobalPosition;
        // the field materials take the forms with the lamp-shadow term from the first frame the lamps light to the last (not
        // per slot shown: each change moves every field material), a few a frame while the lamps are faint or out (a dusk
        // rises from 0 over minutes); all in one frame once they are lit, the field entered at night or the time set
        bool lampForm = (FieldLights.LampDim > 0f || Warm) && !field.PathTraced;
        ModelBuilder.LampShadowForm = lampForm;
        ModelBuilder.StepLampShadowForm(lampForm && (Warm || FieldLights.LampDim > FaintLamps) ? int.MaxValue : FormStep);
        // the warm-up's pass shows the omnis by day too: their shadow maps' pipelines and the field materials' with
        // positional lights and shadows in view compile under its cover (the materials' light() adds nothing by day)
        if (FieldLights.LampDim <= 0f && !Warm || field.PathTraced || focus is not Vector3 g)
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
