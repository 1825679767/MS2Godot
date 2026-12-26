using Godot;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// One-time dismissible tip banner shown on a fresh 1440p/4K install when <see cref="Settings.ApplyFirstRunUiScale"/>
/// initialized a readable UI scale. Offers one-click "Keep" or "Use 100%" (restoring the retail 100% scale live and
/// saving it to <c>user://settings.cfg</c>). Renders at <see cref="UiCanvasOrder.HudOverlay"/> (above the HUD and the
/// front-end scenes, under the NPC talk, the <see cref="MessageBoxLayer"/>, the <see cref="TooltipLayer"/> and the
/// <see cref="MouseCursorLayer"/>) and hides
/// automatically whenever a modal message box or <see cref="ModalDialogController"/> is open (event-driven, zero polling).
/// Creates no nodes and allocates nothing on normal launches.
/// </summary>
public sealed partial class FirstRunScaleBanner : CanvasLayer
{
    /// <summary>CanvasLayer above the HUD (<see cref="UiCanvasOrder.Hud"/>) and the front-end scenes, under the talk
    /// (<see cref="UiCanvasOrder.Talk"/>), the message box, the tooltip and the cursor, so a talk window, modal boxes and the
    /// software cursor always render on top.</summary>
    public const int BannerLayer = UiCanvasOrder.HudOverlay;

    static FirstRunScaleBanner instance;
    PanelContainer panel;
    Label textLabel;
    Button keepButton, classicButton;
    float around;                           // what stands beside the text in its line, and clear of the window's edges
    int suggestedPercent;
    bool dismissed;

    /// <summary>Active banner instance if currently alive (for checks).</summary>
    public static FirstRunScaleBanner Instance => instance != null && IsInstanceValid(instance) ? instance : null;

    /// <summary>Whether the banner panel is currently visible.</summary>
    public bool Shown => panel is { Visible: true };

    /// <summary>Where the banner ends below the window's top; 0 while it is not up.</summary>
    public static float Bottom => Instance is { Shown: true } b ? b.panel.GetGlobalRect().End.Y : 0;

    /// <summary>The banner's box in the window, and its three texts (for checks).</summary>
    public Rect2 Box => panel?.GetGlobalRect() ?? default;
    public string[] Texts => [textLabel?.Text, keepButton?.Text, classicButton?.Text];

    /// <summary>Ensures the one-time banner is shown if a fresh-install UI scale was suggested on this launch; otherwise no-op.</summary>
    public static FirstRunScaleBanner Ensure(Node any)
    {
        int pct = Settings.FirstRunUiScaleSuggested;
        if (pct <= GameOption.Interface.DefaultExperimentalScale) return null;
        if (instance != null && IsInstanceValid(instance)) return instance;
        instance = new FirstRunScaleBanner { Name = "FirstRunScaleBanner", suggestedPercent = pct };
        any.GetTree().Root.CallDeferred(Node.MethodName.AddChild, instance);
        return instance;
    }

    /// <summary>Triggers the Keep button handler (for checks).</summary>
    public void ClickKeep() => Dismiss();

    /// <summary>Triggers the Use 100% button handler (for checks).</summary>
    public void ClickUseClassic() => UseClassic();

    public override void _Ready()
    {
        Layer = BannerLayer;
        float uiFactor = Mathf.Max(1f, suggestedPercent / 100f);
        int textFontSize = Mathf.RoundToInt(14 * uiFactor);
        int btnFontSize = Mathf.RoundToInt(13 * uiFactor);
        int padH = Mathf.RoundToInt(14 * uiFactor);
        int padR = Mathf.RoundToInt(10 * uiFactor);
        int padV = Mathf.RoundToInt(6 * uiFactor);
        int sep = Mathf.RoundToInt(10 * uiFactor);
        int corner = Mathf.RoundToInt(6 * uiFactor);

        var root = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);

        panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Stop };
        var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(Control.LayoutPreset.TopWide);
        center.OffsetTop = Mathf.RoundToInt(14 * uiFactor);
        center.AddChild(panel);
        root.AddChild(center);

        var style = new StyleBoxFlat
        {
            BgColor = new Color(0.11f, 0.14f, 0.20f, 0.92f),
            BorderColor = new Color(0.38f, 0.68f, 0.96f, 0.90f),
            BorderWidthTop = 1,
            BorderWidthBottom = 1,
            BorderWidthLeft = 1,
            BorderWidthRight = 1,
            CornerRadiusTopLeft = corner,
            CornerRadiusTopRight = corner,
            CornerRadiusBottomLeft = corner,
            CornerRadiusBottomRight = corner,
            ContentMarginLeft = padH,
            ContentMarginRight = padR,
            ContentMarginTop = padV,
            ContentMarginBottom = padV,
        };
        panel.AddThemeStyleboxOverride("panel", style);

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", sep);
        panel.AddChild(row);

        var font = LanguagePick.ReadableFont();     // a language may need the fallbacks
        textLabel = new Label { VerticalAlignment = VerticalAlignment.Center };
        textLabel.AddThemeFontOverride("font", font);
        textLabel.AddThemeFontSizeOverride("font_size", textFontSize);
        textLabel.AddThemeColorOverride("font_color", new Color(0.92f, 0.95f, 1.0f));
        row.AddChild(textLabel);
        around = padH + padR + 2 * sep + 2 * center.OffsetTop;

        Button Choice(System.Action pressed)
        {
            var b = new Button();
            b.AddThemeFontOverride("font", font);
            b.AddThemeFontSizeOverride("font_size", btnFontSize);
            b.Pressed += pressed;
            row.AddChild(b);
            return b;
        }
        keepButton = Choice(Dismiss);
        classicButton = Choice(UseClassic);

        AddChild(root);
        SetProcess(false);
        Say();

        GameOptions.LanguageSwitched += Say;
        GetTree().Root.SizeChanged += Fit;
        MessageBoxQueue.ShownChanged += SyncModalVisibility;
        ModalDialogController.ModalChanged += SyncModalVisibility;
        SyncModalVisibility();
    }

    /// <summary>The texts in the language of the moment: the player may choose another one while the banner is up.</summary>
    void Say()
    {
        var words = UiAssets.Shared(PackSet.Shared(Settings.DataDir));
        textLabel.Text = GameOptions.ChineseUi
            ? $"界面已缩放至 {suggestedPercent}%，可在设置的界面选项中调整。"
            : string.Format(words.Str("$s_ms2godot_scale_set"), suggestedPercent,
            words.Str("$s_gameoption_title"), words.Str("$s_gameoption_category_interface"));
        keepButton.Text = GameOptions.UiText(words.Str("$s_ms2godot_scale_keep"));
        classicButton.Text = GameOptions.UiText(words.Str("$s_ms2godot_scale_classic"));
        Fit();
    }

    /// <summary>A text wider than the window leaves it takes more lines, so that the buttons stay in the window.</summary>
    void Fit()
    {
        float most = Mathf.Max(1f, GetTree().Root.GetVisibleRect().Size.X - around
            - keepButton.GetCombinedMinimumSize().X - classicButton.GetCombinedMinimumSize().X);
        float width = Mathf.Ceil(textLabel.GetThemeFont("font").GetStringSize(textLabel.Text, HorizontalAlignment.Left, -1, textLabel.GetThemeFontSize("font_size")).X);
        textLabel.AutowrapMode = width > most ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off;
        textLabel.CustomMinimumSize = new Vector2(Mathf.Min(width, most), 0);
    }

    public override void _ExitTree()
    {
        GameOptions.LanguageSwitched -= Say;
        GetTree().Root.SizeChanged -= Fit;
        MessageBoxQueue.ShownChanged -= SyncModalVisibility;
        ModalDialogController.ModalChanged -= SyncModalVisibility;
        if (instance == this) instance = null;
    }

    void SyncModalVisibility()
    {
        if (!IsInstanceValid(panel)) return;
        panel.Visible = !dismissed && MessageBoxQueue.IsIdle && !ModalDialogController.IsModalDialogShown;
    }

    void UseClassic()
    {
        Settings.SaveUiScale(GameOption.Interface.DefaultExperimentalScale);
        Dismiss();
    }

    void Dismiss()
    {
        dismissed = true;
        Settings.FirstRunUiScaleSuggested = 0;
        if (IsInstanceValid(panel)) panel.Visible = false;
        QueueFree();
    }
}
