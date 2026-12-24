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

    MessageBoxData phoneMenuBox;        // the message box that is up

    void WatchPhoneMenuBoxes(bool on)
    {
        MessageBoxQueue.ShownChanged -= OnBoxOverPhoneMenu;
        if (!on) return;
        phoneMenuBox = MessageBoxQueue.Current();
        MessageBoxQueue.ShownChanged += OnBoxOverPhoneMenu;
    }

    /// <summary>A message box that comes up closes the menu for fingers, as every opening dialog does in the client
    /// (UIDialog::FUN_141924680, uidialog.cpp:445): the box waits for an answer. The event comes for a box that goes too.</summary>
    void OnBoxOverPhoneMenu()
    {
        var box = MessageBoxQueue.IsIdle ? null : MessageBoxQueue.Current();
        bool came = box != null && box != phoneMenuBox;
        phoneMenuBox = box;
        if (came && phoneMenuFor != null && popupMenu is { IsClosed: false }) popupMenu.ClosePopup();
    }

    const float OwnFigure = 150f;       // the height of one's own figure, in the field's units
    const float PlayerTapMm = 1.5f;      // so far beside a player a tap still means it

    /// <summary>A tap on another player in the world opens its menu, by the rules of the right click there (<see cref="OnFieldRightMouseDown"/>).
    /// Only on a phone, and not in a fight or beside another finger on the controls: the open menu takes the move and skill keys. In a fight a
    /// held finger opens it (<see cref="TouchFieldHold"/>).</summary>
    bool TouchPlayerTap(Vector2 at)
    {
        if (!PhoneMenuChosen || !TouchRoute.TapMayOpenMenu(TouchFight, touchReader.AnyFinger) || !FieldPopupAllowed(out var me, out var camera)) return false;
        int id = TouchPlayerAt(at, me, camera);
        if (id == 0) return false;
        PhoneWindows.Pressed(at);
        return OpenPlayerPopup(() =>
        {
            var menu = EnsurePopupMenu();
            PlaceFieldPopup(menu, camera);
            return menu;
        }, id) && popupMenu is { IsClosed: false };
    }

    /// <summary>The other player a finger at this place means, 0 for none: not where the click has something of its own under it, and one's
    /// own figure in front of the other player counts as nobody.</summary>
    int TouchPlayerAt(Vector2 at, Player me, Camera3D camera)
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live || Field.Active?.MousePicksAt(at) == true) return 0;
        var tap = new PlayerTap(new(at.X, at.Y), PlayerTapMm * touchLayout.PxPerMm);
        foreach (var pc in live.FieldPcsNow)
        {
            if (pc.Root is { } root && IsInstanceValid(root)) Figure(ref tap, pc.ObjectId, root.GlobalPosition, pc.Anchor(), live.PcUnseen(pc.ObjectId));
        }
        Figure(ref tap, 0, me.GlobalPosition, me.GlobalPosition + Vector3.Up * OwnFigure, false);
        return tap.Id;

        void Figure(ref PlayerTap tap, int who, Vector3 foot, Vector3 head, bool unseen)
        {
            if (camera.IsPositionBehind(foot) || camera.IsPositionBehind(head)) return;
            Vector2 a = camera.UnprojectPosition(foot), b = camera.UnprojectPosition(head);
            tap.Add(who, new(a.X, a.Y), new(b.X, b.Y), unseen);
        }
    }
}
