using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The sounds of the character window's own parts: the native window asks for what the movie asks for, at the same mouse step.</summary>
public partial class MyInfoTests
{
    /// <summary>A place on each part the window has now, the one nearest to the part's middle. A part of many rows gives its first one.</summary>
    static List<(CharacterHit Hit, double X, double Y)> Parts(CharacterWindow w)
    {
        for (int i = 0; i < w.SlotCount; i++) w.LookOf(i);       // as the canvas does when it draws them
        var at = new Dictionary<CharacterHit, List<(double X, double Y)>>();
        for (double y = 1; y < CharacterWindow.Height; y += 2)
            for (double x = 1; x < CharacterWindow.WideWidth; x += 2)
            {
                var h = w.HitTest(x, y);
                if (h.Part == CharacterSpot.None) continue;
                if (!at.TryGetValue(h, out var places)) at[h] = places = new();
                places.Add((x, y));
            }
        return at.Where(p => p.Key.Part is CharacterSpot.StatPlus or CharacterSpot.Tab || !at.Keys.Any(k => k.Part == p.Key.Part && k.Index < p.Key.Index))
            .Select(p =>
            {
                double mx = p.Value.Average(q => q.X), my = p.Value.Average(q => q.Y);
                var (x, y) = p.Value.MinBy(q => (q.X - mx) * (q.X - mx) + (q.Y - my) * (q.Y - my));
                return (p.Key, x, y);
            }).OrderBy(p => (int)p.Key.Part).ThenBy(p => p.Key.Index).ToList();
    }

    /// <summary>A character with titles to choose from, a wedding and a badge that has settings.</summary>
    static void Dress(MyInfoController c, uint[] titles, int badge, string state)
    {
        if (state == NoPoints) c.StatPoints = new StatPointBook();
        var record = c.Record;
        c.Record = () =>
        {
            var r = record();
            r.IsLocal = state != Another;
            r.Wedding = 2;
            r.Titles.Clear(); r.Titles.AddRange(titles); r.Title = (int)titles[0];
            r.Gems = (r.Gems ?? Array.Empty<EquipItem>()).Where(g => g != null && g.GemType != 1)
                .Append(new EquipItem { Id = badge, Uid = 960, GemType = 1, BadgeSlot = 4, IsBadge = true, Amount = 1, Rarity = 1 }).ToList();
            return r;
        };
    }

    static List<string> CharacterSounds(bool native, IEnumerable<(string Before, string What, double X, double Y, int Button)> presses, uint[] titles, int badge)
    {
        var got = new List<string>();
        var lines = new List<string>();
        UiSound.Requested = (n, a) => { if (n != "button_over") got.Add(n + (a.Length > 0 ? "|" + a : "")); };   // parallel-ok: MyInfoTests is [NonParallelizable] (MyInfoTests.cs)
        try
        {
            string state = null;
            MyInfoController c = null; Player p = null; AsDisplayObject e = null; UiHost h = null; CharacterWindowHost n = null;
            string Take(int ticks = 2)
            {
                for (int i = 0; i < ticks; i++) { p.Tick(); c.Process(i * 16); }
                for (int i = 0; i < 60 && n?.Running == true; i++) n.Advance(0.05);
                for (int i = 0; i < n?.Window.SlotCount; i++) n.Window.LookOf(i);
                string t = string.Join(",", got); got.Clear(); return t;
            }
            void Open(bool other)
            {
                if (native) { (n, h, c, _) = LoadNative(x => Dress(x, titles, badge, state), other); p = n.Player; e = n.Entity; }
                else { (h, c, _, _) = Load(x => Dress(x, titles, badge, state), me => new MyInfoController { PcInfoDialog = other, Record = () => me.ToPcInfo(0), StatPoints = me.StatPoints }); p = h.Player; e = (AsDisplayObject)h.Entity; }
                Take(30);
            }
            void Press(double x, double y, int button = 0)
            {
                var (sx, sy) = e.LocalToGlobal(x, y);
                p.MouseMove(sx, sy); Take(3);
                if (button == 0) p.MouseButton(true); else p.MouseButton(true, button);
            }
            foreach (var (before, what, x, y, button) in presses)
            {
                if (before != state)
                {
                    state = before; Open(before == Another);
                    foreach (var part in before.Split('+', StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (part is Another or NoPoints) continue;
                        var (bx, by) = part switch
                        {
                            "list" => (CharacterWindow.TitleX + 20, CharacterWindow.TitleY + 14),
                            "wide" => (CharacterWindow.DetailRight - 14, 239.0),
                            _ => (CharacterWindow.TabX + 30 + CharacterWindow.TabStep * (part[^1] - '0'), CharacterWindow.TabY + 14),
                        };
                        Press(bx, by); p.MouseButton(false); Take(40);
                    }
                }
                Press(x, y, button);
                string down = Take();
                if (button == 0) p.MouseButton(false); else p.MouseButton(false, button);
                lines.Add($"{before} {what}: down [{down}] up [{Take()}]");
                if (what.StartsWith("Title 0") || what.StartsWith("TitleRow") || what.StartsWith("Detail") || what.StartsWith("Tab ")) state = null;   // the window is another one now
            }
            return lines;
        }
        finally { UiSound.Requested = null; }   // parallel-ok: MyInfoTests is [NonParallelizable] (MyInfoTests.cs)
    }

    const string Another = "another player's", NoPoints = "no points";

    [Test, GameData]
    public void TheNativeCharacterWindowSoundsLikeTheMovie()
    {
        Packs();
        moreFeatures = new() { FeatureTable.Names[0xf7 - 1], FeatureTable.Names[UiController.WebGuideFeature - 1] };   // the buttons for pictures and the guide
        try { CompareCharacterSounds(); }
        finally { moreFeatures = null; }
    }

    static void CompareCharacterSounds()
    {
        var tables = NewModel().Tables;
        uint[] titles = Enumerable.Range(10000001, 5000).Where(i => tables.TitleName(i, 0).Length > 0).Take(20).Select(i => (uint)i).ToArray();
        int badge = Enumerable.Range(70000000, 1000000).FirstOrDefault(i => tables.Items.Get(i) is { IsGemItem: true, GemSubtype: 1 });
        Assert.That(badge, Is.Not.Zero, "a badge with settings");
        var presses = new List<(string, string, double, double, int)>();
        // each state of the window with the parts only it has
        var seen = new HashSet<CharacterSpot>();
        void Parted(string state, Action<CharacterWindow> set)
        {
            var (n, _, _, _) = LoadNative(c => Dress(c, titles, badge, state), state == Another);
            set(n.Window);
            for (int i = 0; i < 60; i++) { n.Player.Tick(); n.Advance(0.05); }
            foreach (var (h, x, y) in Parts(n.Window))
                if (seen.Add(h.Part) || state is Another or NoPoints || h.Part is CharacterSpot.StatPlus or CharacterSpot.Tab && state == "") presses.Add((state, $"{h.Part} {h.Index}", x, y, 0));
        }
        Parted("", _ => { });
        Parted("list", w => w.Press(CharacterSpot.Title));
        Parted("wide", w => w.Press(CharacterSpot.Detail));
        Parted(Another, _ => { });     // these two have buttons that are off
        Parted(NoPoints, _ => { });
        int last = LoadNative().N.Window.Tabs.Count - 1;
        Parted("tab" + last, w => w.PickTab(last));
        presses.Add(("", "Slot 0 with the right button", CharacterWindow.SlotX + 30, CharacterWindow.SlotY + 30, Player.RightButton));
        TestContext.Out.WriteLine("not reached: " + string.Join(", ", Enum.GetValues<CharacterSpot>().Except(seen)));
        var absent = new List<CharacterSpot> { CharacterSpot.None, CharacterSpot.News, CharacterSpot.WebGuide };     // the last two are not in every data set
        Assert.That(Enum.GetValues<CharacterSpot>().Except(seen), Is.SubsetOf(absent));
        var movie = CharacterSounds(false, presses, titles, badge);
        var own = CharacterSounds(true, presses, titles, badge);
        foreach (var (m, n) in movie.Zip(own)) TestContext.Out.WriteLine(m == n ? m : $"MOVIE {m} OWN {n}");
        Assert.That(own, Is.EqualTo(movie));
    }

    static PressGestures.Side CharacterSide(bool native)
    {
        UiHost h; MyInfoController c; CharacterWindowHost n = null;
        if (native) (n, h, c, _) = LoadNative(); else (h, c, _, _) = Load();
        var p = h.Player;
        double now = 60000;
        p.Clock = () => now;
        void Wait(int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                now += 1000.0 / 60; p.Tick(); c.Process((int)now);
                if (n?.Running == true) n.Advance(1 / 60.0);
                for (int k = 0; k < n?.Window.SlotCount; k++) n.Window.LookOf(k);
            }
        }
        Wait(40);
        return new(p, (AsDisplayObject)h.Entity, () => Wait(2), h, Wait);
    }

    [Test, GameData]
    public void EveryWayToPressTheNativeCharacterWindowSoundsLikeTheMovie()
    {
        Packs();
        var parts = Parts(LoadNative().N.Window).Where(p => p.Hit.Part is CharacterSpot.Tab && p.Hit.Index == 1
                || p.Hit.Part is CharacterSpot.Title or CharacterSpot.Detail or CharacterSpot.Slot or CharacterSpot.Close or CharacterSpot.Reset || p.Hit.Part == CharacterSpot.StatPlus && p.Hit.Index == 0)
            .Select(p => ($"{p.Hit.Part} {p.Hit.Index}", p.X, p.Y)).ToArray();
        Assert.That(parts, Has.Length.GreaterThan(4));
        PressGestures.Compare(CharacterSide, parts, 300, 20);
    }
}
