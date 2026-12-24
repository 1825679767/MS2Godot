using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Model;
using Ms2.Formats.Options;
using Ms2.Formats.World;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The minimap drawn by the engine beside the movie's: the same controller takes the same mouse, keys and changes, and after
/// each of them both have the same places, the same marks, the same saved state and have asked for the same things.
/// </summary>
public partial class HudTests
{
    /// <summary>One minimap, the movie's or ours.</summary>
    sealed class MapRig
    {
        public readonly MinimapController C;
        public UiHost H;
        public readonly List<string> Asked = new();
        public ulong Now = 1000;
        public Vec3 At;
        /// <summary>The map picture's size; null while it is on its way.</summary>
        public (int W, int H)? Picture;
        public bool Native => C.Native != null;
        public AsDisplayObject E => (AsDisplayObject)H.Entity;

        public MapRig(bool native, Action<MinimapController, UiModel> setUp = null, double stageW = 1920, double stageH = 1080, (int W, int H)? picture = null)
        {
            Picture = picture ?? (960, 600);
            var m = Model();
            (m.Field.Name, m.Field.Channel, m.Field.Channels, m.Field.MapLevel) = ("Tria", 2, new[] { 1, 2, 3 }, 10);
            C = new MinimapController { ImageName = "map/minimap/02000001.dds", LocalPlayer = () => (At, 90, false), Viewport = NpcView, PingAllowed = true, CharacterId = 5 };
            C.Marks.Add(new() { Entity = new MinimapIcons.Entity("portal", "", "portal", "Field 1", true, false), Position = () => new Vec3(200, 100, 0), HasPortal = true, PortalId = 1, ShowGuide = true });
            C.Marks.Add(new() { Entity = new MinimapIcons.Entity("portal", "", "portal", "Field Far", true, false), Position = () => new Vec3(-900, 800, 0), HasPortal = true, PortalId = 2, ShowGuide = true });
            C.AddOtherPlayer(new() { ObjectId = 9, CharacterId = 99, Name = "Other", Position = () => new Vec3(50, 50, 0) });
            setUp?.Invoke(C, m);
            Load(native, m, stageW, stageH);
        }

        public void Load(bool native, UiModel m, double stageW = 1920, double stageH = 1080)
        {
            Player p;
            if (native) p = new NativePartHost(C, stageW, stageH).Player;
            else
            {
                (_, p) = src.Open(C.Movie, r => { r.Budget = 20_000_000; r.FixedWallClock = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc); });
                (p.StageW, p.StageH) = (stageW, stageH);
            }
            p.ImageSize = _ => Picture;
            H = new UiHost(p, C, m);
            Assert.That(H.Load(), Is.True);
            var next = p.External;
            p.External = (n, a) => { Asked.Add(a is { Length: > 0 } ? n + " " + a[0] : n); return next?.Invoke(n, a); };
            Away();
            Run(40);
            Asked.Clear();
        }

        public void Switch()
        {
            bool native = !Native;
            var m = H.Model;
            H.Unload();
            C.PartHost?.Release();
            Load(native, m);
        }

        public void Run(int frames) { for (int i = 0; i < frames; i++) { Now += 16; C.Process(Now); H.Player.Tick(); } }
        public void Away() => H.Player.MouseMove(10, 1000);
        public void Move(double x, double y) => H.Player.MouseMove(E.x + x, E.y + y);
        public void Click(double x, double y) { Move(x, y); Run(1); H.Player.MouseButton(true); Run(1); H.Player.MouseButton(false); }
        public void ClickFromRight(double r, double y) => Click(Wide - r, y);
        public void Drag(double x, double y, double dx, double dy)
        {
            var (gx, gy) = (E.x + x, E.y + y);
            H.Player.MouseMove(gx, gy); Run(3);
            H.Player.MouseButton(true); Run(2);
            H.Player.MouseMove(gx, gy + .01); Run(1);     // the movie counts from the first move after the press
            for (int i = 1; i <= 5; i++) { H.Player.MouseMove(gx + dx * i / 5, gy + dy * i / 5); Run(1); }
            H.Player.MouseButton(false);
        }

        AsDisplayObject Clip(string path)
        {
            object o = E;
            foreach (var p in path.Split('/')) o = (o as AsContainer)?.Children.FirstOrDefault(c => c.name == p) ?? H.Get(o, p);
            return o as AsDisplayObject;
        }

        RectD Of(string path)
        {
            for (var d = Clip(path); d != null && d != E; d = d.Parent) if (!d.visible) return default;
            return Clip(path).GetBounds(E);
        }

        public double Wide => C.Native?.Width ?? Clip("m_minpanel").GetBounds(E).W;

        /// <summary>The parts and where they are, those of the sliders aside (they come and go by their own clock).</summary>
        public IEnumerable<(string What, RectD Place)> Parts()
        {
            var n = C.Native;
            yield return ("window", new RectD(E.x, E.y, 0, 0));
            foreach (var (part, path) in new[] { (NativeMinimap.FieldName, "m_fieldname"), (NativeMinimap.Search, "m_search"), (NativeMinimap.MinMax, "m_minmax"), (NativeMinimap.World, "m_world"),
                         (NativeMinimap.Channel, "m_channel"), (NativeMinimap.MorePlayers, "m_players/m_moreplayers") })
                yield return (path, n != null ? n.PlaceOf((object)part) : Of(path));
            yield return ("panel", n == null ? Of("m_maxpanel/m_panel") : n.Minimized ? default : n.PlaceOf((object)NativeMinimap.Panel));
            var f = n == null ? Clip("m_maxpanel/m_field") : null;
            // out of sight the map stands anywhere
            yield return ("map", C.Minimize ? default : n != null ? new RectD(n.FieldX, n.FieldY, n.Scale * 100, 0) : new RectD(f.x, f.y, f.scaleX * 100, 0));
        }

        /// <summary>Where each mark is on the stage. For one beside the map ours is 0; the movie's is 0 by a measure of its own, one axis at a time.</summary>
        public IEnumerable<(string What, double X, double Y)> MarkPlaces()
        {
            var clips = C.Marks.Select((m, i) => ("mark " + i, m.Clip)).Concat(C.Others.Select(o => ("player " + o.ObjectId, o.Clip)));
            foreach (var (what, clip) in clips) yield return (what, Num(H.Invoke("getGlobalX", clip)), Num(H.Invoke("getGlobalY", clip)));
        }

        public string Saved()
        {
            var save = (AsObject)H.Invoke("getSaveData");
            return string.Join(" ", new[] { "width", "height", "scale", "bgAlpha", "mapAlpha", "fullmap", "minimize" }.Select(k => $"{k} {(H.Get(save, k) is double d ? Math.Round(d, 1) : H.Get(save, k))}"));
        }

        public string Channel => C.Native?.ChannelText ?? ((AsTextField)Clip("m_channel/textField")).Text;
        public bool HasMouse => Rt.ToBoolean(H.Invoke("mouseContains"));

        /// <summary>What was asked of the game, each thing once: the movie says some twice.</summary>
        public string TakeAsked()
        {
            var names = Asked.Select(a => a.Split(' ')[0]).Where(a => new[] { "OnToggleMode", "OnChangeMode", "OnStartDrag", "OnPing", "OnPopupMenu", "OnClickWorldMap" }.Any(a.EndsWith)).Distinct().Order();
            string all = string.Join(" ", names);
            Asked.Clear();
            return all;
        }

        static double Num(object o) => Rt.ToNumber(o);
    }

    static void SameMinimap(MapRig movie, MapRig ours, string after)
    {
        Assert.Multiple(() =>
        {
            foreach (var ((what, a), (_, b)) in movie.Parts().Zip(ours.Parts()))
                foreach (var (side, x, y) in new[] { ("x", a.X, b.X), ("y", a.Y, b.Y), ("w", a.W, b.W), ("h", a.H, b.H) })
                    // whole map on the large window: the movie rounds its picture's width, less than half a unit
                    Assert.That(y, Is.EqualTo(x).Within(what == "window" ? 1.01 : what == "map" ? .6 : .11), $"{after}: {what} {side}");
            foreach (var ((what, x, y), (_, u, v)) in movie.MarkPlaces().Zip(ours.MarkPlaces()))
                if (Math.Abs(u * v * x * y) > 0) Assert.That((u, v), Is.EqualTo((x, y)).Within(1.1), $"{after}: {what}");
            Assert.That(ours.Saved(), Is.EqualTo(movie.Saved()), after);
            Assert.That(ours.Channel, Is.EqualTo(movie.Channel), after);
            Assert.That(ours.HasMouse, Is.EqualTo(movie.HasMouse), after + ": over the minimap");
            Assert.That(ours.TakeAsked(), Is.EqualTo(movie.TakeAsked()), after);
        });
    }

    const double RowBottom = 79;

    static readonly (string What, Action<MapRig> Do)[] MapSteps =
    {
        ("the mouse comes over the map", r => r.Move(100, 200)),
        ("a walk", r => r.At = new Vec3(300, -200, 0)),
        ("the wheel up", r => r.H.Player.Wheel(3)),
        ("the wheel up again", r => r.H.Player.Wheel(3)),
        ("the wheel down", r => r.H.Player.Wheel(-3)),
        ("the wheel down to the least", r => { for (int i = 0; i < 4; i++) { r.H.Player.Wheel(-3); r.Run(2); } }),
        ("zoom in", r => { r.Move(r.Wide - 20, 200); r.Run(30); r.ClickFromRight(20, RowBottom + 185); }),
        ("the whole map", r => { r.Run(30); r.ClickFromRight(20, RowBottom + 208); r.Run(30); r.ClickFromRight(20, RowBottom + 208); }),
        ("zoom in from the whole map", r => { r.Run(30); r.ClickFromRight(20, RowBottom + 185); }),
        ("the large map", r => r.C.OnTabKeyDown()),
        ("the large map goes", r => r.C.OnTabKeyUp()),
        ("the title is dragged", r => r.Drag(100, 31, -300, 200)),
        ("dragged under the stage", r => r.Drag(100, 31, -30, 3000)),
        ("dragged over the corner", r => r.Drag(100, 31, 3000, -3000)),
        ("dragged back in", r => r.Drag(100, 31, -500, 100)),
        ("minimized", r => r.ClickFromRight(15, 15)),
        ("open again", r => r.ClickFromRight(15, 15)),
        ("a click on the map", r => r.Click(80, 150)),
        ("no player row", r => r.H.Invoke("visiblePlayers", false)),
        ("the player row", r => r.H.Invoke("visiblePlayers", true)),
        ("the mouse goes", r => r.Away()),
    };

    [Test, GameData]
    public void TheNativeMinimapFollowsTheMovieThroughMouseAndKeys()
    {
        var (movie, ours) = (new MapRig(false), new MapRig(true));
        SameMinimap(movie, ours, "at the start");
        foreach (var (what, step) in MapSteps)
        {
            foreach (var r in new[] { movie, ours }) { step(r); r.Run(30); }
            SameMinimap(movie, ours, what);
        }
        Assert.That(ours.H.RT.Errors, Is.Empty);
    }

    /// <summary>The marks that come from the server while the map stands: a pet to tame, a telescope at its first use, the own mark
    /// after a death, and what leaves with the old channel.</summary>
    [Test, GameData]
    public void PetsTelescopesADeathAndAnotherChannelMarkTheNativeMinimapAsTheMovie()
    {
        var dead = new bool[1];
        var pet = new Vec3(100, -100, 0);
        void SetUp(MinimapController c, UiModel m)
        {
            c.LocalPlayer = () => (default, 90, dead[0]);
            c.Marks.Add(new() { Entity = MinimapIcons.Telescope(false), Position = () => new Vec3(-100, 50, 0), GroupType = 3, TelescopeId = 7 });
        }
        var both = new[] { new MapRig(false, SetUp), new MapRig(true, SetUp) };
        static string Frame(MapRig r, AsObject clip) => clip is MinimapMarker k ? k.Frame : Rt.ToString(r.H.Get(clip, "currentLabel"));
        string Marks(MapRig r) => string.Join("; ", $"telescope {Frame(r, r.C.Marks[2].Clip)}", $"own {Frame(r, r.C.PlayerClip)}", $"pets {r.C.Pets.Count} shown {r.C.PetMarkShown(70)}", $"players {r.C.Others.Count}");
        void Same(string after, string expected)
        {
            foreach (var r in both) r.Run(60);
            Assert.That(both.Select(Marks), Is.All.EqualTo(expected), after);
            SameMinimap(both[0], both[1], after);
        }
        Same("at the start", $"telescope {MinimapIcons.Telescope(false).Frame}; own idle; pets 0 shown ; players 1");
        foreach (var r in both) r.C.AddPet(new() { ObjectId = 70, Position = () => pet });
        Same("a pet", $"telescope {MinimapIcons.Telescope(false).Frame}; own idle; pets 1 shown True; players 1");
        foreach (var r in both) r.C.EnableTelescopeFrame(7, false);
        Same("a telescope used", "telescope enabled; own idle; pets 1 shown True; players 1");
        dead[0] = true;
        Same("dead", "telescope enabled; own die; pets 1 shown True; players 1");
        dead[0] = false;
        Same("alive again", "telescope enabled; own idle; pets 1 shown True; players 1");
        foreach (var r in both) r.C.RemovePet(70);
        Same("the pet gone", "telescope enabled; own idle; pets 0 shown ; players 1");
        foreach (var r in both) r.C.ChannelLeft();
        Same("another channel", "telescope enabled; own idle; pets 0 shown ; players 0");
        Assert.That(both[1].H.RT.Errors, Is.Empty);
    }

    static readonly (string, Action<MinimapController, UiModel>)[] MapStarts =
    {
        ("no picture", (c, _) => c.ImageName = null),
        ("the whole map", (c, _) => (c.RememberState, c.FullMap) = (true, true)),
        ("minimized", (c, _) => c.Minimize = true),
        ("a channel group", (c, _) => c.ChannelGroupName = "Grp"),
    };

    [Test, GameData]
    public void TheNativeMinimapStartsAsTheMovieDoes([Range(0, 3)] int start)
    {
        var (what, setUp) = MapStarts[start];
        var (movie, ours) = (new MapRig(false, setUp), new MapRig(true, setUp));
        SameMinimap(movie, ours, what);
        foreach (var r in new[] { movie, ours }) { r.ClickFromRight(15, 15); r.Run(30); }
        SameMinimap(movie, ours, what + ", minimize pressed");
    }

    /// <summary>The mouse is kept from the field where the movie keeps it (Player.HitTestShapes, what the field asks).</summary>
    [Test, GameData]
    public void TheNativeMinimapKeepsTheMouseWhereTheMovieDoes([Values] bool minimized, [Values] bool players)
    {
        var seen = new List<HashSet<(int, int)>>();
        foreach (bool native in new[] { false, true })
        {
            var r = new MapRig(native, (c, _) => c.Minimize = minimized);
            r.H.Invoke("visiblePlayers", players);
            r.Run(30);
            var kept = new HashSet<(int, int)>();
            for (int x = 1500; x < 1920; x += 5) for (int y = 1; y < 420; y += 5) if (r.H.Player.HitTestShapes(x + .5, y + .5)) kept.Add((x, y));
            Assert.That(kept, Is.Not.Empty);
            seen.Add(kept);
        }
        var apart = seen[0].Except(seen[1]).Select(p => ("movie", p)).Concat(seen[1].Except(seen[0]).Select(p => ("ours", p))).ToList();
        Assert.That(apart, Is.Empty, "kept by one of the two only");
    }

    [Test, GameData]
    public void TheMinimapKeepsItsStateWhenItsFormIsSwitched([Values] bool native)
    {
        var r = new MapRig(native);
        r.Drag(100, 31, -300, 200);
        r.Move(100, 200);
        r.H.Player.Wheel(3);
        r.Run(30);
        r.ClickFromRight(20, RowBottom + 185);
        r.Run(30);
        r.Away();
        r.Run(30);
        var (saved, parts, marks) = (r.Saved(), r.Parts().ToArray(), r.MarkPlaces().ToArray());
        for (int turn = 0; turn < 3; turn++)
        {
            r.Switch();
            Assert.That(r.Native, Is.EqualTo(native == (turn == 1)));
            Assert.That(r.Saved(), Is.EqualTo(saved), $"switch {turn}");
            foreach (var ((what, a), (_, b)) in parts.Zip(r.Parts())) Assert.That((b.X, b.Y), Is.EqualTo((a.X, a.Y)).Within(1.1), $"switch {turn}: {what}");
            foreach (var ((what, x, y), (_, u, v)) in marks.Zip(r.MarkPlaces()))
                if (Math.Abs(u * v * x * y) > 0) Assert.That((u, v), Is.EqualTo((x, y)).Within(1.6), $"switch {turn}: {what}");
            Assert.That(r.H.RT.Errors, Is.Empty);
        }
    }

    [Test, GameData]
    public void NothingIsDrawnOrAllocatedWhileTheNativeMinimapStandsStill()
    {
        var r = new MapRig(true);
        var n = r.C.Native;
        r.Run(200);
        n.TakeMarks();
        n.ChangesTaken();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 500; i++) { r.Now += 16; r.C.Process(r.Now); }
        long used = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(n.Marked, Is.EqualTo(NativeMinimap.Marks.None), "nothing is drawn while nothing changes");
        Assert.That(used, Is.Zero);
    }

    [Test, GameData]
    public void AWalkOnTheNativeMinimapMovesTheMapAndTheMarksOnly()
    {
        var r = new MapRig(true);
        var n = r.C.Native;
        void Walk(int frames)
        {
            for (int i = 0; i < frames; i++) { r.At = new Vec3(r.At.X + 3, r.At.Y - 2, 0); r.Now += 16; r.C.Process(r.Now); n.TakeMarks(); foreach (var m in n.ChangedMarks) m.TakeChanges(); n.ChangesTaken(); }
        }
        Walk(60);
        var moved = NativeMinimap.Marks.None;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            r.At = new Vec3(r.At.X + 3, r.At.Y - 2, 0);
            r.Now += 40;
            r.C.Process(r.Now);
            moved |= n.TakeMarks();
            foreach (var m in n.ChangedMarks) m.TakeChanges();
            n.ChangesTaken();
        }
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
        Assert.That(moved & ~(NativeMinimap.Marks.Field | NativeMinimap.Marks.Single), Is.EqualTo(NativeMinimap.Marks.None), "no frame, button, text or picture");
        Assert.That(moved & NativeMinimap.Marks.Field, Is.Not.EqualTo(NativeMinimap.Marks.None), "the map went along");
    }

    [Test, GameData]
    public void AMouseOverTheNativeMinimapAllocatesNothing()
    {
        var r = new MapRig(true);
        var n = r.C.Native;
        void Over(int turns) { for (int i = 0; i < turns; i++) for (int x = 0; x < 298; x += 9) n.At(x, 10 + (i * 37 + x) % 290); }
        Over(3);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Over(20);
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
    }

    [Test, GameData]
    public void APlayerWhoseDataComesAgainKeepsThePortrait()
    {
        var r = new MapRig(true);
        var n = r.C.Native;
        void Create(string image) => r.H.Invoke("createPlayer", r.H.Obj(("imgpath", image), ("charid", "77")));
        Create("a.png");
        var p = n.Players.Single(o => o.CharacterId == "77");
        n.TakeMarks();
        Create("a.png");
        Assert.That(n.Players.Single(o => o.CharacterId == "77"), Is.SameAs(p));
        Assert.That(n.Marked, Is.EqualTo(NativeMinimap.Marks.None), "the same portrait is not drawn again");
        Create("b.png");
        Assert.That(p.Image, Is.EqualTo("b.png"));
        Assert.That(n.Marked, Is.EqualTo(NativeMinimap.Marks.Players));
    }

    /// <summary>The rows of the channel list say what the movie's do, with and without a name for the field's channels.</summary>
    [Test, GameData]
    public void TheChannelRowsSayWhatTheMoviesDo([Values("", "Grp")] string group)
    {
        var movie = new MapRig(false, (c, _) => c.ChannelGroupName = group);
        movie.Click(40, 15);
        movie.Run(30);
        static IEnumerable<string> Texts(AsDisplayObject d) => d is AsTextField t ? new[] { t.Text } : d is AsContainer c ? c.Children.SelectMany(Texts) : Array.Empty<string>();
        var own = new[] { "m_minpanel", "m_maxpanel", "m_players", "m_channel", "m_fieldname", "m_sliderani" };
        var theirs = ((AsContainer)movie.E).Children.Where(c => !own.Contains(c.name)).SelectMany(Texts).ToArray();
        var n = new MapRig(true, (c, _) => c.ChannelGroupName = group).C.Native;
        Assert.That(theirs, Has.Length.EqualTo(3));
        Assert.That(n.ChannelRows.Select(r => r.Text), Is.EqualTo(theirs));
    }

    /// <summary>The scroll bar of a long channel list: its thumb is as long and stands where the movie's does.</summary>
    [Test, GameData]
    public void TheChannelRowsScrollAsTheMoviesDo([Values(11, 12, 15, 25, 60)] int count)
    {
        static AsDisplayObject Find(AsDisplayObject d, string name) =>
            d.name == name && d.visible ? d : d is AsContainer c ? c.Children.Select(o => Find(o, name)).FirstOrDefault(o => o != null) : null;
        void Many(MinimapController c, UiModel m) => m.Field.Channels = Enumerable.Range(1, count).ToArray();
        var (movie, ours) = (new MapRig(false, Many), new MapRig(true, Many));
        foreach (var r in new[] { movie, ours }) { r.Click(40, 15); r.Run(30); r.Move(60, 73); r.Run(5); }
        var n = ours.C.Native;
        var list = ((AsContainer)movie.E).Children.Select(c => Find(c, "downArrow")).First(c => c != null).Parent;
        for (int turn = 0; turn < 3; turn++)
        {
            var thumb = Find(list, "thumb").GetBounds((AsDisplayObject)movie.E);
            Assert.That(n.Channels.ThumbHeight, Is.EqualTo(thumb.H).Within(.6), "length");
            Assert.That(n.Channels.ThumbY, Is.EqualTo(thumb.Y).Within(1), "place");
            foreach (var r in new[] { movie, ours }) { r.H.Player.Wheel(-3); r.Run(5); }
        }
    }

    [Test, GameData]
    public void AChannelPickedInTheNativeListIsAskedForAndTheListGoes()
    {
        var r = new MapRig(true);
        var n = r.C.Native;
        n.Press(NativeMinimap.Channel);
        r.Run(20);
        Assert.That(n.Open, Is.SameAs(NativeMinimap.Channel));
        Assert.That(n.ChannelRows.Select(c => c.Id), Is.EqualTo(new[] { 1, 2, 3 }));
        Assert.That(n.ChannelRows[n.SelectedRow].Id, Is.EqualTo(2));
        r.Asked.Clear();
        n.Press(n.ChannelRows[2]);
        r.Run(20);
        Assert.That(r.Asked.Count(a => a.Contains("OnChangeChannel")), Is.EqualTo(1));
        Assert.That(n.Open, Is.Null);
    }

    [Test, GameData]
    public void AnIconTurnedOffInTheNativeListHidesItsMarks()
    {
        var r = new MapRig(true);
        var n = r.C.Native;
        n.Press(NativeMinimap.Search);
        r.Run(5);
        var row = n.IconRows.First(i => i.Layer == "portal");
        int layer = Array.IndexOf(NativeMinimap.Layers, "portal");
        bool on = row.On;
        Assert.That(n.LayerShown(layer), Is.EqualTo(on));
        n.Press(row);
        Assert.That((row.On, n.LayerShown(layer)), Is.EqualTo((!on, !on)));
        Assert.That(n.Open, Is.SameAs(NativeMinimap.Search), "the list stays for the next one");
        n.Press(row);
        Assert.That(n.LayerShown(layer), Is.EqualTo(on));
    }

    /// <summary>The arrows to marks beside the map, on all sides and from three places of the own player: where the movie has them, their
    /// turn and their words.</summary>
    [Test, GameData]
    public void TheArrowsStandAndPointAsInTheMovie()
    {
        var (right, _, up) = NpcView.Axes();
        Vec3 Ground(double x, double y) => new Vec3((float)(right.X * x + up.X * y), (float)(right.Y * x + up.Y * y), (float)(right.Z * x + up.Z * y));
        var spots = new List<Vec3>();
        foreach (double far in new[] { 430.0, 700 }) for (int a = 0; a < 360; a += 15) spots.Add(Ground(far * Math.Cos(a * Math.PI / 180), far * Math.Sin(a * Math.PI / 180)));
        void Marks(MinimapController c, UiModel m)
        {
            c.Marks.Clear();
            foreach (var at in spots) c.Marks.Add(new() { Entity = new MinimapIcons.Entity("portal", "", "portal", "A place", true, false), Position = () => at, HasPortal = true, ShowGuide = true });
        }
        MapRig movie = new(false, Marks), native = new(true, Marks);
        static AsDisplayObject In(AsDisplayObject c, string name) => ((AsContainer)c).Children.First(o => o.name == name);
        var n = native.C.Native;
        int seen = 0;
        Assert.Multiple(() =>
        {
            foreach (var place in new[] { (0.0, 0.0), (150, 100), (-200, -60) })
            {
                foreach (var r in new[] { movie, native }) { r.At = Ground(place.Item1, place.Item2); r.Run(30); }
                var guides = ((AsContainer)In(In(movie.E, "m_maxpanel"), "m_guide")).Children;
                Assert.That(guides, Has.Count.EqualTo(spots.Count));
                for (int i = 0; i < spots.Count; i++)
                {
                    var theirs = guides[spots.Count - 1 - i];        // the newest is the first
                    var words = In(theirs, "m_text");
                    var ours = n.GuideOf((MinimapMarker)native.C.Marks[i].Clip, words.width - 5);
                    string what = $"from {place} to {i}";
                    Assert.That(ours.HasValue, Is.EqualTo(theirs.visible), what);
                    if (ours is not { } g || !theirs.visible) continue;
                    seen++;
                    double turn = Math.Abs(g.Turn - In(theirs, "m_arrow").rotation) % 360;
                    Assert.That(new[] { g.X, g.Y, g.TextX, g.TextY }, Is.EqualTo(new[] { theirs.x, theirs.y, theirs.x + words.x, theirs.y + words.y }).Within(.6), what);
                    Assert.That(Math.Min(turn, 360 - turn), Is.LessThan(.1), what);
                }
            }
        });
        Assert.That(seen, Is.GreaterThan(100));
    }

    /// <summary>The list of marks is as wide as its widest row in both forms, and each row as its own words.</summary>
    [Test, GameData]
    public void TheIconListIsAsWideAsItsWordsInTheMovieAndNatively()
    {
        var movie = new MapRig(false);
        movie.Click(261, 15);
        movie.Run(30);
        static AsDisplayObject In(AsContainer c, string name) => c.Children.First(o => o.name == name);
        var list = ((AsContainer)movie.E).Children.OfType<AsContainer>().First(o => o.Children.Any(i => i.name == "bg"));
        var native = new MapRig(true);
        var n = native.C.Native;
        var fields = n.IconRows.ToDictionary(r => r.Text, r => In((AsContainer)In(list, r.Layer), "textField").GetBounds(movie.E).W);
        n.RowWordsWide = s => fields[s] - 4;       // a field has 2 units more on each side
        n.Press(NativeMinimap.Search);
        native.Run(5);
        static string Text(RectD r) => $"{r.X:0.#} {r.Y:0.#} {r.W:0.#} {r.H:0.#}";
        Assert.Multiple(() =>
        {
            Assert.That(Text(n.ListPlace), Is.EqualTo(Text(In(list, "bg").GetBounds(movie.E) with { X = Math.Round(list.x) })));
            foreach (var row in n.IconRows)
            {
                var hit = In((AsContainer)In(list, row.Layer), "hitarea").GetBounds(movie.E);
                var place = n.PlaceOf(row);
                Assert.That((place.Y, place.W), Is.EqualTo((hit.Y, Math.Min(Math.Round(hit.W), n.ListPlace.W - 6))), row.Layer);
            }
        });
    }

    /// <summary>What a touch layout uses: each button's place, tooltip and press, and a smaller map from outside.</summary>
    [Test, GameData]
    public void TheNativeMinimapsPartsHavePlacesPressesAndTooltips()
    {
        var r = new MapRig(true);
        var n = r.C.Native;
        foreach (var p in new[] { NativeMinimap.Channel, NativeMinimap.World, NativeMinimap.Search, NativeMinimap.MinMax, NativeMinimap.ZoomIn, NativeMinimap.ZoomOut })
        {
            Assert.That(n.PlaceOf((object)p).W, Is.GreaterThan(10), p.ToString());
            Assert.That(n.TooltipOf(p), Is.Not.Null, p.ToString());
        }
        double zoom = n.Zoom;
        n.Press(NativeMinimap.ZoomIn);
        Assert.That(n.Zoom, Is.GreaterThan(zoom));
        n.Press(NativeMinimap.MinMax);
        Assert.That(n.Minimized, Is.True);
        n.Press(NativeMinimap.MinMax);
        Assert.That(n.Minimized, Is.False);
    }

    [Test, GameData]
    public void AViewFromOutsideShowsTheMapAloneAndLeavesTheMinimapAsItWas()
    {
        var r = new MapRig(true);
        var n = r.C.Native;
        var before = r.Parts().ToArray();
        string saved = r.Saved();
        n.Show(new MinimapView(100, 50, 180, 140, Bare: true));
        r.Run(5);
        Assert.That((r.E.x, r.E.y, n.Width, n.Height, n.HasTitle), Is.EqualTo((100, 50, 180, 140, false)));
        Assert.That(n.PlaceOf((object)NativeMinimap.Search).W, Is.Zero);
        var cut = n.MapCut;
        var (x, y) = n.PlaceIn(n.LayerMarks[Array.IndexOf(NativeMinimap.Layers, "player")].Single());
        Assert.That((x, y), Is.EqualTo((cut.X + cut.W / 2, cut.Y + cut.H / 2)).Within(1), "the player stands in the middle");
        n.Show(null);
        r.Run(5);
        Assert.That(r.Saved(), Is.EqualTo(saved));
        foreach (var ((what, a), (_, b)) in before.Zip(r.Parts())) Assert.That((b.X, b.Y, b.W), Is.EqualTo((a.X, a.Y, a.W)).Within(.01), what);
    }

    /// <summary>A view from outside shows the map also while the player has it minimized, and nothing of that is told or saved.</summary>
    [Test, GameData]
    public void AViewFromOutsideKeepsTheMinimapMinimizedBehindIt()
    {
        var r = new MapRig(true);
        var n = r.C.Native;
        n.Press(NativeMinimap.MinMax);
        r.Run(5);
        string saved = r.Saved();
        r.Asked.Clear();
        n.Show(new MinimapView(100, 50, 180, 140, Bare: true));
        r.Run(5);
        Assert.That((n.Minimized, n.Height, r.Saved()), Is.EqualTo((false, 140, saved)));
        var (x, y) = (n.FieldX, n.FieldY);
        r.At = new Vec3(300, 200, 0);
        r.Run(10);
        Assert.That((n.FieldX, n.FieldY), Is.Not.EqualTo((x, y)), "the shown map follows the player");
        n.Show(new MinimapView(10, 10, 700, 500, Whole: true));
        r.Run(5);
        Assert.That((n.Minimized, r.Saved()), Is.EqualTo((false, saved)));
        n.Show(null);
        r.Run(5);
        Assert.That((n.Minimized, r.C.Minimize, r.Saved()), Is.EqualTo((true, true, saved)));
        Assert.That(r.Asked.Where(a => a.Contains("OnToggleMode")), Is.Empty);
        n.Press(NativeMinimap.MinMax);
        Assert.That((n.Minimized, r.C.Minimize), Is.EqualTo((false, false)), "its button works as before");
    }

    [Test, GameData]
    public void TheMinimizeButtonOfAViewAsksToTakeItAway()
    {
        var r = new MapRig(true);
        var n = r.C.Native;
        n.Press(NativeMinimap.MinMax);
        Assert.That(n.TakeClose(), Is.False, "the player's own minimap is only minimized");
        n.Press(NativeMinimap.MinMax);
        foreach (bool whole in new[] { true, false })
        {
            n.Show(new MinimapView(10, 10, 700, 500, Names: false, Whole: whole));
            r.Run(5);
            var b = n.PlaceOf((object)NativeMinimap.MinMax);
            r.Click(b.X + b.W / 2, b.Y + b.H / 2);
            Assert.That((n.Minimized, n.Large, n.TakeClose(), n.TakeClose()), Is.EqualTo((false, whole, true, false)));
        }
    }

    /// <summary>The bar without the row of players, and the whole picture as the held key shows it.</summary>
    [Test, GameData]
    public void AViewWithoutNamesHasNoRowOfPlayersAndAWholeOneIsLarge()
    {
        var r = new MapRig(true);
        var n = r.C.Native;
        n.Show(new MinimapView(100, 50, 268, 210, Names: false));
        r.Run(5);
        Assert.That((n.HasTitle, n.RowShown, n.PanelTop), Is.EqualTo((true, false, NativeMinimap.PanelY)));
        n.Show(new MinimapView(10, 10, 700, 500, Whole: true));
        r.Run(5);
        Assert.That((r.E.x, r.E.y, n.Width), Is.EqualTo((10, 10, 700)));
        Assert.That(n.Height, Is.InRange(300, 500), "no higher than the picture needs");
        Assert.That(n.Large, Is.True);
        n.Show(null);
        r.Run(5);
        Assert.That(n.Large, Is.False);
    }
}
