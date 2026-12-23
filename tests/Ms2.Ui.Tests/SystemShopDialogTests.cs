using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The auto-fishing / auto-play pane (uisystemshopdialog, UI 0x4f07; needs MS2_DATA): the movie loads in mode 4 and 5,
/// the extend title follows the buff and the auto count, closing clears the bait (uisystemshopdialog.cpp:233, 399, 470).</summary>
[DataFixture]
public class SystemShopDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static (SystemShopController c, UiHost host, Player p) Open(int mode, Action<SystemShopController> setup = null)
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
        }
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var c = new SystemShopController { Mode = mode };
        setup?.Invoke(c);
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.TrimStart('$');
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        return (c, host, p);
    }

    [Test]
    [GameData]
    public void FishingModeLoadsAndFillsTheExtendTitleFromTheBuff()
    {
        var (c, _, _) = Open(4, x => { x.HasAutoFishingBuff = () => true; x.GetAutoFishingCount = () => 2; });
        Assert.That(c.Mode, Is.EqualTo(4));
        Assert.That(c.Model.Tables.Common("s_system_shop_title_extend_autofishing_cancel"), Is.Not.Empty);
    }

    [Test]
    [GameData]
    public void InstrumentModeLoads()
    {
        var (c, _, _) = Open(5, x => x.CanPlayEnsemble = () => true);
        Assert.That(c.Mode, Is.EqualTo(5));
    }

    [Test]
    [GameData]
    public void CloseClearsTheBait()
    {
        var (c, _, p) = Open(4, x => { x.GetBaitId = () => 0; });
        c.Close();
        for (int i = 0; i < 60; i++) p.Tick();
        Assert.That(c.BaitItem, Is.Null);
        Assert.That(c.IsClosed, Is.True);
    }

    /// <summary>The fishing pane's shop button is OnShop(0): ToggleShopTab(m_nMode) (uisystemshopdialog.cpp:257), which asks the server for
    /// system shop type 4; the instrument pane has no shop button (its action 0 is the extend box).</summary>
    [Test]
    [GameData]
    public void TheFishingPanesShopButtonAsksForSystemShopTypeFour()
    {
        var sent = new List<Ms2.Net.Wire.IOutPacket>();
        var shop = new ShopController();
        var (c, _, _) = Open(4, x => x.ToggleShop = tab => SystemShopFlow.ToggleShopTab(tab, shop, false, null, null, sent.Add));
        Assert.That(c.OnCallback("OnShop", new object[] { 0 }), Is.True);
        Assert.That(sent, Is.EqualTo(new Ms2.Net.Wire.IOutPacket[] { new Ms2.Net.Packets.SystemShopRequest(4, 1) }));
        var (c5, _, _) = Open(5, x => x.ToggleShop = tab => { Assert.Fail("the instrument pane has no shop button"); return 0; });
        c5.OnCallback("OnShop", new object[] { 0 });
    }

    /// <summary>The extend boxes carry the buff the package gives (uisystemshopdialog.cpp:285-291, :337-343), which the box draws as a
    /// row, and the smart push table names it.</summary>
    [TestCase(4, 1, "s_msg_autofishing_extend_showcurrentduration_buff_desc")]
    [TestCase(5, 0, "s_msg_auto_play_instrument_extend_showcurrentduration_buff_desc")]
    [GameData]
    public void TheExtendBoxShowsTheBuffOfThePackage(int mode, int action, string desc)
    {
        var boxes = new List<Ms2.Ui.Hud.MessageBoxData>();
        SystemShopController shop = null;
        var packages = new[] { new SystemShopController.AutoActionPackage(60, 100, 0) };
        (shop, _, _) = Open(mode, x =>
        {
            x.CanPlayEnsemble = () => true;
            x.AutoFishingPackages = x.AutoInstrumentPackages = () => packages;
            x.AutoFishingBuffId = () => shop.Model.Tables.SmartPush.ActionValueOf("AutoFishing");
            x.AutoInstrumentBuffId = () => shop.Model.Tables.SmartPush.ActionValueOf("AutoPlayInstrument");
            x.ShowBox = boxes.Add;
        });
        Assert.That(shop.OnCallback("OnShop", new object[] { action }), Is.True);
        var box = boxes.Single();
        Assert.That(box.BuffId, Is.EqualTo(shop.Model.Tables.SmartPush.ActionValueOf(mode == 4 ? "AutoFishing" : "AutoPlayInstrument")).And.Not.Zero);
        Assert.That(box.BuffLevel, Is.EqualTo(1));
        Assert.That(box.BuffDesc, Is.EqualTo(shop.Model.Tables.Common(desc)).And.Not.Empty);
    }
}
