using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The party links of a chat line (UIMessenger::HandlePartyLink, uimessenger.cpp:2302). The strings are the data's own: each test
/// compares against the common table, never against a language's text.
/// </summary>
[NonParallelizable]
[DataFixture]
public class PartyLinksTests
{
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static GameTables Tables()
    {
        if (tables == null)
        {
            var d = DataSets.Dir();
            tables = new GameTables(new PackSet(d), "en");
        }
        return tables;
    }

    sealed class Rec
    {
        public readonly List<string> Notices = new();
        public readonly List<MessageBoxData> Boxes = new();
        public readonly List<IOutPacket> Sent = new();
        public readonly List<string> Sounds = new();
        public bool InParty;
        public int State;
        /// <summary>The room's dungeonHelperRequireClearCount; the record below has just that many clears and flag bit 0.</summary>
        public int HelperRequire = 3;
        public bool NoRoom;
        public DungeonRoomRecord Record = Record(3, 1);
        public readonly List<int> Opened = new();
        public PartyLinks Links;
    }

    static Rec Make(string self = "Me")
    {
        var t = Tables();
        var rec = new Rec();
        rec.Links = new PartyLinks
        {
            SelfName = () => self,
            IsInParty = () => rec.InParty,
            EnterState = _ => rec.State,
            RoomOf = id => rec.NoRoom ? null : new Ms2.Formats.World.DungeonRoomData { Id = (uint)id, MaxUserCount = 4, LimitPlayerLevel = 40, DungeonHelperRequireClearCount = rec.HelperRequire },
            RecordOf = _ => rec.Record,
            DungeonName = id => "dungeon" + id,
            Key = k => t.Common(k) ?? "",
            Common = id => t.Common(id) ?? "",
            Notice = rec.Notices.Add,
            ShowBox = rec.Boxes.Add,
            Send = rec.Sent.Add,
            PlaySound = rec.Sounds.Add,
            OpenRoom = rec.Opened.Add,
        };
        return rec;
    }

    static DungeonRoomRecord Record(int clears, byte flags) =>
        new(20000003, 0, 0, 0, 0, 0, 0, 0, clears, -1, 0, -1, flags);

    static string Key(string key) => Tables().Common(key) ?? "";

    [Test]
    [GameData]
    public void TheInviteLinkSendsTheInviteByNameAndOnlyWithOneName()
    {
        var rec = Make();
        rec.Links.Handle("inviteParty,Bob");
        Assert.That(rec.Sent, Is.EqualTo(new IOutPacket[] { new PartyInviteRequest("Bob") }));
        Assert.That(rec.Sounds, Is.EqualTo(new[] { PartyBook.InviteSound }), "SendPartyMode1's sound (partymanager.cpp:770)");
        rec.Links.Handle("inviteParty,");               // an empty name: SendPartyMode1 returns
        rec.Links.Handle("inviteParty");
        rec.Links.Handle("inviteParty,Bob,Extra");
        rec.Links.Handle("");
        rec.Links.Handle("somethingElse,Bob");
        Assert.That((rec.Sent.Count, rec.Sounds.Count), Is.EqualTo((1, 1)), "a wrong part count or an unknown link does nothing");
    }

    [Test]
    [GameData]
    public void TheDungeonRoomLinkOpensTheRoomWithOneArgument()
    {
        var rec = Make();
        rec.Links.Handle("dungeonRoom,20000001");
        rec.Links.Handle("dungeonRoom");
        rec.Links.Handle("dungeonRoom,1,2");
        Assert.That(rec.Opened, Is.EqualTo(new[] { 20000001 }));
        rec.Links.OpenRoom = null;
        Assert.DoesNotThrow(() => rec.Links.Handle("dungeonRoom,5"), "no room dialog: nothing happens");
    }

    [TestCase(true)]
    [TestCase(false)]
    [GameData]
    public void TheJoinLinksAskInABoxAndTheFirstButtonSendsTheirOwnMode(bool helper)
    {
        var rec = Make();
        string link = (helper ? "joinPartyDungeonHelper" : "joinPartyDungeonMember") + ",77,Lead,20000003";
        rec.Links.Handle(link);
        var box = rec.Boxes.Single();
        Assert.That((box.Msg, box.Type), Is.EqualTo((
            ClientFormat.Format(Key(helper ? "s_party_join_dungeon_helper_msg" : "s_party_join_dungeon_member_msg"), "Lead", "dungeon20000003"), 1)));
        Assert.That(rec.Sent, Is.Empty, "nothing goes out before the answer");
        box.InvokeCallback(1, null);
        Assert.That(rec.Sent, Is.Empty, "the second button sends nothing");
        box.InvokeCallback(0, null);
        IOutPacket want = helper ? new PartyDungeonHelperJoin(77, 20000003) : new PartyDungeonMemberJoin(77, 20000003);
        Assert.That(rec.Sent, Is.EqualTo(new[] { want }));
    }

    [TestCase(true)]
    [TestCase(false)]
    [GameData]
    public void ABoxAnsweredYesWithAZeroPartyOrRoomSendsNothing(bool helper)
    {
        string name = helper ? "joinPartyDungeonHelper" : "joinPartyDungeonMember";
        foreach (var link in new[] { name + ",0,Lead,5", name + ",7,Lead,0", name + ",x,Lead,5" })
        {
            var rec = Make();
            rec.Links.Handle(link);
            Assert.That(rec.Boxes, Has.Count.EqualTo(1), link);
            rec.Boxes[0].InvokeCallback(0, null);
            Assert.That(rec.Sent, Is.Empty, link);
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    [GameData]
    public void TheJoinLinksRefuseTheOwnLinkAnAlreadyPartyAndALimitedRoomInTheClientsOrder(bool helper)
    {
        string name = helper ? "joinPartyDungeonHelper" : "joinPartyDungeonMember";
        var own = Make("Lead");
        own.InParty = true; own.State = 12;
        own.Links.Handle(name + ",1,Lead,5");
        Assert.That(own.Notices, Is.EqualTo(new[] { Key("s_party_is_my_dungeon_help") }), "the own name first");
        var inParty = Make();
        inParty.InParty = true; inParty.State = 12;
        inParty.Links.Handle(name + ",1,Lead,5");
        Assert.That(inParty.Notices, Is.EqualTo(new[] { Key("s_party_has_party") }), "then a party");
        var limited = Make();
        limited.State = 12;
        limited.Links.Handle(name + ",1,Lead,5");
        Assert.That(limited.Notices, Is.EqualTo(new[] { ClientFormat.Format(Tables().Common(0x99b), 40) }), "then the enter state at 10 or more");
        var open = Make();
        open.State = 9;
        open.Links.Handle(name + ",1,Lead,5");
        foreach (var r in new[] { own, inParty, limited })
        {
            Assert.That(r.Boxes, Is.Empty);
            Assert.That(r.Sent, Is.Empty);
        }
        Assert.That((open.Notices, open.Boxes.Count), Is.EqualTo((new List<string>(), 1)), "below 10 the box opens");
    }

    [Test]
    [GameData]
    public void TheJoinLinksDoNothingWithoutALocalPlayerAndAWrongPartCount()
    {
        var none = Make(null);
        none.Links.SelfName = () => null;
        none.Links.Handle("joinPartyDungeonMember,1,Lead,5");
        Assert.That((none.Boxes, none.Notices, none.Sent), Is.EqualTo((new List<MessageBoxData>(), new List<string>(), new List<IOutPacket>())));
        var rec = Make();
        rec.Links.Handle("joinPartyDungeonHelper,1,Lead");
        rec.Links.Handle("joinPartyDungeonMember,1,Lead,5,6");
        Assert.That((rec.Boxes, rec.Notices), Is.EqualTo((new List<MessageBoxData>(), new List<string>())));
    }

    /// <summary>The join link asks the room's own rule with the record and the level: no row or a 0 clear count is no helper of the Korean
    /// client, the clears must reach the count, then flag bit 0 decides.</summary>
    [Test]
    [GameData]
    public void TheHelperLinkNeedsTheRoomsClearCountAndFlagBitZero()
    {
        bool Asks(DungeonRoomRecord record, int require, bool noRoom = false)
        {
            var rec = Make();
            (rec.Record, rec.HelperRequire, rec.NoRoom) = (record, require, noRoom);
            rec.Links.Handle("joinPartyDungeonHelper,77,Lead,20000003");
            Assert.That(rec.Boxes.Count + rec.Notices.Count, Is.EqualTo(noRoom ? 0 : 1), "the box or the notice, nothing without a room row");
            Assert.That(rec.Sent, Is.Empty);
            return rec.Boxes.Count == 1;
        }
        Assert.Multiple(() =>
        {
            Assert.That(Asks(Record(5, 1), 3, noRoom: true), Is.False, "no room row");
            Assert.That(Asks(Record(5, 1), 0), Is.False, "a room without a helper reward");
            Assert.That(Asks(null, 0), Is.False);
            Assert.That(Asks(null, 3), Is.False, "no record is a zeroed one: no clears");
            Assert.That(Asks(Record(2, 1), 3), Is.False, "one clear short");
            Assert.That(Asks(Record(3, 1), 3), Is.True, "exactly the count");
            Assert.That(Asks(Record(9, 1), 3), Is.True);
            Assert.That(Asks(Record(9, 0), 3), Is.False, "the clears are there but flag bit 0 is not");
            Assert.That(Asks(Record(9, 0xFE), 3), Is.False, "another bit is not bit 0");
            Assert.That(Asks(Record(9, 3), 3), Is.True);
        });
    }

    /// <summary>The join link of a global room (GMS2 @0x1405d56a0): the clears without the flag are enough, and an easy match room asks a
    /// player of level 50 for nothing.</summary>
    [Test]
    [GameData("gms2")]
    public void TheHelperLinkOfAGlobalRoomAsksForNoFlag()
    {
        var easy = Tables().DungeonRooms.RoomList.FirstOrDefault(r => r.GroupType == 1 && r.LimitPlayerLevel < 50 && r.DungeonHelperRequireClearCount > 0);
        var hard = Tables().DungeonRooms.RoomList.First(r => r.LimitPlayerLevel >= 50 && r.DungeonHelperRequireClearCount > 0);
        bool Asks(Ms2.Formats.World.DungeonRoomData room, DungeonRoomRecord record, int level)
        {
            var rec = Make();
            rec.Links.RoomOf = _ => room;
            rec.Links.SelfLevel = () => level;
            rec.Record = record;
            rec.Links.Handle("joinPartyDungeonHelper,77,Lead," + room.Id);
            return rec.Boxes.Count == 1;
        }
        int need = hard.DungeonHelperRequireClearCount;
        Assert.That((Asks(hard, Record(need, 0), 60), Asks(hard, Record(need - 1, 1), 60)), Is.EqualTo((true, false)));
        if (easy != null) Assert.That((Asks(easy, null, 50), Asks(easy, null, 49)), Is.EqualTo((true, false)));
    }

    [Test]
    [GameData]
    public void TheHelperLinkWithoutTheRewardGivesTheExpertNoticeAndNoBox()
    {
        var rec = Make();
        rec.Record = Record(2, 1);
        rec.Links.Handle("joinPartyDungeonHelper,1,Lead,20000003");
        Assert.That(rec.Notices, Is.EqualTo(new[] { ClientFormat.Format(Key("s_party_join_only_dungeon_expert"), "dungeon20000003", 3) }));
        Assert.That((rec.Boxes, rec.Sent), Is.EqualTo((new List<MessageBoxData>(), new List<IOutPacket>())));
        var noRecord = Make();
        noRecord.Record = null;
        noRecord.Links.Handle("joinPartyDungeonHelper,1,Lead,20000003");
        Assert.That(noRecord.Notices, Has.Count.EqualTo(1), "no record yet is a zeroed one");
        Assert.That(noRecord.Boxes, Is.Empty);
        var noFlag = Make();
        noFlag.Record = Record(3, 0);
        noFlag.Links.Handle("joinPartyDungeonHelper,1,Lead,20000003");
        Assert.That(noFlag.Notices, Has.Count.EqualTo(1), "the flag decides after the clears");
    }

    [Test]
    [GameData]
    public void TheHelperLinkOfARoomWithoutARowOrAHelperRewardStopsWithTheRightNotice()
    {
        var noRow = Make();
        noRow.NoRoom = true;
        noRow.Links.Handle("joinPartyDungeonHelper,1,Lead,5");
        Assert.That((noRow.Boxes, noRow.Notices), Is.EqualTo((new List<MessageBoxData>(), new List<string>())), "no row: nothing, not even a notice");
        var none = Make();
        none.HelperRequire = 0;
        none.Links.Handle("joinPartyDungeonHelper,1,Lead,5");
        Assert.That(none.Boxes, Is.Empty);
        Assert.That(none.Notices, Is.EqualTo(new[] { ClientFormat.Format(Key("s_party_join_only_dungeon_expert"), "dungeon5", 0) }), "a row with 0 still gets the notice");
    }

    [Test]
    [GameData]
    public void TheMemberLinkHasNoRewardCheck()
    {
        var member = Make();
        member.Record = null;
        member.HelperRequire = 99;
        member.Links.Handle("joinPartyDungeonMember,1,Lead,5");
        Assert.That(member.Boxes, Has.Count.EqualTo(1));
        Assert.That(member.Notices, Is.Empty);
    }

    [Test]
    [GameData]
    public void EveryStringTheLinksUseExistsInTheData()
    {
        foreach (var key in new[] { "s_party_is_my_dungeon_help", "s_party_has_party", "s_party_join_dungeon_helper_msg", "s_party_join_dungeon_member_msg", "s_party_join_only_dungeon_expert" })
            Assert.That(Tables().Common(key), Is.Not.Null.And.Not.Empty, key);
        Assert.That(Tables().Common(0x99b), Is.Not.Null.And.Not.Empty);
    }
}
