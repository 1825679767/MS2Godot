using Godot;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;

namespace Ms2Godot.Ui.Native;

/// <summary>The phone guild window's picture: its parts, and the storage's slots as the controller fills them.</summary>
sealed partial class PhoneGuildCanvas : PhoneCanvas
{
    static readonly StringName NodeName = "PhoneGuildCanvas";
    /// <summary>What it draws, and the pictures and letters it draws it with (for the scripted runs and the picture check).</summary>
    public PhoneGuildWindow Window { get; }
    public PhoneSet Set { get; }
    readonly BagSlotLook look = new();

    public PhoneGuildCanvas(PhoneGuildHost host, UiAssets assets, PhoneSet set, Func<string, Texture2D> image, Action<string> missing)
        : base(GuildCanvas.Movie, host, assets, set.Art, set.Ink, image, missing)
    {
        (Window, Set) = (host.Window, set);
        Name = NodeName;
        Window.PictureShape = path => image(path) is { } t && t.GetHeight() > 0 ? t.GetWidth() / (double)t.GetHeight() : 0;
    }

    protected override BagSlotLook LookOf(PhoneArea area, PhonePart part)
    {
        if (part.Binding == null) return null;
        Window.Guild.ReadSlot(part.Binding, look);
        return look;
    }
}
