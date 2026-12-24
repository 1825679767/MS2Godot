using System;
using System.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class MyInfoTests
{
    const long WeddingNow = 1_700_000_000;

    static WeddingProxyState Wedding(byte state) => new(9, state, WeddingNow - 86400, WeddingNow - 30 * 86400L,
        new WeddingPartner(2, 1, "Fixture", true), new WeddingPartner(3, 4, "Partner", true), 0, "", "", "", "", Array.Empty<WeddingLogEntry>());

    /// <summary>vfunc_106 and GetWeddingTooltip (uipcinfodialog.cpp:1403, :804) over the own proxy (MyPC::vfunc_125, mypc.cpp:2886):
    /// the ring's frame per state, hidden for 0 and 5, and the state's tooltip naming the other partner.</summary>
    [Test]
    [GameData]
    public void TheWeddingRingShowsTheStateAndNamesThePartner()
    {
        Packs();
        WeddingProxyState proxy = null;
        var (h, c, me, errors) = Load(null, me => new MyInfoController
        {
            Record = () => WeddingManagerState.FillRecord(me.ToPcInfo(WeddingNow), proxy), StatPoints = me.StatPoints, ServerTime = () => WeddingNow,
        });
        var ring = h.Child("m_wedding");
        bool Shown() => Rt.ToBoolean(h.Get(ring, "visible"));
        Assert.That(Shown(), Is.False, "no wedding");
        string T(string key) => c.Model.Tables.Common(key) ?? "";
        string F(string key, params object[] a) => Ms2.Quest.ClientFormat.Format(T(key), a);
        var end = Ms2.Net.MsTime.LocalTm(WeddingNow + 6 * 86400);
        var expect = new (byte State, string Frame, string Text)[]
        {
            (1, "promise", F("s_wedding_state_promise", "Partner", F("s_common_year_month_day_hour", end.Year, end.Month, end.Day, end.Hour))),
            (2, "marriage", F("s_wedding_state_marriage", "Partner", 30)),
            (3, "coolingoff", F("s_wedding_state_coolingoff", "Partner")),
            (4, "coolingoff", F("s_wedding_state_coolingoff", "Partner")),
        };
        long now = 1000;
        foreach (var (state, frame, text) in expect)
        {
            proxy = Wedding(state);
            c.MarkChanged(now); c.Process(now); now += 1000;
            Assert.That(Shown(), Is.True, $"state {state}");
            Assert.That(Rt.ToString(h.Get(ring, "currentFrameLabel")), Is.EqualTo(frame));
            var tip = (h.Get(ring, "externalTooltipFunction") as AsFunction)?.Call(ring, Array.Empty<object>());
            if (text.Length == 0) { Assert.That(tip, Is.Null.Or.EqualTo(Undefined.Value), "a data set without the sentence: no empty box"); continue; }
            Assert.That(tip, Is.Not.Null, "a tooltip");
            Assert.That(Rt.ToString(h.Get(tip, "tooltip")), Is.EqualTo("export_common_tooltip_tooltipText"));
            Assert.That(Rt.ToString(h.Get(tip, "text")), Is.EqualTo(text));
            Assert.That(text, Does.Not.Contain("{"), "every number is filled in");
            TestContext.WriteLine($"{state}: {text}");
            c.Model.StreamerMode = () => true;
            string hidden = c.WeddingTooltipText();
            Assert.That(hidden, Does.Not.Contain("Partner"), "streamer mode hides the partner's name");
            Assert.That(hidden, Is.Not.Empty, "the rest of the text stays");
            c.Model.StreamerMode = () => false;
        }
        proxy = Wedding(5);
        c.MarkChanged(now); c.Process(now);
        Assert.That(Shown(), Is.False, "state 5");
        Assert.That(errors, Is.Empty);
    }

    /// <summary>Another player's window: the names are the record's, the partner the one that is not its own name.</summary>
    [Test]
    [GameData]
    public void AnotherPlayersRingNamesTheirPartner()
    {
        Packs();
        var data = new PcDataPack { Record = new() { Name = "Second", WeddingState = 2, WeddingName1 = "First", WeddingName2 = "Second", WeddingMarriageTime = WeddingNow - 5 * 86400 } };
        var remote = data.ToPcInfo();
        var req = new PcInfoRequests { FormatBuddy = _ => "" };
        var (_, c, _, _) = Load(null, _ => new MyInfoController { PcInfoDialog = true, Requests = req, Record = () => remote, ServerTime = () => WeddingNow });
        Assert.That(c.WeddingTooltipText(), Is.EqualTo(Ms2.Quest.ClientFormat.Format(c.Model.Tables.Common("s_wedding_state_marriage") ?? "", "First", 5)));
    }

    /// <summary>The tooltip is html: a partner's name with markup in it is shown as typed, in each state.</summary>
    [TestCase(1, "s_wedding_state_promise")]
    [TestCase(2, "s_wedding_state_marriage")]
    [TestCase(3, "s_wedding_state_coolingoff")]
    [GameData]
    public void ThePartnersNameIsNotReadAsMarkup(int state, string key)
    {
        Packs();
        var data = new PcDataPack { Record = new() { Name = "Second", WeddingState = (byte)state, WeddingName1 = "<b>x</b>", WeddingName2 = "Second", WeddingPromiseTime = WeddingNow, WeddingMarriageTime = WeddingNow } };
        var remote = data.ToPcInfo();
        var (_, c, _, _) = Load(null, _ => new MyInfoController { PcInfoDialog = true, Requests = new PcInfoRequests { FormatBuddy = _ => "" }, Record = () => remote, ServerTime = () => WeddingNow });
        string text = c.WeddingTooltipText();
        Assert.That(text, Does.Not.Contain("<b>"));
        if ((c.Model.Tables.Common(key) ?? "").Contains("{0}")) Assert.That(text, Does.Contain("&lt;b&gt;x&lt;/b&gt;"));
    }

    static Dictionary<string, string> Looks(AsDisplayObject root)
    {
        var r = new Dictionary<string, string>();
        void Walk(AsDisplayObject o, string path)
        {
            r[path] = $"{o.IsVisible} {(o as AsMovieClip)?.currentFrame} {o.Color}";
            if (o is not AsContainer k) return;
            for (int i = 0; i < k.numChildren; i++) if (k.getChildAt(i) is { } ch) Walk(ch, path + "/" + i + ":" + ch.name);
        }
        Walk(root, "");
        return r;
    }

    /// <summary>vfunc_dl_3 / vfunc_dl_4 (uimyinfodialog.cpp:614-644): a bag item's drag lights the equip slot it fits (the item
    /// model's first slot name), a gem's drag gives "gem", and the end puts every slot back.</summary>
    [Test]
    [GameData]
    public void DraggingABagItemLightsTheSlotItFits()
    {
        Packs();
        var (h, c, _, errors) = Load();
        var root = (AsDisplayObject)h.Entity;
        Item Of(int id) => Item.Create(c.Model.Tables.Items, id, 1);
        var top = Of(11400021);
        Assert.That(c.DragKind(top), Is.EqualTo("CL"));
        Assert.That(c.DragKind(Of(70200001)), Is.EqualTo("gem"));
        // what moves in the window by itself does not count
        var before = Looks(root);
        var moving = new HashSet<string>();
        for (int i = 0; i < 5; i++)
        {
            h.Player.Tick();
            foreach (var (k, look) in Looks(root)) if (!before.TryGetValue(k, out var b) || b != look) moving.Add(k);
        }
        before = Looks(root);
        c.OnInventoryDragStart(top);
        h.Player.Tick();
        var during = Looks(root);
        var changed = during.Where(k => !moving.Contains(k.Key) && (!before.TryGetValue(k.Key, out var b) || b != k.Value)).Select(k => k.Key).ToList();
        foreach (var s in changed.Take(20)) TestContext.WriteLine($"{s} {before.GetValueOrDefault(s)} -> {during[s]}");
        Assert.That(changed.Select(k => string.Join('/', k.Split('/').Take(3))).Distinct().Count(), Is.EqualTo(1), "one slot is lit");
        c.OnInventoryDragEnd();
        for (int i = 0; i < 3; i++) h.Player.Tick();
        var after = Looks(root);
        Assert.That(changed.Where(k => after.TryGetValue(k, out var a) && a == during[k]), Is.Empty, "no slot stays lit after the end");
        Assert.That(errors, Is.Empty);
    }

    /// <summary>The native window has no onDragStart / onDragEnd to call: it lights the same slot itself, until the end.</summary>
    [Test, GameData]
    public void DraggingABagItemLightsTheNativeWindowsSlot()
    {
        Packs();
        var (n, _, c, _) = LoadNative();
        var w = n.Window;
        string[] Lit() => Enumerable.Range(0, w.SlotCount).Where(w.Lit).Select(w.Kind).ToArray();
        Item Of(int id) => Item.Create(c.Model.Tables.Items, id, 1);
        Assert.That(Lit(), Is.Empty);
        c.OnInventoryDragStart(Of(11400021));
        Assert.That(Lit(), Is.EqualTo(new[] { "CL" }));
        c.OnInventoryDragEnd();
        Assert.That(Lit(), Is.Empty, "the end");
        c.OnInventoryDragStart(Of(70200001));
        Assert.That(Lit(), Is.Empty, "a badge lights none, as in the movie");
        c.OnInventoryDragEnd();
        Assert.That(n.Player.RT.Errors, Is.Empty);
    }

    /// <summary>A lit slot of the movie grows and shrinks (the slot symbol's "active" part): the native window's sizes are those
    /// the movie has in every frame, read from its running clip.</summary>
    [Test, GameData]
    public void ANativeLitSlotHasTheMoviesSizes()
    {
        Packs();
        var (h, c, _, _) = Load();
        var equip = (AsContainer)h.Child("m_equip");
        AsMovieClip slot = null;
        for (int i = 0; i < equip.numChildren; i++)
            if (equip.getChildAt(i) is AsMovieClip m && Rt.ToString(h.Get(m, "m_strSlotType")) == "CL") slot = m;
        Assert.That(slot, Is.Not.Null);
        c.OnInventoryDragStart(Item.Create(c.Model.Tables.Items, 11400021, 1));
        var seen = new HashSet<int>();
        for (int i = 0; i < 80; i++)
        {
            h.Player.Tick();
            int f = slot.currentFrame - 81;
            if (f < 0) continue;
            Assert.That(f, Is.LessThan(CharacterWindow.LitFrames));
            seen.Add(f);
            var (size, _) = CharacterWindow.LitSize(f);
            Assert.That(Rt.ToNumber(h.Get(h.FindNamed("m_slotType", slot), "scaleX")), Is.EqualTo(size).Within(0.002), $"frame {f}");
            var light = Enumerable.Range(0, slot.numChildren).Select(slot.getChildAt).Where(k => k.name is not ("m_slotType" or "m_iconLayer" or "m_topLayer" or "m_cooldown")).ToList();
            Assert.That(light, Has.Count.EqualTo(1), $"frame {f}: " + string.Join(",", light.Select(k => k.name)));
            Assert.That(Rt.ToNumber(h.Get(light[0], "scaleX")), Is.EqualTo(CharacterWindow.LitSize(f).Light).Within(0.003), $"light, frame {f}");
        }
        Assert.That(seen, Has.Count.GreaterThanOrEqualTo(CharacterWindow.LitFrames - 1));
    }

    /// <summary>The native window's ring says what the movie's says; no box where the data set has no sentence, none without a ring.</summary>
    [Test, GameData]
    public void TheNativeRingHasItsTooltip()
    {
        Packs();
        byte state = 0;
        var (n, _, c, _) = LoadNative(x =>
        {
            var own = x.Record;
            x.Record = () => WeddingManagerState.FillRecord(own(), state == 0 ? null : Wedding(state));
            x.ServerTime = () => WeddingNow;
        });
        var ring = new CharacterHit(CharacterSpot.Wedding);
        Assert.That(n.TooltipOf(ring), Is.Null, "no wedding");
        long now = 1000;
        foreach (byte s in new byte[] { 1, 2, 3, 4 })
        {
            state = s;
            c.MarkChanged(now); c.Process(now); now += 1000;
            string text = c.WeddingTooltipText();
            Assert.That(n.TooltipOf(ring), text is { Length: > 0 } ? Is.EqualTo(text) : Is.Null, $"state {s}");
            if (text is { Length: > 0 }) Assert.That(text, Does.Contain("Partner"));
            var (x, y, w, h) = n.Window.Box(CharacterSpot.Wedding);
            Assert.That(n.Window.HitTest(x + w / 2, y + h / 2), Is.EqualTo(ring), $"state {s}: the mouse finds the ring");
            var at = n.Window.TooltipPlace(ring);
            Assert.That((at.X, at.Y, at.Width, at.Height), Is.EqualTo((x, y, w, h)));
        }
    }

    /// <summary>FUN_141a5b6c0's wait (uimyinfodialog.cpp:941-967).</summary>
    [TestCase(2, 5, 7, 9, 5 * 3600)]
    [TestCase(2, 0, 7, 9, 7 * 60)]
    [TestCase(2, 0, 0, 9, 9)]
    [TestCase(0, 5, 7, 9, 7 * 60)]
    [TestCase(0, 5, 0, 9, 9)]
    [TestCase(0, 0, 7, 9, 9)]
    [TestCase(0, 0, 0, 9, 9)]
    [TestCase(1, 0, 0, 0, 1)]
    public void TheOutfitPeriodIsWrittenAgainWhenItsUnitRunsOut(int d, int h, int m, int s, int seconds) =>
        Assert.That(MyInfoController.CodiPeriodWait(new TimeSpan(d, h, m, s)), Is.EqualTo(seconds * 1000L));

    /// <summary>The outfit tab left open: the time left goes down and ends as expired with no other event.</summary>
    [Test]
    [GameData]
    public void TheOutfitPeriodTextFollowsTheTime()
    {
        Packs();
        long now = 10_000, end = 10_000 + 125;
        var (h, c, _, _) = Load(null, me => new MyInfoController
        {
            Record = () => { var i = me.ToPcInfo(now); i.CodiStart = 1; i.CodiEnd = end; i.CodiActive = true; i.CodiItems = 1; return i; },
            StatPoints = me.StatPoints, ServerTime = () => now, ShowBox = _ => { },
        });
        if (!c.Model.IsFeatureEnabled(0x8e)) Assert.Ignore("feature 0x8e is off: no codi tab");
        c.OnCallback("onChangeTab", new object[] { 3 });
        string Text() => Rt.ToString(h.Get(h.FindNamed("m_period", (AsDisplayObject)h.Child("m_equip")), "text"));
        var seen = new List<string>();
        for (int i = 0; i <= 130; i++)
        {
            now = 10_000 + i;
            c.Process(1000 + i * 1000L);
            if (seen.Count == 0 || seen[^1] != Text()) seen.Add(Text());
        }
        foreach (var s in seen) TestContext.WriteLine(s);
        string Left(string key, params object[] a) => Ms2.Quest.ClientFormat.Format(c.Model.Tables.Common(key) ?? "", a);
        string Line(string left) => Left("s_char_info_codi_tab_period_fmt", left);
        Assert.That(seen, Is.EqualTo(new[] { Line(Left("s_item_word_m", 2)), Line(Left("s_item_word_m", 1)), Line(Left("s_item_word_s_shortly")),
                                             c.Model.Tables.Common("s_char_info_codi_tab_expired") }));
    }

    /// <summary>UIPCInfoDialog::vfunc_106 (@0x141334550) and GetWeddingTooltip (@0x14132f5d0, uipcinfodialog.cpp:802): a promised,
    /// married or cooling off record shows the mark with the partner's name and its date or day count; 0 and 5 hide it.</summary>
    [Test]
    [GameData]
    public void TheWeddingMarkHasItsTooltip()
    {
        Packs();
        long now = 1_700_000_000;
        var record = UiFixture.Character().ToPcInfo(0);
        record.WeddingName1 = record.Name; record.WeddingName2 = "Partner";
        record.WeddingPromiseTime = now; record.WeddingMarriageTime = now - 10 * 86400;
        var (h, c, me, errors) = Load(x => { x.Record = () => record; x.ServerTime = () => now; });
        Assert.That(errors, Is.Empty);
        if (h.Child("m_wedding") is not { } mark) { Assert.Ignore("the movie has no wedding mark"); return; }
        long ms = 1000;
        void Show(int state) { record.Wedding = state; c.MarkChanged(ms); c.Process(ms); ms += 1000; }
        string Tip()
        {
            var fn = h.Get(mark, "externalTooltipFunction") as AsFunction;
            Assert.That(fn, Is.Not.Null, "the mark's tooltip function");
            return fn.Call(mark, Array.Empty<object>()) is { } tip ? Rt.ToString(h.Get(tip, "text")) : null;
        }
        // data without the wedding's strings has no tooltip instead of an empty box
        string Text(string key, params object[] a) => ClientFormat.Format(c.Model.Tables.Common(key), a) is { Length: > 0 } text ? text : null;
        bool Shown() => Rt.ToBoolean(h.Get(mark, "visible"));

        Show(0);
        Assert.That(Shown(), Is.False);
        Show(1);
        var end = MsTime.LocalTm(now + 7 * 86400);
        Assert.That((Shown(), Tip()), Is.EqualTo((true, Text("s_wedding_state_promise", "Partner",
            Text("s_common_year_month_day_hour", end.Year, end.Month, end.Day, end.Hour)))));
        Show(2);
        Assert.That(Tip(), Is.EqualTo(Text("s_wedding_state_marriage", "Partner", 10)));
        record.WeddingName1 = "Partner"; record.WeddingName2 = record.Name;
        Show(3);
        Assert.That(Tip(), Is.EqualTo(Text("s_wedding_state_coolingoff", "Partner")));
        Show(4);
        Assert.That(Tip(), Is.EqualTo(Text("s_wedding_state_coolingoff", "Partner")), "the names in either order");
        record.WeddingMarriageTime = 0;
        Show(2);
        Assert.That((Shown(), Tip()), Is.EqualTo((true, (string)null)), "a server without the marriage's time: no wrong day count");
        Show(5);
        Assert.That(Shown(), Is.False);
    }

    /// <summary>The window drawn without the movie explains the mark with the same text.</summary>
    [Test]
    [GameData]
    public void TheNativeWindowsWeddingMarkHasItsTooltip()
    {
        Packs();
        var record = UiFixture.Character().ToPcInfo(0);
        record.WeddingName1 = record.Name; record.WeddingName2 = "Partner";
        record.Wedding = 2; record.WeddingMarriageTime = 1_700_000_000 - 10 * 86400;
        var (n, _, c, _) = LoadNative(x => { x.Record = () => record; x.ServerTime = () => 1_700_000_000; });
        string text = ClientFormat.Format(c.Model.Tables.Common("s_wedding_state_marriage"), "Partner", 10);
        Assert.That(c.WeddingTooltipText(), Is.EqualTo(text));
        Assert.That(n.TooltipOf(new(CharacterSpot.Wedding)), text.Length > 0 ? Is.EqualTo(text) : Is.Null);
        c.Model.StreamerMode = () => true;
        string label = c.Model.ShownName("Partner");
        Assert.That(label, Is.Not.EqualTo("Partner"));
        Assert.That(c.WeddingTooltipText(), Is.EqualTo(ClientFormat.Format(c.Model.Tables.Common("s_wedding_state_marriage"), label, 10)),
            "streamer mode hides the partner's name");
        record.WeddingMarriageTime = 0;
        Assert.That(n.TooltipOf(new(CharacterSpot.Wedding)), Is.Null, "a server without the marriage's time");
    }

    /// <summary>MyPC::vfunc_125 (@0x141522d40, mypc.cpp:2889): the own record's wedding fields are the wedding manager's proxy.</summary>
    [Test]
    public void TheOwnRecordTakesTheWeddingFromTheProxy()
    {
        var record = new PcInfo { Name = "Me" };
        Assert.That(WeddingManagerState.FillRecord(record, null), Is.SameAs(record));
        Assert.That(record.Wedding, Is.Zero);
        Assert.That(WeddingManagerState.FillRecord(null, null), Is.Null);
        WeddingManagerState.FillRecord(record, new WeddingProxyState(1, 2, 30, 40, new WeddingPartner(1, 1, "Me", true),
            new WeddingPartner(2, 2, "Partner", true), 0, "", "", "", "", Array.Empty<WeddingLogEntry>()));
        Assert.That((record.Wedding, record.WeddingName1, record.WeddingName2, record.WeddingPromiseTime, record.WeddingMarriageTime),
            Is.EqualTo((2, "Me", "Partner", 30L, 40L)));
        Assert.That(HudSource.Body("HudScene.cs", "void OpenMyInfo()"), Does.Contain("WeddingManagerState.FillRecord(me.ToPcInfo(now()), live?.Wedding?.Proxy)"));
    }

    /// <summary>The open own window shows the new wedding state when its packet comes, not only with the next change of the character.</summary>
    [Test]
    [GameData]
    public void AWeddingPacketChangesTheMarkOfTheOpenWindow()
    {
        Packs();
        var wedding = new WeddingManagerState();
        var (h, c, me, errors) = Load(x => { var own = x.Record; x.Record = () => WeddingManagerState.FillRecord(own(), wedding.Proxy); });
        Assert.That(errors, Is.Empty);
        if (h.Child("m_wedding") is not { } mark) { Assert.Ignore("the movie has no wedding mark"); return; }
        long ms = 1000;
        var unwatch = c.WatchWedding(wedding, () => ms);
        bool ShownAfter(byte mode, byte state)
        {
            var partners = (new WeddingPartner(1, 1, "Me", true), new WeddingPartner(2, 2, "Partner", true));
            Assert.That(wedding.OnPacket(new WeddingPacket(mode) { Proxy = new WeddingProxyState(1, state, 30, 40, partners.Item1, partners.Item2,
                0, "", "", "", "", Array.Empty<WeddingLogEntry>()) }), Is.True);
            c.Process(ms); ms += 1000;
            return Rt.ToBoolean(h.Get(mark, "visible"));
        }
        Assert.That(ShownAfter(6, 1), Is.True, "promised");
        Assert.That(ShownAfter(0, 0), Is.False, "the promise is over");
        Assert.That(ShownAfter(0, 2), Is.True, "married");
        unwatch();
        Assert.That(ShownAfter(0, 0), Is.True, "unwatched: the closed window's listener is gone");
        Assert.That(HudSource.Body("HudScene.cs", "void OpenMyInfo()"), Does.Contain("c.WatchWedding(live.Wedding").And.Contain("unwatchMark?.Invoke()"));
    }

    /// <summary>UIMyInfoDialog::vfunc_30 / vfunc_31 (@0x141a59fa0 / @0x141a5a090, uimyinfodialog.cpp:562-579) set m_20c: a gem the
    /// server puts on or takes off shows in the open gem tab at the next update, without a tab change.</summary>
    [Test]
    [GameData]
    public void AGemPutOnOrTakenOffRedrawsTheOpenGemTab()
    {
        Packs();
        var (h, c, me, errors) = Load();
        Assert.That(errors, Is.Empty);
        var unwatch = c.WatchRecord(me, () => 1000);
        c.OnCallback("onChangeTab", new object[] { 2 });
        c.Process(1000);
        string slot = MyInfoController.GemBag + ".2";                  // gem type 3
        Assert.That(c.GetBinding(slot), Is.Not.Null, "the fixture's gem");
        var worn = me.Gems.Single(g => g.GemType == 3);
        Assert.That(me.Apply(new BadgeEquipMessage(1, me.ObjectId, null, 3, 0)), Is.True);
        c.Process(1016);
        Assert.That(c.GetBinding(slot), Is.Null, "taken off");
        Assert.That(me.Apply(new BadgeEquipMessage(0, me.ObjectId, worn, 3, 0)), Is.True);
        c.Process(1032);
        Assert.That(c.GetBinding(slot), Is.Not.Null, "put on again");
        unwatch();
        Assert.That(me.Apply(new BadgeEquipMessage(1, me.ObjectId, null, 3, 0)), Is.True);
        c.Process(1048);
        Assert.That(c.GetBinding(slot), Is.Not.Null, "unwatched: no listener");
    }
}
