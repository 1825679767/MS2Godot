using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The choice of the guild's house drawn by the engine, for the mouse and for fingers, over the controller and the guild's
/// state of the movie's window, on both data sets.</summary>
[DataFixture]
public partial class GuildHouseWindowTests
{
    static GuildBook Guild(bool master)
    {
        var packs = TestData.Packs(DataSets.Dir());
        var b = GuildWindowTests.Guild(master);
        b.Houses = new GuildHouseTable(packs, e => FeatureElements.IsAvailable(packs, e));
        b.FeatureEnabled = static _ => true;
        b.LevelByExp = static _ => 99;
        b.Info.Fund = int.MaxValue;
        Have(b, 2, 1);
        return b;
    }

    static void Have(GuildBook b, int level, int theme) => b.Apply(new GuildMessage(0x39) { Name = "Ma", HouseLevel = level, HouseTheme = theme });

    sealed class Bench
    {
        public readonly GuildBook Book;
        public readonly GuildHouseUpgradeDialogController C;
        public readonly List<IOutPacket> Sent = new();
        public readonly List<MessageBoxData> Boxes = new();
        public readonly GuildHouseWindow Pc;
        public readonly PhoneGuildHouseWindow Phone;
        public readonly NativeWindowHost Host;
        public double Now = 100, Ms = 1000;
        public GuildHouseModel Model => C.Native;

        public Bench(bool phone, bool master = true, double text = 1, PhoneScreen? screen = null)
        {
            var tables = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
            Book = Guild(master);
            Book.Send = Sent.Add;
            Book.ClockMs = () => (long)Ms;
            Book.TickMs = () => (uint)Ms;
            C = new GuildHouseUpgradeDialogController(Book) { CommonByKey = key => tables.Common(key) ?? "", StringTableText = tables.StringTableText, PlayerName = () => "Ma", ShowBox = Boxes.Add };
            if (phone)
            {
                Phone = new PhoneGuildHouseWindow(new PhoneKit(new PhoneMetrics(screen ?? PhonePartsTests.Phone, PhoneGuildPages.LayoutWidth, text), new PhonePartsTests.Letters()))
                    { Clock = () => Now, PictureShape = static _ => 2 };
                Host = new PhoneGuildHouseHost(C, Phone);
            }
            else { var h = new GuildHouseWindowHost(C); (Host, Pc) = (h, h.Window); }
            (Host.Player.StageW, Host.Player.StageH) = (1920, 1080);
            Assert.That(new UiHost(Host.Player, C, new UiModel(tables) { HasLocalPlayer = true }).Load(), Is.True);
            Pc?.Picture.SetSize(960, 480);
            Settle();
        }

        public void Settle() { for (int i = 0; i < 10; i++) Host.Advance(0.05); Phone?.Settle(); Pc?.TakeDirty(); }

        public void Press(double x, double y, int times = 1)
        {
            for (int i = 0; i < times; i++) { Pc.MouseDown(x, y); Pc.MouseUp(x, y); }
        }
        public void Press(in ChatRect r, int times = 1) => Press(r.X + r.W / 2, r.Y + r.H / 2, times);

        public PhonePart Part(PhoneArea area, string name) { Phone.Settle(); return area.Find(name); }
        public void Tap(PhoneArea area, string name, int times = 1)
        {
            var p = Part(area, name);
            Assert.That(p, Is.Not.Null, name + " is there");
            var b = area.Parts.Contains(p) ? p.Box : p.Box.Moved(area.List.View.X, area.List.View.Y - area.List.Scroll.Offset);
            for (int i = 0; i < times; i++)
            {
                Phone.MouseDown(b.X + b.W / 2.0, b.Y + b.H / 2.0);
                Phone.Settle();
                Phone.MouseUp(b.X + b.W / 2.0, b.Y + b.H / 2.0, false);
                Now += 0.05;
            }
            Now++;
        }

        public void Level(int level) { if (Pc != null) Press(GuildHouseWindow.LevelBox(level - 1)); else Tap(Phone.Tabs, "level " + level); }
        public void Theme(int theme) { if (Pc != null) Press(GuildHouseWindow.ThemeBox(theme - 1)); else Tap(Phone.List, "house " + theme); }
        public bool HasBuy => Pc != null ? Pc.HitTest(GuildHouseWindow.Buy.X + 5, GuildHouseWindow.Buy.Y + 5).Part == GuildHousePart.Buy : Part(Phone.Detail, "buy") != null;
        public bool CanBuy => Pc != null ? HasBuy && Pc.Takes(GuildHousePart.Buy) : Part(Phone.Detail, "buy") is { Why: null };
        /// <summary>A double press comes to one: the question covers the window with a mouse, and a finger's second tap counts for nothing.</summary>
        public void Buy() { if (Pc != null) Press(GuildHouseWindow.Buy); else Tap(Phone.Detail, "buy", 2); }
        public void Say(int button) { var b = Boxes.Single(); Boxes.Clear(); b.Callback(button, b); }
        public void Refuse() => Book.Apply(new GuildMessage(0x4f) { ErrorKind = 1, ErrorCode = 1 });
        public string Text => string.Join("|", Phone.Areas.SelectMany(static a => a.Parts.Concat(a.List?.Parts ?? Enumerable.Empty<PhonePart>())).SelectMany(static p => p.Texts).Select(static t => t.Text));
    }

    static readonly bool[] Forms = { false, true };

    [Test, GameData]
    public void ItOpensOnTheGuildsHouseWithoutAButton()
    {
        foreach (bool phone in Forms)
        {
            var b = new Bench(phone);
            Assert.That((b.C.Level, b.C.Theme, b.Model.Levels), Is.EqualTo((2, 1, 5)), "phone " + phone);
            Assert.That((b.Model.Themes.Count, b.HasBuy), Is.EqualTo((2, false)));
            Assert.That(b.Model.House.Facilities, Has.Count.EqualTo((b.Book.Houses.Get(2, 1).Facilities.Count + 1) / 2));
            b.Level(1);
            Assert.That((b.C.Level, b.C.Theme, b.HasBuy), Is.EqualTo((1, 1, false)), "a lower level is not for sale");
        }
    }

    /// <summary>Every house of the table can be chosen, and says what the movie's window says of it.</summary>
    [Test, GameData]
    public void EveryHouseShowsItsNamePictureAndOffer()
    {
        foreach (bool phone in Forms)
        {
            var b = new Bench(phone);
            foreach (var (level, theme) in b.Book.Houses.Keys())
            {
                b.Level(level); b.Theme(theme);
                var house = b.Book.Houses.Get(level, theme);
                Assert.That((b.C.Level, b.C.Theme, b.Model.House.Image), Is.EqualTo((level, theme, house.ImagePath)));
                Assert.That(b.Model.House.Name, Is.Not.Empty);
                Assert.That(b.HasBuy, Is.EqualTo(level > 2 || level == 2 && theme != 1), $"{level}/{theme}");
                if (b.HasBuy) Assert.That(b.Model.House.Offer, Does.Contain(b.C.GroupText(level > 2 ? house.UpgradeCost : house.RethemeCost)));
                if (phone) Assert.That(b.Text, Does.Contain(b.Model.House.Area));
            }
            Assert.That(b.Sent, Is.Empty, "looking at houses asks the server nothing");
        }
    }

    /// <summary>The button asks once; no and closing the question send nothing, yes sends once. It rests until the answer: a refusal frees it, an
    /// answer that does not come does after a while, and the guild's new house has no button.</summary>
    [Test, GameData]
    public void BuyingAsksFirstAndIsSentOnce()
    {
        foreach (bool phone in Forms)
            foreach (var (level, theme, sends, now) in new[] { (2, 2, typeof(GuildHouseThemeRequest), (2, 2)), (3, 2, typeof(GuildHouseUpgradeRequest), (3, 2)) })
            {
                string what = $"phone {phone}, {level}/{theme}: ";
                var b = new Bench(phone);
                b.Level(level); b.Theme(theme);
                b.Buy();
                Assert.That((b.Boxes.Count, b.Sent.Count), Is.EqualTo((1, 0)), what + "asks");
                b.Say(1);
                Assert.That((b.Sent.Count, b.CanBuy), Is.EqualTo((0, true)), what + "no");
                b.Buy();
                b.Say(0);
                Assert.That(b.Sent.Select(static p => p.GetType()), Is.EqualTo(new[] { sends }), what + "yes");
                Assert.That((b.HasBuy, b.CanBuy), Is.EqualTo((true, false)), what + "rests");
                b.Buy();
                Assert.That((b.Boxes.Count, b.Sent.Count), Is.EqualTo((0, 1)), what + "nothing more while the answer is out");
                b.Refuse();
                Assert.That((b.CanBuy, b.C.Level, b.C.Theme), Is.EqualTo((true, level, theme)), what + "refused");
                b.Ms += 2000;
                b.Buy(); b.Say(0);
                Assert.That((b.Sent.Count, b.CanBuy), Is.EqualTo((2, false)), what + "again");
                b.Ms += GuildBook.WaitMs + 1; b.Book.Update();
                Assert.That(b.CanBuy, Is.True, what + "the answer does not come");
                Have(b.Book, now.Item1, now.Item2);
                Assert.That((b.HasBuy, b.C.Level, b.C.Theme), Is.EqualTo((false, level, theme)), what + "the late answer: it is the guild's house now");
            }
    }

    /// <summary>A theme's price is one of the house's level: a yes given after the house was raised changes nothing.</summary>
    [Test, GameData]
    public void AThemeAskedForAtAnotherLevelIsNotBought()
    {
        foreach (bool phone in Forms)
        {
            var b = new Bench(phone);
            b.Level(2); b.Theme(2);
            b.Buy();
            Have(b.Book, 3, 1);
            b.Say(0);
            Assert.That(b.Sent, Is.Empty, "phone " + phone);
        }
    }

    [Test, GameData]
    public void OnlyTheMasterBuys()
    {
        foreach (bool phone in Forms)
        {
            var b = new Bench(phone, master: false);
            b.Level(3);
            Assert.That((b.HasBuy, b.CanBuy), Is.EqualTo((true, false)));
            b.Buy();
            Assert.That((b.Boxes.Count, b.Sent.Count), Is.EqualTo((0, 0)));
            if (phone) Assert.That(b.Phone.Note.Hidden, Is.False, "and it is said why");
        }
    }

    /// <summary>A press that began on one house's button does not buy another one that came under it.</summary>
    [Test, GameData]
    public void APressIsForTheHouseItBeganOn()
    {
        var b = new Bench(false);
        b.Level(3);
        var r = GuildHouseWindow.Buy;
        b.Pc.MouseDown(r.X + 9, r.Y + 9);
        b.C.Pick(4, 1);
        b.Pc.MouseUp(r.X + 9, r.Y + 9);
        Assert.That(b.Boxes, Is.Empty);
    }

    /// <summary>The wheel makes the picture larger in ten steps to its own size, a drag moves it, it always fills its frame, and another
    /// house is shown whole again. What stands beside it does not move.</summary>
    [Test, GameData]
    public void ThePictureIsEnlargedDraggedAndShownWholeForAnotherHouse()
    {
        var b = new Bench(false);
        var v = b.Pc.Picture;
        var whole = v.Place;
        void Fills() { var p = v.Place; Assert.That(p.X <= v.X + 1e-6 && p.Y <= v.Y + 1e-6 && p.X + p.Width >= v.X + v.Width - 1e-6 && p.Y + p.Height >= v.Y + v.Height - 1e-6, Is.True, p.ToString()); }
        b.Pc.Wheel(v.X + 200, v.Y + 60, 1);
        Assert.That(v.Place.Width - whole.Width, Is.EqualTo((960 - whole.Width) / 10).Within(0.01));
        b.Pc.Wheel(v.X + 200, v.Y + 60, 20);
        Assert.That((v.Place.Width, v.Place.Height), Is.EqualTo((960.0, 480.0)));
        var at = v.Place;
        b.Pc.MouseDown(v.X + 200, v.Y + 60); b.Pc.MouseMove(v.X + 230, v.Y + 50); b.Pc.MouseUp(v.X + 230, v.Y + 50);
        Assert.That((Math.Round(v.Place.X - at.X, 6), Math.Round(v.Place.Y - at.Y, 6)), Is.EqualTo((30.0, -10.0)));
        b.Pc.MouseDown(v.X + 10, v.Y + 60); b.Pc.MouseMove(v.X + 900, v.Y + 900); b.Pc.MouseUp(v.X + 900, v.Y + 900);
        Fills();
        b.Pc.Wheel(v.X + 200, v.Y + 60, -20);
        Fills();
        Assert.That(v.Place.Width, Is.EqualTo(whole.Width).Within(0.01));
        b.Pc.Wheel(v.X + 200, v.Y + 60, 5);
        b.Level(3);
        Assert.That(v.Place.Width, Is.EqualTo(whole.Width).Within(0.01), "another house");
    }

    [Test, GameData]
    public void WhatALargeHouseHasScrollsByRows()
    {
        var b = new Bench(false);
        Assert.That((b.Pc.Scroll.Last, b.Pc.Takes(GuildHousePart.ScrollDown)), Is.EqualTo((0, false)));
        b.Level(5);
        int last = b.Model.House.Facilities.Count - GuildHouseWindow.ShownRows;
        Assert.That((last > 0, b.Pc.Scroll.Last), Is.EqualTo((true, last)));
        b.Pc.Wheel(500, 500, -1);
        Assert.That(b.Pc.Scroll.First, Is.GreaterThan(0));
        b.Level(4);
        Assert.That(b.Pc.Scroll.First, Is.EqualTo(0), "another house begins at its top");
    }

    /// <summary>A finger's tap on the picture shows it large in the list's place; Back leaves that first, and another level does too.</summary>
    [Test, GameData]
    public void ATapShowsThePictureLarge()
    {
        var b = new Bench(true);
        int closed = 0;
        b.Phone.CloseAsked = () => closed++;
        b.Tap(b.Phone.Detail, "wide picture");
        Assert.That((b.Phone.Large, b.Part(b.Phone.List, "large picture") != null, b.Part(b.Phone.List, "house 1")), Is.EqualTo((true, true, (PhonePart)null)));
        b.Phone.Back();
        Assert.That((b.Phone.Large, closed, b.Part(b.Phone.List, "house 1") != null), Is.EqualTo((false, 0, true)));
        b.Tap(b.Phone.Detail, "wide picture");
        b.Level(3);
        Assert.That(b.Phone.Large, Is.False);
        b.Phone.Back();
        Assert.That(closed, Is.EqualTo(1));
    }

    /// <summary>On every screen and text size: all buttons are large enough for a finger and nothing leaves its area.</summary>
    [Test, GameData]
    public void EveryButtonIsLargeEnoughForAFinger()
    {
        foreach (var screen in new[] { PhonePartsTests.Phone, new PhoneScreen(2400, 1080, 400, Left: 110), new PhoneScreen(1280, 720, 267, Left: 60) })
            foreach (double text in new[] { 1, 1.5 })
            {
                var b = new Bench(true, text: text, screen: screen);
                b.Level(5); b.Theme(5);
                b.Phone.Settle();
                foreach (var a in b.Phone.Areas.Where(static a => !a.Hidden))
                    foreach (var p in a.Parts.Concat(a.List?.Parts ?? Enumerable.Empty<PhonePart>()))
                    {
                        if (p.Tap != null) Assert.That(Math.Min(p.Box.W, p.Box.H) / (screen.Dpi / 25.4), Is.GreaterThanOrEqualTo(6.98), $"{screen} {text}: {p.Name}");
                        if (a.Parts.Contains(p) && a.Box.W > 0) Assert.That(p.Box.X >= a.Box.X && p.Box.Right <= a.Box.Right && p.Box.Y >= a.Box.Y && p.Box.Bottom <= a.Box.Bottom, Is.True, $"{screen} {text}: {p.Name} leaves {a.Name}");
                    }
                Assert.That(b.Phone.Detail.List.View.H, Is.GreaterThan(b.Phone.M.S(100)), $"{screen} {text}: room to read");
            }
    }

    /// <summary>A new layout or the option replaces the window while it is open: the old one's end does not take the new one away, and what the
    /// guild gets after the window has closed changes nothing.</summary>
    [Test, GameData]
    public void TheOldWindowsEndLeavesTheNewOne()
    {
        var b = new Bench(false);
        var old = b.Host;
        var next = new GuildHouseWindowHost(b.C);
        old.Release();
        Assert.That(b.C.Native, Is.SameAs(next.Window.Model));
        next.Release();
        Assert.That(b.C.Native, Is.Null);
        b.C.Close();
        Assert.DoesNotThrow(() => Have(b.Book, 4, 1));
    }

    /// <summary>An open window that nobody touches draws nothing.</summary>
    [Test, GameData]
    public void AtRestNothingIsDrawn()
    {
        foreach (bool phone in Forms)
        {
            var b = new Bench(phone);
            b.Settle();
            for (int i = 0; i < 30; i++) b.Host.Advance(0.05);
            Assert.That(phone ? b.Phone.Areas.Any(static a => a.Stale) || b.Phone.Counting : b.Pc.Dirty || b.Pc.Counting, Is.False);
        }
    }
}
