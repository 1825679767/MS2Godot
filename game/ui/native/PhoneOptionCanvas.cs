using Godot;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;

namespace Ms2Godot.Ui.Native;

/// <summary>The picture of the options for fingers.</summary>
sealed partial class PhoneOptionCanvas : PhoneCanvas
{
    static readonly StringName NodeName = "PhoneOptionCanvas";
    /// <summary>What it draws, and the pictures and letters it draws it with (for the check of the drawn options).</summary>
    public PhoneOptionWindow Window { get; }
    public PhoneSet Set { get; }

    public PhoneOptionCanvas(PhoneOptionHost host, UiAssets assets, PhoneSet set, Func<string, Texture2D> image, Action<string> missing)
        : base(OptionCanvas.Movie, host, assets, set.Art, set.Ink, image, missing)
    {
        (Window, Set) = (host.Window, set);
        Name = NodeName;
    }
}
