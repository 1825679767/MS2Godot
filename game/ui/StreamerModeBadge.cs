using Godot;
using Ms2.Formats.Options;

namespace Ms2Godot.Ui;

/// <summary>
/// Small non-interactive corner badge shown whenever Streamer mode (<see cref="Settings.StreamerMode"/>) is active.
/// Lives on a high <see cref="CanvasLayer"/> with mouse input ignored so Party and HUD controls remain fully usable,
/// and updates solely via <see cref="Settings.StreamerModeChanged"/> (zero per-frame work).
/// </summary>
public sealed partial class StreamerModeBadge : CanvasLayer
{
    static StreamerModeBadge instance;
    static SceneTree watchedTree;
    static bool watching;
    Control root;

    /// <summary>Ensures one badge layer exists on the scene tree root when Streamer mode is active, deferring node
    /// creation until Streamer mode is first turned on so the default-off path allocates no nodes or Godot bridge stubs.</summary>
    public static StreamerModeBadge Ensure(Node from)
    {
        if (instance != null && IsInstanceValid(instance))
        {
            instance.Sync();
            return instance;
        }
        var tree = from?.GetTree();
        if (tree?.Root == null) return null;
        watchedTree = tree;
        if (!watching)
        {
            watching = true;
            Settings.StreamerModeChanged += OnStaticStreamerModeChanged;
        }
        if (!Settings.StreamerMode) return null;
        return Attach(tree);
    }

    static void OnStaticStreamerModeChanged(bool on)
    {
        if (!on) return;
        if (instance != null && IsInstanceValid(instance)) return;
        if (watchedTree != null && IsInstanceValid(watchedTree) && watchedTree.Root != null)
            Attach(watchedTree);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static StreamerModeBadge Attach(SceneTree tree)
    {
        var badge = new StreamerModeBadge { Name = "StreamerModeBadge", Layer = 115 };
        tree.Root.CallDeferred(Node.MethodName.AddChild, badge);
        instance = badge;
        return badge;
    }

    public static bool BadgeVisible => instance != null && IsInstanceValid(instance) && instance.Visible;

    public override void _Ready()
    {
        var anchor = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        anchor.SetAnchorsPreset(Control.LayoutPreset.FullRect);

        var pill = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        pill.SetAnchorsPreset(Control.LayoutPreset.BottomRight);
        pill.GrowHorizontal = Control.GrowDirection.Begin;
        pill.GrowVertical = Control.GrowDirection.Begin;
        pill.OffsetRight = -12;
        pill.OffsetBottom = -10;

        var box = new StyleBoxFlat
        {
            BgColor = new Color(0.08f, 0.09f, 0.12f, 0.78f),
            BorderColor = new Color(0.62f, 0.44f, 0.96f, 0.85f),
            BorderWidthTop = 1,
            BorderWidthBottom = 1,
            BorderWidthLeft = 1,
            BorderWidthRight = 1,
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4,
            CornerRadiusBottomRight = 4,
            ContentMarginLeft = 8,
            ContentMarginRight = 8,
            ContentMarginTop = 3,
            ContentMarginBottom = 3,
        };
        pill.AddThemeStyleboxOverride("panel", box);

        var label = new Label
        {
            Text = StreamerMode.CornerBadgeText,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        label.AddThemeFontSizeOverride("font_size", 11);
        label.AddThemeColorOverride("font_color", new Color(0.92f, 0.86f, 1.0f, 0.95f));
        pill.AddChild(label);

        anchor.AddChild(pill);
        AddChild(anchor);
        root = anchor;

        Settings.StreamerModeChanged += OnChanged;
        Sync();
    }

    public override void _ExitTree()
    {
        Settings.StreamerModeChanged -= OnChanged;
        if (instance == this) instance = null;
    }

    void OnChanged(bool _) => Sync();

    void Sync()
    {
        bool on = Settings.StreamerMode;
        Visible = on;
        if (root != null) root.Visible = on;
    }
}
