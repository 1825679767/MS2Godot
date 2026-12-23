using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// An emoticon over an actor beside, above or below the view (EmoticonController.Place, AsDisplayObject.OffStage): it plays
/// on without a mark for the view, and everything that can bring it back shows it at the frame one on the stage is at.
/// </summary>
[DataFixture]
public class EmoticonOffStageTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();

    const string Shop = "emoticon_movie_npc_equip";
    const string Other = "emoticon_movie_npc_doctor";
    static readonly (float, float, float) On = (500f, 400f, 0f), Off = (3000f, 400f, 0f);

    sealed class Rig
    {
        public readonly EmoticonController C = new() { TickMs = () => 10_000 };
        public UiHost H;
        public Player P => H.Player;
        public (float, float, float)? A = On, B = On;
        public EmoticonController.Entity Ea, Eb;

        public Rig()
        {
            packs ??= TestData.Packs(DataSets.Dir());
            var (rt, p) = TestData.Movies(packs).Open(C.Movie, r => r.Budget = 20_000_000, C.Libraries);
            p.StageW = 1920; p.StageH = 1080;
            H = new UiHost(p, C, new UiModel(GameTables.Shared(packs, "en")));
            Assert.That(H.Load(), Is.True, string.Join("; ", rt.Errors));
            Ticks(5);
        }
        public EmoticonController.Entity Npc(int id, string icon = "") => C.SpawnNpc(new EmoticonController.Actor
            { ObjectId = id, IsNpc = true, ActorAdded = true, NpcKind = 0xb, NpcId = 11000004, Friendly = 2, Distance = 100, Icon = icon },
            () => NpcQuestMarks.Mark.None);
        /// <summary>Two of the same emoticon, opened in the same frame.</summary>
        public Rig Two() { Ea = Npc(1); Eb = Npc(2); Frame(3); return this; }
        public void Process() => C.Process(a => a.ObjectId == 1 ? A : B);
        public void Frame(int n = 1) { for (int i = 0; i < n; i++) { Process(); P.Tick(); } }
        public void Ticks(int n) { for (int i = 0; i < n; i++) P.Tick(); }
        public AsMovieClip Movie(EmoticonController.Entity e)
        {
            var dyn = H.Get(H.Get(e.Clip, "m_icon"), "dynamicContainer");
            return Rt.ToNumber(H.Get(dyn, "numChildren")) > 0 ? (AsMovieClip)H.Invoke(dyn, "getChildAt", 0) : null;
        }
        public static AsDisplayObject Clip(EmoticonController.Entity e) => (AsDisplayObject)e.Clip;
        /// <summary>What the view would read of the movie: every descendant's frame, place and colour.</summary>
        public string Picture(EmoticonController.Entity e) { Assert.That(Movie(e), Is.Not.Null); return State(Movie(e)); }
        static string State(AsDisplayObject o)
        {
            string s = $"{(o is AsMovieClip mc ? mc.currentFrame : 0)}:{o.Matrix.A:0.####},{o.Matrix.B:0.####},{o.Matrix.Tx:0.##},{o.Matrix.Ty:0.##},{o.Color.Am:0.###}";
            return o is AsContainer c ? s + "[" + string.Join(" ", c.Children.Select(State)) + "]" : s;
        }
        public void Awake(string how)
        {
            Assert.That(Clip(Ea).OffStage, Is.False, how);
            Assert.That(Clip(Ea).visible, Is.True, how);
            Assert.That(Picture(Ea), Is.EqualTo(Picture(Eb)), how + ": at the frame the one on the stage is at");
            long marks = H.RT.DisplayMarks;
            B = null; Process();              // the twin hidden: what marks now is the woken one
            P.Tick(); marks = H.RT.DisplayMarks; Ticks(10);
            Assert.That(H.RT.DisplayMarks, Is.GreaterThan(marks), how + ": it moves again");
            Assert.That(H.RT.Errors, Is.Empty);
        }
        public void Asleep(string how)
        {
            Assert.That(Clip(Ea).OffStage, Is.True, how);
            Assert.That(Clip(Ea).visible, Is.True, how + ": scripts find it as it was");
        }
    }

    [Test]
    [GameData]
    public void OffTheStageItMarksNothingAndMakesNothing()
    {
        var r = new Rig();
        r.Ea = r.Npc(1); r.Frame(3);
        Assert.That(r.Ea.Opened, Is.EqualTo(Shop));
        long marks = r.H.RT.DisplayMarks;
        r.Ticks(20);
        Assert.That(r.H.RT.DisplayMarks, Is.GreaterThan(marks), "on the stage it moves");
        r.A = Off;
        r.Frame(400);
        r.Asleep("beside the view");
        int frame = r.Movie(r.Ea).currentFrame;
        marks = r.H.RT.DisplayMarks;
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) r.P.Tick();
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        Assert.That(r.H.RT.DisplayMarks - marks, Is.Zero, "marks of 100 frames off the stage");
        Assert.That(bytes, Is.Zero, "bytes of 100 frames off the stage");
        Assert.That(r.Movie(r.Ea).currentFrame, Is.Not.EqualTo(frame), "it plays on");
        // the placing of an actor that stands still costs no mark either
        r.Frame(3);
        Assert.That(r.H.RT.DisplayMarks - marks, Is.Zero, "marks of the placing");
    }

    [Test]
    [GameData]
    public void TheActorComingIntoTheViewShowsIt()
    {
        foreach (var off in new[] { Off, (-3000f, 400f, 0f), (500f, -3000f, 0f), (500f, 4000f, 0f) })
        {
            var r = new Rig().Two();
            r.A = off; r.Frame(37); r.Asleep(off.ToString());
            r.A = On; r.Process();
            r.Awake("back from " + off);
        }
    }

    /// <summary>Each side of the view has its own reach: an emoticon stands over its point, so one above the view is out of
    /// it at once while one below still shows.</summary>
    [Test]
    [GameData]
    public void CloseBesideAboveAndBelowTheViewItSleepsAndWhereItCanShowItPlays()
    {
        const float over = 30;      // an npc's emoticon stands that much over its anchor
        foreach (var (name, asleep, awake) in new[] {
            ("left", (-200f, 400f), (-140f, 400f)), ("right", (2120f, 400f), (2045f, 400f)),
            ("above", (500f, -120f + over), (500f, -75f + over)), ("below", (500f, 1350f + over), (500f, 1295f + over)) })
        {
            var r = new Rig().Two();
            r.A = (asleep.Item1, asleep.Item2, 0f); r.Frame(37); r.Asleep(name);
            var b = Rig.Clip(r.Ea).GetBounds(null);
            Assert.That(b.X + b.W < 0 || b.X > 1920 || b.Y + b.H < 0 || b.Y > 1080, Is.True, name + ": nothing of it is on the stage");
            r.A = (awake.Item1, awake.Item2, 0f); r.Process();
            r.Awake("as near as the largest movie shows, " + name);
        }
    }

    /// <summary>The stage of a wide, a tall-pixel and a small window at the least, plain and largest UI scale (UiScale.MovieStage):
    /// at every edge an emoticon that could show plays, and one that sleeps has nothing on the stage. One first seen from
    /// outside the view sleeps from its first frame and is right when it comes in.</summary>
    [Test]
    [GameData]
    public void AtEveryStageSizeTheEdgesAreWhereTheStageEnds([Values("1920x1080", "2560x1080", "3440x1440", "3120x1440")] string window,
        [Values(0.5f, 1f, 1.5f)] float option)
    {
        var wh = window.Split('x').Select(float.Parse).ToArray();
        float u = Ms2.Formats.Options.GameOption.Interface.ScaledViewportFactor(wh[0], wh[1], option, 100);
        float w = MathF.Floor((wh[0] + 2) * u), h = MathF.Floor((wh[1] + 2) * u);
        const float over = 30, near = 1;
        foreach (var (name, x, y, dx, dy) in new[] {
            ("left", -(float)EmoticonController.ReachSide, h / 2, -1, 0), ("right", w + (float)EmoticonController.ReachSide, h / 2, 1, 0),
            ("above", w / 2, over - (float)EmoticonController.ReachDown, 0, -1), ("below", w / 2, h + over + (float)EmoticonController.ReachUp, 0, 1) })
        {
            string at = $"{name} of {window} at {option}, stage {w}x{h}";
            var r = new Rig();
            r.P.StageW = w; r.P.StageH = h;
            r.A = (x + dx * near, y + dy * near, 0f);       // from its first frame
            r.B = (w / 2, h / 2, 0f);
            r.Two(); r.Frame(37); r.Asleep(at);
            var b = Rig.Clip(r.Ea).GetBounds(null);
            Assert.That(b.IsEmpty || b.X + b.W < 0 || b.X > w || b.Y + b.H < 0 || b.Y > h, Is.True, at + ": nothing of it is on the stage");
            r.A = (x - dx * near, y - dy * near, 0f); r.Process();
            r.Awake(at);
        }
    }

    [Test]
    [GameData]
    public void AResizeOrAnotherScaleThatBringsThePointOnTheStageShowsIt()
    {
        var r = new Rig().Two();
        r.A = (2500f, 400f, 0f); r.Frame(37); r.Asleep("beside a 1920 stage");
        r.P.StageW = 3840; r.P.StageH = 2160;     // the same point on a larger stage: a wider window or a smaller UI
        r.Process();
        r.Awake("a larger stage");

        r = new Rig().Two();
        r.A = (2500f, 400f, 0f); r.Frame(37); r.Asleep("beside a 1920 stage");
        r.A = (1250f, 200f, 0f);                  // the same place under twice the UI scale
        r.Process();
        r.Awake("another UI scale");
    }

    [Test]
    [GameData]
    public void AnEventWhileOffTheStageIsThereWhenItComesBack()
    {
        var r = new Rig().Two();
        r.A = Off; r.Frame(20); r.Asleep("off");
        foreach (var e in new[] { r.Ea, r.Eb }) { e.Icon = Other; e.Reopen = true; }
        r.Frame(25);
        Assert.That((r.Ea.Opened, r.Eb.Opened), Is.EqualTo((Other, Other)));
        r.Asleep("a new movie opened off the stage");
        r.A = On; r.Process();
        r.Awake("the new movie");
    }

    [Test]
    [GameData]
    public void TheHiddenUiOrLayerAndBackOpensItAgainOnTheStageOrOff()
    {
        // the hide-UI key, a talk and an actor behind the camera give no point: hidden, and opened again from its first frame after
        var r = new Rig().Two();
        r.A = Off; r.Frame(20);
        r.A = r.B = null; r.Frame(5);
        Assert.That(Rig.Clip(r.Ea).visible, Is.False);
        r.A = r.B = On; r.Frame(12);
        r.Awake("shown on the stage after it was hidden off it");

        r = new Rig().Two();
        r.A = r.B = null; r.Frame(5);
        r.A = Off; r.B = On; r.Frame(12);
        r.Asleep("shown off the stage after it was hidden on it");
        r.A = On; r.Process();
        r.Awake("and then on it");
    }

    [Test]
    [GameData]
    public void AReleasedClipIsReusedOnTheStage()
    {
        var r = new Rig().Two();
        r.A = Off; r.Frame(20); r.Asleep("off");
        var clip = r.Ea.Clip;
        r.C.Release(1); r.C.Release(2);
        r.A = r.B = On;
        r.Ea = r.Npc(1); r.Eb = r.Npc(2);
        Assert.That(r.Ea.Clip, Is.SameAs(clip), "the pooled clip");
        r.Frame(12);
        r.Awake("the pooled clip over another actor");
    }

    [Test]
    [GameData]
    public void TheMouseFindsNothingOfItOffTheStage()
    {
        var r = new Rig();
        r.Ea = r.Npc(1); r.Frame(3);
        var clip = Rig.Clip(r.Ea);
        var b = clip.GetBounds(null);
        long marks = r.H.RT.DisplayMarks;
        clip.OffStage = true;
        r.Ticks(30); marks = r.H.RT.DisplayMarks;
        r.P.TopMost(b.X + b.W / 2, b.Y + b.H / 2, true); r.P.MouseTarget(b.X + b.W / 2, b.Y + b.H / 2);
        r.Ticks(30);
        Assert.That(r.H.RT.DisplayMarks, Is.EqualTo(marks), "a mouse test does not wake the moves");
    }

    /// <summary>Every movie an emoticon can open, in every frame: how far from its point it draws.</summary>
    [Test]
    [GameData]
    public void NoMovieDrawsPastTheReach()
    {
        var r = new Rig();
        r.Ea = r.Npc(1); r.Frame(2);
        var names = new List<string>();
        foreach (var lib in r.C.Libraries.Prepend(r.C.Movie))
        {
            var m = Ms2.Swf.SwfMovie.Parse(packs.Read("Resource/Gfx", packs.FindByFileName("Resource/Gfx", lib + ".gfx")));
            names.AddRange(m.SymbolClasses.Values.Where(n => n.StartsWith("emoticon_movie_", StringComparison.Ordinal)));
        }
        names.AddRange(Enumerable.Range(0, 3).Select(MicroGameRpsState.MovieOf));
        // an npc's own icon name (an npc file's, or the name tag's in the server's text) is one of those classes or shows nothing
        names.AddRange(NpcTable.For(packs).Rows.Select(n => n.Icon).Where(n => !string.IsNullOrEmpty(n)));
        names = names.Distinct().ToList();
        double side = 0, up = 0, down = 0; int drawn = 0;
        foreach (var name in names)
        {
            r.H.Invoke(r.Ea.Clip, "open", name); r.H.Invoke(r.Ea.Clip, "validateNow");
            bool any = false;
            for (int i = 0; i < 200; i++)
            {
                r.P.Tick();
                var b = Rig.Clip(r.Ea).LocalBounds();
                if (b.IsEmpty) continue;
                any = true;
                side = Math.Max(side, Math.Max(-b.X, b.X + b.W)); up = Math.Max(up, -b.Y); down = Math.Max(down, b.Y + b.H);
            }
            if (any) drawn++; else TestContext.Out.WriteLine("draws nothing: " + name);
        }
        TestContext.Out.WriteLine($"{names.Count} movies, {drawn} draw; farthest to a side {side:0.#}, up {up:0.#}, down {down:0.#}");
        Assert.That(drawn, Is.GreaterThan(names.Count / 2));
        // with room for a line of edge smoothing or a glow
        Assert.That(side, Is.LessThan(EmoticonController.ReachSide - 20));
        Assert.That(up, Is.LessThan(EmoticonController.ReachUp - 20));
        Assert.That(down, Is.LessThan(EmoticonController.ReachDown - 20));
    }
}
