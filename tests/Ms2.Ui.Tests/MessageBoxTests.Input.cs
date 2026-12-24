using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>What is typed into a drawn box: the same keys go to the box of the movie, and both must show and answer the same.</summary>
public partial class MessageBoxTests
{
    static void InputFields(AsDisplayObject d, List<AsTextField> into)
    {
        if (d is AsTextField { visible: true, type: "input" } t) into.Add(t);
        if (d is AsContainer { visible: true } c) foreach (var k in c.Children) if (k != null) InputFields(k, into);
    }

    static string FieldState(AsTextField t, bool focused) =>
        $"\"{t.text}\" {Math.Min(t.SelBegin, t.SelEnd)}-{Math.Max(t.SelBegin, t.SelEnd)}{(focused ? " focus" : "")}";

    /// <summary>The lines of text entry, the message and the error of the box that is open.</summary>
    static string MovieState(UiHost h)
    {
        var box = (AsDisplayObject)Box(h);
        var fields = new List<AsTextField>();
        InputFields(box, fields);
        string Said(string name) => (h.Child(name, box) as AsTextField)?.text ?? "";
        return string.Join(" | ", fields.Select(t => FieldState(t, ReferenceEquals(h.Player.Focus, t)))) + $" / {Said("m_msg")} / {Said("m_errorMsg")} / {Said("m_price").Trim()} / {Said("m_totalCount")}";
    }

    static string DrawnState(Shown s)
    {
        var box = s.Window.Box;
        string Said(string name) => s.Window.Laid.Places.Any(p => p.Of.Name == name) ? box.Text(name) ?? "" : "";
        return string.Join(" | ", s.Window.Fields.Take(box.Entries.Count).Select(f => FieldState(f.Field, f.Focused))) + $" / {Said("m_msg")} / {Said("m_errorMsg")} / {(s.Window.Laid.Find(BoxItem.Price) != null ? Plain(box.Price) : "")} / {Said("m_totalCount")}";
    }

    static string Plain(string html) => System.Text.RegularExpressions.Regex.Replace(html, "<[^>]*>", "").Trim();

    static IEnumerable<TestCaseData> TypingCases()
    {
        TestCaseData Case(string name, int type, Action<MessageBoxData> more, params string[] steps) => new TestCaseData(type, more, steps).SetArgDisplayNames(name);
        yield return Case("text", 5, b => b.SetInput(0, "abc", 20, 0, 0), "+x", "+ <b>&\u00e9", "+0123456789012345", "bs", "ok");
        yield return Case("text with its count", 5, b => b.SetInput(0, "", 5, 1, 1), "+ab", "+cdefgh", "bs", "enter");
        yield return Case("nothing typed", 5, b => b.SetInput(0, "", 20, 0, 0), "ok", "enter");
        yield return Case("number", 5, b => b.SetInput(1, "12", 3, 0, 0), "+a", "+3", "+4", "+-", "bs", "bs", "bs", "ok");
        yield return Case("character name", 5, b => b.SetInput(2, "", 12, 0, 0), "+ab cd_-!1", "+\u00e9", "+abcdefghijkl", "tab", "ok");
        yield return Case("name without a limit", 5, b => b.SetInput(2, "", 0, 0, 0), "+abcdefghijklmnopqrstuvwxyz0123", "ok");
        yield return Case("house name", 5, b => b.SetInput(3, "", 16, 0, 0), "+ab cd_-!1", "ok");
        yield return Case("digits that are a text", 5, b => b.SetInput(5, "", 6, 0, 0), "+0012a3", "ok");
        yield return Case("with an error", 0xa, b => b.SetInput(2, "", 12, 0, 0), "err Please use another name.", "+a", "err That one is taken.", "bs", "+b", "err ", "ok");
        yield return Case("money", 7, b => b.SetInput(1, "", 9, 0, 0), "+1", "+234567", "+89", "+000000", "bs", "ok", "enter", "enter");
        yield return Case("no money", 7, b => b.SetInput(1, "", 9, 0, 0), "ok");
        yield return Case("mesos and merets", 8, b => b.SetInput(1, "", 13, 0, 0), "+1200", "tab", "+30", "tab", "+7", "ok", "enter");
        yield return Case("no mesos and no merets", 8, b => b.SetInput(1, "", 13, 0, 0), "ok", "bs", "ok", "+12345678901", "+a", "bs", "ok");
        yield return Case("how many are dropped", 0xd, b => { b.SetItem(Potion()); b.SetInput(1, "71", 2, 0, 0); }, "+3", "ok", "+9", "+5", "+a", "ok", "bs", "bs", "ok", "enter");
        yield return Case("two rooms", 0xc, b => b.SetInput(1, "", 3, 0, 0), "+12", "tab", "+34a", "tab", "ok", "enter", "enter");
        yield return Case("with a check", 0xe, b => { b.SetInput(2, "", 0, 0, 0); b.SetCheckbox0("Delete it", false); }, "+Solo", "enter", "ok", "check", "enter");
        yield return Case("quantity", 0x12, b => b.SetItem(Potion()), "+5", "bs", "bs", "bs", "ok", "+0", "+7", "+9", "+9", "+9", "+a", "ok");
        yield return Case("quantity of a pack", 0x12, b => { var item = Potion(); item.UnitCount = 5; b.SetItem(item); }, "+400", "ok");
        yield return Case("quantity 29 of a pack", 0x29, b => { var item = Potion(); item.UnitCount = 5; b.SetItem(item); }, "+1200", "ok");
        yield return Case("quantity 29", 0x29, b => b.SetItem(Potion()), "bs", "bs", "ok", "+99", "enter");
        yield return Case("quantity 26", 0x26, b => b.SetItem(Potion()), "bs", "bs", "ok", "+99", "enter");
        yield return Case("quantity 23", 0x23, b => b.SetItem(Potion()), "bs", "bs", "ok", "+99", "enter");
    }

    [TestCaseSource(nameof(TypingCases))]
    [GameData]
    public void TypingInADrawnBoxDoesWhatItDoesInTheMovie(int type, Action<MessageBoxData> more, string[] steps)
    {
        var s = Drawn();
        s.Boxes.InputGraceMs = 0;      // one box right behind the other
        s.Movie.Player.Translate = s.Shell.Player.Translate = static k => k switch { "$s_msgbox_total" => "Total: {0}", "$s_ItemBox_MultiOpen_count" => "Open {0} / {1}", _ => k };
        List<string> Run(bool drawn)
        {
            var seen = new List<string>();
            s.Boxes.Native = drawn ? s.Window : null;
            var l = new Listener();     // the box stays open
            var b = MessageBoxQueue.Create(type, "Sure?", l, "tag");
            b.Title = "Title"; b.SetButtonPreset(1);
            more(b);
            MessageBoxQueue.Show(b);
            Assert.That(s.Boxes.DrawnNative, Is.EqualTo(drawn));
            var player = drawn ? s.Shell.Player : s.Movie.Player;
            void Note(string what) => seen.Add($"{what}: {(drawn ? DrawnState(s) : MovieState(s.Movie))} -> {string.Join(" ", l.Answers)}");
            s.Run(0.8);
            Note("open");
            foreach (var step in steps)
            {
                if (step[0] == '+') foreach (char ch in step[1..]) player.TypeText(ch.ToString());
                else if (step == "bs") { player.Key(8, 8, true); player.Key(8, 0, false); }
                else if (step is "tab" or "enter") s.Boxes.ProcessKey(step);
                else if (step == "ok") { if (drawn) s.Click(BoxItem.Button); else Click(s.Movie, "m_button0"); }
                else if (step == "check") { if (drawn) s.Click(BoxItem.Check); else s.Movie.Set(s.Movie.Get(Box(s.Movie), "m_checkbox0"), "selected", true); }
                else s.Boxes.UpdateErrorMessage(step[4..]);
                s.Run(0.1);
                Note(step);
                s.Run(0.7);
            }
            MessageBoxQueue.Clear(1);
            s.Run(0.5);
            return seen;
        }
        var theirs = Run(false);
        var ours = Run(true);
        TestContext.WriteLine(string.Join("\n", theirs));
        Assert.That(ours, Is.EqualTo(theirs));
    }

    [Test]
    [GameData]
    public void EveryCloseOfADrawnNameBoxTakesItsFieldsFocus([Values("escape", "enter", "ok", "cancel", "clear", "replaced", "lost")] string how)
    {
        var s = Drawn();
        var l = Ask(5, "name", b => b.SetInput(0, "", 16, 0, 0));
        s.Run(0.6);
        s.Shell.Player.TypeText("abc");
        Assert.That(UiStage.TakesIme(s.Shell.Player.Focus), Is.True, "the field has the focus");
        switch (how)
        {
            case "escape": case "enter": s.Boxes.ProcessKey(how); break;
            case "ok": s.Click(BoxItem.Button); break;
            case "cancel": s.Click(BoxItem.Button, 1); break;
            case "clear": MessageBoxQueue.Clear(1); break;
            case "replaced": MessageBoxQueue.ShowMessageBox("notice", 0, null, ""); break;
            case "lost": s.Boxes.DropNative(); break;
        }
        s.Run(0.6);
        Assert.That(s.Shell.Player.Focus, Is.Null);
        var expected = how switch { "escape" or "cancel" => new[] { (1, "tag,abc") }, "enter" or "ok" => new[] { (0, "tag,abc") }, _ => null };
        if (expected != null) Assert.That(l.Answers, Is.EqualTo(expected));
        else if (how is "replaced" or "lost") Assert.That(l.Answers, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheDrawnDeleteBoxAnswersWithTheTypedNameOnceItsCheckIsOn()
    {
        var s = Drawn();
        var l = Ask(0xe, "Delete the character Solo?", b => { b.SetInput(2, "", 0, 0, 0); b.SetCheckbox0("Delete this character and their inventory", false); });
        s.Run(0.6);
        s.Shell.Player.TypeText("Solo");
        s.Click(BoxItem.Button);
        s.Boxes.ProcessKey("enter");
        Assert.That(l.Answers, Is.Empty);
        s.Click(BoxItem.Check);
        s.Click(BoxItem.Button);
        Assert.That(l.Answers, Is.EqualTo(new[] { (0, "tag,Solo") }));
        Assert.That(s.Boxes.IsIdle, Is.True);
    }

    [Test]
    [GameData]
    public void ACallbackReadsTheDrawnInputAndKeepsTheBox()
    {
        var s = Drawn();
        var names = new List<string>();
        var box = MessageBoxQueue.CreateWithCallback("Enter a name", 10, (n, d) =>
        {
            var name = s.Boxes.InputText(d);
            names.Add(n + ":" + name);
            if (n == 0 && name.Length == 0) { s.Boxes.UpdateErrorMessage("Enter a name."); return false; }
            return true;
        });
        box.SetInput(2, "", 12, 0, 0);
        MessageBoxQueue.Show(box);
        s.Run(0.6);
        s.Click(BoxItem.Button);
        Assert.That(s.Boxes.CurrentBox, Is.SameAs(box), "an empty name keeps the box");
        Assert.That(s.Window.Box.Error, Is.EqualTo("Enter a name."));
        s.Run(0.6);
        s.Shell.Player.TypeText("Tester01");        // the error gave the line the focus again
        Assert.That(s.Window.Box.Error, Is.Empty);
        s.Click(BoxItem.Button);
        Assert.That(names, Is.EqualTo(new[] { "0:", "0:Tester01" }));
        Assert.That(s.Boxes.IsIdle, Is.True);
    }

    [Test]
    [GameData]
    public void TheDrawnRenameBoxChecksTheNameThenSendsIt()
    {
        var s = Drawn();
        var sent = new List<(long, string)>();
        int cancels = 0;
        s.Boxes.CharacterNameError = n => n == "Bad" ? "This name cannot be used." : null;
        s.Boxes.RenameInvalidName += (id, n) => sent.Add((id, n));
        s.Boxes.RenameInvalidNameCancelled += () => cancels++;
        var box = InvalidNameRename.Create(20000000042, MessageBoxData.CommonByKey);
        MessageBoxQueue.Show(box);
        Assert.That(s.Boxes.DrawnNative, Is.True);
        s.Run(0.8);
        s.Click(BoxItem.Button);
        Assert.That(s.Boxes.CurrentBox, Is.SameAs(box), "an empty name keeps the box");
        Assert.That(s.Window.Box.Error, Is.Not.Empty);
        s.Run(0.8);
        s.Shell.Player.TypeText("Bad");
        s.Click(BoxItem.Button);
        Assert.That(s.Boxes.CurrentBox, Is.SameAs(box), "a refused name keeps the box");
        Assert.That(s.Window.Box.Error, Is.EqualTo("This name cannot be used."));
        Assert.That(sent, Is.Empty);
        s.Run(0.8);
        s.Shell.Player.TypeText("Neu");     // the refused name was selected
        s.Click(BoxItem.Button);
        Assert.That(sent, Is.EqualTo(new[] { (20000000042L, "Neu") }));
        Assert.That((cancels, s.Boxes.IsIdle), Is.EqualTo((0, true)));

        MessageBoxQueue.Show(InvalidNameRename.Create(7, MessageBoxData.CommonByKey));
        s.Run(0.8);
        s.Click(BoxItem.Button, 1);
        Assert.That((cancels, sent.Count, s.Boxes.IsIdle), Is.EqualTo((1, 1, true)));
    }

    [Test]
    [GameData]
    public void ACallerSetsTheTextOfADrawnBox()
    {
        var s = Drawn();
        var l = new Listener { OnAnswer = MessageBoxQueue.Next };
        var box = MessageBoxQueue.Create(5, "name", l, "tag");
        box.SetInput(0, "abc", 5, 0, 0);
        MessageBoxQueue.Show(box);
        s.Run(0.6);
        Assert.That(s.Boxes.SetInputText(box, "hello"), Is.True);
        Assert.That((s.Window.Box.Entries[0].Text, s.Window.Fields[0].Text), Is.EqualTo(("hello", "hello")));
        s.Boxes.ProcessKey("enter");
        Assert.That(l.Answers, Is.EqualTo(new[] { (0, "tag,hello") }));
        // a box without a line of its own takes none
        var plain = MessageBoxQueue.Create(1, "Sure?", new Listener(), "tag");
        MessageBoxQueue.Show(plain);
        Assert.That(s.Boxes.SetInputText(plain, "x"), Is.False);
    }

    [Test]
    [GameData]
    public void APressInALineOfTextPutsTheCaretThereAndADragSelects()
    {
        var s = Drawn();
        Ask(5, "name", b => b.SetInput(0, "abcdef", 16, 0, 0));
        var f = s.Window.Fields[0];
        f.Room = 190;
        f.Pens = text => Enumerable.Range(0, text.Length + 1).Select(i => i * 10.0).ToArray();
        s.Run(0.6);
        f.Update(default);
        var p = s.Window.EntryPlace(0);
        double left = p.X + MessageBoxWindow.FieldX + MessageBoxWindow.TextInset, y = p.Y + p.Height / 2;
        (double X, double Y) Letter(double n) => s.At(left + n * 10, y);
        s.Click(BoxItem.Dark);
        s.Shell.Player.SetFocus(null, "mouse");
        var (x0, y0) = Letter(2.1);
        s.Down(x0, y0);
        Assert.That((f.Focused, f.Field.caretIndex), Is.EqualTo((true, 2)));
        var (x1, _) = Letter(4.9);
        s.Shell.Player.MouseMove(x1, y0);
        s.Up(x1, y0);
        Assert.That((Math.Min(f.Field.SelBegin, f.Field.SelEnd), Math.Max(f.Field.SelBegin, f.Field.SelEnd)), Is.EqualTo((2, 5)));
        s.Shell.Player.TypeText("X");
        Assert.That(f.Text, Is.EqualTo("abXf"));
        // the box itself was not dragged by it
        Assert.That(s.Entity.x, Is.EqualTo(Math.Floor((1280 - s.Window.Laid.Width) / 2)));
    }

    /// <summary>The keyboard of a phone opens with the focus: at once for a name, for a number only when it is tapped.</summary>
    [Test]
    [GameData]
    public void OnAPhoneANameHasTheFocusAndAQuantityWaitsForATap()
    {
        var s = Drawn(Pixel);
        Ask(5, "name", b => b.SetInput(0, "", 16, 0, 0));
        s.Run(0.6);
        Assert.That(s.Window.Fields[0].Focused, Is.True);
        MessageBoxQueue.Clear(1);
        s.Run(0.6);
        Ask(0x12, "How many?", b => b.SetItem(Potion()));
        s.Run(0.6);
        Assert.That(s.Window.Fields[0].Focused, Is.False);
        s.Click(BoxItem.Amount);
        Assert.That(s.Window.Fields[0].Focused, Is.True);
        s.Shell.Player.TypeText("7");
        Assert.That(s.Window.Box.Amount, Is.EqualTo(7));
    }

    /// <summary>The window of a phone ends above its keyboard: a box is laid out again in what is left, with its line in sight.</summary>
    [Test]
    [GameData]
    public void ABoxStaysInTheRoomAboveTheKeyboard([Values(5, 7, 8, 0xa, 0xc, 0xd, 0xe, 0x12, 0x26)] int type)
    {
        var s = Drawn(Pixel);
        Ask(type, Middle, b =>
        {
            if (type is 0xd or 0x12 or 0x26) b.SetItem(Potion());
            if (type is not (0x12 or 0x26)) b.SetInput(0, "", 12, 0, 0);
            if (type == 0xe) b.SetCheckbox0("Delete it", false);
        });
        s.Run(0.6);
        // a keyboard takes about half of the height
        s.Resize(Pixel.Width / PixelUnit, 700 / PixelUnit);
        s.Run(0.1);
        for (int i = 0; i < s.Window.Box.Entries.Count; i++)
        {
            var p = s.Window.EntryPlace(i);
            Assert.That(s.At(p.X, p.Y).Y, Is.GreaterThanOrEqualTo(0));
            Assert.That(s.At(p.X, p.Y + p.Height).Y, Is.LessThanOrEqualTo(700 / PixelUnit));
        }
        var ok = s.Window.Laid.Find(BoxItem.Button, 0);
        Assert.That(s.At(ok.X, ok.Y + ok.Height).Y, Is.LessThanOrEqualTo(700 / PixelUnit), "the button");
        s.Click(BoxItem.Button);
    }
}
