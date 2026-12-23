using System.Linq.Expressions;
using System.Reflection;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The npc talk drawn by the engine (<see cref="TalkWindow"/>) beside the original window: each page kind gets the same input in
/// both, and has to send, sound and show the same (needs MS2_DATA).</summary>
[DataFixture]
public partial class TalkWindowTests
{
    /// <summary>One of the two windows under test.</summary>
    sealed class Talk
    {
        public UiHost Host;
        public TalkCinematicController C;
        public Player Player;
        public Runtime Machine;
        public TalkWindowHost Native;     // null: the movie
        public Action Tick;               // the phone window's time
        public readonly List<string> Log = new();

        public void Run(int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                Player.Tick();
                Native?.Advance(1 / 60.0);
                Tick?.Invoke();
            }
        }

        public TalkWindow Window => Native.Window;
        AsDisplayObject Named(string name) => Host.FindNamed(name) as AsDisplayObject;
        static double Round(double v) => Math.Round(v, 1);
        static bool Seen(AsDisplayObject o)
        {
            for (var p = o; p != null; p = p.Parent) if (!p.visible) return false;
            return o != null;
        }

        public int Choices
        {
            get
            {
                if (Native != null) return Window.ChoiceCount;
                int n = 0;
                while (Named("distractor" + n) != null) n++;
                return n;
            }
        }

        /// <summary>The page as it stands, as text.</summary>
        public string Page()
        {
            if (Host.Entity == null) return "closed";
            string at = $"loaded {C.IsLoaded} complete {C.IsTalkComplete} ";
            if (Native != null)
                return at + $"npc '{Window.Npc}' focus {(Window.ChoiceCount > 0 ? Window.Focus : -1)} row {Window.FirstRow} end '{Plain(Window.EndText)}' next '{Plain(Window.NextText)}' choices {string.Join("/", Window.Choices.Select(c => c.Text))}";
            var text = Named("typingText");
            int focus = -1;
            for (int i = 0; i < Choices; i++) if (Rt.ToBoolean(Host.Get(Named("distractor" + i), "selected"))) focus = i;
            string Label(string name) => Seen(Named(name)) ? Plain(Rt.ToString(Host.Get(Named(name), "label"))) : "";
            string npc = Rt.ToString(Host.Get(Host.Get(Named("m_npc"), "textField"), "text"));
            return at + $"npc '{npc}' focus {focus} row {(int)Math.Round((73 - text.Parent.y) / 46)} end '{Label("m_end")}' next '{Label("m_next")}' choices "
                + string.Join("/", Enumerable.Range(0, Choices).Select(i => Rt.ToString(Host.Get(Named("distractor" + i), "label"))));
        }
        static string Plain(string s) => (s ?? "").Replace("\r", "\n").Trim();

        /// <summary>A place of the window on the stage; the original's units.</summary>
        public void MouseTo(double x, double y)
        {
            var (gx, gy) = ((AsDisplayObject)Host.Entity).LocalToGlobal(x, y);
            Player.MouseMove(gx, gy);
        }
        public void Click(double x, double y) { MouseTo(x, y); Run(1); Player.MouseButton(true); Player.MouseButton(false); }
    }

    static readonly string[] NotSends = { "PageStarted", "PageShown", "PageTextShown" };

    /// <summary>Every event of the controller writes its name and arguments: what is sent, played and asked of the other dialogs.</summary>
    static void Listen(TalkCinematicController c, List<string> log)
    {
        foreach (var e in typeof(TalkCinematicController).GetEvents(BindingFlags.Public | BindingFlags.Instance))
        {
            if (NotSends.Contains(e.Name)) continue;
            var args = e.EventHandlerType!.GetMethod("Invoke")!.GetParameters().Select(p => Expression.Parameter(p.ParameterType)).ToArray();
            var all = Expression.NewArrayInit(typeof(object), args.Select(a => Expression.Convert(a, typeof(object))));
            Action<object[]> write = a => log.Add(e.Name + "(" + string.Join(",", a) + ")");
            e.AddEventHandler(c, Expression.Lambda(e.EventHandlerType, Expression.Invoke(Expression.Constant(write), all), args).Compile());
        }
        c.ShowBox = box => log.Add("box " + box.GetType().Name);
    }

    static Talk Open(bool native, TalkCinematicController.TalkContent page, int buttons, Action<TalkCinematicController> setup = null, bool open = true,
        (int W, int H, double Scale)? size = null, Func<IReadOnlyList<string>> pick = null)
    {
        var t = new Talk();
        void Set(TalkCinematicController c)
        {
            Listen(c, t.Log);
            c.UgcSignRandom = () => 1;
            if (size is { } s) (c.ClientWidth, c.ClientHeight, c.MovieScale) = s;
            setup?.Invoke(c);
            t.C = c;
            if (native) t.Native = new TalkWindowHost(c);
        }
        if (!native) (t.Host, _, t.Player, t.Machine) = TalkCinematicTests.Load(page, buttons, Set, open: open, pick: pick);
        else
        {
            var c = TalkCinematicTests.NewController(page, buttons, pick);
            Set(c);
            t.Player = t.Native.Player;
            t.Host = TalkCinematicTests.NewHost(t.Player, c);
            Assert.That(t.Host.Load(), Is.True);
            for (int i = 0; i < 60 && open && !c.IsLoaded; i++) t.Run(1);
        }
        return t;
    }

    static TalkCinematicController.TalkContent Page(int kind)
    {
        var page = new TalkCinematicController.TalkContent { Script = "One\nTwo", QuestId = 5 };
        if (kind is 9 or 10 or 19) for (int i = 1; i <= 7; i++) page.Distractors.Add(("Choice " + i, i != 3));
        if (kind is 3 or 4 or 17) page.OpenTalkReward = true;
        return page;
    }

    static void Setup(TalkCinematicController c, int kind)
    {
        c.Flags = 1 | 2 | 8;
        c.QuestOf = q => new("Quest", 10, "");
        c.QuestRewardOf = q => new() { Exp = 1234567, Meso = 2, Karma = 3 };
        c.RouletteDialogOpen = () => true;
        c.OwnAccount = () => 7;
        c.UgcSignPlotKnown = _ => true;
        c.UgcSignPlot = () => 3;
        c.PlayerLevel = () => 50;
        if (kind is 3 or 17) c.Reward.Meso = 99;
    }

    /// <summary>What a player can do on a page, by the places of the original window.</summary>
    static readonly (string Name, Action<Talk> Do)[] Inputs =
    {
        ("the next key", t => t.C.Key(TalkCinematicController.TalkKey.Next)),
        ("the next key twice", t => { t.C.Key(TalkCinematicController.TalkKey.Next); t.Run(2); t.C.Key(TalkCinematicController.TalkKey.Next); }),
        ("the end key", t => t.C.Key(TalkCinematicController.TalkKey.End)),
        ("down and next", t => { t.C.Key(TalkCinematicController.TalkKey.Down); t.Run(1); t.C.Key(TalkCinematicController.TalkKey.Next); }),
        ("down to the last choice, up and next", t =>
        {
            for (int i = 0; i < 12; i++) t.C.Key(TalkCinematicController.TalkKey.Down);
            t.Run(1);
            for (int i = 0; i < 3; i++) t.C.Key(TalkCinematicController.TalkKey.Up);
            t.Run(1);
            t.C.Key(TalkCinematicController.TalkKey.Next);
        }),
        ("the second number key", t => t.C.ChoiceKey(2)),
        ("a number without a choice", t => t.C.ChoiceKey(9)),
        ("a click on next", t => t.Click(1380, 1170)),
        ("two clicks on next", t => { t.Click(1380, 1170); t.Click(1380, 1170); }),
        ("a click on end", t => t.Click(1200, 1170)),
        ("a click on the second choice", t => t.Click(900, ChoiceY(1))),
        ("a double click on the second choice", t => { t.Click(900, ChoiceY(1)); t.Click(900, ChoiceY(1)); }),
        ("a click on the second choice with the one click option", t => { t.C.SingleClickChoices = () => true; t.Click(900, ChoiceY(1)); t.Run(1); t.C.Key(TalkCinematicController.TalkKey.Next); }),
        ("a press on a choice let go on another", t => { t.MouseTo(900, ChoiceY(0)); t.Player.MouseButton(true); t.MouseTo(900, ChoiceY(1)); t.Player.MouseButton(false); t.Run(1); t.C.Key(TalkCinematicController.TalkKey.Next); }),
        ("a press on next let go beside it", t => { t.MouseTo(1380, 1170); t.Player.MouseButton(true); t.MouseTo(1380, 900); t.Player.MouseButton(false); }),
        ("a press on next let go on end", t => { t.MouseTo(1380, 1170); t.Player.MouseButton(true); t.MouseTo(1200, 1170); t.Player.MouseButton(false); }),
        ("the wheel and a click on a choice", t => { t.MouseTo(900, 1000); t.Player.Wheel(-1); t.Run(3); t.Click(900, ChoiceY(1)); t.Run(1); t.C.Key(TalkCinematicController.TalkKey.Next); }),
        ("a click on the text", t => t.Click(600, 910)),
    };
    static double ChoiceY(int at) => 894 + (2 + at) * 46 + 20;

    static readonly int[] Kinds = Enumerable.Range(1, 19).ToArray();

    [Test]
    [GameData]
    public void EveryPageKindSendsWhatTheOriginalWindowSends([ValueSource(nameof(Kinds))] int kind)
    {
        var wrong = new List<string>();
        int sent = 0;
        foreach (var (name, act) in Inputs)
        {
            string Try(bool native)
            {
                var t = Open(native, Page(kind), kind, c => Setup(c, kind));
                string opened = t.Page();
                act(t);
                t.Run(3);
                string early = t.Page();
                t.Run(80);      // a reward is there by now
                act(t);
                t.Run(3);
                sent += t.Log.Count;
                return $"{opened}\n    {early}\n    {t.Page()}\n    {string.Join(" ", t.Log)}";
            }
            string movie = Try(false), window = Try(true);
            if (movie != window) wrong.Add($"{name}:\n  original {movie}\n  native   {window}");
        }
        TestContext.WriteLine($"kind {kind}: {Inputs.Length} inputs, {sent / 2} sends each");
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
    }

    /// <summary>Several pages of one talk: what a page leaves behind (the buttons' places, the focus, the scrolled rows) must not reach the next.</summary>
    [Test]
    [GameData]
    public void PagesOfOneTalkFollowEachOtherAsInTheOriginal()
    {
        string Try(bool native)
        {
            var t = Open(native, Page(4), 4, c => Setup(c, 4));
            var all = new List<string>();
            foreach (int kind in new[] { 2, 9, 7, 3, 9, 1, 6, 5, 2, 4 })
            {
                t.C.OnServerPage(Page(kind), kind);
                t.Run(90);
                all.Add($"kind {kind}: {t.Page()}");
                foreach (var (x, y) in new[] { (1200, 1170), (1380, 1170) })
                {
                    t.MouseTo(x, y);
                    all.Add("  " + (t.Native != null ? t.Window.Hover.Part is TalkSpot.End ? "m_end" : t.Window.Hover.Part is TalkSpot.Next ? "m_next" : ""
                        : t.Player.MouseTarget(t.Player.MouseX, t.Player.MouseY)?.name is "m_end" or "m_next" ? t.Player.MouseTarget(t.Player.MouseX, t.Player.MouseY).name : ""));
                }
                for (int i = 0; i < 5; i++) t.C.Key(TalkCinematicController.TalkKey.Down);
                t.Run(1);
                all.Add("  " + t.Page());
            }
            return string.Join("\n", all) + "\n" + string.Join(" ", t.Log);
        }
        Assert.That(Try(true), Is.EqualTo(Try(false)));
    }

    [Test]
    [GameData]
    public void TheWindowStandsWhereTheOriginalStands()
    {
        var wrong = new List<string>();
        foreach (var (w, h, s) in new[] { (1920, 1080, 1.0), (1280, 720, 1.0), (1280, 720, 1.5), (1920, 1200, 1.0), (1024, 768, 1.0), (1366, 768, 1.4056), (1600, 1200, 1.0),
            (1440, 900, 1.25), (1680, 1050, 1.0), (2560, 1080, 1.0), (3440, 1440, 1.0), (3840, 2160, 0.5), (3120, 1440, 1.0) })
        {
            string At(bool native)
            {
                var t = Open(native, Page(9), 9, size: (w, h, s));
                var e = (AsDisplayObject)t.Host.Entity;
                return FormattableString.Invariant($"{e.x:0.##},{e.y:0.##} x{e.scaleX:0.####} {t.C.GetLowerCutGlobalY()} {t.C.GetIllustGlobalX()}");
            }
            string movie = At(false), window = At(true);
            if (movie != window) wrong.Add($"{w}x{h} at {s}: original {movie}, native {window}");
        }
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
    }
}
