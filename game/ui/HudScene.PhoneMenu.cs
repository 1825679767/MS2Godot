using Godot;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Ui;

/// <summary>The popup menu's two forms: the movie, and on a phone the menu for fingers (<see cref="PhoneMenuWindow"/>). Both show what the
/// one controller lists. The form is read at each open.</summary>
public partial class HudScene
{
    bool phoneMenuBroken;                // the menu for fingers lacked a picture: the movie's opens instead
    /// <summary>The screen and the text size the menu for fingers was made for; null while the movie shows the menu.</summary>
    ((int, int, int, int, int) Screen, int Text)? phoneMenuFor;
    ((int, int, int, int, int), int) PhoneMenuNow => (PhoneUi.ScreenOf(GetWindow()).Layout, Settings.TextSize);

    bool PhoneMenuChosen => !phoneMenuBroken && PhoneUi.Chosen(GetWindow());

    /// <summary>The menu's dialog in the form the options and the screen ask for.</summary>
    MovieDialog NewPopupMenuView(PopupMenuController c)
    {
        var window = ScreenMode.PixelSize(GetWindow());
        phoneMenuFor = null;
        if (!PhoneMenuChosen || PhoneUi.For(assets, GetWindow(), PhoneMenuWindow.LayoutWidth) is not { } set) return new MovieDialog(assets, c, popupMenuModel, window);
        phoneMenuFor = PhoneMenuNow;
        var stage = UiScale.MovieStage(window);
        var host = new PhoneMenuHost(c, new PhoneMenuWindow(set.Kit()), stage.X, stage.Y) { Finger = () => PhoneWindows.LastPress is { } p ? (p.X, p.Y) : null };
        var m = new MovieDialog(assets, c, popupMenuModel, window, native: host);
        m.View?.ShowNative(new PhoneMenuCanvas(c.Movie, host, assets, set, m.View.ResolveImage, what =>
        {
            GD.PushWarning($"popup menu: the original opens, the phone's lacks a picture ({what})");
            phoneMenuBroken = true;
            if (IsInsideTree()) popupMenu?.ClosePopup();
        }));
        return m;
    }

    /// <summary>Before an open: another form when the option, the screen or its edges changed since the last one.</summary>
    void FollowPopupMenuForm()
    {
        bool same = PhoneMenuChosen ? phoneMenuFor == PhoneMenuNow : phoneMenuFor == null;
        if (same || !IsInstanceValid(popupMovie)) return;
        popupMenu.ClosePopup();
        popupMovie = popupMovie.ReplacedBy(() => NewPopupMenuView(popupMenu));
    }

    /// <summary>The window or the UI scale changed: the menu for fingers is made anew at its next open.</summary>
    void DropPhoneMenuLayout()
    {
        if (phoneMenuFor == null) return;
        popupMenu?.ClosePopup();
        phoneMenuFor = default(((int, int, int, int, int), int));
    }

    /// <summary>The open menu for fingers closes when the screen's edges are other ones: it may lie under them.</summary>
    void WatchPhoneMenu()
    {
        if (phoneMenuFor != null && popupMenu is { IsClosed: false } && phoneMenuFor != PhoneMenuNow) popupMenu.ClosePopup();
    }
}
