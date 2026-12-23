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
/// (post step 8, one quad with the mask constant as its blend, ScreenMaskingRenderStep). It sits on a canvas layer
/// over the 3D view, between the monochrome and the blur passes (post steps 7 and 9, <see cref="ScreenPassNode"/>), and under
/// every 2D movie, the damage flash (1), the name tags, the HUD and the cut scene movie, as the post effects run before the
/// movies draw. The effect starts after its startDelay; asked to end (RegionSkills.FadeOut, the
/// one-time effect's remove) it fades out over its fade end and frees itself when it stops.
/// When <see cref="Settings.ReduceFlashing"/> is enabled, bright mask textures (mean luminance &gt;= 0.5) are capped and
/// rate-limited through <see cref="FlashLimiter.ScreenMaskLimiter"/> so brightness changes remain gentle per frame.
/// A frame allocates nothing: the state machine and flash limiter are plain fields/structs and the modulate colour a struct.
/// </summary>
public sealed partial class ScreenMaskEffectNode : ScreenEffectNode
{
    /// <summary>The canvas layer of the mask.</summary>
    public const int Layer = -8;
    const string Archive = "Resource/Image";
    static readonly bool Trace = TestHooks.Env(Hook.LIVE_FX_TRACE) == "1";
    sealed class CachedMask { public Texture2D Tex; public PackSet Packs; public string Entry; public float Lum = -1f; }
    static readonly Dictionary<string, CachedMask> textures = new();

    static readonly StringName NodeName = "ScreenMask", LayerName = "ScreenMaskLayer";
    readonly ScreenMaskEffect effect;
    readonly float delay;
    readonly CachedMask cachedMask;
    readonly TextureRect rect;
    FlashLimiter.ScreenMaskLimiter limiter;
    double clock;
    readonly bool loops;
    float shown = -1f;
    double nextTrace;

    public ScreenMaskEffectNode(EffectScreenMaskParam param, PackSet packs, in FlashLimiter.ScreenMaskLimiter? carryOver = null)
    {
        ScriptKeep.Hold(this);
        effect = new ScreenMaskEffect(param);
        delay = param.StartDelay;
        loops = param.Loop;
        Name = NodeName;
        var layer = new CanvasLayer { Name = LayerName, Layer = Layer };
        cachedMask = TextureOf(packs, param.Texture);
        rect = new TextureRect
        {
            Texture = cachedMask.Tex,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
        };
        rect.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        if (carryOver is { Active: true } prev && Settings.ReduceFlashing)
        {
            limiter.CarryFrom(prev, ResolveMaskLuminance());
            shown = limiter.Current;
            rect.SelfModulate = new Color(1f, 1f, 1f, shown);
            rect.Visible = shown > 0f;
        }
        layer.AddChild(rect);
        AddChild(layer);
    }

    /// <summary>The effect's raw strength now (the mask shader constant before any accessibility clamping).</summary>
    public float Blend => effect.Blend;
    /// <summary>The blend currently displayed on the full-screen quad (after <see cref="FlashLimiter"/> when ReduceFlashing is on).</summary>
    public float ShownBlend => shown >= 0f ? shown : 0f;
    /// <summary>Alpha-weighted mean relative luminance (0..1) of the loaded mask texture (computed lazily only when needed).</summary>
    public float MaskLuminance => ResolveMaskLuminance();
    /// <summary>True if the mask texture's mean luminance was already scanned (false when ReduceFlashing stays off).</summary>
    internal bool LuminanceComputed => cachedMask != null && cachedMask.Lum >= 0f;
    /// <summary>Current limiter state, for seamless handoff to a replacing <see cref="ScreenMaskEffectNode"/>.</summary>
    internal FlashLimiter.ScreenMaskLimiter LimiterState => limiter;
    public bool Finished => effect.Done && (!Settings.ReduceFlashing || !limiter.Active);
    public ScreenMaskEffect Effect => effect;

    float ResolveMaskLuminance()
    {
        if (cachedMask == null) return 0f;
        if (cachedMask.Lum >= 0f) return cachedMask.Lum;
        float lum = 0f;
        if (cachedMask.Packs != null && !string.IsNullOrEmpty(cachedMask.Entry) && cachedMask.Packs.Exists(Archive, cachedMask.Entry))
        {
            using var img = new Image();
            if (img.LoadTgaFromBuffer(cachedMask.Packs.Read(Archive, cachedMask.Entry)) == Error.Ok)
            {
                if (img.GetFormat() != Image.Format.Rgba8) img.Convert(Image.Format.Rgba8);
                lum = FlashLimiter.MeanMaskLuminance(img.GetData());
            }
        }
        return cachedMask.Lum = lum;
    }

    public override bool Loops => loops;

    bool carries;   // the flash limiter's level was carried over: from its first frame this mask shows it, not the one before

    internal override void TakePlaceOf(ScreenEffectNode old)
    {
        base.TakePlaceOf(old);
        if (old == null || !rect.Visible) return;
        carries = true;
        rect.Visible = false;   // never both at once
    }

    public override void RequestEnd()
    {
        if (!Started) { effect.Stop(); FreeReplaced(); QueueFree(); return; }
        effect.RequestEnd(clock);
    }

    public override void _Process(double delta)
    {
        clock += delta;
        bool reduce = Settings.ReduceFlashing;
        if (carries) { carries = false; FreeReplaced(); rect.Visible = shown > 0f; }
        if (!Started)
        {
            if (clock < delay)
            {
                if (reduce && limiter.Active)
                {
                    float carryBlend = limiter.Step(0f, ResolveMaskLuminance(), (float)delta, true);
                    if (carryBlend != shown)
                    {
                        shown = carryBlend;
                        rect.SelfModulate = new Color(1f, 1f, 1f, carryBlend);
                        rect.Visible = carryBlend > 0f;
                    }
                }
                return;
            }
            Started = true;
            FreeReplaced();
            effect.Start(clock);
            if (Trace) GD.Print($"screen mask on: texture {rect.Texture?.GetSize()} lum={(reduce ? ResolveMaskLuminance() : -1f):0.00}");
        }
        bool running = effect.Tick(clock);
        float rawBlend = running ? effect.Blend : 0f;
        float blend = reduce ? limiter.Step(rawBlend, ResolveMaskLuminance(), (float)delta, true) : limiter.Step(rawBlend, 0f, (float)delta, false);
        if (Trace && clock >= nextTrace) { nextTrace = clock + 0.25; GD.Print($"screen mask blend {blend:0.00} (raw {rawBlend:0.00}) at {clock - delay:0.00} s"); }
        if (blend != shown)
        {
            shown = blend;
            rect.SelfModulate = new Color(1f, 1f, 1f, blend);
            rect.Visible = blend > 0f;
        }
        if (!running && (!reduce || !limiter.Active))
        {
            if (Trace) GD.Print("screen mask off");
            QueueFree();
        }
    }

    /// <summary>A picture of Image/ScreenMask (kept once read), for the mask and the post shimmer.</summary>
    internal static Texture2D PictureOf(PackSet packs, string name) => TextureOf(packs, name).Tex;

    static CachedMask TextureOf(PackSet packs, string name)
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
        float lum = -1f;
        if (Settings.ReduceFlashing)
        {
            if (img.GetFormat() != Image.Format.Rgba8) img.Convert(Image.Format.Rgba8);
            lum = FlashLimiter.MeanMaskLuminance(img.GetData());
        }
        return textures[entry] = new CachedMask { Tex = ImageTexture.CreateFromImage(img), Packs = packs, Entry = entry, Lum = lum };
    }
}
