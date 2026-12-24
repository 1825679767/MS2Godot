using Godot;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using Ms2.Ui.Touch;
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

    const float PlayerTapMm = 1.5f;      // so far beside a player a tap still means it

    /// <summary>A tap on another player in the world opens its menu, by the rules of the right click there (<see cref="OnFieldRightMouseDown"/>).
    /// Only on a phone, and not where the click has something of its own under it.</summary>
    bool TouchPlayerTap(Vector2 at)
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live || !PhoneMenuChosen || Field.Active?.MousePicksAt(at) == true) return false;
        if (!FieldPopupAllowed(out _, out var camera)) return false;
        float best = PlayerTapMm * touchLayout.PxPerMm;
        int id = 0;
        foreach (var pc in live.FieldPcsNow)
        {
            if (pc.Root is not { } root || !IsInstanceValid(root)) continue;
            Vector3 foot = root.GlobalPosition, head = pc.Anchor();
            if (camera.IsPositionBehind(foot) || camera.IsPositionBehind(head)) continue;
            Vector2 a = camera.UnprojectPosition(foot), b = camera.UnprojectPosition(head);
            float d = TouchRoute.Beside(new(at.X, at.Y), new(a.X, a.Y), new(b.X, b.Y));
            if (d < best) (best, id) = (d, pc.ObjectId);
        }
        if (id == 0 || live.PopupTargetOf(id, (cid, picture) => Ms2Godot.Net.ProfileImageService.Images.Path(cid, picture, true)) is not { } target) return false;
        PhoneWindows.Pressed(at);
        var menu = EnsurePopupMenu();
        PlaceFieldPopup(menu, camera);
        OpenOtherPlayerPopup(menu, id, target);
        return !menu.IsClosed;
    }
}
