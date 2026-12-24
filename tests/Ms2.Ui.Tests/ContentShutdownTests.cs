using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// CNetworkService::OnGvg kind 7 (networkservice.cpp:817) and CContentShutdown (commonfiles/contentshutdown.cpp:26-52):
/// FindContentShutdown decodes the last kind 7 entry, ContentShutdownState tracks valid content ids in (0, 117), clears
/// previous flags on re-apply, and gates dialogs such as UILapenshardSystemDialog (0x5b; the global id 0x5d is the same content).
/// </summary>
public class ContentShutdownTests
{
    static ByteReader R(System.Action<ByteWriter> f) { var w = new ByteWriter(); f(w); return new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()); }

    [Test]
    public void FindContentShutdownDecodesLastKindSevenEntryAcrossMixedGroups()
    {
        var r = R(w =>
        {
            w.WriteInt(4);
            w.WriteInt(GvgOptions.KindLaunchFlag); w.WriteBool(true);
            w.WriteInt(GvgOptions.KindContentShutdown); w.WriteShort(1); w.WriteShort(7);
            w.WriteInt(GvgOptions.KindDungeonRates); w.WriteFloat(1.5f); w.WriteFloat(2.0f);
            w.WriteInt(GvgOptions.KindContentShutdown); w.WriteShort(2); w.WriteShort(0x32); w.WriteShort(0x5b);
        });
        var found = GvgOptions.FindContentShutdown(r);
        Assert.That(found, Is.Not.Null);
        Assert.That(found.DisabledContents, Is.EqualTo(new ushort[] { 0x32, 0x5b }));
    }

    [Test]
    public void ContentShutdownStateAppliesReplacesAndBoundsChecks()
    {
        var s = new ContentShutdownState();
        Assert.That(s.IsShutdown(0x5b), Is.False);
        Assert.That(s.IsShutdown(0), Is.False);
        Assert.That(s.IsShutdown(ContentShutdownState.End), Is.False);
        Assert.That(s.IsShutdown(-1), Is.False);

        // Out-of-range ids (0, 117, 500) are ignored as CContentShutdown::Set requires (0, 117)
        s.Apply(new ushort[] { 0, 7, 0x32, 0x5b, 117, 500 });
        Assert.That(s.IsShutdown(7), Is.True);
        Assert.That(s.IsShutdown(0x32), Is.True);
        Assert.That(s.IsShutdown(0x5b), Is.True);
        Assert.That(s.IsShutdown(0), Is.False);
        Assert.That(s.IsShutdown(117), Is.False);
        Assert.That(s.IsShutdown(10), Is.False);

        // Second Decode clears previous flags first (contentshutdown.cpp:27)
        s.Apply(new ushort[] { 0x5d });
        Assert.That(s.IsShutdown(7), Is.False);
        Assert.That(s.IsShutdown(0x5b), Is.False);
        Assert.That(s.IsShutdown(0x5d), Is.True);

        // Integration with LapenshardOpenGate: the global server's 0x5d is our 0x5b
        s.Apply(new ushort[] { 0x5d }, gms2: true);
        var gms = LapenshardOpenGate.Check(new[] { 0 }, _ => true, 1, false, s.IsShutdown);
        Assert.That(gms.Open, Is.False);
        Assert.That(gms.NoticeId, Is.EqualTo(LapenshardOpenGate.ShutdownNotice));

        s.Apply(new ushort[] { LapenshardOpenGate.ShutdownContent });
        var kms = LapenshardOpenGate.Check(new[] { 1, 2 }, _ => true, 1, false, s.IsShutdown);
        Assert.That(kms.Open, Is.False);
        Assert.That(kms.NoticeId, Is.EqualTo(LapenshardOpenGate.ShutdownNotice));

        s.Clear();
        Assert.That(s.IsShutdown(LapenshardOpenGate.ShutdownContent), Is.False);
    }

    /// <summary>The global list has three contents more (0x34, 0x3b, 0x60), which move the ids after them; the pairs are the ids both
    /// clients ask for the same thing.</summary>
    [TestCase(0x32, 0x32)]
    [TestCase(0x33, 0x33)]
    [TestCase(0x34, 0)]
    [TestCase(0x35, 0x34)]
    [TestCase(0x3b, 0)]
    [TestCase(0x3c, 0x3a)]
    [TestCase(0x5d, 0x5b)]
    [TestCase(0x60, 0)]
    [TestCase(0x66, 99)]
    [TestCase(0x68, 0x65)]
    [TestCase(0x69, 0x66)]
    [TestCase(0x6a, 0x67)]
    [TestCase(0x71, 0x6e)]
    [TestCase(0x72, 0x6f)]
    [TestCase(0x74, 0x71)]
    [TestCase(0x76, 0)]
    public void AGlobalContentIdIsReadAsOurs(int global, int ours)
    {
        var s = new ContentShutdownState();
        s.Apply(new[] { (ushort)global }, gms2: true);
        Assert.That(Enumerable.Range(1, ContentShutdownState.End - 1).Where(s.IsShutdown), Is.EqualTo(ours == 0 ? new int[0] : new[] { ours }));
        s.Apply(new[] { (ushort)global });
        Assert.That(s.IsShutdown(global), Is.EqualTo(global < ContentShutdownState.End), "the Korean ids stay as they are");
    }

    /// <summary>The global 0x3b closes the homemade cubes of somebody else's home (0x1404fe1f0); the Korean 0x3b is the massive event
    /// portal and closes no cube.</summary>
    [Test]
    public void OnlyTheGlobalListClosesTheHomemadeCubes()
    {
        var s = new ContentShutdownState();
        s.Apply(new ushort[] { 0x3b }, gms2: true);
        Assert.That(s.HomemadeCubeShutdown, Is.True);
        Assert.That(s.IsShutdown(InventoryController.OpenMassiveShutdownContent), Is.False);
        s.Apply(new ushort[] { 0x3b });
        Assert.That(s.HomemadeCubeShutdown, Is.False);
        Assert.That(s.IsShutdown(InventoryController.OpenMassiveShutdownContent), Is.True);
        s.Apply(new ushort[] { 0x3b }, gms2: true);
        s.Clear();
        Assert.That(s.HomemadeCubeShutdown, Is.False);
    }

    /// <summary>Both rules of the lapenshard window name the text of the shut down notice; the global string id 0x30a is another text in
    /// our numbering.</summary>
    [Test]
    public void TheLapenshardNoticeIsTheShutDownText()
    {
        foreach (var quests in new[] { new[] { 0 }, new[] { 1, 2 } })
        {
            var v = LapenshardOpenGate.Check(quests, _ => true, 1, false, _ => true);
            Assert.That(Ms2.Formats.Text.CommonStringIds.Key(v.NoticeId), Is.EqualTo("s_content_shutdown_notice"));
        }
    }

    [Test]
    public void ContentShutdownStateDrivesShopTalkUiGateMergeAndSkillUseCheckLive()
    {
        var s = new ContentShutdownState();

        // ShopController.ShopShutdown reads live via ShopShutdownCheck (uishopdialog.cpp:2080)
        var shop = new Ms2.Ui.Shop.ShopController { ShopShutdownCheck = () => s.IsShutdown(10) };
        Assert.That(shop.ShopShutdown, Is.False);
        s.Apply(new ushort[] { 10 });
        Assert.That(shop.ShopShutdown, Is.True);
        s.Clear();
        Assert.That(shop.ShopShutdown, Is.False);

        // TalkUiGate: Store (0xc, uistatuseventlistener.cpp:563) and BlackMarket (7, uiblackmarketdialog.cpp:154)
        var notices = new System.Collections.Generic.List<string>();
        var gate = new TalkUiGate
        {
            DialogLimited = _ => false,
            ContentShutdown = s.IsShutdown,
            Notice = notices.Add,
        };
        s.Apply(new ushort[] { TalkUiGate.StoreContent, TalkUiGate.BlackMarketContent });
        Assert.That(gate.Start(0x4e47), Is.False);
        Assert.That(gate.Start(0x4e97), Is.False);
        Assert.That(notices, Is.EqualTo(new[]
        {
            Ms2.Formats.Text.CommonStringIds.Key(TalkUiGate.ShutdownNotice),
            Ms2.Formats.Text.CommonStringIds.Key(TalkUiGate.ShutdownNotice),
        }));
        s.Clear();
        Assert.That(gate.Start(0x4e47), Is.True);
        Assert.That(gate.Start(0x4e97), Is.True);

        // InventoryController.MergeShutdown (0x39, uiinventorydialog.cpp:922)
        var inv = new InventoryController { MergeShutdown = () => s.IsShutdown(0x39) };
        Assert.That(inv.MergeShutdown(), Is.False);
        s.Apply(new ushort[] { 0x39 });
        Assert.That(inv.MergeShutdown(), Is.True);
        s.Clear();
        Assert.That(inv.MergeShutdown(), Is.False);

        // SkillUseCheck ContentShutdown36 (0x36, mypc.cpp:2494) on mainType 17
        var skillXml = System.Xml.Linq.XElement.Parse("<skill id=\"1001\"><basic mainType=\"17\"/><level value=\"1\"/></skill>");
        var skillData = Ms2.Ui.Skills.SkillData.Load(skillXml, (e, n, _) => System.Linq.Enumerable.ToList(e.Elements(n)));
        var rec = new Ms2.Ui.Skills.CastRecord { Skill = skillData, Level = skillData.GetLevelData(1) };
        s.Apply(new ushort[] { 0x36 });
        Assert.That(Ms2.Ui.Skills.SkillUseCheck.Check(rec, new Ms2.Ui.Skills.UseCheckWorld { ContentShutdown36 = s.IsShutdown(0x36) }, out _),
            Is.EqualTo(Ms2.Ui.Skills.SkillUseCheck.Result.ShutdownRefused));
        s.Clear();
        Assert.That(Ms2.Ui.Skills.SkillUseCheck.Check(rec, new Ms2.Ui.Skills.UseCheckWorld { ContentShutdown36 = s.IsShutdown(0x36) }, out _),
            Is.EqualTo(Ms2.Ui.Skills.SkillUseCheck.Result.Ok));
    }

    [TestCase(ContentShutdownState.Blueprint)]
    [TestCase(ContentShutdownState.BlueprintShop)]
    public void BlueprintContentChecksShutdownBeforeTheFeature(int content)
    {
        var s = new ContentShutdownState();
        int notices = 0, asked = 0;
        bool Feature() { asked++; return true; }
        Assert.That(s.ContentAvailable(content, true, () => notices++, Feature), Is.True);
        Assert.That((notices, asked), Is.EqualTo((0, 1)));
        s.Apply(new[] { (ushort)content });
        Assert.That(s.ContentAvailable(content, false, () => notices++, Feature), Is.False);
        Assert.That((notices, asked), Is.EqualTo((0, 1)), "no message: silent, the feature is not read");
        Assert.That(s.ContentAvailable(content, true, () => notices++, Feature), Is.False);
        Assert.That(notices, Is.EqualTo(1), "the notice of common 0x2f7");
        Assert.That(ContentShutdownState.ShutdownNotice, Is.EqualTo(0x2f7));
    }

    /// <summary>The instrument, the time run board and the ride on another player's mount: 5, 0x3c and 0x57, by the global client 5, 0x3e
    /// and 0x59.</summary>
    [TestCase(false, 5, 0x3c, 0x57)]
    [TestCase(true, 5, 0x3e, 0x59)]
    public void TheAskedContentsHaveTheirNumberInEachClient(bool gms2, int instrument, int timeRun, int rideBoard)
    {
        foreach (var (sent, asked) in new[] { (instrument, ContentShutdownState.Instrument), (timeRun, ContentShutdownState.TimeRun), (rideBoard, ContentShutdownState.RideBoard) })
        {
            var s = new ContentShutdownState();
            s.Apply(new[] { (ushort)sent }, gms2);
            Assert.That(new[] { ContentShutdownState.Instrument, ContentShutdownState.TimeRun, ContentShutdownState.RideBoard }.Where(s.IsShutdown), Is.EqualTo(new[] { asked }));
        }
    }
}
