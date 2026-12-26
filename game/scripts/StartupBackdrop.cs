using System;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;

namespace Ms2Godot;

/// <summary>
/// Shared full-window startup backdrop used by <see cref="SetupScreen"/> (first-run setup form and UI/cache build)
/// and <see cref="PipelineWarmup"/> (initial shader/pipeline warm-up). Renders the cover image with the same
/// KeepAspectCovered fill and orange background color as Godot's boot splash so boot splash -> setup -> warm-up
/// transitions have no jump, and places the loading phase label and progress bar in a readable dark gradient band
/// anchored to the bottom edge.
/// </summary>
public sealed partial class StartupBackdrop : Control
{
    public const string CoverPath = "res://branding/ms2-cover.png";
    public const string NoCubeCoverPath = "res://branding/ms2-cover-nocube.png";
    /// <summary>Sampled cover edge orange (#DD762A), matching application/boot_splash/bg_color in project.godot.</summary>
    public static readonly Color BgColor = new(0.866667f, 0.462745f, 0.164706f, 1f);

    /// <summary>The project's window size (display/window/size), which its content scale fits into the window.</summary>
    public static readonly Vector2 DesignSize = new(1280, 720);

    public const double TipRotationSeconds = LoadingTipRotator.DefaultIntervalSeconds;

    static readonly StringName PanelStyle = "panel";
    static readonly StringName BgStyle = "background";
    static readonly StringName FillStyle = "fill";
    static readonly StringName FontOverride = "font";
    static readonly StringName FontColorOverride = "font_color";
    static readonly StringName FontSizeOverride = "font_size";
    static readonly StringName ShadowColorOverride = "font_shadow_color";
    static readonly StringName ShadowOffsetXOverride = "shadow_offset_x";
    static readonly StringName ShadowOffsetYOverride = "shadow_offset_y";
    static readonly StringName SeparationOverride = "separation";

    static readonly string[] UiFontNames =
    {
        "Noto Sans CJK KR", "Malgun Gothic", "Apple SD Gothic Neo", "Noto Sans", "Segoe UI", "DejaVu Sans", "sans-serif"
    };

    static WeakReference<Texture2D> cachedCover;
    static WeakReference<Texture2D> cachedNoCubeCover;
    static WeakReference<Font> cachedFont;
    static double sharedCubeElapsed;
    Vector2 fitted;

    /// <summary>Number of times a cover backdrop texture has been loaded from disk/resource (for tests verifying a single load).</summary>
    internal static int CoverLoadCount { get; private set; }

    public TextureRect Cover { get; private set; }
    public StartupLogoCube LogoCube { get; private set; }
    public PanelContainer BottomBand { get; private set; }
    public Label TipLabel { get; private set; }
    public Label PhaseLabel { get; private set; }
    public ProgressBar ProgressBar { get; private set; }

    readonly LoadingTipRotator tipRotator = new(TipRotationSeconds);

    public StartupBackdrop() : this(showProgress: true, continueCubeMotion: false) { }

    public StartupBackdrop(bool showProgress, bool continueCubeMotion = false)
    {
        Name = nameof(StartupBackdrop);
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        var bg = new ColorRect
        {
            Name = "BgColor",
            Color = BgColor,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        bg.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(bg);

        bool useCube = showProgress && CanRender3D();
        Cover = new TextureRect
        {
            Name = "Cover",
            Texture = useCube ? LoadNoCubeCoverTexture() : LoadCoverTexture(),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        Cover.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(Cover);

        if (useCube)
        {
            LogoCube = new StartupLogoCube(continueCubeMotion ? sharedCubeElapsed : 0.0);
            AddChild(LogoCube);
        }

        var uiFont = LoadUiFont();

        BottomBand = new PanelContainer
        {
            Name = "BottomBand",
            AnchorLeft = 0f,
            AnchorRight = 1f,
            AnchorTop = 1f,
            AnchorBottom = 1f,
            OffsetLeft = 0f,
            OffsetRight = 0f,
            OffsetTop = 0f,
            OffsetBottom = 0f,
            GrowHorizontal = GrowDirection.Both,
            GrowVertical = GrowDirection.Begin,
            MouseFilter = MouseFilterEnum.Ignore,
            Visible = showProgress,
        };
        BottomBand.AddThemeStyleboxOverride(PanelStyle, MakeBottomScrimStyle());
        AddChild(BottomBand);

        var bandBox = new VBoxContainer
        {
            Name = "BandBox",
            MouseFilter = MouseFilterEnum.Ignore,
        };
        bandBox.AddThemeConstantOverride(SeparationOverride, 8);
        BottomBand.AddChild(bandBox);

        TipLabel = new Label
        {
            Name = "TipLabel",
            HorizontalAlignment = HorizontalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = MouseFilterEnum.Ignore,
            Visible = false,
        };
        StyleLabel(TipLabel, uiFont, 15, new Color(1f, 0.96f, 0.88f, 0.96f));
        bandBox.AddChild(TipLabel);

        PhaseLabel = new Label
        {
            Name = "PhaseLabel",
            HorizontalAlignment = HorizontalAlignment.Left,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        StyleLabel(PhaseLabel, uiFont, 14, new Color(0.95f, 0.94f, 0.92f, 0.92f));
        bandBox.AddChild(PhaseLabel);

        ProgressBar = new ProgressBar
        {
            Name = "ProgressBar",
            MinValue = 0,
            MaxValue = 1,
            Step = 0.001,
            CustomMinimumSize = new Vector2(0, 22),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        StyleProgressBar(ProgressBar, uiFont);
        bandBox.AddChild(ProgressBar);
        SetProcess(false);
    }

    public override void _Ready() => SetProcess(tipRotator.Active);

    public override void _Process(double delta)
    {
        if (tipRotator.Advance(delta))
            TipLabel.Text = tipRotator.Current;
    }

    public override void _ExitTree()
    {
        if (LogoCube != null && GodotObject.IsInstanceValid(LogoCube))
            LogoCube.ReleaseResources();
        if (Cover != null && GodotObject.IsInstanceValid(Cover))
            Cover.Texture = null;
        base._ExitTree();
    }

    public static void ResetCubeClock() => sharedCubeElapsed = 0.0;

    /// <summary>Updates the shared motion clock each frame while a 3D logo cube is active so a hand-off
    /// (SetupScreen -> PipelineWarmup, created while SetupScreen is still in-tree) inherits the live pose.</summary>
    internal static void NoteCubeElapsed(double seconds) => sharedCubeElapsed = seconds;

    static bool CanRender3D() => DisplayServer.GetName() != "headless" && RenderingServer.GetRenderingDevice() != null;

    /// <summary>Binds loading tips from the player's own client packs (CLoadingDescriptionTable::GetRandomTip,
    /// loadingdescription.cpp:119-158 @0x14144e640; UILoadingProgress::StartProgress, uiloadingprogress.cpp:103).
    /// Null clears and hides the tip line (e.g. before the Data folder is chosen).</summary>
    public void SetTipPacks(PackSet packs)
    {
        if (packs == null) { SetTipSource(null); return; }
        SetTipSource(() => World.FieldContents.PickTip(packs));
    }

    /// <summary>Binds a tip supplier and starts periodic rotation every <see cref="TipRotationSeconds"/> seconds.
    /// Null or an empty initial tip hides the tip line and stops processing.</summary>
    public void SetTipSource(Func<string> pickTip)
    {
        string first = tipRotator.Start(pickTip);
        if (string.IsNullOrEmpty(first))
        {
            TipLabel.Text = "";
            TipLabel.Visible = false;
            SetProcess(false);
            return;
        }
        TipLabel.Text = first;
        TipLabel.Visible = true;
        SetProcess(true);
    }

    /// <summary>Advances tip rotation explicitly (used by deterministic scene checks).</summary>
    internal bool StepTips(double deltaSeconds)
    {
        if (!tipRotator.Advance(deltaSeconds)) return false;
        TipLabel.Text = tipRotator.Current;
        return true;
    }

    public void ShowProgress(string phaseText, bool indeterminate = false)
    {
        if (LogoCube == null && CanRender3D())
        {
            Cover.Texture = LoadNoCubeCoverTexture();
            LogoCube = new StartupLogoCube(0.0);
            AddChild(LogoCube);
            MoveChild(LogoCube, Cover.GetIndex() + 1);
        }
        BottomBand.Visible = true;
        PhaseLabel.Text = phaseText ?? "";
        SetProgress(indeterminate ? -1 : 0);
    }

    /// <summary>Lays the screen out at the project's design size (<see cref="DesignSize"/>) fitted into <paramref name="canvas"/>,
    /// the size of its canvas: the text and the bar keep their part of the screen when the scene behind it turns the window's
    /// content scale off (<see cref="ScreenMode.UseWindowPixels"/>), where they would shrink to a half on a phone.</summary>
    internal void FitTo(Vector2 canvas)
    {
        float s = Mathf.Min(canvas.X / DesignSize.X, canvas.Y / DesignSize.Y);
        if (s <= 0 || fitted == canvas) return;
        fitted = canvas;
        SetAnchorsPreset(LayoutPreset.TopLeft);
        Position = Vector2.Zero;
        Scale = new Vector2(s, s);
        Size = canvas / s;
    }

    public void SetPhase(string text) => PhaseLabel.Text = text ?? "";

    /// <summary>The phase's done part (0 to 1); below 0 for a phase that can not tell it: the bar then moves without a percentage.</summary>
    public void SetProgress(double value)
    {
        bool unknown = value < 0;
        if (ProgressBar.Indeterminate != unknown) { ProgressBar.Indeterminate = unknown; ProgressBar.ShowPercentage = !unknown; }
        if (!unknown) ProgressBar.Value = value;
    }

    /// <summary>Creates a readable dark translucent panel for the first-run data-folder setup form over the cover
    /// (<paramref name="opaque"/>: no cover or wordmark shows through).</summary>
    public static PanelContainer MakeFormPanel(bool opaque = false)
    {
        var panel = new PanelContainer { Name = "SetupPanel" };
        var style = new StyleBoxFlat
        {
            BgColor = new Color(0.08f, 0.06f, 0.05f, opaque ? 1f : 0.92f),
            BorderColor = new Color(1f, 0.86f, 0.68f, 0.25f),
            BorderWidthLeft = 1,
            BorderWidthTop = 1,
            BorderWidthRight = 1,
            BorderWidthBottom = 1,
            CornerRadiusTopLeft = 12,
            CornerRadiusTopRight = 12,
            CornerRadiusBottomLeft = 12,
            CornerRadiusBottomRight = 12,
            ContentMarginLeft = 28,
            ContentMarginRight = 28,
            ContentMarginTop = 24,
            ContentMarginBottom = 24,
        };
        panel.AddThemeStyleboxOverride(PanelStyle, style);
        return panel;
    }

    public static Texture2D LoadCoverTexture() => LoadBrandingTexture(CoverPath, ref cachedCover, countLoad: true);

    public static Texture2D LoadNoCubeCoverTexture() => LoadBrandingTexture(NoCubeCoverPath, ref cachedNoCubeCover, countLoad: true);

    /// <summary>Loads a branding PNG once while any startup screen holds it: uses Godot's imported resource when
    /// available (exported builds and imported projects), falling back to PNG decoding so an unimported checkout still
    /// renders without error spam. Held weakly so VRAM is freed once startup ends.</summary>
    internal static Texture2D LoadBrandingTexture(string path, ref WeakReference<Texture2D> slot, bool countLoad = false)
    {
        if (slot != null && slot.TryGetTarget(out var existing) && GodotObject.IsInstanceValid(existing))
            return existing;

        Texture2D tex = null;
        if (!OS.HasFeature("editor") || Godot.FileAccess.FileExists(path + ".import"))
            tex = GD.Load<Texture2D>(path);

        if (tex == null)
        {
            byte[] png = Godot.FileAccess.GetFileAsBytes(path);
            if (png != null && png.Length > 0)
            {
                using var img = new Image();
                if (img.LoadPngFromBuffer(png) == Error.Ok)
                    tex = ImageTexture.CreateFromImage(img);
            }
        }

        if (tex != null)
        {
            if (countLoad) CoverLoadCount++;
            slot = new WeakReference<Texture2D>(tex);
        }
        return tex;
    }

    internal static Font LoadUiFont()
    {
        if (cachedFont != null && cachedFont.TryGetTarget(out var existing) && GodotObject.IsInstanceValid(existing))
            return existing;

        var font = new SystemFont
        {
            FontNames = UiFontNames,
            Antialiasing = TextServer.FontAntialiasing.Gray,
        };
        cachedFont = new WeakReference<Font>(font);
        return font;
    }

    internal static void StyleLabel(Label label, Font font, int size, Color color)
    {
        label.AddThemeFontOverride(FontOverride, font);
        label.AddThemeFontSizeOverride(FontSizeOverride, size);
        label.AddThemeColorOverride(FontColorOverride, color);
        label.AddThemeColorOverride(ShadowColorOverride, new Color(0f, 0f, 0f, 0.78f));
        label.AddThemeConstantOverride(ShadowOffsetXOverride, 1);
        label.AddThemeConstantOverride(ShadowOffsetYOverride, 1);
    }

    static StyleBoxTexture MakeBottomScrimStyle()
    {
        var grad = new Gradient();
        grad.Offsets = new[] { 0f, 0.30f, 0.70f, 1f };
        grad.Colors = new[]
        {
            new Color(0.05f, 0.03f, 0.02f, 0.00f),
            new Color(0.05f, 0.03f, 0.02f, 0.54f),
            new Color(0.04f, 0.02f, 0.01f, 0.78f),
            new Color(0.03f, 0.015f, 0.01f, 0.86f),
        };
        var tex = new GradientTexture2D
        {
            Gradient = grad,
            Width = 1,
            Height = 160,
            Fill = GradientTexture2D.FillEnum.Linear,
            FillFrom = new Vector2(0f, 0f),
            FillTo = new Vector2(0f, 1f),
        };
        return new StyleBoxTexture
        {
            Texture = tex,
            ContentMarginLeft = 64,
            ContentMarginRight = 64,
            ContentMarginTop = 52,
            ContentMarginBottom = 24,
        };
    }

    static void StyleProgressBar(ProgressBar bar, Font font)
    {
        var track = new StyleBoxFlat
        {
            BgColor = new Color(0.02f, 0.01f, 0.01f, 0.52f),
            BorderColor = new Color(1f, 0.90f, 0.76f, 0.30f),
            BorderWidthLeft = 1,
            BorderWidthTop = 1,
            BorderWidthRight = 1,
            BorderWidthBottom = 1,
            CornerRadiusTopLeft = 6,
            CornerRadiusTopRight = 6,
            CornerRadiusBottomLeft = 6,
            CornerRadiusBottomRight = 6,
        };
        var fill = new StyleBoxFlat
        {
            BgColor = new Color(0.92f, 0.48f, 0.14f, 0.96f),
            CornerRadiusTopLeft = 6,
            CornerRadiusTopRight = 6,
            CornerRadiusBottomLeft = 6,
            CornerRadiusBottomRight = 6,
        };
        bar.AddThemeStyleboxOverride(BgStyle, track);
        bar.AddThemeStyleboxOverride(FillStyle, fill);
        bar.AddThemeFontOverride(FontOverride, font);
        bar.AddThemeFontSizeOverride(FontSizeOverride, 13);
        bar.AddThemeColorOverride(FontColorOverride, new Color(1f, 1f, 1f, 0.98f));
    }
}
