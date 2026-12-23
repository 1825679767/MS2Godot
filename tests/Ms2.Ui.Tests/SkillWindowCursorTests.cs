using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The mouse cursor over the skill window drawn by the game goes through the same types as over the movie.</summary>
[NonParallelizable]   // the shown cursor is one for the process
[DataFixture]
public class SkillWindowCursorTests
{
    sealed class Cursor : ITooltipMovie
    {
        public uint Type;
        public void Call(string method, object[] args) { if (method == "fireCursorEvent") Type = (uint)args[0]; }
    }

    [TearDown]
    public void Clear() => UiHost.MouseCursor = null;

    [Test, GameData]
    public void TheCursorIsTheMoviesOverEveryPart()
    {
        var (n, _, _, _, _) = SkillBookTreeTests.LoadNativeBook();
        var places = new List<(string What, double X, double Y)>
        {
            ("title bar", 400, 20), ("a learnt skill", 0, 0), ("a skill not learnt", 0, 0), ("plus", 0, 0),
            ("close", SkillWindow.CloseX + 8, SkillWindow.CloseY + 8), ("panel", 300, 60),
        };
        (places[1], places[2], places[3]) = (At(1, SkillBookTreeTests.First), At(2, SkillBookTreeTests.Locked), At(3, SkillBookTreeTests.First, SkillPart.Next));
        (string, double, double) At(int i, uint skill, SkillPart part = SkillPart.Skill) { var (x, y) = SkillBookTreeTests.On(n, skill, part); return (places[i].What, x, y); }

        var own = Walk(n.Player, n.Entity, places);
        var (h, c, _) = SkillBookTreeTests.Load();
        c.OnSkillBookTree(SkillBookTreeTests.NoTabs());
        for (int i = 0; i < 40; i++) h.Player.Tick();
        var movie = Walk(h.Player, (AsDisplayObject)h.Entity, places);
        foreach (var line in movie) TestContext.WriteLine(line);
        Assert.That(own, Is.EqualTo(movie));
        Assert.That(own, Has.Some.Contains("title bar: over " + CursorDelegate.Move));
        Assert.That(own, Has.Some.Contains("a learnt skill: over " + CursorDelegate.Hand + " down " + CursorDelegate.Drag));
    }

    static List<string> Walk(Player p, AsDisplayObject window, List<(string What, double X, double Y)> places)
    {
        var cursor = new Cursor();
        UiHost.MouseCursor = cursor;
        var seen = new List<string>();
        foreach (var (what, lx, ly) in places)
        {
            var (x, y) = window.LocalToGlobal(lx, ly);
            p.MouseMove(x, y);
            uint over = cursor.Type;
            if (what == "close") { seen.Add($"{what}: over {over}"); continue; }
            p.MouseButton(true);
            uint down = cursor.Type;
            cursor.Type = CursorDelegate.Hand;   // the cursor's own layer hears the release first
            p.MouseButton(false);
            seen.Add($"{what}: over {over} down {down} up {cursor.Type}");
        }
        p.MouseMove(1, 1);
        seen.Add("beside: " + cursor.Type);
        return seen;
    }

    [Test, GameData]
    public void AWindowClosedUnderTheMouseGivesTheHandBack()
    {
        var (n, _, _, _, _) = SkillBookTreeTests.LoadNativeBook();
        var cursor = new Cursor();
        UiHost.MouseCursor = cursor;
        var (x, y) = n.Entity.LocalToGlobal(400, 20);
        n.Player.MouseMove(x, y);
        Assert.That(cursor.Type, Is.EqualTo(CursorDelegate.Move));
        n.Reset();
        Assert.That(cursor.Type, Is.EqualTo(CursorDelegate.Hand));
    }
}
