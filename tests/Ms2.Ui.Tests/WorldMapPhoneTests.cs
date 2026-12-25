using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using Ms2.Ui.WorldMap;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The world map laid out for fingers (<see cref="PhoneMapWindow"/>) over its own controller, on the player's data.</summary>
public partial class WorldMapTests
{
    sealed class Page
    {
        public readonly WorldMapController C;
        public readonly PhoneMapWindow W;
        public readonly UiHost H;
        public readonly List<string> Sent = new();
        public double Now;
        public int Wakes;
        readonly PhoneMapHost host;

        public Page(Action<WorldMapController> setup = null, PhoneScreen? screen = null, double text = 1, bool goals = false, string language = "en")
        {
            Packs();
            C = new WorldMapController { Table = table, Meta = meta, FieldId = (int)Tria, PlayerName = "Tester", PlayerLevel = 45, JobGroupId = 50, VisitedFields = new[] { Tria }, Npcs = npcs, Rooms = rooms };
            if (language != "en") C.Table = TableIn(language);
            (setup ?? Travelled)(C);
            if (goals) C.SetFieldMissionMode();
            W = new PhoneMapWindow(new PhoneKit(new PhoneMetrics(screen ?? PhonePartsTests.Phone, PhoneMapWindow.LayoutWidth, text), new PhonePartsTests.Letters())) { Clock = () => Now };
            host = new PhoneMapHost(C, W);
            (host.Player.StageW, host.Player.StageH) = (1920, 1080);
            var words = WordsIn(language);
            host.Player.Translate = k => words.GetValueOrDefault(k, k);
            H = new UiHost(host.Player, C, HudShapedModel(50, 45));
            Assert.That(H.Load(), Is.True);
            var report = W.Map.Report;
            W.Map.Report = (name, args) => { Sent.Add(name.ToLowerInvariant() + "(" + string.Join(",", args) + ")"); report(name, args); };
            W.Changed = () => Wakes++;
            C.OnWorldmap(Signs());
            Pass(40);
            Drawn();
        }

        public void Pass(int ticks)
        {
            for (int i = 0; i < ticks; i++) { C.Process(); host.Player.Tick(); if (host.Running) host.Advance(1.0 / 60); }
        }

        /// <summary>The areas to draw since the last time, and the map when it is to be drawn.</summary>
        public string Drawn()
        {
            W.Settle();
            string s = string.Join(" ", W.Areas.Where(a => a.Dirty).Select(a => a.Name).Append(W.TakeDirty() != 0 ? "the map" : "").Where(n => n != ""));
            foreach (var a in W.Areas) { a.Dirty = a.Reframed = false; a.ChangedSlots.Clear(); }
            Wakes = 0;
            return s;
        }

        public void Tap(double x, double y) { W.MouseDown(x, y); W.MouseUp(x, y, false); Now++; W.Settle(); }

        /// <summary>The middle of a part on the screen.</summary>
        public (double X, double Y) At(PhoneArea area, string name)
        {
            W.Settle();
            var p = area.Find(name);
            Assert.That(p, Is.Not.Null, $"{name} is there, among {string.Join(", ", area.Parts.Concat(area.List?.Parts ?? new()).Select(q => q.Name))}");
            var b = area.Parts.Contains(p) ? p.Box : p.Box.Moved(area.List.View.X, area.List.View.Y - area.List.Scroll.Offset);
            return (b.X + b.W / 2.0, b.Y + b.H / 2.0);
        }
        public void Tap(PhoneArea area, string name) { var (x, y) = At(area, name); Tap(x, y); }
        public PhoneArea Foot => W.Areas.First(a => a.Name == "choices");
        public string Take() { string s = string.Join(" ", Sent); Sent.Clear(); return s; }

        /// <summary>Brings a field to the middle of what is free and gives its place there.</summary>
        public (double X, double Y) Bring(MapField f)
        {
            W.View.Show(f.X + f.Width / 2, f.Y + f.Height * 0.4);
            return W.View.WindowPoint(f.X + f.Width / 2, f.Y + f.Height * 0.4);
        }
        public MapField Free(Func<MapField, bool> which)
        {
            foreach (var f in W.Map.Fields)
                if (!f.Scenery && which(f) && Bring(f) is var (x, y) && W.MapBox.Has(x, y) && W.Pick(x, y) == f) return f;
            Assert.Fail("no such field stands free");
            return null;
        }
        public bool PanelOpen => !W.Details.Hidden;
    }

    static (TaxiRig Rig, Page Page) PageAtAStation()
    {
        var rig = new TaxiRig();
        var p = new Page(c =>
        {
            Travelled(c);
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
        rig.C = p.C;
        return (rig, p);
    }

    [Test]
    [GameData]
    public void ATapOnAStationOnlyExplainsAndItsButtonAsksOnce()
    {
        var (rig, p) = PageAtAStation();
        Assert.That(p.PanelOpen, Is.False, "the own field's details do not cover the map");
        var station = p.Free(f => f.Has(MapMark.Taxi) && f.Taxi == "active" && f.Field != Tria && f.TaxiCost.Length > 0);
        var (x, y) = p.Bring(station);
        p.Tap(x, y);
        Assert.That((p.PanelOpen, rig.Boxes.Count, rig.Started.Count, rig.Sent.Count), Is.EqualTo((true, 0, 0, 0)), "a tap explains");
        Assert.That(p.W.Details.Find("taxi").Label, Does.Contain(PhoneMarkup.Text(station.TaxiCost)), "the button says the fare");
        var (bx, by) = p.At(p.W.Details, "taxi");
        p.W.MouseDown(bx, by); p.W.MouseUp(bx, by, false);
        p.W.MouseDown(bx, by); p.W.MouseUp(bx, by, false);      // the second tap of a hasty finger
        p.Now++;
        Assert.That(rig.Boxes, Has.Count.EqualTo(1));
        Assert.That((rig.Boxes[0].Type, rig.Boxes[0].Extra, rig.Started.Count, rig.Sent.Count), Is.EqualTo((1, "onTaxi", 0, 0)));
        p.C.OnMessageBox(null, 1, "onTaxi");
        Assert.That((rig.Started.Count, rig.Sent.Count), Is.EqualTo((0, 0)), "no");
        p.Tap(p.W.Details, "taxi");
        p.C.OnMessageBox(null, 0, "onTaxi");
        p.C.OnMessageBox(null, 0, "onTaxi");
        Assert.That(rig.Started, Is.EqualTo(new[] { (int)station.Field }), "one ride for a yes, also for two");
    }

    /// <summary>The same page laid out again (other safe edges, the screen keyboard, another size) shows the field its panel told of. The
    /// player pressed nothing, so it neither opens the field's dungeon room nor asks the mission attack's question again.</summary>
    [Test]
    [GameData]
    public void ThePageLaidOutAgainRepeatsNoTap()
    {
        var rooms = new List<uint>();
        var boxes = new List<MessageBoxData>();
        uint target = 0;
        void Setup(WorldMapController c)
        {
            Travelled(c);
            c.OpenRoomDialog = rooms.Add;
            c.ShowBox = boxes.Add;
            c.OpenValue = "missionAttack";
            c.IsMissionAttackField = id => id == target;
            c.RemainingMissionAttackCount = () => 3;
        }
        var first = new Page(Setup);
        var room = first.W.Map.Fields.FirstOrDefault(f => !f.Scenery && table.FindTile(f.Field) is { Dungeon: not 0 });
        var plain = first.W.Map.Fields.First(f => !f.Scenery && f.Field != Tria && table.FindTile(f.Field) is { Dungeon: 0 });
        foreach (var field in new[] { room, plain }.Where(f => f != null))
        {
            target = field == plain ? field.Field : 0;
            var p = new Page(Setup);
            p.W.Map.PickField(p.W.Map.Fields.First(f => f.Field == field.Field), MapMark.None);
            Assert.That((rooms.Count, boxes.Count, p.PanelOpen), Is.EqualTo((field == room ? 1 : 0, field == plain ? 1 : 0, true)), "the tap itself");
            rooms.Clear(); boxes.Clear();
            p.W.Settle();
            var again = new Page(Setup);
            again.C.ChooseAgain(p.W.Shown.Field, true);
            again.W.Shown = p.W.Shown;
            again.W.Settle();
            Assert.That((rooms.Count, boxes.Count), Is.EqualTo((0, 0)), "nothing is asked or opened again");
            Assert.That((again.PanelOpen, again.W.Shown.Field, again.C.SelectedField), Is.EqualTo((true, field.Field, field.Field)), "the panel tells of the same field, a question's yes goes there");
            Assert.That(again.W.Details.Parts.Concat(again.W.Details.List?.Parts ?? new()).Select(q => q.Label), Is.EqualTo(p.W.Details.Parts.Concat(p.W.Details.List?.Parts ?? new()).Select(q => q.Label)), "with the same lines");
        }
    }

    [Test]
    [GameData]
    public void TheWayBackLeavesTheMenuTheSearchAndThePanelBeforeTheMap()
    {
        var p = new Page();
        var (x, y) = p.Bring(p.Free(f => f.Field != Tria));
        p.Tap(x, y);
        p.Tap(p.W.Bar, "open search");
        p.W.Map.SearchText = "he";
        p.Tap(p.Foot, "mode");
        Assert.That((p.PanelOpen, p.W.SearchOpen, p.W.PopupName), Is.EqualTo((true, true, "modes")));
        Assert.That(p.C.EscapeKey(), Is.True);
        Assert.That((p.PanelOpen, p.W.SearchOpen, p.W.PopupName), Is.EqualTo((true, true, (string)null)), "the menu first");
        Assert.That(p.C.EscapeKey(), Is.True);
        Assert.That((p.PanelOpen, p.W.SearchOpen), Is.EqualTo((true, false)), "then the search");
        Assert.That(p.C.EscapeKey(), Is.True);
        Assert.That((p.PanelOpen, p.C.IsClosed), Is.EqualTo((false, false)), "then the panel");
        p.Take();
        p.W.Back();
        Assert.That(p.Sent, Is.Empty);
        p.Pass(120);
        Assert.That(p.C.IsClosed, Is.True, "then the map");
    }

    [Test]
    [GameData]
    public void AFingerDragsTheMapToItsEdgesAndTapsNothing()
    {
        var p = new Page();
        var v = p.W.View;
        var f = p.Free(f => f.Field != Tria);
        var (x, y) = p.Bring(f);
        p.Take();
        var (fromX, fromY) = (v.X, v.Y);
        p.W.MouseDown(x, y);
        p.W.MouseMove(x + 60, y); p.W.MouseMove(x + 90, y + 40);
        Assert.That(v.Dragging, Is.True);
        double slip = v.X - fromX;
        p.W.MouseMove(x + 100, y + 55);
        Assert.That((v.X - fromX - slip, v.Y - fromY > 0), Is.EqualTo((10.0, true)), "the map goes with the finger");
        // far over the edge and back: the map waits at its edge and leaves it when the finger is back
        p.W.MouseMove(x + 90000, y);
        double edge = v.X;
        p.W.MouseMove(x + 90010, y);
        Assert.That(v.X, Is.EqualTo(edge), "it stops there");
        double left = p.W.Map.Fields.Min(k => v.WindowPoint(k.X, k.Y).X);
        Assert.That(left, Is.EqualTo(p.W.MapBox.X + 2 * p.W.M.Gap).Within(1), "with its first field beside the edge");
        p.W.MouseUp(x, y, false);
        Assert.That((v.Dragging, p.PanelOpen, p.Take()), Is.EqualTo((false, false, "")), "a drag that ends where it began is no tap");
    }

    [Test]
    [GameData]
    public void TwoFingersScaleTheMapAroundWhatIsBetweenThem()
    {
        var p = new Page();
        var v = p.W.View;
        var box = p.W.MapBox;
        p.Bring(p.Free(f => f.Field == Tria));
        double mx = box.X + box.W / 2.0, my = box.Y + box.H / 2.0;
        p.W.MouseDown(mx - 300, my);
        Assert.That(p.W.PinchBegin(mx - 300, my, mx + 300, my), Is.True);
        var under = v.MapPoint(mx, my);
        double scale = v.Scale;
        p.W.Pinch(mx - 210, my, mx + 210, my);
        Assert.That(v.Scale, Is.EqualTo(scale * 0.7).Within(1e-9), "as far as the fingers");
        var now = v.WindowPoint(under.X, under.Y);
        Assert.That((now.X, now.Y), Is.EqualTo((mx, my)).Using<(double X, double Y)>((a, b) => Math.Abs(a.X - b.X) < 1 && Math.Abs(a.Y - b.Y) < 1));
        p.W.Pinch(mx - 1500, my, mx + 1500, my);
        double most = v.Scale;
        Assert.That(50 * most, Is.EqualTo(p.W.M.Tap).Within(1), "at the largest scale the smallest field is as high as a finger needs");
        p.W.Pinch(mx - 1510, my, mx + 1510, my);
        Assert.That(v.Scale, Is.EqualTo(most));
        p.W.Pinch(mx - 300, my, mx + 300, my);
        var (stoodX, stoodY) = (v.X, v.Y);
        p.W.PinchEnd((mx + 300, my));
        Assert.That((v.X, v.Y), Is.EqualTo((stoodX, stoodY)), "no jump when a finger leaves");
        p.W.MouseMove(mx + 290, my);
        Assert.That(v.X, Is.EqualTo(stoodX - 10).Within(1e-6), "the other one goes on dragging");
        p.W.MouseUp(mx + 290, my, false);
        Assert.That((v.Dragging, p.PanelOpen, p.Take()), Is.EqualTo((false, false, "")));
        p.Tap(p.Foot, "mode");
        Assert.That(p.W.PinchBegin(mx - 300, my, mx + 300, my), Is.False, "not under a menu");
    }

    [Test]
    [GameData]
    public void TheGoalsShowInThePanelAndGoWithIt()
    {
        var p = new Page();
        p.Tap(p.Foot, "goals");
        Assert.That((p.W.Map.MissionMode, p.PanelOpen), Is.EqualTo((true, true)));
        Assert.That(p.Take(), Does.Contain("mission"));
        int round = p.W.Map.MissionRound;
        p.Tap(p.W.Details, "next");
        Assert.That(p.W.Map.MissionRound, Is.GreaterThan(round), "the next goal's reward");
        p.Tap(p.W.Details, "previous");
        Assert.That(p.W.Map.MissionRound, Is.EqualTo(round));
        p.Tap(p.W.Details, "close details");
        Assert.That((p.W.Map.MissionMode, p.PanelOpen), Is.EqualTo((false, false)));
        var opened = new Page(goals: true);
        Assert.That((opened.W.Map.MissionMode, opened.PanelOpen), Is.EqualTo((true, true)), "a map opened for the goals shows them");
    }

    [Test]
    [GameData]
    public void NothingOfThePageIsDrawnWhileItRests()
    {
        var p = new Page();
        // what flies over the map moves it; the other islands have nothing that does
        for (int i = 0; i < p.W.Map.Islands && p.W.Map.Flying.Count > 0; i++) p.W.Map.PickIsland(i);
        p.Pass(60);
        p.Drawn();
        p.Pass(60);
        Assert.That((p.Wakes, p.Drawn()), Is.EqualTo((0, "")));
    }

    [Test]
    [GameData]
    public void AFingersDragAndARestAllocateNothing()
    {
        var p = new Page();
        var w = p.W;
        long Bytes(int times, Action<int> act)
        {
            for (int i = 0; i < 40; i++) act(i);
            // the run goes on from where it was (the fingers, the clock): cut into 5 parts of the same calls, not run again
            return Alloc.LeastOfParts(5, k => { for (int i = k * times / 5; i < (k + 1) * times / 5; i++) act(i); });
        }
        var (x, y) = p.Bring(p.Free(f => f.Field != Tria));
        w.MouseDown(x, y);
        long drag = Bytes(400, i => { w.MouseMove(x + 60 + i % 80 * 2, y + i % 50); w.Settle(); w.TakeDirty(); w.Advance(1 / 60.0); });
        Assert.That(w.View.Dragging, Is.True);
        w.MouseUp(x, y, false);
        long rest = Bytes(600, _ => { w.Advance(1 / 60.0); w.Settle(); w.TakeDirty(); });
        Assert.That((drag, rest), Is.EqualTo((0L, 0L)), "bytes of 400 moves and 600 frames at rest");
    }

    static readonly string[] Folders = { "en", "kr", "de", "fr", "es", "pt", "jp", "cn" };
    static readonly Dictionary<string, Dictionary<string, string>> wordsOf = new();
    static readonly Dictionary<string, WorldMapTable> tableOf = new();

    static Dictionary<string, string> WordsIn(string language)
    {
        string key = DataSets.Var + language;
        if (!wordsOf.TryGetValue(key, out var words)) wordsOf[key] = words = Ms2.Formats.World.GameStrings.FlashTable(packs, language, LobbyFeatures.LocaleOf(packs));
        return words;
    }
    static WorldMapTable TableIn(string language)
    {
        string key = DataSets.Var + language;
        if (!tableOf.TryGetValue(key, out var t)) tableOf[key] = t = WorldMapTable.Load(packs, GameTables.Shared(packs, language).MapName, id => meta.ParentFields.TryGetValue(id, out int parent) ? parent : null);
        return t;
    }

    /// <summary>What does not lie as it has to: a part outside its area, one a finger can not hit, a cut text, two buttons over each other.</summary>
    static void Faults(Page p, string when, List<string> bad)
    {
        void One(PhoneArea a, PhonePart part, bool inside)
        {
            if (!inside) bad.Add($"{when}: {a.Name} / {part.Name}: {part.Box} outside {a.Box}");
            if (part.Tap != null && Math.Min(part.Box.W, part.Box.H) < p.W.M.Tap) bad.Add($"{when}: {part.Name} is {part.Box.W}x{part.Box.H}, a finger needs {p.W.M.Tap}");
            foreach (var t in part.Texts) if (t.Text.EndsWith('\u2026')) bad.Add($"{when}: {part.Name} is cut: {t.Text}");
        }
        p.W.Settle();
        foreach (var a in p.W.Areas.Where(a => !a.Hidden && a != p.W.Frame))
        {
            foreach (var part in a.Parts) One(a, part, a.Box.Has(part.Box));
            if (a.List != null) foreach (var part in a.List.Parts) One(a, part, part.Box.X >= 0 && part.Box.Right <= a.List.View.W);
            for (int i = 0; i < a.Parts.Count; i++) for (int j = i + 1; j < a.Parts.Count; j++)
            {
                var (one, two) = (a.Parts[i], a.Parts[j]);
                // the search field's cross stands in the field
                if (one.Tap != null && two.Tap != null && (one.Name, two.Name) != ("search", "clear search") &&
                    one.Box.X < two.Box.Right && two.Box.X < one.Box.Right && one.Box.Y < two.Box.Bottom && two.Box.Y < one.Box.Bottom) bad.Add($"{when}: {one.Name} and {two.Name} lie over each other");
            }
        }
    }

    /// <summary>The page on phones, a tablet and a small window, at both ends of the text size: each part in its area, no name cut, no
    /// finger's target smaller than it may be; for the fields with the longest names and the most signs.</summary>
    [TestCase(3120, 1440, 512, 145, 1.0)]
    [TestCase(3120, 1440, 512, 145, 1.5)]
    [TestCase(2560, 1600, 276, 0, 1.0)]
    [TestCase(1280, 720, 220, 40, 1.5)]
    [GameData]
    public void ThePartsOfThePageStayInTheirAreas(int width, int height, int dpi, int side, double text)
    {
        var p = new Page(screen: new PhoneScreen(width, height, dpi, Left: side), text: text);
        var bad = new List<string>();
        Faults(p, "open", bad);
        Assert.That(p.W.Bar.Parts.Select(q => q.Name), Is.SupersetOf(Enumerable.Range(0, p.W.Map.Islands).Select(i => "island " + i).Append("open search").Append("close")), "the title bar's buttons");
        for (int i = 0; i < p.W.Map.Islands; i++)
        {
            p.W.Map.PickIsland(i);
            p.C.OnWorldmap(Signs());
            Faults(p, "island " + i, bad);
            foreach (var f in p.W.Map.Fields.Where(f => !f.Scenery).OrderByDescending(f => f.Name.Length + 5 * f.Quests.Length + (f.Has(MapMark.Boss) ? 40 : 0) + (f.Has(MapMark.Portal) ? 40 : 0)).Take(25).ToList())
            {
                p.W.Map.PickField(f, MapMark.None);
                Faults(p, $"field {f.Field}", bad);
            }
        }
        p.W.Map.PickIsland(0);
        p.C.SetPendingSearch("he");
        for (int i = 0; i < 10; i++) p.C.Process();
        Faults(p, "finds", bad);
        foreach (string menu in new[] { "mode", "settings" }) { p.Tap(p.Foot, menu); Faults(p, menu, bad); p.W.ClosePopup(); p.W.Settle(); }
        p.Tap(p.Foot, "goals");
        Faults(p, "goals", bad);
        Assert.That(bad, Is.Empty, bad.Count + "\n" + string.Join("\n", bad.Take(30)));
    }

    /// <summary>The same in every language of the data, with the longest names it has for a field.</summary>
    [TestCase(1.0)]
    [TestCase(1.5)]
    [GameData]
    public void NoLanguagesNamesAreCut(double text)
    {
        Packs();
        var bad = new List<string>();
        int languages = 0;
        foreach (string language in Folders.Where(l => packs.Exists("Xml", $"string/{l}/korflash.xml")))
        {
            languages++;
            var p = new Page(text: text, language: language);
            foreach (string menu in new[] { "mode", "settings" }) { p.Tap(p.Foot, menu); Faults(p, $"{language} {menu}", bad); p.W.ClosePopup(); p.W.Settle(); }
            for (int i = 0; i < p.W.Map.Islands; i++)
            {
                p.W.Map.PickIsland(i);
                p.C.OnWorldmap(Signs());
                foreach (var f in p.W.Map.Fields.Where(f => !f.Scenery).OrderByDescending(f => f.Name.Length).Take(8).ToList())
                {
                    p.W.Map.PickField(f, MapMark.None);
                    Faults(p, $"{language} field {f.Field}", bad);
                }
            }
            p.Tap(p.Foot, "goals");
            Faults(p, $"{language} goals", bad);
        }
        Assert.That(languages, Is.GreaterThan(0));
        Assert.That(bad, Is.Empty, bad.Count + "\n" + string.Join("\n", bad.Take(30)));
    }

    [Test]
    [GameData]
    public void TheSettingsStayOpenUntilTheyAreSavedOrLeft()
    {
        var p = new Page();
        bool was = p.W.Map.Filter(0);
        p.Tap(p.Foot, "settings");
        p.Tap(p.W.Popup, "filter 0");
        Assert.That((p.W.PopupName, p.W.Map.Filter(0)), Is.EqualTo(("settings", !was)));
        p.W.Back();
        p.W.Settle();
        Assert.That((p.W.PopupName, p.W.Map.SettingsOpen, p.W.Map.Filter(0)), Is.EqualTo(((string)null, false, was)), "left as it was");
        p.Tap(p.Foot, "settings");
        p.Tap(p.W.Popup, "filter 0");
        p.Tap(p.W.Popup, "save settings");
        Assert.That((p.W.PopupName, p.W.Map.SettingsOpen, p.W.Map.Filter(0)), Is.EqualTo(((string)null, false, !was)));
    }
}
