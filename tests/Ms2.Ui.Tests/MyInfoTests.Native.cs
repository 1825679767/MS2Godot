using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Touch;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The character window drawn without its movie, over the same controller (<see cref="CharacterWindowHost"/>).</summary>
public partial class MyInfoTests
{
    static (CharacterWindowHost N, UiHost H, MyInfoController C, MyCharacter Me) LoadNative(Action<MyInfoController> setup = null, bool other = false)
    {
        var model = NewModel();
        model.HasLocalPlayer = true;
        var me = UiFixture.Character();
        var c = new MyInfoController { PcInfoDialog = other, Record = () => me.ToPcInfo(0), StatPoints = me.StatPoints };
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

    static void ClickAt(CharacterWindowHost n, double x, double y)
    {
        var (sx, sy) = n.Entity.LocalToGlobal(x, y);
        n.Player.MouseMove(sx, sy);
        n.Player.MouseButton(true);
        n.Player.MouseButton(false);
        n.Player.Tick();
    }

    /// <summary>The window with long lists: ten titles of which five show, and more stats than the page holds.</summary>
    static void LongLists(CharacterWindowHost n)
    {
        ICharacterWindow w = n.Window;
        if (!n.Window.Wide)
        {
            var (x, y, width, height) = n.Window.Box(CharacterSpot.Detail);
            ClickAt(n, x + width / 2, y + height / 2);
        }
        Assert.That(n.Window.Wide, Is.True);
        w.SetStats(new[] { 9, 24, 18 }.SelectMany((count, g) => Enumerable.Range(0, count).Select(i => new CharacterStat(g, i, "s", "1", "-"))).ToArray());
        w.SetTitles(Enumerable.Range(0, 10).Select(i => new CharacterTitle((uint)i * 100, "t" + i)).ToArray(), 0, 5, true);
    }

    /// <summary>What a finger finds in the native character window, one's own and another player's: the buttons that work, the two
    /// that spend or give back stat points only when hit themselves, the slots, and the lists with their rows.</summary>
    [Test, GameData]
    public void AFingerFindsTheNativeCharacterWindowsParts()
    {
        Packs();
        foreach (bool other in new[] { false, true })
        {
            var (n, _, c, _) = LoadNative(other: other);
            var w = n.Window;
            WindowLook At(double x, double y) { var (sx, sy) = n.Entity.LocalToGlobal(x, y); return n.Look(sx, sy); }
            int worn = Enumerable.Range(0, w.SlotCount).First(i => c.ItemIn(w.Binding(i)) != 0), empty = Enumerable.Range(0, w.SlotCount).First(i => c.ItemIn(w.Binding(i)) == 0);
            foreach (int slot in new[] { worn, empty })
            {
                var (x, y) = w.SlotPlace(slot);
                Assert.That(At(x + 30, y + 30), Is.EqualTo(new WindowLook(FingerHit.Target, FingerSpot.Slot, 0, false, slot == worn && !other)), $"slot {slot}, other {other}");
            }
            LongLists(n);
            ((ICharacterWindow)w).SetStatPoint(0, "s", "1", false, true);
            ((ICharacterWindow)w).SetStatPoint(1, "s", "1", false, false);
            var seen = new Dictionary<CharacterHit, WindowLook>();
            void Sweep()
            {
                seen.Clear();
                for (int y = 2; y < CharacterWindow.Height; y += 4)
                    for (int x = 2; x < w.Width; x += 4) seen.TryAdd(w.HitTest(x, y), At(x, y));
            }
            Sweep();
            foreach (var (h, look) in seen.Where(s => s.Key.Part is >= CharacterSpot.Close and <= CharacterSpot.Reset))
                Assert.That(look.Hit, Is.EqualTo(!w.Enabled(h.Part) ? FingerHit.None : h.Part == CharacterSpot.Reset ? FingerHit.Risky : FingerHit.Target), $"{h.Part}, other {other}");
            Assert.Multiple(() =>
            {
                Assert.That(seen.Keys.Select(h => h.Part), Does.Contain(CharacterSpot.Close).And.Contain(CharacterSpot.Detail));
                Assert.That(seen[new(CharacterSpot.StatPlus, 0)], Is.EqualTo(new WindowLook(FingerHit.Risky, FingerSpot.Handle)), "a point can be added, again and again while held");
                Assert.That(seen[new(CharacterSpot.StatPlus, 1)].Hit, Is.EqualTo(FingerHit.None), "none can");
                Assert.That(seen[new(CharacterSpot.Tab, 0)].Hit, Is.EqualTo(FingerHit.Target));
                Assert.That(seen[new(CharacterSpot.Title)].Hit, Is.EqualTo(FingerHit.Target));
                Assert.That(seen[new(CharacterSpot.DragBar)], Is.EqualTo(new WindowLook(FingerHit.None, FingerSpot.Plain)));
                Assert.That(seen[new(CharacterSpot.Avatar)], Is.EqualTo(new WindowLook(FingerHit.None, w.AvatarShown ? FingerSpot.Turn : FingerSpot.Plain)), "a drag turns the character");
                Assert.That(seen[new(CharacterSpot.StatLine, 0)], Is.EqualTo(new WindowLook(FingerHit.None, FingerSpot.Plain, CharacterWindow.StatRow)));
                Assert.That(seen[new(CharacterSpot.StatThumb)], Is.EqualTo(new WindowLook(FingerHit.Target, FingerSpot.Handle)));
                Assert.That(At(-20, -20).Hit, Is.EqualTo(FingerHit.None));
            });
            ClickAt(n, CharacterWindow.TitleX + 20, CharacterWindow.TitleY + 10);
            Assert.That(w.TitlesOpen, Is.True);
            Sweep();
            Assert.That(seen[new(CharacterSpot.TitleRow, w.FirstTitle)], Is.EqualTo(new WindowLook(FingerHit.Target, FingerSpot.Plain, CharacterWindow.ListRow)));
            Assert.That(seen[new(CharacterSpot.TitleThumb)].Spot, Is.EqualTo(FingerSpot.Handle));
            ((ICharacterWindow)w).SetTitles(new[] { new CharacterTitle(1, "t") }, 0, 1, false);
            Assert.That(At(CharacterWindow.TitleX + 20, CharacterWindow.TitleY + 10).Hit, Is.EqualTo(FingerHit.None), "a title that cannot be changed");
        }
    }

    /// <summary>A notch moves the stat list and the open title list by the lines of the scroll speed option, once and not by their square.</summary>
    [Test, GameData]
    public void AWheelNotchMovesTheNativeListsByTheLinesOfTheOption()
    {
        Packs();
        var (n, h, _, _) = LoadNative();
        h.Model.UiScrollSpeed = () => 3;
        LongLists(n);
        void Notch(double x, double y)
        {
            var (sx, sy) = n.Entity.LocalToGlobal(x, y);
            n.Player.MouseMove(sx, sy); n.Player.Tick();
            UiScrollPolicy.DispatchWheel(n.Player, -1, 3);
            n.Player.Tick();
        }
        Notch(CharacterWindow.StatX + 50, CharacterWindow.StatY + 100);
        Assert.That(n.Window.StatScroll, Is.EqualTo(3));
        ClickAt(n, CharacterWindow.TitleX + 20, CharacterWindow.TitleY + 10);
        Notch(CharacterWindow.ListX + 20, CharacterWindow.ListY + 10);
        Assert.That(n.Window.FirstTitle, Is.EqualTo(3));
    }

    [Test, GameData]
    public void ATooltipIsThereWithoutTheMouse()
    {
        Packs();
        var (n, _, c, _) = LoadNative();
        var w = n.Window;
        int worn = Enumerable.Range(0, w.SlotCount).First(i => c.ItemIn(w.Binding(i)) != 0), empty = Enumerable.Range(0, w.SlotCount).First(i => c.ItemIn(w.Binding(i)) == 0);
        Assert.Multiple(() =>
        {
            Assert.That(n.TooltipOf(new(CharacterSpot.Slot, worn)), Is.InstanceOf<IDictionary<string, object>>().And.Count.GreaterThan(0), "a worn item");
            Assert.That(n.TooltipOf(new(CharacterSpot.Slot, empty)), Is.Null, "an empty slot");
            Assert.That(n.TooltipOf(new(CharacterSpot.Slot, 99)), Is.Null, "no slot");
            Assert.That(n.TooltipOf(new(CharacterSpot.Tab, 0)), Is.EqualTo(w.Tabs[0].Tooltip));
            Assert.That(n.TooltipOf(new(CharacterSpot.StatPoint, 0)), Is.EqualTo(c.StatPointTooltipText(0)));
            Assert.That(n.TooltipOf(new(CharacterSpot.Body)), Is.Null);
        });
    }

    /// <summary>Title names with "$male:..,female:..$" words: the own list takes the local player's form (FUN_141b720b0 of no
    /// PC), another player's line the record's (FUN_141b72150, uipcinfodialog.cpp:1242), in both forms of the window.</summary>
    [Test, GameData("kms", "gms2")]
    public void ATitleNameTakesTheFormOfItsPlayer()
    {
        Packs();
        var tables = NewModel().Tables;
        int id = Enumerable.Range(10000001, 5000).FirstOrDefault(i => tables.TitleName(i, 0) != tables.TitleName(i, 1));
        Assert.That(id, Is.Not.Zero, "a title with two forms");
        string[] form = { tables.TitleName(id, 0), tables.TitleName(id, 1) };
        Assert.That(form, Has.None.Contains("$").And.None.Empty);
        foreach (int gender in new[] { 0, 1 })
            foreach (bool local in new[] { true, false })
            {
                PcInfo Record(MyCharacter me)
                {
                    me.Titles.Clear(); me.Titles.Add((uint)id); me.Title = id;
                    var r = me.ToPcInfo(0);
                    r.IsLocal = local; r.Gender = (byte)gender;
                    return r;
                }
                // the local player is of the other gender when the window shows somebody else
                void Set(MyInfoController c, MyCharacter me) { var r = Record(me); c.Record = () => r; }
                localGender = local ? gender : 1 - gender;
                try
                {
                    var me = UiFixture.Character();
                    var (n, _, _, _) = LoadNative(x => Set(x, me), !local);
                    Assert.That(n.Window.TitleText, Is.EqualTo(form[gender]), $"native, gender {gender}, local {local}");
                    var (h, _, _, errors) = Load(null, m => { var c = new MyInfoController { PcInfoDialog = !local, StatPoints = m.StatPoints }; Set(c, m); return c; });
                    Assert.That(errors, Is.Empty);
                    var menu = h.Child("m_title");
                    Assert.That(Rt.ToString(h.Get(h.Invoke(h.Get(menu, "dataProvider"), "requestItemAt", h.Get(menu, "selectedIndex")), "label")), Is.EqualTo(form[gender]), $"movie, gender {gender}, local {local}");
                }
                finally { localGender = 0; }
            }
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

    /// <summary>A window opens over the resting mouse and closes again: the worn item under the mouse has its tooltip back,
    /// though the mouse did not move.</summary>
    [Test, GameData]
    public void TheTooltipComesBackWhenAWindowOverTheMouseCloses()
    {
        Packs();
        var (n, _, c, _) = LoadNative();
        var p = n.Player;
        int tips = 0;
        var ext = p.External;
        p.External = (id, args) => { if (id == "Tooltip" && "createTooltip".Equals(args[0])) tips++; return ext(id, args); };
        int worn = Enumerable.Range(0, n.Window.SlotCount).First(i => c.ItemIn(n.Window.Binding(i)) != 0);
        var (x, y) = OnStage(n, worn);
        p.MouseMove(x, y); p.Tick();
        var on = n.Window.Hover;
        Assert.That((on.Part, on.Index, tips), Is.EqualTo((CharacterSpot.Slot, worn, 1)));
        p.MouseRetest(true); p.Tick();
        Assert.That(n.Window.Hover, Is.Not.EqualTo(on), "covered");
        p.MouseRetest(false); p.Tick();
        Assert.That((n.Window.Hover, tips), Is.EqualTo((on, 2)));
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

    // the window's objects stay in this frame: the test keeps only the controller and weak references
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static (MyInfoController C, WeakReference Window, WeakReference Player, WeakReference Runtime) ClosedNative(bool other)
    {
        var (n, h, c, _) = LoadNative(other: other);
        Assert.That(n.Window.Tabs, Is.Not.Empty, "the window was filled");
        n.Reset();
        h.Unload();
        h.Release();
        n.Release();
        return (c, new WeakReference(n.Window), new WeakReference(n.Player), new WeakReference(n.Player.RT));
    }

    [Test, GameData]
    public void AClosedNativeWindowsControllerKeepsNoWindow([Values] bool other)
    {
        Packs();
        var (c, window, player, runtime) = ClosedNative(other);
        for (int i = 0; i < 3; i++) { GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true); GC.WaitForPendingFinalizers(); }
        string slot = c.GetBagSlotBindings(other ? MyInfoController.PcEquipBag : MyInfoController.EquipBag).First(n => c.WornSlot(n) != null);
        Assert.Multiple(() =>
        {
            Assert.That(window.IsAlive, Is.False, "the window");
            Assert.That(player.IsAlive, Is.False, "its player");
            Assert.That(runtime.IsAlive, Is.False, "and its runtime");
            // what the game still tells or asks a closed window's controller
            Assert.That(() => c.MarkChanged(1000), Throws.Nothing);
            Assert.That(() => c.MarkDirty(1000), Throws.Nothing);
            Assert.That(() => c.Process(5000), Throws.Nothing);
            Assert.That(() => c.OtherStatsChanged(1000), Throws.Nothing);
            Assert.That(() => c.OnStreamerModeChanged(), Throws.Nothing);
            Assert.That(() => c.RefreshProfileImage(), Throws.Nothing);
            Assert.That(() => c.RefreshSlot(slot), Throws.Nothing);
            Assert.That(() => c.TodayMemoChanged("a"), Throws.Nothing);
            Assert.That(() => c.Close(), Throws.Nothing);
        });
    }

    /// <summary>Another player's window (UIPCInfoDialog) is for looking: nothing worn there can be dragged, and a drop from or onto
    /// it sends nothing. The client does not check it: a dragged badge took the local player's own off its slot.</summary>
    [Test, GameData]
    public void AnotherPlayersThingsCannotBeMoved()
    {
        Packs();
        var sent = new List<string>();
        var boxes = new List<MessageBoxData>();
        var view = new InventoryView(new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 4 });
        view.RequestEquip = (_, _, _) => sent.Add("equip");
        view.RequestUnequip = _ => sent.Add("unequip");
        view.RequestSwapEquip = (_, _) => sent.Add("swap");
        view.RequestEquipGem = (_, _) => sent.Add("gem on");
        view.RequestUnequipGem = _ => sent.Add("gem off");
        var me = UiFixture.Character();
        void Set(MyInfoController c)
        {
            c.Inventory = view; c.ShowBox = boxes.Add; c.LocalPlayerDead = () => true;
            c.Record = () => { var r = me.ToPcInfo(0); r.IsLocal = false; return r; };
        }
        var (n, _, native, _) = LoadNative(Set, true);
        var (_, movie, _, _) = Load(Set, x => new MyInfoController { PcInfoDialog = true, StatPoints = x.StatPoints });
        var bag = new InventoryController { View = view, ShowBox = boxes.Add };
        foreach (var c in new[] { native, movie })
            foreach (int tab in new[] { 0, 2 })
            {
                c.OnCallback("onChangeTab", new object[] { tab });
                var worn = c.GetBagSlotBindings(c.ShownBag).Where(b => c.ItemIn(b) != 0).ToList();
                Assert.That(worn, Is.Not.Empty, "something worn on tab " + tab);
                foreach (var name in worn)
                {
                    var members = new List<(string, object)>();
                    Assert.That(c.SlotMembers(name, members), Is.True);
                    Assert.That(members, Has.Some.EqualTo(("disableDrag", (object)1)), name);
                    c.OnCallback("notifySlotUse", new object[] { name, 1 });
                    c.SlotDroppedOn(name, name, c);
                    bag.SlotDroppedOn(InventoryController.SlotName(0), name, c);
                }
            }
        native.OnCallback("onChangeTab", new object[] { 0 });
        Assert.That(Enumerable.Range(0, n.Window.SlotCount).Where(i => !n.Window.LookOf(i).Item.Empty).Select(i => n.Window.LookOf(i).Item.NoDrag), Is.Not.Empty.And.All.True);
        Assert.That(sent, Is.Empty);
        Assert.That(boxes, Is.Empty, "a dead player is told nothing about gear that is not theirs");
    }

    /// <summary>Streamer mode hides name, guild and home the same way as the original window, and an open window follows the switch,
    /// another player's and the own one.</summary>
    [Test, GameData]
    public void StreamerModeHidesWhoItIs([Values] bool other)
    {
        Packs();
        const string name = "Somebody", guild = "Lanterns", home = "Lakeside 7";
        var me = UiFixture.Character();
        void Set(MyInfoController c) => c.Record = () =>
        {
            var r = me.ToPcInfo(0);
            r.IsLocal = !other; r.Name = name; r.GuildName = guild; r.HomeAddress = home;
            return r;
        };
        var (n, nh, native, _) = LoadNative(Set, other);
        var (mh, movie, _, _) = Load(Set, x => new MyInfoController { PcInfoDialog = other, StatPoints = x.StatPoints });
        string Movie(string child) => Rt.ToString(mh.Get(mh.Child(child), "text"));
        void Switch(bool on)
        {
            foreach (var (h, c) in new[] { (nh, native), (mh, movie) })
            {
                h.Model.StreamerMode = () => on;
                c.OnStreamerModeChanged();
            }
        }
        var w = n.Window;
        foreach (bool on in new[] { false, true, false })
        {
            Switch(on);
            string all = string.Join("|", w.Name, w.Guild, w.Home);
            Assert.Multiple(() =>
            {
                Assert.That(w.Guild, Is.EqualTo(Movie("m_guild")), $"guild, on={on}");
                Assert.That(w.Home, Is.EqualTo(Movie("m_address")), $"home, on={on}");
                foreach (var real in new[] { name, guild, home })
                    Assert.That(all, on ? Does.Not.Contain(real) : Does.Contain(real), $"on={on}");
                if (on) Assert.That(w.Name, Does.StartWith(other ? StreamerMode.NeutralPlayerLabel : StreamerMode.NeutralSelfLabel));
            });
        }
    }

    /// <summary>A title without a name has no row: the shown title stays the selected one.</summary>
    [Test, GameData]
    public void ATitleWithoutANameDoesNotMoveTheSelection()
    {
        Packs();
        var tables = NewModel().Tables;
        uint nameless = (uint)Enumerable.Range(90000000, 1000).First(i => tables.TitleName(i, 0).Length == 0);
        uint[] named = Enumerable.Range(10000001, 5000).Where(i => tables.TitleName(i, 0).Length > 0).Take(3).Select(i => (uint)i).ToArray();
        var me = UiFixture.Character();
        me.Titles.Clear(); me.Titles.Add(nameless); foreach (var id in named) me.Titles.Add(id);
        foreach (uint shown in named)
        {
            me.Title = (int)shown;
            string name = tables.TitleName((int)shown, 0);
            var (n, _, _, _) = LoadNative(c => c.Record = () => me.ToPcInfo(0));
            Assert.That(n.Window.TitleText, Is.EqualTo(name));
            var (h, _, _, _) = Load(c => c.Record = () => me.ToPcInfo(0));
            var menu = h.Child("m_title");
            Assert.That(Rt.ToString(h.Get(h.Invoke(h.Get(menu, "dataProvider"), "requestItemAt", h.Get(menu, "selectedIndex")), "label")), Is.EqualTo(name), "movie");
        }
    }

    /// <summary>A fight starts while the plus button is held: one box says so, not one per repeat; the next press asks again.</summary>
    [Test, GameData]
    public void AHeldPlusButtonIsRefusedOnce()
    {
        Packs();
        var probe = new StatPointProbe();
        var (_, _, c, _) = LoadNative(probe.Hook);
        probe.Battle = true;
        for (int i = 0; i < 5; i++) c.OnCallback("onAddStatPointRepeat", new object[] { 1 });
        Assert.That(probe.Boxes, Has.Count.EqualTo(1));
        c.OnCallback("onAddStatPointStop", new object[] { 1 });
        c.OnCallback("onAddStatPointRepeat", new object[] { 1 });
        Assert.That(probe.Boxes, Has.Count.EqualTo(2));
        Assert.That(probe.Sent, Is.Empty);
    }

    /// <summary>The server tells nothing of another player's shield: their row has no value. The client put the own one there.</summary>
    [Test, GameData("kms")]
    public void AnotherPlayersShieldRowDoesNotShowTheOwnShield()
    {
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("GMS2 data has no shield row");
        Packs();
        var me = UiFixture.Character();
        string Shown(bool own)
        {
            var (n, _, c, _) = LoadNative(x => { x.Shield = () => 1234; x.Record = () => { var r = me.ToPcInfo(0); r.IsLocal = own; return r; }; }, !own);
            return n.Window.Stats.Single(s => s.Name == c.Model.Tables.Common("s_pc_info_name_shield")).Value;
        }
        Assert.That((Shown(true), Shown(false)), Is.EqualTo(("1234", "-")));
    }

    /// <summary>Every row of the stat page, the stat points and the scores of every job read the same in both windows.</summary>
    [Test, GameData]
    public void EveryStatOfEveryJobReadsAsInTheMovie()
    {
        Packs();
        foreach (int job in new[] { 1, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110, 120 })
        {
            var me = UiFixture.Character();
            me.User.JobCode = job; me.User.Job = job * 10;
            var stats = Enumerable.Range(0, PlayerStat.Total).ToDictionary(i => (byte)i, i => new long[] { 1000 + 37 * i, i % 3 == 0 ? 1200 : 900, 1000 + 41 * i });
            me.Apply(new PlayerStat(1, stats));
            var (h, _, _, _) = Load(c => c.Record = () => me.ToPcInfo(0));
            var (n, _, _, _) = LoadNative(c => { c.Record = () => me.ToPcInfo(0); c.StatPoints = me.StatPoints; });
            var w = n.Window;
            string Text(object of, string field) => Rt.ToString(h.Get(h.Get(of, field), "text"));
            Assert.Multiple(() =>
            {
                var manager = h.Child("m_statLabelManager");
                int cells = 0;
                for (int g = 0; g < 3; g++)
                {
                    var group = h.Invoke(manager, "getChildAt", g);
                    for (int i = 0; i < (int)Rt.ToNumber(h.Get(group, "numChildren")) - 1; i++, cells++)
                    {
                        var cell = h.Invoke(group, "getChildAt", i + 1);
                        if (DataSets.Name == "cms2" && g == 1 && i >= 25)
                        {
                            // a place of the movie the client has no stat for
                            Assert.That(w.Stats.Any(s => s.Group == g && s.Index == i), Is.False);
                            Assert.That(Text(cell, "m_statValue"), Is.Null.Or.Empty.Or.EqualTo("null"));
                            cells--;
                            continue;
                        }
                        var row = w.Stats.Single(s => s.Group == g && s.Index == i);
                        Assert.That((row.Name, row.Value), Is.EqualTo((Text(cell, "m_statName"), Text(cell, "m_statValue"))), $"job {job} row {g}.{i}");
                    }
                }
                Assert.That(w.Stats, Has.Count.EqualTo(cells), "in groups of " + string.Join(", ", w.Stats.GroupBy(s => s.Group).Select(s => s.Count()))
                    + " and the movie's " + string.Join(", ", Enumerable.Range(0, 3).Select(g => Rt.ToNumber(h.Get(h.Invoke(manager, "getChildAt", g), "numChildren")) - 1)));
                for (int i = 0; i < CharacterWindow.PointRows; i++)
                {
                    var row = h.Child("m_statPoint" + (i + 1));
                    Assert.That((w.Point(i).Name, w.Point(i).Value), Is.EqualTo((Text(row, "m_Label"), Text(row, "m_point"))), $"job {job} point {i}");
                }
                Assert.That((w.Attack.Value, w.Defense.Value, w.ItemLevel.Value),
                    Is.EqualTo((Text(h.Child("m_attackInfo"), "value"), Text(h.Child("m_defenseInfo"), "value"), Text(h.Child("m_itemLevelInfo"), "value"))), $"job {job} scores");
                Assert.That(w.JobName, Is.EqualTo(Rt.ToString(h.Get(h.Child("m_job"), "text"))), $"job {job}");
            });
        }
    }

    /// <summary>The right button turns the character by the way of the mouse, inside the window or beside it; letting go beside the
    /// window, or a second press after a release nobody heard, leaves the character as it was turned.</summary>
    [Test, GameData]
    public void TheTurnedCharacterStaysWhereTheButtonIsLetGo([Values("inside", "beside", "unheard")] string how)
    {
        Packs();
        var (n, _, c, _) = LoadNative();
        var p = n.Player;
        var (x, y) = n.Entity.LocalToGlobal(CharacterWindow.AvatarX + CharacterWindow.AvatarWidth / 2, CharacterWindow.AvatarY + CharacterWindow.AvatarHeight / 2);
        var (left, _) = n.Entity.LocalToGlobal(0, 0);
        double to = how == "inside" ? x - 50 : left - 40;
        Assert.That(c.Avatar, Is.Not.Null);
        p.MouseMove(x, y);
        p.MouseButton(true, Player.RightButton);
        Assert.That(c.Avatar.Mode, Is.EqualTo(1), "the press takes the character");
        float start = c.Avatar.Angle.Z;
        p.MouseMove(to, y);
        float turned = c.Avatar.Angle.Z;
        Assert.That(turned, Is.Not.EqualTo(start), "the move turns it");
        p.MouseButton(how == "unheard", Player.RightButton);
        Assert.That(c.Avatar.Angle.Z, Is.EqualTo(turned), "after the release");
        p.MouseMove(x, y);
        Assert.That(c.Avatar.Angle.Z, Is.EqualTo(turned), "the turning is over");
        Assert.That(p.RT.Errors, Is.Empty);
    }
}
