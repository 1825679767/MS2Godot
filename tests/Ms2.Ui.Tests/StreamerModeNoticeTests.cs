using System;
using System.Collections.Generic;
using System.Linq;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;
using static Ms2.Ui.Tests.StreamerRig;

namespace Ms2.Ui.Tests;

/// <summary>Names in kill logs, notices, question boxes and tooltips made outside the windows' own lists.</summary>
[DataFixture]
[NonParallelizable]
public class StreamerModeNoticeTests
{
    [Test, GameData]
    public void TheKillLogAndItsChatLines() => OffAndOn("pvp kill log", on =>
    {
        var lines = new List<string>();
        var c = new PvPKillLogController { MyName = () => Own, Sound = _ => { }, ChatLine = (t, _) => lines.Add(t), Common = id => $"<{id:x}:{{0}}>" };
        var h = Load(c, Model(on));
        c.AddKill(First, Second);
        c.AddKill(Own, First);
        c.AddKill(Second, Own);
        Tick(h);
        Assert.That(lines, Has.Count.EqualTo(2), "the own kill and the own death");
        return (Texts(h.Entity).Concat(lines).ToList(), new List<string>());
    }, Own, First, Second);

    [Test, GameData]
    public void TheSurvivalKillLogKeepsTheRealKillerForTheObserver() => OffAndOn("survival kill log", on =>
    {
        var lines = new List<string>();
        var asked = new List<string>();
        var model = Model(on);
        var c = new SurvivalKillLogDialogController(new MapleSurvivalManager())
        {
            ChatLine = (t, _) => lines.Add(t), Sound = _ => { }, Common = id => $"<{id:x}:{{0}}>", MyName = () => Own,
            CharacterIdByName = n => { asked.Add(n); return n == Second ? 77 : 0; },
        };
        var h = Load(c, model);
        c.AddKill(First, Second);
        c.AddKill(Own, First);
        c.AddKill(Second, Own);
        Tick(h);
        Assert.That(lines, Has.Count.EqualTo(2));
        asked.Add(c.KillerName + " " + c.KillerId);
        return (Texts(h.Entity).Concat(lines).ToList(), asked);
    }, Own, First, Second);

    [Test, GameData]
    public void TheFlagNotices() => OffAndOn("flag notices", on =>
    {
        var drawn = new List<string>();
        var d = new PvpTeamDialogs { Common = id => $"<{id:x}:{{0}}>", Notice = drawn.Add, ShownName = Model(on).ShownName };
        d.OnTeam(new PvpTeamFlagNotice(First, 1));
        d.OnTeam(new PvpTeamFlagNotice(Second, 2));
        return (drawn, new List<string>());
    }, First, Second);

    [Test, GameData]
    public void TheDungeonLinkBoxAsksWithALabel() => OffAndOn("party links", on =>
    {
        var boxes = new List<MessageBoxData>();
        var sent = new List<string>();
        var l = new PartyLinks
        {
            SelfName = () => Own, IsInParty = () => false, EnterState = _ => 0,
            RoomOf = id => new DungeonRoomData { Id = (uint)id, MaxUserCount = 4, LimitPlayerLevel = 40, DungeonHelperRequireClearCount = 3 },
            RecordOf = _ => new DungeonRoomRecord(20000003, 0, 0, 0, 0, 0, 0, 0, 3, -1, 0, -1, 1),
            DungeonName = id => "dungeon" + id, Key = k => k + " {0} {1}", Common = id => "c" + id.ToString("x"), Notice = _ => { },
            ShowBox = boxes.Add, Send = p => sent.Add(Hex(p)), ShownName = Model(on).ShownName,
        };
        l.Handle($"joinPartyDungeonHelper,77,{First},20000003");
        l.Handle($"joinPartyDungeonMember,77,{Second},20000003");
        l.Handle($"inviteParty,{First}");
        Assert.That(boxes, Has.Count.EqualTo(2));
        foreach (var b in boxes) b.Callback(0, b);
        Assert.That(sent, Has.Count.GreaterThanOrEqualTo(2), "the invitation and the box's answers");
        return (boxes.Select(b => b.Msg).ToList(), sent);
    }, First, Second);

    [Test, GameData]
    public void TheClosingPhotosFriendNotices() => OffAndOn("closing photo", on =>
    {
        var drawn = new List<string>();
        for (int result = 2; result <= 9; result++)
        {
            var w = new DungeonClosingPhotoWindow { Tables = Model(on).Tables, IsOpen = () => true, SystemNotice = drawn.Add, Buddies = new BuddyBook(), ShownName = Model(on).ShownName };
            w.OnBuddyPacket(new BuddyMessage(2) { Result = result, Name = First });
        }
        Assert.That(drawn, Has.Count.EqualTo(8));
        return (drawn, new List<string>());
    }, First);

    [Test, GameData]
    public void AHostsPortalTooltip() => OffAndOn("portal tooltip", on =>
    {
        var portals = new LivePortals(2000023, null, null, null);
        portals.Attach(Array.Empty<FieldEntity>());
        using var tips = new PortalTooltips(portals, () => "\n{1}\nHost: {0}", id => "map" + id, Model(on).ShownName);
        portals.Apply(new FieldPortalMessage
        {
            Mode = 0, Id = 42, Type = 3, TargetMap = 2000128, Visible = true, Enabled = true, Model = "Eff_Com_Portal_E_Quest", EndTick = 220_000, OwnerName = First,
        });
        var tip = tips.Find(42);
        tip.Tick(100_000);
        return (new List<string> { tip.Text }, new List<string>());
    }, First);

    /// <summary>Selling a house asks for the own name: with the mode on the window shows the label, and the label, copied from it, is as right
    /// as the name; another name is refused in both modes.</summary>
    [Test, GameData]
    public void SellingAHouseTakesTheNameOrTheLabel([Values] bool on)
    {
        var model = Model(on);
        string label = model.ShownSelfName;
        Assert.That(label == Own, Is.EqualTo(!on));
        foreach (var (typed, right) in new[] { (Own, true), (label, true), (First, false), ("", false) })
        {
            var sent = new List<string>();
            var shown = new List<int>();
            var c = new RealEstateSellController
            {
                OwnInfo = () => new ResponseCubeHomeInfo(7, 62000000, 2000023, 1, "Nest", 1_780_000_000 + 5L * 86400, 0, 1, 0), Maps = () => null, PlayerName = () => Own,
                ServerTime = () => 1_780_000_000, Common = id => "c" + id.ToString("x"), Send = p => sent.Add(Hex(p)), ShowCommon = shown.Add, ShowBox = _ => { },
                NextBox = () => { }, CloseRealEstate = () => { }, OwnAccountId = () => 42, CubeOwner = () => 0,
            };
            var h = Load(c, model);
            c.OnMessageBox(null, 0, "confirmName," + typed);
            Assert.That((sent.Count, shown.Contains(0x7e5)), Is.EqualTo((right ? 1 : 0, !right)), $"'{typed}'");
            if (on) Assert.That(Texts(h.Entity).Where(Real), Is.Empty);
        }
    }
}
