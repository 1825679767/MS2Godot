using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Options;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>The part with the layout for a phone.</summary>
public partial class OptionNativeDriver
{
    PhoneOptionWindow Page => View?.Phone;
    PhoneOptionCanvas Canvas => View?.Movie?.View?.Native as PhoneOptionCanvas;
    OptionControl Row(string name) => Page.Form.Current.Rows.FirstOrDefault(c => c.Name == name);

    async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
    Vector2 At(Vector2 pixel) => GetWindow().GetFinalTransform().AffineInverse() * pixel;

    bool held;      // a finger is on the screen: the page counts how long as long as it is
    async Task Finger(Vector2 pixel, bool down)
    {
        held = down;
        Input.ParseInputEvent(new InputEventScreenTouch { Index = 0, Position = pixel, Pressed = down });
        await Frames(2);
    }

    Vector2 last;
    async Task Drag(Vector2 pixel)
    {
        Input.ParseInputEvent(new InputEventScreenDrag { Index = 0, Position = pixel, Relative = pixel - last });
        last = pixel;
        await Frames(1);
    }

    /// <summary>Where a part of the page stands on the screen, brought into the view of its list; null fails the check.</summary>
    Vector2? Middle(string name, double along = .5)
    {
        Page.Settle();
        foreach (var a in Page.Areas.Reverse())
        {
            if (a.Hidden || a.Find(name) is not { } p) continue;
            if (a.Parts.Contains(p)) return new Vector2((float)(p.Box.X + p.Box.W * along), p.Box.Y + p.Box.H / 2f);
            a.List.Show(p);
            Page.Mark(a);
            Page.Settle();
            p = a.Find(name);
            var b = p.Box.Moved(a.List.View.X, a.List.View.Y - a.List.Scroll.Offset);
            return new Vector2((float)(b.X + b.W * along), b.Y + b.H / 2f);
        }
        Check(false, name + " is not there");
        return null;
    }

    async Task Tap(string name, double along = .5)
    {
        await Seconds(.4);      // a press at the place of the last tap would be that one's second
        if (Middle(name, along) is not { } at) return;
        last = at;
        await Finger(at, true);
        await Finger(at, false);
        await Frames(2);
    }

    async Task Look(string name)
    {
        await Seconds(.15);
        for (int i = 0; i < 300 && !held && Page.Counting && Page.Note.Hidden; i++) await Frames(1);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        Save(image, $"{++shot:00}-{name}");
        ulong t = Time.GetTicksMsec();
        var c = PhoneMeasure.Of(Page, Canvas.Set.Ink, Canvas.Set.Art, image);
        GD.Print($"option native {name}: {c.Buttons} buttons, {c.Texts} texts, {c.Pictures} pictures, {c.Rows} rows, {c.Faults.Count} faults, measured in {Time.GetTicksMsec() - t} ms");
        foreach (var f in c.Faults) Check(false, $"{name}: {f}");
    }

    async Task OpenPage()
    {
        ulong t = Time.GetTicksUsec();
        typeof(HudScene).GetMethod("OpenGameOption", Private)!.Invoke(hud, new object[] { 0 });
        GD.Print($"option native: open call {(Time.GetTicksUsec() - t) / 1000.0:F2} ms");
        Check(await Until(() => View?.Movie != null && Host is { IsClosed: false }, 300), "the dialog opens");
        await Seconds(.6);
        Check(Page != null && Canvas != null, "the layout for a phone is the one that opens");
    }

    async Task Phone()
    {
        var have = ScreenMode.PixelSize(GetWindow());
        Check((int)have.X == Wanted.X && (int)have.Y == Wanted.Y, $"the window is {have}, not {Wanted}");
        // a finger has no cursor, and this one would lie over what is measured
        if (MouseCursorLayer.Instance is { } cursor) cursor.Visible = false;
        bool original = Settings.OriginalInventory;
        var touch = Settings.TouchWindows;
        try
        {
            (Settings.OriginalInventory, Settings.TouchWindows) = (false, TouchOptions.Mode.On);
            await Walk();
        }
        finally { (Settings.OriginalInventory, Settings.TouchWindows) = (original, touch); }
    }

    async Task Walk()
    {
        for (int i = 0; i < 6000 && (!PhoneUi.Made || PhoneUi.Working); i++) await Frames(1);
        Check(PhoneUi.Made && !PhoneUi.Working, "the pictures of the phone windows are made before one opens");
        await OpenPage();
        if (Page == null) return;
        foreach (var name in Canvas.Set.Art.Missing) Check(false, "no picture for " + name);
        Check(Row("m_touchCompactChat") != null, "it opens on the touch controls");
        await Look("touch");

        // every page, from its top to its end
        int pages = 0;
        foreach (var sheet in Page.Form.Groups.SelectMany(g => g.Sheets).ToArray())
        {
            if (Page.Pages.Find("page " + sheet.Index) == null)
            {
                int g = Page.Form.Groups.ToList().IndexOf(sheet.Group);
                if (Page.Pages.Find("group " + g) == null) continue;
                await Tap("group " + g);
                if (Page.Pages.Find("page " + sheet.Index) == null) continue;      // nothing on it for a phone
            }
            await Tap("page " + sheet.Index);
            Check(Page.Form.Current == sheet, $"a tap opens page {sheet.Index}");
            pages++;
            var l = Page.Rows.List;
            l.Scroll.Jump(0);
            Page.Mark(Page.Rows);
            await Look($"page{sheet.Index}");
            for (int y = 0, n = 2; y < l.Scroll.Max; n++)
            {
                y = Math.Min(y + l.View.H * 4 / 5, l.Scroll.Max);
                l.Scroll.Jump(y);
                Page.Mark(Page.Rows);
                await Look($"page{sheet.Index}-{n}");
            }
        }
        Check(pages >= 10, $"{pages} pages for a phone");

        await Rows();
        await Finding();
        await Screens();

        await Tap("apply");
        await Frames(4);
        Check(!Page.Form.ApplyEnabled, "everything is saved");
        var after = ScreenMode.PixelSize(GetWindow());
        Check((int)after.X == Wanted.X && (int)after.Y == Wanted.Y, $"Apply leaves the screen alone: {after}, not {Wanted}");
        foreach (var p in Host.Dialog.Pages) if (p.HasChanges() != 0) GD.Print($"option native: page {p.Id} (type {p.Type}, {p.GetType().Name}) reads back other values than it saved");
        await Idle("phone");
        await Tap("close");
        Check(await Until(() => View.Movie == null, 300), "the close button closes it");
        await Frames(10);
        var first = Kept();
        for (int i = 0; i < 3; i++)
        {
            await OpenPage();
            Host.Movie.Close();
            Check(await Until(() => View.Movie == null, 300), "the dialog closes");
            await Frames(10);
        }
        Freed("phone", first, Kept(), 3);
        await OpenPage();
        Settings.OriginalInventory = true;
        await Seconds(1);
        Check(Page == null && View.Movie != null, "the original takes the open page's place when it is asked for");
        Settings.OriginalInventory = false;
        View.DrawingChanged();
        await Seconds(1);
        Check(Page != null, "and gives it back");
        Host.Movie.Close();
        Check(await Until(() => View.Movie == null, 200), "the dialog closes");
    }

    /// <summary>What a finger does with a row of each kind.</summary>
    async Task Rows()
    {
        await Tap(Page.Pages.List.Parts[0].Name);
        bool hand = Row("m_touchLeftHanded").Selected;
        await Tap("m_touchLeftHanded");
        Check(Row("m_touchLeftHanded").Selected != hand, "a tap on a row flips its tick");
        await Look("ticked");

        await Tap("list m_touchCompactChat");
        Check(!Page.Popup.Hidden, "a tap on a list opens it");
        await Look("list");
        int other = Row("m_touchCompactChat").Index == 0 ? 1 : 0;
        await Tap("choice " + other);
        Check(Row("m_touchCompactChat").Index == other && Page.Popup.Hidden, "a tap chooses");

        // over a slider: up scrolls, sideways slides
        if (Middle("slider m_touchSize") is { } at)
        {
            double was = Row("m_touchSize").Value;
            int offset = Page.Rows.List.Scroll.Offset;
            int up = offset > Page.Rows.List.Scroll.Max / 2 ? 1 : -1;
            last = at;
            await Finger(at, true);
            for (int i = 1; i <= 8; i++) await Drag(at + new Vector2(0, up * i * Page.M.Tap / 4f));
            await Finger(last, false);
            await Seconds(.8);
            Check(Row("m_touchSize").Value == was, "a finger that scrolls over a slider leaves it alone");
            Check(Page.Rows.List.Scroll.Max == 0 || Page.Rows.List.Scroll.Offset != offset, "and scrolls");
        }
        if (Middle("slider m_touchSize") is { } on)
        {
            last = on;
            await Finger(on, true);
            for (int i = 1; i <= 12; i++) await Drag(on + new Vector2(i * Page.M.Tap / 2f, 0));
            await Look("sliding");
            await Finger(last, false);
            Check(Row("m_touchSize").Value == Row("m_touchSize").Max, "a finger that goes sideways slides");
        }

        if (Middle("m_touchLeftHanded") is { } row)
        {
            last = row;
            await Finger(row, true);
            await Seconds(1);
            await Finger(row, false);
            Check(!Page.Popup.Hidden, "a finger held on a row asks for its default");
            await Look("default");
            await Tap("no");
            Check(Row("m_touchLeftHanded").Selected != hand, "and no leaves it");
        }

        // a list with a number of its own beside it: the number shows when the last choice is taken
        foreach (var sheet in Page.Form.Groups.SelectMany(g => g.Sheets).ToArray())
        {
            if (!Page.Form.Reachable(sheet) || !Page.Form.Open(sheet)) continue;      // a page has its rows once it was opened
            Page.Settle();
            var all = sheet.Rows;
            int i = Enumerable.Range(0, Math.Max(0, all.Count - 1)).FirstOrDefault(n => all[n].Kind == OptionKind.Drop && all[n].Takes && all[n + 1].Kind == OptionKind.Input, -1);
            if (i < 0) continue;
            if (Page.Rows.Find("list " + all[i].Name) == null) continue;
            await Tap("list " + all[i].Name);
            Page.Popup.List?.Scroll.Jump(int.MaxValue);
            await Tap("choice " + (all[i].Items.Count - 1));
            var field = Page.Form.Current.Rows.First(c => c.Name == all[i + 1].Name);
            Check(field.Shown && field.Takes, $"the last choice of {all[i].Name} takes a number");
            await Look("number-row");
            await Tap(field.Name);
            Check(!Page.Popup.Hidden, "a tap on a number asks for it");
            await Look("number");
            Page.Back();
            Check(Page.Popup.Hidden, "back closes the question alone");
            return;
        }
        Check(false, "no list with a number of its own");
    }

    async Task Finding()
    {
        var box = Page.SearchBox;
        last = new Vector2(box.X + box.W / 3f, box.Y + box.H / 2f);
        await Finger(last, true);
        await Finger(last, false);
        await Frames(4);
        Check(Page.SearchFocused, "a tap into the search takes the keys");
        foreach (char c in "camera")
        {
            var key = new InputEventKey { Unicode = c, Keycode = (Key)char.ToUpperInvariant(c), Pressed = true };
            Input.ParseInputEvent(key);
            await Frames(1);
            Input.ParseInputEvent(new InputEventKey { Keycode = key.Keycode, Pressed = false });
            await Frames(1);
        }
        Check(Page.Form.Query == "camera", $"what is typed is looked for: '{Page.Form.Query}'");
        await Look("matches");
        if (Page.Rows.Find("hit 0") == null) { Check(false, "nothing found"); return; }
        await Tap("hit 0");
        Check(Page.Rows.Find("hit 0") == null, "a match leads to its page");
        Check(!Page.SearchFocused, "and the keyboard goes");
        await Look("found");
        Check(((IOptionWindow)Page).StepBack() && ((IOptionWindow)Page).StepBack() && Page.Form.Query == "", "back goes to the matches, then out of the search");
        await Frames(4);
    }

    /// <summary>The page is laid out again for other edges, texts and interface sizes: the same rows stay in view, nothing changed is lost.</summary>
    async Task Screens()
    {
        await Tap(Page.Pages.List.Parts[0].Name);
        var l = Page.Rows.List;
        l.Scroll.Jump(l.Scroll.Max / 2);
        Page.Mark(Page.Rows);
        Page.Settle();
        string First() => Page.Rows.List.Parts.First(p => p.Look is PhoneLook.Card or PhoneLook.Off && p.Box.Y >= Page.Rows.List.Scroll.Offset).Name;
        var (open, first, page, size) = (Page, First(), Page.Form.Current.Index, Row("m_touchSize").Value);
        bool same() => Page != null && Page != open && Page.Form.Current.Index == page && Row("m_touchSize").Value == size && Page.Form.ApplyEnabled;
        var edges = TouchDisplay.TestSafe;
        TouchDisplay.TestSafe = edges + new Vector4(edges.X > 0 ? 12 : 48, 0, 0, 0);
        await Seconds(1.5);
        Check(same() && First() == first, $"other safe edges: {first}, now {(Page == null ? "no page" : First())}");
        await Look("other-edges");
        TouchDisplay.TestSafe = edges;
        await Seconds(1.5);
        open = null;
        Check(same() && First() == first, $"the first edges again: {first}, now {(Page == null ? "no page" : First())}");
        float option = UiScale.OptionScale;
        foreach (float other in new[] { 0.8f, 1.2f, option })
        {
            open = Page;
            float was = UiScale.For(ScreenMode.PixelSize(GetWindow()));
            UiScale.SetOptionScale(other);
            await Seconds(1.5);
            if (UiScale.For(ScreenMode.PixelSize(GetWindow())) == was) continue;
            Check(same() && First() == first, $"interface size {other}: {first}, now {(Page == null ? "no page" : First())}");
            await Look($"interface-{(int)(other * 100)}");
        }
    }
}
