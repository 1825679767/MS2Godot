using Godot;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Ui.Launch;

/// <summary>The game's logo over the server list: the picture the client's own logo clip shows.</summary>
sealed partial class ServerLogo : Node2D
{
    internal const string Movie = "commonimage";
    const string Symbol = "logo_cbt";
    internal static void Ask(NativePictures p) => p.Get(Symbol);

    readonly NativeWindowArt art;
    readonly NativePicture picture;

    public ServerLogo(NativeWindowArt art)
    {
        this.art = art;
        Name = "ServerLogo";
        art.Opened();
        picture = art.Pictures.Get(Symbol);
        TreeExiting += art.Closed;
    }

    internal bool Empty => picture.Bounds.Size.X <= 0 || picture.Bounds.Size.Y <= 0;

    public override void _Draw() { picture.Draw(GetCanvasItem(), Vector2.Zero); art.Drawn(); }

    /// <summary>In the middle of a room on the screen, as large as it can be there.</summary>
    internal void Place(Rect2 room)
    {
        var own = picture.Bounds;
        float k = Math.Min(room.Size.X / own.Size.X, room.Size.Y / own.Size.Y);
        (Scale, Position) = (new Vector2(k, k), room.GetCenter() - own.GetCenter() * k);
    }
}
