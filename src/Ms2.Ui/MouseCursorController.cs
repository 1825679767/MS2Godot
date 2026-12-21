using Ms2.Avm2;

namespace Ms2.Ui;

/// <summary>
/// GFxMovieMouseCursor (gfxui/gfxmoviemousecursor.cpp; movie id 6, ./Data/Resource/gfx/CommonMouseCursor.gfx,
/// gfxmanager.cpp:91, 521, loaded by LoadMouseCursorMovie :1151). This is the C++ side of the software cursor movie the
/// client loads once for the run. The movie's root sends "initializeClass"(root, cursor) (vfunc_4 :62-75), and the cursor
/// clip (scaleform.ms2.entity.MouseCursor) becomes the ASMouseCursor (gfxui/asmousecursor.cpp). That clip follows the
/// stage's mouse and shows one labelled frame of its m_enums: hand, disable, move, text, rotate, drag, resizeLT, resizeRT,
/// sell, talk, gamepad, interact. The other movies' "MouseCursor" calls come here (GFxMovieMain::vfunc_4,
/// gfxmoviemain.cpp:139-146, <see cref="UiHost.MouseCursor"/>).
/// </summary>
public sealed class MouseCursorController : UiController, ITooltipMovie
{
    public override string Movie => "CommonMouseCursor";
    protected override string EntityMethod => "changeType";
    protected override bool IsDialog => false;
    public override int LoadLayer => -1;   // its own movie (gfxmanager.cpp:1151), in no layer
    /// <summary>A GFxMovie, no UISwfEntity: no load visibility step.</summary>
    public override bool LoadSetsVisibility => false;

    /// <summary>The cursor types (Unk_MouseCursorType): the hand, and interact, the one the mouse picks' hover sets
    /// (CMouseController::UpdateHover, unit_140ad1860_mousecontroller.cpp:690-698).</summary>
    public const int Hand = 0, Interact = 0xb;

    AsObject root;                  // m_90
    AsObject cursor;                // m_30, the ASMouseCursor

    /// <summary>Counts the calls that can change the shown cursor (<see cref="Call"/>, <see cref="ChangeType"/>,
    /// <see cref="Unlock"/>, <see cref="SetText"/>), so a reader of the type (the system cursor option,
    /// <see cref="SystemCursorShapes"/>) asks the clip only after one came, not every frame.</summary>
    public int Revision { get; private set; }

    /// <summary>The cursor clip is known (initializeClass came).</summary>
    public bool Ready => cursor != null;

    /// <summary>Raised once the cursor clip is known.</summary>
    public event System.Action CursorReady;

    static bool Is(string a, string b) => string.Equals(a, b, System.StringComparison.OrdinalIgnoreCase);

    /// <summary>vfunc_4 @0x1422f2a50: "initializeClass"(root, cursor) keeps both; the cursor becomes the movie's mouse cursor
    /// (SetMouseCursor).</summary>
    public override bool OnMovieEvent(string ev, object[] args)
    {
        if (!Is(ev, "initializeClass")) return false;
        if (args.Length > 1)
        {
            root = args[0] as AsObject;
            cursor = args[1] as AsObject;
            if (cursor != null) { ApplyScale(); CursorReady?.Invoke(); }
        }
        return true;
    }

    /// <summary>vfunc_3 @0x1422f2730 (nothing before the cursor is known): "fireCursorEvent"(type), "setText"(text) and
    /// "fireCursorMouseEvent"(label) go to the cursor clip.</summary>
    public void Call(string method, object[] args)
    {
        if (cursor == null || args.Length < 1) return;
        Revision++;
        if (Is(method, "fireCursorEvent")) Host.Invoke(cursor, "fireCursorEvent", args[0]);
        else if (Is(method, "setText")) SetText(args[0] as string);
        else if (Is(method, "fireCursorMouseEvent") && args[0] is string label) Host.Invoke(cursor, "fireCursorMouseEvent", label);
    }

    /// <summary>
    /// main.gfx's scaleform.ms2.delegate.DelegateMouseCursor (made by scaleform.ms2.Main on its stage) listens on the stage for
    /// MOUSE_DOWN and MOUSE_UP. GFxManager::HandleWindowMessage (gfxmanager.cpp:942-956) hands every window message to every
    /// movie, so these come for every left press and release, on a dialog or on the field. handlerMouseDown: checkTargetDown
    /// (only a slot with content under the press changes the type, to drag), then fireCursorMouseEvent("down"). Each call is
    /// ExternalInterface "MouseCursor" (GFxMovieMain::vfunc_4, gfxmoviemain.cpp:139-146), here <see cref="Call"/>. The cursor
    /// clip plays its shown cursor's "down" label (the hand's m_hand: down at frame 21).
    /// </summary>
    public void MouseDown() => Call("fireCursorMouseEvent", DownArgs);

    /// <summary>
    /// DelegateMouseCursor.handlerMouseUp: checkTargetUp, whose last branch, for a target none of its tests take (the stage, a
    /// plain clip), is fireCursorEvent(CURSOR_HAND): the hand again, whatever was shown. Then fireCursorMouseEvent("up"): the
    /// shown cursor's "up" label (the hand's frame 31). In the client, over a mouse pick UpdateHover sets interact back only
    /// at its next 100 ms check, so the hand flickered for up to 100 ms after each click on an npc, portal or object; here
    /// interact stays while the last hover check still found a pick under the mouse (<see cref="KeepOnRelease"/>).
    /// </summary>
    public void MouseUp()
    {
        if (HoverKind == 0 || !KeepOnRelease(GetCursorType(), HoverKind)) Call("fireCursorEvent", HandArgs);   // no pick: no type to ask
        Call("fireCursorMouseEvent", UpArgs);
    }

    /// <summary>The kind of mouse pick under the mouse at the last hover check (CMouseController::UpdateHover's GetCursorKind,
    /// every 100 ms; 0 = none or over the UI). The field's mouse control sets it.</summary>
    public int HoverKind { get; set; }

    /// <summary>A release keeps the shown type instead of the hand: only interact, while the last hover check still found a
    /// pick (<paramref name="hoverKind"/> not 0), the type that check would set again (<see cref="HoverType"/>).</summary>
    public static bool KeepOnRelease(int current, int hoverKind) => current == Interact && hoverKind != 0;

    static readonly object[] DownArgs = { "down" }, UpArgs = { "up" }, HandArgs = { (uint)Hand };

    float scale = 1f;
    bool scaled;

    /// <summary>Port extension, the cursor size option (<see cref="Ms2.Formats.Options.CursorSizeOptions"/>): the cursor clip's
    /// scale about its origin (the point at the mouse), so the art and its hotspot grow together. At 1 the clip is left as the
    /// movie made it.</summary>
    public float Scale
    {
        get => scale;
        set
        {
            if (value == scale) return;
            scale = value;
            ApplyScale();
        }
    }

    void ApplyScale()
    {
        if (cursor == null || (!scaled && scale == 1f)) return;
        scaled = true;
        Revision++;
        Host.Set(cursor, "scaleX", (double)scale);
        Host.Set(cursor, "scaleY", (double)scale);
    }

    /// <summary>ASMouseCursor::ChangeType @0x1422cee50 (asmousecursor.cpp:100-106): the clip's changeType(type).</summary>
    public void ChangeType(int type)
    {
        if (cursor == null) return;
        Revision++;
        Host.Invoke(cursor, "changeType", (uint)type);
    }

    /// <summary>ItemPreviewMgr::SetHudMode cursor type (Unk_MouseCursorType(4), itempreview.cpp:939).</summary>
    public const int Preview = 4;

    /// <summary>ASMouseCursor::FUN_1422cedb0 (@0x1422cedb0, asmousecursor.cpp:82-87): locks the shown cursor type.</summary>
    public void Lock()
    {
        if (cursor != null) Host.Invoke(cursor, "lock");
    }

    /// <summary>ASMouseCursor::Unlock (@0x1422cee00, asmousecursor.cpp:91-96): unlocks the cursor type.</summary>
    public void Unlock()
    {
        if (cursor == null) return;
        Revision++;
        Host.Invoke(cursor, "unlock");
    }

    /// <summary>Whether the cursor clip's embedded hint label/background is currently visible.</summary>
    public bool HintVisible => cursor != null && AnyHintVisible(cursor);

    /// <summary>ASMouseCursor::SetText @0x1422ceea0 (:109-115): the clip's setText, the hint beside the cursor.
    /// An empty hint hides the clip's embedded hint textField/bg so link hover shows only the pointer hand.</summary>
    public void SetText(string text)
    {
        if (cursor == null) return;
        Revision++;
        bool show = !string.IsNullOrEmpty(text);
        SetHintVisible(cursor, show);
        if (show) Host.Invoke(cursor, "setText", text);
    }

    static bool AnyHintVisible(AsObject node)
    {
        if (node is not Ms2.Avm2.Flash.AsContainer c) return false;
        for (int i = 0; i < c.numChildren; i++)
        {
            var child = c.getChildAt(i);
            if (child == null) continue;
            if (child.name is "textField" or "bg") { if (child.visible) return true; }
            else if (AnyHintVisible(child)) return true;
        }
        return false;
    }

    static void SetHintVisible(AsObject node, bool visible)
    {
        if (node is not Ms2.Avm2.Flash.AsContainer c) return;
        for (int i = 0; i < c.numChildren; i++)
        {
            var child = c.getChildAt(i);
            if (child == null) continue;
            if (child.name is "textField" or "bg") child.visible = visible;
            else SetHintVisible(child, visible);
        }
    }

    /// <summary>ASMouseCursor::GetCursorType @0x1422cef10 (:118-124): the index of the clip's current label in its m_enums; -1
    /// before the cursor is known.</summary>
    public int GetCursorType() => cursor == null ? -1 : (int)Rt.ToNumber(Host.Invoke(cursor, "getCursorType"));

    /// <summary>
    /// CMouseController::UpdateHover's cursor part (unit_140ad1860_mousecontroller.cpp:684-699): only while the cursor shows the
    /// hand or interact, it becomes interact when a pick is under the mouse (<paramref name="kind"/> not 0) and the hand
    /// otherwise, and a hint that is not empty is set. Returns the type set, or null when the cursor was left alone.
    /// </summary>
    public static int? HoverType(int current, int kind) =>
        current is Hand or Interact ? (kind != 0 ? Interact : Hand) : null;
}
