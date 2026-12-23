using Godot;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;

namespace Ms2Godot.Ui;

/// <summary>
/// Ours: one line at the top of the window while the tables of a language chosen in the session are written (the screen keeps the old
/// text until then, about 15 seconds the first time). It lives at the tree's root, so it stays over a scene change and over the loading
/// screen (<see cref="UiCanvasOrder.OverLoadingCover"/>), takes no input, and goes when the build ends, well or not, or when no language
/// waits any more. Made when a build is waited for only.
/// </summary>
public sealed partial class LanguageTablesLine : CanvasLayer
{
    /// <summary>The line's text, a key of ours (GameStrings.OwnFlashText).</summary>
    public const string TextKey = LanguageOptionPage.LanguagePreparingKey;

    static LanguageTablesLine instance;
    System.Threading.Tasks.Task tables;
    CenterContainer center;
    StyleBoxFlat style;
    Label label;
    Vector2 fittedTo;

    /// <summary>The line on screen now, else null (for checks).</summary>
    public static LanguageTablesLine Instance =>
        instance != null && IsInstanceValid(instance) && !instance.IsQueuedForDeletion() && instance.IsInsideTree() ? instance : null;

    /// <summary>The text shown (for checks).</summary>
    public string Text => label?.Text ?? "";

    /// <summary>Shows the line until <paramref name="tables"/> ends (<see cref="GameOptions.PendingLanguageTables"/>); nothing for a build
    /// that has ended. A line that is up goes on with the new build.</summary>
    public static void ShowWhile(System.Threading.Tasks.Task tables)
    {
        if (tables == null || tables.IsCompleted) return;
        if (instance != null && IsInstanceValid(instance) && !instance.IsQueuedForDeletion())
        {
            instance.tables = tables;
            return;
        }
        instance = new LanguageTablesLine { Name = "LanguageTablesLine", tables = tables };
        ((SceneTree)Engine.GetMainLoop()).Root.CallDeferred(Node.MethodName.AddChild, instance);
    }

    public override void _Ready()
    {
        Layer = UiCanvasOrder.OverLoadingCover;
        ProcessMode = ProcessModeEnum.Always;
        style = new StyleBoxFlat { BgColor = new Color(0.11f, 0.14f, 0.20f, 0.92f), BorderColor = new Color(0.38f, 0.68f, 0.96f, 0.90f) };
        label = new Label
        {
            Text = UiAssets.Shared(PackSet.Shared(Settings.DataDir)).Str(TextKey),
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        label.AddThemeFontOverride("font", LanguagePick.ReadableFont());   // a translation of the line may need the fallbacks
        label.AddThemeColorOverride("font_color", new Color(0.92f, 0.95f, 1.0f));
        var panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        panel.AddThemeStyleboxOverride("panel", style);
        panel.AddChild(label);
        center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(Control.LayoutPreset.TopWide);
        center.AddChild(panel);
        var root = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        root.AddChild(center);
        AddChild(root);
        Fit(GetTree().Root.GetVisibleRect().Size);
    }

    /// <summary>16 pixels of text up to a 1080 window and more above it, whatever the scene's stretch is (the front end draws in window
    /// pixels, the field in the content size); under the banners at the top (<see cref="FirstRunScaleBanner"/>, <see cref="UpdateNoticeBanner"/>).</summary>
    void Fit(Vector2 visible)
    {
        fittedTo = visible;
        float window = Mathf.Max(1f, GetTree().Root.Size.Y);
        float unit = Mathf.Max(1f, window / 1080f) * visible.Y / window;
        int Px(float px) => Mathf.Max(1, Mathf.RoundToInt(px * unit));
        label.AddThemeFontSizeOverride("font_size", Px(16));
        style.SetBorderWidthAll(Px(1));
        style.SetCornerRadiusAll(Px(6));
        style.ContentMarginLeft = style.ContentMarginRight = Px(14);
        style.ContentMarginTop = style.ContentMarginBottom = Px(6);
        center.OffsetTop = Px(60);
    }

    public override void _Process(double delta)
    {
        if (tables.IsCompleted || GameOptions.PendingLanguage < 0)
        {
            QueueFree();
            return;
        }
        var visible = GetTree().Root.GetVisibleRect().Size;
        if (visible != fittedTo) Fit(visible);
    }

    public override void _ExitTree()
    {
        if (instance == this) instance = null;
    }
}
