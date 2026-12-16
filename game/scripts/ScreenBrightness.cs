using Godot;
using Ms2.Formats.Options;

namespace Ms2Godot;

/// <summary>
/// The graphic option's brightness on the whole screen (autoload), as the client's gamma ramp: SetBrightness
/// (@0x14125e5c0, gameoptionstruct.cpp:2141-2177) sets output = clamp(input + n) on every channel of the display, UI included
/// (<see cref="GraphicBrightness"/>). In SDR, a full-screen canvas layer above everything adds (n - 1) / 255 to every channel
/// with additive (n above 1) or subtractive (n below 1) blend, so the image is untouched at the option's default of 1 (the
/// layer is hidden then, no draw cost). Under HDR 2D (<see cref="HdrOutput.Hdr2DActive"/>), hardware blend_sub would write
/// negative values into RGBA16F and linear blend_add would over-brighten, so an opaque screen-reading pass applies the exact
/// sRGB offset to the [0, 1] SDR range while clamping >= 0 and preserving > 1.0 HDR highlight excess.
/// Only screen mode 0 (full screen, the client's exclusive device, where its ramp acts) shows the shift;
/// window and full window are the identity (<see cref="GraphicBrightness.Effective"/>). The client applies it once
/// at start-up; the value is read from the options every frame, so a changed file value or option shows at once.
/// </summary>
public partial class ScreenBrightness : CanvasLayer
{
    /// <summary>Above every other canvas layer (the engine's maximum), so the shift covers the UI, tooltips and cursor layers.</summary>
    public const int TopLayer = 128;

    const string Code = @"shader_type canvas_item;
render_mode blend_add, unshaded;
uniform float amount : hint_range(0.0, 1.0) = 0.0;
void fragment() { COLOR = vec4(vec3(amount), 1.0); }
";
    const string CodeSub = @"shader_type canvas_item;
render_mode blend_sub, unshaded;
uniform float amount : hint_range(0.0, 1.0) = 0.0;
void fragment() { COLOR = vec4(vec3(amount), 1.0); }
";
    const string CodeHdr = @"shader_type canvas_item;
render_mode blend_mix, unshaded;
uniform sampler2D screen_tex : hint_screen_texture, filter_nearest;
uniform float shift = 0.0;
vec3 sb_to_srgb(vec3 x) { x = max(x, vec3(0.0)); return mix(x * 12.92, 1.055 * pow(x, vec3(1.0 / 2.4)) - 0.055, step(vec3(0.0031308), x)); }
vec3 sb_to_lin(vec3 x) { x = max(x, vec3(0.0)); return mix(x / 12.92, pow((x + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), x)); }
void fragment() {
	vec3 c = max(texture(screen_tex, SCREEN_UV).rgb, vec3(0.0));
	vec3 sdr = sb_to_lin(clamp(sb_to_srgb(min(c, vec3(1.0))) + vec3(shift), 0.0, 1.0));
	vec3 ex = max(c - vec3(1.0), vec3(0.0));
	// When darkening (shift < 0), scale HDR excess down proportionally; never produce negative linear RGB.
	float ex_scale = shift < 0.0 ? max(1.0 + shift, 0.0) : 1.0;
	COLOR = vec4(max(sdr + ex * ex_scale, vec3(0.0)), 1.0);
}
";

    /// <summary>Every form of this class's shader, for the compile check.</summary>
    internal static System.Collections.Generic.IEnumerable<(string Name, string Code)> ShaderForms()
    {
        yield return ("ScreenBrightness.add", Code);
        yield return ("ScreenBrightness.sub", CodeSub);
        yield return ("ScreenBrightness.hdr", CodeHdr);
    }

    static readonly StringName AmountParam = new("amount");
    static readonly StringName ShiftParam = new("shift");

    ColorRect rect;
    ShaderMaterial add, sub, hdr;
    int shown = GraphicBrightness.Baseline;
    bool shownHdr2D;

    /// <summary>The shift now drawn, from the option's value (0 when hidden).</summary>
    public float Shift { get; private set; }

    /// <summary>Builds a ShaderMaterial using the HDR-2D-safe screen-shift shader (for verification checks).</summary>
    internal static ShaderMaterial CreateHdrMaterial(float shift)
    {
        var mat = new ShaderMaterial { Shader = new Shader { Code = CodeHdr } };
        mat.SetShaderParameter(ShiftParam, shift);
        return mat;
    }

    public override void _Ready()
    {
        Layer = TopLayer;
        ProcessMode = ProcessModeEnum.Always;
        if (DisplayServer.GetName() == "headless") { SetProcess(false); return; }
        add = new ShaderMaterial { Shader = new Shader { Code = Code } };
        sub = new ShaderMaterial { Shader = new Shader { Code = CodeSub } };
        hdr = new ShaderMaterial { Shader = new Shader { Code = CodeHdr } };
        rect = new ColorRect { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false, Color = Colors.White };
        rect.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(rect);
    }

    public override void _Process(double delta)
    {
        if (!GameOptions.IsLoaded) return;   // the options read at the flow's start-up; no early load from here
        var g = GameOptions.Current.GraphicOption;
        Apply(GraphicBrightness.Effective(g.ScreenMode, g.Brightness));
    }

    /// <summary>Shows the shift of brightness <paramref name="n"/> (the client's SetBrightness value).</summary>
    public void Apply(int n)
    {
        bool useHdr = HdrOutput.Hdr2DActive;
        if (n == shown && useHdr == shownHdr2D && rect != null) return;
        shown = n;
        shownHdr2D = useHdr;
        Shift = GraphicBrightness.Offset(n);
        if (rect == null) return;
        float a = Mathf.Min(Mathf.Abs(Shift), 1f);
        rect.Visible = a > 0f;
        if (a <= 0f) return;
        if (useHdr)
        {
            hdr.SetShaderParameter(ShiftParam, Mathf.Clamp(Shift, -1f, 1f));
            rect.Material = hdr;
        }
        else
        {
            var m = Shift > 0f ? add : sub;
            m.SetShaderParameter(AmountParam, a);
            rect.Material = m;
        }
    }
}
