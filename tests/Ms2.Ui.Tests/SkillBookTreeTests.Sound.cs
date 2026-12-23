using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The sounds of the skill window's own parts: the native window asks for what the movie asks for, at the same mouse step.</summary>
public partial class SkillBookTreeTests
{
    /// <summary>The presses on one skill whose level goes up and on one whose does not, in the first rank's tree (both windows' places are the same).</summary>
    static List<(string What, double X, double Y, int Button)> SkillPresses()
    {
        var s = Open(true, 10, 2, 60);
        s.Move(SkillWindow.RankX + 30, SkillWindow.RankTop(0) + 50);
        s.P.MouseButton(true); s.P.MouseButton(false); s.Settle(10);
        var w = s.N.Window;
        var list = new List<(string, double, double, int)>();
        foreach (bool can in new[] { true, false })
        {
            uint id = Enumerable.Range(0, w.SkillCount).Select(n => w.Skill(n)).First(k => k.CanNext == can).Id;
            string what = can ? "open skill" : "closed skill";
            foreach (var part in new[] { SkillPart.Skill, SkillPart.Prev, SkillPart.Next, SkillPart.Prev })
            {
                var (x, y) = On(s.N, id, part);
                list.Add(($"{what} {part}", x, y, 0));
            }
            var (sx, sy) = On(s.N, id);
            list.Add((what + " with the right button", sx, sy, Player.RightButton));
        }
        return list;
    }

    static List<string> WindowSounds(bool native, List<(string What, double X, double Y, int Button)> skills)
    {
        var got = new List<string>();
        var lines = new List<string>();
        UiSound.Requested = (n, a) => { if (n != "button_over") got.Add(n + (a.Length > 0 ? "|" + a : "")); };   // parallel-ok: the one test that runs this is [NonParallelizable]
        try
        {
            var s = Open(native, 10, 2, 60);
            string Take(int ticks = 2) { s.Settle(ticks); string t = string.Join(",", got); got.Clear(); return t; }
            Take(10);
            void Click(string name, double x, double y, int button = 0)
            {
                s.Move(700, 80); Take(45);   // the bottom row's buttons rest after a click
                s.Move(x, y);
                string over = Take();
                if (button == 0) s.P.MouseButton(true); else s.P.MouseButton(true, button);
                string down = Take();
                if (button == 0) s.P.MouseButton(false); else s.P.MouseButton(false, button);
                lines.Add($"{name}: over [{over}] down [{down}] up [{Take()}]");
            }
            void Rank(int r) => Click("rank " + r, SkillWindow.RankX + 30, SkillWindow.RankTop(r) + 50);
            Click("panel", 700, 80);
            Click("title bar", 300, 20);
            Click("points", SkillWindow.PointX + 40, SkillWindow.PointY + 15);
            Rank(1); Rank(0); Rank(0);
            Click("lapenshard", 80, 420);
            foreach (var (what, x, y, button) in skills) Click(what, x, y, button);
            Click("apply", 580, 903);
            Click("reset", 450, 903);
            Click("distribute", 340, 903);
            Click("use tab", 880, 903);
            Click("tab 0", SkillWindow.TabX + 30, SkillWindow.TabY + 16);
            Click("add tab", SkillWindow.TabX + SkillWindow.TabStep * s.C.Tabs.Count + 30, SkillWindow.TabY + 16);
            Click("tab 1", SkillWindow.TabX + SkillWindow.TabStep + 30, SkillWindow.TabY + 16);
            Click("tab 0 again", SkillWindow.TabX + 30, SkillWindow.TabY + 16);
            Click("close", SkillWindow.CloseX + 8, SkillWindow.CloseY + 8);
            return lines;
        }
        finally { UiSound.Requested = null; }   // parallel-ok: the one test that runs this is [NonParallelizable]
    }

    [Test, GameData, NonParallelizable]   // sets UiSound.Requested
    public void TheNativeWindowSoundsLikeTheMovie()
    {
        Packs();
        var skills = SkillPresses();
        var movie = WindowSounds(false, skills);
        var own = WindowSounds(true, skills);
        foreach (var (m, n) in movie.Zip(own)) TestContext.Out.WriteLine(m == n ? m : $"MOVIE {m} OWN {n}");
        // a learned skill's slot hands its press on to the icon in it, from where it comes back to the slot: the movie asks again on
        // every round until the runtime ends it (AsEventDispatcher.MaxNestedFires, the client after 128 script frames). One press
        // is one sound in the engine's window. No other part does it.
        for (int i = 0; i < movie.Count; i++) if (movie[i].Contains(" skill Skill:") || movie[i].Contains(" skill with the right button:")) movie[i] = PressGestures.Once(movie[i]);
        Assert.That(own, Is.EqualTo(movie));
        foreach (var name in new[] { "rank 1", "open skill Skill", "closed skill Skill", "tab 0", "add tab", "close" })
            Assert.That(own.Single(l => l.StartsWith(name + ":")), Does.Contain($"down [{UiSound.ButtonClick}]"), name);
        foreach (var name in new[] { "open skill Next", "open skill Prev" })
            Assert.That(own.Last(l => l.StartsWith(name + ":")), Does.Contain("down [System_Skillbook_Point_Use_01]"), name);
    }

    /// <summary>The window at rest in the first rank's tree, which has a learned skill and one that is not.</summary>
    static PressGestures.Side SkillSide(bool native)
    {
        var s = Open(native, 10, 2, 60);
        s.Move(SkillWindow.RankX + 30, SkillWindow.RankTop(0) + 50);
        s.P.MouseButton(true); s.P.MouseButton(false); s.Settle(40);
        return new(s.P, native ? s.N.Entity : (AsDisplayObject)s.H.Entity, () => { s.Tick(); s.Tick(); }, s.H, n => s.Settle(n));
    }

    [Test, GameData, NonParallelizable]   // sets UiSound.Requested
    public void EveryWayToPressTheNativeWindowSoundsLikeTheMovie()
    {
        Packs();
        var s = Open(true, 10, 2, 60);
        s.Move(SkillWindow.RankX + 30, SkillWindow.RankTop(0) + 50);
        s.P.MouseButton(true); s.P.MouseButton(false); s.Settle(10);
        var w = s.N.Window;
        uint id = Enumerable.Range(0, w.SkillCount).Select(n => w.Skill(n)).First(k => !k.Learn).Id;
        uint learned = Enumerable.Range(0, w.SkillCount).Where(w.CanPutOnBar).Select(n => w.Skill(n)).First(k => k.CanNext).Id;
        var (sx, sy) = On(s.N, id);
        var (lx, ly) = On(s.N, learned);
        var (nx, ny) = On(s.N, learned, SkillPart.Next);
        PressGestures.Compare(SkillSide, new (string, double, double)[]
        {
            ("rank", SkillWindow.RankX + 30, SkillWindow.RankTop(1) + 50),
            ("skill", sx, sy),
            ("learned skill", lx, ly),
            ("level up", nx, ny),
            ("distribute", 340, 903),        // rests after a click
            ("apply", 580, 903),
            ("tab", SkillWindow.TabX + 30, SkillWindow.TabY + 16),
            ("close", SkillWindow.CloseX + 8, SkillWindow.CloseY + 8),
        }, 700, 80, "learned skill");
    }
}
