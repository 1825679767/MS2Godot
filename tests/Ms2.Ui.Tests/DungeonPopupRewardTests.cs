using Maple2.PacketLib.Tools;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The detail popup of the finder's weekly reward (UIDungeonPopupRewardDialog 0x4f85, uidungeonpopuprewarddialog.cpp) and the
/// united reward panel it shares with the search dialog (UIDungeonSearchUnitedReward, uidungeonhelper.cpp), on the real movie (needs
/// MS2_DATA). Compared by ids, counts and flags, never by text.</summary>
[DataFixture]
public class DungeonPopupRewardTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    const long Now = 1_000_000;

    static GameTables Tables()
    {
        var d = DataSets.Dir();
        packs ??= TestData.Packs(d);
        src ??= TestData.Movies(packs);
        return tables ??= GameTables.Shared(packs, "en");
    }

    static byte[] Bytes(IOutPacket p) { var w = new ByteWriter(); p.Write(w); return w.Buffer.AsSpan(0, w.Length).ToArray(); }

    sealed class Env
    {
        public readonly List<IOutPacket> Sent = new();
        public readonly List<MessageBoxData> Boxes = new();
        public readonly List<(string Text, int Kind)> Chat = new();
        public DungeonRewardEnv Reward;
        public DungeonPopupRewardController C;
        public UiHost Host;
        public UiModel Model;
        public Player P;
    }

    static RoomDungeonReply Wire(Action<BinaryWriter> body)
    {
        var ms = new MemoryStream();
        body(new BinaryWriter(ms));
        return RoomDungeonReply.Read(new ByteReader(ms.ToArray()), ProtocolProfile.Kms2525);
    }

    /// <summary>The weekly record (room 0x3ee) with <paramref name="weekly"/> united clears, not yet expired.</summary>
    static void SetWeekly(DungeonRecordBook book, int weekly, int daily = 0)
    {
        var r = new DungeonRoomRecord(DungeonUnitedReward.WeeklyRecordRoom, Now + 100000, (byte)weekly, (byte)daily, Now + 100000, 0, 0, 0, 0, -1, 0, -1, 0)
        { Key = DungeonUnitedReward.WeeklyRecordRoom };
        book.Apply(Wire(w => { w.Write((byte)6); w.Write(r.RoomId); w.Write(r.UnionCooldown); w.Write(r.UnionClears); w.Write(r.UnionSubClears); w.Write(r.UnionSubCooldown);
            w.Write(r.ExtraSubClears); w.Write(r.ExtraClears); w.Write(r.ClearTime); w.Write(r.TotalClears); w.Write(r.LifetimeRecord);
            w.Write(r.Cooldown); w.Write(r.CurrentRecord); w.Write(r.Flags); }));
    }

    static Env Make(ushort level = 60, Func<int, bool> features = null, int weekly = 0)
    {
        var t = Tables();
        var e = new Env();
        var book = new DungeonRecordBook { ServerTime = () => Now, CharacterId = () => 77, Rooms = t.DungeonRooms };
        SetWeekly(book, weekly);
        e.Reward = new DungeonRewardEnv
        {
            Records = book,
            LocalLevel = () => level,
            ServerTime = () => Now,
            Send = e.Sent.Add,
            ShowBox = e.Boxes.Add,
            ChatLine = (text, kind) => e.Chat.Add((text, kind)),
        };
        e.C = new DungeonPopupRewardController(e.Reward);
        var (rt, p) = src.Open(e.C.Movie, r => r.Budget = 20_000_000, e.C.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        e.P = p;
        e.Model = new UiModel(t);
        if (features != null) for (int f = 0; f < 0x200; f++) if (features(f)) e.Model.Features.Add(f);
        e.Host = new UiHost(p, e.C, e.Model);
        Assert.That(e.Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors) + " missing: " + string.Join("; ", rt.Missing.Keys));
        for (int i = 0; i < 5; i++) p.Tick();
        return e;
    }

    static double Num(Env e, object target, string member) => Rt.ToNumber(e.Host.Get(target, member));
    static bool Flag(Env e, object target, string member) => Rt.ToBoolean(e.Host.Get(target, member));

    [Test]
    public void ThePopupIsUiId4f85AndItsRewardChatLineIsKind14()
    {
        Assert.That(DungeonPopupRewardController.UiId, Is.EqualTo(0x4f85));
        Assert.That(DungeonPopupRewardController.ResetChatKind, Is.EqualTo(0x14));
        Assert.That(DungeonControlCenterController.UiId, Is.Not.EqualTo(DungeonPopupRewardController.UiId));
        Assert.That(Bytes(new RoomDungeonUnitedRewardResetRequest()), Is.EqualTo(new byte[] { 0x15 }));
        Assert.That(new RoomDungeonUnitedRewardResetRequest().Op, Is.EqualTo(Outbound.RoomDungeon));
    }

    [Test]
    [GameData]
    public void TheMovieLoadsWithOneStepPerUnitedRewardRowAtItsPlace()
    {
        var e = Make();
        var rooms = Tables().DungeonRooms;
        var reward = e.C.Reward;
        Assert.That(reward, Is.Not.Null);
        Assert.That(rooms.UnitedWeeklyRewardCount, Is.GreaterThan(0));
        Assert.That(reward.Steps, Has.Count.EqualTo(rooms.UnitedWeeklyRewardCount));
        for (int i = 0; i < reward.Steps.Count; i++)
        {
            var s = reward.Steps[i];
            var row = rooms.GetUnitedWeeklyReward(i);
            Assert.That(s.Row, Is.SameAs(row), "step " + i);
            Assert.That(Num(e, s.Clip, "x"), Is.EqualTo(row.UiPosX + 0x58), "x of step " + i);
            Assert.That(Num(e, s.Clip, "y"), Is.EqualTo(0x66), "y of step " + i);
            Assert.That(Flag(e, e.Host.Child("m_bg", s.Clip), "visible"), Is.EqualTo(row.UiShowBg), "background of step " + i);
        }
        // SetTextAutoSize(m_weekly, 2) (uidungeonhelper.cpp:209): TextFieldEx.setTextAutoSize(text, "shrink"); the 2 is the movie id
        Assert.That(((AsTextField)reward.WeeklyField).TextAutoSize, Is.EqualTo("shrink"));
    }

    [Test]
    [GameData]
    public void EveryWeeklyCountMovesTheGaugeAndTheReachedMarksOfEveryStep()
    {
        var rooms = Tables().DungeonRooms;
        int max = new DungeonRecordBook { ServerTime = () => Now, Rooms = rooms }.MaxCount(new DungeonRoomRecord(DungeonUnitedReward.WeeklyRecordRoom, 0, 0, 0, 0, 0, 0, 0, 0, -1, 0, -1, 0));
        for (int weekly = 0; weekly <= max; weekly++)
        {
            var e = Make(weekly: weekly);
            int gauge = 0;
            for (int i = 0; i < e.C.Reward.Steps.Count; i++)
            {
                var s = e.C.Reward.Steps[i];
                bool reached = (uint)weekly >= s.Row.RewardCount;
                if (reached) gauge = s.Row.UiPosX;
                Assert.That(Flag(e, s.Point, "visible"), Is.EqualTo(reached), $"weekly {weekly} point {i}");
                Assert.That(Flag(e, s.Check, "visible"), Is.EqualTo(reached), $"weekly {weekly} check {i}");
            }
            Assert.That(Num(e, e.Host.Child("m_gauge", e.Host.Child("m_unitedReward")), "width"), Is.EqualTo(Math.Max(1, gauge)), "weekly " + weekly);
            Assert.That(e.C.Reward.GaugeWidth, Is.EqualTo(Math.Max(1, gauge)), "weekly " + weekly);
        }
    }

    [Test]
    [GameData]
    public void TheDailyLineShowsOnlyWhileTheWeeklyCountIsBelowTheMaximum()
    {
        var rooms = Tables().DungeonRooms;
        int max = new DungeonRecordBook { ServerTime = () => Now, Rooms = rooms }.MaxCount(new DungeonRoomRecord(DungeonUnitedReward.WeeklyRecordRoom, 0, 0, 0, 0, 0, 0, 0, 0, -1, 0, -1, 0));
        var below = Make(weekly: max - 1);
        Assert.That(below.C.Reward.DailyVisible, Is.True);
        Assert.That(Flag(below, below.Host.Child("m_rewardDaily", below.Host.Child("m_unitedReward")), "visible"), Is.True);
        var full = Make(weekly: max);
        Assert.That(full.C.Reward.DailyVisible, Is.False);
        Assert.That(Flag(full, full.Host.Child("m_rewardDaily", full.Host.Child("m_unitedReward")), "visible"), Is.False);
    }

    [Test]
    [GameData]
    public void TheResetButtonNeedsFeature0xb9AndItsYesSendsTheResetOnly()
    {
        var off = Make();
        var btnOff = off.Host.Child("m_unitedRewardResetButton", off.Host.Child("m_unitedReward"));
        Assert.That(Flag(off, btnOff, "visible"), Is.False, "without the feature the button stays hidden");
        Assert.That(off.C.Reward.ResetVisible, Is.False);

        var on = Make(features: f => f == DungeonUnitedReward.ResetFeature);
        var root = on.Host.Child("m_unitedReward");
        var btn = on.Host.Child("m_unitedRewardResetButton", root);
        Assert.That(Flag(on, btn, "visible"), Is.True);
        on.Host.Invoke(btn, "dispatchEventAndSound", on.Host.RT.Construct(on.Host.RT.GetClass("scaleform.clik.events.ButtonEvent"), new object[] { "buttonClick" }));
        Assert.That(on.Boxes, Has.Count.EqualTo(1), "the click asks a confirm box");
        Assert.That(on.Sent, Is.Empty, "nothing is sent before the answer");
        on.Boxes[0].Callback(1, on.Boxes[0]);
        Assert.That(on.Sent, Is.Empty, "the no sends nothing");
        on.Boxes[0].Callback(0, on.Boxes[0]);
        Assert.That(on.Sent.Select(Bytes), Is.EqualTo(new[] { new byte[] { 0x15 } }));
    }

    [Test]
    [GameData]
    public void TheResetAnswerRefreshesThePanelAndWritesTheChatLineOfKind14()
    {
        var e = Make(weekly: 1);
        e.C.OnRewardPacket(0x16);
        e.C.OnRewardPacket(0x18);
        Assert.That(e.Chat, Is.Empty, "only the command 0x17 answers");
        SetWeekly(e.Reward.Records, 0);
        e.C.OnRewardPacket(0x17);
        Assert.That(e.Chat, Has.Count.EqualTo(1));
        Assert.That(e.Chat[0].Kind, Is.EqualTo(0x14));
        Assert.That(e.Chat[0].Text, Is.EqualTo(e.Model.Tables.Common("s_dungeonSearch_success_united_reward_reset") ?? ""), "the common string of the data set (a set may lack it)");
        Assert.That(e.C.Reward.GaugeWidth, Is.EqualTo(1), "the panel was refreshed to the zero count");
        e.C.Close();
        e.C.OnRewardPacket(0x17);
        Assert.That(e.Chat, Has.Count.EqualTo(1), "a closed popup answers nothing");
    }

    [Test]
    [GameData]
    public void EveryStepsTooltipCarriesTheRewardLineOnlyForARealItemWithMesoOrExp()
    {
        var rooms = Tables().DungeonRooms;
        foreach (ushort level in new ushort[] { 1, 30, 60, 90 })
        {
            var e = Make(level);
            for (int i = 0; i < e.C.Reward.Steps.Count; i++)
            {
                var s = e.C.Reward.Steps[i];
                var tip = e.C.Reward.Tooltip(s);
                if (s.ItemId == 0) { Assert.That(tip, Is.Null, $"level {level} step {i}"); continue; }
                if (tip == null) continue;                                   // an item the table does not have draws no tooltip
                Assert.That(tip.ContainsKey("itemDamage"), Is.EqualTo(s.Meso > 0 || s.Exp > 0), $"level {level} step {i}");
            }
        }
    }

    [Test]
    [GameData]
    public void AnActiveBoostScalesMesoAndExpByTheDungeonRatesOnlyWithFeatureB9()
    {
        // ApplyBoostRates (uidungeonhelper.cpp:156): with 0xb9 and an active boost meso times GetRateB and exp times GetRateA, the floats of
        // the Gvg packet's kind 42 (OnRates); BoostA/BoostB (end time, owner) are not rates.
        const float rateA = 1.5f, rateB = 2.25f;
        int scaled = 0;
        foreach (var feature in new[] { false, true })
        foreach (long owner in new[] { 77L, 78L })
        {
            var e = Make(features: f => feature && f == DungeonUnitedReward.ResetFeature);
            e.Reward.Records.Apply(Wire(w => { w.Write((byte)0x16); w.Write(Now + 60); w.Write(owner); }));
            e.Reward.Records.OnRates(rateA, rateB);
            Assert.That(e.Reward.Records.IsBoostActive(), Is.EqualTo(owner == 77));
            e.C.OnRewardPacket(0x17);
            bool scale = feature && owner == 77;
            for (int i = 0; i < e.C.Reward.Steps.Count; i++)
            {
                var s = e.C.Reward.Steps[i];
                var rr = new QuestRewards.RewardResult();
                e.Model.Tables.RewardContents.GetReward(s.Row.RewardId, 60, rr);
                var want = scale ? ((long)(rr.Meso * rateB), (long)(rr.Exp * rateA)) : (rr.Meso, rr.Exp);
                Assert.That((s.Meso, s.Exp), Is.EqualTo(want), $"feature={feature} owner={owner} step {i}");
                if (scale && (rr.Meso > 0 || rr.Exp > 0)) scaled++;
            }
        }
        Assert.That(scaled, Is.GreaterThan(0), "no united step gives meso or exp at level 60");
    }
}
