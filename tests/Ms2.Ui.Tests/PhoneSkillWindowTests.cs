using Maple2.PacketLib.Tools;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using Ms2.Ui.Skills;
using Ms2.Ui.Touch;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The skill window laid out for fingers (<see cref="PhoneSkillWindow"/>) over its real controller and the real quick slot
/// bar: each tap sends what the same act with a mouse sends, once.</summary>
public partial class SkillBookTreeTests
{
    static readonly PhoneScreen Small = new(1280, 720, 267);

    static TouchLayout Controls(PhoneScreen s, bool compact, bool left = false, int size = 100)
    {
        var l = new TouchLayout();
        l.Resolve(s.Width, s.Height, (float)s.Dpi, size, left, s.Left, s.Top, s.Right, s.Bottom, compact: compact);
        return l;
    }

    sealed class Finger
    {
        public PhoneSkillWindow W;
        public SkillBookTreeController C;
        public MainPlayerInfoController Bar;
        public UiModel Model;
        public UiHost Host;
        public PhoneSkillHost Shell;
        public readonly List<IOutPacket> Book = new();
        public List<IOutPacket> Keys;
        public readonly List<string> Calls = new();
        public bool Closed;
        double now;
        readonly ServerKeyTable table;

        /// <summary>The server's key table: these skills are on the slots, and nothing else.</summary>
        public void Serve(params (int Slot, uint Skill)[] on)
        {
            table.Apply(new ByteReader(ServerKeyTable.Write(7, false, null, 0, new IReadOnlyList<(int, QuickSlotEntry)>[] { on.Select(o => (o.Slot, new QuickSlotEntry((int)o.Skill, 0, 0))).ToArray() })));
            Bar.OnKeyTable();
        }

        public Finger(PhoneScreen? on = null, bool compact = true, bool left = false, int size = 100, int level = 20)
        {
            var s = on ?? PhonePartsTests.Phone;
            Model = new UiModel(Tables()) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f), HasLocalPlayer = true };
            Model.Player.Level = (short)level;
            var t = Model.Tables.Skills;
            var jobs = new JobSystem(t);
            jobs.Read(1, 50, t.Jobs.GetJobData(50).Skills.Select(r => new BookSkill((int)r.SkillId, 1, false, r.IsLearn, false)));
            C = new SkillBookTreeController { JobChange01 = true, Jobs = jobs, Send = Sink(Book) };
            C.SkillTooltip = (_, id, lv) => new AsTooltip { ["skillDescription"] = $"text of {id} at {lv}", ["statDescription"] = new Dictionary<string, object> { ["level"] = "Level " + lv, ["statSP"] = "Spirit 15" } };
            (_, Bar, Keys, table) = QuickSlotBar(Model);
            Load(Window(s, Controls(s, compact, left, size)));
            C.OnSkillBookTree(NoTabs());
            C.Unloaded += () => Closed = true;
            W.Settle();
        }

        PhoneSkillWindow Window(PhoneScreen s, TouchLayout touch)
        {
            var w = new PhoneSkillWindow(new PhoneKit(new PhoneMetrics(s, PhoneSkillWindow.LayoutWidth), new PhonePartsTests.Letters()), touch)
            {
                Clock = () => now, SkillName = id => "skill " + id, SkillIcon = id => "icon/" + id,
                QuickId = i => Bar.ShownEntry(i) is var e && e.SkillId != 0 ? e.SkillId : -(long)e.ItemId,
                QuickIcon = i => "icon/slot" + i, QuickName = i => "slot " + i, QuickFree = i => !Bar.IsFixedOrBound(i),
                MoveQuick = (from, to) => Bar.SlotDroppedOn(Slot(to), Slot(from), Bar), ClearQuick = i => Bar.RemoveSlot(i),
            };
            w.PutQuick = (skill, to) => Bar.SlotDroppedOn(Slot(to), SkillBookTreeController.SlotName(W.Skills.Skill(W.Skills.IndexOf(skill)).Index), C);
            return w;
        }

        void Load(PhoneSkillWindow w)
        {
            W = w;
            var n = Shell = new PhoneSkillHost(C, W);
            opened?.Add(n.Player.RT);
            (n.Player.StageW, n.Player.StageH) = (1280, 720);
            Host = new UiHost(n.Player, C, Model);
            Assert.That(Host.Load(), Is.True, "load: " + string.Join("; ", n.Player.RT.Errors));
            var ext = n.Player.External;
            n.Player.External = (id, args) => { if (args.Length > 0 && args[0] is string s) Calls.Add(s); return ext(id, args); };
        }

        /// <summary>The screen changes: the same controller gets a window made for the new one (MovieDialog.ReplacedBy).</summary>
        public void Turn(PhoneScreen to, bool compact = true)
        {
            var (old, w) = (W, Window(to, Controls(to, compact)));
            Host.Unload();
            Shell.Release();
            w.Follow(old);
            Load(w);
            W.Settle();
        }

        static string Slot(int i) => MainPlayerInfoController.SlotBag + "." + i;

        public bool Has(PhoneArea area, string name) { W.Settle(); return area.Find(name) != null; }
        public PhonePart Part(PhoneArea area, string name)
        {
            W.Settle();
            var p = area.Find(name);
            Assert.That(p, Is.Not.Null, name + " is there");
            return p;
        }
        public void Tap(PhoneArea area, string name)
        {
            var p = Part(area, name);
            bool still = area.Parts.Contains(p);
            if (!still) area.List.Show(p);
            var b = still ? p.Box : p.Box.Moved(area.List.View.X, area.List.View.Y - area.List.Scroll.Offset);
            TapAt(b.X + b.W / 2.0, b.Y + b.H / 2.0);
        }
        public void TapAt(double x, double y)
        {
            W.MouseDown(x, y);
            W.MouseUp(x, y, false);
            now++;
            W.Settle();
        }
        public string Sent() { string s = string.Join(" ", Keys); Keys.Clear(); return s; }
        public string Called() { string s = string.Join(" ", Calls); Calls.Clear(); return s; }
        public uint Learnt => Skills().First(s => s.Learn && !s.Passive).Id;
        public IEnumerable<SkillSlotInfo> Skills() => Enumerable.Range(0, W.Skills.SkillCount).Select(i => W.Skills.Skill(i));
    }

    [Test, GameData]
    public void OnAPhoneAChangedScreenKeepsWhatIsNotSaved()
    {
        var f = new Finger();
        int asked = 0;
        f.C.RequestTree += () => asked++;
        var up = f.Skills().Last(s => s.CanNext);
        int points = f.W.Skills.Remain;
        f.Tap(f.W.Tree, "skill " + up.Id);
        f.Tap(f.W.Detail, "raise");
        string level = f.Skills().First(s => s.Id == up.Id).Level;
        f.Tap(f.W.Arc, "page 3");
        f.Book.Clear();
        f.Turn(Small);
        Assert.Multiple(() =>
        {
            Assert.That(level, Is.Not.EqualTo(up.Level), "the level was raised");
            Assert.That(f.Skills().First(s => s.Id == up.Id).Level, Is.EqualTo(level), "and is so in the new window");
            Assert.That((f.W.Skills.Remain, f.W.Skills.CanApply), Is.EqualTo((points - 1, true)));
            Assert.That((f.W.Chosen, f.W.Page, f.W.Skills.TabCount), Is.EqualTo((up.Id, 2, 1)));
            Assert.That((asked, f.Book.Count, f.Closed), Is.EqualTo((0, 0, false)), "nothing is asked of the server");
        });
        f.Called();
        f.Tap(f.W.Tree, "save");
        Assert.That((f.Called(), f.C.WaitServer), Is.EqualTo(("onApplySkill", true)));
        f.Turn(PhonePartsTests.Phone);
        Assert.That(f.C.WaitServer, Is.True, "the answer is still waited for");
        // eight places on a page instead of six
        f.Tap(f.W.Arc, "page 4");
        f.Turn(PhonePartsTests.Phone, false);
        Assert.That(f.W.Page, Is.EqualTo(2), "the page with slot 19");
        f.C.Close();
        Assert.That(f.Book.OfType<JobCloseRequest>().Count(), Is.EqualTo(1), "one close");
    }

    [Test, GameData, NonParallelizable]
    public void OnAPhoneAnOpenWindowThatNothingChangesCostsNothing()
    {
        var f = new Finger();
        void Frames(int n) { for (int i = 0; i < n; i++) { f.W.Watch(); f.W.Advance(0.016); f.W.Settle(); } }
        Frames(200);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Frames(200);
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
    }

    [Test, GameData]
    public void OnAPhoneTheNeededSkillsAreMarkedAsTheyAreNow()
    {
        var f = new Finger(level: 50);
        string[] Marked() => f.W.Tree.List.Parts.Where(p => p.Marked).Select(p => p.Name).ToArray();
        foreach (var s in f.Skills().Where(s => !s.Learn && !s.CanNext).ToArray())
        {
            f.Tap(f.W.Tree, "skill " + s.Id);
            if (Marked() is not { Length: 1 } need) continue;
            uint id = uint.Parse(need[0]["skill ".Length..]);
            // the levels come with the chosen skill still shown, as from a preset or the server
            for (int i = 0; i < 20 && f.C.Simulator.CanLevelUp(id); i++) f.C.OnCallback("onSkillPointUp", new object[] { id });
            f.W.Settle();
            if (f.C.Simulator.CanLevelUp(s.Id)) { Assert.That((f.W.Chosen, Marked().Length), Is.EqualTo((s.Id, 0)), "nothing is needed any more"); return; }
            f.C.Simulator.ResetRank(0);
            f.C.RefreshSlots(true);
        }
        Assert.Fail("no skill of the tree needs one other");
    }

    [Test, GameData]
    public void OnAPhoneAMoveEndsWhenItsSlotIsChangedByTheServer()
    {
        var f = new Finger();
        uint a = f.Learnt, b = f.Skills().Last(s => s.Learn && !s.Passive).Id;
        Assume.That(a, Is.Not.EqualTo(b));
        f.Serve((2, a));
        f.W.Watch();
        f.Tap(f.W.Arc, "place 3");
        f.Tap(f.W.Detail, "put");
        Assert.That(f.W.IsPlacing, Is.True);
        f.Serve((2, a), (4, b));
        f.W.Watch();
        Assert.That(f.W.IsPlacing, Is.True, "another slot's change does not matter");
        f.Serve((2, b), (4, a));
        f.Sent();
        f.W.Settle();
        f.Tap(f.W.Arc, "place 6");
        Assert.That(f.Sent(), Is.EqualTo(""), "a tap before the window saw it moves nothing");
        f.W.Watch();
        Assert.That(f.W.IsPlacing, Is.False);
    }

    [Test, GameData]
    public void OnAPhoneTheBuildStaysWhileTheServerIsAsked()
    {
        var f = new Finger();
        var learnt = f.Skills().Where(s => s.Learn).Select(s => ((int)s.Id, 1)).ToList();
        f.C.OnSkillBookTree(SkillBookTreePacket.Read(new ByteReader(SkillBookTreePacket.WriteTabs(3, 5, new[] { new SkillTreeTab(5, "one", learnt), new SkillTreeTab(6, "two", learnt) }))));
        f.Tap(f.W.Bar, "build");
        f.Tap(f.W.Popup, "build 2");
        Assert.That((f.W.Skills.SelectedTab, f.C.Tabs.Count), Is.EqualTo((1, 2)), "a build is chosen");
        f.Tap(f.W.Popup, "build 1");
        f.C.EscapeKey();
        f.Tap(f.W.Tree, "skill " + f.Skills().First(s => s.CanNext).Id);
        f.Tap(f.W.Detail, "raise");
        f.Tap(f.W.Tree, "save");
        Assert.That(f.C.WaitServer, Is.True);
        f.Tap(f.W.Bar, "build");
        f.Tap(f.W.Popup, "build 2");
        Assert.That(f.W.Skills.SelectedTab, Is.EqualTo(0), "the build whose levels are shown");
    }

    static string Put(uint skill, int slot) => new KeyTableSetQuickSlotRequest(0, (int)skill, 0, 0, slot).ToString();

    [Test, GameData]
    public void OnAPhoneATapChoosesASkillAndItsButtonsChangeItsLevel()
    {
        var f = new Finger();
        var up = f.Skills().First(s => s.CanNext);
        f.Tap(f.W.Tree, "skill " + up.Id);
        Assert.That((f.W.Chosen, f.Called(), f.Sent()), Is.EqualTo((up.Id, "", "")), "a tap in the tree only chooses");
        f.Tap(f.W.Detail, "raise");
        Assert.That(f.Called(), Is.EqualTo("onSkillPointUp"));
        f.Tap(f.W.Detail, "lower");
        Assert.That(f.Called(), Is.EqualTo("onSkillPointDown"));
        f.Tap(f.W.Detail, "raise");
        f.Called();
        f.Tap(f.W.Tree, "save");
        Assert.That(f.Called(), Is.EqualTo("onApplySkill"));
    }

    [Test, GameData]
    public void OnAPhoneASkillGoesToASlotWithOnePacket()
    {
        var f = new Finger();
        uint id = f.Learnt;
        f.Tap(f.W.Tree, "skill " + id);
        f.Tap(f.W.Detail, "put");
        Assert.That((f.W.IsPlacing, f.W.Arc.Parts.Count(p => p.Lit), f.Sent()), Is.EqualTo((true, 6, "")));
        Assert.That(new[] { f.W.Bar, f.W.Tree, f.W.Detail }.SelectMany(a => a.Parts).Where(p => p.Kind == PhoneKind.Button && p.Name != "close" && !p.Off), Is.Empty,
            "the buttons that do nothing meanwhile are grey");
        f.Tap(f.W.Arc, "page 2");
        Assert.That((f.W.IsPlacing, f.W.Page, f.W.Arc.Parts.Count(p => p.Lit)), Is.EqualTo((true, 1, 6)), "a page is turned meanwhile");
        f.Tap(f.W.Arc, "place 3");
        Assert.That(f.Sent(), Is.EqualTo(Put(id, 8)));
        Assert.That((f.W.IsPlacing, f.W.SlotOf(id)), Is.EqualTo((false, 8)));
        Assert.That((f.Part(f.W.Detail, "put").Off, f.Part(f.W.Bar, "build").Off), Is.EqualTo((false, false)), "and work again after it");

        // it moves, and leaves no second one behind
        f.Tap(f.W.Detail, "put");
        Assert.That(f.Part(f.W.Arc, "place 3").Lit, Is.False, "not to where it is");
        f.Tap(f.W.Arc, "place 1");
        Assert.That(f.Sent(), Is.EqualTo(Put(id, 6)));
        Assert.That((f.W.SlotOf(id), f.W.QuickId(8)), Is.EqualTo((6, 0L)));
    }

    [Test, GameData]
    public void OnAPhoneTheWaitForASlotEndsWithBackOrATapElsewhere()
    {
        var f = new Finger();
        f.Tap(f.W.Tree, "skill " + f.Learnt);
        f.Tap(f.W.Detail, "put");
        Assert.That(f.C.EscapeKey(), Is.True);
        Assert.That((f.W.IsPlacing, f.Closed), Is.EqualTo((false, false)), "the back key ends the wait, not the window");
        f.Tap(f.W.Detail, "put");
        f.Tap(f.W.Detail, "raise");
        Assert.That((f.W.IsPlacing, f.Called(), f.Sent()), Is.EqualTo((false, "", "")), "the tap that ends it does nothing else");
        f.Tap(f.W.Bar, "build");
        Assert.That(f.C.EscapeKey(), Is.True);
        Assert.That((f.W.Popup.Hidden, f.Closed), Is.EqualTo((true, false)), "then it shuts a popup");
        Assert.That(f.C.EscapeKey(), Is.True);
        for (int i = 0; i < 60 && !f.C.IsClosed; i++) { f.Shell.Advance(0.02); f.Host.Player.Tick(); }
        Assert.That(f.C.IsClosed, Is.True, "then the window");
    }

    [Test, GameData]
    public void OnAPhoneASlotIsEmptiedOnlyAfterItWasTapped()
    {
        var f = new Finger();
        uint id = f.Learnt;
        f.Tap(f.W.Tree, "skill " + id);
        f.Tap(f.W.Detail, "put");
        f.Tap(f.W.Arc, "place 2");
        f.Sent();
        Assert.That(f.Has(f.W.Detail, "take out"), Is.False);
        f.Tap(f.W.Arc, "place 2");
        Assert.That((f.W.ChosenSlot, f.W.Chosen, f.Sent()), Is.EqualTo((1, id, "")));
        f.Tap(f.W.Detail, "take out");
        Assert.That(f.Sent(), Is.EqualTo(new KeyTableRemoveQuickSlotRequest(0, (int)id, 0).ToString()));
        Assert.That((f.W.QuickId(1), f.W.ChosenSlot, f.Has(f.W.Detail, "take out")), Is.EqualTo((0L, -1, false)));
        f.Tap(f.W.Arc, "place 2");
        Assert.That((f.Sent(), f.W.Note.Hidden), Is.EqualTo(("", false)), "an empty slot says how it is filled");
    }

    [Test, GameData]
    public void OnAPhoneWhatHasNoSlotSaysWhy()
    {
        var f = new Finger();
        foreach (var s in f.Skills().Where(s => s.Passive || !s.Learn).ToList())
        {
            f.Tap(f.W.Tree, "skill " + s.Id);
            Assert.That(f.Part(f.W.Detail, "put").Off, s.Id.ToString());
            f.Tap(f.W.Detail, "put");
            Assert.That((f.W.IsPlacing, f.Sent()), Is.EqualTo((false, "")));
        }
        // a level that is only planned is none yet
        if (f.Skills().FirstOrDefault(s => !s.Learn && s.CanNext && !s.Passive) is { Id: > 0 } open)
        {
            f.Tap(f.W.Tree, "skill " + open.Id);
            f.Tap(f.W.Detail, "raise");
            Assert.That(f.Part(f.W.Detail, "put").Off, "before it is saved");
        }
    }

    /// <summary>The slots stand where the controls have them, on a phone of either size, for either hand and in either layout; a
    /// size that leaves them no room moves them together, and a finger still hits each.</summary>
    [Test, GameData]
    public void OnAPhoneTheSlotsStandAsInPlay([Values] bool compact, [Values] bool left, [Values(100, 150)] int size, [Values] bool small)
    {
        var s = small ? Small : PhonePartsTests.Phone;
        var f = new Finger(s, compact, left, size);
        var play = Controls(s, compact, left, size);
        var room = f.W.Arc.Box;
        if (size == 100)
        {
            Assert.That(f.W.AsInPlay, Is.True);
            Assert.That(Math.Max(Math.Abs(f.W.Shift.X), Math.Abs(f.W.Shift.Y)), Is.LessThanOrEqualTo(3 * s.Dpi / 25.4), "3 mm at most");
            if (compact) Assert.That(f.W.Discs.Count(d => d.Quick < 0), Is.EqualTo(2), "the attack and the jump are there too");
        }
        for (int page = 0; page < play.PageCount; page++)
        {
            f.Tap(f.W.Arc, "page " + (page + 1));
            var slots = f.W.Arc.Parts.Where(p => p.Round).ToList();
            Assert.That(slots.Count, Is.EqualTo(Enumerable.Range(0, play.PagePlaces).Count(i => play.SlotOf(i, page) >= 0)));
            foreach (var p in slots)
            {
                Assert.That(p.Box.W, Is.GreaterThanOrEqualTo(f.W.M.Tap), p.Name);
                Assert.That(room.Has(p.Box), $"{p.Name} {p.Box} in {room}");
                foreach (var o in f.W.Arc.Parts.Where(o => o != p && !o.Round && o.Kind != PhoneKind.Picture)) Assert.That(o.Box.Meets(p.Box), Is.False, $"{p.Name} on {o.Name}");
                foreach (var o in slots.Where(o => o != p))
                {
                    double dx = o.Box.X + o.Box.W / 2.0 - p.Box.X - p.Box.W / 2.0, dy = o.Box.Y + o.Box.H / 2.0 - p.Box.Y - p.Box.H / 2.0;
                    Assert.That(Math.Sqrt(dx * dx + dy * dy), Is.GreaterThanOrEqualTo((o.Box.W + p.Box.W) / 2.0), $"{p.Name} on {o.Name}");
                }
                if (!f.W.AsInPlay) continue;
                var b = (TouchButton)(int.Parse(p.Name[6..]) - 1);
                Assert.That(p.Box.X + p.Box.W / 2.0, Is.EqualTo(play.X(b) + f.W.Shift.X).Within(1), p.Name);
                Assert.That(p.Box.Y + p.Box.H / 2.0, Is.EqualTo(play.Y(b) + f.W.Shift.Y).Within(1), p.Name);
            }
        }
        Assert.That(left ? f.W.Arc.Box.X < f.W.Detail.Box.X && f.W.Detail.Box.X < f.W.Tree.Box.X : f.W.Tree.Box.X < f.W.Detail.Box.X && f.W.Detail.Box.X < f.W.Arc.Box.X);
    }
}
