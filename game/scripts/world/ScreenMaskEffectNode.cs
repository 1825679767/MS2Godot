using System.Collections.Generic;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Accessibility;
using Ms2.Ui.Hud;

namespace Ms2Godot.World;

/// <summary>
/// A screenMasking effect part (CPostEffect type 0x12, ScreenMaskingEffect @0x140dca1b0): a full-screen picture of the
/// effect's texture (Image/ScreenMask) over the 3D view at the strength <see cref="ScreenMaskEffect"/> works out each frame
/// (post step 8, one quad with the mask constant as its blend, ScreenMaskingRenderStep). It sits on canvas layer 2, over the
/// 3D view and the damage flash (1) and under the name tags (5), the HUD (10) and the cut scene movie (11), as the post
/// effects run before the 2D movies draw. The effect starts after its startDelay; asked to end (RegionSkills.FadeOut, the
/// one-time effect's remove) it fades out over its fade end and frees itself when it stops.
/// When <see cref="Settings.ReduceFlashing"/> is enabled, bright mask textures (mean luminance &gt;= 0.5) are capped and
/// rate-limited through <see cref="FlashLimiter.ScreenMaskLimiter"/> so brightness changes remain gentle per frame.
/// A frame allocates nothing: the state machine and flash limiter are plain fields/structs and the modulate colour a struct.
/// </summary>
public sealed partial class ScreenMaskEffectNode : Node3D
{
    /// <summary>The canvas layer of the mask.</summary>
    public const int Layer = 2;
    const string Archive = "Resource/Image";
    static readonly bool Trace = TestHooks.Env(Hook.LIVE_FX_TRACE) == "1";
    static readonly Dictionary<string, (Texture2D Tex, float Lum)> textures = new();

    static readonly StringName NodeName = "ScreenMask", LayerName = "ScreenMaskLayer";
    readonly ScreenMaskEffect effect;
    readonly float delay;
    readonly float maskLuminance;
    readonly TextureRect rect;
    FlashLimiter.ScreenMaskLimiter limiter;
    double clock;
    bool started;
    float shown = -1f;
    double nextTrace;

    public ScreenMaskEffectNode(EffectScreenMaskParam param, PackSet packs)
    {
        ScriptKeep.Hold(this);
        effect = new ScreenMaskEffect(param);
        delay = param.StartDelay;
        Name = NodeName;
        var layer = new CanvasLayer { Name = LayerName, Layer = Layer };
        var (tex, lum) = TextureOf(packs, param.Texture);
        maskLuminance = lum;
        rect = new TextureRect
        {
            Texture = tex,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
        };
        rect.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(rect);
        AddChild(layer);
    }

    /// <summary>The effect's raw strength now (the mask shader constant before any accessibility clamping).</summary>
    public float Blend => effect.Blend;
    /// <summary>The blend currently displayed on the full-screen quad (after <see cref="FlashLimiter"/> when ReduceFlashing is on).</summary>
    public float ShownBlend => shown >= 0f ? shown : 0f;
    /// <summary>Alpha-weighted mean relative luminance (0..1) of the loaded mask texture.</summary>
    public float MaskLuminance => maskLuminance;
    public bool Finished => effect.Done && (!Settings.ReduceFlashing || !limiter.Active);
    public ScreenMaskEffect Effect => effect;

    /// <summary>CScreenEffectBase::vfunc_3 through CEffectService::FUN_1411a6060: the fade out.</summary>
    public void RequestEnd()
    {
        if (!started) { effect.Stop(); QueueFree(); return; }
        effect.RequestEnd(clock);
    }

    public override void _Process(double delta)
    {
        clock += delta;
        if (!started)
        {
            if (clock < delay) return;
            started = true;
            effect.Start(clock);
            if (Trace) GD.Print($"screen mask on: texture {rect.Texture?.GetSize()} lum={maskLuminance:0.00}");
        }
        bool running = effect.Tick(clock);
        float rawBlend = running ? effect.Blend : 0f;
        float blend = limiter.Step(rawBlend, maskLuminance, (float)delta, Settings.ReduceFlashing);
        if (Trace && clock >= nextTrace) { nextTrace = clock + 0.25; GD.Print($"screen mask blend {blend:0.00} (raw {rawBlend:0.00}) at {clock - delay:0.00} s"); }
        if (blend != shown)
        {
            shown = blend;
            rect.SelfModulate = new Color(1f, 1f, 1f, blend);
            rect.Visible = blend > 0f;
        }
        if (!running && (!Settings.ReduceFlashing || !limiter.Active))
        {
            if (Trace) GD.Print("screen mask off");
            QueueFree();
        }
    }

    static (Texture2D Tex, float Lum) TextureOf(PackSet packs, string name)
    {
        string entry = "screenmask/" + (name ?? "").Replace('\\', '/').ToLowerInvariant();
        if (textures.TryGetValue(entry, out var cached) && IsInstanceValid(cached.Tex)) return cached;
        var img = new Image();
        Error err = Error.FileNotFound;
        if (packs != null && packs.Exists(Archive, entry))
            err = img.LoadTgaFromBuffer(packs.Read(Archive, entry));
        if (err != Error.Ok)
        {
            GD.PushWarning($"screen mask {entry}: {err}");
            img = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
            img.Fill(Colors.Black);
        }
        if (img.GetFormat() != Image.Format.Rgba8) img.Convert(Image.Format.Rgba8);
        float lum = FlashLimiter.MeanMaskLuminance(img.GetData());
        return textures[entry] = (ImageTexture.CreateFromImage(img), lum);
    }
}
