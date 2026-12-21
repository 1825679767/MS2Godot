using System.Collections.Generic;
using Godot;
using Ms2.Ui;
using Ms2.Ui.Accessibility;
using Ms2.Ui.Hud;
using AS = Godot.AccessibilityServer;
using FlashPlayer = Ms2.Avm2.Flash.Player;

namespace Ms2Godot.Ui;

/// <summary>
/// The screen reader (options, Interface tab, Accessibility, "Screen reader"; off by default, and then this node does not
/// exist, so off costs nothing). It takes the top-most open window it can read (login, character select, the system menu,
/// game options, message boxes and NPC talk; the HUD game menu once Ctrl+Tab steps into it) and moves a focus over its
/// controls with Tab / Shift+Tab and the arrows; Enter or Space presses the focused control and Left / Right step a slider
/// (<see cref="ScreenReaderFocus"/>, read by <see cref="UiReader"/>). In the front end pad buttons reach it as the keys the
/// pad layer sends; in the field HudScene hands it the pad buttons first (<see cref="PadKey"/>). While a text field has the
/// keyboard (the chat line, a field of a movie) its keys stay the field's.
/// <para>With a system screen reader running (AT-SPI, Narrator, VoiceOver through AccessKit) the window and its controls are
/// published as accessibility elements and the focused control is the focused element, so the screen reader speaks them.
/// Without one, each line is spoken through the system voice (<see cref="GameTts.SpeakUi"/>).</para>
/// <para>Own feature: the original client has no screen reader. The window is looked for every
/// <see cref="ScreenReaderFocus.PollFrames"/> frames; nothing is allocated per frame while the window is unchanged.</para>
/// </summary>
public partial class ScreenReaderLayer : Node
{
    static ScreenReaderLayer instance;

    readonly ScreenReaderFocus focus = new();
    readonly System.Func<FlashPlayer, bool> pick;
    readonly List<Rid> elements = new();
    As3View view;
    UiController window;
    bool engaged;          // Ctrl+Tab stepped into the HUD game menu
    bool at;               // a system screen reader is running
    int poll;
    int shownVersion = -1, builtItems = -1;
    Rid live;
    string liveIntro = "";
    As3View liveView;

    ScreenReaderLayer()
    {
        pick = Pick;
        focus.Speak = Say;
    }

    /// <summary>The layer while the option is on, else null.</summary>
    public static ScreenReaderLayer Instance => instance != null && IsInstanceValid(instance) ? instance : null;

    /// <summary>The reader's focus (tests and the live check read it).</summary>
    public ScreenReaderFocus Focus => focus;

    /// <summary>Ctrl+Tab stepped into the HUD game menu (the live check reads it).</summary>
    public bool Engaged => engaged;

    /// <summary>Makes or drops the layer to match <see cref="Settings.ScreenReader"/> (at start, when the option changes and
    /// when the settings are loaded again). Turned on and off again before the deferred add ran, the layer is freed then.</summary>
    public static void Sync()
    {
        bool on = Settings.ScreenReader;
        if (on == (Instance != null)) return;
        if (on)
        {
            if (Engine.GetMainLoop() is not SceneTree { Root: { } root }) return;
            var layer = new ScreenReaderLayer { Name = "ScreenReaderLayer", ProcessMode = ProcessModeEnum.Always };
            instance = layer;
            // deferred: the root may be busy setting up its children
            Callable.From(() =>
            {
                if (!IsInstanceValid(layer) || layer.GetParent() != null) return;
                if (ReferenceEquals(instance, layer) && IsInstanceValid(root)) root.AddChild(layer);
                else layer.Free();
            }).CallDeferred();
        }
        else
        {
            var layer = instance;
            instance = null;
            // not in the tree yet: the deferred add frees it
            if (layer.IsInsideTree()) layer.QueueFree();
        }
    }

    /// <summary>A pad button in the field (HudScene asks before its own use, after the pad menu's): the reader keys of
    /// <see cref="ScreenReaderFocus.OfPad"/> while a window is read. Returns whether it was taken. (The pad has its own
    /// game menu, so there is no pad step into the HUD game menu.)</summary>
    public bool PadKey(int id)
    {
        if (focus.Reader == null || ScreenReaderFocus.OfPad(id) is not { } r) return false;
        if (FieldMoveKeys() && r != ReaderKey.Repeat) return false;
        return Press(r, Typing(), KeyFrom.Pad);
    }

    // a text field has the keyboard: a Godot one (the chat line) or a movie's
    static bool Typing() => UiFocus.IsTyping || InputBlock.TextFieldFocused() || As3View.FocusedInputField(out _) != null;

    static bool MenuShown()
    {
        var live = MovieDialog.Live;
        for (int i = 0; i < live.Count; i++)
            if (live[i] is GameMenuController m && Shown(m)) return true;
        return false;
    }

    bool FieldMoveKeys() => ScreenReaderFocus.MoveKeysStayInGame(window, MovieLayerHost.Layers.InFieldScene, engaged);

    bool Press(ReaderKey r, bool typing, KeyFrom from)
    {
        bool menu = window is GameMenuController;
        if (!focus.Key(r, typing, from)) return false;
        if (menu && r == ReaderKey.Activate) { engaged = false; poll = ScreenReaderFocus.PollFrames; }   // the menu opened a window
        return true;
    }

    /// <summary>The focused control's accessibility element while a window is read with a system screen reader running
    /// (asked by the root's first node, whose element the engine takes as the focus when no Control has it).</summary>
    public static bool FocusedElement(out Rid id)
    {
        id = default;
        var l = Instance;
        if (l == null || !l.at || l.focus.Index < 0 || l.focus.Index >= l.elements.Count) return false;
        id = l.elements[l.focus.Index];
        return id.IsValid;
    }

    public override void _ExitTree()
    {
        focus.Close();
        view = null;
        window = null;
        engaged = false;
        FreeElements();
        if (instance == this) instance = null;
    }

    public override void _Process(double delta)
    {
        if (++poll >= ScreenReaderFocus.PollFrames)
        {
            poll = 0;
            Look();
        }
        focus.Tick();
        if (at && focus.Version != shownVersion) QueueAccessibilityUpdate();
    }

    // the window to read: the top-most one the reader knows that takes the mouse
    void Look()
    {
        bool nowAt = AS.IsSupported() && DisplayServer.AccessibilityScreenReaderActive() == 1;
        if (nowAt != at) { at = nowAt; shownVersion = -1; QueueAccessibilityUpdate(); }
        var v = As3View.TopTaking(pick);
        var c = v == null ? null : ControllerOf(v.Player);
        if (ReferenceEquals(v, view) && ReferenceEquals(c, window)) return;
        view = v;
        window = c;
        if (c == null) { focus.Close(); engaged = false; return; }
        // first in line for the keys: the tree's last child gets _Input first
        var parent = GetParent();
        if (parent != null && GetIndex() != parent.GetChildCount() - 1) parent.MoveChild(this, -1);
        focus.Open(new UiReader(v.Player), v.Player.Stage);
    }

    bool Pick(FlashPlayer p)
    {
        var c = ControllerOf(p);
        // shown, not IsClosed: the front-end windows (login, character select) are never opened through the dialog's Open,
        // so they keep the closed state they start with while on screen
        if (c == null || !Shown(c)) return false;
        return c is GameMenuController ? engaged : Readable(c);
    }

    // the window's own visible flag: EntityShown asks the movie, where a window class's visible getter runs ActionScript
    // (a call frame, about 1 KB, every poll)
    static bool Shown(UiController c) => c.Host?.Entity is Ms2.Avm2.Flash.AsDisplayObject { visible: true };

    /// <summary>The windows the reader reads (the pilot set; the coverage report lists the rest).</summary>
    public static bool Readable(UiController c) => c is LoginDialogController or CharacterListController or SystemMenuController
        or GameOptionController or MessageBoxController or TalkCinematicController or GameMenuController;

    static UiController ControllerOf(FlashPlayer p)
    {
        var live = MovieDialog.Live;
        for (int i = 0; i < live.Count; i++)
            if (ReferenceEquals(live[i].Host?.Player, p)) return live[i];
        return null;
    }

    public override void _Input(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true } k || k.AltPressed || k.MetaPressed) return;
        var key = k.Keycode;
        if (k.CtrlPressed)
        {
            if (key != Key.Tab || k.Echo) return;
            // Ctrl+Tab steps into the HUD game menu and out again (elsewhere it is not the reader's)
            if (!engaged && !MenuShown()) return;
            engaged = !engaged;
            poll = ScreenReaderFocus.PollFrames;
            GetViewport().SetInputAsHandled();
            return;
        }
        if (focus.Reader == null) return;
        bool typing = Typing();
        if (key == Key.Escape && engaged && window is GameMenuController && !typing)
        {
            engaged = false;
            poll = ScreenReaderFocus.PollFrames;
            GetViewport().SetInputAsHandled();
            return;
        }
        ReaderKey? rk = key switch
        {
            Key.Tab => k.ShiftPressed ? ReaderKey.Previous : ReaderKey.Next,
            Key.Down => ReaderKey.Next,
            Key.Up => ReaderKey.Previous,
            Key.Right => ReaderKey.Increase,
            Key.Left => ReaderKey.Decrease,
            Key.Enter or Key.KpEnter or Key.Space when !k.Echo => ReaderKey.Activate,
            Key.F12 when !k.Echo => ReaderKey.Repeat,
            _ => null,
        };
        if (rk is not { } r) return;
        if ((key is Key.Up or Key.Down or Key.Left or Key.Right or Key.Space) && FieldMoveKeys()) return;
        if (key == Key.Space && focus.SpaceIsTheMovies(window)) return;
        if (!Press(r, typing, key == Key.Tab ? KeyFrom.Tab : KeyFrom.Key)) return;
        GetViewport().SetInputAsHandled();
    }

    void Say(string text, bool interrupt)
    {
        if (!at) GameTts.SpeakUi(text, interrupt);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationAccessibilityInvalidate)
        {
            elements.Clear();
            live = default;
            builtItems = -1;
            shownVersion = -1;
        }
        else if (what == NotificationAccessibilityUpdate) Publish();
    }

    // the window and its controls as accessibility elements: built when the controls change, their states each update
    void Publish()
    {
        var ae = GetAccessibilityElement();
        if (!ae.IsValid) return;
        shownVersion = focus.Version;
        var r = focus.Reader;
        bool open = at && r != null && view != null && IsInstanceValid(view);
        AS.UpdateSetRole(ae, open ? (window is GameMenuController ? AS.AccessibilityRole.MenuBar : AS.AccessibilityRole.Dialog) : AS.AccessibilityRole.Container);
        AS.UpdateSetName(ae, open ? focus.Intro : "");
        if (!open) { FreeElements(); return; }
        var items = focus.Items;
        if (builtItems != focus.ItemsVersion)
        {
            FreeElements();
            builtItems = focus.ItemsVersion;
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                var el = AS.CreateSubElement(ae, RoleOf(it.Role), -1);   // appended: the reading order
                elements.Add(el);
                int index = i;
                AS.UpdateAddAction(el, AS.AccessibilityAction.Focus, Callable.From((Variant _) => focus.FocusAt(index)));
                AS.UpdateAddAction(el, AS.AccessibilityAction.Click, Callable.From((Variant _) => { focus.FocusAt(index); focus.Key(ReaderKey.Activate); }));
                if (it.Role == ReaderRole.Slider)
                {
                    AS.UpdateAddAction(el, AS.AccessibilityAction.Increment, Callable.From((Variant _) => { focus.FocusAt(index); focus.Key(ReaderKey.Increase); }));
                    AS.UpdateAddAction(el, AS.AccessibilityAction.Decrement, Callable.From((Variant _) => { focus.FocusAt(index); focus.Key(ReaderKey.Decrease); }));
                }
            }
            // a new page of the same window (the next talk page) is announced; a new window is read as the focus enters it
            if (ReferenceEquals(liveView, view) && focus.Intro != liveIntro && focus.Intro.Length > 0)
            {
                live = AS.CreateSubElement(ae, AS.AccessibilityRole.StaticText, 0);
                AS.UpdateSetLive(live, AS.AccessibilityLiveMode.Assertive);
                AS.UpdateSetName(live, focus.Intro);
            }
            liveView = view;
            liveIntro = focus.Intro;
        }
        var xf = view.GetGlobalTransformWithCanvas();
        for (int i = 0; i < items.Count && i < elements.Count; i++)
        {
            var it = items[i];
            var el = elements[i];
            AS.UpdateSetName(el, it.Name);
            var b = it.Bounds;
            var a = xf * new Vector2((float)b.X, (float)b.Y);
            var z = xf * new Vector2((float)(b.X + b.W), (float)(b.Y + b.H));
            AS.UpdateSetBounds(el, new Rect2(a, z - a));
            AS.UpdateSetFlag(el, AS.AccessibilityFlags.Hidden, it.Clipped);
            AS.UpdateSetFlag(el, AS.AccessibilityFlags.Disabled, !r.Enabled(it));
            if (r.Checked(it) is { } on)
            {
                if (it.Role is ReaderRole.Tab or ReaderRole.ListItem) AS.UpdateSetListItemSelected(el, on);
                else AS.UpdateSetChecked(el, on);
            }
            if (it.Role == ReaderRole.Slider && r.Range(it) is { } range)
            {
                AS.UpdateSetNumRange(el, range.Min, range.Max);
                AS.UpdateSetNumStep(el, range.Step);
                AS.UpdateSetNumValue(el, range.Value);
            }
            if (it.Role is ReaderRole.Slider or ReaderRole.TextInput or ReaderRole.DropDown) AS.UpdateSetValue(el, r.Value(it));
        }
    }

    static AS.AccessibilityRole RoleOf(ReaderRole r) => r switch
    {
        ReaderRole.CheckBox => AS.AccessibilityRole.CheckBox,
        ReaderRole.RadioButton => AS.AccessibilityRole.RadioButton,
        ReaderRole.Tab => AS.AccessibilityRole.Tab,
        ReaderRole.ListItem => AS.AccessibilityRole.ListItem,
        ReaderRole.Slider => AS.AccessibilityRole.Slider,
        ReaderRole.TextInput => AS.AccessibilityRole.TextField,
        _ => AS.AccessibilityRole.Button,
    };

    void FreeElements()
    {
        for (int i = 0; i < elements.Count; i++)
            if (elements[i].IsValid) AS.FreeElement(elements[i]);
        elements.Clear();
        if (live.IsValid) AS.FreeElement(live);
        live = default;
        builtItems = -1;
    }
}
