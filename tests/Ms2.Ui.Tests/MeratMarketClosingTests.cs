using Ms2.Avm2;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The global client's feature MeratMarketClosing: on in the global data, off in the Korean. Runs on both data sets.</summary>
[DataFixture]
public class MeratMarketClosingTests
{
    static readonly PerDataSet<PackSet> packsBySet = new();
    static PackSet Packs => packsBySet.Value ??= TestData.Packs(DataSets.Dir());
    static bool Global => LobbyFeatures.LocaleOf(Packs) == "NA";
    static UiModel Model() => new(GameTables.Shared(Packs, "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(Packs, f) };

    /// <summary>UIMeratMarketDialog's load (the global client's uimeratmarketdialog.cpp:682): no "buy merets" button.</summary>
    [Test, GameData]
    public void TheMarketHidesItsBuyMeretsButtonInTheGlobalClientOnly()
    {
        var market = new MeratMarketDialogController();
        var (rt, player) = TestData.Movies(Packs).Open(market.Movie, r => r.Budget = 60_000_000);
        player.StageW = 1600; player.StageH = 1200;
        player.Translate = k => k.TrimStart('$');
        var host = new UiHost(player, market, Model());
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 20; i++) player.Tick();
        var button = host.Child("m_buyMerat");
        Assert.That((Rt.ToBoolean(host.Get(button, "visible")), Rt.ToBoolean(host.Get(button, "enabled"))), Is.EqualTo((!Global, !Global)));
    }

    /// <summary>CUIService::ShowLackMeratAsk (the global client's uiservice.cpp:1200): told, not asked. The attendance dialog's own box asks.</summary>
    [Test, GameData]
    public void TooFewMeretsIsAskedInKoreaAndOnlyToldInTheGlobalClient()
    {
        var model = Model();
        var shown = new List<MessageBoxData>();
        var notices = new SmartPushNotices(model.Tables.SmartPush, k => model.Tables.Common(k) ?? "", null)
        {
            ShowBox = shown.Add, MeratMarketClosing = () => model.MeratMarketClosing,
        };
        notices.ShowLackMeratAsk();
        notices.ShowChargeAsk();
        string ask = model.Tables.Common("s_err_lack_merat_ask"), told = Global ? model.Tables.Common("s_cannot_charge_merat") : ask;
        Assert.That(told, Is.Not.Null.And.Not.Empty);
        Assert.That(shown.Select(b => (b.Type, b.Msg)), Is.EqualTo(new[] { (Global ? 0 : 1, told), (1, ask) }));
        Assert.That(shown[0].Callback == null, Is.EqualTo(Global));
    }

    /// <summary>The HUD hands the switch to the box, and the attendance dialog takes the ask.</summary>
    [Test]
    public void TheHudWiresTheSwitch()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "game", "ui", "HudScene.cs"))) d = d.Parent;
        string Text(string file) => File.ReadAllText(Path.Combine(d!.FullName, "game", "ui", file));
        Assert.That(Text("HudScene.cs"), Does.Contain("MeratMarketClosing = () => hudModel?.MeratMarketClosing == true,"));
        Assert.That(Text("HudScene.LongTermAttend.cs"), Does.Contain("LackMeratAsk = () => SmartPushNotices.ShowChargeAsk(),"));
    }
}
