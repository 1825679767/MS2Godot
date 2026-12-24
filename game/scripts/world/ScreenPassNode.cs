using System.Collections.Generic;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Hud;

namespace Ms2Godot.World;

/// <summary>
/// A monochrome, radialBlur, gaussianBlur or postShimmer effect part while it runs: a full-screen quad that reads the finished
/// picture of the 3D view and draws it changed, with the strength <see cref="PostEffectClock"/> works out each frame. The maths
/// are the pixel shaders of the client's post step materials (PostProcessing.fx: Monochrome, RadialBlur, OuterGaussianBlur_H and
/// _V, PostShimmer).
/// <list type="bullet">
/// <item>Order: the client links its post steps by number (PostProcessingService::LinkEffects @0x1416aaef0): monochrome 7,
/// screen masking 8, radial blur 9, gaussian blur 0xb, post shimmer 0x12, and draws every 2D movie after them. So the passes and
/// the mask have canvas layers of their own in that order, over the 3D view (and its backdrop, layer -10) and under every movie
/// (1 and up): the interface is never changed by them. They read the picture after the tone map, the upscale and either ray
/// tracing mode, so none of those matters here.</item>
/// <item>Cost: the node is made when an effect starts and freed when it ends. The engine copies the screen only for a canvas
/// layer that shows an item reading it, so with no effect there is no copy, no draw and no script call; a pass is hidden, and
/// takes no copy, until its start delay is over and while its strength changes nothing.</item>
/// <item>The client's picture is 8 bit in gamma space. With HDR 2D the engine's screen picture is linear: the shaders then turn
/// each sample to gamma, do the same sums and turn the result back.</item>
/// </list>
/// The heat shimmer and the outline (steps 0xc and 0x11) are drawn with the 3D view here, so they lie under all four passes and
/// the mask; the client draws them after the monochrome, the mask and the two blurs, and before the post shimmer. The heat
/// shimmer only moves and brightens the picture, which looks the same before a monochrome. The outline's thin ring is almost
/// white: it loses a fifth of its light tint on a rain map, turns soft under a blur and is covered where a mask is.
/// </summary>
public sealed partial class ScreenPassNode : ScreenEffectNode
{
    public const int MonochromeLayer = -9, RadialBlurLayer = -7, GaussianBlurLayer = -6, PostShimmerLayer = -5;

    public static int LayerOf(int kind) => kind switch
    {
        EffectSkipTable.TypeMonochrome => MonochromeLayer,
        EffectSkipTable.TypeRadialBlur => RadialBlurLayer,
        EffectSkipTable.TypeGaussianBlur => GaussianBlurLayer,
        _ => PostShimmerLayer,
    };

    const string Head = @"shader_type canvas_item;
render_mode unshaded, blend_disabled;
uniform float amount = 0.0;
";
    const string Samples = @"
#ifdef HDR2D
vec3 to_gamma(vec3 x) { x = max(x, vec3(0.0)); return mix(x * 12.92, 1.055 * pow(x, vec3(1.0 / 2.4)) - 0.055, step(vec3(0.0031308), x)); }
vec3 to_screen(vec3 x) { x = max(x, vec3(0.0)); return mix(x / 12.92, pow((x + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), x)); }
#else
vec3 to_gamma(vec3 x) { return x; }
vec3 to_screen(vec3 x) { return clamp(x, vec3(0.0), vec3(1.0)); }
#endif
vec3 screen_at(vec2 uv) { return to_gamma(textureLod(screen_tex, uv, 0.0).rgb); }
";
    const string LinearScreen = "uniform sampler2D screen_tex : hint_screen_texture, repeat_disable, filter_linear;\n";
    const string PointScreen = "uniform sampler2D screen_tex : hint_screen_texture, repeat_disable, filter_nearest;\n";

    /// <summary>Monochrome: the colour times the saturation plus the mean of its channels times the rest.</summary>
    const string Monochrome = Head + LinearScreen + Samples + @"
void fragment() {
	vec3 c = screen_at(SCREEN_UV);
	COLOR = vec4(to_screen(c * amount + vec3((c.r + c.g + c.b) / 3.0) * (1.0 - amount)), 1.0);
}
";
    /// <summary>RadialBlur: the mean of the pixel and ten samples on its line to the middle, mixed in by the distance to it.</summary>
    const string RadialBlur = Head + LinearScreen + Samples + @"
const float STEPS[10] = { -0.08, -0.05, -0.03, -0.02, -0.01, 0.01, 0.02, 0.03, 0.05, 0.08 };
void fragment() {
	vec3 c = screen_at(SCREEN_UV);
	vec2 to_mid = vec2(0.5) - SCREEN_UV;
	float dist = length(to_mid);
	vec2 dir = to_mid / max(dist, 1e-6) * amount;
	vec3 sum = c;
	for (int i = 0; i < 10; i++) { sum += screen_at(SCREEN_UV + dir * STEPS[i]); }
	COLOR = vec4(to_screen(mix(c, sum / 11.0, clamp(dist * 2.2, 0.0, 1.0))), 1.0);
}
";
    /// <summary>OuterGaussianBlur_H (dir 1,0) and _V (dir 0,1): nine samples <c>amount</c> pixels apart.</summary>
    const string GaussianBlur = Head + PointScreen + "uniform vec2 dir = vec2(1.0, 0.0);\n" + Samples + @"
const float WEIGHTS[9] = { 0.05, 0.09, 0.13, 0.15, 0.16, 0.15, 0.13, 0.09, 0.05 };
void fragment() {
	vec3 sum = vec3(0.0);
	for (int i = 0; i < 9; i++) { sum += screen_at(SCREEN_UV + dir * SCREEN_PIXEL_SIZE * (float(i) - 4.0) * amount) * WEIGHTS[i]; }
	COLOR = vec4(to_screen(sum), 1.0);
}
";
    /// <summary>PostShimmer: the scrolling texture's red and green push the sample by up to a hundredth of the screen, its blue
    /// brightens it by up to the strength (g_fPostPerturbationMultiplier is the strength / 100 and is taken times 100 there).
    /// A brightened value stops at white as in the client's 8 bit picture; one that was over white (HDR 2D) stays.</summary>
    const string PostShimmer = Head + PointScreen + @"uniform sampler2D shimmer_tex : repeat_enable, filter_nearest;
uniform vec2 scroll = vec2(0.0);
" + Samples + @"
void fragment() {
	vec3 s = textureLod(shimmer_tex, SCREEN_UV + scroll, 0.0).rgb;
	vec3 c = screen_at(SCREEN_UV + s.rg * amount * 0.01);
	COLOR = vec4(to_screen(min(c * (1.0 + s.b * amount), max(c, vec3(1.0)))), 1.0);
}
";

    static string CodeOf(int kind, bool hdr)
    {
        string code = kind switch
        {
            EffectSkipTable.TypeMonochrome => Monochrome,
            EffectSkipTable.TypeRadialBlur => RadialBlur,
            EffectSkipTable.TypeGaussianBlur => GaussianBlur,
            _ => PostShimmer,
        };
        return hdr ? code.Replace(Head, Head + "#define HDR2D\n") : code;
    }

    /// <summary>Every form of this class's shaders, for the compile check.</summary>
    internal static IEnumerable<(string Name, string Code)> ShaderForms()
    {
        foreach (int kind in Kinds)
            foreach (bool hdr in new[] { false, true })
                yield return ($"ScreenPassNode.{kind}{(hdr ? ".hdr" : "")}", CodeOf(kind, hdr));
    }

    /// <summary>The four kinds in the client's step order.</summary>
    public static readonly int[] Kinds = { EffectSkipTable.TypeMonochrome, EffectSkipTable.TypeRadialBlur, EffectSkipTable.TypeGaussianBlur, EffectSkipTable.TypePostShimmer };

    // by kind and colour mode in one number: a dictionary by a pair is compiled in every field load
    static readonly Dictionary<int, Shader> shaders = new();

    static Shader ShaderOf(int kind, bool hdr)
    {
        int key = kind * 2 + (hdr ? 1 : 0);
        if (shaders.TryGetValue(key, out var s) && IsInstanceValid(s)) return s;
        return shaders[key] = new Shader { Code = CodeOf(kind, hdr) };
    }

    /// <summary>Builds the four shaders of the running colour mode, behind the loading screen, so the first form or hit that
    /// uses one does not wait for it (nothing to do once they are built).</summary>
    public static void Preload()
    {
        foreach (int kind in Kinds) ShaderOf(kind, HdrOutput.Hdr2DActive);
    }

    static readonly bool Trace = TestHooks.Env(Hook.LIVE_FX_TRACE) == "1";
    static readonly StringName NodeName = "ScreenPass", LayerName = "ScreenPassLayer";
    static readonly StringName AmountParam = "amount", DirParam = "dir", ScrollParam = "scroll", ShimmerParam = "shimmer_tex";

    readonly EffectScreenPassParam param;
    readonly PostEffectClock effect;
    readonly CanvasLayer layer;
    readonly ShaderMaterial first, second;   // second: the vertical pass of the gaussian blur
    double clock, startedAt;
    bool hdr;
    float shownFirst = float.NaN, shownSecond = float.NaN;

    public ScreenPassNode(EffectScreenPassParam param, PackSet packs)
    {
        ScriptKeep.Hold(this);
        this.param = param;
        effect = new PostEffectClock(param);
        Name = NodeName;
        hdr = HdrOutput.Hdr2DActive;
        layer = new CanvasLayer { Name = LayerName, Layer = LayerOf(param.Kind), Visible = false };
        first = Quad();
        if (param.Kind == EffectSkipTable.TypeGaussianBlur)
        {
            // the vertical pass reads the horizontal one's picture: a layer copies the screen once, so ask for a second copy
            layer.AddChild(new BackBufferCopy { CopyMode = BackBufferCopy.CopyModeEnum.Viewport });
            second = Quad();
            second.SetShaderParameter(DirParam, new Vector2(0, 1));
        }
        else if (param.Kind == EffectSkipTable.TypePostShimmer)
            first.SetShaderParameter(ShimmerParam, ScreenMaskEffectNode.PictureOf(packs, param.Texture));
        AddChild(layer);
    }

    ShaderMaterial Quad()
    {
        var mat = new ShaderMaterial { Shader = ShaderOf(param.Kind, hdr) };
        var rect = new ColorRect { MouseFilter = Control.MouseFilterEnum.Ignore, Material = mat };
        rect.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(rect);
        return mat;
    }

    public int Kind => param.Kind;
    public PostEffectClock Effect => effect;
    /// <summary>The pass draws now.</summary>
    public bool Drawing => layer.Visible;

    public override bool Loops => param.Loop;

    public override void RequestEnd()
    {
        if (!Started) { effect.Stop(); FreeReplaced(); QueueFree(); return; }
        effect.RequestEnd(clock);
    }

    public override void _Process(double delta)
    {
        clock += delta;
        if (!Started)
        {
            if (clock < param.StartDelay) return;
            Started = true;
            FreeReplaced();
            startedAt = clock;
            effect.Start(clock);
            if (Trace) GD.Print($"screen pass {param.Kind} on");
        }
        if (!effect.Tick(clock))
        {
            if (Trace) GD.Print($"screen pass {param.Kind} off");
            layer.Visible = false;
            QueueFree();
            return;
        }
        if (HdrOutput.Hdr2DActive != hdr)
        {
            hdr = !hdr;
            first.Shader = ShaderOf(param.Kind, hdr);
            if (second != null) second.Shader = ShaderOf(param.Kind, hdr);
        }
        float a = effect.Value, b = a;
        if (second != null)
        {
            // GaussianBlurEffect::vfunc_7 @0x140cfd490: gfGaussianValueX, which the vertical shader takes, is scaled by height /
            // width on a wide screen, gfGaussianValueY, which the horizontal one takes, by width / height on a tall one
            var size = GetViewport()?.GetVisibleRect().Size ?? Vector2.One;
            if (size.X >= size.Y) b = size.X > 0 ? a * size.Y / size.X : a;
            else a = a * size.X / size.Y;
        }
        if (a != shownFirst) { shownFirst = a; first.SetShaderParameter(AmountParam, a); }
        if (second != null && b != shownSecond) { shownSecond = b; second.SetShaderParameter(AmountParam, b); }
        if (param.Kind == EffectSkipTable.TypePostShimmer)
        {
            // PostShimmerEffect::vfunc_2 @0x140c8fdf0: the scroll is the time since the start times the move
            float t = (float)(clock - startedAt);
            first.SetShaderParameter(ScrollParam, new Vector2(Mathf.PosMod(t * param.MoveX, 1f), Mathf.PosMod(t * param.MoveY, 1f)));
        }
        bool draws = ChangesPicture(param.Kind, a);
        if (layer.Visible != draws) layer.Visible = draws;
    }

    /// <summary>Whether a pass of this strength changes the picture at all: the full colour and a blur or shimmer of 0 give each
    /// pixel back as it was, so the layer is hidden and the screen is not copied for them.</summary>
    internal static bool ChangesPicture(int kind, float amount) => amount != (kind == EffectSkipTable.TypeMonochrome ? 1f : 0f);
}
