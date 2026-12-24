using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The pass mode's Mushking Royale window UIMapleSurvivalPassDialog (0x4fc1, movie uimaplesurvivalpassdialog) as
/// <see cref="MapleSurvivalPassDialogController"/> (the restored client's maplesurvivalpassdialog.cpp): the solo / squad queue
/// controls, the season's reward pages, the claim and the pass buy sends byte for byte, and the squad register.
/// </summary>
[DataFixture]
[NonParallelizable]   // sets DrawnText.Percent, which every controller reads
public class MapleSurvivalPassDialogTests
{
    static readonly PerDataSet<(PackSet, MovieSource)> dataBySet = new();

    static (PackSet Packs, MovieSource Src) Data()
    {
        if (dataBySet.Value.Item1 == null)
        {
            var p = TestData.Packs(DataSets.Dir());
            dataBySet.Value = (p, TestData.Movies(p));
        }
        return dataBySet.Value;
    }

    static byte[] GlobalBytes(IOutPacket p)
    {
        var w = new Maple2.PacketLib.Tools.ByteWriter();
        if (p is IProfileOutPacket byProfile) byProfile.Write(w, Ms2.Net.ProtocolProfile.Gms2); else p.Write(w);
        return w.Buffer.AsSpan(0, w.Length).ToArray();
    }

    static byte[] Bytes(IOutPacket p) { var w = new Maple2.PacketLib.Tools.ByteWriter(); p.Write(w); return w.Buffer.AsSpan(0, w.Length).ToArray(); }

    sealed class Rig
    {
        public UiHost Host;
        public MapleSurvivalPassDialogController C;
        public MapleSurvivalManager M;
        public UiModel Model;
        public MapleSurvivalManager.SquadParty Party;
        public readonly List<IOutPacket> Sent = new();
        public readonly List<string> Notices = new(), Lines = new();
        public readonly List<MessageBoxData> Boxes = new();
        public readonly List<(string Text, int Kind)> Refusals = new();
        public int SeasonId;
        public ICharacterFolder Folder;
        public object Find(string n, object parent = null) => Host.Child(n, parent);
        public bool Visible(object o) => o != null && Rt.ToBoolean(Host.Get(o, "visible"));
        public string Text(object o) => Rt.ToString(Host.Get(o, "text"));
        public object Main => Find("m_mainInfo");
        public object Reward => Find("m_rewardInfo");
        public object Row(int i) => Find("m_reward" + (i + 1), Reward);
        public void Click(object button) => Host.Invoke(button, "dispatchEvent", Host.RT.Construct(Host.RT.GetClass("scaleform.clik.events.ButtonEvent"), new object[] { "buttonClick" }));
        public byte[][] SentBytes => Sent.Select(Bytes).ToArray();
        public int CurrentFrame(object clip) => (int)Rt.ToNumber(Host.Get(clip, "currentFrame"));
        public string FrameLabel(object clip) => Rt.ToString(Host.Get(clip, "currentFrameLabel"));
    }

    /// <summary>The first season of the data set that has free pass rewards, 0 when the data set has none (the pass tables load only
    /// with the pass mode feature).</summary>
    static int PassSeason(MapleSurvivalTable t) => t.Periods.Keys.OrderBy(k => k).FirstOrDefault(k => t.PassRewards(false, k).Count > 0);

    static Rig Open(bool queueSeason = true, MapleSurvivalManager.SquadParty? party = null, Action<Rig> prepare = null)
    {
        var (packs, src) = Data();
        var r = new Rig();
        r.Model = new UiModel(GameTables.Shared(packs, "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f) };
        r.Party = party ?? default;
        long now = 1000;
        r.M = new MapleSurvivalManager
        {
            Send = r.Sent.Add, CommonByKey = k => r.Model.Tables.Common(k), SystemLine = r.Lines.Add, SystemNotice = (t, k) => r.Refusals.Add((t, k)),
            ShowBox = r.Boxes.Add, NowMsec = () => now, Throttle = new PacketThrottle(), Party = () => r.Party,
        };
        var t = r.Model.Tables.MapleSurvival;
        r.SeasonId = PassSeason(t);
        if (queueSeason && r.SeasonId != 0)
            r.M.Apply(new SurvivalPacket(SurvivalPacket.SeasonMode) { Season = new SurvivalSeason(r.SeasonId, 1, 0, "Season", 0, new int[6]) });
        var c = r.C = new MapleSurvivalPassDialogController(r.M)
        {
            CommonByKey = k => r.Model.Tables.Common(k),
            SystemNotice = (text, _) => r.Notices.Add(text),
            Table = () => r.Model.Tables.MapleSurvival,
            FeatureEnabled = r.Model.IsFeatureEnabled,
        };
        prepare?.Invoke(r);
        r.M.StateChanged += c.RefreshState;
        r.M.PassSeasonChanged += c.RefreshSeason;
        r.M.RecordChanged += c.RefreshRecord;
        r.M.SkinsChanged += c.RefreshSkins;
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        r.Host = new UiHost(p, c, r.Model) { Folder = r.Folder };
        Assert.That(r.Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        Assert.That(rt.Errors, Is.Empty);
        return r;
    }

    static void Record(Rig r, bool gold, int level, long exp, int silver, int goldClaimed) =>
        r.M.Apply(new SurvivalPacket(SurvivalPacket.UpdateStatsMode) { GoldPass = gold, Level = level, Exp = exp, SilverClaimed = silver, GoldClaimed = goldClaimed });

    [Test]
    [GameData]
    public void TheWindowOpensSoloWithRegisterShown()
    {
        var r = Open();
        Assert.That(r.Main, Is.Not.Null);
        Assert.That(r.Visible(r.Find("m_registerButton", r.Main)), Is.True);
        Assert.That(r.Visible(r.Find("m_unregisterButton", r.Main)), Is.False);
        Assert.That(r.Visible(r.Find("m_modeSelector")), Is.False);
        Assert.That(r.C.GaugeWidth, Is.GreaterThan(0));
        Assert.That(r.C.Squad, Is.False);
        Assert.That(r.FrameLabel(r.Find("m_mainInfoBG", r.Main)), Is.EqualTo("solo"));
        Assert.That(r.Text(r.Find("m_modeText", r.Main)), Is.EqualTo(r.Model.Tables.Common("s_maple_survival_ui_info_mode_solo") ?? ""));
        // the info icons stand clear of their labels
        var title = r.Find("m_skinInfoTitle", r.Find("m_skinInfo"));
        var icon = r.Find("m_skinInfoButton", r.Find("m_skinInfo"));
        if (title != null && icon != null)
            Assert.That(Rt.ToNumber(r.Host.Get(icon, "x")), Is.EqualTo((int)(Rt.ToNumber(r.Host.Get(title, "x")) + Rt.ToNumber(r.Host.Get(title, "textWidth")) + 5)));
    }

    [Test]
    [GameData]
    public void SoloRegisterQueuesAndUnregisterLeaves()
    {
        var r = Open();
        r.Click(r.Find("m_registerButton", r.Main));
        Assert.That(r.SentBytes, Is.EqualTo(new[] { new byte[] { 0x00 } }));
        r.M.Apply(new SurvivalPacket(SurvivalPacket.MatchStartedMode));
        Assert.That((r.Visible(r.Find("m_registerButton", r.Main)), r.Visible(r.Find("m_unregisterButton", r.Main))), Is.EqualTo((false, true)));
        r.Sent.Clear();
        r.C.OnRegister();
        Assert.That(r.Sent, Is.Empty);
        Assert.That(r.Notices, Is.EqualTo(new[] { r.Model.Tables.Common("s_maple_survival_ui_cant_now") ?? "" }));
        r.Click(r.Find("m_unregisterButton", r.Main));
        Assert.That(r.SentBytes, Is.EqualTo(new[] { new byte[] { 0x02 } }));
    }

    [Test]
    [GameData]
    public void SquadModeRegistersTheSquadAndKeepsTheModeRules()
    {
        var r = Open(party: new MapleSurvivalManager.SquadParty(false, false, 0, false));
        // setting opens the selector, the squad button picks squad mode
        r.Click(r.Find("m_settingButton", r.Main));
        Assert.That(r.Visible(r.Find("m_modeSelector")), Is.True);
        r.Click(r.Find("m_squadSelectButton", r.Find("m_modeSelector")));
        Assert.That(r.C.Squad, Is.True);
        Assert.That(r.Visible(r.Find("m_modeSelector")), Is.False);
        Assert.That(r.FrameLabel(r.Find("m_mainInfoBG", r.Main)), Is.EqualTo("squad"));
        Assert.That(r.Text(r.Find("m_modeText", r.Main)), Is.EqualTo(MapleSurvivalPassDialogControllerText(r, "s_maple_survival_ui_info_mode_squad", 1)));
        // squad register: mode 4, no payload
        r.Click(r.Find("m_registerButton", r.Main));
        Assert.That(r.SentBytes, Is.EqualTo(new[] { new byte[] { 0x04 } }));
        // registered in the party book: unregister shown, the mode can no longer change
        r.Party = new MapleSurvivalManager.SquadParty(false, false, 0, true);
        r.C.RefreshState();
        Assert.That((r.Visible(r.Find("m_registerButton", r.Main)), r.Visible(r.Find("m_unregisterButton", r.Main))), Is.EqualTo((false, true)));
        r.Click(r.Find("m_settingButton", r.Main));
        Assert.That(r.Notices, Is.EqualTo(new[] { r.Model.Tables.Common("s_maple_survival_ui_info_mode_cant_registed") ?? "" }));
        Assert.That(r.Visible(r.Find("m_modeSelector")), Is.False);
    }

    /// <summary>The unregister button in squad mode: the global client's squad cancel (5), only from the chief of a party and once a
    /// second; in solo mode its solo cancel (1). A Korean session sends 2 in both modes.</summary>
    [Test]
    [GameData]
    public void SquadUnregisterSendsTheSquadCancelOnAGlobalSession()
    {
        var r = Open(party: new MapleSurvivalManager.SquadParty(false, false, 0, false));
        r.C.OnSelectMode(2);
        r.C.OnUnregister();
        Assert.That(r.SentBytes, Is.EqualTo(new[] { new byte[] { 0x02 } }), "a Korean session");
        r.Sent.Clear();
        r.M.Gms2 = () => true;
        r.Party = new MapleSurvivalManager.SquadParty(true, false, 3, true);
        r.C.OnUnregister();
        Assert.That(r.Sent, Is.Empty, "not the chief");
        r.Party = new MapleSurvivalManager.SquadParty(true, true, 3, true);
        r.C.OnUnregister();
        r.C.OnUnregister();
        Assert.That(r.Sent.Select(GlobalBytes), Is.EqualTo(new[] { new byte[] { 0x05 } }));
    }

    static string MapleSurvivalPassDialogControllerText(Rig r, string key, int count) => ClientFormat.Format(r.Model.Tables.Common(key) ?? "", count, MapleSurvivalPassDialogController.SquadSize);

    [Test]
    [GameData]
    public void SquadRegisterRefusalsAndPartyModeRefusal()
    {
        var r = Open(party: new MapleSurvivalManager.SquadParty(true, false, 2, false));
        Assert.That(r.C.ModeRefusal(), Is.EqualTo("s_maple_survival_ui_info_mode_cant_in_party"));
        r.C.OnSelectMode(2);                     // a party blocks the mode change
        Assert.That(r.C.Squad, Is.False);
        Assert.That(r.Notices, Is.EqualTo(new[] { r.Model.Tables.Common("s_maple_survival_ui_info_mode_cant_in_party") ?? "" }));
        Assert.That(MapleSurvivalManager.SquadRefusal(new(true, false, 2, false)), Is.EqualTo("s_maple_survival_error_squad_register_only_party_chief"));
        Assert.That(MapleSurvivalManager.SquadRefusal(new(true, true, MapleSurvivalManager.SquadOverCount, false)), Is.EqualTo("s_maple_survival_error_squad_register_over_count"));
        Assert.That(MapleSurvivalManager.SquadRefusal(new(true, true, 3, true)), Is.EqualTo("s_maple_survival_ui_cant_now"));
        Assert.That(MapleSurvivalManager.SquadRefusal(new(true, true, 3, false)), Is.Null);
        Assert.That(r.M.RequestSquadMatch(), Is.False);
        Assert.That(r.Sent, Is.Empty);
        // the refusal is ShowSystemNotice(text, 1, 1) (maplesurvival.cpp:417); only the rejoin line is kind 2
        Assert.That(r.Lines, Is.Empty);
        Assert.That(r.Refusals, Is.EqualTo(new[] { (r.Model.Tables.Common("s_maple_survival_error_squad_register_only_party_chief"), 1) }));
    }

    static PartyUser Member(long id) => new() { AccountId = id + 100, CharacterId = id, Name = "n" + id, MapId = 2000001, Level = 30, Channel = 1 };

    [Test]
    [GameData]
    public void TheOpenWindowFollowsThePartyBookMessages()
    {
        var r = Open();
        var book = new PartyBook();
        r.M.Party = () => new MapleSurvivalManager.SquadParty(book.IsInParty, book.IsLeader(1), book.Members.Count, book.SurvivalSquadRegistered);
        r.C.OnSelectMode(2);
        Assert.That(r.C.Squad, Is.True);
        var main = r.Main;
        // before the window follows the book, a party message leaves the mode text and the buttons as they were
        book.Apply(new PartyInfo(false, 1, 1, new[] { new PartyInfoMember(false, Member(1)), new PartyInfoMember(false, Member(2)) }, false, 0), 1, false);
        Assert.That(r.Text(r.Find("m_modeText", main)), Is.EqualTo(MapleSurvivalPassDialogControllerText(r, "s_maple_survival_ui_info_mode_squad", 1)), "not followed yet");
        var unhook = MapleSurvivalPassDialogController.FollowParty(book, () => r.C);
        book.Apply(new PartyJoin(Member(3)), 1, false);
        Assert.That(r.Text(r.Find("m_modeText", main)), Is.EqualTo(MapleSurvivalPassDialogControllerText(r, "s_maple_survival_ui_info_mode_squad", 3)));
        Assert.That(r.Text(r.Find("m_modeText", main)), Does.Not.Contain("{"), "every format arg of the squad text is filled");
        Assert.That((r.Visible(r.Find("m_registerButton", main)), r.Visible(r.Find("m_unregisterButton", main))), Is.EqualTo((true, false)));
        book.Apply(new PartySurvivalSquadRegister(true, false), 1, false);       // the register answer: unregister takes the place of register
        Assert.That((r.Visible(r.Find("m_registerButton", main)), r.Visible(r.Find("m_unregisterButton", main))), Is.EqualTo((false, true)));
        unhook();
        book.Apply(new PartySurvivalSquadRegister(false, false), 1, false);
        Assert.That(r.Visible(r.Find("m_unregisterButton", main)), Is.True, "unhooked: no refresh");
    }

    [Test]
    [GameData]
    public void TheSkinPlusButtonsAskTheHostForTheSkinWindowOnTheirSlot()
    {
        var r = Open();
        var slots = new List<int>();
        r.C.OpenSkinWindow = slots.Add;
        r.C.OnSkinPlus(1);
        r.C.OnSkinPlus(3);                  // not a slot
        Assert.That(slots, Is.EqualTo(new[] { 1 }));
    }

    [Test]
    [GameData]
    public void TheRewardPagesShowTheSeasonsLevelsAndTheClaimSendsWhatIsOwed()
    {
        var r = Open();
        var t = r.Model.Tables.MapleSurvival;
        if (r.SeasonId == 0) { Assert.That(MapleSurvivalTableHasNoPass(t), Is.True, "no season with pass rewards but pass tables present"); return; }
        var free = t.PassRewards(false, r.SeasonId);
        var paid = t.PassRewards(true, r.SeasonId);
        int max = Math.Max(free.Keys.Max(), paid.Count == 0 ? 0 : paid.Keys.Max());
        Record(r, gold: false, level: 12, exp: 0, silver: 0, goldClaimed: 0);
        Assert.That(r.C.Page, Is.EqualTo(1));
        Assert.That(r.C.MaxRewardLevel(), Is.EqualTo(max));
        // the rows follow the levels: shown with a reward, the level text on it
        for (int i = 0; i < MapleSurvivalPassDialogController.Rows; i++)
        {
            int level = r.C.Page + i;
            bool has = free.ContainsKey(level) || paid.ContainsKey(level);
            Assert.That(r.Visible(r.Row(i)), Is.EqualTo(has), $"row {i}");
            if (has) Assert.That(r.Text(r.Find("m_levelText", r.Row(i))), Is.EqualTo(level.ToString()));
        }
        Assert.That(r.Visible(r.Find("m_freeRewardComplete", r.Reward)), Is.False);
        Assert.That(r.FrameLabel(r.Find("m_paidPassInfo", r.Reward)), Is.EqualTo("ticket_off"));
        // the claim: level 12, nothing claimed, no pass -> a page of the free track only
        r.Click(r.Find("m_receiveButton"));
        Assert.That(r.SentBytes, Is.EqualTo(new[] { new byte[] { 0x23, 8, 0, 0, 0, 0, 0, 0, 0 } }));
        // next page, then back
        if (max > MapleSurvivalPassDialogController.Rows)
        {
            r.Click(r.Find("m_nextPage", r.Reward));
            Assert.That(r.C.Page, Is.EqualTo(Math.Min(1 + MapleSurvivalPassDialogController.Rows, Math.Max(max - MapleSurvivalPassDialogController.Rows + 1, 1))));
            r.Click(r.Find("m_prevPage", r.Reward));
            Assert.That(r.C.Page, Is.EqualTo(1));
        }
        // the pass shows the ticket and starts the page at the lower claimed track
        Record(r, gold: true, level: 12, exp: 0, silver: 9, goldClaimed: 3);
        Assert.That(r.FrameLabel(r.Find("m_paidPassInfo", r.Reward)), Is.EqualTo("ticket_on"));
        Assert.That(r.C.Page, Is.EqualTo(Math.Max(Math.Min(3, max - MapleSurvivalPassDialogController.Rows + 1), 1)));
    }

    static bool MapleSurvivalTableHasNoPass(MapleSurvivalTable t) => t.Periods.Keys.All(k => t.PassRewards(false, k).Count == 0);

    [Test]
    public void ClaimCountsPageAndCellFrameRules()
    {
        // no pass: the free track up to a page below the level, nothing paid
        Assert.That(MapleSurvivalPassDialogController.ClaimCounts(12, 0, 0, false), Is.EqualTo((8, 0)));
        Assert.That(MapleSurvivalPassDialogController.ClaimCounts(3, 5, 0, false), Is.EqualTo((0, 0)));
        // the pass: both tracks stop at the same level
        Assert.That(MapleSurvivalPassDialogController.ClaimCounts(12, 9, 3, true), Is.EqualTo((2, 8)));
        Assert.That(MapleSurvivalPassDialogController.ClaimCounts(20, 10, 10, true), Is.EqualTo((8, 8)));
        Assert.That(MapleSurvivalPassDialogController.ClaimCounts(12, 9, 3, true), Is.EqualTo((Math.Max(Math.Min(9 + 3, 3 + 8) - 9, 0), Math.Max(Math.Min(9 + 3, 3 + 8) - 3, 0))));
        Assert.That(MapleSurvivalPassDialogController.FirstPage(9, 3, true), Is.EqualTo(3));
        Assert.That(MapleSurvivalPassDialogController.FirstPage(9, 3, false), Is.EqualTo(9));
        Assert.That(MapleSurvivalPassDialogController.FirstPage(2, 7, true), Is.EqualTo(2));
        Assert.That(MapleSurvivalPassDialogController.CellFrame(4, false, 4, false, 1), Is.EqualTo("received"));
        Assert.That(MapleSurvivalPassDialogController.CellFrame(5, true, 4, false, 9), Is.EqualTo("needPaidPass"));
        Assert.That(MapleSurvivalPassDialogController.CellFrame(5, true, 4, true, 4), Is.EqualTo("needLevel"));
        Assert.That(MapleSurvivalPassDialogController.CellFrame(5, false, 4, false, 5), Is.EqualTo("normal"));
    }

    [Test]
    [GameData]
    public void BuyingThePassAsksThenSendsThePrice()
    {
        var r = Open();
        if (r.SeasonId == 0) return;
        var price = r.Model.Tables.MapleSurvival.Periods[r.SeasonId].PassPrice;
        Record(r, gold: false, level: 1, exp: 0, silver: 0, goldClaimed: 0);
        r.Click(r.Find("m_activePaidPassButton", r.Find("m_paidPassInfo", r.Reward)));
        // the box is shown through the queue (not the manager's ShowBox); confirm as its OK would
        r.C.ConfirmBuy();
        var bytes = r.SentBytes;
        Assert.That(bytes, Has.Length.EqualTo(1));
        var expect = new List<byte> { 0x22, 1 };
        expect.AddRange(BitConverter.GetBytes((long)price));
        Assert.That(bytes[0], Is.EqualTo(expect.ToArray()));
        // with the pass nothing buys
        r.Sent.Clear();
        Record(r, gold: true, level: 1, exp: 0, silver: 0, goldClaimed: 0);
        r.C.OnBuyPaidPass(); r.C.ConfirmBuy();
        Assert.That(r.Sent, Is.Empty);
    }

    static MapleSurvivalTable TwoPeriods() => new(null, null, System.Xml.Linq.XDocument.Parse(
        "<ms2><period id='1' survivalLevelID='1' survivalRewardID='1' startTime='2018-08-22-15-00' endTime='2018-10-01-15-00' passPrice='800'/>" +
        "<period id='2' survivalLevelID='1' survivalRewardID='1' startTime='2030-01-01-00-00' endTime='2030-02-01-00-00' passPrice='950'/></ms2>"), null);

    /// <summary>The global pass window sells the pass of the period running now, asks the wallet before the send, and takes the season's
    /// name from the season table.</summary>
    [Test]
    [GameData]
    public void TheGlobalPassIsBoughtAtTheRunningPeriodsPriceWhenTheMeretsReach()
    {
        long merets = 949;
        var now = new DateTime(2030, 1, 5);
        var r = Open(queueSeason: false, prepare: r =>
        {
            r.M.Gms2 = () => true;
            r.C.Table = TwoPeriods;
            r.C.Now = () => now;
            r.C.HasMerets = p => merets >= p;
            r.C.CurrentSeason = () => new SeasonDataTable.Season { Id = 1, DisplayName = "First Season" };
        });
        r.M.Apply(new SurvivalPacket(SurvivalPacket.SeasonMode) { Season = new SurvivalSeason(1, 1, 0, "Server name", 0, new int[6]) });
        Assert.That(r.Text(r.Find("m_seasonNameText", r.Main)), Is.EqualTo("First Season"));
        r.C.ConfirmBuy();
        Assert.That(r.Sent, Is.Empty);
        Assert.That(r.Notices, Is.EqualTo(new[] { r.Model.Tables.Common("s_err_lack_merat") }));
        merets = 950;
        r.C.ConfirmBuy();
        Assert.That(r.Sent, Is.EqualTo(new[] { new MapleSurvivalBuyPass(true, 950) { PassBox = true } }));
        Assert.That(r.Notices, Has.Count.EqualTo(1));
    }

    sealed class Bag : IInvenSlotOwner
    {
        public readonly Dictionary<long, Ms2.Ui.Items.Item> Items = new();
        public readonly List<string> Refreshed = new();
        public long? InvenSlotUid(string name) => long.TryParse(name, out long uid) ? uid : null;
        public Ms2.Ui.Items.Item FindItem(long uid) => Items.GetValueOrDefault(uid);
        public bool CanEquipItem(Ms2.Ui.Items.Item item, int slot, int layer) => false;
        public void RequestEquipItem(Ms2.Ui.Items.Item item, int slot, int layer) { }
        public bool IsDragSlot(string name) => true;
        public void RefreshSlot(string name) => Refreshed.Add(name);
        public void SlotDropUnresolved(string name) { }
    }

    sealed class Folder : ICharacterFolder
    {
        public readonly Dictionary<string, string> Files = new();
        public string Read(string file) => Files.GetValueOrDefault(file);
        public void Write(string file, string text) => Files[file] = text;
    }

    /// <summary>The item slot of the global window: only a firework of the bag goes in, right click empties it, it is kept in the
    /// window's settings file, and an item that left the bag leaves the slot. The Korean window has no such slot.</summary>
    [Test]
    [GameData]
    public void TheItemSlotTakesAFireworkOfTheBagAndKeepsIt()
    {
        const string Slot = MapleSurvivalPassDialogController.ItemSlotName, File = MapleSurvivalPassDialogController.Name + ".xml";
        var (packs, _) = Data();
        var table = GameTables.Shared(packs, "en").Items;
        var known = ItemFunctionSweepTests.ItemIds(packs).Select(table.Get).Where(d => d != null);
        var firework = known.FirstOrDefault(Ms2.Ui.Items.SurvivalItemRule.IsFirework);
        if (firework == null) Assert.Ignore("the data set has no firework item");
        var other = known.First(d => !Ms2.Ui.Items.SurvivalItemRule.IsFirework(d));
        var bag = new Bag();
        bag.Items[70] = Ms2.Ui.Items.Item.Create(firework, 1);
        bag.Items[71] = Ms2.Ui.Items.Item.Create(other, 1);
        bag.Items[70].Uid = 70;
        bag.Items[71].Uid = 71;
        var folder = new Folder();
        Rig Window(bool global) => Open(prepare: r =>
        {
            r.M.Gms2 = () => global;
            r.C.BagItem = bag.FindItem;
            r.Model.HasLocalPlayer = true;
            r.Folder = folder;
        });

        var r = Window(true);
        var clip = r.Find("m_slot", r.Find("m_killUseItem", r.Find("m_itemInfo")));
        Assert.That(Rt.ToString(r.Host.Get(clip, "binding")), Is.EqualTo(Slot));
        Assert.That(r.C.GetBinding(Slot), Is.Null);
        r.C.SlotDroppedOn(Slot, "71", bag);
        Assert.That(r.M.PassItemUid, Is.Zero);
        Assert.That(r.Notices, Is.EqualTo(new[] { r.Model.Tables.Common("s_item_err_not_match_slot_item") }));
        r.C.SlotDroppedOn(Slot, "70", bag);
        Assert.That(r.M.PassItemUid, Is.EqualTo(70));
        Assert.That(bag.Refreshed, Is.EqualTo(new[] { "71", "70" }));
        Assert.That(r.C.GetBinding(Slot), Is.Not.Null);
        Assert.That(r.C.GetSlotTooltip(Slot)["tooltipAlign"], Is.EqualTo(2));
        r.C.OnCallback("notifySlotUse", new object[] { Slot, 0 });
        Assert.That(r.M.PassItemUid, Is.EqualTo(70), "left click");
        r.C.SaveTransform();
        Assert.That(folder.Files[File], Does.Contain("firework=\"70\""));

        r = Window(true);
        Assert.That(r.M.PassItemUid, Is.EqualTo(70), "read back");
        r.C.OnCallback("notifySlotUse", new object[] { Slot, 1 });
        Assert.That(r.M.PassItemUid, Is.Zero, "right click");

        r.C.SlotDroppedOn(Slot, "70", bag);
        bag.Items.Remove(70);
        r.C.RefreshPassItem();
        Assert.That(r.C.GetBinding(Slot), Is.Null);
        Assert.That(r.M.PassItemUid, Is.Zero, "gone from the bag");

        r = Window(false);
        Assert.That(r.C.IsDragSlot(Slot), Is.False);
        Assert.That(r.M.PassItemUid, Is.Zero, "the Korean window reads no item");
    }

    /// <summary>A larger UI text size draws the label wider than its textWidth: the info icon goes behind the drawn text.</summary>
    [Test]
    [GameData]
    public void TheInfoIconsStandClearOfTheirLabelsAtALargeTextSize()
    {
        var was = Accessibility.DrawnText.Percent;
        try
        {
            Accessibility.DrawnText.Percent = () => 150;
            var r = Open();
            var info = r.Find("m_skinInfo");
            if (r.Find("m_skinInfoTitle", info) is not { } title || r.Find("m_skinInfoButton", info) is not { } icon) { Assert.Ignore("no skin info in this movie"); return; }
            double textWidth = Rt.ToNumber(r.Host.Get(title, "textWidth")), drawn = Accessibility.DrawnText.Width(r.Host, title);
            Assert.That(drawn, Is.GreaterThan(textWidth));
            Assert.That(Rt.ToNumber(r.Host.Get(icon, "x")), Is.EqualTo((double)(int)((int)Rt.ToNumber(r.Host.Get(title, "x")) + drawn + 5)));
            Accessibility.DrawnText.Percent = () => 100;
            Assert.That(Accessibility.DrawnText.Width(r.Host, title), Is.EqualTo(textWidth), "100 %: the script's own width");
        }
        finally { Accessibility.DrawnText.Percent = was; }
    }

    /// <summary>A picture in a one-line text keeps its size when the letters grow, and a line it makes taller than the box is drawn
    /// smaller: the "all received" text of the paid track has one.</summary>
    [Test]
    [GameData]
    public void ATextWithAPictureIsMeasuredAsItIsDrawn()
    {
        var (was, width, height, ascent) = (Accessibility.DrawnText.Percent, TextMeasure.Width, TextMeasure.HeightRatio, TextMeasure.AscentRatio);
        try
        {
            var r = Open();
            if (r.Find("m_paidRewardComplete", r.Reward) is not { } done || r.Find("m_rewardCompleteText", done) is not AsTextField text) { Assert.Ignore("no paid track in this movie"); return; }
            Accessibility.DrawnText.Percent = () => 150;
            TextMeasure.Width = (_, size, line) => line.Length * size * 0.5;
            (TextMeasure.HeightRatio, TextMeasure.AscentRatio) = (_ => 1.0, _ => 0.8);
            int picture = 20;
            text.Class.Runtime.Player.ExportedImageSize = (_, name) => name == "gift" ? (picture, picture) : null;
            double letters = 20 * text.FontSize * 0.5, scale = (text.Box.H - 6) / text.FontSize, room = text.Box.H - 4;
            Assert.That((text.FontSize, text.multiline, scale), Is.EqualTo((16.0, false, 1.375)).Within(0.001), "the movie's field");

            text.htmlText = new string('a', 20);
            Assert.That(Accessibility.DrawnText.Width(r.Host, text), Is.EqualTo(letters * scale).Within(0.01), "letters alone");

            // the picture stands on the baseline: the line is its height and the letters' descent
            text.htmlText = "<img src='gift'/>" + new string('a', 20);
            double line = picture + 0.2 * text.FontSize * scale;
            Assert.That(line, Is.GreaterThan(room));
            Assert.That(Accessibility.DrawnText.Width(r.Host, text), Is.EqualTo((letters * scale + picture + 2) * room / line).Within(0.01), "the line is shrunk into the box");

            picture = 40;
            text.htmlText = "<img src='gift'/>" + new string('b', 20);
            Assert.That(Accessibility.DrawnText.Width(r.Host, text), Is.EqualTo((letters * scale + picture + 2) / scale).Within(0.01), "the letters never under their 100 % size");
        }
        finally { (Accessibility.DrawnText.Percent, TextMeasure.Width, TextMeasure.HeightRatio, TextMeasure.AscentRatio) = (was, width, height, ascent); }
    }

    [Test]
    [GameData]
    public void BuyingThePassWhileTheBundleRunsOpensTheBundleWindow()
    {
        var r = Open();
        if (r.SeasonId == 0) return;
        var bundle = new MapleSurvivalPassBundle();
        int opened = 0;
        r.C.PassBundleActive = () => bundle.On;
        r.C.OpenBuyBundle = () => opened++;
        Record(r, gold: false, level: 1, exp: 0, silver: 0, goldClaimed: 0);
        var buy = r.Find("m_activePaidPassButton", r.Find("m_paidPassInfo", r.Reward));
        bundle.Apply(new GameEventMessage(0, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false)
            { EventContexts = new object[] { new MapleSurvivalPassBundleEvent(5, 990, 1490, 20000001) } });
        r.Click(buy);
        Assert.That(opened, Is.EqualTo(1), "the bundle window instead of the box");
        Assert.That(r.Sent, Is.Empty);
        // the event ends: the box again
        bundle.Apply(new GameEventMessage(2, Array.Empty<ShutdownInteractObjectEvent>(), new[] { 5 }, false));
        r.Click(buy);
        Assert.That(opened, Is.EqualTo(1));
    }

    [Test]
    public void PassPacketsAreWrittenByteForByte()
    {
        Assert.That(Bytes(new MapleSurvivalBuyPass(true, 0x0102030405L)), Is.EqualTo(new byte[] { 0x22, 1, 5, 4, 3, 2, 1, 0, 0, 0 }));
        Assert.That(Bytes(new MapleSurvivalClaimRewards(2, 7)), Is.EqualTo(new byte[] { 0x23, 2, 0, 0, 0, 7, 0, 0, 0 }));
        Assert.That(Bytes(new MapleSurvivalRequest(MapleSurvivalRequest.SquadMatch)), Is.EqualTo(new byte[] { 0x04 }));
    }

    [Test]
    [GameData]
    public void ThePassTablesLoadWithThePassModeOnly()
    {
        var (packs, _) = Data();
        var t = GameTables.Shared(packs, "en").MapleSurvival;
        bool pass = LobbyFeatures.IsEnabled(packs, "SurvivalContents03");
        int seasonWithRewards = PassSeason(t);
        TestContext.Out.WriteLine($"{DataSets.Name}: pass {pass}, {t.Periods.Count} periods, season {seasonWithRewards}, skins {t.Skins.Count}");
        if (!pass) { Assert.That(MapleSurvivalTableHasNoPass(t), Is.True); return; }
        Assert.That(seasonWithRewards, Is.Not.Zero);
        var free = t.PassRewards(false, seasonWithRewards);
        Assert.That(free.Values.All(f => f.Entries.Count == 2), Is.True);
        Assert.That(free.Values.Any(f => !string.IsNullOrEmpty(f.Entries[0].Type)), Is.True);
        Assert.That(t.PassRewards(false, -1), Is.Empty);
    }

    [Test]
    [GameData]
    public void OnTheGlobalClientOnlyTheChiefQueuesAPartyAndARefusalIsABox()
    {
        var r = Open(party: new MapleSurvivalManager.SquadParty(true, false, 2, false));
        r.M.Gms2 = () => true;
        r.C.RefreshMode();
        r.C.RefreshState();
        var register = r.Find("m_registerButton", r.Main);
        Assert.That(r.C.Squad, Is.True, "a party plays as a squad");
        Assert.That(Rt.ToBoolean(r.Host.Get(register, "enabled")), Is.False, "a member");
        r.Party = new MapleSurvivalManager.SquadParty(true, true, 2, false);
        r.C.RefreshState();
        Assert.That(Rt.ToBoolean(r.Host.Get(register, "enabled")), Is.True, "the chief");

        var solo = Open(party: default(MapleSurvivalManager.SquadParty));
        solo.M.Gms2 = () => true;
        solo.M.OnSurvivalField = () => true;
        solo.C.OnRegister();
        Assert.That((solo.Sent.Count, solo.Notices.Count, solo.Boxes.Count), Is.EqualTo((0, 0, 1)));
        Assert.That(solo.Boxes[0].Msg, Is.EqualTo(solo.Model.Tables.Common("s_maple_survival_ui_cant_now") ?? ""));
    }

    [Test]
    [GameData]
    public void TheRewardInfoTooltipNamesTheClaimedEffects()
    {
        var r = Open();
        Assert.That(r.C.GetTooltip(new object[] { "m_passRewardInfo" }), Is.Null, "nothing claimed");
        Assert.That(r.C.GetTooltip(new object[] { "other" }), Is.Null);
        Record(r, gold: true, level: 100, exp: 0, silver: 100, goldClaimed: 100);
        var names = r.Model.Tables.MapleSurvival.PassEffects(r.M.SeasonId, 100, 100)
            .Select(e => r.Model.Tables.AdditionalDescription((uint)e.Id, (ushort)e.Level, "name") ?? "").Where(n => n.Length != 0).ToList();
        if (names.Count == 0) Assert.Ignore("the data's pass gives no named effect");
        var tip = r.C.GetTooltip(new object[] { "m_passRewardInfo" });
        Assert.That(tip, Is.Not.Null);
        foreach (var n in names) Assert.That((string)tip["text"], Does.Contain(n));
    }
}
