using Ms2.Net.Packets;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The texts and marks of the market's product rows.</summary>
public partial class MeratMarketDialogTests
{
    static string Common(GameTables t, string key, params object[] args) => Ms2.Quest.ClientFormat.Format(t.Common(key) ?? "", args);
    static string Day(GameTables t, string format, long time)
    {
        var tm = Ms2.Net.MsTime.LocalTm(time);
        return Ms2.Quest.ClientFormat.Format(format, tm.Year, tm.Month, tm.Day, tm.Hour, tm.Minute, tm.Second);
    }

    [Test, GameData]
    public void ALimitedRowDescribesItsSaleAndAHomeRowItsPeriod()
    {
        var (t, model) = Tables();
        var env = new MeratRowEnv { Model = model, Now = Now };
        string At(long time) => Day(t, t.Common("s_meratmarket_limited_date"), time);
        var plain = Ad(501, m => { m.StartDate = Now - 5; m.EndDate = Now + 90000; m.LimitCount = 40; });
        Assert.That(MeratMarketRows.Limited(plain, null, env)["desc"], Is.EqualTo(Common(t, "s_meratmarket_limited_desc", At(Now - 5), At(Now + 90000), 40, "", "")));
        var full = Ad(502, m => { m.StartDate = Now - 5; m.EndDate = Now + 90000; m.LimitCount = 40; m.BuyLimit = 2; m.BuyLimitReset = 1; m.BuyLimitMax = 3; m.MinLevel = 10; m.MaxLevel = 50; });
        string levels = MeratProductRules.LevelLimitText(10, 50, "s_meratmarket_limited_buylimit_", (k, a) => Common(t, k, a));
        string want = Common(t, "s_meratmarket_limited_desc", At(Now - 5), At(Now + 90000), 40, Common(t, "s_meratmarket_limited_buylimit_day_character", 3), levels);
        Assert.That(levels, Is.Not.Empty);
        Assert.That(MeratMarketRows.Limited(full, null, env)["desc"], Is.EqualTo(want));
        Assert.That(MeratMarketRows.Update(full, env, home: false)["desc"], Is.EqualTo(want), "an update keeps it");

        MeratProduct Home(Action<MeratPremiumProduct> set) => Ad(503, m => { m.Type = 7; m.Flag168 = true; m.StartDate = Now - 5; m.EndDate = Now + 90000; set(m); });
        Assert.That(MeratMarketRows.Home(Home(_ => { }), null, env)["desc"], Is.EqualTo(Common(t, "s_meratmarket_home_desc_period", At(Now - 5), At(Now + 90000))));
        Assert.That(MeratMarketRows.Home(Home(m => m.Flag168 = false), null, env)["desc"], Is.EqualTo(""));
        Assert.That(MeratMarketRows.Home(Home(m => m.Type = 6), null, env)["desc"], Is.EqualTo(""));
        Assert.That(MeratMarketRows.Home(Home(m => m.EndDate = 0), null, env)["desc"], Is.EqualTo(""));
    }

    [Test, GameData]
    public void AProductRowNamesItsStarPointsWhileTheEventRuns()
    {
        var (t, model) = Tables();
        var env = new MeratRowEnv { Model = model, Now = Now, SalePrice = m => m.Price };
        var p = Ad(5, m => { m.ItemId = OtherItem(t); m.HasPoint = true; m.Point = 30; });
        Assert.That(MeratMarketRows.Product(p, env).ContainsKey("starPoint"), Is.False, "no event");
        model.Player.StarPointEvent = true;
        Assert.That(MeratMarketRows.Product(p, env)["starPoint"], Is.EqualTo(Common(t, "s_meratmarket_text_add_star_point", 30L)));
        p.Premium.HasPoint = false;
        Assert.That(MeratMarketRows.Product(p, env).ContainsKey("starPoint"), Is.False, "no points");
    }

    [Test, GameData]
    public void ADesignRowIsSoldOutUntilItsNoticeEndsAndCountsItsSales()
    {
        var (t, model) = Tables();
        var env = new MeratRowEnv { Model = model, Now = Now };
        var p = Listing(7, OtherItem(t));
        (p.Ugc.State, p.Ugc.SalesCount, p.Ugc.Value3c, p.Ugc.Time78, p.Ugc.Time88) = (3, 9, 2, 1234, 0);
        var row = MeratMarketRows.Ugc(p, env);
        Assert.That((row["soldOut"], row["saleCount"], row["saleCountTotal"], row["createtime"]), Is.EqualTo(((object)false, (object)2, (object)9, (object)"1234")));
        p.Ugc.Time88 = Now + 1;
        Assert.That(MeratMarketRows.Ugc(p, env)["soldOut"], Is.True);
        p.Ugc.Time88 = Now;
        Assert.That(MeratMarketRows.Ugc(p, env)["soldOut"], Is.False);
        Assert.That(MeratMarketRows.Ugc(p, env, myShop: true)["period"], Is.EqualTo("-"));
        p.Ugc.SaleEnd = Now;
        Assert.That(MeratMarketRows.Ugc(p, env, myShop: true)["period"], Is.EqualTo(Day(t, t.Common("s_meratmarket_tooltip_sell_date"), Now)));
    }
}
