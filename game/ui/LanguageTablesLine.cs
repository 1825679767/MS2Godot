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
    PanelContainer panel;
    (Vector2 Visible, Vector2I Window, int FontRevision) fittedTo;
    float top;

    /// <summary>The line on screen now, else null (for checks).</summary>
    public static LanguageTablesLine Instance =>
        instance != null && IsInstanceValid(instance) && !instance.IsQueuedForDeletion() && instance.IsInsideTree() ? instance : null;

    /// <summary>The line stays until its tables end, though no language waits any more (for checks).</summary>
    public static bool Kept;

    /// <summary>The text shown (for checks).</summary>
    public string Text => label?.Text ?? "";

    /// <summary>Another text in the line, fitted again (for checks).</summary>
    public void Say(string text)
    {
        label.Text = text;
        Fit(FitsNow());
    }

    /// <summary>The line's box, in the window's canvas (for checks).</summary>
    public Rect2 Box => panel?.GetGlobalRect() ?? default;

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
        panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        panel.AddThemeStyleboxOverride("panel", style);
        panel.AddChild(label);
        center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(Control.LayoutPreset.TopWide);
        center.AddChild(panel);
        var root = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        root.AddChild(center);
        AddChild(root);
        Fit(FitsNow());
    }

    /// <summary>16 pixels of text up to a 1080 window and more above it, whatever the scene's stretch is (the front end draws in window
    /// pixels, the field in the content size), times the player's text size (<see cref="Settings.TextSize"/>); a text wider than the window
    /// takes more lines.</summary>
    void Fit((Vector2 Visible, Vector2I Window, int FontRevision) to)
    {
        fittedTo = to;
        float window = Mathf.Max(1f, to.Window.Y);
        float unit = Mathf.Max(1f, window / 1080f) * to.Visible.Y / window * Settings.TextSize / 100f;
        int Px(float px) => Mathf.Max(1, Mathf.RoundToInt(px * unit));
        label.AddThemeFontSizeOverride("font_size", Px(16));
        float most = Mathf.Max(1f, to.Visible.X - 2 * Px(14 + 1 + 8));
        float width = Mathf.Ceil(label.GetThemeFont("font").GetStringSize(label.Text, HorizontalAlignment.Left, -1, Px(16)).X);
        label.AutowrapMode = width > most ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off;
        label.CustomMinimumSize = new Vector2(Mathf.Min(width, most), 0);
        style.SetBorderWidthAll(Px(1));
        style.SetCornerRadiusAll(Px(6));
        style.ContentMarginLeft = style.ContentMarginRight = Px(14);
        style.ContentMarginTop = style.ContentMarginBottom = Px(6);
        top = Px(60);
        gap = Px(8);
        Place();
    }

    float gap;

    (Vector2 Visible, Vector2I Window, int FontRevision) FitsNow()
    {
        var root = GetTree().Root;
        return (root.GetVisibleRect().Size, root.Size, Settings.UiFontRevision);
    }

    /// <summary>Under the banners at the top while they are up (<see cref="FirstRunScaleBanner"/>, <see cref="UpdateNoticeBanner"/>): the first
    /// grows with the suggested interface size.</summary>
    void Place()
    {
        float at = Mathf.Max(top, Mathf.Max(FirstRunScaleBanner.Bottom, UpdateNoticeBanner.Bottom) + gap);
        if (center.OffsetTop != at) center.OffsetTop = at;
    }

    public override void _Process(double delta)
    {
        if (tables.IsCompleted || GameOptions.PendingLanguage < 0 && !Kept)
        {
            QueueFree();
            return;
        }
        var now = FitsNow();
        if (now != fittedTo) Fit(now);
        else Place();
    }

    public override void _ExitTree()
    {
        if (instance == this) instance = null;
    }
}
