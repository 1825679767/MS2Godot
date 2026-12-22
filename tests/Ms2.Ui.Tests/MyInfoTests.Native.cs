using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The character window drawn without its movie, over the same controller (<see cref="CharacterWindowHost"/>).</summary>
public partial class MyInfoTests
{
    static (CharacterWindowHost N, UiHost H, MyInfoController C, MyCharacter Me) LoadNative(Action<MyInfoController> setup = null)
    {
        var model = NewModel();
        model.HasLocalPlayer = true;
        var me = UiFixture.Character();
        var c = new MyInfoController { Record = () => me.ToPcInfo(0), StatPoints = me.StatPoints };
        setup?.Invoke(c);
        var n = new CharacterWindowHost(c);
        n.Player.StageW = 1280; n.Player.StageH = 720;
        n.Player.Translate = k => k.TrimStart('$');
        var h = new UiHost(n.Player, c, model);
        Assert.That(h.Load(), Is.True);
        for (int i = 0; i < 60 && n.Running; i++) n.Advance(0.05);
        for (int i = 0; i < 10; i++) { n.Player.Tick(); c.Process(i * 16); }
        Assert.That(n.Player.RT.Errors, Is.Empty);
        return (n, h, c, me);
    }

    static (double X, double Y) OnStage(CharacterWindowHost n, int slot)
    {
        var (x, y) = n.Window.SlotPlace(slot);
        return n.Entity.LocalToGlobal(x + 30, y + 30);
    }

    [Test, GameData]
    public void TheNativeWindowShowsWhatTheMovieShows()
    {
        Packs();
        var (h, movie, _, _) = Load();
        var (n, _, c, _) = LoadNative();
        var w = n.Window;
        string Text(string child) => Rt.ToString(h.Get(h.Child(child), "text"));
        Assert.Multiple(() =>
        {
            Assert.That(w.Tabs, Has.Count.EqualTo((int)Rt.ToNumber(h.Get(h.Get(h.Child("m_tab"), "dataProvider"), "length"))));
            Assert.That(w.SelectedTab, Is.EqualTo((int)Rt.ToNumber(h.Get(h.Child("m_tab"), "selectedIndex"))));
            Assert.That(c.ShownBag, Is.EqualTo(movie.ShownBag));
            Assert.That(w.Name, Is.EqualTo(Text("m_name")));
            Assert.That(w.SlotCount, Is.EqualTo(12));
            Assert.That(w.AvatarShown, Is.True);
        });
        var equip = (AsDisplayObject)h.Child("m_equip");
        for (int i = 0; i < w.SlotCount; i++)
            if (h.FindNamed("slot" + i, equip) is { } slot)
                Assert.That(w.Binding(i), Is.EqualTo(Rt.ToString(h.Get(slot, "binding"))), "slot " + i);
        for (int i = 0; i < w.SlotCount; i++)
            Assert.That(w.LookOf(i).Item.Empty, Is.EqualTo(movie.GetBinding(w.Binding(i)) == null), "item in slot " + i);
    }

    [Test, GameData]
    public void TheNativeWindowsPartsLieWhereTheMoviesAre()
    {
        Packs();
        var (h, _, _, _) = Load();
        var w = new CharacterWindow();
        Assert.Multiple(() =>
        {
            void At(string child, double x, double y)
            {
                if (h.Child(child) is not AsDisplayObject o) { Assert.Fail(child + " is not in the movie"); return; }
                Assert.That((o.x, o.y), Is.EqualTo((x, y)).Using<(double, double)>((a, b) => Math.Abs(a.Item1 - b.Item1) < 0.6 && Math.Abs(a.Item2 - b.Item2) < 0.6), child);
            }
            At("m_tab", CharacterWindow.TabX, CharacterWindow.TabY);
            At("m_title", CharacterWindow.TitleX, CharacterWindow.TitleY);
            At("m_name", CharacterWindow.NameX, CharacterWindow.NameY);
            At("m_close", w.Box(CharacterSpot.Close).X, w.Box(CharacterSpot.Close).Y);
        });
    }

    [Test, GameData]
    public void TheNativeWindowOpensWhereTheMovieOpens([Values(1280, 1920)] int width)
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var me = UiFixture.Character();
        MyInfoController New() => new() { Record = () => me.ToPcInfo(0), StatPoints = me.StatPoints };
        (double, double) Settled(Player p, UiHost h, MyInfoController c, Action step)
        {
            p.StageW = width; p.StageH = width * 9 / 16;
            p.Translate = k => k.TrimStart('$');
            Assert.That(h.Load(), Is.True);
            for (int i = 0; i < 60; i++) { p.Tick(); c.Process(i * 16); step(); }
            var e = (AsDisplayObject)h.Entity;
            return (Math.Round(e.x, 1), Math.Round(e.y, 1));
        }
        var mc = New();
        var (_, mp) = src.Open(mc.Movie, r => r.Budget = 20_000_000);
        var movie = Settled(mp, new UiHost(mp, mc, model), mc, () => { });
        var nc = New();
        var n = new CharacterWindowHost(nc);
        Assert.That(Settled(n.Player, new UiHost(n.Player, nc, model), nc, () => n.Advance(0.016)), Is.EqualTo(movie));
    }

    [Test, GameData]
    public void AWornItemIsDraggedOutOfTheNativeWindow()
    {
        Packs();
        var (n, h, c, _) = LoadNative();
        var stage = new UiStage();
        stage.Add(h, () => (n.Player.MouseX, n.Player.MouseY), () => 0);
        n.Join(stage);
        int worn = Enumerable.Range(0, n.Window.SlotCount).First(i => !n.Window.LookOf(i).Item.Empty && !n.Window.LookOf(i).Item.NoDrag && c.IsDragSlot(n.Window.Binding(i)));
        var (x, y) = OnStage(n, worn);
        n.Player.MouseMove(x, y);
        n.Player.MouseButton(true);
        n.Player.MouseMove(x + 8, y);
        Assert.That(n.DragBinding, Is.EqualTo(n.Window.Binding(worn)));
        Assert.That(n.Window.DraggedSlot, Is.EqualTo(worn), "its icon is dimmed");
        n.Player.MouseMove(5, 5);
        n.Player.MouseButton(false);
        Assert.That((n.DragBinding, n.Window.DraggedSlot), Is.EqualTo(((string)null, -1)));
        Assert.That(n.Player.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void ATabOfTheNativeWindowShowsItsBag()
    {
        Packs();
        var (n, _, c, _) = LoadNative();
        int badges = Enumerable.Range(0, n.Window.Tabs.Count).Single(i => n.Window.Tabs[i].Badges);
        var (x, y) = n.Entity.LocalToGlobal(CharacterWindow.TabX + badges * CharacterWindow.TabStep + 10, CharacterWindow.TabY + 10);
        n.Player.MouseMove(x, y);
        n.Player.MouseButton(true);
        n.Player.MouseButton(false);
        Assert.That(c.ShownBag, Is.EqualTo(MyInfoController.GemBag));
        Assert.That(n.Window.Binding(0), Does.StartWith(MyInfoController.GemBag));
        Assert.That(n.Window.LookOf(2).Item.Empty, Is.False, "the chat balloon badge");
    }
}
