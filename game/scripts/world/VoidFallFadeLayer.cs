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

    readonly Player player;
    readonly Ms2.Ui.VoidFallFade fade = new();
    ColorRect rect;

    public VoidFallFadeLayer(Player player)
    {
        this.player = player;
        Layer = FadeLayer;
        Name = "VoidFallFade";
    }

    /// <summary>The dip's opacity now (0 clear), for the checks.</summary>
    public float Alpha => fade.Alpha;

    public override void _Ready()
    {
        rect = new ColorRect { Color = new Color(0, 0, 0, 0), MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        rect.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(rect);
    }

    public override void _Process(double delta) => Tick((float)delta);

    /// <summary>One frame of the dip from the player's fall (public for the checks, which step the player themselves).</summary>
    public void Tick(float dt)
    {
        if (!Settings.VoidFallFade || player == null || !IsInstanceValid(player))
        {
            fade.Reset();   // cheap; the next turn-on starts from a clean fall
            if (rect is { Visible: true }) rect.Visible = false;
            return;
        }
        float a = fade.Update(dt, player.FieldPosition.Z, player.BoundsMin.Z, player.FallsOverVoid, -player.Gravity, player.PortalWarps);
        if (rect == null) return;
        bool show = a > 0f;
        if (rect.Visible != show) rect.Visible = show;
        if (show) rect.Color = new Color(0, 0, 0, a);
    }
}
