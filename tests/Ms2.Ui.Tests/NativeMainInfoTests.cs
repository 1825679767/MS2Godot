using System.Globalization;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The main bar's middle without its movie, beside the movie: the same calls, then the same frames, fills and texts in every
/// tick.</summary>
public partial class HudTests
{
    sealed class InfoPair
    {
        readonly UiHost h;
        readonly AsDisplayObject pi;
        readonly object st;
        readonly IMainBarView[] both;
        public readonly NativeMainInfo Native;
        public readonly List<string> Bad = new();
        string step = "";

        public InfoPair(UiHost h, MainPlayerInfoController c)
        {
            this.h = h;
            pi = (AsDisplayObject)h.Child("m_playerInfo");
            st = h.Child("m_stat", pi);
            Native = new NativeMainInfo(c, h.Entity, new PartPlace(344, 35));
            both = new IMainBarView[] { new MovieMainBar(h), new NativeMainBar(Native, NativeBarSlots.Of(new MoviePlaces(h), new NativeSlotRow(NativeBarSlots.Count)), null) };
        }

        object At(string path)
        {
            object o = path.StartsWith("stat/") ? st : pi;
            foreach (string part in path.Split('/')) if (part != "stat") o = o == null ? null : h.Child(part, o);
            return o;
        }
        int Frame(object o) => Convert.ToInt32(h.Get(o, "currentFrame"), CultureInfo.InvariantCulture) - 1;
        double Number(object o, string what) => Convert.ToDouble(h.Get(o, what), CultureInfo.InvariantCulture);
        string Text(string path) => (string)h.Get(At(path), "text") ?? "";
        bool Shown(string path) => At(path) is AsDisplayObject { visible: true };

        void Same<T>(string what, int tick, T movie, T native)
        {
            if (!EqualityComparer<T>.Default.Equals(movie, native)) Bad.Add($"{step} t{tick} {what}: movie {movie} native {native}");
        }

        /// <summary>A fill: the movie's clock counts whole milliseconds, so it is a little beside the new one while it moves, and up to
        /// one of its steps behind.</summary>
        void Near(string what, int tick, double movie, double native, double by, int behind)
        {
            if (!before.TryGetValue(what, out var last)) before[what] = last = new();
            last.Enqueue(native);
            while (last.Count > behind + 1) last.Dequeue();
            if (movie < last.Min() - by || movie > last.Max() + by) Bad.Add($"{step} t{tick} {what}: movie {movie:0.##} native {native:0.##}");
        }
        readonly Dictionary<string, Queue<double>> before = new();

        public void Do(string name, Action<IMainBarView> call, int ticks)
        {
            step = name;
            foreach (var b in both) call(b);
            Compare(0);
            for (int t = 1; t <= ticks; t++)
            {
                h.Player.Tick();
                Native.Step(1000 / 60.0);
                Compare(t);
            }
        }

        void Compare(int t)
        {
            var n = Native;
            Same("frame", t, Frame(pi), n.InfoFrame);
            if (!n.Away)
            {
                Same("hexagon", t, Frame(st), n.StatFrame);
                Same("battle", t, Frame(At("stat/m_job/battle")), n.BattleFrame);
                Same("infinity", t, Frame(At("stat/m_infinity")), n.InfinityFrame);
                Same("infinity on the bar", t, Shown("stat/m_sp/infinity"), n.InfinityShown);
                Same("warning", t, Shown("stat/m_hpWarning"), n.WarningShown);
                if (n.WarningShown) Same("warning frame", t, Frame(At("stat/m_hpWarning")), n.WarningFrame);
                for (int i = 0; i < NativeMainInfo.EpGauges; i++) Same("ep " + i, t, Frame(At("stat/m_ep/gauge" + i)), n.EpFrame(i));
                Near("hp", t, Number(At("stat/m_hp/m_mask"), "scaleY") * 150, n.Hp.Height, 1.6, 1);
                Near("sp", t, Number(At("stat/m_sp/m_mask"), "scaleY") * 150, n.Sp.Height, 1.6, 1);
                Same("hp text", t, Text("stat/m_curHp") + "/" + Text("stat/m_maxHp"), n.HpText + "/" + n.MaxHpText);
                Same("sp text", t, Text("stat/m_curSp") + "/" + Text("stat/m_maxSp"), n.SpText + "/" + n.MaxSpText);
            }
            Same("tag", t, Text("m_tag"), n.Tag);
            Same("tag shown", t, Shown("m_tag"), n.TagShown);
            Same("mount bars", t, Shown("m_rideeHP") + " " + Shown("m_rideeSP"), n.OnMount + " " + n.OnMount);
            if (n.OnMount)
            {
                // off the mount the movie's name only stands outside its timeline's part
                Same("name shown", t, Shown("m_rideeName"), n.NameShown);
                foreach (var (part, bar, text) in new[] { ("m_rideeHP", n.MountHp, n.MountHpText), ("m_rideeSP", n.MountSp, n.MountSpText) })
                {
                    Near(part + " front", t, Number(At(part + "/m_gage/m_mask"), "width"), bar.Front, 3.5, 3);
                    Near(part + " trail", t, Number(At(part + "/m_gage/m_leadmask"), "width"), bar.Trail, 3.5, 3);
                    Same(part + " text", t, Text(part + "/m_stat"), text);
                }
                Same("mount's name", t, Text("m_rideeName/m_tag"), n.MountName);
                Same("button", t, Shown("m_ridee/m_rideOff"), n.CanLeave);
                if (n.CanLeave && t > 0) Same("button frame", t, Frame(At("m_ridee/m_rideOff")), n.LeaveFrame);
            }
            var news = h.Child("m_message", h.Entity);
            Same("news frame", t, Frame(news), n.Message.Frame);
            foreach (var (line, mine) in new[] { ("step1", n.Message.Coming), ("step2", n.Message.Going) })
            {
                if (!n.Message.Running) break;
                var o = h.Child(line, news);
                Same("news " + line, t, o == null ? null : (string)h.Get(h.Child("textField", o), "text") ?? "", o == null ? null : mine.Text ?? "");
            }
        }
    }

    InfoPair LoadInfoPair()
    {
        var m = Model();
        (m.Player.HpCur, m.Player.HpMax, m.Player.SpCur, m.Player.SpMax, m.Player.EpCur, m.Player.EpMax) = (1000, 1000, 100, 100, 60, 60);
        var c = new MainPlayerInfoController { Send = _ => { } };
        var h = Load(c, m);
        for (int i = 0; i < 60; i++) h.Player.Tick();
        var pair = new InfoPair(h, c);
        // both from one state
        pair.Do("begin", b => { b.ShowInfo(); b.SetInfinity(false); b.Init(Status()); if (b is MovieMainBar) b.SetPage(1); }, 60);
        // the movie's fills already stood at their values, the new ones came up from nothing
        pair.Bad.RemoveAll(b => b.Contains(" hp: ") || b.Contains(" sp: "));
        return pair;
    }

    static MainBarStatus Status(bool riding = false, long hp = 1000, uint sp = 100, uint ep = 60, bool battle = false) =>
        new(riding, 50, 10, "Knight", "Someone", hp, 1000, sp, 100, ep, 60, battle);

    /// <summary>One line for each value that differs in a step: its first and last difference and in how many ticks.</summary>
    static void NoneApart(List<string> bad) => Assert.That(bad, Is.Empty, bad.Count + " differences\n" + string.Join("\n",
        bad.GroupBy(b => System.Text.RegularExpressions.Regex.Replace(b[..b.IndexOf(": ", StringComparison.Ordinal)], " t[0-9]+ ", " "))
            .Select(g => $"{g.Count()} x {g.First()} ... {g.Last()}").Take(60)));

    [Test, GameData]
    public void TheNativeValuesRunAsTheMovies()
    {
        var p = LoadInfoPair();
        foreach (var (cur, max) in new[] { (450, 1000), (301, 1000), (300, 1000), (299, 1000), (1000, 1000), (0, 1000), (301, 1003), (0, 0), (1, 1), (777, 1000) })
            p.Do($"hp {cur}/{max}", b => b.SetHp(cur, max), 9);
        foreach (var (cur, max) in new[] { (50u, 100u), (0u, 100u), (100u, 100u), (33u, 120u), (0u, 0u), (60u, 100u) })
            p.Do($"sp {cur}/{max}", b => b.SetSp(cur, max), 9);
        p.Do("low", b => b.SetHp(100, 1000), 95);
        p.Do("hp while it falls", b => b.SetHp(500, 1000), 3);
        p.Do("hp once more", b => b.SetHp(900, 1000), 9);
        foreach (var (before, cur, max) in new[] { (60u, 40u, 60u), (40u, 60u, 60u), (0u, 60u, 60u), (30u, 40u, 60u), (40u, 40u, 60u), (40u, 5u, 7u), (5u, 0u, 0u), (0u, 9u, 60u), (9u, 10u, 60u) })
            p.Do($"ep {before} {cur}/{max}", b => b.SetEp(before, cur, max), 20);
        p.Do("ep again", b => b.SetEp(0, 60, 60), 5);
        p.Do("ep in between", b => b.SetEp(60, 20, 60), 40);
        p.Do("level", b => b.SetLevel(51), 1);
        p.Do("job", b => b.SetJob(20, "Berserker"), 1);
        p.Do("name", b => b.SetName("Someone else"), 1);
        p.Do("no tag", b => b.ShowTag(false), 1);
        p.Do("tag", b => b.ShowTag(true), 1);
        NoneApart(p.Bad);
    }

    [Test, GameData]
    public void TheNativeLightsRunAsTheMovies()
    {
        var p = LoadInfoPair();
        p.Do("hit", b => b.Hit(), 10);
        p.Do("hit again", b => b.Hit(), 40);
        p.Do("battle", b => b.SetBattle(true), 20);
        p.Do("hit in battle", b => b.Hit(), 35);
        p.Do("peace", b => b.SetBattle(false), 20);
        p.Do("infinity", b => b.SetInfinity(true), 80);
        p.Do("no infinity", b => b.SetInfinity(false), 10);
        p.Do("infinity in between", b => b.SetInfinity(true), 30);
        p.Do("off in between", b => b.SetInfinity(false), 30);
        p.Do("init in battle", b => b.Init(Status(hp: 200, sp: 20, ep: 30, battle: true)), 40);
        p.Do("init", b => b.Init(Status()), 40);
        p.Do("seek", b => b.SetHideAndSeek(true), 40);
        p.Do("values in seek", b => { b.SetHp(300, 1000); b.SetSp(10, 100); }, 10);
        p.Do("seek over", b => b.SetHideAndSeek(false), 30);
        NoneApart(p.Bad);
    }

    [Test, GameData]
    public void TheNativeMountRunsAsTheMovies()
    {
        MainBarRide Ride(bool on, long hp = 700, uint sp = 40, string name = "A mount", bool leave = true) => new(on, hp, 1000, sp, 100, name, leave);
        var p = LoadInfoPair();
        p.Do("ride", b => b.Ride(Ride(true)), 50);
        p.Do("hp on it", b => b.SetHp(400, 1000), 30);
        p.Do("hp and sp on it", b => { b.SetHp(900, 1000); b.SetSp(90, 100); }, 30);
        p.Do("off", b => b.Ride(Ride(false, 900, 90)), 50);
        p.Do("ride, no way off", b => b.Ride(Ride(true, leave: false)), 50);
        p.Do("off early", b => b.Ride(Ride(false, 200, 10)), 10);
        p.Do("on early", b => b.Ride(Ride(true)), 40);
        p.Do("seek on it", b => b.SetHideAndSeek(true), 40);
        p.Do("off in seek", b => b.Ride(Ride(false)), 40);
        p.Do("seek over", b => b.SetHideAndSeek(false), 40);
        p.Do("ride again", b => b.Ride(Ride(true)), 40);
        p.Do("seek", b => b.SetHideAndSeek(true), 40);
        p.Do("seek over on it", b => b.SetHideAndSeek(false), 40);
        // the movie stays away here (its clip stops on the first frame of the way back); the new one comes back
        int same = p.Bad.Count;
        p.Do("off after seek", b => b.Ride(Ride(false)), 60);
        p.Bad.RemoveRange(same, p.Bad.Count - same);
        Assert.That((p.Native.InfoFrame, p.Native.Away), Is.EqualTo((15, false)), "back from the mount");
        p.Do("ride nameless", b => b.Ride(Ride(true, name: null)), 40);
        p.Do("off nameless", b => b.Ride(Ride(false, name: null)), 60);
        p.Do("init riding", b => b.Init(Status(riding: true)), 40);
        NoneApart(p.Bad);
    }

    [Test, GameData]
    public void TheNativeNewsRunAsTheMovies()
    {
        var p = LoadInfoPair();
        p.Do("one", b => b.AppendMessage("One", "guide"), 170);
        p.Do("two", b => b.AppendMessage("Two", "achieve"), 10);
        p.Do("three", b => b.AppendMessage("Three", "quest"), 10);
        p.Do("four", b => b.AppendMessage("Four", "wedding"), 60);
        p.Do("five", b => b.AppendMessage("Five", "nonsense"), 260);
        NoneApart(p.Bad);
    }
}
