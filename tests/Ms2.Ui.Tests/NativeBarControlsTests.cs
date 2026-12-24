using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The main bar's buttons, slots and gamepad pictures without the movie, against the running movie, tick by tick.</summary>
public partial class HudTests
{
    const uint BarSkill = 11000011;

    /// <summary>One of the two bars with what it told its controller.</summary>
    sealed class BarRun
    {
        public UiHost H;
        public MainPlayerInfoController C;
        public readonly List<string> Said = new();
        public string Tooltip = "none";
        public bool Native => C.Native != null;

        /// <summary>A clip of the movie's slot part by its path.</summary>
        public AsDisplayObject Clip(string path)
        {
            var o = (AsDisplayObject)H.Child("m_slot");
            foreach (string p in path.Split('/')) o = (o as AsContainer)?.Children.FirstOrDefault(x => x.InstanceName == p);
            return o;
        }
    }

    UiModel SlotModel()
    {
        var m = Model();
        m.HasLocalPlayer = true;
        var t = new ServerKeyTable();
        t.Apply(new Maple2.PacketLib.Tools.ByteReader(ServerKeyTable.Write(0, false, Array.Empty<KeyBinding>(), 0,
            new IReadOnlyList<(int, QuickSlotEntry)>[] { new[] { (3, new QuickSlotEntry((int)BarSkill, 0, 0)) } })));
        m.Keys = new KeyTable(packs, "en");
        m.ServerKeys = t;
        m.Keys.Apply(t);
        Assert.That(m.Keys.LoadDefaultPadKeys(1), Is.True);
        return m;
    }

    BarRun Bar(bool native)
    {
        var m = SlotModel();
        var jobs = new JobSystem(m.Tables.Skills);
        jobs.Read(1, 100, new[] { new BookSkill((int)BarSkill, 1, false, true, false) });
        var run = new BarRun();
        var c = run.C = new MainPlayerInfoController
        {
            Send = p =>
            {
                var w = new Maple2.PacketLib.Tools.ByteWriter();
                p.Write(w);
                run.Said.Add($"send {p.Op} {Convert.ToHexString(w.Buffer.AsSpan(0, w.Length))}");
            },
            PressKey = k => run.Said.Add("key " + k),
            UseSkill = s => run.Said.Add("skill " + s),
            Notice = n => run.Said.Add("notice " + n),
            SlotWorld = () => new SlotWorld
            {
                Tables = m.Tables.Skills, HasPc = true, Jobs = jobs, Level = 20, Hp = 1000, Sp = 1000, Ep = 1000,
                HasEffect = (_, _, _, _) => false, CooldownRemain = (_, _) => 0, CooldownTotal = _ => (3, false),
            },
        };
        c.QuickSlotPageChanged += p => run.Said.Add("page " + p);
        var h = run.H = native ? LoadNativeBar(c, m, new MoviePlaces(Load(new MainPlayerInfoController { Send = _ => { } }, Model()))) : Load(c, m);
        h.TopMost += () => run.Said.Add("topmost");
        var external = h.Player.External;
        h.Player.External = (name, args) =>
        {
            string text = string.Join(" ", (args ?? []).Select(a => a as string));
            if (text.Contains("destroyTooltip")) run.Tooltip = "none";
            else if (text.Contains("createTooltip")) run.Tooltip = ((Ms2.Avm2.AsObject)args[2]).DynamicKeys.Any() ? "shown" : "none";     // the movie also sends an empty one
            return external?.Invoke(name, args);
        };
        var stage = new UiStage();
        stage.Add(h, () => (h.Player.MouseX, h.Player.MouseY), () => 0);
        (h.Player.StageW, h.Player.StageH) = (1920, 1080);
        c.Layout(1920, 1080);
        if (native) ((NativePartHost)c.PartHost).Join(stage);
        return run;
    }

    /// <summary>Both bars side by side: every step does the same to both and compares them after each tick.</summary>
    sealed class BarPair(BarRun movie, BarRun native, Func<BarRun, string> state)
    {
        public readonly BarRun Movie = movie, Native = native;
        public Func<BarRun, string> State = state;
        readonly List<string> wrong = new();

        public void Run(string when, int ticks, Action<BarRun> first = null)
        {
            foreach (var b in new[] { Movie, Native })
            {
                b.Said.Clear();
                first?.Invoke(b);
            }
            for (int i = 1; i <= ticks; i++)
            {
                Movie.H.Player.Tick();
                Native.H.Player.Tick();
                Native.C.Native.Step(1000 / 60.0);
                if (wrong.Count > 25) return;
                var (a, b) = (State(Movie), State(Native));
                if (a != b)
                {
                    var (al, bl) = (a.Split('\n'), b.Split('\n'));
                    var at = Enumerable.Range(0, Math.Max(al.Length, bl.Length)).Where(k => al.ElementAtOrDefault(k) != bl.ElementAtOrDefault(k))
                        .Select(k => $"movie {al.ElementAtOrDefault(k)} / native {bl.ElementAtOrDefault(k)}");
                    wrong.Add($"{when}, tick {i}: {string.Join("; ", at)}");
                    break;
                }
            }
            string ms = string.Join(", ", Movie.Said), ns = string.Join(", ", Native.Said);
            if (ms != ns) wrong.Add($"{when}: movie said [{ms}], native [{ns}]");
        }

        public void Judge()
        {
            Assert.That(wrong, Is.Empty, "\n" + string.Join("\n", wrong));
            Assert.That(Native.H.RT.Errors, Is.Empty);
        }
    }

    static string At(double x, double y) => $"{Math.Round(x, 1) + 0.0:0.0},{Math.Round(y, 1) + 0.0:0.0}";

    static readonly string[] BarButtons = { "m_skillExpansion/m_toggle", "m_commonExpansion/m_toggle", "m_page/m_prev", "m_page/m_next" };

    static string ListOf(BarRun b) => b.C.SlotExpand ? "m_gamePadSkillCommon" : "m_skillCommon";

    /// <summary>The buttons' pictures and places, the page's number and the tooltip.</summary>
    static string Buttons(BarRun b)
    {
        var lines = new List<string>();
        if (b.Native)
        {
            var c = b.C.Native.Controls;
            foreach (var x in new[] { c.Skills, c.Common, c.Previous, c.Next })
                lines.Add($"picture {x.Frame / 10} at {Global(b, x.Place)} alpha {x.Place.Alpha:0.00}");
            lines.Add("page " + c.Page);
        }
        else
        {
            foreach (string path in BarButtons)
            {
                var o = (AsMovieClip)b.Clip(ListOf(b) + "/" + path);
                var (x, y) = o.LocalToGlobal(0, 0);
                lines.Add($"picture {o.Frame / 10} at {At(x, y)} alpha {o.Parent.alpha:0.00}");
            }
            lines.Add("page " + ((AsTextField)b.Clip(ListOf(b) + "/m_page/m_pageNum")).Text);
        }
        lines.Add("tooltip " + b.Tooltip);
        return string.Join("\n", lines);
    }

    static string Global(BarRun b, in PartPlace p)
    {
        var (x, y) = ((AsDisplayObject)b.H.Child("m_slot")).LocalToGlobal(p.X, p.Y);
        return At(x, y);
    }

    /// <summary>The touch layout puts the bar by the hexagon it finds by name, and by what that shows.</summary>
    [Test, GameData]
    public void TheNativeHexagonStandsWhereTheMoviesDoes()
    {
        RectD Hexagon(BarRun b)
        {
            foreach (var k in ((AsContainer)b.H.Entity).Children)
                if (k is AsContainer c && k.InstanceName == "m_playerInfo")
                {
                    var r = c.VisibleBounds();
                    var (x, y) = c.LocalToGlobal(r.X, r.Y);
                    return new RectD(x, y, r.W, r.H);
                }
            return default;
        }
        RectD movie = Hexagon(Bar(false)), native = Hexagon(Bar(true));
        Assert.That(native, Is.EqualTo(movie));
    }

    [Test, GameData]
    public void TheNativeBarsButtonsRunAsTheMovies([Values] bool pad)
    {
        var pair = new BarPair(Bar(false), Bar(true), _ => "");
        pair.Run("the arrangement", 90, b => b.C.SetGamePadMode(pad));
        pair.State = Buttons;
        void Try(string name, string path)
        {
            var o = pair.Movie.Clip(ListOf(pair.Movie) + "/" + path).GetBounds(null);
            double x = o.X + o.W / 2, y = o.Y + o.H / 2;
            void Mouse(string when, int ticks, double mx, double my) => pair.Run($"{name}, {when}", ticks, b => b.H.Player.MouseMove(mx, my));
            void Key(string when, int ticks, bool down, int button = 0) => pair.Run($"{name}, {when}", ticks, b => b.H.Player.MouseButton(down, button));
            Mouse("over", 12, x, y);
            Key("down", 12, true);
            Key("up", 14, false);
            Key("down again", 4, true);
            Mouse("out while down", 12, 2, 2);
            Mouse("back while down", 12, x, y);
            Mouse("out again", 4, 2, 2);
            Key("up outside", 12, false);
            Mouse("over once more", 3, x, y);
            Mouse("out early", 12, 2, 2);
            Mouse("over for the right button", 12, x, y);
            Key("right down", 4, true, 1);
            Key("right up", 4, false, 1);
            Mouse("out", 12, 2, 2);
        }
        foreach (string path in BarButtons) Try(path, path);
        pair.Run("pages off", 12, b => b.C.OnSkillSetMode(true));
        Try("page off", BarButtons[3]);
        pair.Run("pages on", 12, b => b.C.OnSkillSetMode(false));
        Try("page on", BarButtons[2]);
        pair.Judge();
    }

    /// <summary>What the slots' places say and whether a tooltip is up.</summary>
    static string SlotState(BarRun b) =>
        $"icon {b.C.VisibleSlotMask()}\ntooltip {b.Tooltip}\ndragged {(b.H.Player.DrawnOnTop != null)}";

    [Test, GameData]
    public void TheNativeBarsSlotsTakeTheMouseAsTheMovies([Values] bool pad)
    {
        var pair = new BarPair(Bar(false), Bar(true), _ => "");
        pair.Run("the arrangement", 90, b => b.C.SetGamePadMode(pad));
        pair.State = SlotState;
        (double X, double Y) Of(int slot)
        {
            var o = ((AsDisplayObject)pair.Movie.C.SlotObject(slot)).LocalToGlobal(20, 20);
            return (o.X, o.Y);
        }
        void Mouse(string when, int ticks, double mx, double my) => pair.Run(when, ticks, b => b.H.Player.MouseMove(mx, my));
        void Key(string when, int ticks, bool down, int button = 0) => pair.Run(when, ticks, b => b.H.Player.MouseButton(down, button));
        void Drag(string name, (double X, double Y) from, (double X, double Y) to)
        {
            Mouse(name + ": over", 5, from.X, from.Y);
            Key(name + ": down", 3, true);
            Mouse(name + ": a little", 3, from.X + 2, from.Y - 2);
            Mouse(name + ": on its way", 5, from.X + 12, from.Y - 12);
            Mouse(name + ": there", 5, to.X, to.Y);
            Key(name + ": dropped", 20, false);
            Mouse(name + ": away", 5, 2, 2);
        }
        var (x, y) = Of(3);
        foreach (int slot in new[] { 3, 7, 23 })
        {
            var at = Of(slot);
            Mouse($"slot {slot}: over", 5, at.X, at.Y);
            Key($"slot {slot}: down", 5, true);
            Key($"slot {slot}: up", 20, false);
            Mouse($"slot {slot}: moved on it", 5, at.X + 3, at.Y);
            Mouse($"slot {slot}: away", 5, 2, 2);
            Mouse($"slot {slot}: over again", 5, at.X, at.Y);
            Mouse($"slot {slot}: away again", 5, 2, 2);
        }
        pair.Run("with shift", 1, b => b.C.ShiftHeld = () => true);
        Mouse("shift: over", 3, x, y);
        Key("shift: down", 3, true);
        Key("shift: up", 10, false);
        pair.Run("without shift", 1, b => b.C.ShiftHeld = () => false);
        Mouse("down on one, up on another: over", 3, x, y);
        Mouse("away", 3, 2, 2);
        Drag("an empty slot", Of(7), Of(8));
        Drag("onto itself", (x, y), (x + 14, y + 14));
        Drag("beside the bar", (x, y), (960, 300));
        Drag("to another slot", (x, y), Of(5));
        Drag("to a slot that keeps its own", Of(5), Of(23));
        (double X, double Y) now = pair.Movie.C.SlotDisplayName(5).Length > 0 ? Of(5) : (x, y);
        Mouse("right: over", 3, now.X, now.Y);
        Key("right: down", 5, true, 1);
        Key("right: up", 30, false, 1);
        Mouse("right: away", 3, 2, 2);
        pair.Judge();
    }

    /// <summary>The bar was hidden while the button was down, and the button came up elsewhere: neither a drag nor a click is left of it.</summary>
    [Test, GameData]
    public void AHiddenBarForgetsThePressedButton([Values] bool right)
    {
        var b = Bar(true);
        for (int i = 0; i < 90; i++) { b.H.Player.Tick(); b.C.Native.Step(1000 / 60.0); }
        var (x, y) = ((AsDisplayObject)b.C.SlotObject(3)).LocalToGlobal(20, 20);
        b.H.Player.MouseMove(x, y);
        b.H.Player.MouseButton(true, right ? 1 : 0);
        ((NativePartHost)b.C.PartHost).Reset();
        b.Said.Clear();
        b.H.Player.MouseMove(x + 10, y);
        Assert.That(b.H.Player.Dragging, Is.False);
        b.H.Player.MouseButton(false, right ? 1 : 0);
        Assert.That(b.Said, Is.Empty);
        var next = b.C.Native.Controls.Next.Place;
        (x, y) = ((AsDisplayObject)b.H.Child("m_slot")).LocalToGlobal(next.X + 13, next.Y + 13);
        b.H.Player.MouseMove(x, y);
        b.H.Player.MouseButton(true);
        int down = b.C.Native.Controls.Next.Frame;
        ((NativePartHost)b.C.PartHost).Reset();
        Assert.That(b.C.Native.Controls.Next.Frame, Is.Not.EqualTo(down), "no picture of a pressed button is left either");
        b.H.Player.MouseButton(false);
        Assert.That(b.H.RT.Errors, Is.Empty);
    }

    /// <summary>The gamepad's pictures: which are seen, and the frame each stands in.</summary>
    static string PadState(BarRun b)
    {
        var lines = new List<string>();
        const string list = "m_gamePadSkillCommon/";
        if (b.Native)
        {
            var p = b.C.Native.Pad;
            if (!p.Shown) return "no pad";
            lines.Add("list " + p.Frame);
            for (int i = 0; i < NativePad.Modifiers; i++)
            {
                lines.Add($"ground {i} {p.GroundFrame(i)}");
                lines.Add($"caption {i} '{p.Captions[i]}'");
                lines.Add($"names {i} " + (p.NamesShown(i) ? p.NamesFrame(i) : "none"));
            }
            lines.Add("signs " + (p.Letters ? "none" : p.KindFrame(false)));
            lines.Add("letters " + (p.Letters ? p.KindFrame(true) : "none"));
            lines.Add("sticks " + p.KeysFrame);
        }
        else
        {
            var all = (AsMovieClip)b.Clip("m_gamePadSkillCommon");
            if (!all.visible) return "no pad";
            int Frame(string part) => ((AsMovieClip)b.Clip(list + part)).Frame;
            string Seen(string part) => b.Clip(list + part).visible ? Frame(part).ToString() : "none";
            lines.Add("list " + all.Frame);
            for (int i = 1; i <= NativePad.Modifiers; i++)
            {
                lines.Add($"ground {i - 1} {Frame("m_gamePadSelected" + i)}");
                lines.Add($"caption {i - 1} '{((AsTextField)b.Clip(list + "m_modifiedKey" + i + "/textField")).Text}'");
                lines.Add($"names {i - 1} " + Seen("m_skillDesc" + i));
            }
            Assert.That(Seen("m_dualPad2"), Is.EqualTo(Seen("m_dualPad1")));
            Assert.That(Seen("m_xboxPad2"), Is.EqualTo(Seen("m_xboxPad1")));
            lines.Add("signs " + Seen("m_dualPad1"));
            lines.Add("letters " + Seen("m_xboxPad1"));
            lines.Add("sticks " + ((AsMovieClip)all.Children.First(x => x is AsMovieClip && string.IsNullOrEmpty(x.InstanceName))).Frame);
        }
        return string.Join("\n", lines);
    }

    [Test, GameData]
    public void TheNativeBarsPadPicturesRunAsTheMovies()
    {
        var pair = new BarPair(Bar(false), Bar(true), PadState);
        void Hold(string when, int ticks, int i, bool down, bool names = true)
        {
            int key = pair.Movie.C.Model.Keys.FindKeyByActionAndPriority(800001 + i, 2);
            Assert.That(key, Is.Not.Zero);
            pair.Run(when, ticks, b => { b.C.ShowSkillName = () => names; b.C.ShowModifiedKeySelect(key, down); });
        }
        pair.Run("keyboard", 10);
        pair.Run("pad", 100, b => b.C.SetGamePadMode(true));
        for (int i = 0; i < 3; i++)
        {
            Hold($"held {i}", 70, i, true);
            Hold($"let go {i}", 30, i, false);
        }
        Hold("held without names", 20, 0, true, false);
        Hold("let go", 20, 0, false, false);
        Hold("held shortly", 6, 0, true);
        Hold("let go early", 6, 0, false);
        Hold("held again", 20, 0, true);
        Hold("let go again", 20, 0, false);
        pair.Run("the pad twice", 60, b => b.C.SetGamePadMode(true));
        pair.Run("keyboard again", 60, b => b.C.SetGamePadMode(false));
        pair.Run("the other pad from the keyboard", 60, b => { b.C.PadKind = () => PadKinds.Dual; b.C.SetGamePadMode(true); });
        pair.Run("the keyboard after it", 60, b => { b.C.PadKind = () => 0; b.C.SetGamePadMode(false); });
        pair.Run("the keyboard twice", 60, b => b.C.SetGamePadMode(false));
        pair.Run("pad again", 60, b => b.C.SetGamePadMode(true));
        pair.Judge();

        // the movie keeps the first pad's keys here
        var c = pair.Native.C;
        c.PadKind = () => PadKinds.Dual;
        c.SetGamePadMode(true);
        Assert.That(c.Native.Pad.Letters, Is.False);
        c.PadKind = () => 0;
        c.SetGamePadMode(true);
        Assert.That(c.Native.Pad.Letters, Is.True);
    }

    /// <summary>A cooldown of the skill in the fourth slot, and a skill set that locks the bar for its time.</summary>
    [Test, GameData]
    public void TheNativeBarShowsACooldownAndALockingSkillSet()
    {
        var b = Bar(native: true);
        var (c, m) = (b.C, b.H.Model);
        var skill = m.Tables.Skills;
        uint cools = 10100010;
        while (skill.GetSkillData(cools) is not { Condition.UseCoolDownShowUI: true, CooldownKey: > 0 }) Assert.That(++cools, Is.LessThan(10100400u), "a skill that shows its cooldown");
        var world = c.SlotWorld();
        world.Jobs = new JobSystem(skill);
        world.Jobs.Read(1, 10, new[] { new BookSkill((int)cools, 1, false, true, false) });
        float left = 7;
        (world.CooldownRemain, world.CooldownTotal) = ((id, _) => id == cools ? left : 0, _ => (10, true));
        c.SlotWorld = () => world;
        m.ServerKeys.Apply(new Maple2.PacketLib.Tools.ByteReader(ServerKeyTable.Write(0, false, Array.Empty<KeyBinding>(), 0,
            new IReadOnlyList<(int, QuickSlotEntry)>[] { new[] { (3, new QuickSlotEntry((int)cools, 0, 0)), (5, new QuickSlotEntry((int)BarSkill, 0, 0)) } })));
        c.OnShortkeyPageNotify(-1, 0);
        var slots = c.Native.Slots.Row.Slots;
        void Run(int ticks) { for (int i = 0; i < ticks; i++) { b.H.Player.Tick(); c.Native.Step(1000 / 60.0); } }

        ulong key = skill.GetSkillData(cools).CooldownKey;
        c.OnCooldownStarted(key);
        Assert.That(slots.Select((s, i) => (s, i)).Where(x => x.s.Remain > 0).Select(x => x.i), Is.EqualTo(new[] { 3 }));
        Assert.That((slots[3].Remain, slots[3].Total), Is.EqualTo((7f, 10f)));
        Run(60);
        Assert.That(slots[3].Remain, Is.EqualTo(6f).Within(0.05f));
        left = 0;
        c.OnCooldownEnded(key);
        Assert.That((slots[3].Remain, slots[3].ReadyMs >= 0), Is.EqualTo((0f, true)));

        m.SkillSets = new SkillSetList();
        var table = SkillSetTable.Load(System.Xml.Linq.XDocument.Parse("""<ms2><skillSet id="1" skillIDs="11000011" skillLevels="1" slotLock="1" /></ms2>"""), _ => true);
        m.SkillSets.Add(1, table);
        c.ApplySkillSet();
        string[] Icons() => slots.Select(s => s.Look.Icon ?? "").ToArray();
        string own = skill.GetSkillData(BarSkill).Icon;
        Assert.That((slots[4].Look.Icon, Icons().Count(i => i != "")), Is.EqualTo((own, 1)), "the set's one skill");
        Assert.That((c.Native.Controls.Previous.On, c.Native.Controls.Next.On), Is.EqualTo((false, false)));
        Run(60);
        var at = ((AsDisplayObject)c.SlotObject(4)).LocalToGlobal(24, 24);
        b.H.Player.MouseMove(at.X, at.Y);
        b.H.Player.MouseButton(true);
        b.H.Player.MouseMove(at.X + 40, at.Y);
        Assert.That(b.H.Player.Dragging, Is.False, "a locked slot stays");
        b.H.Player.MouseButton(false);

        m.SkillSets.Remove(1, table);
        c.ApplySkillSet();
        Assert.That(Icons().Select((s, i) => (s, i)).Where(x => x.s != "").Select(x => x.i), Is.EqualTo(new[] { 3, 5 }), "the page again");
        Assert.That((c.Native.Controls.Previous.On, c.Native.Controls.Next.On), Is.EqualTo((true, true)));
        Run(60);
        at = ((AsDisplayObject)c.SlotObject(5)).LocalToGlobal(24, 24);
        b.H.Player.MouseMove(at.X, at.Y);
        b.H.Player.MouseButton(true);
        b.H.Player.MouseMove(at.X + 40, at.Y);
        Assert.That(b.H.Player.Dragging, Is.True);
        b.H.Player.MouseButton(false);
        Assert.That(b.H.RT.Errors, Is.Empty);
    }

    /// <summary>Each reason to hide the bar hides the native one with its slots; it is back when the last one goes. The charges of a
    /// skill follow the world at the next refresh.</summary>
    [Test, GameData]
    public void TheNativeBarShowsAgainAfterTheLastHideReasonAndCountsCharges()
    {
        var b = Bar(native: true);
        var (c, m) = (b.C, b.H.Model);
        uint mask = c.VisibleSlotMask();
        Assert.That(mask, Is.Not.Zero);
        var at = ((AsDisplayObject)c.SlotObject(3)).LocalToGlobal(24, 24);
        bool Taken() { b.H.Player.MouseMove(at.X, at.Y); return b.H.Player.MouseTarget(at.X, at.Y) != null; }
        Assert.That(Taken(), Is.True);
        uint[] reasons = { 2, MainPlayerInfoController.RideHideReason, MainPlayerInfoController.ObserverHideReason, MainPlayerInfoController.Tab2HideReason };
        foreach (uint r in reasons) c.SetHideReason(r, false);
        for (int i = 0; i < reasons.Length; i++)
        {
            Assert.That((c.VisibleSlotMask(), Taken()), Is.EqualTo((0u, false)), $"{reasons.Length - i} reasons left");
            c.SetHideReason(reasons[i], true);
        }
        Assert.That((c.VisibleSlotMask(), Taken()), Is.EqualTo((mask, true)));

        var skill = m.Tables.Skills;
        uint charged = skill.Skills.Rows.Where(s => s.RechargeMaxCount > 1 && MainPlayerSkill(s)).Select(s => s.Id).First();
        var world = c.SlotWorld();
        int left = 2;
        world.RechargeRemain = s => s.Id == charged ? left : 0;
        c.SlotWorld = () => world;
        m.ServerKeys.Apply(new Maple2.PacketLib.Tools.ByteReader(ServerKeyTable.Write(0, false, Array.Empty<KeyBinding>(), 0,
            new IReadOnlyList<(int, QuickSlotEntry)>[] { new[] { (3, new QuickSlotEntry((int)charged, 0, 0)) } })));
        c.OnShortkeyPageNotify(-1, 0);
        var slot = c.Native.Slots.Row.Slots[3];
        foreach (int n in new[] { 2, 1, 0, 2 })
        {
            left = n;
            c.QueueSlotRefresh(MainPlayerInfoController.RefreshRecharge);
            c.FlushSlotRefresh();
            Assert.That(slot.Recharge, Is.EqualTo(n));
        }
        Assert.That(b.H.RT.Errors, Is.Empty);

        static bool MainPlayerSkill(SkillData s) => s.Id is > 10000000 and < 12000000;
    }
}
