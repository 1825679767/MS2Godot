using Godot;
using Ms2.Formats.Options;

namespace Ms2Godot;

/// <summary>
/// The graphic option's brightness on the whole screen (autoload), as the client's gamma ramp: SetBrightness
/// (@0x14125e5c0, gameoptionstruct.cpp:2141-2177) sets output = clamp(input + n) on every channel of the display, UI included
/// (<see cref="GraphicBrightness"/>). A full-screen canvas layer above everything adds (n - 1) / 255 to every channel with
/// the additive (n above 1) or subtractive (n below 1) blend, so the image is untouched at the option's default of 1 (the layer
/// is hidden then, no draw cost). Only screen mode 0 (full screen, the client's exclusive device, where its ramp acts) shows the shift;
/// window and full window are the identity (<see cref="GraphicBrightness.Effective"/>). Canvas blending works on the display values, as the gamma ramp does. The client applies it once
/// at start-up; the value is read from the options every frame, so a changed file value or option shows at once.
/// </summary>
public partial class ScreenBrightness : CanvasLayer
{
    /// <summary>Above every other canvas layer (the engine's maximum), so the shift covers the UI, tooltips and cursor layers.</summary>
    public const int TopLayer = 128;

    const string Code = @"shader_type canvas_item;
render_mode blend_add, unshaded;
global uniform float ms2_hdr_2d;
uniform float amount : hint_range(0.0, 1.0) = 0.0;
void fragment() { float a = ms2_hdr_2d > 0.5 ? pow(amount, 2.2) : amount; COLOR = vec4(vec3(a), 1.0); }
";
    const string CodeSub = @"shader_type canvas_item;
render_mode blend_sub, unshaded;
global uniform float ms2_hdr_2d;
uniform float amount : hint_range(0.0, 1.0) = 0.0;
void fragment() { float a = ms2_hdr_2d > 0.5 ? pow(amount, 2.2) : amount; COLOR = vec4(vec3(a), 1.0); }
";

    /// <summary>Every form of this class's shader, for the compile check.</summary>
    internal static System.Collections.Generic.IEnumerable<(string Name, string Code)> ShaderForms()
    {
        yield return ("ScreenBrightness.add", Code);
        yield return ("ScreenBrightness.sub", CodeSub);
    }

    static readonly StringName AmountParam = new("amount");

    ColorRect rect;
    ShaderMaterial add, sub;
    int shown = GraphicBrightness.Baseline;

    /// <summary>The shift now drawn, from the option's value (0 when hidden).</summary>
    public float Shift { get; private set; }

    public override void _Ready()
    {
        Layer = TopLayer;
        ProcessMode = ProcessModeEnum.Always;
        if (DisplayServer.GetName() == "headless") { SetProcess(false); return; }
        add = new ShaderMaterial { Shader = new Shader { Code = Code } };
        sub = new ShaderMaterial { Shader = new Shader { Code = CodeSub } };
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
        if (n == shown && rect != null) return;
        shown = n;
        Shift = GraphicBrightness.Offset(n);
        if (rect == null) return;
        float a = Mathf.Min(Mathf.Abs(Shift), 1f);
        rect.Visible = a > 0f;
        if (a <= 0f) return;
        var m = Shift > 0f ? add : sub;
        m.SetShaderParameter(AmountParam, a);
        rect.Material = m;
    }
}
