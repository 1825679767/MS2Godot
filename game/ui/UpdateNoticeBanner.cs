using Godot;
using Ms2.Formats.Options;

namespace Ms2Godot.Ui;

/// <summary>
/// Small non-blocking update notice shown on the Launcher and Login screens when <see cref="UpdateCheckHost"/>
/// detects a newer GitHub release. Opens the release URL in the system browser only when clicked (through
/// <see cref="WebBrowser.OpenExternal"/>, which respects MS2_SHELL_OPEN_LOG in tests) and can be dismissed.
/// </summary>
public sealed partial class UpdateNoticeBanner : CanvasLayer
{
    PanelContainer panel;
    Label textLabel;
    Button openButton;
    UpdateNotice? shown;

    static UpdateNoticeBanner instance;

    /// <summary>Where the banner ends below the window's top; 0 while it is not up.</summary>
    public static float Bottom => instance?.panel is { Visible: true } p ? p.GetGlobalRect().End.Y : 0;

    /// <summary>Exposes the current shown notice for automated checks.</summary>
    public UpdateNotice? ShownNotice => panel is { Visible: true } ? shown : null;

    /// <summary>Triggers the Open release button click handler (for tests).</summary>
    public void ClickOpenRelease() => OnOpenPressed();

    public override void _Ready()
    {
        instance = this;
        Layer = 110;
        var root = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);

        panel = new PanelContainer { Visible = false, MouseFilter = Control.MouseFilterEnum.Stop };

        var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(Control.LayoutPreset.TopWide);
        center.OffsetTop = 14;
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
            CornerRadiusTopLeft = 6,
            CornerRadiusTopRight = 6,
            CornerRadiusBottomLeft = 6,
            CornerRadiusBottomRight = 6,
            ContentMarginLeft = 14,
            ContentMarginRight = 10,
            ContentMarginTop = 6,
            ContentMarginBottom = 6,
        };
        panel.AddThemeStyleboxOverride("panel", style);

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 10);
        panel.AddChild(row);

        textLabel = new Label();
        textLabel.AddThemeFontSizeOverride("font_size", 14);
        textLabel.AddThemeColorOverride("font_color", new Color(0.92f, 0.95f, 1.0f));
        row.AddChild(textLabel);

        openButton = new Button { Text = GameOptions.UiText("Open release") };
        openButton.AddThemeFontSizeOverride("font_size", 13);
        openButton.Pressed += OnOpenPressed;
        row.AddChild(openButton);

        var dismiss = new Button { Text = GameOptions.UiText("Dismiss") };
        dismiss.AddThemeFontSizeOverride("font_size", 13);
        dismiss.Pressed += OnDismissPressed;
        row.AddChild(dismiss);

        AddChild(root);
        SetProcess(false);

        UpdateCheckHost.CheckCompleted += OnCheckCompleted;
        if (UpdateCheckHost.Available is { } existing)
            ShowNotice(existing);
        else if (!UpdateCheckHost.Completed && Settings.UpdateCheck)
            UpdateCheckHost.StartOnce();
    }

    public override void _ExitTree()
    {
        UpdateCheckHost.CheckCompleted -= OnCheckCompleted;
        if (instance == this) instance = null;
    }

    void OnCheckCompleted()
    {
        if (shown != null || !Settings.UpdateCheck) return;
        if (UpdateCheckHost.Available is { } notice)
            ShowNotice(notice);
    }

    void ShowNotice(UpdateNotice notice)
    {
        if (!IsInstanceValid(panel) || !IsInstanceValid(textLabel)) return;
        shown = notice;
        textLabel.Text = GameOptions.ChineseUi ? $"发现新版本 {notice.Tag}" : $"Update available: {notice.Tag}";
        openButton.TooltipText = notice.Url;
        panel.Visible = true;
    }

    void OnOpenPressed()
    {
        if (shown is { } notice && UpdateCheck.IsSafeReleaseUrl(notice.Url, UpdateCheckHost.ResolveRepository()))
            WebBrowser.OpenExternal(notice.Url);
    }

    void OnDismissPressed()
    {
        UpdateCheckHost.Dismiss();
        shown = null;
        if (IsInstanceValid(panel)) panel.Visible = false;
    }
}
