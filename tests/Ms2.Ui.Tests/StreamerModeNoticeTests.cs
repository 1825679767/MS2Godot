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
    public void TheKillLogAndItsChatLines() => OffAndOnPassing("pvp kill log", on =>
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
    public void TheSurvivalKillLogKeepsTheRealKillerForTheObserver() => OffAndOnPassing("survival kill log", on =>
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

    const long Now = 1_780_000_000;

    static WeddingProxyState Couple(byte state) => new(100, state, 0, Now, new WeddingPartner(10, 100, Own, true), new WeddingPartner(20, 200, First, true),
        0, "", "", "", "", Array.Empty<WeddingLogEntry>());

    [Test, GameData]
    public void TheHallRequestsNameTheCoupleWithLabels() => OffAndOn("wedding hall requests", on =>
    {
        var model = Model(on);
        var state = new WeddingManagerState();
        state.OnPacket(new WeddingPacket(0) { Proxy = Couple(1) });
        var q = new WeddingReservationRequests
        {
            Manager = state, CharacterId = () => 100, Str = k => k + " {0} {1}", StrById = _ => "{price}", HallName = id => "map" + id, ShownName = model.ShownName,
            Halls = WeddingHallTable.Of((1, 1, new WeddingHallTable.Hall(2000001, 2000002, 100)), (1, 2, new WeddingHallTable.Hall(2000011, 2000012, 300))),
        };
        var t = new WeddingHallTicket(0, 1, 2, Now + 86400, true, 4, 200, Own, First, default, 0);
        var drawn = new List<string>();
        var answers = new List<string>();
        foreach (var m in new[]
                 {
                     new WeddingPacket(0xD) { Ticket = t }, new WeddingPacket(0x10) { Ticket = t }, new WeddingPacket(0x11) { Reason = 10 },
                     new WeddingPacket(0x11) { Reason = 0x22 }, new WeddingPacket(0x14) { Ticket = t, Cost = 1234 },
                 })
        {
            var r = q.Request(m);
            drawn.Add(r?.Text ?? "");
            answers.Add($"{r?.AnswerMode:x}");
        }
        return (drawn, answers);
    }, First);

    /// <summary>The boxes and notices of a proposal, a wedding and a divorce name the partner with the label; the packets keep the character ids,
    /// and the vow takes the partner's name typed out or the label read from the screen.</summary>
    [Test, GameData]
    public void TheProposalBoxesNameThePartnerWithALabel() => OffAndOn("wedding flow", on =>
    {
        var model = Model(on);
        var drawn = new List<string>();
        var sent = new List<string>();
        var boxes = new List<MessageBoxData>();
        var state = new WeddingManagerState();
        string typed = "";
        var flow = new WeddingFlowController
        {
            Manager = state, CharacterId = () => 10L, HasLocalPlayer = () => true, FindFieldUserByName = n => n == First ? (20L, (byte)1) : null, CurrentStateId = () => 1,
            ShowBox = b => { boxes.Add(b); drawn.Add(b.Msg); }, NextBox = () => { }, Send = p => sent.Add(Hex(p)), SystemNotice = drawn.Add, ChatNotice = (t, _) => drawn.Add(t),
            FacePartner = _ => { }, EnterEmotionState = _ => { }, ExitEmotionState = () => { }, Str = k => k + " {0} {1}", StrById = id => "c" + id.ToString("x") + " {0} {1}",
            ReadBoxInput = _ => typed, ShownName = model.ShownName,
        };
        state.Applied += m => flow.HandlePacket(m);
        state.OnPacket(new WeddingPacket(0x03) { Id = 20L, Name = First });
        boxes[^1].Callback(0, boxes[^1]);
        foreach (int result in new[] { 3, 2, 5 })
        {
            state.OnPacket(new WeddingPacket(0) { Proxy = Couple(0) });
            flow.SendPropose(First);
            state.OnPacket(new WeddingPacket(0x02) { Result = (byte)result });
        }
        state.OnPacket(new WeddingPacket(0x06) { Proxy = Couple(1) });
        state.OnPacket(new WeddingPacket(0x08));
        foreach (string answer in new[] { First, model.ShownName(First) })
        {
            state.OnPacket(new WeddingPacket(0x1E) { Result = 3, Name = First });
            typed = answer;
            int before = sent.Count;
            boxes[^1].Callback(0, boxes[^1]);
            Assert.That(sent, Has.Count.EqualTo(before + 1), $"the vow with '{answer}'");
        }
        return (drawn, sent);
    }, First);

    [Test, GameData]
    public void TheQuizEventsBoxesNameTheHostWithALabel() => OffAndOn("the quiz event's boxes", on =>
    {
        var model = Model(on);
        var rules = new UgcOxRules(First, 5000, 30, 70);
        var drawn = new List<string>();
        var answers = new List<string>();
        void Show(MessageBoxData b) { drawn.Add(b.Title + "\n" + b.Msg); b.Callback(0, b); }
        var home = new HomeVisitState(HasLocalPlayer: true, OwnCharId: 1, IsDead: false, InHomeField: false, IsPlotMode1: false, FieldHomeReturnable: true,
            HoldsLift: false, CurStateId: 1, CurSubState: -1);
        Func<string, string> text = k => k == UgcOxTexts.MoveHomeConfirmKey ? "{name}" : k == UgcOxTexts.RuleKey ? "{name} {entryFee}" : k;
        UgcOxHostCommands.TryRequestMoveHome(home, 987, 2, rules, model.Tables.Common, text, _ => { }, () => true, a => answers.Add("home " + a), Show, model.ShownName);
        UgcOxHostCommands.OnMove(new UgcOxMove(62000001, 7, 987, rules), 1, text, () => true, () => 5000, _ => { }, (m, p) => answers.Add($"field {m} {p}"), Show, model.ShownName);
        Assert.That(answers, Is.EqualTo(new[] { "home 987", "field 62000001 7" }));
        return (drawn, answers);
    }, First);
}
