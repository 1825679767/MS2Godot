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

    /// <summary>The global client's weapon filter (@0x1407f05a0, @0x1407f0860) over every weapon a beginner may be shown: with a weapon
    /// in the hand its own kind passes and another kind does not, whatever job the item is recommended for; with empty hands, for
    /// any other job and in the Korean client the job recommendation decides. The row, the figure and the item preview agree.</summary>
    [Test, GameData]
    public void ABeginnersMarketAsksForTheKindOfWeaponInTheHand()
    {
        var (t, model) = Tables();
        model.HasLocalPlayer = true;
        model.Player.JobGroup = 1;
        int gender = model.Player.Gender;
        var weapons = ItemFunctionSweepTests.ItemIds(packs).Select(id => t.Items.Get(id))
            .Where(d => d != null && d.EquipSubtype > 0 && Ms2.Ui.Items.WornEquipment.IsWeapon(d, t.ItemModels) && d.IsGenderAllowed(gender)).ToList();
        var kinds = weapons.GroupBy(d => d.EquipSubtype).Select(g => g.First()).ToList();
        Assert.That(kinds, Has.Count.GreaterThan(1));
        int greyedBefore = 0;
        foreach (var held in kinds)
        {
            var right = MeratWeaponFilter.ForGlobal(1, null, held, t.ItemModels);
            var left = MeratWeaponFilter.ForGlobal(1, held, null, t.ItemModels);
            foreach (var d in weapons)
            {
                Assert.That(right.Passes(gender, 1, d), Is.EqualTo(d.EquipSubtype == held.EquipSubtype), $"{d.Id} with {held.Id} in the right hand");
                Assert.That(left.Passes(gender, 1, d), Is.EqualTo(d.EquipSubtype == held.EquipSubtype), $"{d.Id} with {held.Id} in the left hand");
                if (d.EquipSubtype == held.EquipSubtype && !d.IsJobRecommended(1)) greyedBefore++;
            }
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {weapons.Count} weapons of {kinds.Count} kinds, {greyedBefore} not recommended for a beginner");
        Assert.That(MeratWeaponFilter.ForGlobal(1, null, null, t.ItemModels).HasCategory, Is.False, "empty hands");
        Assert.That(MeratWeaponFilter.ForGlobal(10, kinds[0], kinds[1], t.ItemModels).HasCategory, Is.False, "another job");
        Assert.That(MeratWeaponFilter.ForGlobal(1, kinds[0], kinds[1], t.ItemModels).Passes(gender, 1, kinds[1]), Is.True, "either hand is enough");
        Assert.That(MeratWeaponFilter.ForGlobal(1, null, kinds[0], t.ItemModels).Passes(gender, 1, null), Is.False);
        foreach (var d in weapons)
            Assert.That(default(MeratWeaponFilter).Passes(gender, 1, d), Is.EqualTo(d.IsJobRecommended(1)), $"{d.Id} without a category");

        // one weapon through the places that ask
        var own = weapons.First(d => !d.IsJobRecommended(1) && d.DoNotPreview == 0 && !Ms2.Ui.Hud.ItemPackagePreview.IsPackageItem(d));
        var filter = MeratWeaponFilter.ForGlobal(1, null, own, t.ItemModels);
        var product = Ad(6, m => m.ItemId = own.Id);
        Assert.That(MeratMarketRows.Product(product, new MeratRowEnv { Model = model, Now = Now })["disable"], Is.EqualTo(true));
        Assert.That(MeratMarketRows.Product(product, new MeratRowEnv { Model = model, Now = Now, WeaponFilter = filter })["disable"], Is.EqualTo(false));
        Assert.That(MeratMarketRows.Ugc(Listing(7, own.Id), new MeratRowEnv { Model = model, Now = Now, WeaponFilter = filter })["disable"], Is.EqualTo(false));
        var c = new MeratMarketDialogController { Categories = ShopCategoryTable.Of(packs) };
        Load(c, model);
        Assert.That((c.AvatarIndexForItem(own), c.OpenProductSlot(own)?.Index), Is.EqualTo(((int?)1, (int?)1)));
        c.WeaponFilter = filter;
        Assert.That((c.AvatarIndexForItem(own), c.OpenProductSlot(own)?.Index), Is.EqualTo(((int?)0, (int?)0)));

        var item = Ms2.Ui.Items.Item.Create(t.Items, own.Id, 1);
        var other = kinds.First(d => d.EquipSubtype != own.EquipSubtype);
        Ms2.Ui.Hud.ItemPreviewController Preview(MeratWeaponFilter f)
        {
            var p = new Ms2.Ui.Hud.ItemPreviewController { Notice = _ => { }, Now = () => Now, WeaponFilter = f };
            Assert.That(p.Open(model, item, 1), Is.True);
            return p;
        }
        Assert.That(Preview(filter).UseDefaultAvatar, Is.False, "the player's own figure wears it");
        Assert.That(Preview(MeratWeaponFilter.ForGlobal(1, null, other, t.ItemModels)).UseDefaultAvatar, Is.True);
        Assert.That(Preview(default).UseDefaultAvatar, Is.True, "without a category the recommended job decides, and this weapon is not for a beginner");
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
