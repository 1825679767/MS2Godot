using System.Text;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The party's frames drawn by the engine: they stand, move and answer the mouse as the movie's do.</summary>
public partial class HudTests
{
    /// <summary>The party window in one of its two forms, with the same party and the same mouse.</summary>
    sealed class PartyRig
    {
        public bool Native { get; private set; }
        public readonly PartyController C;
        public UiHost H { get; private set; }
        readonly UiModel m;
        readonly Folder folder = new();
        public readonly PartyBook Book;
        public readonly List<string> Asked = new();
        long now = 1000;

        public PartyRig(bool native, int others = 3)
        {
            Native = native;
            m = Model();
            Book = PartyFixture.Book(2000062, m.Player);
            C = new PartyController { Party = Book, SelfCharacterId = PartyFixture.SelfCharacterId, NowMs = () => now };
            C.MemberMenu += (x, y, id) => Asked.Add($"menu {x},{y},{id}");
            C.ObserveMember += id => Asked.Add($"watch {id}");
            C.Recall += () => Asked.Add("recall");
            C.Send = p => Asked.Add(p.GetType().Name);
            Open();
            Frames(30);
            for (int i = 3; i < others; i++) C.AddMember(Other(i + 3));
            Frames(30);
        }

        void Open() => H = Native ? InForm(C, NativeParty.NewHost(C), m, folder) : Load(C, m, 0, folder);

        /// <summary>The frames of the other form take the place of these.</summary>
        public void Switch() { LeaveForm(C, H); Native = !Native; Open(); Frames(60); }

        public static PartyMember Other(long id) => new() { User = new PartyUser { CharacterId = id, AccountId = id + 100, Name = "Member" + id, Level = 50, Job = 100, Hp = 50, MaxHp = 100, MapId = 2000062, Channel = 1 } };

        /// <summary>One frame that took this long.</summary>
        public void Stall(int ms)
        {
            now += ms;
            C.Process();
            H.Player.Tick();
        }

        public void Frames(int n)
        {
            for (int i = 1; i <= n; i++)
            {
                now += i % 3 == 0 ? 16 : 17;
                C.Process();
                H.Player.Tick();
            }
        }

        public double X => Rt.ToNumber(H.Get(H.Entity, "x"));
        public double Y => Rt.ToNumber(H.Get(H.Entity, "y"));

        /// <summary>The mouse goes to a point of the part's own space, or by a distance on the stage.</summary>
        public void To(double x, double y) { H.Player.MouseMove(X + x, Y + y); Frames(3); }
        public void By(double x, double y) { H.Player.MouseMove(H.Player.MouseX + x, H.Player.MouseY + y); Frames(3); }
        public void Press(int button = 0) { H.Player.MouseButton(true, button); Frames(3); }
        public void Let(int button = 0) { H.Player.MouseButton(false, button); Frames(3); }

        public string Place => $"{X:0.#},{Y:0.#}";
        /// <summary>The settings file the frames keep their place in.</summary>
        public string Kept => folder.Read("PartyDialog.xml");

        public object Movie(string call, params object[] args) => H.Invoke(H.Entity, call, args);

        static AsDisplayObject Find(AsDisplayObject o, string name)
        {
            if (o.InstanceName == name) return o;
            if (o is AsContainer c) foreach (var k in c.Children) if (Find(k, name) is { } r) return r;
            return null;
        }

        List<AsDisplayObject> Clips()
        {
            var found = new List<AsDisplayObject>();
            void Walk(AsDisplayObject o)
            {
                if (o.Class?.Name.ToString().EndsWith("party_ani_member") == true) { found.Add(o); return; }
                if (o is AsContainer c) foreach (var k in c.Children) Walk(k);
            }
            Walk((AsDisplayObject)H.Entity);
            return found;
        }

        /// <summary>The tops of the rows, from the top down, and whether they rest.</summary>
        public string Rows
        {
            get
            {
                if (Native) return string.Join(" ", C.Part.Rows.OrderBy(r => r.Y).Select(r => $"{r.Y:0.#}@{r.Frame}"));
                var o = (AsDisplayObject)H.Entity;
                return string.Join(" ", Clips().Select(r => (Y: Global(r) - Y, F: Rt.ToNumber(H.Get(r, "currentFrame")))).OrderBy(r => r.Y).Select(r => $"{r.Y:0.#}@{r.F}"));
            }
        }

        static double Global(AsDisplayObject o) => o.LocalToGlobal(0, 0).Y;

        static readonly (string Name, PartyButtons Which)[] Names =
            { ("m_recall", PartyButtons.Recall), ("m_enterDungeon", PartyButtons.EnterDungeon), ("m_createClub", PartyButtons.CreateClub), ("m_giveUpDungeon", PartyButtons.GiveUpDungeon) };

        /// <summary>What stands below the rows and where.</summary>
        public string Below
        {
            get
            {
                var s = new StringBuilder();
                foreach (var (name, which) in Names)
                    if (Native) { if (C.Part.Buttons.Single(b => b.Which == which) is { Shown: true } b) s.Append($"{name}@{b.Y:0.#} "); }
                    else Movie(name);
                if (Native) { if (C.Frames.DungeonName != null) s.Append($"m_dungeonName@{C.Part.NameY:0.#} "); if (C.Frames.VoteShown) s.Append($"m_partyVote@{C.Part.VoteY:0.#}"); }
                else { Movie("m_dungeonName"); Movie("m_partyVote"); }
                return s.ToString().Trim();

                void Movie(string name)
                {
                    var o = Find((AsDisplayObject)H.Entity, name);
                    if (o != null && Rt.ToBoolean(H.Get(o, "visible"))) s.Append($"{name}@{Rt.ToNumber(H.Get(o, "y")):0.#} ");
                }
            }
        }

        /// <summary>The buttons, the dungeon's name and the vote, whatever the party's state says.</summary>
        public void Show(PartyButtons which, string dungeon, bool vote, bool voted = false)
        {
            if (Native)
            {
                foreach (var (_, b) in Names) C.Frames.Show(b, (which & b) != 0);
                C.Frames.SetDungeonName(dungeon);
                if (vote) C.Frames.ShowVote("Title", 1, 2, voted); else C.Frames.HideVote();
                return;
            }
            foreach (var (name, b) in Names) H.SetVisible(H.Child(name), (which & b) != 0);
            H.SetVisible(H.Child("m_dungeonName"), dungeon != null);
            H.SetVisible(H.Child("m_partyVote"), vote);
            Movie("arrangeBottomButton");
        }

        public void Set(long id, params (string Name, object Value)[] values)
        {
            if (Native)
            {
                var d = values.ToDictionary(v => v.Name, v => v.Value);
                d["charSN"] = id.ToString();
                C.Frames.Update(d);
            }
            else Movie("updateMember", id.ToString(), H.Obj(values));
        }

        public string Camera(long id)
        {
            if (Native) return C.Part.CameraPlace(id.ToString()) is { } at ? $"{at.X:0.#},{at.Y:0.#}" : "none";
            var p = Movie("getCameraButtonPos", id.ToString());
            // 0,0 is the movie's word for a member without one
            return Rt.IsNullish(p) || Rt.ToNumber(H.Get(p, "x")) == 0 ? "none" : $"{Rt.ToNumber(H.Get(p, "x")):0.#},{Rt.ToNumber(H.Get(p, "y")):0.#}";
        }

        const string TooltipCall = "getUserData:getTooltip";

        /// <summary>The mouse came over something with a tooltip since <see cref="Told"/>; the movie asks its client for it.</summary>
        public bool Tip => Native ? C.Part.TooltipOf(C.Part.Hover) != null : H.Calls.Contains(TooltipCall);

        /// <summary>What it told the client since the last time.</summary>
        public string Told()
        {
            var s = string.Join(" ", H.Calls.Where(c => c != TooltipCall).Concat(Asked));
            H.Calls.Clear();
            Asked.Clear();
            return s;
        }
    }

    /// <summary>The movie and the engine do the same things; each step's answers have to be equal.</summary>
    static void BothParties(int others, Action<PartyRig, Action<string, string>> steps)
    {
        var said = new List<(string, string)>[2];
        for (int form = 0; form < 2; form++)
        {
            var list = said[form] = new();
            var rig = new PartyRig(form == 1, others);
            rig.Told();
            steps(rig, (what, now) => list.Add((what, now)));
            Assert.That(rig.H.RT.Errors, Is.Empty);
        }
        Assert.That(said[0], Is.Not.Empty);
        // every line that differs, the movie's answer first
        Assert.That(said[1].Zip(said[0]).Where(p => p.First != p.Second).Select(p => $"{p.Second.Item1}: {p.Second.Item2} | {p.First.Item2}"), Is.Empty);
    }

    [Test, GameData]
    public void ThePartysFramesStandWhereTheMoviesDo([Values(3, 9)] int others) => BothParties(others, (p, say) =>
    {
        say("place", p.Place);
        say("rows", p.Rows);
        foreach (var which in new[] { PartyButtons.None, PartyButtons.Recall, PartyButtons.CreateClub | PartyButtons.EnterDungeon, (PartyButtons)15 })
            foreach (var name in new[] { null, "Dungeon" })
                foreach (bool vote in new[] { false, true })
                {
                    p.Show(which, name, vote);
                    say($"{which} {name} {vote}", p.Below);
                }
    });

    [Test, GameData]
    public void MembersComeAndGoFrameByFrameAsInTheMovie() => BothParties(3, (p, say) =>
    {
        p.C.AddMember(PartyRig.Other(7));
        for (int i = 0; i < 20; i++) { p.Frames(1); say($"join {i}", p.Rows); }
        p.C.RemoveMember(p.Book.Find(3));
        for (int i = 0; i < 40; i++) { p.Frames(1); say($"leave {i}", p.Rows); }
    });

    [Test, GameData]
    public void TheMouseGetsTheSameAnswersFromThePartysFramesAsFromTheMovie() => BothParties(3, (p, say) =>
    {
        foreach (var (what, x, y) in new[] { ("row", 120.0, 56.0), ("medal", 15.0, 56.0), ("between", 120.0, 36.5), ("camera without one", 262.0, 56.0) })
        {
            p.To(x, y); say(what + " over", p.Tip + p.Told());
            p.Press(); p.Let(); say(what + " click", p.Told() + p.Place);
            p.Press(1); p.Let(1); say(what + " right", p.Told());
            p.To(700, 700); p.Told();
        }
        p.Set(3, ("observeMode", 1));
        say("camera of 3", p.Camera(3)); say("camera of 4", p.Camera(4));
        p.To(262, 38 + 19); p.Told(); p.Press(); p.Let(); say("camera click", p.Told());
    });

    [Test, GameData]
    public void TheButtonsBelowThePartysFramesDoWhatTheMoviesDo() => BothParties(3, (p, say) =>
    {
        p.Show((PartyButtons)15, null, false);
        for (int i = 0; i < 4; i++)
        {
            p.To(120, 4 * 38 + 2 + 36 * i + 17); p.Told();
            p.Press(); p.Let(); say($"button {i}", p.Told());
        }
        p.Show(PartyButtons.None, null, true);
        foreach (var (what, x, y) in new[] { ("page", 160.0, 60.0), ("yes", 90.0, 143.0), ("no", 240.0, 143.0) })
        {
            p.To(x, 4 * 38 + 2 + y); p.Told();
            p.Press(); p.Let(); say(what, p.Told() + p.Place);
        }
    });

    [Test, GameData]
    public void ThePartysFramesAreDraggedAsTheMovieIs([Values(3, 9)] int others) => BothParties(others, (p, say) =>
    {
        p.To(120, 56); p.Told();
        p.Press();
        foreach (var (x, y) in new[] { (3.0, 0.0), (40.0, 25.0), (-10.0, 5.0), (0.0, 900.0), (0.0, -100.0), (0.0, -1000.0) }) { p.By(x, y); say($"by {x},{y}", p.Place); }
        p.Let(); say("let go", p.Told() + p.Place);
        say("kept", p.Kept);
        p.By(0, 60); say("after", p.Place);
    });
}
