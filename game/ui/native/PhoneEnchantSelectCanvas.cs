using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>Draws <see cref="PhoneEnchantSelectWindow"/>.</summary>
sealed partial class PhoneEnchantSelectCanvas : PhoneCanvas
{
    static readonly StringName NodeName = "PhoneEnchantSelectCanvas";
    public PhoneEnchantSelectWindow Window { get; }
    public PhoneSet Set { get; }

    public PhoneEnchantSelectCanvas(PhoneEnchantSelectHost host, UiAssets assets, PhoneSet set, Func<string, Texture2D> image, Action<string> missing)
        : base("uienchantselectdialog", host, assets, set.Art, set.Ink, image, missing) => (Window, Set, Name) = (host.Window, set, NodeName);
}
