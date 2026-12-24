using Godot;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;

namespace Ms2Godot.Ui.Native;

/// <summary>The picture of the player menu for fingers.</summary>
sealed partial class PhoneMenuCanvas : PhoneCanvas
{
    static readonly StringName NodeName = "PhoneMenuCanvas";
    /// <summary>What it draws, and the pictures and letters it draws it with (for the check of the drawn menu).</summary>
    public PhoneMenuWindow Window { get; }
    public PhoneSet Set { get; }

    public PhoneMenuCanvas(string movie, PhoneMenuHost host, UiAssets assets, PhoneSet set, Func<string, Texture2D> image, Action<string> missing)
        : base(movie, host, assets, set.Art, set.Ink, image, missing)
    {
        (Window, Set) = (host.Window, set);
        Name = NodeName;
    }
}
