using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The banner links of the merat market: GetBannerLinkKind (@0x141349e30) of the banner's first text, OnClickBanner
/// (@0x141302490) -> OpenBanner (@0x141310d30) with the second text, and the link, tab, text and serial queries
/// (OpenBannerLink @0x141348160, OpenBannerProduct @0x1412ee920, OpenBannerSeller @0x1412eeaa0, OpenBannerSearch @0x1412eebe0).</summary>
public partial class MeratMarketDialogTests
{
    static AdBannerData LinkBanner(string kind, string target) =>
        new(AdBannerStore.Merat, "home_link", "merat", kind, target, "url", -1, Now - 10, Now + 10);

    static (MeratMarketDialogController, List<IOutPacket>, List<string>, Action) LoadWithBanner(AdBannerData banner, int gender = 0)
    {
        var (_, model) = Tables();
        var sent = new List<IOutPacket>();
        var opened = new List<string>();
        var c = new MeratMarketDialogController
        {
            Categories = ShopCategoryTable.Of(packs), Send = sent.Add, OpenUrl = opened.Add,
            MeratBanners = () => new[] { banner }, PlayerGender = () => gender, Buyer = new MeratBuyer { ServerTime = () => Now },
        };
        var (_, errs, tick) = Load(c, model);
        tick();
        Assert.That(errs, Is.Empty);
        sent.Clear();
        return (c, sent, opened, () => { tick(); c.Tick(); });
    }

    [Test]
    public void TheBannerLinkKindIsReadFromTheFirstTextWithoutCase()
    {
        Assert.That(new[] { "link", "PRODUCT", "changetab", "searchByStr", "SearchBySN", "cash", "" }.Select(MeratBanner.LinkKind),
            Is.EqualTo(new[] { 1, 2, 3, 4, 5, 0, 0 }));
        Assert.That(MeratBanner.LinkKind(null), Is.Zero);
    }

    [Test]
    public void TheBannerTabNamesMapToTheMarketTabs()
    {
        Assert.That(new[] { "home", "Blue", "premium", "red", "designers", "myshop", "bookmark", "limited", "search", " home", "basket" }
            .Select(MeratMarketDialogController.TabFromName), Is.EqualTo(new[] { 0, 1, 1, 2, 3, 4, 5, 7, 8, 9, 9 }));
    }

    /// <summary>GetMarketNotice (meratmarketman.cpp:1517): the server's notice, or the common string 0xa46 without one.</summary>
    [Test, GameData]
    public void TheNoticeLineShowsTheStandardTextUntilTheServerSendsOne([Values("", "today only")] string sent)
    {
        var (_, model) = Tables();
        var c = new MeratMarketDialogController { Categories = ShopCategoryTable.Of(packs), MarketNotice = () => sent };
        var (host, errs, _) = Load(c, model);
        var shown = new List<string>();
        void Walk(Ms2.Avm2.Flash.AsDisplayObject d)
        {
            if (d is Ms2.Avm2.Flash.AsTextField t && t.Text is { Length: > 0 } s) shown.Add(s);
            if (d is Ms2.Avm2.Flash.AsContainer k) foreach (var x in k.Children) Walk(x);
        }
        Walk(host.Entity as Ms2.Avm2.Flash.AsDisplayObject);
        // the line runs through the window: the text without its tags, repeated to fill it
        string want = System.Text.RegularExpressions.Regex.Replace(sent.Length > 0 ? sent : model.Tables.Common(0xa46), "<[^>]*>", "").Trim();
        Assert.That(want, Is.Not.Empty);
        Assert.That(shown, Has.Some.StartsWith(want), string.Join(" | ", shown));
        Assert.That(errs, Is.Empty);
    }

    [Test, GameData]
    public void ALinkBannerOpensItsAddressAndNoProduct()
    {
        var (c, sent, opened, step) = LoadWithBanner(LinkBanner("link", "https://example.invalid/event"));
        c.OnCallback("onClickBanner", new object[] { "home_link" });
        step();
        Assert.That(opened, Is.EqualTo(new[] { "https://example.invalid/event" }));
        Assert.That(sent, Is.Empty);
        Assert.That(c.SelectedProduct, Is.Null, "a banner click previews nothing");
    }

    [Test, GameData]
    public void AChangeTabBannerOpensItsTabOnItsCategory()
    {
        var (c, sent, opened, step) = LoadWithBanner(LinkBanner("changeTab", "premium,40600"));
        c.OnCallback("onClickBanner", new object[] { "home_link" });
        step();
        Assert.That((c.Tab, c.Category), Is.EqualTo((1, 40600)));
        var req = sent.OfType<MeretMarketSearchRequest>().Single();
        Assert.That((req.Mode, req.Cond.A), Is.EqualTo(((byte)0x1b, 40600)));
        Assert.That(opened, Is.Empty);
    }

    [Test, GameData]
    public void ATabsGenderButtonStartsOnThePlayersOwnGender([Values(0, 1)] int gender)
    {
        // SetGenderData (@0x1412fd0c0) names the start value "selectGender", which the item page's initGender reads
        var (c, _, _, step) = LoadWithBanner(LinkBanner("link", ""), gender);
        c.Host.Invoke(c.Host.Entity, "changeTab", 1);
        step();
        var page = c.Host.Get(c.Page(1), "m_itemPage");
        Assert.That(Ms2.Avm2.Rt.IsNullish(page), Is.False, "item page");
        var group = c.Host.Get(page, "m_groupGender");
        Assert.That(Ms2.Avm2.Rt.IsNullish(group), Is.False, "gender group");
        var button = c.Host.Get(group, "selectedButton");
        Assert.That(Ms2.Avm2.Rt.IsNullish(button), Is.False, "a gender is selected");
        Assert.That(Ms2.Avm2.Rt.ToNumber(c.Host.Get(button, "data")), Is.EqualTo(gender));
    }

    [Test, GameData]
    public void ASearchByStrBannerSearchesItsTrimmedText()
    {
        var (c, sent, _, step) = LoadWithBanner(LinkBanner("searchByStr", "  maker ,ignored"));
        c.OnCallback("onClickBanner", new object[] { "home_link" });
        step();
        Assert.That(sent.OfType<MeretMarketSortedSearchRequest>().Select(r => r.Cond.Text), Is.Not.Empty.And.All.EqualTo("maker"));
        Assert.That(c.Tab, Is.EqualTo(8), "RunQuery moves a text query to the search tab");
    }

    [Test, GameData]
    public void ASearchBySnBannerAsksForItsSerials()
    {
        // tab, category (-1 = any), text (blank), then the serials; the designers' tab marks them UGC
        var (c, sent, _, step) = LoadWithBanner(LinkBanner("searchBySN", "designers,-1, ,1001,1002"));
        c.OnCallback("onClickBanner", new object[] { "home_link" });
        step();
        var reqs = sent.OfType<MeretMarketUgcIdsRequest>().ToList();
        Assert.That(reqs, Is.Not.Empty);
        Assert.That(reqs.Select(r => r.Ids), Is.All.EqualTo(new[] { 1001L, 1002L }));
        Assert.That(sent.OfType<MeretMarketPremiumIdsRequest>(), Is.Empty);
    }

    [Test, GameData]
    public void ASearchBySnBannerNeedsFourTokensAListedCategoryAndAKnownTab()
    {
        foreach (string target in new[] { "premium,-1,30004567", "premium,20000,x,30004567", "basket,-1,x,30004567", "premium,,-1,x" })
        {
            var (c, sent, _, step) = LoadWithBanner(LinkBanner("searchBySN", target));
            c.OnCallback("onClickBanner", new object[] { "home_link" });
            step();
            Assert.That(sent.OfType<MeretMarketPremiumIdsRequest>().Concat<IOutPacket>(sent.OfType<MeretMarketFindRequest>()), Is.Empty, target);
        }
    }

    [Test, GameData]
    public void ABannerOpenedBeforeTheLoadOpensAtTheLoadAndAnOpenDropsIt()
    {
        var (_, model) = Tables();
        var sent = new List<IOutPacket>();
        var c = new MeratMarketDialogController { Categories = ShopCategoryTable.Of(packs), Send = sent.Add };
        c.OpenBanner(5, "premium,-1, ,30004567,30004568");
        Assert.That(sent, Is.Empty, "held until the movie is loaded");
        var (_, _, tick) = Load(c, model);
        tick();
        c.Tick();
        Assert.That(sent.OfType<MeretMarketPremiumIdsRequest>().Select(r => r.Ids), Is.Not.Empty.And.All.EqualTo(new[] { 30004567, 30004568 }));

        var sent2 = new List<IOutPacket>();
        var c2 = new MeratMarketDialogController { Categories = ShopCategoryTable.Of(packs), Send = sent2.Add };
        c2.OpenBanner(5, "premium,-1, ,30004567,30004568");
        c2.Open();
        var (_, _, tick2) = Load(c2, model);
        tick2();
        c2.Tick();
        Assert.That(sent2.OfType<MeretMarketPremiumIdsRequest>(), Is.Empty, "vfunc_65 clears m_4f8");
    }
}
