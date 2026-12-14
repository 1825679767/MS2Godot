using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The guild battle dialogs on their movies (needs MS2_DATA): the HUD 0x4ec4 (UIPvPGuildTeamDialog) and the result 0x4ec7
/// (UIPvPGuildTeamResultDialog).</summary>
[DataFixture]
public class PvpGuildTeamDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static void Setup()
    {
        var d = DataSets.Dir();
        packs ??= TestData.Packs(d);
        src ??= TestData.Movies(packs);
        tables ??= GameTables.Shared(packs, "en");
    }

    static (UiHost Host, Runtime Run) Load(UiController c)
    {
        Setup();
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, new UiModel(tables)) { ClientStageW = 1920, ClientStageH = 1080 };
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 3; i++) p.Tick();
        return (h, rt);
    }

    static byte[] Bytes(IOutPacket p) { var w = new ByteWriter(); p.Write(w); return w.Buffer.AsSpan(0, w.Length).ToArray(); }

    static string Text(UiHost h, string name, object from = null) =>
        Rt.ToString(h.Get(h.FindNamed(name, from as Ms2.Avm2.Flash.AsDisplayObject), "text"));

    /// <summary>Frames for the close tween to reach the movie's OnEndClose.</summary>
    static void EndTween(UiHost h) { for (int i = 0; i < 90; i++) h.Player.Tick(); }

    const long OwnGuild = 100, OtherGuild = 200;

    static readonly Dictionary<long, GuildBattlePc> Field = new()
    {
        [1] = new(1, "own1", "ownGuild", 10, 500, 1000),
        [2] = new(2, "other1", "otherGuild", 20, 300, 900),
        [3] = new(3, "own2", "ownGuild", 30, 100, 100),
        [4] = new(4, "own3", "ownGuild", 40, 1, 2),
        [5] = new(5, "own4", "ownGuild", 50, 1, 2),
    };

    static PvPGuildTeamDialogController Hud(List<string> calls, long? own = 9) => new()
    {
        OwnGuildId = () => OwnGuild,
        OwnGuildName = () => "ownGuild",
        OwnCharacterId = () => own,
        FieldPc = id => Field.TryGetValue(id, out var pc) ? pc : null,
        ServerTick = () => 10_000,
        StartObserving = name => { calls.Add("watch " + name); return Field.Values.Any(p => p.Name == name); },
        StopObservingPc = () => calls.Add("stop"),
        MassivePanel = (type, text, ms) => { calls.Add($"panel {type} {ms} {text.Length > 0}"); return true; },
        Sound = s => calls.Add("sound " + s),
        MemberPopup = (x, y, name) => calls.Add($"popup {x} {y} {name}"),
    };

    static TeamPvpRound Round(int endTime, params long[] ids) =>
        new(2, endTime, 0, ids, new TeamPvpScore(OtherGuild, 1), new TeamPvpScore(OwnGuild, 3));

    /// <summary>The movie functions each dialog calls are the movie's own: the HUD component's and its six slots', and the result
    /// root's.</summary>
    [Test, GameData]
    public void TheMoviesHaveTheFunctionsTheDialogsCall()
    {
        var hud = Hud(new List<string>());
        var (h, rt) = Load(hud);
        Assert.That(hud.FindEntity(), Is.Not.Null, "the entity by its class");
        var comp = h.FindNamed("m_pvpGuildTeamComponent");
        Assert.That(comp, Is.Not.Null);
        foreach (var n in new[] { "setTime", "clearTime", "setLeftGuildMark", "setRightGuildMark" })
            Assert.That(h.Has(comp, n), Is.True, "component." + n);
        foreach (var side in new[] { "m_leftPlayer", "m_rightPlayer" })
            for (int i = 1; i <= 3; i++)
            {
                var slot = h.FindNamed(side + i, comp);
                Assert.That(slot, Is.Not.Null, side + i);
                foreach (var n in new[] { "showCharInfo", "hideInfo", "setHpBar" }) Assert.That(h.Has(slot, n), Is.True, side + i + "." + n);
                Assert.That(h.FindNamed("m_observeButton", slot), Is.Not.Null, side + i + ".m_observeButton");
            }
        foreach (var n in new[] { "m_roundText", "m_leftGuildName", "m_rightGuildName", "m_leftGuildScore", "m_rightGuildScore" })
            Assert.That(h.FindNamed(n), Is.Not.Null, n);
        Assert.That(rt.Errors, Is.Empty, hud.Movie);

        var result = new PvPGuildTeamResultDialogController();
        var (h2, rt2) = Load(result);
        foreach (var n in new[] { "setLeftData", "setRightData", "setRewardText", "setRewardIcon", "setLeftGuildMark", "setRightGuildMark" })
            Assert.That(h2.Has(h2.Entity, n), Is.True, result.Movie + "." + n);
        Assert.That(h2.FindNamed("m_msg"), Is.Not.Null);
        Assert.That(rt2.Errors, Is.Empty, result.Movie);
    }

    /// <summary>Both dialogs' SetGuildMark ask FUN_141029590 with the guild id, its mark and the battle default
    /// (DEFAULT_GUILD_MARK_IMAGE_BATTLE_PATH), and a downloaded mark set again later goes to the same side.</summary>
    [Test, GameData]
    public void TheMarksAskForTheDownloadWithTheBattleDefault()
    {
        Setup();
        string def = PvPGuildTeamDialogController.DefaultMark(tables);
        var asked = new List<(long, string, string)>();
        Func<long, string, string, string> path = (id, mark, d) => { asked.Add((id, mark, d)); return d; };
        var hud = Hud(new List<string>());
        hud.GuildMarkPath = path;
        hud.SetGuilds(new PvpGuildTeams(new PvpTeamGuild(OtherGuild, "otherGuild", "o/m"), new PvpTeamGuild(OwnGuild, "ownGuild", "w/m")));
        Load(hud);
        Assert.That(asked, Is.EqualTo(new[] { (OtherGuild, "o/m", def), (OwnGuild, "w/m", def) }));
        asked.Clear();
        hud.SetGuildMark(OwnGuild, "w/m");
        hud.SetGuildMark(300, "x");
        Assert.That(asked, Is.EqualTo(new[] { (OwnGuild, "w/m", def) }), "a guild not in the battle is left");

        asked.Clear();
        var result = new PvPGuildTeamResultDialogController { Tables = tables, OwnGuildId = () => OwnGuild, GuildMarkPath = path };
        result.SetGuildBattleResult(new PvpGuildBattleResult(new PvpResultGuild("a", OwnGuild, 3, 4, 5, "w/m"), new PvpResultGuild("b", OtherGuild, 1, 6, 7, ""), 0));
        Load(result);
        Assert.That(asked, Does.Contain((OwnGuild, "w/m", def)).And.Contain((OtherGuild, "", def)));
    }

    /// <summary>The HUD shows the own guild on the left (names and scores); a round held before the movie shows at its load; the
    /// round's field PCs fill the own guild's side (by guild name) and the other's, three each; hp goes to the slot of that id; with
    /// no end time the slots stay empty. It is not closable and does not tween.</summary>
    [Test, GameData]
    public void TheHudShowsTheGuildsAndFillsTheRoundSlots()
    {
        var calls = new List<string>();
        var c = Hud(calls);
        c.SetGuilds(new PvpGuildTeams(new PvpTeamGuild(OtherGuild, "otherGuild", ""), new PvpTeamGuild(OwnGuild, "ownGuild", "")));
        c.ShowRound(Round(70_000, 1, 2, 3, 4, 5, 77));      // before the movie: kept
        Assert.That(c.PendingRound, Is.Not.Null);
        var (h, rt) = Load(c);
        Assert.That(c.PendingRound, Is.Null, "shown at the load");
        Assert.That((Text(h, "m_leftGuildName"), Text(h, "m_rightGuildName")), Is.EqualTo(("ownGuild", "otherGuild")));
        Assert.That((Text(h, "m_leftGuildScore"), Text(h, "m_rightGuildScore")), Is.EqualTo(("3", "1")));
        Assert.That(Text(h, "m_roundText"), Is.EqualTo("ROUND 2"));
        Assert.That(c.SlotIds, Is.EqualTo(new long[] { 1, 2, 3, 4 }), "three of the own guild, one of the other; 5 and 77 none");
        Assert.That(c.EndTime, Is.EqualTo(70_000u));
        var left1 = h.FindNamed("m_leftPlayer1");
        Assert.That(Text(h, "m_playerName", left1), Is.EqualTo("own1"));
        Assert.That(Text(h, "m_playerName", h.FindNamed("m_rightPlayer1")), Is.EqualTo("other1"));
        c.SetHp(2, 10, 900);
        c.SetHp(77, 10, 900);                               // no slot: nothing
        c.Update();
        c.ShowRound(Round(0, 1, 2));
        Assert.That(c.SlotIds, Is.Empty, "no end time: no slots");
        Assert.That((c.AlwaysOn, c.NotClosable, rt.Errors), Is.EqualTo((true, false, new List<string>())), "flag 0 (uipvpguildteamdialog.cpp:147), not flag 1");
    }

    /// <summary>onObserve watches a fighter and selects its button; the same name again stops; MyPC's stop clears the name; while
    /// the local PC is in the round the buttons are off; OnGuildMemberPopupMenu opens the menu with its name; 't' shows the panel
    /// of the winner (own: win + its two sounds, other: lose + its sound, none: draw) and stops the spectate; the close stops it.</summary>
    [Test, GameData]
    public void TheHudObservesAFighterAndShowsTheRoundResult()
    {
        var calls = new List<string>();
        var c = Hud(calls);
        c.SetGuilds(new PvpGuildTeams(new PvpTeamGuild(OwnGuild, "ownGuild", ""), new PvpTeamGuild(OtherGuild, "otherGuild", "")));
        var (h, rt) = Load(c);
        c.ShowRound(Round(70_000, 1, 2));
        Assert.That(c.OnCallback("onObserve", new object[] { "other1" }), Is.True);
        Assert.That((c.Observed, calls.Last()), Is.EqualTo(("other1", "watch other1")));
        var rightButton = h.FindNamed("m_observeButton", h.FindNamed("m_rightPlayer1"));
        var leftButton = h.FindNamed("m_observeButton", h.FindNamed("m_leftPlayer1"));
        Assert.That((Rt.ToBoolean(h.Get(rightButton, "selected")), Rt.ToBoolean(h.Get(leftButton, "selected"))), Is.EqualTo((true, false)));
        Assert.That(c.OnCallback("onobserve", new object[] { "OTHER1" }), Is.True);
        Assert.That((c.Observed, calls.Last()), Is.EqualTo(("", "stop")));
        Assert.That(Rt.ToBoolean(h.Get(rightButton, "selected")), Is.False);
        c.OnCallback("onObserve", new object[] { "own1" });
        c.ClearObservedPlayer();
        Assert.That((c.Observed, Rt.ToBoolean(h.Get(leftButton, "selected"))), Is.EqualTo(("", false)));
        c.OnCallback("onObserve", new object[] { "nobody" });
        Assert.That(calls.TakeLast(2), Is.EqualTo(new[] { "watch nobody", "stop" }), "no PC of that name: stopped");

        var playing = Hud(calls, own: 1);
        playing.SetGuilds(new PvpGuildTeams(new PvpTeamGuild(OwnGuild, "ownGuild", ""), new PvpTeamGuild(OtherGuild, "otherGuild", "")));
        var (h2, _) = Load(playing);
        playing.ShowRound(Round(70_000, 1, 2));
        Assert.That(Rt.ToBoolean(h2.Get(h2.FindNamed("m_observeButton", h2.FindNamed("m_rightPlayer1")), "enabled")), Is.False);

        Assert.That(c.OnCallback("OnGuildMemberPopupMenu", new object[] { 10.0, 20.0, "other1" }), Is.True);
        Assert.That(calls.Last(), Is.EqualTo("popup 10 20 other1"));
        calls.Clear();
        c.OnTeamPvp(new TeamPvpResult(OwnGuild));
        c.OnTeamPvp(new TeamPvpResult(OtherGuild));
        c.OnTeamPvp(new TeamPvpResult(0));
        Assert.That(calls, Is.EqualTo(new[]
        {
            "panel 2 4000 True", "sound " + PvPGuildTeamDialogController.WinGameSound, "sound " + PvPGuildTeamDialogController.SemiWinSound, "stop",
            "panel 0 4000 True", "sound " + PvPGuildTeamDialogController.SemiLoseSound, "stop",
            "panel 4 4000 True", "stop",
        }));
        calls.Clear();
        c.Close();
        Assert.That(calls, Is.EqualTo(new[] { "stop" }));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>The guild battle result: the own guild (A, the winner) on the left with its time, the other's minutes with the
    /// negative seconds line, the reward line and item icon, the win sounds; the other's view swaps sides and plays the lose
    /// sounds; its unload sends Pvp 0x68 once. A vs game result (mode 1) sends nothing at its close.</summary>
    [Test, GameData]
    public void TheResultShowsBothGuildsAndSendsTheCloseInABattleOnly()
    {
        Setup();
        var sent = new List<IOutPacket>();
        var sounds = new List<string>();
        var c = new PvPGuildTeamResultDialogController { Tables = tables, OwnGuildId = () => OwnGuild, Send = sent.Add, Sound = sounds.Add };
        var battle = new PvpGuildBattleResult(new PvpResultGuild("ownGuild", OwnGuild, 3, 4, 5, ""),
            new PvpResultGuild("otherGuild", OtherGuild, 1, 6, -7, ""), 2);
        c.SetGuildBattleResult(battle);
        Assert.That((c.Mode, c.Swap, c.A.Result, c.B.Result, c.RewardItemId), Is.EqualTo((0, true, "win", "lose", PvPGuildTeamResultDialogController.RewardItem)));
        Assert.That(c.A.Time, Is.Not.Empty);
        Assert.That(c.B.Time, Does.StartWith("6"), "the minutes, then the negative seconds line");
        Assert.That(c.B.Time.Length, Is.GreaterThan(1));
        Assert.That(c.Reward, Is.Not.Empty);
        string itemName = tables.StringTableText(1, PvPGuildTeamResultDialogController.RewardItem) ?? "";
        Assert.That(c.Title, Is.Not.Empty.And.EqualTo(tables.Common(PvPGuildTeamResultDialogController.BattleTitleKey)));
        Assert.That(itemName, Is.Not.Empty, "the reward item has a name");
        Assert.That(c.Reward, Does.Contain(itemName).And.Contain("2"), "0x401 with the item name and the count");
        Assert.That(c.B.Time, Is.EqualTo("6" + Ms2.Quest.ClientFormat.Format(tables.Common(PvPGuildTeamResultDialogController.NegativeSecondsText), -7)));
        var (h, rt) = Load(c);
        Assert.That(Text(h, "m_msg"), Is.EqualTo(c.Title));
        Assert.That(Text(h, "m_msg", h.FindNamed("m_leftGuildName")), Is.EqualTo("ownGuild"));
        Assert.That(Text(h, "m_msg", h.FindNamed("m_rightGuildName")), Is.EqualTo("otherGuild"));
        Assert.That(Text(h, "m_msg", h.FindNamed("m_leftGuildScore")), Is.EqualTo("3"));
        Assert.That(sounds, Is.EqualTo(new[]
        {
            PvPGuildTeamResultDialogController.WinSound, PvPGuildTeamResultDialogController.WinSound2,
            PvPGuildTeamResultDialogController.WinNotice, PvPGuildTeamResultDialogController.RewardSound,
        }));
        Assert.That(rt.Errors, Is.Empty);
        Assert.That(c.OnCallback("OnClose", Array.Empty<object>()), Is.True);
        EndTween(h);
        c.Close();
        EndTween(h);
        Assert.That(sent.Select(Bytes), Is.EqualTo(new[] { Bytes(new PvpRequest(PvPGuildTeamResultDialogController.CloseRequest)) }));
        // the HUD keeps this controller: a second open sends its own 0x68 at its close
        var (h2, _) = Load(c);
        c.Close();
        EndTween(h2);
        Assert.That(sent.Count, Is.EqualTo(2), "one 0x68 per opened dialog");

        sounds.Clear();
        var other = new PvPGuildTeamResultDialogController { Tables = tables, OwnGuildId = () => OtherGuild, Sound = sounds.Add };
        other.SetGuildBattleResult(battle);
        var (h3, _) = Load(other);
        Assert.That(other.Swap, Is.False);
        Assert.That(Text(h3, "m_msg", h3.FindNamed("m_leftGuildName")), Is.EqualTo("otherGuild"));
        Assert.That(sounds, Is.EqualTo(new[]
        {
            PvPGuildTeamResultDialogController.LoseSound, PvPGuildTeamResultDialogController.LoseNotice, PvPGuildTeamResultDialogController.RewardSound,
        }));

        sent.Clear();
        var vs = new PvPGuildTeamResultDialogController { Tables = tables, OwnGuildId = () => OwnGuild, Send = sent.Add, Sound = sounds.Add };
        vs.SetVsGameResult(new[] { (OwnGuild, "ownGuild", "", 2), (OtherGuild, "otherGuild", "", 5) });
        Assert.That((vs.Mode, vs.A.Result, vs.B.Result, vs.RewardItemId, vs.PlaysSound), Is.EqualTo((1, "lose", "win", 0, false)));
        Assert.That(vs.Reward, Is.EqualTo(Ms2.Quest.ClientFormat.Format(tables.Common(PvPGuildTeamResultDialogController.VsGameLoseKey), "otherGuild")));
        var (h4, rt4) = Load(vs);
        vs.Close();
        EndTween(h4);
        Assert.That(sent, Is.Empty, "a vs game sends no close");
        Assert.That(rt4.Errors, Is.Empty);
        vs.SetVsGameResult(new[] { (OwnGuild, "ownGuild", "", 3), (OtherGuild, "otherGuild", "", 3) });
        Assert.That((vs.A.Result, vs.B.Result), Is.EqualTo(("draw", "draw")));
    }
}
