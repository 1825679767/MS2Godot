using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// main.gfx's DelegateMouseCursor (Main.addedToStage: m_mouseCursor = new DelegateMouseCursor(stage)), made for every game movie
/// at its load (<see cref="CursorDelegate.Listen"/>): the cursor type by what the mouse is over, and getInstance() for the
/// movies that call it (an AvatarController 3D view's rotate cursor while a button turns it).
/// </summary>
[NonParallelizable]
[DataFixture]
public class CursorDelegateTests
{
    [TearDown]
    public void Clear() => UiHost.MouseCursor = null;

    static (Runtime rt, Player p) cursorMovie { get => cursorMovieBySet.Value; set => cursorMovieBySet.Value = value; }
    static readonly PerDataSet<(Runtime rt, Player p)> cursorMovieBySet = new();

    static MouseCursorController Cursor(string env)
    {
        var packs = TestData.Packs(RcGap.Data(env));
        var c = new MouseCursorController();
        var (crt, p) = TestData.Movies(packs).Open(c.Movie, r => r.Budget = 20_000_000);
        cursorMovie = (crt, p);
        p.StageW = 1280; p.StageH = 720;
        new UiHost(p, c, new UiModel(GameTables.Shared(packs, "en"))).Load();
        for (int i = 0; i < 5 && !c.Ready; i++) p.Tick();
        Assert.That(c.Ready, Is.True, "initializeClass(root, cursor)");
        UiHost.MouseCursor = c;
        return c;
    }

    static (UiHost h, Runtime rt, Player p) Load(string env, UiController c)
    {
        var packs = TestData.Packs(RcGap.Data(env));
        var (rt, p) = TestData.Movies(packs).Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1280; p.StageH = 720;
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var h = new UiHost(p, c, model);
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();
        return (h, rt, p);
    }

    static AsDisplayObject FindType(AsDisplayObject o, Func<AsDisplayObject, bool> f)
    {
        if (f(o)) return o;
        if (o is AsContainer dc)
            for (int i = 0; i < dc.numChildren; i++)
                if (FindType(dc.getChildAt(i), f) is { } r) return r;
        return null;
    }

    /// <summary>The label the cursor of the type shown plays (MouseCursor.getCursor(): its child m_&lt;type label&gt;).</summary>
    static string ChildLabel()
    {
        var (rt, p) = cursorMovie;
        var cls = rt.GetClass("scaleform.ms2.entity.MouseCursor");
        var mc = FindType(p.Stage, o => rt.IsType(o, cls));
        Assert.That(mc, Is.Not.Null, "the MouseCursor clip");
        var type = Rt.ToString(rt.GetProperty(mc, Name.Public("currentLabel")));
        var child = rt.GetProperty(mc, Name.Public("m_" + type)) as AsObject;
        Assert.That(child, Is.Not.Null, "getCursor(): m_" + type);
        return Rt.ToString(rt.GetProperty(child, Name.Public("currentLabel")));
    }

    static void Fire(Runtime rt, AsObject target, string type, bool buttonDown = false, double localX = 0.0, double localY = 0.0)
    {
        var e = rt.GetClass("flash.events.MouseEvent").Construct(type, Rt.True, Rt.False, localX, localY, null,
            Rt.False, Rt.False, Rt.False, Rt.Box(buttonDown), Rt.Box(0));
        rt.CallProperty(target, Name.Public("dispatchEvent"), new object[] { e });
    }

    /// <summary>
    /// A movie without the class of its own gets the port: over a dialog's title bar (a DragButton) the move cursor, the hand
    /// when the mouse leaves it; over an input text field the text cursor; neither while a button is down; a release over
    /// the bar the move cursor again (checkTargetUp).
    /// </summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void ATitleBarShowsTheMoveCursorAndAnInputFieldTheTextCursor(string env)
    {
        var cursor = Cursor(env);
        var (_, rt, p) = Load(env, new HomePasswordDialogController());
        Assert.That(rt.GetClass(CursorDelegate.ClassName), Is.Null, "this movie carries no DelegateMouseCursor");
        var dragButton = rt.GetClass("scaleform.ms2.controls.DragButton");
        Assert.That(dragButton, Is.Not.Null);
        var bar = FindType(p.Stage, o => rt.IsType(o, dragButton));
        Assert.That(bar, Is.Not.Null, "the dialog's title bar");

        Fire(rt, bar, "mouseOver");
        Assert.That(cursor.GetCursorType(), Is.EqualTo(CursorDelegate.Move), "checkTargetOver: DragButton -> CURSOR_MOVE");
        Fire(rt, bar, "mouseOut");
        Assert.That(cursor.GetCursorType(), Is.EqualTo(CursorDelegate.Hand), "checkTargetOut: the hand");
        Fire(rt, bar, "mouseOver", buttonDown: true);
        Assert.That(cursor.GetCursorType(), Is.EqualTo(CursorDelegate.Hand), "a button down: no change");
        Fire(rt, bar, "mouseUp");
        Assert.That(cursor.GetCursorType(), Is.EqualTo(CursorDelegate.Move), "checkTargetUp: DragButton -> CURSOR_MOVE");
        Assert.That(ChildLabel(), Is.EqualTo("up"), "the release's \"up\" plays on the move cursor");
        Fire(rt, bar, "mouseOut");

        var field = (AsDisplayObject)rt.GetClass("flash.text.TextField").Construct();
        rt.SetProperty(field, Name.Public("type"), "input");
        p.Stage.addChild(field);
        Fire(rt, field, "mouseOver");
        Assert.That(cursor.GetCursorType(), Is.EqualTo(CursorDelegate.Text), "an input field -> CURSOR_TEXT");
        p.Stage.removeChild(field);
        Assert.That(cursor.GetCursorType(), Is.EqualTo(CursorDelegate.Hand), "the field left the stage: the hand");

        var slot = (AsDisplayObject)rt.GetClass("com.scaleform.mmo.core.MDragTarget").Construct();
        rt.SetProperty(slot, Name.Public("content"), rt.GetClass("com.scaleform.mmo.core.Icon").Construct());
        p.Stage.addChild(slot);
        Fire(rt, slot, "mouseDown", buttonDown: true);
        Assert.That(cursor.GetCursorType(), Is.EqualTo(CursorDelegate.Drag), "checkTargetDown: a slot with an icon -> CURSOR_DRAG");
        Assert.That(ChildLabel(), Is.EqualTo("down"), "the press's \"down\" plays on the drag cursor");
        cursor.MouseUp();                                               // the cursor layer hears the release first
        Fire(rt, slot, "mouseUp");
        Assert.That(cursor.GetCursorType(), Is.EqualTo(CursorDelegate.Hand), "checkTargetUp over a slot: the layer's hand stays");
        Assert.That(ChildLabel(), Is.EqualTo("up"), "with the layer's \"up\"");
        p.Stage.removeChild(slot);

        var plain = (AsDisplayObject)rt.GetClass("flash.text.TextField").Construct();
        p.Stage.addChild(plain);
        Fire(rt, plain, "mouseOver");
        Assert.That(cursor.GetCursorType(), Is.EqualTo(CursorDelegate.Hand), "a dynamic text field leaves it");
    }

    /// <summary>
    /// A movie that carries the class (the character view's AvatarController): its own copy is made at the load, so
    /// onAvatarMouseDown's DelegateMouseCursor.getInstance().changeType(CURSOR_ROTATE) shows the rotate cursor while the right
    /// button turns the view, and onAvatarMouseUp the hand.
    /// </summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void TurningTheCharacterViewShowsTheRotateCursor(string env)
    {
        var cursor = Cursor(env);
        var me = UiFixture.Character();
        var (h, rt, p) = Load(env, new MyInfoController { Record = () => me.ToPcInfo(0), StatPoints = me.StatPoints });
        var cls = rt.GetClass(CursorDelegate.ClassName);
        Assert.That(cls, Is.Not.Null, "the movie carries the class");
        Assert.That(rt.CallProperty(cls, Name.Public("getInstance"), Array.Empty<object>()), Is.Not.Null, "getInstance(): the copy made at the load");
        var area = (AsObject)h.Child("m_mouseArea");
        Assert.That(area, Is.Not.Null);

        Fire(rt, area, "rightMouseDown");
        Assert.That(cursor.GetCursorType(), Is.EqualTo(4), "changeType(CURSOR_ROTATE)");
        Fire(rt, p.Stage, "rightMouseUp");
        Assert.That(cursor.GetCursorType(), Is.EqualTo(CursorDelegate.Hand), "changeType(CURSOR_HAND)");
    }

    /// <summary>
    /// The mouse going from one movie to another: the new movie's over comes before the old one's out (the top view's
    /// MouseMove, then the covered movie's out). The client's one delegate sees the out first, so the old movie's out must not
    /// take back the type the new movie's over set: over B's input field after A's title bar, A's out leaves the text cursor.
    /// </summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void AnOutFromTheMovieLeftAfterTheNextMoviesOverKeepsItsCursor(string env)
    {
        var cursor = Cursor(env);
        var (_, rtA, pA) = Load(env, new HomePasswordDialogController());
        var (_, rtB, pB) = Load(env, new HomePasswordDialogController());
        var bar = FindType(pA.Stage, o => rtA.IsType(o, rtA.GetClass("scaleform.ms2.controls.DragButton")));
        Assert.That(bar, Is.Not.Null, "A's title bar");
        var field = (AsDisplayObject)rtB.GetClass("flash.text.TextField").Construct();
        rtB.SetProperty(field, Name.Public("type"), "input");
        pB.Stage.addChild(field);

        Fire(rtA, bar, "mouseOver");
        Assert.That(cursor.GetCursorType(), Is.EqualTo(CursorDelegate.Move), "A's title bar");
        Fire(rtB, field, "mouseOver");
        Assert.That(cursor.GetCursorType(), Is.EqualTo(CursorDelegate.Text), "B's input field");
        Fire(rtA, bar, "mouseOut");
        Assert.That(cursor.GetCursorType(), Is.EqualTo(CursorDelegate.Text), "A's out after B's over keeps the text cursor");
        Assert.That(ChildLabel(), Is.EqualTo("over"), "and B's \"over\" label");
        Fire(rtB, field, "mouseOut");
        Assert.That(cursor.GetCursorType(), Is.EqualTo(CursorDelegate.Hand), "B's own out: the hand");
        Assert.That(ChildLabel(), Is.EqualTo("default"), "and \"default\"");

        Fire(rtA, bar, "mouseOver");
        Fire(rtB, field, "mouseOver");
        bar.parent.removeChild(bar);
        Assert.That(cursor.GetCursorType(), Is.EqualTo(CursorDelegate.Text), "nor does A's watched bar leaving the stage");
        Fire(rtB, field, "mouseOut");
        Assert.That(cursor.GetCursorType(), Is.EqualTo(CursorDelegate.Hand), "B's own out: the hand");
        Assert.That(ChildLabel(), Is.EqualTo("default"), "and \"default\"");
    }

    /// <summary>Only main.gfx makes the delegate: a movie of CommonPostDisplay (UISystemText's, MovieGroup 3) gets none, so an
    /// input field there never sends the text cursor.</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    public void APostDisplayMovieHasNoDelegate(string env)
    {
        var cursor = Cursor(env);
        var (_, rt, p) = Load(env, new SystemTextController());
        var field = (AsDisplayObject)rt.GetClass("flash.text.TextField").Construct();
        rt.SetProperty(field, Name.Public("type"), "input");
        p.Stage.addChild(field);
        Fire(rt, field, "mouseOver");
        Assert.That(cursor.GetCursorType(), Is.EqualTo(CursorDelegate.Hand), "no DelegateMouseCursor in CommonPostDisplay");
    }

    /// <summary>A's input field, then B's plain area (no cursor target), then A's covered out (B's over comes first
    /// across movies). The client's one delegate sees out(A) -> hand + "default", then over(B) -> "over": the hand.</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void PlainAreaOfTheNextDialogGivesTheHandBeforeTheCoveredOut(string env)
    {
        var cursor = Cursor(env);
        var (_, rtA, pA) = Load(env, new HomePasswordDialogController());
        var (_, rtB, pB) = Load(env, new HomePasswordDialogController());
        var field = (AsDisplayObject)rtA.GetClass("flash.text.TextField").Construct();
        rtA.SetProperty(field, Name.Public("type"), "input");
        pA.Stage.addChild(field);
        var plain = (AsDisplayObject)rtB.GetClass("flash.display.Sprite").Construct();
        pB.Stage.addChild(plain);
        Fire(rtA, field, "mouseOver");
        Assert.That(cursor.GetCursorType(), Is.EqualTo(CursorDelegate.Text), "A's input field");
        Fire(rtB, plain, "mouseOver");
        Fire(rtA, field, "mouseOut");
        Assert.That(cursor.GetCursorType(), Is.EqualTo(CursorDelegate.Hand), "the pointer is over B's plain area");
    }

    /// <summary>
    /// Hovering a clickable &lt;a href="event:..."&gt; link inside a dynamic TextField (chat, quests, guides) switches the
    /// cursor to Interact and reports the link's UTF-16 span via HoveredLink/LinkHoverChanged; plain text in the same
    /// TextField, fields without a "link" listener, mouseOut, and stage removal all restore Hand and clear HoveredLink.
    /// </summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void ClickableTextLinkShowsInteractCursorAndHoverSpanWhilePlainTextKeepsHand(string env)
    {
        var cursor = Cursor(env);
        var (_, rt, p) = Load(env, new HomePasswordDialogController());
        var tf = (AsTextField)rt.GetClass("flash.text.TextField").Construct();
        tf.width = 300;
        tf.height = 40;
        rt.SetProperty(tf, Name.Public("htmlText"), "Plain <a href=\"event:itemTooltip,100\">[Sword]</a> tail");
        p.Stage.addChild(tf);

        // Without a "link" listener, no hover feedback fires
        var linkBounds = tf.getCharBoundaries(7);   // inside "[Sword]"
        var plainBounds = tf.getCharBoundaries(1);  // inside "Plain"
        Assert.That(linkBounds, Is.Not.Null);
        Assert.That(plainBounds, Is.Not.Null);
        Fire(rt, tf, "mouseOver", localX: linkBounds.x + 1, localY: linkBounds.y + 1);
        Assert.That(cursor.GetCursorType(), Is.EqualTo(CursorDelegate.Hand), "no link listener -> stays Hand");
        Assert.That(CursorDelegate.HoveredLink.Field, Is.Null);
        Fire(rt, tf, "mouseOut");

        // Attach a "link" listener (as chat and quest dialogs do)
        var events = new List<(AsTextField Field, int Begin, int End)>();
        void OnHover(AsTextField f, int b, int e) => events.Add((f, b, e));
        CursorDelegate.LinkHoverChanged += OnHover;
        try
        {
            tf.addEventListener("link", new AsPlainFunction(rt, new NativeMethod("noop", (_, _) => Rt.Undef)));
            Assert.That(CursorDelegate.HasEventLinks(tf), Is.True);

            // Enter over plain text -> Hand, no hovered link
            Fire(rt, tf, "mouseOver", localX: plainBounds.x + 1, localY: plainBounds.y + 1);
            Assert.That(cursor.GetCursorType(), Is.EqualTo(CursorDelegate.Hand), "plain text keeps Hand");
            Assert.That(CursorDelegate.HoveredLink.Field, Is.Null);

            // Move onto the clickable link inside the same TextField -> Interact (without NPC hint pill) + span "[Sword]" (6..13)
            Fire(rt, tf, "mouseMove", localX: linkBounds.x + 1, localY: linkBounds.y + 1);
            Assert.That(cursor.GetCursorType(), Is.EqualTo(CursorDelegate.Interact), "hovering link switches to Interact");
            Assert.That(cursor.HintVisible, Is.False, "link hover hides Interact cursor embedded hint pill");
            Assert.That(CursorDelegate.HoveredLink, Is.EqualTo((tf, 6, 13)));
            Assert.That(tf.Text.Substring(6, 7), Is.EqualTo("[Sword]"));
            Assert.That(events.Last(), Is.EqualTo((tf, 6, 13)));

            // Setting a non-empty hint (e.g. NPC hover) re-shows the hint pill
            cursor.SetText("Talk");
            Assert.That(cursor.HintVisible, Is.True, "non-empty hint re-shows cursor hint pill");
            cursor.SetText("");
            Assert.That(cursor.HintVisible, Is.False, "empty hint hides cursor hint pill again");

            // Move back to plain text inside the same TextField -> Hand + cleared span
            Fire(rt, tf, "mouseMove", localX: plainBounds.x + 1, localY: plainBounds.y + 1);
            Assert.That(cursor.GetCursorType(), Is.EqualTo(CursorDelegate.Hand), "leaving link to plain text restores Hand");
            Assert.That(CursorDelegate.HoveredLink.Field, Is.Null);
            Assert.That(events.Last(), Is.EqualTo(((AsTextField)null, 0, 0)));

            // Move onto link and release a click -> Interact stays after mouseUp
            p.MouseMove(linkBounds.x + 1, linkBounds.y + 1);
            Fire(rt, tf, "mouseMove", localX: linkBounds.x + 1, localY: linkBounds.y + 1);
            cursor.MouseUp();
            Fire(rt, tf, "mouseUp", localX: linkBounds.x + 1, localY: linkBounds.y + 1);
            Assert.That(cursor.GetCursorType(), Is.EqualTo(CursorDelegate.Interact), "click release over link keeps Interact");
            Assert.That(CursorDelegate.HoveredLink, Is.EqualTo((tf, 6, 13)));

            // Leaving the stage while hovered restores Hand and clears span
            p.Stage.removeChild(tf);
            Assert.That(cursor.GetCursorType(), Is.EqualTo(CursorDelegate.Hand), "stage removal restores Hand");
            Assert.That(CursorDelegate.HoveredLink.Field, Is.Null);

            // Zero-allocation check on cached span path with single-call TextFieldGlyphAt binary search over 60 spans
            var manySpans = new List<(int Begin, int End)>(60);
            for (int k = 0; k < 60; k++) manySpans.Add((k * 10, k * 10 + 5));
            int glyphCalls = 0;
            CursorDelegate.TextFieldGlyphAt = (f, _, _) => { glyphCalls++; return ReferenceEquals(f, tf) ? 452 : -2; };
            try
            {
                Assert.That(CursorDelegate.TryEventLinkSpanInList(tf, manySpans, 50, 10, out int sb, out int se), Is.True);
                Assert.That((sb, se), Is.EqualTo((450, 455)));
                Assert.That(glyphCalls, Is.EqualTo(1), "TextFieldGlyphAt is called once per mouseMove, not once per span");

                long least = long.MaxValue;
                for (int pass = 0; pass < 4; pass++)
                {
                    long b0 = GC.GetAllocatedBytesForCurrentThread();
                    for (int i = 0; i < 200; i++)
                        CursorDelegate.TryEventLinkSpanInList(tf, manySpans, 50, 10, out _, out _);
                    least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - b0);
                }
                Assert.That(least, Is.EqualTo(0), "TryEventLinkSpanInList with TextFieldGlyphAt allocates 0 B");
            }
            finally
            {
                CursorDelegate.TextFieldGlyphAt = null;
            }
        }
        finally
        {
            CursorDelegate.LinkHoverChanged -= OnHover;
        }
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void LinkHoverRestoresOnClearLinkHoverDragOnOffAndHandlesTranslatedAndPlainEventText(string env)
    {
        var cursor = Cursor(env);
        var (_, rt, p) = Load(env, new HomePasswordDialogController());
        p.Translate = s => s == "$s_test_link" ? "Go <a href=\"event:quest,1\">[Quest]</a>" : s;

        // LOW-1: translated $s_... html link gets hover; plain text containing "event:" without href does not
        var trField = (AsTextField)rt.GetClass("flash.text.TextField").Construct();
        trField.width = 300;
        trField.height = 40;
        rt.SetProperty(trField, Name.Public("htmlText"), "$s_test_link");
        trField.addEventListener("link", new AsPlainFunction(rt, new NativeMethod("noop", (_, _) => Rt.Undef)));
        p.Stage.addChild(trField);
        Assert.That(CursorDelegate.HasEventLinks(trField), Is.True, "translated $s_ html link is detected");

        var plainEvent = (AsTextField)rt.GetClass("flash.text.TextField").Construct();
        plainEvent.width = 300;
        plainEvent.height = 40;
        rt.SetProperty(plainEvent, Name.Public("htmlText"), "<font color='#fff'>Next event: world boss</font>");
        plainEvent.addEventListener("link", new AsPlainFunction(rt, new NativeMethod("noop", (_, _) => Rt.Undef)));
        p.Stage.addChild(plainEvent);
        Assert.That(CursorDelegate.HasEventLinks(plainEvent), Is.False, "plain 'event:' without href does not trigger link watch");
        Fire(rt, plainEvent, "mouseOver", localX: 10, localY: 10);
        Assert.That(plainEvent.hasEventListener("mouseMove"), Is.False, "no mouseMove watch attached for non-link html");
        Fire(rt, plainEvent, "mouseOut");

        // HIGH-2: ClearLinkHover (mouse exit / focus loss / hide) clears hover, watch, and restores Hand
        var linkBounds = trField.getCharBoundaries(4);  // inside "[Quest]"
        var plainBounds = trField.getCharBoundaries(1); // inside "Go"
        Assert.That(linkBounds, Is.Not.Null);
        Assert.That(plainBounds, Is.Not.Null);
        Fire(rt, trField, "mouseOver", localX: linkBounds.x + 1, localY: linkBounds.y + 1);
        Assert.That(cursor.GetCursorType(), Is.EqualTo(CursorDelegate.Interact));
        Assert.That(CursorDelegate.HoveredLink.Field, Is.EqualTo(trField));
        CursorDelegate.ClearLinkHover(onlyPlayer: p);
        Assert.That(cursor.GetCursorType(), Is.EqualTo(CursorDelegate.Hand), "ClearLinkHover restores Hand");
        Assert.That(CursorDelegate.HoveredLink.Field, Is.Null);
        Assert.That(trField.hasEventListener("mouseMove"), Is.False, "ClearLinkHover removes mouseMove watch");

        // HIGH-2: Dragging onto a link (mouseOver while buttonDown=true, then mouseUp over link) attaches watch so moving onto plain text restores Hand
        Fire(rt, trField, "mouseOver", buttonDown: true, localX: linkBounds.x + 1, localY: linkBounds.y + 1);
        Assert.That(CursorDelegate.HoveredLink.Field, Is.Null, "mouseOver while dragging does not set hover");
        p.MouseMove(linkBounds.x + 1, linkBounds.y + 1);
        cursor.MouseUp();
        Fire(rt, trField, "mouseUp", localX: linkBounds.x + 1, localY: linkBounds.y + 1);
        Assert.That(cursor.GetCursorType(), Is.EqualTo(CursorDelegate.Interact), "mouseUp on link shows Interact");
        Assert.That(trField.hasEventListener("mouseMove"), Is.True, "mouseUp on link attaches mouseMove watch");
        Fire(rt, trField, "mouseMove", localX: plainBounds.x + 1, localY: plainBounds.y + 1);
        Assert.That(cursor.GetCursorType(), Is.EqualTo(CursorDelegate.Hand), "moving onto plain text after drag-onto-link restores Hand");
        Assert.That(CursorDelegate.HoveredLink.Field, Is.Null);

        // HIGH-2: Dragging off a hovered link (mouseOut while buttonDown=true, then mouseUp on plain sprite) removes mouseMove watch
        var sprite = (AsDisplayObject)rt.GetClass("flash.display.Sprite").Construct();
        p.Stage.addChild(sprite);
        Fire(rt, trField, "mouseMove", localX: linkBounds.x + 1, localY: linkBounds.y + 1);
        Assert.That(cursor.GetCursorType(), Is.EqualTo(CursorDelegate.Interact));
        Fire(rt, trField, "mouseOut", buttonDown: true);
        cursor.MouseUp();
        Fire(rt, sprite, "mouseUp");
        Assert.That(trField.hasEventListener("mouseMove"), Is.False, "mouseUp off link stops mouseMove watch");
        Assert.That(CursorDelegate.HoveredLink.Field, Is.Null);
        Assert.That(cursor.GetCursorType(), Is.EqualTo(CursorDelegate.Hand));
    }
}
