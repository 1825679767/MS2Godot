using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The party search and its register page laid out for fingers, over the same controllers as the windows with a mouse.</summary>
public partial class PartySearchWindowTests
{
    sealed partial class Finder
    {
        public PhonePartySearchHost PhoneHost;
        public PhonePartyRegisterHost PageHost;
        public PhonePartySearchWindow Ph => PhoneHost.Window;
        public PhonePartyRegisterWindow Page => PageHost.Window;
        double clock;

        static PhoneKit Kit(int width, PhoneScreen? screen = null) => new(new PhoneMetrics(screen ?? PhonePartsTests.Phone, width), new PhonePartsTests.Letters());

        public Finder OpenPhone(PhoneScreen? screen = null)
        {
            C.Native = null;
            Host = Load(C, false, () => PhoneHost = new PhonePartySearchHost(C, new PhonePartySearchWindow(Kit(PhonePartySearchWindow.LayoutWidth, screen)) { Clock = () => clock }));
            Ph.Settle();
            return this;
        }
        public Finder OpenPage(PhoneScreen? screen = null)
        {
            R.Native = null;
            RegisterHost = Load(R, false, () => PageHost = new PhonePartyRegisterHost(R, new PhonePartyRegisterWindow(Kit(PhonePartyRegisterWindow.LayoutWidth, screen)) { Clock = () => clock }));
            Page.Settle();
            return this;
        }

        public static PhonePart Part(PhoneWindow w, PhoneArea area, string name)
        {
            w.Settle();
            var p = area.Find(name) ?? area.List?.Parts.FirstOrDefault(q => q.Name == name);
            Assert.That(p, Is.Not.Null, $"{name} in {area.Name}: {string.Join(", ", area.Parts.Select(q => q.Name))}");
            return p;
        }
        public void Tap(PhoneWindow w, PhoneArea area, string name, int times = 1)
        {
            var p = Part(w, area, name);
            bool still = area.Parts.Contains(p);
            if (!still) area.List.Show(p);
            var b = still ? p.Box : p.Box.Moved(area.List.View.X, area.List.View.Y - area.List.Scroll.Offset);
            for (int i = 0; i < times; i++)
            {
                w.MouseDown(b.X + b.W / 2.0, b.Y + b.H / 2.0);
                w.MouseUp(b.X + b.W / 2.0, b.Y + b.H / 2.0, false);
                clock += 0.05;
                w.Settle();
            }
            clock++;
        }
        public void Tap(string name, int times = 1) => Tap(Ph, Ph.List, name, times);
        public void TapPage(string name, int times = 1) => Tap(Page, Page.Page, name, times);
        public PhonePart Part(string name) => Part(Ph, Ph.List, name);
        public PhonePart PagePart(string name) => Part(Page, Page.Page, name);
        public void TypeSearch(string text) { Tap(Ph, Ph.Bar, "search"); Host.Player.TypeInto(((PhoneTextLine)W.Line).Field, text); }
        public void TypePage(string text) { TapPage("title"); RegisterHost.Player.TypeInto(((PhoneTextLine)Made.Line).Field, text); }
    }

    [Test, GameData]
    public void TheButtonsOfAListingAskOnceAndSayWhyTheyDoNot()
    {
        var f = new Finder().OpenPhone();
        f.Answer(4);
        f.Take();
        Assert.That(f.Part("join 100").Look, Is.EqualTo(PhoneLook.Yellow));
        f.Tap("join 100", 3);
        Assert.That(f.Take(), Is.EqualTo(new IOutPacket[] { new PartyRecruitJoinRequest(10, "Leader0", 100) }));
        Assert.That(f.Part("join 100").Why, Is.Not.Null.And.Not.Empty, "the answer is waited for");
        Assert.That(f.Ph.List.List.Parts.Any(p => p.Name == "join 101"), Is.False, "only its leader lets one in");
        foreach (string own in new[] { "join 102", "whisper 102" }) { Assert.That(f.Part(own).Why, Is.EqualTo("cb35{0}")); f.Tap(own); }
        Assert.That((f.Take().Length, f.Whispers.Count), Is.EqualTo((0, 0)));
        f.Tap("whisper 103");
        Assert.That(f.Whispers, Is.EqualTo(new[] { "Leader3" }));
    }

    [Test, GameData]
    public void ATapOnAListingOpensItsLeadersMenuThere()
    {
        var f = new Finder().OpenPhone();
        f.PhoneHost.Place(100, 50, 2);
        f.Answer(4);
        f.Tap("listing 103");
        Assert.That(f.Menus.Select(m => m.Id), Is.EqualTo(new long[] { 303 }));
        var b = f.Part("listing 103").Box.Moved(f.Ph.List.List.View.X, f.Ph.List.List.View.Y - f.Ph.List.List.Scroll.Offset);
        Assert.That(f.Menus[0].X, Is.EqualTo((b.X + b.W / 2.0 - 100) / 2).Within(1));
        Assert.That(f.Menus[0].Y, Is.EqualTo((b.Y + b.H / 2.0 - 50) / 2).Within(1));
        Assert.That(f.Take(), Has.None.InstanceOf<PartyRecruitJoinRequest>());
    }

    [Test, GameData]
    public void ThePagesTheSortsAndTheRefreshSendWhatTheMouseSends()
    {
        var f = new Finder().OpenPhone();
        Assert.That(f.Part("page back").Why, Is.Not.Null.And.Not.Empty);
        f.Answer(12);
        f.Take();
        f.Tap("page on", 3);
        f.Answer(3, 12);
        Assert.That(f.Searches(), Is.EqualTo(new[] { Asked(2) }));
        Assert.That((f.Part("page").Texts[0].Text, f.Part("listing 112").Texts.Count, f.Part("page on").Why == null, f.Part("page back").Why), Is.EqualTo(("2", 3, false, (string)null)));
        f.Tap("page back");
        Assert.That((f.Part("page").Texts[0].Text, f.Take().Length), Is.EqualTo(("1", 0)));
        f.Tap("sort 1"); f.Tap("sort 1");
        f.Answer(2);
        Assert.That(f.Searches(), Is.EqualTo(new[] { Asked(sort: PartySearchDialogController.SortKind(1)) }));
        f.Tap("refresh", 2);
        f.Answer(2);
        Assert.That(f.Searches(), Has.Length.EqualTo(1));
    }

    [Test, GameData]
    public void TheSearchGoesOutOnceWhenItsFieldIsLeft([Values] bool enter)
    {
        var f = new Finder().OpenPhone();
        f.Answer(4);
        f.Take();
        f.TypeSearch("raid");
        Assert.That(f.Ph.SearchFocused);
        if (enter) Assert.That(f.C.EnterKey(), Is.True); else Assert.That(f.W.StepBack(), Is.True);
        Assert.That(f.W.Line.Focused, Is.False, "the keyboard goes");
        f.Answer(0);
        Assert.That(f.Searches(), Is.EqualTo(new[] { Asked(text: "raid") }));
        f.Ph.Settle();
        Assert.That(string.Join(" ", f.Ph.List.Parts.Where(p => p.Name.StartsWith("notice ")).SelectMany(p => p.Texts).Select(t => t.Text)), Is.EqualTo("cb32raid"));
        f.Tap(f.Ph, f.Ph.Bar, "search");
        Assert.That(f.W.StepBack(), Is.True);
        f.Now += PartySearchDialogController.SearchDelayMs;
        f.C.Tick();
        Assert.That(f.Searches(), Is.Empty, "the same text is not searched again");
        f.Tap(f.Ph, f.Ph.Bar, "clear search");
        f.Answer(4);
        Assert.That(f.Searches(), Is.EqualTo(new[] { Asked() }));
        Assert.That(f.W.StepBack(), Is.False, "then the window closes");
    }

    [Test, GameData]
    public void AListingIsMadeOnceAndOnlyRemovedAfterwards()
    {
        var f = new Finder().OpenPhone().OpenPage();
        f.TypePage("my raid");
        f.TapPage("count 1");
        f.TapPage("check");
        bool joins = f.Made.AutoJoin;
        f.TapPage("do", 3);
        Assert.That(f.Take().OfType<PartyRecruitRegisterRequest>(), Is.EqualTo(new[] { new PartyRecruitRegisterRequest("my raid", joins, 6) }));

        f = new Finder();
        f.Book.Apply(new PartyRecruitRegistered(Listing(2)));
        f.OpenPhone().OpenPage();
        Assert.That(f.PagePart("title").Label, Is.EqualTo("title 2"));
        foreach (string part in new[] { "title", "count 1", "check" }) f.TapPage(part);
        Assert.That((f.Made.Line.Focused, f.Made.AutoJoin, f.Made.Counts[f.Made.Chosen]), Is.EqualTo((false, true, "4")));
        Assert.That(f.PagePart("check").Why, Is.EqualTo("s_ms2godot_party_listed"));
        f.Take();
        f.TapPage("do", 2);
        Assert.That((f.Take().Length, f.Boxes.Count), Is.EqualTo((0, 1)), "the box asks once");
        f.R.OnMessageBox(null, 0, f.Boxes[0].Extra);
        Assert.That(f.Take(), Is.EqualTo(new IOutPacket[] { new PartyRecruitRemoveRequest() }));
    }

    [Test, GameData]
    public void WhatIsTypedOutlivesTheFormOfThePage()
    {
        var f = new Finder().OpenPhone().OpenPage();
        f.TypePage("half a title");
        f.TapPage("count 2");
        f.R.KeepTyped();
        f.OpenRegister();
        Assert.That((f.PcMade.Title, f.PcMade.Chosen), Is.EqualTo(("half a title", 2)));
        f.R.KeepTyped();
        f.OpenPage();
        Assert.That((f.Made.Title, f.Made.Chosen), Is.EqualTo(("half a title", 2)));
    }

    static readonly PhoneScreen[] Screens = [PhonePartsTests.Phone, new(2400, 1080, 400, Left: 100), new(1280, 720, 267)];

    [Test, GameData]
    public void NothingReachesOverItsPlaceOnAnyScreen([ValueSource(nameof(Screens))] PhoneScreen screen)
    {
        var f = new Finder().OpenPhone(screen).OpenPage(screen);
        f.Answer(12);
        foreach (var (w, area) in new (PhoneWindow, PhoneArea)[] { (f.Ph, f.Ph.List), (f.Page, f.Page.Page) })
        {
            w.Settle();
            foreach (var p in area.Parts)
            {
                Assert.That(p.Box.X >= area.Box.X && p.Box.Right <= area.Box.Right && p.Box.Y >= area.Box.Y && p.Box.Bottom <= area.Box.Bottom, $"{p.Name} {p.Box} in {area.Box}");
                if (p.Kind == PhoneKind.Button) Assert.That(Math.Min(p.Box.W, p.Box.H), Is.GreaterThanOrEqualTo(w.M.Tap), p.Name + " is a finger wide");
            }
        }
        var l = f.Ph.List.List;
        foreach (var p in l.Parts) Assert.That(p.Box.X >= 0 && p.Box.Right <= l.View.W, $"{p.Name} {p.Box} in {l.View}");
        Assert.That(l.View.H, Is.GreaterThanOrEqualTo(2 * l.Row - f.Ph.M.Gap), "two listings at least show whole");
    }
}
