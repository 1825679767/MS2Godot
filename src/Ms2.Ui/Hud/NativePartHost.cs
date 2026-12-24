using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>
/// What stands behind a part of the main display whose whole movie is gone: a player without a movie, and on its stage one empty
/// clip the controller places, shows and hides as it does the movie's. There is no window frame, no title bar and no box that
/// takes the mouse: only what a part on the clip (<see cref="NativeHudPart"/>) says it takes is hit, a click beside it goes to
/// what lies below.
/// </summary>
public class NativePartHost : INativeWindowHost
{
    const double Fps = 60;

    readonly UiController controller;
    readonly Runtime rt;
    readonly AsSprite area;

    public Player Player { get; }
    /// <summary>The clip the controller works with (<see cref="UiController.FindEntity"/>).</summary>
    public AsMovieClip Entity { get; }

    /// <summary>The controller is drawn by this host from its next load on.</summary>
    public NativePartHost(UiController controller, double stageWidth, double stageHeight)
    {
        this.controller = controller;
        rt = new Runtime { Budget = 20_000_000 };
        Player = new Player(rt, new JsonObject
        {
            ["movie"] = controller.Movie, ["fps"] = Fps,
            ["stage"] = new JsonObject { ["width"] = stageWidth, ["height"] = stageHeight },
        });
        Entity = (AsMovieClip)rt.GetClass("flash.display.MovieClip").Construct();
        area = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        area.visible = false;
        Entity.addChild(area);
        controller.PartHost = this;
    }

    /// <summary>The clip, put on the stage at the first call: the player's root is there once the controller's load started it.</summary>
    internal AsObject Placed()
    {
        if (Entity.Parent == null) ((AsContainer)Player.Root).addChild(Entity);
        return Entity;
    }

    /// <summary>What <see cref="SetArea"/> was given last: what stands below the part goes by its height (<see cref="UiController.Bottom"/>),
    /// not by what the part shows now.</summary>
    public RectD Area { get; private set; }

    /// <summary>The room the part takes in the clip's own space, which its layout goes by (a clip that is centred, a part that
    /// stands below another). It is neither drawn nor hit.</summary>
    public void SetArea(RectD room)
    {
        Area = room;
        var g = area.graphics;
        g.clear();
        g.beginFill(0, 0);
        g.drawRect(room.X, room.Y, room.W, room.H);
        g.endFill();
    }

    public virtual void Join(UiStage stage) { }

    public virtual void Reset() { }

    /// <summary>The parts are objects on the clip, so a finger finds them as it finds a movie's.</summary>
    public WindowLook Look(double x, double y) => WindowTargets.At(Player, controller.ShownPart, controller.Movie, x, y);

    /// <summary>The controller lets go of this host, unless another one or the movie has taken its place.</summary>
    public virtual void Release()
    {
        if (controller.PartHost == this) controller.PartHost = null;
    }
}
