using Godot;

namespace Ms2Godot.World;

/// <summary>
/// The void fall fade option (Settings.VoidFallFade, off = the client): a black dip over the field (under the HUD's layers)
/// that hides the return warp's jump after a fall off the map (<see cref="Ms2.Ui.VoidFallFade"/>). The field adds one per
/// own player; with the option off it stays hidden and does nothing more than read the option.
/// </summary>
public partial class VoidFallFadeLayer : CanvasLayer
{
    /// <summary>Over the field and its world-anchored labels, under the HUD (10) and the screen mask (9) layers.</summary>
    public const int FadeLayer = 8;

    /// <summary>The layer in the tree now (one field at a time), so the option's setter can wake or stop it.</summary>
    public static VoidFallFadeLayer Current { get; private set; }

    readonly Player player;
    readonly Ms2.Ui.VoidFallFade fade = new();
    ColorRect rect;
    bool rectShown;

    public VoidFallFadeLayer(Player player)
    {
        this.player = player;
        Layer = FadeLayer;
        Name = "VoidFallFade";
    }

    /// <summary>The dip's opacity now (0 clear), for the checks.</summary>
    public float Alpha => fade.Alpha;

    public override void _EnterTree() => Current = this;

    public override void _ExitTree()
    {
        if (Current == this) Current = null;
    }

    public override void _Ready()
    {
        rect = new ColorRect { Color = new Color(0, 0, 0, 0), MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        rect.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(rect);
        ApplyOption();
    }

    /// <summary>The option changed (or the layer is new): with it off the layer leaves the frame loop and its dip is
    /// cleared, so an off option costs nothing per frame.</summary>
    public void ApplyOption()
    {
        bool on = Settings.VoidFallFade;
        if (!on) { fade.Reset(); Show(false); }
        SetProcess(on);
    }

    public override void _Process(double delta) => Tick((float)delta);

    /// <summary>One frame of the dip from the player's fall (public for the checks, which step the player themselves).</summary>
    public void Tick(float dt)
    {
        if (!Settings.VoidFallFade || player == null || !IsInstanceValid(player))
        {
            fade.Reset();   // cheap; the next turn-on starts from a clean fall
            Show(false);
            return;
        }
        float a = fade.Update(dt, player.FieldPosition.Z, player.BoundsMin.Z, player.FallsOverVoid, -player.Gravity, player.PortalWarps);
        Show(a > 0f);
        if (rectShown) rect.Color = new Color(0, 0, 0, a);
    }

    // the rect's visibility kept on the C# side: the engine is called only when it changes
    void Show(bool show)
    {
        if (rect == null || rectShown == show) return;
        rectShown = show;
        rect.Visible = show;
    }
}
