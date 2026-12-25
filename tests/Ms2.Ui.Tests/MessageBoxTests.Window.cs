using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using Ms2.Ui.Touch;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The drawn message box in its window: how it moves, is dragged, follows the stage, and what a phone changes.</summary>
public partial class MessageBoxTests
{
    /// <summary>A drawn box in its window beside the movie, with time and a mouse.</summary>
    sealed class Shown
    {
        public MessageBoxController Boxes;
        public UiHost Movie, Host;
        public MessageBoxWindow Window;
        public MessageBoxWindowHost Shell;
        public AsMovieClip Entity => Shell.Entity;

        public void Run(double seconds)
        {
            for (int i = (int)Math.Round(seconds * 60); i > 0; i--) { Movie.Player.Tick(); Shell.Advance(1 / 60.0); }
        }

        /// <summary>The stage's place of a point of the box.</summary>
        public (double X, double Y) At(double x, double y) => (Entity.x + x * Window.Scale, Entity.y + y * Window.Scale);
        public void Down(double x, double y) { Shell.Player.MouseMove(x, y); Shell.Player.MouseButton(true); }
        public void Up(double x, double y) { Shell.Player.MouseMove(x, y); Shell.Player.MouseButton(false); }
        public void Click(double x, double y) { Down(x, y); Up(x, y); }
        public (double X, double Y) Middle(BoxItem item, int index = 0)
        {
            var p = Window.Laid.Find(item, index);
            return At(p.X + p.Width / 2, p.Y + p.Height / 2);
        }
        public void Click(BoxItem item, int index = 0) { var (x, y) = Middle(item, index); Click(x, y); }

        public void Resize(double width, double height)
        {
            Shell.Player.StageW = width; Shell.Player.StageH = height;
            Shell.Controller.Layout(width, height);
        }
    }

    // a Pixel 7 Pro on its side, the cut-out on the left
    static readonly PhoneScreen Pixel = new(3120, 1440, 512, 145);
    const double PixelUnit = 2;

    static Shown Drawn(PhoneScreen? phone = null)
    {
        var (h, c) = Load();
        var s = new Shown { Boxes = c, Movie = h, Window = new MessageBoxWindow() };
        if (phone is { } screen) s.Window.Sizes = () => MessageBoxWindow.PhoneSize.For(screen, PixelUnit);
        s.Shell = new MessageBoxWindowHost(c, s.Window);
        s.Host = new UiHost(s.Shell.Player, s.Shell.Controller, h.Model);
        Assert.That(s.Host.Load(), Is.True);
        if (phone is { } p) s.Resize((p.Width + 2) / PixelUnit, (p.Height + 2) / PixelUnit);   // a movie's stage is a pixel larger on every side
        s.Shell.Advance(1 / 60.0);
        c.Native = s.Window;
        return s;
    }

    static Listener Ask(int type = 1, string msg = "Sure?", Action<MessageBoxData> more = null)
    {
        var l = new Listener { OnAnswer = MessageBoxQueue.Next };   // as the dialogs that ask do
        var b = MessageBoxQueue.Create(type, msg, l, "tag");
        more?.Invoke(b);
        MessageBoxQueue.Show(b);
        return l;
    }

    [Test]
    [GameData]
    public void ADrawnBoxSlidesInAnswersAPressOnceAndIsGone()
    {
        var s = Drawn();
        var l = Ask();
        Assert.That(s.Boxes.DrawnNative, Is.True);
        Assert.That((s.Entity.visible, s.Shell.Sheet.visible), Is.EqualTo((true, true)));
        s.Run(0.05);
        Assert.That(s.Entity.alpha, Is.InRange(0.01, 0.99));
        s.Run(0.6);
        Assert.That(s.Entity.alpha, Is.EqualTo(1).Within(0.001));
        Assert.That((s.Entity.x, s.Entity.y), Is.EqualTo((Math.Floor((1280 - s.Window.Laid.Width) / 2), Math.Floor((720 - s.Window.Laid.Height) / 2))));
        s.Click(BoxItem.Button, 1);
        Assert.That(l.Answers, Is.EqualTo(new[] { (1, "tag") }));
        s.Click(640, 360);
        s.Run(0.6);
        Assert.That(l.Answers, Has.Count.EqualTo(1));
        Assert.That((s.Entity.visible, s.Shell.Sheet.visible, s.Boxes.IsIdle), Is.EqualTo((false, false, true)));
    }

    [Test]
    [GameData]
    public void ThePaintedBoxOnlyFadesAndStaysWhereItIs()
    {
        var s = Drawn();
        Ask(0x28, "A long time ago", b => { b.Title = "Name"; b.SetButtonLabels("Yes", "No", ""); });
        var from = (s.Entity.x, s.Entity.y);
        s.Run(0.4);
        Assert.That(s.Entity.alpha, Is.InRange(0.3, 0.99));
        Assert.That((s.Entity.x, s.Entity.y), Is.EqualTo(from));
        s.Run(0.6);
        Assert.That(s.Entity.alpha, Is.EqualTo(1).Within(0.001));
        var (x, y) = s.At(30, 200);
        s.Down(x, y); s.Up(x + 100, y + 50); s.Run(0.1);
        Assert.That((s.Entity.x, s.Entity.y), Is.EqualTo(from));
    }

    [Test]
    [GameData]
    public void TheQuitQuestionStandsInItsSceneAndAnswersOnce([Values(0, 1, -1)] int press, [Values] bool phone)
    {
        var s = Drawn(phone ? Pixel : null);
        var l = Ask(MessageBoxContent.ExitPicture, "Leave the game?", b => b.SetButtonLabels("Exit", "Stay", ""));
        Assert.That(s.Boxes.DrawnNative, Is.True);
        Assert.That(s.Entity.alpha, Is.EqualTo(1).Within(0.001), "the scene fades by itself");
        var from = (s.Entity.x, s.Entity.y);
        s.Run(0.6);
        Assert.That((s.Entity.x, s.Entity.y), Is.EqualTo(from));
        var places = s.Window.Laid.Places;
        var one = places.Single(p => p.Of.Item == BoxItem.Button && p.Of.Index == 0);
        var two = places.Single(p => p.Of.Item == BoxItem.Button && p.Of.Index == 1);
        Assert.That((one.Y, one.Width), Is.EqualTo((two.Y, two.Width)));
        Assert.That((one.X + two.X + two.Width) / 2, Is.EqualTo(s.Window.Laid.Width / 2).Within(0.6));
        // on a phone the scene is as high as the screen: it stands lower, or its figure would be cut
        Assert.That(one.Y - one.Of.Y, Is.EqualTo(phone ? MessageBoxLayout.FigureOver : 0).Within(0.001));
        Assert.That(one.Y + one.Height, Is.LessThan(s.Window.Laid.Height));
        // beside the buttons nothing happens, neither a move nor an answer
        var (x, y) = s.At(30, 100);
        s.Down(x, y); s.Shell.Player.MouseMove(x + 60, y + 60); s.Run(0.1); s.Up(x + 60, y + 60);
        Assert.That((s.Entity.x, s.Entity.y), Is.EqualTo(from));
        Assert.That(l.Answers, Is.Empty);
        s.Boxes.ProcessKey("enter");
        Assert.That(l.Answers, Is.Empty, "Enter does not quit");
        var quit = s.Middle(BoxItem.Button, 0);
        if (press < 0) s.Boxes.ProcessKey("escape"); else s.Click(BoxItem.Button, press);
        Assert.That(l.Answers, Is.EqualTo(new[] { (press < 0 ? 1 : press, "tag") }));
        s.Click(quit.X, quit.Y);
        s.Run(0.8);
        Assert.That(l.Answers, Has.Count.EqualTo(1));
        Assert.That((s.Entity.visible, s.Boxes.IsIdle), Is.EqualTo((false, true)));
    }

    [Test]
    [GameData]
    public void ALongLabelWidensBothButtonsOfTheQuitQuestionOutwards()
    {
        var s = Drawn();
        s.Window.LabelWidth = _ => 260;
        Ask(MessageBoxContent.ExitPicture, "Leave the game?", b => b.SetButtonLabels("Exit", "Stay", ""));
        var b = s.Window.Laid.Places.Where(p => p.Of.Item == BoxItem.Button).OrderBy(p => p.X).ToArray();
        Assert.That(b.Select(p => p.Width), Is.All.GreaterThanOrEqualTo(260));
        Assert.That(b[1].X - b[0].X - b[0].Width, Is.EqualTo(1).Within(0.6));
        Assert.That((b[0].X + b[1].X + b[1].Width) / 2, Is.EqualTo(s.Window.Laid.Width / 2).Within(0.6));
    }

    [Test]
    [GameData]
    public void ABoxIsDraggedByItsPictureNotByAButtonAndStaysOnTheStage()
    {
        var s = Drawn();
        var l = Ask();
        s.Run(0.6);
        var from = (X: s.Entity.x, Y: s.Entity.y);
        var (x, y) = s.Middle(BoxItem.Button);
        s.Down(x, y); s.Shell.Player.MouseMove(x + 60, y + 90); s.Run(0.1); s.Up(x + 60, y + 90);
        Assert.That((s.Entity.x, s.Entity.y), Is.EqualTo(from));
        Assert.That(l.Answers, Is.Empty, "let go beside the button");
        (x, y) = s.At(12, 12);
        s.Down(x, y); s.Shell.Player.MouseMove(x + 60, y + 90); s.Run(0.1); s.Up(x + 60, y + 90);
        Assert.That((s.Entity.x, s.Entity.y), Is.EqualTo((from.X + 60, from.Y + 90)));
        (x, y) = s.At(12, 12);
        s.Down(x, y); s.Shell.Player.MouseMove(x - 2000, y - 2000); s.Run(0.1); s.Up(x - 2000, y - 2000);
        s.Run(0.1);
        Assert.That((s.Entity.x, s.Entity.y), Is.EqualTo((0.0, 0.0)));
        Assert.That(s.Window.PlaceOf(s.Window.Current), Is.EqualTo((0.0, 0.0)));
    }

    [Test]
    [GameData]
    public void ANoticeOpensWhereTheLastOneStoodAndNeverOffTheStage()
    {
        var s = Drawn();
        void Notice() => Ask(0, "Notice", b => b.Modaless = true);
        MessageBoxData.SaveModalessPosition(101, 203, 1000, 720);
        Notice();
        s.Run(0.6);
        Assert.That(s.Shell.Sheet.visible, Is.False);
        Assert.That((s.Entity.x, s.Entity.y), Is.EqualTo((Math.Floor(101 * 1.28), 203.0)));
        MessageBoxQueue.Clear(1);
        MessageBoxData.SaveModalessPosition(1270, 715, 1280, 720);
        Notice();
        s.Run(0.6);
        Assert.That((s.Entity.x, s.Entity.y), Is.EqualTo((1280 - s.Window.Laid.Width, 720 - s.Window.Laid.Height)));
    }

    /// <summary>A notice that comes while a question waits, and a question alone: the sheet and the place are the movie's.</summary>
    [Test]
    [GameData]
    public void ANoticeOverAQuestionIsPlacedAndHasASheetAsInTheMovie()
    {
        var s = Drawn();
        (double X, double Y, bool Sheet) Run(bool native, bool question, bool notice)
        {
            MessageBoxQueue.Clear(1);
            s.Boxes.Native = native ? s.Window : null;
            MessageBoxData.SaveModalessPosition(100, 200, 1280, 720);
            if (question) Ask(1, "Question");
            if (notice) Ask(0, "Notice", b => b.Modaless = true);
            for (int i = 0; i < 40; i++) { s.Movie.Player.AdvanceTime(17); s.Run(1 / 60.0); }
            if (native) return (s.Entity.x, s.Entity.y, s.Shell.Sheet.visible);
            var box = Box(s.Movie);
            return (Math.Floor(Rt.ToNumber(s.Movie.Get(box, "x"))), Math.Floor(Rt.ToNumber(s.Movie.Get(box, "y"))), Sheet(s.Movie.Player.Stage));
        }
        // the movie's sheet has no name of its own: it is the one picture as large as the stage
        static bool Sheet(AsContainer of)
        {
            if (!of.visible || of.alpha <= 0) return false;
            for (int i = 0; i < of.numChildren; i++)
            {
                var o = of.getChildAt(i);
                if (o is AsContainer { numChildren: > 0 } c ? Sheet(c) : o.visible && o.alpha > 0 && o.width >= 1280 && o.height >= 720) return true;
            }
            return false;
        }
        Assert.That(Run(false, true, false).Sheet, Is.True, "the movie takes the presses beside a question");
        Assert.Multiple(() =>
        {
            foreach (var (question, notice) in new[] { (true, false), (false, true), (true, true) })
            {
                var theirs = Run(false, question, notice);
                Assert.That(Run(true, question, notice), Is.EqualTo(theirs), $"question {question}, notice {notice}");
            }
        });
    }

    [Test]
    [GameData]
    public void ABoxKeepsToTheMiddleOfAStageThatChanges()
    {
        var s = Drawn();
        Ask();
        s.Run(0.6);
        s.Resize(1600, 900);
        s.Run(0.1);
        Assert.That((s.Entity.x, s.Entity.y), Is.EqualTo((Math.Floor((1600 - s.Window.Laid.Width) / 2), Math.Floor((900 - s.Window.Laid.Height) / 2))));
        Assert.That((s.Shell.Sheet.width, s.Shell.Sheet.height), Is.EqualTo((1600.0, 900.0)));
    }

    /// <summary>Behind which box the stage becomes dark, and how much of it: the movie's own clip is measured.</summary>
    [Test]
    [GameData]
    public void OnlyTheBoxesTheMovieDarkensAreDarkened([Values(1280, 1600, 1024)] int width)
    {
        int height = width == 1024 ? 768 : width == 1280 ? 720 : 900;
        var s = Drawn();
        s.Movie.Player.StageW = width; s.Movie.Player.StageH = height;
        s.Boxes.Layout(width, height);
        s.Resize(width, height);
        // the dark clip is the only thing on the movie's stage that is wider than the stage and holds one opaque picture
        (double, double, double)? Theirs()
        {
            var stage = s.Movie.Player.Stage;
            for (int i = 0; i < stage.numChildren; i++)
                if (stage.getChildAt(i) is AsMovieClip { visible: true, numChildren: 1 } o && o.width > width && o.getChildAt(0) is { visible: true, alpha: > 0.99 })
                    return (Math.Round(o.x), Math.Round(o.y), Math.Round(o.width));
            return null;
        }
        var dark = new List<int>();
        foreach (int type in MessageBoxLayout.Drawn)
        {
            s.Boxes.Native = null;
            MessageBoxQueue.Show(Sample(type, "Question"));
            for (int i = 0; i < 130; i++) s.Movie.Player.Tick();
            var theirs = Theirs();
            if (theirs != null) dark.Add(type);
            MessageBoxQueue.Clear(1);
            s.Boxes.Native = s.Window;
            MessageBoxQueue.Show(Sample(type, "Question"));
            s.Run(0.1);
            if (s.Boxes.DrawnNative) Assert.That(s.Shell.Dark, Is.EqualTo(theirs), $"box {type:x}");
            MessageBoxQueue.Clear(1);
            s.Run(0.6);
            Assert.That(s.Shell.Dark, Is.Null, $"after box {type:x}");
        }
        Assert.That(dark, Is.EqualTo(new[] { MessageBoxContent.ExitPicture }));
    }

    /// <summary>A change of the field and the end of the connection close every box with 1, the end of the program's stage with 0.</summary>
    [Test]
    [GameData]
    public void EveryAnswerComesOnceAlsoWhenTheBoxesAreClosedFromOutside([Values("yes", "no", "enter", "escape", "field", "scene", "clear", "withdraw", "replace")] string how)
    {
        var s = Drawn();
        s.Boxes.InputGraceMs = 0;      // one box right behind the other
        List<(int, string)> Run(bool native)
        {
            MessageBoxQueue.Clear(0);
            s.Boxes.Native = native ? s.Window : null;
            var l = Ask();
            s.Run(0.6);
            Assert.That(s.Boxes.DrawnNative, Is.EqualTo(native));
            for (int twice = 0; twice < 2; twice++)
                switch (how)
                {
                    case "yes" or "no":
                        if (!native) { if (twice == 0) Click(s.Movie, how == "yes" ? "m_button0" : "m_button1"); }
                        else if (s.Window.Laid != null) s.Click(BoxItem.Button, how == "yes" ? 0 : 1);
                        break;
                    case "field": SceneChange.FieldUnloaded(); break;
                    case "scene": SceneChange.GameSceneLeft(); break;
                    case "clear": MessageBoxQueue.Clear(0); break;
                    case "withdraw": MessageBoxQueue.Withdraw(MessageBoxQueue.Current()); break;
                    case "replace": if (twice == 0) MessageBoxQueue.Show(MessageBoxQueue.Create(0, "The connection was lost.", null, "lost")); else MessageBoxQueue.Clear(1); break;
                    default: s.Boxes.ProcessKey(how); break;
                }
            s.Run(0.6);
            Assert.That(s.Boxes.IsIdle, Is.True);
            return l.Answers;
        }
        var theirs = Run(false);
        Assert.That(theirs, Has.Count.LessThanOrEqualTo(1));
        Assert.That(Run(true), Is.EqualTo(theirs));
    }

    [Test]
    [GameData]
    public void ABoxTheWindowGivesUpOpensAgainInTheMovieAndStillAnswersOnce()
    {
        var s = Drawn();
        var l = Ask();
        s.Run(0.6);
        s.Boxes.DropNative();
        for (int i = 0; i < 20; i++) s.Movie.Player.Tick();
        Assert.That((s.Boxes.DrawnNative, s.Boxes.IsIdle), Is.EqualTo((false, false)));
        Assert.That(l.Answers, Is.Empty);
        Click(s.Movie, "m_button0");
        Assert.That(l.Answers, Is.EqualTo(new[] { (0, "tag") }));
        Assert.That(s.Boxes.IsIdle, Is.True);
    }

    [Test]
    [GameData]
    public void AKindTheWindowDoesNotDrawOpensInTheMovieAndIsToldOnce()
    {
        var s = Drawn();
        var told = new List<int>();
        s.Window.Refused = told.Add;
        for (int i = 0; i < 2; i++)
        {
            Ask(0xb, "Notice?", b => b.SetInput(0, "abc", 300, 1, 0x14));
            Assert.That(s.Boxes.DrawnNative, Is.False);
            MessageBoxQueue.Clear(0);
        }
        Assert.That(told, Is.EqualTo(new[] { 0xb }));
        Ask();
        Assert.That(s.Boxes.DrawnNative, Is.True);
    }

    [Test]
    [GameData]
    public void ABoxThatStaysOpenTakesADoubleClickAsOne()
    {
        var s = Drawn();
        var l = new Listener();   // answers, and leaves the box open
        MessageBoxQueue.Show(MessageBoxQueue.Create(1, "Sure?", l, "tag"));
        s.Run(0.6);
        for (int i = 0; i < 4; i++) { s.Click(BoxItem.Button); s.Run(0.1); }
        Assert.That(l.Answers, Is.EqualTo(new[] { (0, "tag") }));
        s.Run(0.2);
        s.Click(BoxItem.Button, 1);
        Assert.That(l.Answers, Is.EqualTo(new[] { (0, "tag"), (1, "tag") }));
        // the next box has a pause of its own
        MessageBoxQueue.Next();
        var next = Ask();
        s.Run(0.1);
        s.Click(BoxItem.Button);
        Assert.That(next.Answers, Is.EqualTo(new[] { (0, "tag") }));
    }

    [Test]
    [GameData]
    public void TheTimeRunsDownAndAnswersNoOnce()
    {
        var s = Drawn();
        var l = Ask(1, "Hurry", b => b.SetTimer(3, 0, ""));
        s.Run(2.8);
        Assert.That(l.Answers, Is.Empty);
        s.Run(2);
        Assert.That(l.Answers, Is.EqualTo(new[] { (1, "tag") }));
        Assert.That(s.Boxes.IsIdle, Is.True);
    }

    // ---- what a box asks for before it can be answered

    [Test]
    [GameData]
    public void TheButtonAndTheKeyWaitForTheCheckBox([Values(0x19, 0x1f)] int type)
    {
        var s = Drawn();
        var l = Ask(type, "Agree?", b => { b.SetCheckbox0("I agree", false); b.MustCheck = true; });
        s.Run(0.6);
        s.Click(BoxItem.Button);
        s.Boxes.ProcessKey("enter");
        Assert.That(l.Answers, Is.Empty);
        s.Click(BoxItem.Check);
        Assert.That(s.Window.Box.Checks[0].On, Is.True);
        s.Click(BoxItem.Button);
        Assert.That(l.Answers, Is.EqualTo(new[] { (0, type == 0x19 ? "tag,true" : "tag,checkbox0:true") }));
    }

    [Test]
    [GameData]
    public void APressBesideAnOpenListOnlyClosesIt()
    {
        var s = Drawn();
        var l = Ask(0x16, "Invite", b => b.SetChoices("Bob", new[] { "New chat", "Chat 1", "Chat 2" }));
        s.Run(0.6);
        s.Click(BoxItem.DropDown);
        Assert.That(s.Window.ListOpen, Is.True);
        s.Click(5, 5);
        Assert.That(s.Window.ListOpen, Is.False);
        s.Click(BoxItem.DropDown);
        var row = s.Window.RowPlace(2);
        var (x, y) = s.At(row.X + 20, row.Y + 5);
        s.Click(x, y);
        Assert.That((s.Window.ListOpen, s.Window.Box.Chosen), Is.EqualTo((false, 2)));
        Assert.That(s.Window.Choice(s.Window.Current, "m_dropdown"), Is.EqualTo("Chat 2"));
        Assert.That(l.Answers, Is.Empty);
    }

    [Test]
    [GameData]
    public void ThePackagesNameTheirTimeAndPriceAndTheTextFollowsTheChoice()
    {
        var s = Drawn();
        s.Window.Translate = k => k switch
        {
            "$s_autoaction_package" => "{0}/{1}/{2}", "$s_autoaction_desc" => "do {0} {1} {2}", "$s_common_hour_duration_param" => "{0}h", "$s_common_min_param" => "{0}m",
            "$s_autoaction_original_merat" => "{0} merat", "$s_autoaction_sale_merat" => "{0}>{1} merat", "$s_autoaction_original_meso" => "{0} meso", "$s_autoaction_sale_meso" => "{0}>{1} meso", _ => k,
        };
        Listener Extend(uint sale) => Ask(0x24, "", b =>
        {
            b.SetBuff(90000001, 1, "Buff", "");
            b.SetButtonPreset(1);
            Packages(b, (60, 100, 0), (30, 55, 0), (1445, 12345, 0), (0, 0, 1234567), (120, 10, 0), (61, 99, 0));
            b.Values["saleRate"] = sale;
        });
        Extend(0);
        Assert.That(s.Window.Box.Rows.Select(r => r.Label), Is.EqualTo(new[] { "Fishing/1h/100 merat", "Fishing/30m/55 merat", "Fishing/24h 5m/12,345 merat", "Fishing//1,234,567 meso", "Fishing/2h/10 merat", "Fishing/1h 1m/99 merat" }));
        Assert.That(s.Window.Laid.Places.Count(p => p.Of.Item == BoxItem.Radio), Is.EqualTo(6));
        Assert.That(s.Window.Box.Text("m_msg"), Is.EqualTo("do Fishing 1h 1m 99 merat"));
        s.Run(0.6);
        s.Click(BoxItem.Radio, 1);
        Assert.That(s.Window.Box.Text("m_msg"), Is.EqualTo("do Fishing 30m 55 merat"));
        MessageBoxQueue.Clear(0);
        var l = Extend(3333);
        Assert.That(s.Window.Box.Rows[0].Label, Is.EqualTo("Fishing/1h/100>66 merat"));
        s.Run(0.6);
        s.Click(BoxItem.Radio, 3);
        s.Click(BoxItem.Button);
        Assert.That(l.Answers, Is.EqualTo(new[] { (0, "false,4") }));
    }

    // ---- the phone

    [Test]
    public void OnAPhoneAButtonIsAsHighAsAFingerNeeds()
    {
        var size = MessageBoxWindow.PhoneSize.For(Pixel, PixelUnit);
        Assert.That(size.Fit * PixelUnit * MessageBoxLayout.ButtonHeight, Is.EqualTo(142).Within(1.01));
        Assert.That(size.Finger, Is.EqualTo(MessageBoxLayout.ButtonHeight).Within(0.01));
        Assert.That(size.Side * PixelUnit, Is.EqualTo(146).Within(0.01), "the cut-out and the stage's pixel outside the window");
    }

    [Test]
    [GameData]
    public void OnAPhoneNoBoxLeavesTheScreenAndEveryPartIsWithinReach([Values(1, 4, 14)] int lines)
    {
        var s = Drawn(Pixel);
        double tap = MessageBoxWindow.PhoneSize.For(Pixel, PixelUnit).Finger;
        var off = new List<string>();
        int seen = 0;
        foreach (var (name, type, more) in Shapes())
        {
            MessageBoxQueue.Clear(0);
            var b = Sample(type, string.Join("\n", Enumerable.Repeat("Do you want to do this?", lines)));
            more?.Invoke(b);
            MessageBoxQueue.Show(b);
            Assert.That(s.Boxes.DrawnNative, Is.True, name);
            s.Run(1);
            seen++;
            double w = s.Window.Laid.Width * s.Window.Scale, h = s.Window.Laid.Height * s.Window.Scale;
            double edge = s.Window.Layout.Staged ? 1 : 0;   // a scene as high as the screen, without a frame: whole places round it by a pixel
            double left = s.Entity.x * PixelUnit - 1, top = s.Entity.y * PixelUnit - 1;   // on the screen
            if (left < 145 || left + w * PixelUnit > Pixel.Width - 145 + 0.01 || top < -edge || top + h * PixelUnit > Pixel.Height + 0.01 + edge) off.Add($"{name}: {s.Entity.x:0},{s.Entity.y:0} {w:0}x{h:0}");
            foreach (var p in s.Window.Laid.Places)
            {
                if (p.X < -0.5 || p.Y < -0.5 || p.X + p.Width > s.Window.Laid.Width + 0.5 || p.Y + p.Height > s.Window.Laid.Height + 0.5) off.Add($"{name}: {p.Of.Name} leaves the box");
                if (p.Of.Item == BoxItem.Button && s.Window.HitTest(p.X + p.Width / 2, p.Y + p.Height / 2) != new BoxHit(BoxSpot.Button, p.Of.Index)) off.Add($"{name}: {p.Of.Name} is covered");
                if (p.Of.Item == BoxItem.Check && s.Window.HitTest(p.X + p.Width / 2, p.Y + p.Height / 2 + tap * 0.4) != new BoxHit(BoxSpot.Check, p.Of.Index)) off.Add($"{name}: {p.Of.Name} is too low for a finger");
            }
        }
        foreach (var o in off) TestContext.WriteLine(o);
        Assert.That(seen, Is.GreaterThan(30));
        Assert.That(off, Is.Empty);
    }

    [Test]
    [GameData]
    public void OnAPhoneThePackagesFitTheScreenAndStandAFingerApart([Values] bool check)
    {
        var s = Drawn(Pixel);
        var size = MessageBoxWindow.PhoneSize.For(Pixel, PixelUnit);
        var b = Sample(0x24, "Do you want to do this?");
        if (!check) b.SetCheckbox0("", false);
        MessageBoxQueue.Show(b);
        s.Run(0.6);
        Assert.That(s.Window.Scale, Is.EqualTo(size.Fit).Within(1e-9), "as large as every other box");
        var rows = Enumerable.Range(0, 3).Select(i => s.Window.Laid.Find(BoxItem.Radio, i)).ToArray();
        foreach (var (p, q) in rows.Zip(rows.Skip(1)))
            Assert.That(Math.Max(Math.Abs(q.X - p.X), Math.Abs(q.Y - p.Y)), Is.GreaterThanOrEqualTo(size.Finger - 0.01));
        foreach (var p in rows) Assert.That(s.Window.HitTest(p.X + p.Width / 2, p.Y + p.Height / 2), Is.EqualTo(new BoxHit(BoxSpot.Radio, p.Of.Index)));
        Assert.That(s.Window.Laid.Message.Y, Is.GreaterThanOrEqualTo(rows.Max(p => p.Y + p.Height) - 0.01), "the message is under the choices");
        if (s.Window.Laid.Find(BoxItem.Check) is { } c) Assert.That(c.Y, Is.GreaterThanOrEqualTo(s.Window.Laid.Message.Y + s.Window.Laid.Message.Height - 6));
    }

    /// <summary>A box a little higher than the screen becomes wider for a text that needs fewer lines then, not for a single line.</summary>
    [Test]
    [GameData]
    public void OnlyATextThatNeedsTheWidthMakesABoxWider([Values] bool words)
    {
        var s = Drawn(Pixel);
        s.Window.Measure = (e, _, width) => e.Item == BoxItem.Message && words ? (Math.Ceiling(1000 / width) * 27, 27) : (27, 27);
        MessageBoxQueue.Show(Sample(0x26, "Do you want to do this?"));
        s.Run(0.6);
        var laid = s.Window.Laid;
        Assert.That((laid.Height + 2 * MessageBoxLayout.Edge) * s.Window.Scale * PixelUnit, Is.EqualTo(Pixel.Height).Within(5), "as high as the screen lets it be");
        Assert.That(laid.Width, words ? Is.GreaterThan(500) : Is.EqualTo(358).Within(1));
        Assert.That(laid.Message.Height, Is.GreaterThanOrEqualTo(laid.Message.Content), "nothing of it is hidden");
    }

    /// <summary>The text under the message keeps as much free over the dark field's lower edge as on its left, on a phone and where it grows.</summary>
    [Test]
    [GameData]
    public void TheLastTextOfABuffBoxDoesNotStandOnTheEdgeOfItsField([Values] bool phone, [Values(1, 12)] int times)
    {
        var s = Drawn(phone ? Pixel : null);
        s.Window.Measure = Large;
        var b = Sample(0x24, "Do you want to do this?");
        b.SetBuff(b.BuffId, b.BuffLevel, "What the effect does", string.Join(" ", Enumerable.Repeat("What it does besides.", times)));
        MessageBoxQueue.Show(b);
        s.Run(0.6);
        var dark = s.Window.Laid.Find(BoxItem.Dark);
        var last = s.Window.Laid.Places.Find(p => p.Of.Name == "m_extraBuffDesc");
        double lines = s.Window.Measure(last.Of, MessageBoxLayout.TextOf(last.Of, s.Window.Box), last.Width).Height;
        Assert.That(lines, Is.GreaterThan(0));
        Assert.That(dark.Y + dark.Height - (last.Y + MessageBoxLayout.TextTop + lines), Is.GreaterThanOrEqualTo(MessageBoxLayout.UnderLast - 0.01));
    }

    /// <summary>Text one and a half times as large: a letter is 11 wide and a line 27 high.</summary>
    static (double Height, double Line) Large(BoxElement e, string text, double width) =>
        string.IsNullOrEmpty(text) ? (0, 0) : (27 * Math.Ceiling(text.Length * 11 / Math.Max(11, width)), 27);

    [Test]
    [GameData]
    public void OnAPhoneABoxWithTooMuchTextIsSmallerAndItsRowsStayAFingerApart([Values(0x23, 0x24)] int type)
    {
        var s = Drawn(Pixel);
        var size = MessageBoxWindow.PhoneSize.For(Pixel, PixelUnit);
        s.Window.Measure = Large;
        MessageBoxQueue.Show(Sample(type, string.Concat(Enumerable.Repeat("Some more words to read. ", 14))));
        s.Run(0.6);
        var w = s.Window;
        double finger = size.Finger * size.Fit;
        Assert.That(w.Laid.Height * w.Scale, Is.LessThanOrEqualTo(Pixel.Height / PixelUnit + 0.01), "the whole box is on the screen");
        Assert.That(w.Laid.Width * w.Scale, Is.LessThanOrEqualTo((Pixel.Width - 2 * 145) / PixelUnit + 0.01));
        Assert.That(w.Scale, Is.GreaterThan(size.Fit * 0.6));
        var pressed = w.Laid.Places.FindAll(p => p.Of.Item is BoxItem.Step or BoxItem.Radio);
        Assert.That(pressed, Has.Count.GreaterThanOrEqualTo(3));
        foreach (var (p, q) in pressed.Zip(pressed.Skip(1)))
            Assert.That(Math.Max(Math.Abs(q.X + q.Width / 2 - p.X - p.Width / 2), Math.Abs(q.Y - p.Y)) * w.Scale, Is.GreaterThanOrEqualTo(finger - 0.5));
    }

    [Test]
    [GameData]
    public void AHigherMessageDoesNotLieOverTheLastPackage()
    {
        var s = Drawn();
        double height = 18;
        s.Window.Measure = (e, _, _) => e.Item == BoxItem.Message ? (height, 18) : (18, 18);
        (double Message, double End, double Box) Of(double message)
        {
            height = message;
            MessageBoxQueue.Clear(0);
            var b = Sample(0x24, "Sure?");
            b.SetCheckbox0("", false);
            MessageBoxQueue.Show(b);
            var (m, last) = (s.Window.Laid.Message, s.Window.Laid.Find(BoxItem.Radio, 2));
            return (m.Y + (m.Height - m.Content) / 2, last.Y + last.Height, s.Window.Laid.Height);
        }
        var one = Of(18);
        Assert.That(one.Box, Is.EqualTo(327), "one line has room in the box as it is");
        Assert.That((one.Message, one.End), Is.EqualTo((236, 237)), "where the original has them: only the line's empty top is beside the row");
        foreach (double message in new double[] { 27, 36, 54, 81, 162 })
        {
            var at = Of(message);
            Assert.That(at.Message, Is.GreaterThanOrEqualTo(at.End - 2.01), $"{message} high");
            Assert.That(at.Box, Is.GreaterThanOrEqualTo(one.Box));
        }
    }

    [Test]
    [GameData]
    public void TheWordsOfAnAddressStayInOneLine()
    {
        var s = Drawn();
        s.Window.Measure = (e, text, width) => e.Symbol == MessageBoxLayout.RoomLabel ? (18, 18) : (18, 22);
        BoxPlace[] Row()
        {
            MessageBoxQueue.Clear(0);
            MessageBoxQueue.Show(Sample(0xc, "Which room?"));
            return s.Window.Laid.Places.Where(p => p.Of.Item is BoxItem.Input or BoxItem.Text).OrderBy(p => p.X).ToArray();
        }
        foreach (var p in Row()) Assert.That((p.X, p.Y, p.Width), Is.EqualTo((p.Of.X, p.Of.Y, p.Of.Width)), "as in the original where they fit");
        double before = s.Window.Laid.Height;
        s.Window.Measure = (e, text, width) => e.Symbol == MessageBoxLayout.RoomLabel ? (width < 57 ? 54 : 27, 27) : (27, 27);
        var row = Row();
        Assert.That(row, Has.Length.EqualTo(4));
        foreach (var p in row.Where(p => p.Of.Item == BoxItem.Text)) Assert.That((p.Width, p.Content), Is.EqualTo((57, 27)));
        foreach (var (p, q) in row.Zip(row.Skip(1))) Assert.That(q.X - p.X - p.Width, Is.EqualTo(q.Of.X - p.Of.X - p.Of.Width).Within(0.01), "as far apart as in the original");
        Assert.That(row[0].X - row[0].Of.X, Is.EqualTo(-16).Within(0.01), "the row stays in the middle");
        Assert.That(s.Window.Laid.Height, Is.EqualTo(before));
    }

    [Test]
    [GameData]
    public void TheButtonsAreAsWideAsTheLongestLabelAsksFor()
    {
        var s = Drawn();
        double wide = 0;
        s.Window.LabelWidth = _ => wide;
        double WidthOf(double label)
        {
            wide = label;
            MessageBoxQueue.Clear(0);
            Ask(1, "Sure?");
            var row = s.Window.Laid.Places.FindAll(p => p.Of.Item == BoxItem.Button);
            Assert.That(row, Has.Count.EqualTo(2));
            Assert.That(row[1].X, Is.EqualTo(row[0].X + row[0].Width).Within(1e-9));
            Assert.That(row[0].X + row[1].X + row[1].Width, Is.EqualTo(s.Window.Laid.Width).Within(1e-9), "in the middle");
            Assert.That(row[0].Width, Is.EqualTo(row[1].Width));
            return row[0].Width;
        }
        Assert.That(WidthOf(60), Is.EqualTo(MessageBoxLayout.ButtonWidth));
        Assert.That(WidthOf(120), Is.EqualTo(140));
        Assert.That(WidthOf(500), Is.EqualTo((358 - 14) / 2.0), "never past the dark field");
    }

    [Test]
    [GameData]
    public void OnAPhoneATapBesideTheBoxAnswersNothingAndTheButtonAnswersAtItsPlace()
    {
        var s = Drawn(Pixel);
        var l = Ask();
        s.Run(0.6);
        Assert.That(s.Window.Scale, Is.GreaterThan(1.5));
        foreach (var (x, y) in new[] { (5.0, 5.0), (1555.0, 715.0), (s.Entity.x - 3, s.Entity.y + 40), (780.0, s.Entity.y - 3) }) s.Click(x, y);
        s.Run(0.2);
        Assert.That(l.Answers, Is.Empty);
        s.Click(BoxItem.Button);
        Assert.That(l.Answers, Is.EqualTo(new[] { (0, "tag") }));
    }

    /// <summary>What opens a box may be tapped twice: the second tap lies where the box's button is now.</summary>
    [Test]
    [GameData]
    public void OnAPhoneTheSecondOfTwoQuickTapsAnswersNothing([Values] bool phone)
    {
        var s = Drawn(phone ? Pixel : null);
        var l = Ask();
        s.Run(0.2);
        s.Click(BoxItem.Button);
        Assert.That(l.Answers, Has.Count.EqualTo(phone ? 0 : 1));
        if (!phone) return;
        s.Run(0.2);
        s.Click(BoxItem.Button);
        Assert.That(l.Answers, Is.EqualTo(new[] { (0, "tag") }));
    }

    /// <summary>The player can put the keyboard away without the line losing the focus, and a slow phone draws few frames in the time a
    /// box takes no answer.</summary>
    [Test]
    [GameData]
    public void OnAPhoneATapOnTheLineOfABoxThatJustOpenedAsksForTheKeyboard([Values(0.1, 0.5)] double after, [Values("", "abc")] string text)
    {
        var s = Drawn(Pixel);
        var l = Ask(5, "Name?", b => b.SetInput(0, text, 20, 0, 0));
        s.Run(after);
        var line = s.Window.Fields[0];
        int told = line.KeyboardVersion;
        s.Click(BoxItem.Input);
        Assert.That((line.Focused, line.KeyboardVersion > told, l.Answers.Count), Is.EqualTo((true, true, 0)));
    }

    [Test]
    [GameData]
    public void OnAPhoneAFingerPullsALongMessage()
    {
        var s = Drawn(Pixel);
        Ask(0x10, string.Join("\n", Enumerable.Range(0, 60).Select(i => "Line " + i)));
        s.Run(0.6);
        Assert.That(s.Window.HasScroll && s.Window.Scroll.Last > 0, Is.True);
        var at = (s.Entity.x, s.Entity.y);
        var m = s.Window.Laid.Message;
        var (x, y) = s.At(m.X + 40, m.Y + m.Height - 10);
        s.Down(x, y);
        s.Shell.Player.MouseMove(x, y - 3 * s.Window.Laid.Line * s.Window.Scale);
        s.Up(x, y - 3 * s.Window.Laid.Line * s.Window.Scale);
        Assert.That(s.Window.Scroll.First, Is.EqualTo(3));
        Assert.That((s.Entity.x, s.Entity.y), Is.EqualTo(at));
    }

    [Test]
    [GameData]
    public void OnAPhoneTheQuantityIsSetByItsButtons()
    {
        var s = Drawn(Pixel);
        MessageBoxQueue.Show(Sample(0x29, ""));
        s.Run(0.6);
        var box = s.Window.Box;
        Assert.That((box.Amount, box.Most), Is.EqualTo((3, 1234)));
        var l = (Listener)box.Data.Listener;
        foreach (var (step, amount) in new[] { (1, 4), (2, 14), (3, 114), (4, 1234), (2, 1234), (0, 1), (0, 1), (2, 11) })
        {
            s.Click(BoxItem.Step, step);
            Assert.That(box.Amount, Is.EqualTo(amount), "button " + step);
        }
        s.Click(BoxItem.Button);
        Assert.That(l.Answers, Is.EqualTo(new[] { (0, "tag,11") }));
    }

    [Test]
    [GameData]
    public void TheItemsACraftTakesStandInTheMiddle([Values(1, 2, 3, 5)] int count)
    {
        var s = Drawn();
        s.Window.Measure = (_, _, _) => (21, 21);       // one line of the game's font
        Ask(0x23, "Make it?", b =>
        {
            b.SetItem(Potion());
            b.SetRequiredItems(Enumerable.Range(0, count).Select(i => (20000028, 1, i + 1)).ToArray());
        });
        s.Run(0.6);
        var row = s.Window.Laid.Places.FindAll(p => p.Of.Item == BoxItem.Needed);
        Assert.That(row, Has.Count.EqualTo(count));
        Assert.That((row[0].X + row[^1].X + row[^1].Width) / 2, Is.EqualTo(s.Window.Laid.Width / 2).Within(0.5));
        Assert.That(s.Window.Laid.Height, Is.EqualTo(s.Window.Layout.Height), "a question of one line needs no more room");
    }

    [Test]
    [GameData]
    public void ATradeWithoutTheShopsFunctionShowsItsPriceWithTheCoin()
    {
        var s = Drawn();
        Ask(0x12, "Buy it?", b => b.SetItem(Potion()));
        s.Run(0.6);
        Assert.That(s.Window.Box.Price, Does.StartWith("3,600 <").And.Contain("export_common_icon_meso_h21"));
    }

    [Test]
    [GameData]
    public void TheShopWritesThePriceOfTheChosenCount()
    {
        var s = Drawn(Pixel);
        var asked = new List<(object Serial, long Total)>();
        Func<object[], object> price = a =>
        {
            asked.Add((a[0], Convert.ToInt64(a[2])));
            s.Host.Set(a[1], "htmlText", "<b>" + a[2] + "</b> mesos");
            return null;
        };
        Ask(0x12, "Buy it?", b =>
        {
            var item = Potion();
            (item.Count, item.Max, item.Price) = (1, 50, 100);
            b.SetItem(item);
            b.Values["shopTradeChangePriceFuntion"] = price;
            b.Values["shopSerialID"] = 200;
        });
        s.Run(0.6);
        s.Click(BoxItem.Step, 2);
        Assert.That(s.Window.Box.Price, Is.EqualTo("<b>1100</b> mesos"));
        Assert.That(asked[^1], Is.EqualTo(((object)200, 1100L)));
    }

    [Test]
    [GameData]
    public void TheClubsOwnBuffIsTheChosenRow()
    {
        // the original always starts on the first row, so that OK alone changed the club's buff
        var s = Drawn();
        s.Boxes.InputGraceMs = 0;      // one box right behind the other
        foreach (int row in new[] { 0, 1, 2 })
        {
            var buff = tables.ClubBuffs.FindById(row + 1);
            Assert.That(buff, Is.Not.Null);
            var l = Ask(0x25, "Choose", b => { b.BuffId = buff.EffectId; b.BuffLevel = buff.EffectLevel; });
            s.Run(0.6);
            Assert.That(s.Boxes.DrawnNative, Is.True);
            s.Boxes.ProcessKey("enter");
            Assert.That(l.Answers, Is.EqualTo(new[] { (0, (row + 1).ToString()) }), "row " + row);
            s.Run(0.6);
        }
    }

    [Test]
    [GameData]
    public void TheTermsPagesOpenAndTheBoxStays()
    {
        var s = Drawn();
        var l = new Listener();
        l.OnAnswer = () => { if (l.Answers[^1].Item1 < 2) MessageBoxQueue.Next(); };
        MessageBoxQueue.Show(MessageBoxQueue.Create(0x1e, "Terms", l, "tag"));
        s.Run(0.6);
        int pages = 0;
        for (int page = 0; page < 2; page++)
        {
            if (!s.Window.Box.HasPage(page)) continue;
            s.Click(BoxItem.Page, page);
            Assert.That(s.Window.Counting, Is.True, "a second press is not taken yet");
            s.Run(0.6);
            Assert.That(s.Window.Counting, Is.False);
            pages++;
            Assert.That(l.Answers[^1], Is.EqualTo((2 + page, "tag")));
            Assert.That((s.Window.Box.Open, l.Answers.Count), Is.EqualTo((true, pages)));
        }
        Assert.That(pages, DataSets.Name == "cms2" ? Is.Zero : Is.GreaterThan(0), "the Chinese client shows no terms pages");
        s.Click(BoxItem.Button);
        Assert.That(l.Answers, Has.Count.EqualTo(pages + 1));
        Assert.That(s.Boxes.IsIdle, Is.True);
    }

    [Test]
    [GameData]
    public void ASaleIsTakenBackOnlyWhenItMayBe([Values] bool may)
    {
        var s = Drawn();
        var l = Ask(0x1d, "Fetch it?", b => { b.Extra = "pickup:101,5"; b.SetRetraction(may ? 1 : 0); b.SetItem(Potion()); });
        s.Run(0.6);
        s.Click(BoxItem.Retract);
        if (may) Assert.That(l.Answers, Is.EqualTo(new[] { (0, "retraction:101,5") }));
        else
        {
            Assert.That(l.Answers, Is.Empty);
            s.Click(BoxItem.Button);
            Assert.That(l.Answers, Is.EqualTo(new[] { (0, "pickup:101,5") }));
        }
    }

    [Test]
    [GameData]
    public void TheKeysStandBesideTheCaptionsWhenAskedFor()
    {
        var s = Drawn();
        Ask();
        Assert.That((s.Window.Box.Hint(0), s.Window.Box.Hint(1)), Is.EqualTo(("", "")));
        MessageBoxQueue.Clear(0);
        s.Boxes.KeyHints = true;
        Ask();
        Assert.That((s.Window.Box.Hint(0), s.Window.Box.Hint(1)), Is.EqualTo((" [Enter]", " [Esc]")));
    }

    [Test]
    [GameData]
    public void AMessageThatChangesKeepsTheBoxInTheMiddle()
    {
        var s = Drawn();
        Ask();
        s.Run(0.6);
        double height = s.Window.Laid.Height;
        s.Boxes.UpdateMessage(string.Join("\n", Enumerable.Repeat("One more line", 9)));
        Assert.That(s.Window.Laid.Height, Is.GreaterThan(height));
        Assert.That(s.Entity.y, Is.EqualTo(Math.Floor((720 - s.Window.Laid.Height) / 2)));
        s.Boxes.UpdateMessage(string.Join("\n", Enumerable.Repeat("One more line", 90)));
        Assert.That((s.Window.HasScroll, s.Window.Laid.Height * s.Window.Scale <= 720), Is.EqualTo((true, true)));
        Assert.That(s.Entity.y, Is.GreaterThanOrEqualTo(0));
    }

    /// <summary>The list of the key reset box: the kinds in it, the one it opens on and what OK answers, beside the movie's.</summary>
    [Test]
    [GameData]
    public void TheInputResetBoxOpensAndAnswersAsTheMoviesDoes([Values("0", "1")] string index)
    {
        var s = Drawn();
        s.Movie.Model.FeatureEnabledByName = _ => true;
        s.Boxes.PadKind = () => 1;
        (string Shown, string Answers) Run(bool drawn)
        {
            s.Boxes.Native = drawn ? s.Window : null;
            var l = Ask(6, "Sure?", b => { b.Args.Add(index); b.SetButtonPreset(2); });
            Assert.That(s.Boxes.DrawnNative, Is.EqualTo(drawn));
            s.Run(0.8);
            string shown;
            if (drawn)
            {
                shown = s.Window.Box.Rows[s.Window.Box.Chosen].Label;
                Assert.That(s.Window.Box.Rows, Has.Count.EqualTo(2));
                s.Click(BoxItem.Button);
            }
            else
            {
                shown = (s.Movie.Child("textField", (AsDisplayObject)s.Movie.Get(Box(s.Movie), "m_dropdown")) as AsTextField)?.text;
                Click(s.Movie, "m_button0");
            }
            s.Run(0.8);
            return (shown, string.Join(" ", l.Answers));
        }
        var theirs = Run(false);
        TestContext.WriteLine(theirs);
        Assert.That(Run(true), Is.EqualTo(theirs));
    }

    [Test]
    [GameData]
    public void TheTextPagesBarScrollsByItsArrowsAndTheWheel()
    {
        var s = Drawn();
        Ask(0x13, string.Join("\n", Enumerable.Range(1, 60).Select(i => "Line " + i)));
        s.Run(0.6);
        Assert.That((s.Window.HasScroll, s.Window.Offset), Is.EqualTo((true, 0.0)));
        var bar = s.Window.Laid.Scroll;
        double arrow = MessageBoxLayout.ScrollArrow * s.Window.Layout.BarBy / 2;
        var down = s.At(bar.X + bar.Width / 2, bar.Y + bar.Height - arrow);
        s.Click(down.X, down.Y);
        double one = s.Window.Offset;
        Assert.That(one, Is.GreaterThan(0), "the lower arrow");
        var up = s.At(bar.X + bar.Width / 2, bar.Y + arrow);
        s.Click(up.X, up.Y);
        Assert.That(s.Window.Offset, Is.EqualTo(0), "the upper arrow");
        var (x, y) = s.Window.Laid.Message is var m ? (m.X + m.Width / 2, m.Y + m.Height / 2) : default;
        Assert.That(s.Window.Wheel(x, y, -400), Is.True);
        Assert.That(s.Window.Offset, Is.EqualTo(s.Window.Laid.Message.Content - s.Window.Laid.Message.Height).Within(s.Window.Laid.Line), "the last line shows");
    }

    /// <summary>The lines of a text stand further apart than one of them is high; what scrolls shows whole ones only, at every step.</summary>
    [Test]
    [GameData]
    public void AScrolledMessageShowsWholeLinesOnly([Values(1, 0x10, 0x13, 0x24)] int type, [Values(17.0, 20.5)] double pitch)
    {
        const double gap = 3;
        const int lines = 40;
        var s = Drawn(Pixel);
        s.Window.Measure = (e, text, width) => e.Item == BoxItem.Message ? (lines * pitch - gap, pitch) : (14, 14);
        Ask(type, "a long text");
        s.Run(0.6);
        var m = s.Window.Laid.Message;
        Assert.That(s.Window.HasScroll, Is.True);
        double seen = (m.Height - MessageBoxLayout.TextTop) / pitch;
        Assert.That(seen, Is.EqualTo(Math.Round(seen)).Within(0.001).And.GreaterThanOrEqualTo(2), "whole lines");
        int steps = 0;
        for (int last = -1; s.Window.Scroll.First != last; steps++)
        {
            last = s.Window.Scroll.First;
            Assert.That(s.Window.Offset / pitch, Is.EqualTo(Math.Round(s.Window.Offset / pitch)).Within(0.001), $"step {steps}");
            s.Window.Scroll.MoveTo(last + 1);
        }
        Assert.That(s.Window.Offset + seen * pitch, Is.EqualTo(lines * pitch).Within(0.001), "the last line shows, and nothing under it");
    }

    /// <summary>A last line that is higher than the others is seen whole at the end too.</summary>
    [Test]
    [GameData]
    public void TheEndOfAScrolledMessageIsSeenWhole()
    {
        var s = Drawn();
        s.Window.Measure = (e, text, width) => e.Item == BoxItem.Message ? (30 * 17 + 40, 17) : (14, 14);
        Ask(0x10, "a long text");
        s.Run(0.6);
        s.Window.Scroll.MoveTo(1000);
        var m = s.Window.Laid.Message;
        Assert.That(s.Window.Offset + m.Height, Is.GreaterThanOrEqualTo(MessageBoxLayout.TextTop + m.Content));
    }

    static IEnumerable<TestCaseData> FingerCases() => Shapes().Select(c => new TestCaseData(c.Type, c.More).SetArgDisplayNames(c.Name));

    /// <summary>A finger finds in the middle of each part of a drawn box what it finds in the movie's.</summary>
    [TestCaseSource(nameof(FingerCases))]
    [GameData]
    public void AFingerFindsInADrawnBoxWhatItFindsInTheMovies(int type, Action<MessageBoxData> more)
    {
        var s = Drawn();
        void Open(bool drawn)
        {
            s.Boxes.Native = drawn ? s.Window : null;
            var b = Sample(type, "Sure?");
            more?.Invoke(b);
            MessageBoxQueue.Show(b);
            Assert.That(s.Boxes.DrawnNative, Is.EqualTo(drawn));
            s.Run(MessageBoxLayout.Of(type) is { Staged: true } ? 3 : 1);     // the scene's buttons come in with it
        }
        Open(true);
        var wrong = new List<string>();
        var ours = new List<(string What, double X, double Y, WindowLook Look)>();
        foreach (var p in s.Window.Laid.Places)
        {
            double x = p.X + p.Width / 2, y = p.Y + p.Height / 2;
            if (s.Window.HitTest(x, y) is not { Part: not (BoxSpot.None or BoxSpot.Panel) } hit) continue;
            var (sx, sy) = s.At(x, y);
            var look = s.Shell.Look(sx, sy);
            // an item in a box has a tooltip and nothing else. The movie's has the menu of every slot, whose double and right click no box answers
            if (hit.Part is BoxSpot.Slot or BoxSpot.Needed)
            {
                if (look != new WindowLook(FingerHit.None, FingerSpot.Slot)) wrong.Add($"{hit.Part} {hit.Index}: {look}");
                continue;
            }
            ours.Add(($"{hit.Part} {hit.Index}", x, y, look));
        }
        ours.Add(("ground", 6, s.Window.Laid.Height / 2, s.Shell.Look(s.At(6, 0).X, s.At(0, s.Window.Laid.Height / 2).Y)));
        MessageBoxQueue.Clear(1);
        s.Run(1);
        Open(false);
        var box = (AsDisplayObject)Box(s.Movie);
        foreach (var (what, x, y, look) in ours)
        {
            // the movie's scene is 1920 wide, the drawn one is its middle part
            var (mx, my) = box.LocalToGlobal(x + (MessageBoxLayout.Of(type) is { Staged: true } ? (1920 - 1024) / 2 : 0), y);
            var theirs = WindowTargets.At(s.Movie.Player, box, s.Boxes.Movie, mx, my);
            string line = $"{what} at {x:0},{y:0}: original {theirs}, native {look}";
            TestContext.WriteLine(line);
            if (theirs with { Row = 0 } != look with { Row = 0 }) wrong.Add(line);
        }
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
    }

    /// <summary>A box of the size for a phone is not looked at for a finger: it takes the finger as the mouse and finds the part itself.</summary>
    [Test]
    [GameData]
    public void ABoxForAPhoneTakesTheFingerItself()
    {
        var s = Drawn(Pixel);
        Ask();
        s.Run(0.6);
        var (x, y) = s.Middle(BoxItem.Button);
        Assert.That(s.Shell.Look(x, y), Is.EqualTo(new WindowLook(FingerHit.None, FingerSpot.Raw)));
    }
}
