using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>The Change Attributes window's own drawing (<see cref="Native.RemakeCanvas"/>). Its movie opens instead when the enchant
/// window's does: both are drawn from the same movie's pictures.</summary>
public partial class HudScene
{
    /// <summary>Opens the open window once more, drawn the way that is chosen now.</summary>
    Action reopenItemRemake;

    MovieDialog NewRemakeView(ItemRemakeOptionDialogController c)
    {
        c.Native = null;
        var art = EnchantArt();
        if (art != null && PhoneEnchantSet() is { } set) return NewPhoneRemakeView(c, set, art);
        var native = art != null ? new RemakeWindowHost(c) : null;
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: native);
        if (native != null)
            m.View.ShowNative(new Native.RemakeCanvas(native, assets, art, m.View.ResolveImage, what =>
            {
                RefuseEnchantArt(what);
                if (itemRemakeMovie == m && IsInsideTree()) reopenItemRemake?.Invoke();
            }));
        return m;
    }

    /// <summary>The Change Attributes window for fingers while it is open.</summary>
    PhoneRemakeWindow PhoneRemake => itemRemake is { IsClosed: false } && itemRemakeMovie?.View?.Native is Native.PhoneRemakeCanvas c ? c.Window : null;

    MovieDialog NewPhoneRemakeView(ItemRemakeOptionDialogController c, PhoneSet set, Native.NativeWindowArt art)
    {
        var host = new PhoneRemakeHost(c, new PhoneRemakeWindow(set.Kit()));
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: host);
        m.View.ShowNative(new Native.PhoneRemakeCanvas(host, assets, set, art.Pictures, m.View.ResolveImage, what =>
        {
            RefusePhoneEnchant(what);
            if (itemRemakeMovie == m && IsInsideTree()) reopenItemRemake?.Invoke();
        }));
        return m;
    }
}
