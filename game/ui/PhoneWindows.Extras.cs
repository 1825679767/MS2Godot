using Godot;
using Ms2.Avm2.Flash;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Touch;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Ui;

/// <summary>What goes with the windows on a touch screen: the popup menu at the finger, the tooltips beside what they tell about,
/// the text field over the phone's keyboard, and the back key.</summary>
public partial class PhoneWindows
{
    // ---- the last pointer ----

    Vector2 fingerAt;
    bool byFinger;

    /// <summary>Where the last press was: the finger's point (the engine's own mouse place does not follow it) or the mouse.</summary>
    Vector2 Pointer => byFinger ? fingerAt : GetViewport().GetMousePosition();

    /// <summary>The same for what opens at it; null while no window is made larger.</summary>
    public static Vector2? LastPress => Active && instance is { } i && i.IsInsideTree() ? i.Pointer : null;

    /// <summary>A tap the touch controls took: no window saw that finger.</summary>
    public static void Pressed(Vector2 at) { if (Active && instance is { } i) (i.fingerAt, i.byFinger) = (at, true); }

    // ---- the popup menu ----

    MovieDialog menuDialog;
    AsDisplayObject menuList;
    Vector2 menuAt;

    bool MenuShown => menuDialog != null && IsInstanceValid(menuDialog) && !menuDialog.Released && menuDialog.Phone is { Shown: true };

    /// <summary>The lowest movie that takes the fingers now: the lit window, or the open popup menu where there is none.</summary>
    As3View Floor => Lit ?? (MenuShown ? menuDialog.View : null);

    /// <summary>A window or a popup menu is up: every finger is for it.</summary>
    public static bool TakesFingers => instance?.Floor != null;

    /// <summary>A popup menu is a list on the stage and no window: each one opened lies with its corner at the finger, at the
    /// windows' own scale.</summary>
    void FollowMenu(MovieDialog d, PopupMenuController c, bool look)
    {
        var list = Active ? c.ShownList : null;
        var i = d.Phone;
        if (list == null)
        {
            if (i is not { Shown: true }) return;
            i.Shown = false;
            menuList = null;
            if (!d.PlacesItself) d.FitTo(null);
            return;
        }
        i ??= d.Phone = new Info();
        if (list != menuList || !i.Shown)
        {
            (menuDialog, menuList, menuAt) = (d, list, Pointer);
            (i.Shown, i.Form, i.Age) = (true, form, 0);
        }
        if (d.PlacesItself) return;
        i.Age += GetProcessDeltaTime();
        if (i.Age > SettleSeconds && !look) return;
        var b = list.GetBounds(null);
        if (!(b.W > 0 && b.H > 0)) return;
        i.PcScale = d.PcPlace.Scale;
        i.Box = new FitBox((float)b.X, (float)b.Y, (float)b.W, (float)b.H);
        d.FitTo(WindowFit.Anchored(i.Box, menuAt.X, menuAt.Y, area, WindowFit.MaxScale(form, i.PcScale, screen.PxPerMm)));
    }

    // ---- the tooltips ----

    /// <summary>The tooltips' movie at the windows' scale and inside the safe sides; it can be made after the screen was read.</summary>
    void ScaleTooltips()
    {
        if (Active) TooltipLayer.SetScale(WindowFit.FullScale(form, UiScale.For(screen.Size), screen.PxPerMm, screen.Size.X, screen.Size.Y), area.X, screen.Size.X - area.Right);
        else TooltipLayer.SetScale(0f, 0f, 0f);
    }

    /// <summary>A point of a movie's stage in the tooltip movie's units, wherever the two are drawn.</summary>
    static (double X, double Y) TooltipPoint(UiHost host, double x, double y)
    {
        if (TooltipLayer.LayerMovie?.View is not { } tip || !tip.IsInsideTree()) return (x, y);
        Transform2D from = default;
        bool found = false;
        foreach (var d in MovieDialog.Open)
        {
            if (d.Host != host || d.View is not { } v || !v.IsInsideTree()) continue;
            (from, found) = (v.GetGlobalTransformWithCanvas(), true);
            break;
        }
        if (!found) return (x, y);
        var p = tip.GetGlobalTransformWithCanvas().AffineInverse() * (from * new Vector2((float)x, (float)y));
        return (p.X, p.Y);
    }

    // ---- the text field and the phone's keyboard ----

    MovieDialog lifted;
    float lift;
    readonly KeyboardEnd keyboardEnd = new();

    /// <summary>The movie with the text field goes up while the keyboard would cover the field. A keyboard the player closed takes
    /// the field's focus with it, so the next tap on the field opens it again.</summary>
    void FollowKeyboard(double delta)
    {
        float height = TouchDisplay.Keyboard(GetViewport());
        MovieDialog d = null;
        float by = 0f;
        var field = As3View.FocusedInputField(out var view);
        if (keyboardEnd.Tick(field, field == null ? 0 : FrontEndPadLayer.KeyboardVersion(field), height > 0f, delta) && !SystemKeyboard.HardwareKeyboard) view.Player.SetFocus(null, "mouse");
        else if (height > 0f && field != null && Lifts(view))
        {
            var owner = (MovieDialog)view.GetParent();
            var r = view.FieldScreenRect(field);
            float now = Raise(owner);
            by = WindowFit.Lift(r.Position.Y + now, r.End.Y + now + WindowFit.MarginMm * screen.PxPerMm, area.Y, screen.Size.Y - height);
            if (by > 0f) d = owner;
        }
        if (d == lifted && by == lift) return;
        var old = lifted;
        (lifted, lift) = (d, by);
        PutBack(old);
        if (d != old) PutBack(d);
    }

    /// <summary>The movie with the field goes up here; for any other field the whole picture does (<see cref="FrontEndPadLayer"/>).</summary>
    internal static bool Lifts(As3View view) => Active && view?.GetParent() is MovieDialog { Released: false, TakesScreen: false };

    /// <summary>How far the window with the field is up now.</summary>
    internal static float LiftNow => instance?.lift ?? 0f;

    /// <summary>The pixels the movie is up: the one with the field, and the window beside it.</summary>
    float Raise(MovieDialog d) =>
        lifted != null && (d == lifted || (d.Phone is { } i && (i.Left == lifted || i.Right == lifted) && Partner(lifted) != null)) ? lift : 0f;

    /// <summary>Draws the movie at its place, up by <see cref="Raise"/>; null is the client's own place.</summary>
    void Put(MovieDialog d, FitPlace? at)
    {
        float up = Raise(d);
        if (up > 0f)
        {
            var p = at ?? d.PcPlace;
            at = p with { Y = p.Y - up };
        }
        d.FitTo(at);
    }

    void PutBack(MovieDialog d)
    {
        if (d == null || !IsInstanceValid(d) || d.Released) return;
        if (d.Phone is { Shown: true, Form: not WindowForm.Pc }) Arrange();
        else Put(d, null);
    }

    /// <summary>The window a talk opened, before the talk: the enchant window passes the Escape key, which would end the talk behind it
    /// and leave the window.</summary>
    bool CloseOverTalk()
    {
        if (talkBehind == null || Gone(talkBehind) || front == null || Gone(front) || front == talkBehind || !MessageBoxQueue.IsIdle) return false;
        var c = front.Host.Controller;
        if (!c.EscapeKey()) c.Close();
        return true;
    }

    // ---- the back key ----

    /// <summary>The phone's back key or gesture is the client's Escape: it closes the open list or the top window, and with none open
    /// the game menu comes. The page before the login takes its own steps.</summary>
    void GoBack()
    {
        if (OwnWindow.GoBack(GetTree().Root)) return;
        if (CloseMenu()) return;
        if (GetTree().CurrentScene is LauncherScene page && page.GoBack()) return;
        if (As3View.FocusedInputField(out var view) != null)
        {
            bool window = view.GetParent() is MovieDialog { Phone: { Form: not WindowForm.Pc } or { Own: true } } or MovieDialog { AsksOverDark: true };
            view.Player.SetFocus(null, "mouse");
            // one step for each press: with the keyboard up that is the keyboard
            if (!window || TouchDisplay.Keyboard(GetViewport()) > 0f) return;
        }
        if (CloseOverTalk()) return;
        SendKey(true);
        SendKey(false);
    }

    /// <summary>Marked as made here: a real key puts the touch controls away.</summary>
    static void SendKey(bool down)
    {
        using var k = new InputEventKey { Device = (int)InputEvent.DeviceIdEmulation, Keycode = Key.Escape, PhysicalKeycode = Key.Escape, Pressed = down };
        Input.ParseInputEvent(k);
    }
}
