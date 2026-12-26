using System.Globalization;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.WorldMap;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The world map without its movie (<see cref="WorldMapWindow"/>) beside the movie, both on the player's data and driven by their own
/// controller: the same mouse at the same places gives the same callbacks and tooltips, the same fields with the same marks at the
/// same places, the same list. What the window does otherwise on purpose is told at the step that leaves it out.
/// </summary>
public partial class WorldMapTests
{
    /// <summary>One of the two maps: its controller, its player and what it told.</summary>
    sealed class Atlas
    {
        public WorldMapController C;
        public UiHost H;
        public Player P;
        public WorldMapWindowHost Native;
        public WorldMapWindow W => Native?.Window;
        public readonly List<string> Said = new();
        public AsDisplayObject Entity => (AsDisplayObject)H.Entity;
        long now;

        public static Atlas Open(bool native, Action<WorldMapController> setup, uint fieldId = Tria, UiModel model = null, double width = 1920, double height = 1080)
        {
            Packs();
            var a = new Atlas
            {
                C = new WorldMapController { Table = table, Meta = meta, FieldId = (int)fieldId, PlayerName = "Tester", PlayerLevel = 45, JobGroupId = 50, VisitedFields = new[] { Tria }, Npcs = npcs, Rooms = rooms },
            };
            setup?.Invoke(a.C);
            if (native)
            {
                a.Native = new WorldMapWindowHost(a.C);
                a.P = a.Native.Player;
                a.W.Clock = () => a.now;
            }
            else (_, a.P) = src.Open(a.C.Movie, r => r.Budget = 200_000_000);
            (a.P.StageW, a.P.StageH) = (width, height);
            a.H = new UiHost(a.P, a.C, model ?? HudShapedModel(50, 45));
            Assert.That(a.H.Load(), Is.True);
            a.Drain();
            var before = a.P.External;
            a.P.External = (n, args) => { a.Hear(n, args); return before?.Invoke(n, args); };
            return a;
        }

        static string Text(object v) => v switch
        {
            string s => s,
            bool b => b ? "true" : "false",
            AsArray x => "[" + string.Join(";", x.Items.Select(Text)) + "]",
            null => "null",
            _ => Rt.ToString(v),
        };

        void Hear(string to, object[] a)
        {
            if (to is "Localize" or "MouseCursor" || a.Length == 0) return;
            string what = Rt.ToString(a[0]).ToLowerInvariant();
            if (what is "ontopmostlayer" or "button_click" || to == "Sound") return;
            if (to == "Tooltip")
            {
                if (what != "createtooltip") return;
                Said.Add("tooltip " + string.Join(" ", new[] { "tooltip", "text", "texts", "channels", "levels", "times", "types", "taxicost", "taxidesc", "tooltipAlign", "onDelay", "offDelay" }
                    .Select(m => (m, v: H.Get(a[2], m))).Select(m => (m.m, v: Text(m.v))).Where(m => m.v is not ("null" or "undefined")).Select(m => m.m + "=" + m.v)) + " at " +
                         string.Join(",", new[] { "x", "y", "width", "height" }.Select(m => Math.Round(Rt.ToNumber(H.Get(a[3], m))))));
                return;
            }
            Said.Add(what + "(" + string.Join(",", a.Skip(1).Select(Text)) + ")");
        }

        public void Pass(int ticks)
        {
            for (int i = 0; i < ticks; i++) { C.Process(); P.Tick(); now += 16; if (Native is { Running: true }) Native.Advance(1.0 / 60); }
        }
        public void Drain() { for (int i = 0; i < 600 && C.QueuedTiles > 0; i++) Pass(1); Pass(20); }
        public string Take() { string s = string.Join(" ", Said); Said.Clear(); return s; }

        // ---- the mouse, in the window's own places

        (double X, double Y) On(double x, double y) => (Entity.x + x * Entity.scaleX, Entity.y + y * Entity.scaleY);
        public void To(double x, double y) { var (gx, gy) = On(x, y); P.MouseMove(gx, gy); Pass(1); }
        public void Move(double x, double y) { To(x - 1, y); To(x, y); }
        /// <summary>A click where the mouse has rested: the movie's air taxi sign takes none while it still comes in.</summary>
        public void Click(double x, double y, int after = 30) { Move(x, y); Pass(60); Press(after); }
        public void Press(int after) { P.MouseButton(true); Pass(2); P.MouseButton(false); Pass(after); }
        public void Hover(double x, double y) { Move(1690, 985); Pass(2); Said.Clear(); Move(x, y); Pass(2); }

        // ---- what shows

        public static AsDisplayObject Find(AsDisplayObject o, string name)
        {
            if (o.InstanceName == name) return o;
            if (o is AsContainer c) foreach (var k in c.Children) if (Find(k, name) is { } r) return r;
            return null;
        }

        public (double X, double Y, double Scale) View()
        {
            if (W != null) return (W.View.X, W.View.Y, W.View.Scale);
            var map = (AsDisplayObject)H.Get(Entity, "m_worldmap");
            return (map.x, map.y, map.scaleX);
        }

        static readonly Dictionary<string, MapMark> Parts = new()
        {
            ["m_partyIcon"] = MapMark.Party, ["m_buddyIcon"] = MapMark.Buddy, ["m_dungeonIcon"] = MapMark.Dungeon, ["m_questIcon"] = MapMark.Quest, ["m_taxiIcon"] = MapMark.Taxi,
            ["m_mypcIcon"] = MapMark.Self, ["m_shadowgateIcon"] = MapMark.Gate, ["m_myhouseIcon"] = MapMark.House, ["m_bossIcon"] = MapMark.Boss, ["m_portalIcon"] = MapMark.Portal,
            ["m_ranking"] = MapMark.Ranking, ["m_functionNpcIcon"] = MapMark.Npc,
        };
        static string N(double v) => (Math.Round(v * 2) / 2).ToString(CultureInfo.InvariantCulture);

        /// <summary>Every field that stands on the ground with its corner on the map and its marks at their places from there.</summary>
        public List<string> Fields()
        {
            var all = new List<string>();
            if (W != null)
            {
                // the movie's scenery has no signs either
                foreach (var f in W.Fields.Where(f => !f.Scenery))
                    all.Add($"{N(f.X)},{N(f.Y)}: " + string.Join(" ", Parts.Values.Where(f.Has).Select(m => $"{m} {N(WorldMapMarks.Place(f, m).X)},{N(WorldMapMarks.Place(f, m).Y)}").Order(StringComparer.Ordinal)));
            }
            else
            {
                foreach (var tile in ((AsContainer)H.Get(Entity, "m_iconmap")).Children.OfType<AsContainer>())
                {
                    if (tile.numChildren == 0 || Find(tile, "m_hitarea") == null) continue;
                    var marks = tile.Children.Where(o => o.IsVisible && o.InstanceName != null && Parts.ContainsKey(o.InstanceName)).Select(o => $"{Parts[o.InstanceName]} {N(o.x)},{N(o.y)}").Order(StringComparer.Ordinal);
                    all.Add($"{N(tile.x)},{N(tile.y)}: " + string.Join(" ", marks));
                }
            }
            all.Sort(StringComparer.Ordinal);
            return all;
        }

        static IEnumerable<AsTextField> Texts(AsDisplayObject o)
        {
            if (o == null || !o.IsVisible) yield break;
            if (o is AsTextField { Text.Length: > 0 } t) yield return t;
            if (o is AsContainer c) foreach (var k in c.Children) foreach (var r in Texts(k)) yield return r;
        }

        /// <summary>The lines of the list with their heights, from its first shown one.</summary>
        public List<string> Lines()
        {
            if (W != null)
                return W.Rows.Skip(W.List.First).Take(WorldMapWindow.ShownRows).Select((r, i) => $"{i} {(r.Line == MapLine.Fishing ? ChatPlainText.Read(r.Text).Text : r.Text).Trim()}").ToList();
            var info = (AsDisplayObject)H.Child("m_searchInfo");
            double top = On(0, WorldMapWindow.ListY).Y;
            return Texts(info).Select(t => (Row: (int)Math.Floor((t.LocalToGlobal(0, 0).Item2 - top) / WorldMapWindow.RowHeight), t.Text))
                .Where(t => t.Row >= 0 && t.Row < WorldMapWindow.ShownRows).OrderBy(t => t.Row).Select(t => $"{t.Row} {t.Text.Trim()}").ToList();
        }
    }

    static List<(int, string, string)> SpecialNpcsOf(Ms2.Formats.Pack.PackSet packs)
    {
        var k = FeatureElements.Constants(packs);
        var l = new List<(int, string, string)>();
        for (int i = 0; i < 20; i++) if (k.String("WorldmapSpecialFunctionNpcID" + i) is { } id) l.Add((int.Parse(id), k.String("WorldmapSpecialFunctionNpcFrame" + i) ?? "", k.String("WorldmapSpecialFunctionNpcTooltip" + i) ?? ""));
        return l;
    }
    sealed class WorldMapQuestRigAccess(string env) { static readonly PerDataSet<WorldMapQuestRig> slot = new(); public WorldMapQuestRig Rig { get; } = WorldMapQuestRig.For(slot, env); }

    /// <summary>A character that has been about: most fields seen, half the stations found, quests, a party, bosses.</summary>
    static void Travelled(WorldMapController c)
    {
        var first = table.WorldTiles(102);
        var fields = first.Select(t => (int)t.FieldId).ToArray();
        var quests = new WorldMapQuestRigAccess(DataSets.Var).Rig;
        quests.Lv = 45;
        foreach (var d in quests.Table.Quests.Where(d => d.Type == 0).OrderBy(d => d.Id).Take(400).Where((_, i) => i % 9 == 0)) quests.Start(d.Id, d.Id % 2 == 0);
        c.VisitedFields = table.Worlds.Values.SelectMany(w => w).Where((_, i) => i % 3 != 0).Select(t => t.FieldId).Append(Tria).ToArray();
        c.HasPlayer = () => true;
        c.CurrentChannel = () => 2;
        c.ChannelLimit = _ => 20;
        c.FoundTaxis = meta.TaxiStations.Keys.Where((_, i) => i % 2 == 0).Select(k => (uint)k).Append(Tria).ToHashSet();
        c.SelfCharacterId = () => 1;
        c.Party = PartyBookOf((Member(1, "Selfy", (int)Tria, 2), false), (Member(2, "Alpha", (int)Tria, 2), false), (Member(3, "Bravo", (int)Tria, 5), false), (Member(4, "Charly", fields[20], 5), false));
        c.Quests = quests.Quests((int)Tria);
        c.MissionState = quests;
        c.Missions = FieldMissions.Load(packs, new Ms2.Formats.World.GameStrings(packs, "en").Languages, LobbyFeatures.LocaleOf(packs), f => LobbyFeatures.IsEnabled(packs, f));
        c.MissionRewards = FieldMissionTable.Load(packs);
        c.EventIcon = f => f == (uint)fields[10] || f == (uint)fields[22] ? new WorldmapEventIcon(f, "event", "s_worldmap_tooltip_shadowgate", 0, 0, 1) : null;
        c.SpecialNpcs = SpecialNpcsOf(packs);
        c.TicketCount = tag => tag == CashCall.AirTaxiTag ? 3 : tag == CashCall.AdvancedAirTaxiTag ? 2 : 0;
    }

    static Worldmap Signs() => Icons(BossFields().SelectMany(b => new[] { 3, 1, 2 }.Select(ch => Rec(b.Npc, (int)b.Field, ch))).ToList(), null, Ranks());
    static List<WorldmapRanking> Ranks() => table.WorldTiles(102).Take(12).Select((t, i) => new WorldmapRanking((int)t.FieldId, i, (ushort)(2 + i % 3))).ToList();

    static (Atlas Movie, Atlas Window) Both(Action<WorldMapController> setup = null)
    {
        Packs();
        setup ??= Travelled;
        return (Atlas.Open(false, setup), Atlas.Open(true, setup));
    }

    static void Same(List<string> movie, List<string> window, string what)
    {
        var lost = movie.Except(window).ToList();
        var more = window.Except(movie).ToList();
        Assert.That(lost.Count + more.Count, Is.Zero, $"{what}: {lost.Count} of {movie.Count} only in the movie, {more.Count} of {window.Count} only in the window\nmovie\n  "
            + string.Join("\n  ", lost.Take(6)) + "\nwindow\n  " + string.Join("\n  ", more.Take(6)));
        Assert.That(movie, Is.Not.Empty, what);
    }

    [Test]
    [GameData]
    public void TheWindowsFieldsAndMarksStandWhereTheMoviesDo()
    {
        var (movie, window) = Both();
        foreach (var a in new[] { movie, window }) { a.C.OnWorldmap(Signs()); a.Drain(); }
        foreach (int world in table.Worlds.Keys)
        {
            foreach (var a in new[] { movie, window }) { a.C.OnCallback("onChangeWorld", new object[] { world }); a.C.OnWorldmap(Signs()); a.Drain(); }
            Same(movie.Fields(), window.Fields(), "world " + world);
            Assert.That(window.View(), Is.EqualTo(movie.View()), "the place it opens at in " + world);
        }
        foreach (var a in new[] { movie, window }) { a.C.OnCallback("onChangeWorld", new object[] { 102 }); a.Drain(); }
        for (int mode = 1; mode < WorldMapState.Modes; mode++)
        {
            foreach (var a in new[] { movie, window }) { a.C.OnCallback("onRadioBtn", new object[] { mode }); if (mode == 1) a.C.OnWorldmap(new Worldmap(1, null, null, Ranks())); a.Drain(); }
            Same(movie.Fields(), window.Fields(), "radio button " + mode);
        }
    }

    /// <summary>Two texts from a little before the first letter they differ in.</summary>
    static string Apart(string what, string m, string w)
    {
        int at = 0;
        while (at < m.Length && at < w.Length && m[at] == w[at]) at++;
        string Part(string s) => (at > 30 ? ".." : "") + s[Math.Max(0, Math.Min(s.Length, at) - 30)..Math.Min(s.Length, at + 330)].Replace('\n', ' ');
        return $"{what}\n    movie  {Part(m)}\n    window {Part(w)}";
    }

    /// <summary>The mouse is in the bounds of the movie's sign of the own place, and more than its own size away from its corner.</summary>
    static bool RingUnder(Atlas movie)
    {
        bool Walk(AsDisplayObject d)
        {
            if (!d.IsVisible) return false;
            if (d.InstanceName == "m_mypcIcon" && d.GetBounds(null) is var b && b.Contains(movie.P.MouseX, movie.P.MouseY) && b.W > 40) return true;
            return d is AsContainer c && c.Children.Any(Walk);
        }
        return Walk(movie.Entity);
    }

    [Test]
    [GameData]
    public void TheWindowSaysWhatTheMovieSaysForTheSameMouse()
    {
        var (movie, window) = Both();
        foreach (var a in new[] { movie, window }) { a.C.OnWorldmap(Signs()); a.Drain(); a.Said.Clear(); }
        var bad = new List<string>();
        int signs = 0, rings = 0;
        void Step(string what, Action<Atlas> act)
        {
            act(movie); act(window);
            string m = movie.Take(), w = window.Take();
            // the movie's sign of the own place sends out rings that take the mouse far beside it; the window's takes it on the sign only
            if (w.Length == 0 && m.StartsWith("tooltip tooltip=WorldMapTooltip_MyName") && RingUnder(movie)) { rings++; return; }
            // the window explains what lies under a closed popup at once, the movie when the mouse moves again
            if (what.Contains("FilterOk") && w.IndexOf(" tooltip") is >= 0 and var more) w = w[..more];
            if (m != w) bad.Add(Apart(what, m, w) + $"\n    under the mouse {window.W.Hover} {window.W.FieldOf(window.W.Hover)?.Field} {window.W.FieldOf(window.W.Hover)?.Boss}");
        }
        void Lines(string what)
        {
            var (m, w) = (movie.Lines(), window.Lines());
            if (!m.SequenceEqual(w)) bad.Add($"{what}\n    movie  {string.Join(" | ", m.Except(w).Take(4))}\n    window {string.Join(" | ", w.Except(m).Take(4))}");
        }
        void ClickOn(WorldMapSpot part, int index = 0) =>
            Step($"click {part} {index}", a => { var b = window.W.Box(new(part, index)); a.Click(b.X + b.Width / 2, b.Y + b.Height / 2); });

        // the map: what a place says, then what a click there does; the window lets a mark's own tooltip win where the movie's marks lie under each other the same way
        for (int x = 320; x < 1240; x += 83) for (int y = 250; y < 960; y += 71)
        {
            var (px, py) = (x, y);
            Step($"over {px},{py}", a => a.Hover(px, py));
        }
        for (int x = 320; x < 1240; x += 183) for (int y = 260; y < 960; y += 171)
        {
            var (px, py) = (x, y);
            // the movie's sign of the air taxi swallows a press; the window asks for the taxi (TheSignOfTheAirTaxiAsksForItOnce)
            var (mx, my) = window.W.View.MapPoint(px, py);
            if (window.W.FieldAt(px, py, out var mark) is { } under && mark == MapMark.None && WorldMapMarks.OnAirTaxi(under, (mx, my))) { signs++; continue; }
            Step($"click {px},{py}", a => a.Click(px, py));
            Lines($"the list after a click at {px},{py}");
        }
        Assert.That(signs, Is.LessThan(5), "most places are not a sign");
        Assert.That(rings, Is.LessThan(3), "nor a ring");
        Step("double click", a => { a.Move(700, 560); a.Pass(4); a.Press(4); a.Press(30); });
        for (int i = 1; i < WorldMapState.Modes; i++) ClickOn(WorldMapSpot.Mode, i);
        ClickOn(WorldMapSpot.Mode, 0);
        ClickOn(WorldMapSpot.Settings);
        foreach (int i in new[] { 0, 1, 1 }) ClickOn(WorldMapSpot.Filter, i);
        ClickOn(WorldMapSpot.FilterOk);
        foreach (var part in new[] { WorldMapSpot.Settings, WorldMapSpot.World, WorldMapSpot.Island, WorldMapSpot.Mode, WorldMapSpot.Locate, WorldMapSpot.Tickets, WorldMapSpot.SearchButton, WorldMapSpot.Close, WorldMapSpot.MissionToggle, WorldMapSpot.RewardSlot, WorldMapSpot.Attack })
            Step($"over {part}", a => { var b = window.W.Box(new(part)); if (b.Width > 0) a.Hover(b.X + b.Width / 2, b.Y + b.Height / 2); });
        ClickOn(WorldMapSpot.RewardNext);
        ClickOn(WorldMapSpot.RewardNext);
        ClickOn(WorldMapSpot.RewardPrev);
        ClickOn(WorldMapSpot.MissionToggle);
        Lines("the goals");
        ClickOn(WorldMapSpot.MissionToggle);
        Lines("the details");
        ClickOn(WorldMapSpot.Fortress);
        ClickOn(WorldMapSpot.Fortress);
        for (int i = 1; i < window.W.Islands; i++) ClickOn(WorldMapSpot.Island, i);
        ClickOn(WorldMapSpot.World);
        ClickOn(WorldMapSpot.Island, 0);
        Step("the world without a tab", a => { a.C.OnCallback("onChangeWorld", new object[] { 104 }); a.Drain(); a.Said.Clear(); });
        ClickOn(WorldMapSpot.World);

        Step("search", a => { a.C.SetPendingSearch("he"); a.Pass(20); a.Said.Clear(); });
        Lines("the finds");
        Step("the wheel over the list", a => { a.Move(1400, 500); for (int i = 0; i < 3; i++) a.P.Wheel(-1); a.Pass(20); });
        Lines("the finds three rows on");
        ClickOn(WorldMapSpot.Row, 6);
        Step("close", a => a.Click(WorldMapWindow.CloseX + 13, WorldMapWindow.CloseY + 13));
        Assert.That(window.P.RT.Errors, Is.Empty);
        Assert.That(bad, Is.Empty, bad.Count + " steps differ\n" + string.Join("\n", bad.Take(60)));
    }

    [Test]
    [GameData]
    public void TheWindowPansAndZoomsAsTheMovieDoes()
    {
        var (movie, window) = Both();
        void Step(string what, Action<Atlas> act)
        {
            act(movie); act(window);
            var (m, w) = (movie.View(), window.View());
            Assert.That((w.X, w.Y, w.Scale), Is.EqualTo((m.X, m.Y, m.Scale)).Using<(double X, double Y, double S)>((a, b) => Math.Abs(a.X - b.X) < 0.1 && Math.Abs(a.Y - b.Y) < 0.1 && Math.Abs(a.S - b.S) < 1e-6), what);
        }
        void Drag(Atlas a, double fx, double fy, double dx, double dy)
        {
            a.Move(fx, fy); a.P.MouseButton(true); a.Pass(1);
            for (int i = 1; i <= 10; i++) a.To(fx + dx * i / 10, fy + dy * i / 10);
            a.P.MouseButton(false); a.Pass(4);
        }
        Step("open", _ => { });
        Step("a drag", a => Drag(a, 900, 600, 60, 40));
        Step("a drag back", a => Drag(a, 700, 500, -180, -90));
        foreach (int notches in new[] { -1, -3, 2, -8, 5, 9 })
            Step($"{notches} notches", a => { a.Move(500, 700); for (int i = 0; i < Math.Abs(notches); i++) a.P.Wheel(Math.Sign(notches)); a.Pass(30); });
        // to each corner, where both stop
        foreach (var (dx, dy) in new[] { (900, 0), (-900, 0), (0, 600), (0, -600) })
            for (int i = 0; i < 6; i++) Step($"to the edge {dx},{dy} {i}", a => Drag(a, dx > 0 ? 300 : 1230, dy > 0 ? 250 : 960, dx, dy));
    }

    // ---- the taxi: one press is one question, one yes is one ride

    /// <summary>The window of a character with money in taxi mode, and the place of a station it can ride to from here.</summary>
    static (TaxiRig Rig, Atlas Map, WorldMapHit Station) AtAStation()
    {
        var rig = new TaxiRig();
        var a = Atlas.Open(true, c =>
        {
            Travelled(c);
            c.HasPlayer = () => true;
            c.CanEnterState = _ => true;
            c.StationNear = () => true;
            c.Mesos = () => rig.Mesos;
            c.ShowBox = rig.Boxes.Add;
            c.StartTaxiCall = rig.Started.Add;
            c.PlayerStateId = () => rig.Started.Count > 0 ? 0x25 : 0;
            c.RideeData = () => (true, 0, false);
            c.SendPacket = rig.Sent.Add;
            c.SystemNotice = rig.Notices.Add;
            c.FoundTaxis = meta.TaxiStations.Keys.Select(k => (uint)k).ToHashSet();
            MessageBoxData.CommonByKey = new Ms2.Formats.World.GameStrings(packs, "en").Common();
            c.SetTaxiMode(1);
        });
        rig.C = a.C;
        var (w, at) = (a.W, -1);
        for (int i = 0; i < w.Fields.Count && at < 0; i++) if (w.Fields[i].Has(MapMark.Taxi) && w.Fields[i].Taxi == "active" && w.Fields[i].Field != Tria && w.Fields[i].TaxiCost.Length > 0) at = i;
        Assert.That(at, Is.Not.Negative, "a station");
        return (rig, a, new(WorldMapSpot.Map, at, MapMark.Taxi));
    }

    static (double X, double Y) Bring(Atlas a, WorldMapHit h)
    {
        var f = a.W.FieldOf(h);
        var (place, area) = (WorldMapMarks.Place(f, h.Mark), WorldMapMarks.Area(f, h.Mark));
        var (mx, my) = (f.X + place.X + area.X + area.Width / 2, f.Y + place.Y + area.Y + area.Height / 2);
        a.W.View.Centre(mx, my);
        var at = a.W.View.WindowPoint(mx, my);
        if (h.Mark == MapMark.AirTaxi)
        {
            // it comes with the mouse on the field
            var on = a.W.View.WindowPoint(f.X + f.Width / 2, f.Y + f.Height / 2);
            a.Move(on.X, on.Y); a.Pass(1); a.Move(at.X, at.Y); a.Pass(1);
        }
        Assert.That(a.W.HitTest(at.X, at.Y), Is.EqualTo(h), "nothing lies over the station's sign");
        return at;
    }

    [Test]
    [GameData]
    public void APressOnAStationAsksOnceAndYesRidesOnce()
    {
        var (rig, a, station) = AtAStation();
        var (x, y) = Bring(a, station);
        a.Click(x, y, 2);
        a.Press(30);
        Assert.That(rig.Boxes, Has.Count.EqualTo(1), "the second press of a double click asks nothing more");
        Assert.That((rig.Boxes[0].Type, rig.Boxes[0].Extra), Is.EqualTo((1, "onTaxi")), "a yes / no box with the fare");
        Assert.That((rig.Started.Count, rig.Sent.Count), Is.EqualTo((0, 0)), "nothing goes out before the answer");
        a.C.OnMessageBox(null, 1, "onTaxi");
        Assert.That((rig.Started.Count, rig.Sent.Count), Is.EqualTo((0, 0)), "no");
        a.Click(x, y);
        Assert.That(rig.Boxes, Has.Count.EqualTo(2), "asked again");
        a.C.OnMessageBox(null, 0, "onTaxi");
        Assert.That(rig.Started, Is.EqualTo(new[] { (int)a.W.FieldOf(station).Field }), "yes");
        a.C.OnMessageBox(null, 0, "onTaxi");
        Assert.That(rig.Started, Has.Count.EqualTo(1), "a second yes of the same moment");
        a.Pass(60);      // the window fades out first
        Assert.That(a.C.IsClosed, Is.True, "the map closes with the ride");
    }

    [Test]
    [GameData]
    public void ADragThatBeginsOnAStationAsksNothing()
    {
        var (rig, a, station) = AtAStation();
        var (x, y) = Bring(a, station);
        a.Move(x, y); a.P.MouseButton(true); a.Pass(1);
        a.To(x + 30, y); a.To(x, y);
        a.P.MouseButton(false); a.Pass(4);
        Assert.That(rig.Boxes, Is.Empty);
        Assert.That(a.Said.Where(s => s.StartsWith("on")), Is.Empty);
    }

    /// <summary>A stage smaller than the window: the interface at 150 and 200 % of a full HD screen, at 150 % of 2560x1440, and one that
    /// is too narrow alone. The window is whole on it, its parts take the mouse where they are drawn, and it comes back to its size.</summary>
    [GameData]
    [TestCase(1280, 720)]
    [TestCase(960, 540)]
    [TestCase(2560 / 1.5, 960)]
    [TestCase(1200, 1080)]
    [TestCase(1920, 1080)]
    public void ASmallStageHoldsTheWholeWindow(double width, double height)
    {
        void Whole(Atlas a, string when)
        {
            var (l, t) = a.Entity.LocalToGlobal(0, -10);
            var (r, b) = a.Entity.LocalToGlobal(WorldMapWindow.Width, WorldMapWindow.Height);
            Assert.That(l >= 0 && t >= 0 && r <= a.P.StageW && b <= a.P.StageH, Is.True, $"{when}: {l:F1},{t:F1} to {r:F1},{b:F1} on {a.P.StageW}x{a.P.StageH}");
        }
        void Size(Atlas a, double w, double h) { (double ow, double oh) = (a.P.StageW, a.P.StageH); (a.P.StageW, a.P.StageH) = (w, h); a.C.Resize(ow, oh, w, h); a.Pass(2); }

        var a = Atlas.Open(true, null, width: width, height: height);
        bool fits = width >= WorldMapWindow.Width + 8 && height >= WorldMapWindow.Height + 19;
        Assert.That(a.W.Fit, fits ? Is.EqualTo(1) : Is.LessThan(1));
        Whole(a, "opened");
        var (x, y, w, h) = a.W.Box(new WorldMapHit(WorldMapSpot.Settings));
        a.Hover(x + w / 2, y + h / 2); a.Pass(40);
        Assert.That(a.W.Hover.Part, Is.EqualTo(WorldMapSpot.Settings));

        a.Entity.x = a.Entity.y = 5000;
        a.C.Layout(width, height);
        if (!fits) Whole(a, "left at a corner");
        Size(a, 1920, 1080);
        Assert.That(a.W.Fit, Is.EqualTo(1));
        Whole(a, "on the larger stage");
        Size(a, 1280, 720);
        Whole(a, "on the smaller stage");
        a.Click(WorldMapWindow.CloseX + 14, WorldMapWindow.CloseY + 14);
        Assert.That(a.C.IsClosed, Is.True, "its close button is where it is drawn");
    }

    /// <summary>The map goes on with the mouse beside the window, and its cursor stays over whatever else lies there.</summary>
    [Test]
    [GameData]
    public void ADragGoesOnBesideTheWindowWithItsCursor()
    {
        Atlas a = Atlas.Open(true, Travelled), other = Atlas.Open(true, Travelled);
        Assert.That((a.H.Cursor, other.H.Cursor), Is.Not.EqualTo(((CursorDelegate)null, (CursorDelegate)null)));
        a.Move(700, 600);
        a.P.MouseButton(true); a.Pass(1);
        a.To(760, 620);
        Assert.That((a.W.View.Dragging, CursorDelegate.Current), Is.EqualTo((true, CursorDelegate.Move)));
        double x = a.W.View.X;
        a.P.MouseMove(-40, -30); a.Pass(1);
        Assert.That(a.W.View.Dragging, Is.True, "beside the window");
        Assert.That(a.W.View.X, Is.Not.EqualTo(x));
        other.Move(WorldMapWindow.TabX + 20, WorldMapWindow.TabY + 10); other.Move(700, 600);
        Assert.That(CursorDelegate.Current, Is.EqualTo(CursorDelegate.Move), "another window under the mouse");
        a.P.MouseButton(false); a.Pass(1);
        Assert.That((a.W.View.Dragging, CursorDelegate.Current), Is.EqualTo((false, CursorDelegate.Hand)));
        // a window that goes during a drag gives the cursor back
        a.Move(700, 600);
        a.P.MouseButton(true); a.Pass(1);
        a.To(760, 620);
        Assert.That(CursorDelegate.Current, Is.EqualTo(CursorDelegate.Move));
        a.Native.Reset();
        Assert.That((a.W.View.Dragging, CursorDelegate.Current), Is.EqualTo((false, CursorDelegate.Hand)));
    }

    /// <summary>Every kind of event tag, with words shorter and longer than its picture, on every size of field; one without words, or of a
    /// kind the movie has no picture of, lights its field only.</summary>
    [Test]
    [GameData]
    public void AnEventsTagStandsWhereTheMoviesDoes()
    {
        var a = Atlas.Open(false, Travelled);
        var tiles = table.WorldTiles(102);
        foreach (int size in new[] { 1, 2, 3, 4 })
            foreach (string kind in WorldMapMarks.EventLooks.Keys.Append("other"))
                foreach (string words in new[] { "S", "World Raid - Mushking and more", "" })
                {
                    var o = a.C.TileObject(tiles.First(t => t.Size == size));
                    (o["eventField"], o["eventIcon"], o["eventStr"], o["eventTagOffsetX"], o["eventTagOffsetY"], o["eventTagScale"]) = (1, kind, words, -20, 13, 1.3);
                    a.H.Invoke("clearMapTile"); a.H.Invoke("selectWorld", 102); a.H.Invoke("makeDisplayTile", 300); a.H.Invoke("setInitalRadioBtn", 0); a.H.Invoke("setVisibleRadioGroup", 0);
                    a.H.Invoke("precalculateSize", -30, 30, -80, 10); a.H.Invoke("createMap", o); a.H.Invoke("setVisibleRadioGroup", 1); a.H.Invoke("onTileComplete"); a.Pass(2);
                    AsDisplayObject tag = null;
                    void Walk(AsDisplayObject d) { if ((d.Class?.Name.ToString() ?? "").Contains("eventtag")) tag ??= d; if (d is AsContainer c) foreach (var k in c.Children.ToArray()) Walk(k); }
                    Walk(a.Entity);
                    var f = MapField.Read(o);
                    Assert.That(f.EventLit, Is.True);
                    Assert.That(f.Event != null, Is.EqualTo(tag != null), $"{size} {kind} '{words}'");
                    if (tag == null) continue;
                    object inside = a.H.Get(tag, "instance"), field = a.H.Get(inside, "textField");
                    var (x, y, band) = WorldMapMarks.EventPlace(f, Rt.ToNumber(a.H.Get(field, "textWidth")));
                    Assert.That((x, y), Is.EqualTo((tag.x, tag.y)).Within(0.06), $"{size} {kind} '{words}'");
                    Assert.That(band, Is.EqualTo(Rt.ToNumber(a.H.Get(a.H.Get(inside, "bg"), "width"))).Within(0.06));
                    Assert.That(f.EventScale, Is.EqualTo(tag.scaleX).Within(1e-6));
                }
    }

    /// <summary>Which of a field's two pictures shows, and whether its event has a tag, for every mix of seen, goals and view of the goals.</summary>
    [Test]
    [GameData]
    public void AFieldHasThePictureTheMovieGivesIt()
    {
        var a = Atlas.Open(false, Travelled);
        var plain = table.WorldTiles(102).First(t => t.Size == 2);
        var wrong = new List<string>();
        foreach (int type in new[] { 0, 3 })
            foreach (bool ground in new[] { true, false })
                foreach (bool seen in new[] { true, false })
                    foreach (int done in new[] { -1, 0, 1, 3 })
                        foreach (bool goals in new[] { false, true })
                        {
                            if (type == 3 && done >= 0) continue;       // no cloud has goals
                            var o = a.C.TileObject(plain);
                            (o["tileType"], o["publicField"], o["sealed"], o["missionMode"]) = (type, ground, !seen, goals ? 1 : 0);
                            o["fieldMission"] = new Dictionary<string, object> { ["total"] = done < 0 ? 0u : 3u, ["clear"] = Math.Max(done, 0), ["tooltip"] = "x" };
                            (o["eventField"], o["eventIcon"], o["eventStr"], o["eventTagOffsetX"], o["eventTagOffsetY"], o["eventTagScale"]) = (1, "event", "x", 0, 0, 1.0);
                            a.H.Invoke("clearMapTile"); a.H.Invoke("selectWorld", 102); a.H.Invoke("makeDisplayTile", 300); a.H.Invoke("setInitalRadioBtn", 0); a.H.Invoke("setVisibleRadioGroup", 1);
                            a.H.Invoke("precalculateSize", -30, 30, -80, 10); a.H.Invoke("createMap", o); a.H.Invoke("setVisibleRadioGroup", 1); a.H.Invoke("onTileComplete"); a.Pass(12);
                            var shown = new List<string>();
                            bool tag = false;
                            void Walk(AsDisplayObject d)
                            {
                                if (!d.IsVisible) return;
                                if (d is AsBitmap { bitmapData.Source: string url } && url.Contains("worldmap", StringComparison.OrdinalIgnoreCase)) shown.Add(url[(url.LastIndexOf('/') + 1)..].ToLowerInvariant());
                                tag |= (d.Class?.Name.ToString() ?? "").Contains("eventtag");
                                if (d is AsContainer c) foreach (var k in c.Children.ToArray()) Walk(k);
                            }
                            Walk(a.Entity);
                            var f = MapField.Read(o);
                            string mine = f.Image[(f.Image.LastIndexOf('/') + 1)..].ToLowerInvariant();
                            if (string.Join(" ", shown) != mine || tag != f.Has(MapMark.Event))
                                wrong.Add($"type {type} ground {ground} seen {seen} done {done} goals {goals}: movie '{string.Join(" ", shown)}' tag {tag}, window '{mine}' tag {f.Has(MapMark.Event)}");
                        }
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
    }

    /// <summary>The same pictures as the movie's in each world, the goals shown there or shown already when it opens.</summary>
    [Test]
    [GameData]
    public void TheGoalsColourTheWorldsAsTheMovieDoes()
    {
        var (movie, window) = Both();
        var wrong = new List<string>();
        static string File(string url) => url[(url.LastIndexOfAny(new[] { '/', '\\' }) + 1)..].ToLowerInvariant();
        void Compare(string when)
        {
            var theirs = new List<string>();
            void Walk(AsDisplayObject d)
            {
                if (!d.IsVisible) return;
                if (d is AsBitmap { bitmapData.Source: string url } && url.Contains("map/worldmap", StringComparison.OrdinalIgnoreCase)) theirs.Add(File(url));
                if (d is AsContainer c) foreach (var k in c.Children) Walk(k);
            }
            Walk(movie.Entity);
            var ours = window.W.Fields.Where(f => f.Image.Length > 0).Select(f => (Name: File(f.Image), What: $"scenery {f.Scenery} cloud {f.Cloud} stars {f.StarsDone}/{f.Stars} sealed {f.Sealed}")).ToList();
            var left = theirs.ToList();
            foreach (var g in ours.Where(f => !left.Remove(f.Name)).GroupBy(f => f.What)) wrong.Add($"{when}: {g.Count()} of ours not in the movie: {g.Key} e.g. {g.First().Name}");
            foreach (string l in left.Take(4)) wrong.Add($"{when}: only in the movie: {l} ({left.Count})");
        }
        void Toggle() { var b = window.W.Box(new(WorldMapSpot.MissionToggle)); foreach (var a in new[] { movie, window }) { a.Click(b.X + b.Width / 2, b.Y + b.Height / 2); a.Drain(); } }
        void World(int id) { foreach (var a in new[] { movie, window }) { a.C.OnCallback("onChangeWorld", new object[] { id }); a.Drain(); } }
        Compare("open");
        foreach (int id in new[] { 102, 103, 105, 104 })
        {
            World(id); Compare($"{id}");
            Toggle(); Compare($"{id} switched to its goals");
            World(id == 105 ? 102 : 105); Compare($"another world after {id} with the goals on");
            World(id); Compare($"{id} opened with the goals on");
            Toggle(); Compare($"{id} switched back");
        }
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
    }

    /// <summary>The clouds of a world sink and rise all together, as the movie's do.</summary>
    [Test]
    [GameData]
    public void TheCloudsFloatAsTheMoviesDo()
    {
        var a = Atlas.Open(false, Travelled);
        a.C.OnWorldmap(Signs()); a.Drain();
        a.C.OnCallback("onChangeWorld", new object[] { 105 }); a.Drain();
        var clouds = ((AsContainer)a.H.Get(a.Entity, "m_cloud")).Children.OfType<AsContainer>().First(c => c.Children.Count() > 3);
        Assert.That(clouds.Children.Count(), Is.EqualTo(a.C.Table.WorldTiles(105).Count(t => t.TileType == 3)));
        const int Round = WorldMapMarks.CloudDown + WorldMapMarks.CloudUp;
        var seen = new double[2 * Round];
        for (int i = 0; i < seen.Length; i++) { seen[i] = clouds.y; a.Pass(1); }
        // the frame in the middle of the frames that stand highest begins the round
        int top = Enumerable.Range(1, Round).MinBy(i => seen[i] + seen[i - 1] + seen[i + 1]);
        for (int i = 0; i < Round; i++) Assert.That(WorldMapMarks.CloudY(i), Is.EqualTo(seen[top + i]).Within(0.3), "frame " + i);
        Assert.That(clouds.x, Is.Zero);
    }

    /// <summary>The speed the player scrolls lists with is for the list: over the map a notch stays one step.</summary>
    [Test]
    [GameData]
    public void ANotchOverTheMapIsOneStepAtEveryScrollSpeed()
    {
        var a = Atlas.Open(true, Travelled);
        a.Move(700, 600);
        int step = a.W.View.Step;
        Assert.That(UiScrollPolicy.DispatchWheel(a.P, -1, 5), Is.EqualTo(1));
        Assert.That(a.W.View.Step, Is.EqualTo(step - 1));
        a.Pass(60);
        Assert.That(a.W.View.Gliding, Is.False);
        a.Move(WorldMapWindow.ListX + 60, WorldMapWindow.ListY + 60);
        Assert.That(UiScrollPolicy.DispatchWheel(a.P, -1, 5), Is.EqualTo(5), "the list");
    }

    /// <summary>The map moves with the mouse held, glides after a notch, flies its birds and rests, all without a byte for the collector.</summary>
    [Test]
    [GameData]
    public void ADragAZoomAndARestAllocateNothing()
    {
        var a = Atlas.Open(true, Travelled);
        var w = a.W;
        long Bytes(int times, Action<int> act)
        {
            for (int i = 0; i < 40; i++) act(i);
            // the run goes on from where it was (the mouse, the zoom, the clock): cut into 5 parts of the same calls, not run again
            return Alloc.LeastOfParts(5, k => { for (int i = k * times / 5; i < (k + 1) * times / 5; i++) act(i); });
        }
        w.MouseMove(700, 600); w.MouseDown(700, 600);
        long drag = Bytes(400, i => { w.MouseMove(700 + i % 80 * 2, 600 + i % 50); w.TakeDirty(); w.Advance(1 / 60.0); });
        Assert.That(w.View.Dragging, Is.True);
        w.MouseUp(700, 600, false);
        long zoom = Bytes(400, i => { if (i % 20 == 0) w.Wheel(700, 600, i / 20 % 4 < 2 ? 1 : -1); w.Advance(1 / 60.0); w.TakeDirty(); });
        long rest = Bytes(600, _ => { a.Native.Advance(1 / 60.0); w.TakeDirty(); });
        Assert.That((drag, zoom, rest), Is.EqualTo((0L, 0L, 0L)), "bytes of 400 moves, 400 frames of zooming and 600 at rest");
    }

    /// <summary>Which picture each field shows, in the details and among the goals, against the pictures the movie loads.</summary>
    [Test]
    [GameData]
    public void TheFieldsShowTheMoviesPicturesAmongTheGoalsToo()
    {
        Packs();
        var fields = table.WorldTiles(102).Select(t => t.FieldId).ToArray();
        var (movie, window) = Both(c =>
        {
            Travelled(c);
            dynamic rig = c.MissionState;
            // of three fields one has no goal done, one its first, one all
            for (int i = 0; i < fields.Length; i++)
                foreach (int id in c.Missions.QuestIds((int)fields[i]).Take(i % 3 == 2 ? int.MaxValue : i % 3)) rig.Start(id, true);
        });
        string Plain(string url) => url[(url.LastIndexOf('/') + 1)..].ToLowerInvariant();
        List<string> Movies()
        {
            var urls = new List<string>();
            void Walk(AsDisplayObject d)
            {
                if (!d.IsVisible) return;
                if (d is AsBitmap { bitmapData.Source: string url } && url.Contains("worldmap", StringComparison.OrdinalIgnoreCase)) urls.Add(Plain(url));
                if (d is AsContainer k) foreach (var q in k.Children) Walk(q);
            }
            Walk(movie.Entity);
            return urls.Order().ToList();
        }
        List<string> Windows() => window.W.Fields.Concat(window.W.Flying).Where(f => f.Image.Length > 0).Select(f => Plain(f.Image)).Order().ToList();
        var details = Movies();
        Assert.That(Windows(), Is.EqualTo(details), "the details");
        var b = window.W.Box(new(WorldMapSpot.MissionToggle));
        foreach (var a in new[] { movie, window }) { a.Click(b.X + b.Width / 2, b.Y + b.Height / 2); a.Drain(); }
        var goals = Movies();
        Assert.That(goals, Is.Not.EqualTo(details));
        Assert.That(Windows(), Is.EqualTo(goals), "the goals");
        foreach (var a in new[] { movie, window }) { a.Click(b.X + b.Width / 2, b.Y + b.Height / 2); a.Drain(); }
        Assert.That(Windows(), Is.EqualTo(details), "back to the details");
    }

    [Test]
    [GameData]
    public void TheSignOfTheAirTaxiAsksForItOnce()
    {
        var a = Atlas.Open(true, Travelled);
        int at = Enumerable.Range(0, a.W.Fields.Count).First(i => a.W.Fields[i] is { Scenery: false, Sealed: false } f && f.Field != Tria && f.Has(MapMark.AirTaxi));
        var (x, y) = Bring(a, new(WorldMapSpot.Map, at, MapMark.AirTaxi));
        a.Click(x, y);
        string ask = $"oncashtaxi({a.W.Fields[at].Field})";
        Assert.That(a.Said.Count(s => s == ask), Is.EqualTo(1));
        a.Said.Clear();
        a.Press(1); a.Press(4);
        Assert.That(a.Said.Count(s => s == ask), Is.LessThanOrEqualTo(2), "two presses are two presses, not a third for the double click");
    }
}
