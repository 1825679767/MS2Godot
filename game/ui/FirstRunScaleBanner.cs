using Godot;
using Ms2.Formats.Options;

namespace Ms2Godot.Ui;

/// <summary>
/// One-time dismissible tip banner shown on a fresh 1440p/4K install when <see cref="Settings.ApplyFirstRunUiScale"/>
/// initialized a readable UI scale. Offers one-click "Keep" or "Use 100%" (restoring the retail 100% scale live and
/// saving it to <c>user://settings.cfg</c>). Creates no nodes and allocates nothing on normal launches.
/// </summary>
public sealed partial class FirstRunScaleBanner : CanvasLayer
{
    static FirstRunScaleBanner instance;
    PanelContainer panel;
    Label textLabel;
    int suggestedPercent;

    /// <summary>Active banner instance if currently shown (for checks).</summary>
    public static FirstRunScaleBanner Instance => instance != null && IsInstanceValid(instance) ? instance : null;

    /// <summary>Whether the banner is currently visible.</summary>
    public bool Shown => panel is { Visible: true };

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
        Layer = 110;
        var root = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);

        panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Stop };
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

        textLabel = new Label
        {
            Text = $"UI scale set to {suggestedPercent}% for your display (Options -> Experimental -> Display).",
        };
        textLabel.AddThemeFontSizeOverride("font_size", 14);
        textLabel.AddThemeColorOverride("font_color", new Color(0.92f, 0.95f, 1.0f));
        row.AddChild(textLabel);

        var keep = new Button { Text = "Keep" };
        keep.AddThemeFontSizeOverride("font_size", 13);
        keep.Pressed += Dismiss;
        row.AddChild(keep);

        var classic = new Button { Text = "Use 100%" };
        classic.AddThemeFontSizeOverride("font_size", 13);
        classic.Pressed += UseClassic;
        row.AddChild(classic);

        AddChild(root);
        SetProcess(false);
    }

    public override void _ExitTree()
    {
        if (instance == this) instance = null;
    }

    void UseClassic()
    {
        Settings.SaveUiScale(GameOption.Interface.DefaultExperimentalScale);
        Dismiss();
    }

    void Dismiss()
    {
        Settings.FirstRunUiScaleSuggested = 0;
        if (IsInstanceValid(panel)) panel.Visible = false;
        QueueFree();
    }
}
