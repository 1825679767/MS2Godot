using Godot;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;

namespace Ms2Godot.Ui.Native;

/// <summary>The picture of the choice of the guild's house for fingers: its parts.</summary>
sealed partial class PhoneGuildHouseCanvas : PhoneCanvas
{
    static readonly StringName NodeName = "PhoneGuildHouseCanvas";
    public PhoneGuildHouseWindow Window { get; }
    /// <summary>The pictures and letters it draws with (for the scripted runs).</summary>
    public PhoneSet Set { get; }

    public PhoneGuildHouseCanvas(PhoneGuildHouseHost host, UiAssets assets, PhoneSet set, Func<string, Texture2D> image, Action<string> missing)
        : base(GuildHouseCanvas.Movie, host, assets, set.Art, set.Ink, image, missing)
    {
        (Window, Set) = (host.Window, set);
        Name = NodeName;
        Window.PictureShape = path => image(path) is { } t && t.GetHeight() > 0 ? t.GetWidth() / (double)t.GetHeight() : 0;
    }
}
