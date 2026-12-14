using System.Diagnostics;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>UIGuildFlagTooltip (uiguildflagtooltip.cpp) on its movie (needs MS2_DATA): the show by the display image's
/// displayURL type, the hide and its OnEndHide, the place over the object, and the data the types read (every displayURL row of
/// the interact tables, the arena grades of pvpRankingDuelMode.xml).</summary>
[DataFixture]
public class GuildFlagTooltipTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static void Setup()
    {
        var d = DataSets.Dir();
        packs ??= TestData.Packs(d);
        src ??= TestData.Movies(packs);
        tables ??= GameTables.Shared(packs, "en");
    }

    static LiveInteractObject Flag(string name, int type)
    {
        var o = new LiveInteractObject
        {
            Name = name,
            Kind = InteractObjectMessage.KindDisplayImage,
            Position = new Vec3(100, 200, 300),
            Row = new InteractObjectRow { Id = 1, Type = InteractObjectMessage.KindDisplayImage, DisplayUrlType = type },
        };
        var d = o.Display;
        d.GuildName = "Guild"; d.GuildRank = 3; d.GuildTrophy = 1200; d.GuildScore = 4500;
        d.CharName = "Char"; d.CharRank = 7; d.CharTrophy = 800; d.CharBuildPoint = 950; d.CharScore = 2100;
        return o;
    }

    static (GuildFlagTooltipController C, Runtime Rt) Open(Dictionary<string, LiveInteractObject> props, MovieSource from = null)
    {
        Setup();
        var c = new GuildFlagTooltipController
        {
            FindProp = n => props.TryGetValue(n, out var o) ? o : null,
            SeasonRank = score => score / 1000,
            ArenaGrade = rating => rating / 300,
            Project = at => ((float)at.X, (float)at.Y),
        };
        var (rt, p) = (from ?? src).Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, new UiModel(tables));
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 3; i++) p.Tick();
        return (c, rt);
    }

    static bool Visible(GuildFlagTooltipController c) => Rt.ToBoolean(c.Host.Get(c.Host.Entity, "visible"));

    /// <summary>The load: hidden (the constructor's m_58 = 0), nothing shown, no runtime error.</summary>
    [Test, GameData]
    public void TheTooltipLoadsHidden()
    {
        var (c, rt) = Open(new());
        Assert.That(rt.Errors, Is.Empty);
        Assert.That(Visible(c), Is.False);
        Assert.That(c.Showing, Is.False);
    }

    /// <summary>ShowTooltip (@0x1412c4050) for each displayURL type: 1 and 2 show(caption, score, rank) with the guild's and the
    /// character's trophy, 3 showPvp with the guild score and its season grade, 4 showBuilder with the build points, 5 showPvp
    /// with the character's score and its arena grade; the entity shows, placed half its size left and up of the projected
    /// point 150 above the object, and the movie raises no error.</summary>
    [Test, GameData]
    public void EachDisplayTypeCallsItsShowWithCaptionScoreAndRank()
    {
        var want = new Dictionary<int, (string, object[])>
        {
            [1] = ("show", new object[] { "Guild", 1200, 3 }),
            [2] = ("show", new object[] { "Char", 800, 7 }),
            [3] = ("showPvp", new object[] { "Guild", 4500, 3, 4 }),
            [4] = ("showBuilder", new object[] { "Char", 950, 7 }),
            [5] = ("showPvp", new object[] { "Char", 2100, 7, 7 }),
        };
        foreach (var (type, (method, args)) in want)
        {
            var (c, rt) = Open(new() { ["flag"] = Flag("flag", type) });
            c.ShowTooltip("flag");
            c.Host.Player.Tick();
            Assert.That(c.Showing, Is.True, $"type {type}");
            Assert.That(c.LastShow.Method, Is.EqualTo(method), $"type {type}");
            Assert.That(c.LastShow.Args, Is.EqualTo(args), $"type {type}");
            Assert.That(Visible(c), Is.True, $"type {type}");
            float w = (float)Math.Ceiling(Rt.ToNumber(c.Host.Get(c.Host.Entity, "width")));
            float h = (float)Math.Ceiling(Rt.ToNumber(c.Host.Get(c.Host.Entity, "height")));
            c.Process();
            Assert.That(c.Place, Is.EqualTo((100 - w * 0.5f, 200 - h * 0.5f)), $"type {type} place");
            Assert.That(rt.Errors, Is.Empty, $"type {type}");
        }
    }

    /// <summary>No caption (a type that is none of 1..5, or no answer yet) and an object that is not a display image show
    /// nothing; the name is still kept (m_78 is set before the checks).</summary>
    [Test, GameData]
    public void NoCaptionOrNoDisplayImageShowsNothing()
    {
        var mesh = new LiveInteractObject { Name = "lever", Kind = InteractObjectMessage.KindMesh, Row = new InteractObjectRow { Id = 2, Type = 1 } };
        var blank = Flag("blank", 2);
        blank.Display.CharName = "";
        var (c, _) = Open(new() { ["none"] = Flag("none", 0), ["lever"] = mesh, ["blank"] = blank });
        foreach (var n in new[] { "none", "lever", "blank", "missing" })
        {
            Assert.That(c.WouldShow(n), Is.False, n + ": no movie load for it");
            c.ShowTooltip(n);
            Assert.That(c.Showing, Is.False, n);
            Assert.That(c.ObjectName, Is.EqualTo(n), n);
        }
        Assert.That(c.LastShow.Method, Is.Null);
        Assert.That(Visible(c), Is.False);
    }

    /// <summary>A show while one shows is ignored (m_70); HideTooltip runs the movie's hide, whose end calls OnEndHide, which
    /// clears the state so the next pick shows.</summary>
    [Test, GameData]
    public void AShowWaitsForTheHidesEnd()
    {
        var (c, rt) = Open(new() { ["a"] = Flag("a", 1), ["b"] = Flag("b", 2) });
        c.ShowTooltip("a");
        c.ShowTooltip("b");
        Assert.That(c.ObjectName, Is.EqualTo("a"), "the second show is ignored");
        c.HideTooltip();
        for (int i = 0; i < 120 && c.Showing; i++) c.Host.Player.Tick();
        Assert.That(c.Showing, Is.False, "the movie's hide ends in OnEndHide");
        Assert.That(c.ObjectName, Is.Empty);
        c.ShowTooltip("b");
        Assert.That(c.LastShow.Args, Is.EqualTo(new object[] { "Char", 800, 7 }));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>vfunc_15 (@0x1412c3f70): a shown tooltip whose object is gone or off the screen side is taken down (vfunc_3:
    /// hidden, state cleared, the movie unloaded); the next pick that would show loads it again.</summary>
    [Test, GameData]
    public void AFailedPlaceTakesTheTooltipDownAndUnloadsIt()
    {
        var props = new Dictionary<string, LiveInteractObject> { ["a"] = Flag("a", 4) };
        var (c, _) = Open(props);
        int unloads = 0;
        c.UnloadRequested += () => unloads++;
        c.ShowTooltip("a");
        c.Process();
        Assert.That(unloads, Is.EqualTo(0), "placed");
        props.Remove("a");
        Assert.That(c.WouldShow("a"), Is.False, "showing");
        c.Process();
        Assert.That((c.Showing, c.ObjectName, Visible(c), unloads), Is.EqualTo((false, "", false, 1)));
        props["a"] = Flag("a", 4);
        Assert.That(c.WouldShow("a"), Is.True, "the next pick loads the movie again");
        c.ShowTooltip("a");
        Assert.That((c.Showing, Visible(c)), Is.EqualTo((true, true)));
        c.Project = _ => null;
        c.Process();
        Assert.That((c.Showing, unloads), Is.EqualTo((false, 2)), "behind the camera");
    }

    /// <summary>Every interact object row with a displayURL on each data set: a display image (kind 5) with a type the tooltip
    /// knows (1..5) and an indirect url; type 5 reads the arena grades, which load all seven.</summary>
    [Test, GameData]
    public void EveryDisplayUrlRowHasAKnownTypeAndTheArenaGradesLoad()
    {
        Setup();
        var tbl = InteractObjectTable.Load(packs);
        var rows = tbl.Rows.Where(r => r.DisplayUrlType != 0 || r.DisplayIndirectUrl.Length > 0).ToList();
        var bad = rows.Where(r => r.Type != InteractObjectMessage.KindDisplayImage || r.DisplayUrlType is < 1 or > 5)
            .Select(r => $"{r.Id} kind {r.Type} type {r.DisplayUrlType}").ToList();
        var images = tbl.Rows.Count(r => r.Type == InteractObjectMessage.KindDisplayImage);
        var types = rows.GroupBy(r => r.DisplayUrlType).OrderBy(g => g.Key).Select(g => $"{g.Key}:{g.Count()}");
        TestContext.Out.WriteLine($"{DataSets.Name}: {images} display images, {rows.Count} with displayURL ({string.Join(" ", types)})");
        Assert.That(rows, Is.Not.Empty, "the display images have displayURL rows");
        Assert.That(bad, Is.Empty);
        var arena = new RankingArenaDataTable(packs);
        if (rows.Any(r => r.DisplayUrlType == 5)) Assert.That(arena.Loaded, Is.True, RankingArenaDataTable.File);
        if (!arena.Loaded) return;
        for (int g = 1; g < 8; g++)
        {
            var row = arena.GetGrade(g);
            Assert.That(row.Id, Is.EqualTo(g));
            Assert.That(arena.GetGradeOfRating(row.GradeRating).Id, Is.EqualTo(g), $"grade {g} at its own rating");
            if (g > 1) Assert.That(arena.GetGradeOfRating(row.GradeRating - 1).Id, Is.EqualTo(g - 1), $"just under grade {g}");
        }
        Assert.That(arena.GetGradeOfRating(int.MinValue).Id, Is.EqualTo(1));
        Assert.That(arena.GetGradeOfRating(int.MaxValue).Id, Is.EqualTo(7));
    }

    /// <summary>One action key manager and tooltip around a single display image: the poll every 100 ms (three frames at 30 fps)
    /// with the player at <c>near</c> or <c>far</c>, the manager's vfunc_3 when the interact action stops being current
    /// (Unk_ActionKeyManager::Update, actionkeyobject.cpp:575-588), the tooltip's frames in between (Process places it, the
    /// movie's hide runs to OnEndHide).</summary>
    sealed class WalkRig
    {
        public readonly GuildFlagTooltipController C;
        public readonly LiveInteractObjects Live;
        public int Hides, Shows;
        ActionKeyPoll keys;
        readonly Action<ActionKeyTarget, ActionKeyTarget> leaveOld;
        /// <summary>PortalAction::vfunc_4 (the polled portal's accept): true unless the test refuses it.</summary>
        public Func<bool> AcceptPortal = () => true;
        readonly Vec3 near = new(0, 0, 0), far;

        public WalkRig(GuildFlagTooltipController c, InteractObjectRow row, Dictionary<string, LiveInteractObject> props)
        {
            C = c;
            far = new Vec3(Math.Max(5000, 10 + row.InteractionDistance + 500), 0, 0);   // out of the row's own range
            var host = new LiveInteractObjectsTests.Host
            {
                FlagHidden = () => { Hides++; C.HideTooltip(); },
                FlagShown = n => { Shows++; C.ShowTooltip(n); },
            };
            Live = new LiveInteractObjects(host, LiveInteractObjectsTests.MakeTable(row));
            Live.Attach(new[] { LiveInteractObjectsTests.XblockEntity("flag", row.Id, new Vec3(10, 0, 0)) });
            Live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeAllState, State = 1 });
            var o = Live.ByName("flag");
            var d = o.Display;
            d.GuildName = "Guild"; d.GuildRank = 3; d.GuildTrophy = 1200; d.GuildScore = 4500;
            d.CharName = "Char"; d.CharRank = 7; d.CharTrophy = 800; d.CharBuildPoint = 950; d.CharScore = 2100;
            props["flag"] = o;
            // InteractAction::vfunc_3 through the manager's change of the current action
            leaveOld = (was, now) => { if (was == ActionKeyTarget.Interact && now != ActionKeyTarget.Interact) Live.LeaveAction(billBoard: false); };
        }

        /// <summary>One 100 ms poll and its three frames; <paramref name="inPortal"/>: the player stands in a portal when no
        /// interact object is in range (the manager offers it, and <see cref="AcceptPortal"/> may refuse it).</summary>
        public void Poll(bool atFlag, bool inPortal = false)
        {
            bool onInteract = Live.PollInteractAction(atFlag ? near : far);
            keys.Update(onInteract ? ActionKeyTarget.Interact : inPortal ? ActionKeyTarget.Portal : ActionKeyTarget.None, AcceptPortal, leaveOld);
            for (int i = 0; i < 3; i++) { C.Host.Player.Tick(); C.Process(); }
        }

        public void Polls(bool atFlag, int n) { for (int i = 0; i < n; i++) Poll(atFlag); }
    }

    /// <summary>GitHub issue #147: walking away from a display image hid its tooltip at every poll, which restarted the movie's hide
    /// before it ended, so the panel never took itself down. The first poll that loses the pick hides once, the hide runs to its
    /// OnEndHide (the state clears), the walk back shows it again, and a quick out and in ends shown, not stuck.</summary>
    [Test, GameData]
    public void WalkingAwayHidesOnceAndTheHideEnds()
    {
        var props = new Dictionary<string, LiveInteractObject>();
        var (c, rt) = Open(props);
        var rig = new WalkRig(c, new InteractObjectRow { Id = 1, Type = InteractObjectMessage.KindDisplayImage, InteractionDistance = 200, DisplayUrlType = 1 }, props);
        c.FindProp = n => props.GetValueOrDefault(n);

        rig.Polls(atFlag: true, 12);
        Assert.That((c.Showing, Visible(c), c.ObjectName), Is.EqualTo((true, true, "flag")), "at the flag");

        rig.Hides = 0;
        rig.Polls(atFlag: false, 30);   // 3 s away
        Assert.That(rig.Hides, Is.EqualTo(1), "one hide for the walk away");
        Assert.That((c.Showing, Visible(c), c.ObjectName), Is.EqualTo((false, false, "")), "the hide ran to OnEndHide");

        rig.Polls(atFlag: true, 12);   // the walk back
        Assert.That((c.Showing, Visible(c), c.ObjectName), Is.EqualTo((true, true, "flag")), "shown again");

        rig.Hides = 0;
        rig.Polls(atFlag: false, 1);   // out and in again at once
        rig.Polls(atFlag: true, 20);
        Assert.That(rig.Hides, Is.EqualTo(1));
        Assert.That((c.Showing, Visible(c), c.ObjectName), Is.EqualTo((true, true, "flag")), "fast out and in ends shown");

        rig.Hides = 0;
        rig.Polls(atFlag: false, 1);   // fast in and out: the hide of the first poll is the only one
        rig.Polls(atFlag: true, 1);
        rig.Polls(atFlag: false, 30);
        Assert.That(rig.Hides, Is.EqualTo(2), "one hide for each of the two walks away");
        Assert.That((c.Showing, Visible(c)), Is.EqualTo((false, false)));
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test, GameData]
    public void AVanishedBillBoardPickDoesNotRepeatTheFlagTooltipHide()
    {
        var props = new Dictionary<string, LiveInteractObject>();
        var (c, _) = Open(props);
        c.FindProp = n => props.GetValueOrDefault(n);
        int hides = 0;
        var host = new LiveInteractObjectsTests.Host
        {
            FlagHidden = () => { hides++; c.HideTooltip(); },
            FlagShown = n => c.ShowTooltip(n),
        };
        var tbl = LiveInteractObjectsTests.MakeTable(
            new InteractObjectRow { Id = 1, Type = InteractObjectMessage.KindDisplayImage, InteractionDistance = 200, DisplayUrlType = 2 },
            new InteractObjectRow { Id = 2, Type = InteractObjectMessage.KindBillBoard, InteractionDistance = 200 });
        var live = new LiveInteractObjects(host, tbl);
        live.Attach(new[]
        {
            LiveInteractObjectsTests.XblockEntity("flag", 1, new Vec3(10, 0, 0)),
            LiveInteractObjectsTests.XblockEntity("board", 2, new Vec3(1000, 0, 0)),
        });
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeAllState, State = 1 });
        var flagObj = live.ByName("flag");
        flagObj.Display.CharName = "Char"; flagObj.Display.CharRank = 1; flagObj.Display.CharTrophy = 111;
        props["flag"] = flagObj;
        props["board"] = live.ByName("board");

        // 1. Approach billboard -> boardPick = board (key 0x18)
        Assert.That(live.PollInteractAction(new Vec3(1000, 0, 0)), Is.False);
        Assert.That(live.PollBillBoard(new Vec3(1000, 0, 0)), Is.True);

        // 2. Billboard despawns (ModeRemove); next poll loses 0x18 and calls LeaveAction(billBoard: true)
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeRemove, Name = "board" });
        props.Remove("board");
        Assert.That(live.PollBillBoard(new Vec3(1000, 0, 0)), Is.False);
        live.LeaveAction(billBoard: true);

        // 3. Walk to personal trophy display image -> tooltip shows (key 0x12)
        for (int i = 0; i < 6; i++)
        {
            Assert.That(live.PollInteractAction(new Vec3(0, 0, 0)), Is.True);
            for (int f = 0; f < 3; f++) { c.Host.Player.Tick(); c.Process(); }
        }
        Assert.That((c.Showing, Visible(c)), Is.EqualTo((true, true)));

        // 4. Walk away from display image: PollInteractAction (0x12) -> false, then PollBillBoard (0x18) -> false, LeaveAction(false)
        hides = 0;
        bool wasInteract = true;
        for (int i = 0; i < 30; i++)
        {
            bool onInteract = live.PollInteractAction(new Vec3(5000, 0, 0));
            if (!onInteract) live.PollBillBoard(new Vec3(5000, 0, 0));
            if (wasInteract && !onInteract) live.LeaveAction(billBoard: false);
            wasInteract = onInteract;
            for (int f = 0; f < 3; f++) { c.Host.Player.Tick(); c.Process(); }
        }
        Assert.That(hides, Is.EqualTo(1), "stale removed billboard must not re-fire HideFlagTooltip");
        Assert.That((c.Showing, Visible(c)), Is.EqualTo((false, false)), "hide must complete to OnEndHide");
    }

    /// <summary>Unk_ActionKeyManager::Update (actionkeyobject.cpp:572-586) runs the old action's vfunc_3 before the polled action's
    /// vfunc_4, so a portal that refuses (PortalAction::vfunc_4 returns 0, the current action stays) still ends the interact pick of
    /// the display image the player walked off: one hide, not one at every poll while the player stands in the refused portal.</summary>
    [Test, GameData]
    public void StepOffToARefusedPortalHidesOnce()
    {
        var props = new Dictionary<string, LiveInteractObject>();
        var (c, rt) = Open(props);
        var rig = new WalkRig(c, new InteractObjectRow { Id = 1, Type = InteractObjectMessage.KindDisplayImage, InteractionDistance = 200, DisplayUrlType = 2 }, props);
        c.FindProp = n => props.GetValueOrDefault(n);
        rig.AcceptPortal = () => false;

        rig.Polls(atFlag: true, 12);
        Assert.That((c.Showing, Visible(c)), Is.EqualTo((true, true)));
        rig.Hides = 0;
        for (int i = 0; i < 30; i++) rig.Poll(atFlag: false, inPortal: true);
        Assert.That(rig.Hides, Is.EqualTo(1), "one hide while the refused portal is polled");
        Assert.That((c.Showing, Visible(c)), Is.EqualTo((false, false)), "the hide ran to OnEndHide");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>The same walk for every display image row of the data set (the personal trophy ranking, the guild trophy and arena
    /// banners and the others, displayURL types 1..5): shown at the flag, one hide on the walk away that ends hidden, shown again on
    /// the walk back.</summary>
    [Test, GameData]
    public void EveryDisplayImageRowShowsAndHidesOnce()
    {
        Setup();
        var rows = InteractObjectTable.Load(packs).Rows
            .Where(r => r.Type == InteractObjectMessage.KindDisplayImage && r.DisplayUrlType is >= 1 and <= 5).ToList();
        Assert.That(rows, Is.Not.Empty);
        var props = new Dictionary<string, LiveInteractObject>();
        var (c, rt) = Open(props);
        c.FindProp = n => props.GetValueOrDefault(n);
        var bad = new List<string>();
        foreach (var row in rows)
        {
            var rig = new WalkRig(c, row, props);   // the table's own row, with its interaction distance
            rig.Polls(atFlag: true, 8);
            bool shown = c.Showing && c.ObjectName == "flag";
            rig.Hides = 0;
            rig.Polls(atFlag: false, 25);
            bool hid = rig.Hides == 1 && !c.Showing && !Visible(c);
            rig.Polls(atFlag: true, 8);
            bool again = c.Showing && Visible(c);
            rig.Polls(atFlag: false, 25);
            if (!(shown && hid && again && !c.Showing)) bad.Add($"{row.Id} type {row.DisplayUrlType}: shown {shown} hid {hid} again {again}");
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {rows.Count} display image rows ({string.Join(" ", rows.GroupBy(r => r.DisplayUrlType).OrderBy(g => g.Key).Select(g => $"{g.Key}:{g.Count()}"))}), {bad.Count} failing");
        Assert.That(bad, Is.Empty);
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>GetGradeOfRating (@0x140769000) on a table: the first grade above the rating less one, grade 1 at the bottom,
    /// grade 7 at the top; a table without every grade is not loaded.</summary>
    [Test]
    public void ArenaGradeOfRating()
    {
        string Xml(int n) => "<ms2>" + string.Concat(Enumerable.Range(1, n).Select(g => $"<gradeInfo grade=\"{g}\" gradeRating=\"{(g - 1) * 100}\"/>")) + "</ms2>";
        var t = new RankingArenaDataTable(System.Xml.Linq.XDocument.Parse(Xml(7)));
        Assert.That(t.Loaded, Is.True);
        Assert.That(new[] { -5, 0, 99, 100, 350, 600, 9999 }.Select(r => t.GetGradeOfRating(r).Id), Is.EqualTo(new[] { 1, 1, 1, 2, 4, 7, 7 }));
        Assert.That(t.GetGrade(9).Id, Is.EqualTo(1));
        Assert.That(new RankingArenaDataTable(System.Xml.Linq.XDocument.Parse(Xml(6))).Loaded, Is.False);
    }

    /// <summary>FUN_141400800: the indirect url's XML answer read by type.</summary>
    [Test]
    public void TheIndirectAnswerFillsTheFieldsOfItsType()
    {
        var d = new InteractDisplayImage();
        d.ApplyXml(3, "<guild name=\"G\" rank=\"2\" trophy=\"30\" score=\"40\"/>");
        Assert.That((d.DisplayName(3), d.Rank(3), d.DisplayScore(1), d.DisplayScore(3)), Is.EqualTo(("G", 2, 30, 40)));
        d.ApplyXml(4, "<x name=\"C\" build_point=\"9\" rank=\"5\"/>");
        Assert.That((d.DisplayName(4), d.DisplayScore(4), d.Rank(4)), Is.EqualTo(("C", 9, 5)));
        d.ApplyXml(5, "not xml <");
        Assert.That(d.DisplayName(5), Is.EqualTo("C"), "unparsed text changes nothing");
        Assert.That(d.DisplayName(6), Is.Empty);
    }

    /// <summary>The open cost on each data set: cold (a new movie source), first in the session, repeat.</summary>
    [Test, GameData]
    public void OpenCostThreeCases()
    {
        Setup();
        var sw = Stopwatch.StartNew();
        long a0 = GC.GetAllocatedBytesForCurrentThread();
        var k = packs;
        Open(new(), new MovieSource(n => k.FindByFileName("Resource/Gfx", n + ".gfx") is { } e ? k.Read("Resource/Gfx", e) : null));
        var cold = (sw.Elapsed.TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - a0);
        sw.Restart(); a0 = GC.GetAllocatedBytesForCurrentThread();
        Open(new());
        var first = (sw.Elapsed.TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - a0);
        sw.Restart(); a0 = GC.GetAllocatedBytesForCurrentThread();
        Open(new());
        var repeat = (sw.Elapsed.TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - a0);
        TestContext.Out.WriteLine($"{DataSets.Name} open: cold {cold.Item1:F1} ms {cold.Item2 / 1024} KB, first in session {first.Item1:F1} ms "
            + $"{first.Item2 / 1024} KB, repeat {repeat.Item1:F1} ms {repeat.Item2 / 1024} KB");
        // work, not wall clock: a repeat open reuses the parsed movie, so it allocates a small part of the cold open in this run
        // (a new movie source always reads and parses the file, so its bytes are the steady baseline; the first open in the session
        // is as cheap as a repeat when an earlier test warmed the shared source) and stays under a cap of about three times its measured size (the cold open is 180-195 MB)
        Assert.That(repeat.Item2, Is.LessThan(cold.Item2 / 5), "a repeat open does not redo what the cold open did");
        Assert.That(repeat.Item2, Is.LessThan(8 * 1024 * 1024), "a repeat open measured 2.8 MB");
    }
}
