using System.Xml.Linq;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The global client's own rules of the Mushking Royale queue: what <see cref="MapleSurvivalManager"/> refuses before a request goes
/// out, the open times of <see cref="MapleSurvivalTable"/>, and the announcements. A session with the Korean protocol keeps its own.
/// </summary>
public class SurvivalGlobalRulesTests
{
    sealed class Rig
    {
        public readonly List<IOutPacket> Sent = new();
        public readonly List<string> Lines = new(), Sounds = new();
        public readonly List<(string Text, int Kind)> Chat = new();
        public readonly List<(string Text, int Kind)> Notices = new();
        public readonly List<MessageBoxData> Boxes = new();
        public readonly List<(int Id, string Text)> Medals = new();
        public MapleSurvivalManager.SquadParty Party;
        public bool KnownSkin = true;
        public bool Solo, Squad, Field, TableOpen = true;
        public long Now = 1000;
        public MapleSurvivalManager M;

        public Rig(bool gms2 = true)
        {
            M = new MapleSurvivalManager
            {
                Gms2 = () => gms2, Send = Sent.Add, SystemLine = Lines.Add, SystemNotice = (t, k) => Notices.Add((t, k)), ShowBox = Boxes.Add,
                CommonByKey = k => k + " {0} {1}", Common = id => "common " + id, Party = () => Party, SoloShutdown = () => Solo,
                SquadShutdown = () => Squad, OnSurvivalField = () => Field, TableOpen = () => TableOpen, NowMsec = () => Now,
                Throttle = new PacketThrottle(), SkinName = id => "medal " + id, MedalNotice = (id, t) => Medals.Add((id, t)),
                Sound = Sounds.Add, ChatLine = (t, k) => Chat.Add((t, k)), SkinKnown = (_, _) => KnownSkin,
            };
        }

        public Rig At(int state)
        {
            if (state == 1) M.Apply(new SurvivalPacket(SurvivalPacket.MatchStartedMode));
            if (state == 2) M.Apply(new SurvivalPacket(SurvivalPacket.MatchedMode) { CharacterId = 5 });
            Boxes.Clear();
            return this;
        }

        public void Season(int active) =>
            M.Apply(new SurvivalPacket(SurvivalPacket.SeasonMode) { Season = new SurvivalSeason(1, active, 0, "", 0, new int[6]) });
    }

    static readonly MapleSurvivalManager.SquadParty Chief = new(true, true, 2, false), Member = new(true, false, 2, false);

    [Test]
    public void TheSoloQueueIsRefusedWhereItCannotStart()
    {
        void Refused(string why, Action<Rig> set, int state = 0)
        {
            var r = new Rig().At(state);
            set(r);
            Assert.That((r.M.RequestMatch(), r.Sent.Count), Is.EqualTo((false, 0)), why);
        }
        Refused("shut down", r => r.Solo = true);
        Refused("not open", r => { r.TableOpen = false; r.Season(0); });
        Refused("a survival field", r => r.Field = true);
        Refused("a party", r => r.Party = Chief);
        Refused("queued", _ => { }, 1);
        var ok = new Rig();
        Assert.That((ok.M.RequestMatch(), ok.Sent.Count), Is.EqualTo((true, 1)));
        // the Korean version leaves all of it to the server
        var korean = new Rig(false) { Solo = true, Field = true, Party = Chief };
        Assert.That((korean.M.RequestMatch(), korean.Sent.Count), Is.EqualTo((true, 1)));
    }

    [Test]
    public void AMatchedPlayerWhoQueuesAgainGetsTheMatchBox()
    {
        var r = new Rig().At(2);
        Assert.That((r.M.RequestMatch(), r.Sent.Count, r.Boxes.Count), Is.EqualTo((true, 0, 1)));
        Assert.That(r.Boxes[0].Msg, Does.StartWith("s_maple_survival_matching_rejoin"));
    }

    [Test]
    public void AnswersGoOutOnlyInTheirOwnState()
    {
        int Count(int state, Action<MapleSurvivalManager> act, MapleSurvivalManager.SquadParty party = default)
        {
            var r = new Rig().At(state);
            r.Party = party;
            act(r.M);
            return r.Sent.Count;
        }
        Assert.That(new[] { 0, 1, 2 }.Select(s => Count(s, m => m.CancelMatch())), Is.EqualTo(new[] { 0, 1, 0 }), "leave the queue");
        Assert.That(new[] { 0, 1, 2 }.Select(s => Count(s, m => m.RefuseMatch(0))), Is.EqualTo(new[] { 0, 0, 1 }), "refuse the match");
        Assert.That(new[] { 0, 1, 2 }.Select(s => Count(s, m => m.AcceptMatch())), Is.EqualTo(new[] { 0, 0, 1 }), "accept the match");
        Assert.That(Count(2, m => m.AcceptMatch(), Chief), Is.Zero, "the solo match takes no party");
        Assert.That((Count(0, m => m.AcceptRejoin()), Count(0, m => m.AcceptRejoin(), Member)), Is.EqualTo((0, 1)), "the squad's match needs a party");
    }

    [Test]
    public void TheSquadQueueNamesItsRefusal()
    {
        string Why(Action<Rig> set, MapleSurvivalManager.SquadParty? party = null)
        {
            var r = new Rig { Party = party ?? Chief };
            set(r);
            r.M.RequestSquadMatch();
            Assert.That(r.Sent.Count, Is.EqualTo(r.Notices.Count == 0 ? 1 : 0));
            return r.Notices.Count == 0 ? null : r.Notices[0].Text.Split(' ')[0];
        }
        Assert.That(Why(_ => { }), Is.Null);
        Assert.That(Why(_ => { }, Member), Is.EqualTo("s_maple_survival_error_squad_register_only_party_chief"));
        Assert.That(Why(_ => { }, Chief with { Members = 5 }), Is.EqualTo("s_maple_survival_error_squad_register_over_count"));
        Assert.That(Why(r => r.Squad = true), Is.EqualTo("s_maple_survival_ui_cant_now"));
        Assert.That(Why(r => r.Field = true), Is.EqualTo("s_maple_survival_error_not_here"));
    }

    [Test]
    public void TheModeIsClosedOnlyWhenTheServerSaysSo()
    {
        var r = new Rig { TableOpen = false };
        Assert.That(r.M.IsOpen, Is.True, "a server that never sent a season refuses nothing");
        r.Season(1);
        Assert.That(r.M.IsOpen, Is.True, "a running season opens it");
        r.Season(0);
        Assert.That(r.M.IsOpen, Is.False);
        r.TableOpen = true;
        Assert.That(r.M.IsOpen, Is.True, "a period of the table");
    }

    [Test]
    public void MedalAndRewardRequestsAreThrottledOnTheGlobalClient()
    {
        int Sent(bool gms2, Action<MapleSurvivalManager> act, int wait)
        {
            var r = new Rig(gms2);
            act(r.M); r.Now += wait; act(r.M);
            return r.Sent.Count;
        }
        Assert.That((Sent(true, m => m.EquipSkin(0, 1), 400), Sent(true, m => m.EquipSkin(0, 1), 600), Sent(false, m => m.EquipSkin(0, 1), 0)), Is.EqualTo((1, 2, 2)));
        Assert.That((Sent(true, m => m.ClaimRewards(1, 0), 900), Sent(true, m => m.ClaimRewards(1, 0), 1100), Sent(false, m => m.ClaimRewards(1, 0), 0)), Is.EqualTo((1, 2, 2)));
    }

    [Test]
    public void TheAnnouncementsNameTheMedalAndTheLevels()
    {
        foreach (bool gms2 in new[] { true, false })
        {
            var r = new Rig(gms2);
            r.M.Apply(new SurvivalPacket(SurvivalPacket.MedalLearnedMode) { MedalId = 7 });
            const string learned = "s_maple_survival_learn_skin medal 7 ";
            if (gms2) { Assert.That(r.Medals.Single().Id, Is.EqualTo(7)); Assert.That(r.Medals[0].Text, Does.StartWith(learned)); Assert.That(r.Lines, Is.Empty); }
            else { Assert.That(r.Lines.Single(), Does.StartWith(learned)); Assert.That(r.Medals, Is.Empty); }

            r.Lines.Clear();
            r.M.Apply(new SurvivalPacket(SurvivalPacket.PassGainMode) { PassGain = new[] { 1, 4, 2, 3 } });
            var said = gms2 ? r.Notices.Select(n => n.Text).ToList() : r.Lines;
            Assert.That(said, Is.EqualTo(new[] { "s_maple_survival_pass_gain_normal 1 4", "s_maple_survival_pass_gain_paid 2 3" }));
            if (gms2) Assert.That(r.Notices.Select(n => n.Kind), Is.All.EqualTo(3));
        }
    }

    [Test]
    public void TheFinishListHoldsTheLastGameOnTheGlobalClient()
    {
        int Kept(bool gms2)
        {
            var r = new Rig(gms2);
            foreach (long id in new[] { 1L, 2L })
                r.M.Apply(new SurvivalPacket(SurvivalPacket.GameFinishMode) { Finished = new[] { id } });
            return r.M.FinishList.Count;
        }
        Assert.That((Kept(true), Kept(false)), Is.EqualTo((1, 2)));
    }

    static MapleSurvivalTable Table() => new(null, null, XDocument.Parse(
        "<ms2><period id='1' survivalRewardID='1' startTime='2018-08-22-15-00' endTime='2018-10-01-15-00'/>" +
        "<period id='2' survivalRewardID='1' startTime='2030-01-02-03-04' endTime='2030-02-03-04-05'/></ms2>"), null,
        XDocument.Parse("<ms2><survivalPassReward id='1' level='2' type1='additionalEffect' id1='500' value1='3'/>" +
            "<survivalPassReward id='1' level='1' type1='item' id1='9' value1='1' type2='additionalEffect' id2='400' value2='1'/>" +
            "<survivalPassReward id='1' level='5' type1='additionalEffect' id1='600' value1='1'/></ms2>"),
        XDocument.Parse("<ms2><survivalPassReward id='1' level='1' type1='additionalEffect' id1='700' value1='2'/></ms2>"));

    [Test]
    public void TheTableKnowsItsOpenTimes()
    {
        var t = Table();
        Assert.That(new[] { new DateTime(2018, 8, 1), new DateTime(2018, 9, 1), new DateTime(2018, 10, 1, 15, 0, 0), new DateTime(2030, 1, 3) }.Select(t.IsOpen),
            Is.EqualTo(new[] { false, true, false, true }));
        Assert.That(t.NextOpen(new DateTime(2026, 1, 1)), Is.EqualTo(new MapleSurvivalTable.OpenTime(new(2030, 1, 2, 3, 4, 0), new(2030, 2, 3, 4, 5, 0))));
        Assert.That(t.NextOpen(new DateTime(2031, 1, 1)), Is.Null);
        // the period on sale: the running one, else the server's season
        Assert.That((t.Running(new DateTime(2018, 8, 1)), t.Running(new DateTime(2018, 9, 1))?.Id, t.Running(new DateTime(2031, 1, 1))),
            Is.EqualTo(((MapleSurvivalTable.Period)null, (int?)1, (MapleSurvivalTable.Period)null)));
        Assert.That((t.OnSale(new DateTime(2018, 9, 1), 77)?.Id, t.OnSale(new DateTime(2031, 1, 1), 1)?.Id, t.OnSale(new DateTime(2031, 1, 1), 77)?.Id),
            Is.EqualTo(((int?)1, (int?)1, (int?)null)));
    }

    [Test]
    public void TheMenusClosedLineNamesTheNextOpenTime()
    {
        string Common(string key) => key.EndsWith("no_next_period") ? "none" : "{1}/{2}/{0} {3:02d}:{4:02d}:{5:02d} - {7}/{8}/{6} {9:02d}:{10:02d}:{11:02d}";
        Assert.That(MapleSurvivalManager.ClosedText(Table().NextOpen(new DateTime(2026, 1, 1)), Common), Is.EqualTo("1/2/2030 03:04:00 - 2/3/2030 04:05:00"));
        Assert.That(MapleSurvivalManager.ClosedText(null, Common), Is.EqualTo("none"));
    }

    [Test]
    public void TheClaimedLevelsGiveTheirEffects()
    {
        var t = Table();
        Assert.That(t.PassEffects(1, 2, 1), Is.EqualTo(new[] { (400, 1), (500, 3), (700, 2) }));
        Assert.That(t.PassEffects(1, 1, 0), Is.EqualTo(new[] { (400, 1) }));
        Assert.That(t.PassEffects(9, 9, 9), Is.Empty, "no such season");
    }

    [Test]
    public void TheRankingSaysHowLongAgoTheLastGameWas()
    {
        string Say(long s) => GameRankingClient.LastPlayedText(s, id => Ms2.Formats.Text.CommonStringIds.Key(id) + " {0}");
        Assert.That(Say(3 * 86400 + 7200), Is.EqualTo("s_guild_ui_offline_time_day 3"));
        Assert.That(Say(2 * 3600 + 60), Is.EqualTo("s_guild_ui_offline_time_hour 2"));
        Assert.That(Say(5 * 60 + 59), Is.EqualTo("s_guild_ui_offline_time_min 5"));
        Assert.That((Say(59), Say(-10)), Is.EqualTo(("s_guild_ui_offline_time_sec {0}", "s_guild_ui_offline_time_sec {0}")));
    }

    [Test]
    public void EveryMatchBoxHasItsSoundOnTheGlobalClient()
    {
        List<string> Heard(bool gms2, byte mode)
        {
            var r = new Rig(gms2);
            r.M.Apply(new SurvivalPacket(mode) { CharacterId = 5 });
            Assert.That(r.Boxes, Has.Count.EqualTo(1));
            return r.Sounds;
        }
        foreach (byte mode in new[] { SurvivalPacket.MatchedMode, SurvivalPacket.ReinviteMode })
            Assert.That(Heard(true, mode), Is.EqualTo(new[] { "System_Matching_Popup_01" }), "global, mode " + mode);
        Assert.That(Heard(false, SurvivalPacket.MatchedMode), Is.EqualTo(new[] { "guildBattle_MatchingSuccess" }));
        Assert.That(Heard(false, SurvivalPacket.ReinviteMode), Is.Empty);
    }

    [Test]
    public void TheNewRecordBoxHasAnOkButtonAndClosesWithEscape()
    {
        var r = new Rig();
        r.M.Common = id => Ms2.Formats.Text.CommonStringIds.Key(id);
        r.M.Apply(new SurvivalPacket(SurvivalPacket.SeasonRecordMode));
        var box = r.Boxes.Single();
        Assert.That((box.Btn0, box.EnterAllowed, box.NoEscape), Is.EqualTo(("s_word_ok", true, false)));
    }

    [Test]
    public void TheEndOfAGameLeavesTheQueueAloneAndWatchesTheWinner()
    {
        (int State, string Order, int Kept) End(bool gms2, bool flag)
        {
            var r = new Rig(gms2).At(1);
            string order = "";
            r.M.WinnerObserved += () => order += "watch " + r.M.FinishList.Count;
            r.M.GameFinished += won => order += " end " + won;
            r.M.LocalCharacterId = () => 2;
            r.M.Apply(new SurvivalPacket(SurvivalPacket.GameFinishMode) { End = flag, Finished = new[] { 2L } });
            return (r.M.State, order, r.M.FinishList.Count);
        }
        Assert.That(End(true, true), Is.EqualTo((1, "watch 1 end True", 1)));
        Assert.That(End(true, false), Is.EqualTo((1, " end True", 1)));
        Assert.That(End(false, true), Is.EqualTo((0, " end True", 1)), "the Korean version's flag ends the queue");
    }

    [TestCase(false, null, 2L)]
    [TestCase(true, null, 0L)]
    [TestCase(true, 3L, 3L)]
    [TestCase(true, 4L, 0L)]
    public void TheCameraGoesToTheWinnerThePlayerIsOrWatches(bool dead, long? observed, long expected)
    {
        var r = new Rig(true);
        r.M.LocalCharacterId = () => 2;
        r.M.Apply(new SurvivalPacket(SurvivalPacket.GameFinishMode) { End = true, Finished = new[] { 2L, 3L } });
        Assert.That(r.M.WinnerToObserve(dead, observed), Is.EqualTo(expected));
    }

    [Test]
    public void AnIdleQueueForgetsTheLastWinnersOnTheGlobalClient()
    {
        int Kept(bool gms2)
        {
            var r = new Rig(gms2);
            r.M.Apply(new SurvivalPacket(SurvivalPacket.GameFinishMode) { Finished = new[] { 1L } });
            r.M.Apply(new SurvivalPacket(SurvivalPacket.MatchCancelledMode));
            return r.M.FinishList.Count;
        }
        Assert.That((Kept(true), Kept(false)), Is.EqualTo((0, 1)));
    }

    [Test]
    public void AnEndedSeasonDoesNotRefreshTheGlobalWindows()
    {
        foreach (bool gms2 in new[] { true, false })
        {
            var r = new Rig(gms2);
            int refreshed = 0;
            r.M.LobbySeasonChanged += () => refreshed++;
            r.Season(0);
            Assert.That(refreshed, Is.EqualTo(gms2 ? 0 : 1));
            r.Season(1);
            Assert.That(refreshed, Is.EqualTo(gms2 ? 1 : 2));
        }
    }

    [Test]
    public void TheTakenLevelsStartAtOneOnTheGlobalClient()
    {
        foreach (bool gms2 in new[] { true, false })
        {
            var m = new Rig(gms2).M;
            int first = gms2 ? 1 : 0;
            Assert.That((m.RewardLevel, m.SilverClaimed, m.GoldClaimed), Is.EqualTo((first, first, first)));
            m.Apply(new SurvivalPacket(SurvivalPacket.UpdateStatsMode) { SilverClaimed = 0, GoldClaimed = 4 });
            Assert.That((m.SilverClaimed, m.GoldClaimed), Is.EqualTo((0, 4)), "what the server says holds");
        }
    }

    [Test]
    public void ARenewedMedalStaysOneMedalOnTheGlobalClient()
    {
        List<SurvivalMedal> Owned(bool gms2)
        {
            var m = new Rig(gms2).M;
            foreach (long until in new[] { 10L, 20L })
                m.Apply(new SurvivalPacket(SurvivalPacket.MedalAddedMode) { Slot = 1, MedalId = 7, Expiry = until });
            return m.SkinSlots[1].Skins;
        }
        Assert.That(Owned(true), Is.EqualTo(new[] { new SurvivalMedal(7, 20) }));
        Assert.That(Owned(false), Has.Count.EqualTo(2));
    }

    [Test]
    public void AMedalTheTableDoesNotKnowIsNotAnnouncedOnTheGlobalClient()
    {
        var r = new Rig { KnownSkin = false };
        r.M.Apply(new SurvivalPacket(SurvivalPacket.MedalLearnedMode) { MedalId = 7 });
        Assert.That(r.Medals, Is.Empty);
        var korean = new Rig(false) { KnownSkin = false };
        korean.M.Apply(new SurvivalPacket(SurvivalPacket.MedalLearnedMode) { MedalId = 7 });
        Assert.That(korean.Lines, Has.Count.EqualTo(1));
    }

    [Test]
    public void TheRoyaleExperienceIsNamedInTheChat()
    {
        var r = new Rig();
        r.M.Apply(new SurvivalPacket(SurvivalPacket.UpdateStatsMode) { ExpGained = 0 });
        Assert.That(r.Chat, Is.Empty);
        r.M.Apply(new SurvivalPacket(SurvivalPacket.UpdateStatsMode) { ExpGained = 12345 });
        Assert.That(r.Chat.Single(), Is.EqualTo(("s_msg_take_survival_level_exp 12,345 {1}", 8)));
    }

    [Test]
    public void TheCountsFlagStartsANewKillCountOnTheGlobalClient()
    {
        int Kills(bool gms2, bool flag)
        {
            var m = new Rig(gms2).M;
            m.Apply(new SurvivalPacket(SurvivalPacket.OwnKillsMode) { OwnKills = 3 });
            m.Apply(new SurvivalPacket(SurvivalPacket.AliveCountsMode) { AliveFlag = flag });
            return m.OwnKills;
        }
        Assert.That((Kills(true, true), Kills(true, false), Kills(false, true)), Is.EqualTo((0, 3, 3)));
    }

    [Test]
    public void AKillUsesThePassItemOnTheGlobalClient()
    {
        int Uses(bool gms2)
        {
            var m = new Rig(gms2).M;
            int uses = 0;
            m.PassItemDue += () => uses++;
            m.Apply(new SurvivalPacket(SurvivalPacket.OwnKillsMode) { OwnKills = 1 });
            return uses;
        }
        Assert.That((Uses(true), Uses(false)), Is.EqualTo((1, 0)));
    }
}
