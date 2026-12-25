using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>The enchant window's own drawing (<see cref="Native.EnchantCanvas"/>) and when the movie's window opens instead: with the
/// option "Original windows", or when the player's UI packs lack a part.</summary>
public partial class HudScene
{
    Native.NativeWindowArt enchantArt;
    Task<Native.NativeWindowArt> enchantArtStarted;
    bool enchantArtBroken;

    /// <summary>The enchant window and the one that changes attributes are drawn from one movie's pictures.</summary>
    static void AskEnchantArt(Native.NativePictures pics)
    {
        Native.EnchantCanvas.Ask(pics);
        Native.RemakeCanvas.Ask(pics);
    }

    /// <summary>The pictures are flattened on a worker, so the first open only draws.</summary>
    void PrepareEnchantArt()
    {
        if (!Settings.OriginalInventory && !enchantArtBroken && assets != null)
            enchantArtStarted = Native.NativeWindowArt.Start(assets, Native.EnchantCanvas.Movie, AskEnchantArt);
    }

    Native.NativeWindowArt EnchantArt()
    {
        if (Settings.OriginalInventory || enchantArtBroken) return null;
        try { enchantArt ??= Native.NativeWindowArt.Finish(enchantArtStarted, assets, Native.EnchantCanvas.Movie, AskEnchantArt); }
        catch (Exception e) { RefuseEnchantArt(e.Message); }
        enchantArtStarted = null;
        if (enchantArt?.Pictures.Broken is { } what) RefuseEnchantArt(what);
        return enchantArt;
    }

    void RefuseEnchantArt(string what)
    {
        GD.PushWarning($"enchant: the original window opens, the UI packs lack a part of the new one ({what})");
        enchantArt?.EndReads();
        enchantArt = null;
        enchantArtBroken = true;
    }

    /// <summary>The window's view: drawn natively, else the movie. <paramref name="again"/> opens it once more when a part turns out to be
    /// missing while it is drawn.</summary>
    MovieDialog NewEnchantView(ItemEnchantDialogController c, Action again)
    {
        c.Native = null;
        var art = EnchantArt();
        if (art != null && PhoneEnchantSet() is { } set) return NewPhoneEnchantView(c, set, art, again);
        var native = art != null ? new EnchantWindowHost(c) : null;
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: native);
        if (native != null)
            m.View.ShowNative(new Native.EnchantCanvas(native, assets, art, m.View.ResolveImage, what =>
            {
                RefuseEnchantArt(what);
                if (itemEnchantMovie == m && IsInsideTree()) again();
            }));
        return m;
    }

    // ---- on a phone

    bool enchantPhoneBroken;             // the player's UI packs lack a picture that it draws

    PhoneSet PhoneEnchantSet() => !enchantPhoneBroken && assets != null && PhoneUi.Chosen(GetWindow())
        ? PhoneUi.For(assets, GetWindow(), PhoneUpgradeWindow.LayoutWidth) : null;

    /// <summary>The enchant window for fingers while it is open.</summary>
    PhoneEnchantWindow PhoneEnchant => itemEnchant is { IsClosed: false } && itemEnchantMovie?.View?.Native is Native.PhoneEnchantCanvas c ? c.Window : null;

    void RefusePhoneEnchant(string what)
    {
        GD.PushWarning($"enchant: the desktop's window opens, the UI packs lack a part of the phone's ({what})");
        enchantPhoneBroken = true;
    }

    MovieDialog NewPhoneEnchantView(ItemEnchantDialogController c, PhoneSet set, Native.NativeWindowArt art, Action again)
    {
        var host = new PhoneEnchantHost(c, new PhoneEnchantWindow(set.Kit()));
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: host);
        m.View.ShowNative(new Native.PhoneEnchantCanvas(host, assets, set, art.Pictures, m.View.ResolveImage, what =>
        {
            RefusePhoneEnchant(what);
            if (itemEnchantMovie == m && IsInsideTree()) again();
        }));
        return m;
    }

    /// <summary>Lays the open window out for the screen as it is now, on the item that is chosen.</summary>
    void RelayoutPhoneEnchant()
    {
        if (PhoneEnchant != null) ReopenItemEnchant();
        if (PhoneRemake != null) reopenItemRemake();
        RelayoutPhoneEnchantSelect();
    }

    /// <summary>Opens the open window once more, drawn the way that is chosen now.</summary>
    Action reopenItemEnchant;
    void ReopenItemEnchant() => reopenItemEnchant?.Invoke();

    /// <summary>"Original windows" was switched: an open window changes at once.</summary>
    void ShowEnchantWindow()
    {
        ShowEnchantSelectAsChosen();
        if (itemEnchantMovie != null && itemEnchant != null && (itemEnchant.Native != null) == Settings.OriginalInventory) ReopenItemEnchant();
        if (itemRemakeMovie != null && itemRemake != null && (itemRemake.Native != null) == Settings.OriginalInventory) reopenItemRemake?.Invoke();
    }
}
