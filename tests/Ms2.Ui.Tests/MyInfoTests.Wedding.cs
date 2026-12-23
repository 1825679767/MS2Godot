using System;
using System.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class MyInfoTests
{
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
        // data without the wedding's strings gives an empty text, as the client's formatter does
        string Text(string key, params object[] a) => ClientFormat.Format(c.Model.Tables.Common(key), a);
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
