using System.Xml.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The system mail notify popup (uisystemmailnotifydialog, UISystemMailNotifyDialog 0x4edc), its UserConditionEvent packet and
/// Table/userConditionEvent.xml (CUserConditionEventData). The data tests need MS2_DATA / MS2_GMS2_DATA.
/// </summary>
[DataFixture]
public class SystemMailNotifyTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static GameTables Tables()
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
        }
        return tables;
    }

    static UiHost Load(UiController c, UiModel m)
    {
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, m);
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();
        return h;
    }

    const string Xml = """
        <ms2>
          <event id="1" gameEventID="900">
            <condition type="level" value="10" />
            <notify useNotify="1" preview="2" descKey="s_desc" descArg="attachment">
              <attachment job="0" itemID="20000001" itemRank="3" itemCount="5" />
              <attachment job="10" itemID="20000002" itemCount="1" />
              <attachment job="20" itemID="20000003" />
            </notify>
            <mail useMail="1" context="7" meso="1000" merat="20">
              <attachment itemID="20000004" itemCount="2" />
            </mail>
          </event>
          <event id="2" gameEventID="0" />
          <event id="3"><condition type="no_such_condition" /></event>
          <event id="2" gameEventID="901" />
        </ms2>
        """;

    static int FirstItem(GameTables tb) => new[] { 20300327, 11400001, 15000001 }.First(id => tb.Items.Get(id) != null);

    // ---- CUserConditionEventData --------------------------------------------------------------------------------------

    [Test]
    public void TheTableReadsRowsNotifyMailAndAttachments()
    {
        var t = UserConditionEventTable.Read(XDocument.Parse(Xml));
        Assert.That(t.Rows.Keys, Is.EquivalentTo(new[] { 1, 2 }), "an unknown condition type skips the row");
        var r = t.Get(1);
        Assert.That(r.GameEventId, Is.EqualTo(900));
        Assert.That((r.Notify.UseNotify, r.Notify.Preview, r.Notify.DescKey, r.Notify.DescArg), Is.EqualTo((1, 2, "s_desc", "attachment")));
        Assert.That(r.Notify.Attachments.Select(a => (a.Job, a.ItemId, a.Rank, a.Count)),
            Is.EqualTo(new[] { (0, 20000001u, 3, 5u), (10, 20000002u, 1, 1u), (20, 20000003u, 1, 0u) }), "rank 1 and count 0 until read");
        Assert.That((r.Mail.UseMail, r.Mail.Context, r.Mail.Meso, r.Mail.Merat), Is.EqualTo((1, 7, 1000L, 20L)));
        Assert.That(r.Mail.Attachments.Single().ItemId, Is.EqualTo(20000004u));
        Assert.That(t.Get(2).GameEventId, Is.EqualTo(901), "SetAt: a later row with the same id wins");
        Assert.That(t.Get(0), Is.Null);
        Assert.That(t.Get(3), Is.Null);
        // ShowMail: job 0 or the player's job group
        Assert.That(r.RewardsForJob(10).Select(a => a.ItemId), Is.EqualTo(new[] { 20000001u, 20000002u }));
        Assert.That(UserConditionEventTable.Read(XDocument.Parse("<root />")).Rows, Is.Empty);
        Assert.That(UserConditionEventTable.Read(null).Rows, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheDataSetsTableHoldsEveryEventOfTheFile()
    {
        var t = Tables().UserConditionEvents;
        var path = TablePath.Resolve(packs, "userConditionEvent.xml");
        if (path == null)
        {
            Assert.That(t.Rows, Is.Empty, DataSets.Name + ": no file, no rows");
            return;
        }
        var doc = Ms2.Formats.World.GameStrings.Parse(packs.Read("Xml", path));
        var ids = doc.Root!.Elements("event").Select(e => (int?)e.Attribute("id") ?? 0).Distinct().ToList();
        Assert.That(t.Rows.Keys, Is.EquivalentTo(ids), DataSets.Name + " " + path);
        foreach (var r in t.Rows.Values)
            foreach (var a in r.Notify.Attachments.Concat(r.Mail.Attachments))
                Assert.That(a.ItemId, Is.Not.EqualTo(0u), $"{DataSets.Name} event {r.Id}: an attachment without an item");
    }

    // ---- CGameRule user condition texts -------------------------------------------------------------------------------

    static GameEventMessage Events(byte kind, params UserConditionGameEvent[] e) =>
        new(kind, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false) { UserConditionEvents = e };

    [Test]
    public void TheTextsFollowAddRemoveAndUpdate()
    {
        var t = new UserConditionTexts();
        t.Apply(Events(0, new UserConditionGameEvent(1, 900, "a"), new UserConditionGameEvent(2, 0, "zero")));
        Assert.That(t.Get(900), Is.EqualTo("a"));
        Assert.That(t.Get(0), Is.Empty, "value 0 sets nothing");
        t.Apply(Events(1, new UserConditionGameEvent(1, 900, "again")));
        Assert.That(t.Get(900), Is.EqualTo("a"), "Add skips an id held");
        t.Apply(Events(3, new UserConditionGameEvent(1, 901, "b")));
        Assert.That(t.Get(900), Is.Empty, "Update stops the held event first");
        Assert.That(t.Get(901), Is.EqualTo("b"));
        t.Apply(new GameEventMessage(2, Array.Empty<ShutdownInteractObjectEvent>(), new[] { 1 }, false));
        Assert.That(t.Get(901), Is.Empty);
        t.Apply(Events(0, new UserConditionGameEvent(5, 7, "c")));
        t.Clear();
        Assert.That(t.Get(7), Is.Empty);
    }

    // ---- the packet flow ----------------------------------------------------------------------------------------------

    [Test]
    public void TypeZeroKeepsTheLoginMailAndTheOwnPcOpensIt()
    {
        int opens = 0, sub = SystemMailNotifyDialogController.GameSubScene;
        var c = new SystemMailNotifyDialogController
        {
            Table = UserConditionEventTable.Read(XDocument.Parse(Xml)), Open = () => opens++, SubScene = () => sub,
        };
        c.OnOwnPcCreated();
        Assert.That(opens, Is.EqualTo(0), "no pending mail");
        c.OnPacket(new UserConditionEventPacket(0, 1));
        Assert.That((c.Shown, c.Pending, c.HasPendingMail), Is.EqualTo((1, 1, true)));
        sub = 0;
        c.OnOwnPcCreated();
        Assert.That(opens, Is.EqualTo(0), "only in the game sub scene");
        sub = SystemMailNotifyDialogController.GameSubScene;
        c.OnOwnPcCreated();
        Assert.That(opens, Is.EqualTo(1));
    }

    [Test]
    public void TypeOneTakesAMailWithARowAndItsPreviewAsPending()
    {
        var c = new SystemMailNotifyDialogController { Table = UserConditionEventTable.Read(XDocument.Parse(Xml)) };
        c.OnPacket(new UserConditionEventPacket(1, 77));
        Assert.That((c.Shown, c.Pending), Is.EqualTo((0, 0)), "no row: nothing taken");
        Assert.That(c.Noticed, Is.True, "the noticed flag is id != 0 either way");
        c.OnPacket(new UserConditionEventPacket(1, 1));
        Assert.That((c.Shown, c.Pending), Is.EqualTo((1, 2)), "the notify preview becomes the pending mail");
        c.OnPacket(new UserConditionEventPacket(1, 0));
        Assert.That(c.Noticed, Is.False);
        c.OnPacket(new UserConditionEventPacket(2, 5));
        Assert.That((c.Shown, c.Pending), Is.EqualTo((1, 2)), "other types change nothing");
    }

    [Test]
    [GameData]
    public void TheOpenedPopupShowsTheMailsFirstRewardAndClosesBackToThePending()
    {
        var tb = Tables();
        var row = tb.UserConditionEvents.Rows.Values.FirstOrDefault(r => r.RewardsForJob(0).Any(a => Ms2.Ui.Items.Item.Create(tb.Items, (int)a.ItemId, 1) != null));
        var table = row != null ? tb.UserConditionEvents : UserConditionEventTable.Read(XDocument.Parse(
            $"<ms2><event id=\"1\" gameEventID=\"900\"><notify preview=\"0\" descArg=\"x\"><attachment itemID=\"{FirstItem(tb)}\" /></notify></event></ms2>"));
        row ??= table.Get(1);
        ulong now = 1000;
        var sounds = new List<string>();
        var m = new UiModel(tb);
        var c = new SystemMailNotifyDialogController
        {
            Table = table, JobGroup = () => 0, NowMs = () => now, PlaySound = sounds.Add,
            UserConditionText = v => v == row.GameEventId ? "https://example.invalid/" + v : "",
        };
        c.OnPacket(new UserConditionEventPacket(0, row.Id));
        var h = Load(c, m);
        Assert.That(c.First, Is.False, "the first load shows the mail");
        Assert.That(sounds, Does.Contain(SystemMailNotifyDialogController.PopUpSound));
        Assert.That(c.Url, Is.EqualTo("https://example.invalid/" + row.GameEventId));
        uint item = row.RewardsForJob(0)[0].ItemId;
        Assert.That(c.SlotKey, Is.EqualTo("SystemMailNotifyDialog_" + item));
        Assert.That(m.ItemSlots.ContainsKey(c.SlotKey), Is.True);
        Assert.That(c.HideAt, Is.EqualTo(now + SystemMailNotifyDialogController.HideMs));
        // the hide timer closes the popup: the shown mail back to the pending one (0 after a type 0 with a preview 0 row: closed)
        c.Update();                                   // the first frame starts the 500 ms update tick
        now += SystemMailNotifyDialogController.HideMs - 400;
        c.Update();
        Assert.That(c.HideAt, Is.Not.EqualTo(0UL), "not yet at the hide time");
        now += 600;
        c.Update();
        Assert.That(c.HideAt, Is.EqualTo(0UL));
        Assert.That(sounds, Does.Contain(SystemMailNotifyDialogController.PopDownSound));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    // ---- the on-time event (GameEventOntimeCli, client/ms2/gameeventcli.cpp:189-240) -----------------------------------

    static GameEventMessage Started(params OntimeEvent[] e) =>
        new(0, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false) { EventContexts = e.Cast<object>().ToList() };

    static GameEventMessage Ended(params int[] ids) => new(2, Array.Empty<ShutdownInteractObjectEvent>(), ids, false);

    [Test]
    public void AnOnTimeEventOpensItsNoticeOnceThereIsAHudAndItsEndClosesIt()
    {
        ulong now = 5000;
        bool open = false, taken = false;
        int opens = 0;
        var c = new SystemMailNotifyDialogController { NowMs = () => now, DialogOpen = () => open };
        var n = new OntimeNotice(c, () => taken, () => 1_000);
        n.Apply(Started(new OntimeEvent(51, 1_060)));
        Assert.That((opens, c.IsOnTime), Is.EqualTo((0, false)), "no HUD yet: it waits");
        c.Open = () => { opens++; open = true; };
        n.Flush();
        Assert.That((opens, c.IsOnTime, c.HideAt), Is.EqualTo((1, true, now + 60_000UL)), "open until the event's end");
        n.Flush();
        Assert.That(opens, Is.EqualTo(1), "shown once");
        n.Clear();
        open = false; taken = true;
        n.Apply(Started(new OntimeEvent(52, 1_060)));
        Assert.That(opens, Is.EqualTo(1), "the user value 400 is there: already taken");
        n.Apply(Ended(52));
        n.Flush();
        Assert.That(opens, Is.EqualTo(1));
    }

    [Test, GameData]
    public void TheOnTimeNoticeCountsDownAndItsButtonAsksForTheReward()
    {
        var m = new UiModel(Tables());
        ulong now = 5000;
        bool open = false;
        var said = new List<string>();
        var c = new SystemMailNotifyDialogController { NowMs = () => now, DialogOpen = () => open, Open = () => open = true, ChatCommand = said.Add };
        var n = new OntimeNotice(c, () => false, () => 1_000);
        n.Apply(Started(new OntimeEvent(51, 1_060)));
        var h = Load(c, m);
        string Remain() => AsText(h, "m_onTimeEvent", "content", "m_remainTime");
        c.Update();
        now += 10_000;
        c.Update();
        string fifty = Remain();
        Assert.That(fifty, Is.EqualTo(Ms2.Quest.ClientFormat.Format(m.Tables.Common("s_systemmail_notify_remain_text") ?? "", 50)));
        now += 1_000;
        c.Update();
        Assert.That(Remain(), Is.Not.EqualTo(fifty));
        c.OnTimeClick();
        Assert.That(said, Is.EqualTo(new[] { "/AddOntimeEvent" }));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    static string AsText(UiHost h, string clip, string content, string name)
    {
        var at = h.FindNamed(content, h.Child(clip) as AsDisplayObject);
        return Rt.ToString(h.Get(h.Child(name, at), "text"));
    }
}
