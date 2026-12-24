using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// Every receive mode of the Meret market (CMeratMarketMan::OnMeretMarket, meratmarketman.cpp:338) read from bytes laid out in the
/// client reader's field order, which the Maple2 server's MeretMarketPacket writes in the same order. The fixtures are written here
/// field by field (not by the packet code under test), with a distinct value in each field so a shifted read shows.
/// </summary>
public class MeretMarketAllModesTests {
    static readonly ProtocolProfile Kms = ProtocolProfile.Kms2525, Gms = ProtocolProfile.Gms2;

    // ---- fixture writers, client field order ----

    /// <summary>CDBPremiumProduct::Read (meratmarketbasketinfo.cpp:523).</summary>
    internal static void PremiumBase(ByteWriter w, bool gms, int id, byte type, bool evt = true) {
        w.WriteInt(id); w.WriteByte(0x1c); w.WriteUnicodeString("Product " + id); w.WriteByte(type);
        w.WriteInt(0x2c); w.WriteInt(7); w.WriteInt(0x31); w.WriteByte(1); w.WriteByte(2); w.WriteByte(3);
        w.WriteLong(360); w.WriteLong(300); w.WriteByte(1); w.WriteLong(1000); w.WriteLong(2000);
        w.WriteInt(0x80); w.WriteInt(0x84); w.WriteByte(2); w.WriteInt(5); w.WriteByte(1);
        w.WriteShort(10); w.WriteShort(70); w.WriteInt(0x98); w.WriteInt(70100005); w.WriteByte(4);
        w.WriteInt(11); w.WriteInt(30); w.WriteInt(2); w.WriteInt(0xc0); w.WriteInt(100);
        w.WriteByte(0xc4); w.WriteInt(0x9c); w.WriteString("banner"); w.WriteString("icon.png");
        w.WriteBool(true); w.WriteByte(0xf4); w.WriteInt(0x104); w.WriteBool(true); w.WriteInt(0xf8); w.WriteInt(0xfc); w.WriteInt(0x100); w.WriteByte(1);
        w.WriteBool(true); w.WriteInt(50);
        w.WriteBool(evt); if (evt) { w.WriteString("event"); w.WriteLong(3000); w.WriteLong(4000); }
        w.WriteByte(0x58);
        if (!gms) w.WriteUnicodeString("s160");
        w.WriteBool(true);
        if (gms) return;                                            // the GMS2 read ends at the bool: no type 6/7/8 fields
        if (type == 6) { w.WriteByte(6); w.WriteByte(7); w.WriteInt(0x174); w.WriteLong(0x178); w.WriteLong(0x188); w.WriteLong(0x198); w.WriteInt(0x1a8); }
        if (type is 7 or 8) { w.WriteInt(0x1ac); w.WriteInt(0x1b0); w.WriteInt(0x1b4); w.WriteLong(0x1b8); }
    }

    /// <summary>CMeratMarketPremiumProduct::Read (meratmarketbasketinfo.cpp:1127): the base, buy count, then the type's tail.</summary>
    internal static void Premium(ByteWriter w, bool gms, int id, byte type) {
        PremiumBase(w, gms, id, type);
        w.WriteInt(9);                                              // buy count
        if (type == 1) { w.WriteByte(2); w.WriteByte(1); PremiumBase(w, gms, id + 1, 0, evt: false); w.WriteByte(0); }
        else if (type == 3) { w.WriteInt(40); w.WriteByte(1); w.WriteByte(1); PremiumBase(w, gms, id + 2, 0); }
        else if (type == 6 && !gms) w.WriteInt(60);
    }

    /// <summary>CUgcUserProxy::Read (ugcdef.cpp:229).</summary>
    static void User(ByteWriter w, string name) { w.WriteInt(1); w.WriteLong(0xacc); w.WriteLong(0xc4a); w.WriteUnicodeString("obj"); w.WriteUnicodeString(name); }

    /// <summary>CUgcMarketProduct::Read (ugcdef.cpp:2058) with the look, music note and blueprint.</summary>
    internal static void Ugc(ByteWriter w, long uid) {
        w.WriteInt(0x18); w.WriteLong(uid); w.WriteByte(2); w.WriteInt(11400001); w.WriteInt(0x30); w.WriteByte(1); w.WriteInt(0x38);
        w.WriteLong(5000); w.WriteInt(0x3c); w.WriteInt(0x40); w.WriteInt(0x44); w.WriteInt(0x48);
        w.WriteLong(0x58); w.WriteLong(0x60); w.WriteLong(0x68); w.WriteInt(2); w.WriteLong(0x80); w.WriteLong(0x88); w.WriteLong(0x78);
        User(w, "Designer");
        w.WriteUnicodeString("tags title"); w.WriteUnicodeString("about it"); w.WriteUnicodeString("Seller");
        // CUgcItemLook::Read (ugcdef.cpp:1551)
        w.WriteLong(uid); w.WriteUnicodeString("file"); w.WriteUnicodeString("Look name"); w.WriteByte(1); w.WriteInt(0x34); w.WriteLong(0xacc); w.WriteLong(0xc4a);
        w.WriteUnicodeString("Author"); w.WriteLong(1234); w.WriteUnicodeString("url"); w.WriteByte(2);
        // CUgcItemMusicNote::Read (ugcdef.cpp:1727)
        w.WriteLong(0x1818); w.WriteInt(90); w.WriteInt(3); w.WriteUnicodeString("Song"); w.WriteUnicodeString("Composer"); w.WriteString("MML");
        w.WriteInt(0x100); w.WriteLong(0x108); w.WriteLong(0x110); w.WriteUnicodeString("Song note");
        // CBlueprintItemData::Read (ugcdef.cpp:1385)
        w.WriteLong(0x2018); w.WriteInt(0x20); w.WriteInt(0x24); w.WriteInt(0x28); w.WriteLong(0x30); w.WriteInt(0x38); w.WriteLong(0x40); w.WriteLong(0x48); w.WriteUnicodeString("Blueprint");
        w.WriteByte(5);                                             // home category
    }

    /// <summary>CMeratMarketProduct::Read (meratmarketbasketinfo.cpp:2083): u8 kind, the key, the product.</summary>
    internal static void Product(ByteWriter w, bool gms, bool premium, int id = 140500130, byte type = 0, long uid = 0x7700) {
        w.WriteByte((byte) (premium ? 0 : 1)); w.WriteInt(premium ? id : 0); w.WriteLong(premium ? 0 : uid);
        if (premium) Premium(w, gms, id, type); else Ugc(w, uid);
    }

    static void Entry(ByteWriter w, bool gms, bool premium, byte type = 0) { w.WriteByte(1); Product(w, gms, premium, type: type); }

    /// <summary>CUgcMarketSeller::Read (ugcdef.cpp:2259).</summary>
    static void Seller(ByteWriter w, long id) { w.WriteLong(id); w.WriteLong(0x20); w.WriteUnicodeString("Item"); w.WriteInt(0x30); User(w, "Buyer"); w.WriteInt(0x78); w.WriteLong(0x80); w.WriteLong(0x88); w.WriteLong(0x90); }

    /// <summary>CUgcBookMark::Read (ugcdef.cpp:2296).</summary>
    static void BookMark(ByteWriter w, long id) { w.WriteLong(0x18); w.WriteLong(id); w.WriteUnicodeString("Mark"); w.WriteUnicodeString("http://x"); }

    static byte[] P(byte mode, Action<ByteWriter> body) { var w = new ByteWriter(); w.WriteByte(mode); body?.Invoke(w); return w.ToArray(); }

    /// <summary>One fixture per receive mode the client's dispatcher handles (and the product kinds and premium types inside them).</summary>
    static IEnumerable<TestCaseData> Fixtures() {
        foreach (var (name, profile) in new[] { ("kms", Kms), ("gms2", Gms) }) {
            bool g = profile.IsGms2;
            TestCaseData C(string what, byte[] d) => new TestCaseData(d, profile).SetName($"ReadsWhole_{name}_{what}");
            if (!g) {
                yield return C("65_home", P(0x65, w => {                            // ReadHomePage: three groups without the exists byte, then the list
                    w.WriteByte(0); w.WriteByte(1);
                    for (int grp = 0; grp < 3; grp++) { w.WriteByte(1); Product(w, g, premium: grp != 1); }
                    w.WriteByte(0); w.WriteByte(2); Entry(w, g, true); w.WriteByte(0);
                }));
                yield return C("65_category", P(0x65, w => { w.WriteByte(2); w.WriteByte(3); w.WriteByte(0); w.WriteByte(1); Entry(w, g, true, 1); }));
                yield return C("65_other_page", P(0x65, w => { w.WriteByte(4); w.WriteByte(0); }));
            }
            yield return C("67_ads", P(0x67, w => { w.WriteByte(2); Entry(w, g, true); Entry(w, g, false); }));
            yield return C("66_ugc", P(0x66, w => { w.WriteInt(2); Entry(w, g, false); w.WriteByte(0); }));
            yield return C("0b_my_sales", P(0x0b, w => { w.WriteLong(0x0b0b); w.WriteInt(1); Entry(w, g, false); }));
            yield return C("0c_sellers", P(0x0c, w => { w.WriteInt(2); Seller(w, 1); Seller(w, 2); }));
            yield return C("0d_registered", P(0x0d, w => Product(w, g, false)));
            yield return C("0e_removed", P(0x0e, w => { w.WriteInt(0); w.WriteLong(0x7700); w.WriteLong(0x7700); }));
            yield return C("12_updated", P(0x12, w => Product(w, g, false)));
            yield return C("13_relisted", P(0x13, w => Product(w, g, false)));
            yield return C("14_settled", P(0x14, w => { w.WriteLong(5); w.WriteInt(0x3fa); w.WriteLong(777); }));
            yield return C("15_sale_state", P(0x15, w => { w.WriteInt(0); w.WriteLong(0x7700); w.WriteLong(0x7700); w.WriteByte(3); w.WriteByte(2); w.WriteLong(0x6868); }));
            yield return C("16_bookmarks", P(0x16, w => { w.WriteByte(2); BookMark(w, 1); BookMark(w, 2); }));
            yield return C("17_bookmark_added", P(0x17, w => { BookMark(w, 3); w.WriteInt(2); Product(w, g, false); Product(w, g, false, uid: 0x7701); }));
            yield return C("18_bookmark_removed", P(0x18, w => w.WriteLong(3)));
            yield return C("19_bookmark_updated", P(0x19, w => { BookMark(w, 3); w.WriteInt(0); }));
            yield return C("1a_notice_times", P(0x1a, w => { w.WriteLong(0x1b0); w.WriteLong(0x1a0); }));
            yield return C("1b_search", P(0x1b, w => { w.WriteInt(2); w.WriteInt(30); w.WriteInt(1); Entry(w, g, true); Entry(w, g, false); }));
            yield return C("1c_blueprints", P(0x1c, w => { w.WriteInt(1); w.WriteInt(12); w.WriteByte(10); w.WriteInt(2); Entry(w, g, false); }));
            yield return C("20_by_premium_ids", P(0x20, w => { w.WriteInt(1); w.WriteInt(1); w.WriteInt(1); Entry(w, g, true); }));
            yield return C("21_by_ugc_ids", P(0x21, w => { w.WriteInt(1); w.WriteInt(1); w.WriteInt(1); Entry(w, g, false); }));
            yield return C("22_item_not_held", P(0x22, w => w.WriteLong(0x2222)));
            yield return C("00_error", P(0x00, w => { w.WriteByte(0x1b); w.WriteInt(0x6a); w.WriteInt(0); w.WriteLong(0x7700); w.WriteLong(99); w.WriteByte(1); }));
            yield return C("6b_settings", P(0x6b, w => { w.WriteInt(1); w.WriteInt(2); w.WriteInt(3); w.WriteInt(4); }));
            yield return C("6e_home_refresh", P(0x6e, null));
            yield return C("72_random_pick", P(0x72, w => { w.WriteInt(140500131); w.WriteInt(250); w.WriteInt(15); w.WriteByte(3); w.WriteLong(0x7272); }));
            foreach (byte t in new byte[] { 0, 1, 3, 6, 7, 8 })
                yield return C($"0d_premium_type{t}", P(0x0d, w => Product(w, g, true, type: t)));
        }
    }

    [TestCaseSource(nameof(Fixtures))]
    public void EveryModeReadsWhole(byte[] data, ProtocolProfile profile) {
        var r = new ByteReader(data);
        var m = MeretMarketBrowse.Read(r, profile);
        Assert.That(m.Known, Is.True, $"mode 0x{data[0]:x2} has a reader");
        Assert.That(r.Available, Is.EqualTo(0), $"mode 0x{data[0]:x2} reads every byte");
    }

    // ---- decoded values ----

    static MeretMarketBrowse Read(byte[] d, ProtocolProfile p, Func<long, EquipItem> find = null) {
        var r = new ByteReader(d); var m = MeretMarketBrowse.Read(r, p, find);
        Assert.That(r.Available, Is.EqualTo(0)); return m;
    }

    [TestCase(false)] [TestCase(true)]
    public void PremiumFieldsKeepTheirValues(bool gms) {
        var m = Read(P(0x0d, w => Product(w, gms, true, 140500130, 6)), gms ? Gms : Kms);
        var p = m.Products.Single().Premium;
        Assert.That((p.Id, p.Flag1c, p.Name, p.Type, p.ParentId, p.ChartOrder, p.CouponFlags, p.Visible, p.SaleTag, p.Currency),
            Is.EqualTo((140500130, (byte) 0x1c, "Product 140500130", 6, 0x2c, 7, 0x31, true, (byte) 2, (byte) 3)));
        Assert.That((p.Price, p.SalePrice, p.Giftable, p.StartDate, p.EndDate, p.Flags80, p.Flags84, p.BuyLimit, p.BuyLimitMax, p.BuyLimitReset),
            Is.EqualTo((360L, 300L, (byte) 1, 1000L, 2000L, 0x80, 0x84, (byte) 2, 5, (byte) 1)));
        Assert.That((p.MinLevel, p.MaxLevel, p.JobFlags, p.ItemId, p.Grade, p.Quantity, p.DurationDays, p.BonusQuantity, p.CategoryId, p.LimitCount),
            Is.EqualTo(((short) 10, (short) 70, 0x98, 70100005, (byte) 4, 11, 30, 2, 0xc0, 100)));
        Assert.That((p.ValueC4, p.BannerTag, p.Category, p.Icon, p.FlagF0, p.ValueF4, p.Value104, p.Flag108, p.AchievementId, p.AchievementRank, p.Value100, p.PcCafe),
            Is.EqualTo(((byte) 0xc4, 0x9c, "banner", "icon.png", true, (byte) 0xf4, 0x104, true, 0xf8, 0xfc, 0x100, (byte) 1)));
        Assert.That((p.HasPoint, p.Point, p.HasEvent, p.EventCategory, p.EventStart, p.EventEnd, p.Value158, p.Text160, p.Flag168),
            Is.EqualTo((true, 50, true, "event", 3000L, 4000L, (byte) 0x58, gms ? "" : "s160", true)));
        if (gms) {
            Assert.That((p.RandomArg1, p.Value174, p.Time198, p.BuyCount, p.HomeSoldCount, p.RemainCount), Is.EqualTo(((byte) 0, 0, 0L, 9, 0, 100)),
                "the GMS2 client reads no type 6 fields and no home sold count");
            return;
        }
        Assert.That((p.RandomArg1, p.RandomArg2, p.Value174, p.Time178, p.RandomSaleEnd, p.Time198, p.Value1a8),
            Is.EqualTo(((byte) 6, (byte) 7, 0x174, 0x178L, 0x188L, 0x198L, 0x1a8)));
        Assert.That((p.BuyCount, p.HomeSoldCount, p.RemainCount), Is.EqualTo((9, 60, 40)), "type 6: limit 100 less 60 sold at home");
    }

    [Test]
    public void PremiumTypeTailsKeepTheirValues() {
        var t1 = Read(P(0x0d, w => Product(w, false, true, 10, 1)), Kms).Products[0].Premium;
        Assert.That(t1.Subs.Select(s => (s.Id, s.HasEvent)), Is.EqualTo(new[] { (11, false) }), "one sub set, one sub empty");
        Assert.That(t1.Subs[0].Parent, Is.SameAs(t1), "a sub product knows its parent (the coupon flags of its price)");
        var t3 = Read(P(0x0d, w => Product(w, false, true, 10, 3)), Kms).Products[0].Premium;
        Assert.That((t3.SoldCount, t3.LimitProducts.Single().Id, t3.RemainCount), Is.EqualTo((40, 12, 60)));
        var t7 = Read(P(0x0d, w => Product(w, false, true, 10, 7)), Kms).Products[0].Premium;
        Assert.That((t7.RandomSale, t7.RandomRate, t7.RandomCount, t7.RandomSaleDay), Is.EqualTo((0x1ac, 0x1b0, 0x1b4, 0x1b8L)));
        foreach (byte t in new byte[] { 6, 7, 8 }) {
            // GMS2 CDBPremiumProduct read 0x1403e905d-0x1403e9081 ends at the bool, CMeratMarketPremiumProduct 0x1403ea540 has no type 6 count:
            // the product after a type 6/7/8 one starts right after the buy count
            var two = Read(P(0x1b, w => { w.WriteInt(2); w.WriteInt(30); w.WriteInt(1); w.WriteByte(1); Product(w, true, true, 10, t); w.WriteByte(1); Product(w, true, true, 20, 0); }), Gms);
            Assert.That(two.Products.Select(x => (x.Premium.Id, x.Premium.RandomSale, x.Premium.Value174)), Is.EqualTo(new[] { (10, 0, 0), (20, 0, 0) }), $"type {t}");
        }
    }

    [Test]
    public void UgcFieldsKeepTheirValues() {
        var p = Read(P(0x0d, w => Product(w, false, false, uid: 0x7700)), Kms).Products.Single();
        Assert.That((p.Kind, p.Key), Is.EqualTo((1, new MeratKey(0, 0x7700))));
        var u = p.Ugc;
        Assert.That((u.Value18, u.Uid, u.State, u.ItemId, u.CategoryId, u.Gender, u.Value38, u.Price), Is.EqualTo((0x18, 0x7700L, (byte) 2, 11400001, 0x30, (byte) 1, 0x38, 5000L)));
        Assert.That((u.Value3c, u.Value40, u.SalesCount, u.Value48, u.CreationTime, u.Time60, u.SaleEnd, u.SellKind, u.PromotionEnd, u.Time88, u.Time78),
            Is.EqualTo((0x3c, 0x40, 0x44, 0x48, 0x58L, 0x60L, 0x68L, 2, 0x80L, 0x88L, 0x78L)));
        Assert.That((u.User.Type, u.User.AccountId, u.User.CharacterId, u.User.ObjectName, u.User.Name), Is.EqualTo((1, 0xaccL, 0xc4aL, "obj", "Designer")));
        Assert.That((u.Title, u.Description, u.SellerName, u.Seller), Is.EqualTo(("tags title", "about it", "Seller", "Designer")));
        Assert.That((u.Look.Uid, u.Look.ItemName, u.Look.Author, u.Look.CreationTime, u.Look.Url, u.Look.State), Is.EqualTo((0x7700L, "Look name", "Author", 1234L, "url", (byte) 2)));
        Assert.That((u.Music.ItemUid, u.Music.Length, u.Music.Instrument, u.Music.Text28, u.Music.Text30, u.Music.Mml, u.Music.AuthorType, u.Music.AuthorId, u.Music.Info10, u.Music.Info18),
            Is.EqualTo((0x1818L, 90, 3, "Song", "Composer", "MML", 0x100, 0x108L, 0x110L, "Song note")));
        Assert.That((u.Blueprint.Uid, u.Blueprint.Length, u.Blueprint.Width, u.Blueprint.Height, u.Blueprint.CreationTime, u.Blueprint.Type, u.Blueprint.AccountId, u.Blueprint.CharacterId, u.Blueprint.Name),
            Is.EqualTo((0x2018L, 0x20, 0x24, 0x28, 0x30L, 0x38, 0x40L, 0x48L, "Blueprint")));
        Assert.That(u.HomeCategory, Is.EqualTo((byte) 5));
    }

    [Test]
    public void SellersBookmarksAndListsKeepTheirValues() {
        var s = Read(P(0x0c, w => { w.WriteInt(1); Seller(w, 0x51); }), Kms).Sellers.Single();
        Assert.That((s.Id, s.Value20, s.Name, s.Value30, s.User.Name, s.Value78, s.Value80, s.Value88, s.Value90), Is.EqualTo((0x51L, 0x20L, "Item", 0x30, "Buyer", 0x78, 0x80L, 0x88L, 0x90L)));
        var b = Read(P(0x17, w => { BookMark(w, 3); w.WriteInt(2); Product(w, false, false); Product(w, false, false, uid: 0x7701); }), Kms);
        Assert.That((b.BookMarks.Single().Value18, b.BookMarks[0].Id, b.BookMarks[0].Name, b.BookMarks[0].Url), Is.EqualTo((0x18L, 3L, "Mark", "http://x")));
        Assert.That(b.Products.Select(p => p.Ugc.Uid), Is.EqualTo(new[] { 0x7700L, 0x7701L }));
        Assert.That(Read(P(0x16, w => { w.WriteByte(2); BookMark(w, 1); BookMark(w, 2); }), Kms).BookMarks.Select(x => x.Id), Is.EqualTo(new[] { 1L, 2L }));
        Assert.That(Read(P(0x18, w => w.WriteLong(3)), Kms).Id, Is.EqualTo(3L));
        var c = Read(P(0x1c, w => { w.WriteInt(1); w.WriteInt(12); w.WriteByte(10); w.WriteInt(2); Entry(w, false, false); }), Kms);
        Assert.That((c.Count, c.Total, c.PerPage, c.Page, c.Products.Count), Is.EqualTo((1, 12, 10, 2, 1)));
        var a = Read(P(0x21, w => { w.WriteInt(1); w.WriteInt(7); w.WriteInt(3); Entry(w, false, false); }), Kms);
        Assert.That((a.Count, a.Total, a.Page, a.Products.Count), Is.EqualTo((1, 7, 3, 1)));
        var h = Read(P(0x65, w => { w.WriteByte(0); w.WriteByte(1); for (int grp = 0; grp < 3; grp++) { w.WriteByte(1); Product(w, false, grp != 1); } w.WriteByte(0); w.WriteByte(1); Entry(w, false, true); }), Kms);
        Assert.That((h.Page, h.Value, h.HomeGroups.Select(x => x.Count).ToArray(), h.HomeGroups[1][0].Kind, h.Products.Count), Is.EqualTo((0, 1, new[] { 1, 1, 1 }, 1, 1)));
    }

    /// <summary>GMS2 mode 0x65 page 0 has no three product groups: u8 page, u8 value, then the category page's u8, u8 count and the
    /// entries with their exists byte (the GMS2 home page as sent: u8 1, u8 14, 2 empty slots, 4 products, 8 empty slots). Before, the
    /// GMS2 home page was left unread and the market's home page stayed black.</summary>
    [Test]
    public void Gms2HomePageIsTheEntryList() {
        var d = P(0x65, w => {
            w.WriteByte(0); w.WriteByte(10); w.WriteByte(1); w.WriteByte(5);
            w.WriteByte(0); Entry(w, true, true); Entry(w, true, true); w.WriteByte(0); w.WriteByte(0);
        });
        var r = new ByteReader(d);
        var h = MeretMarketBrowse.Read(r, Gms);
        Assert.That((h.Known, h.Page, h.Value, h.HomeGroups, h.Count, h.Products.Count, r.Available), Is.EqualTo((true, 0, 10, (List<MeratProduct>[]) null, 5, 2, 0)));
        Assert.That(h.Products.All(x => x.Kind == 0 && x.Premium != null), Is.True);
    }

    [Test]
    public void SmallModesKeepTheirValues() {
        var rm = Read(P(0x0e, w => { w.WriteInt(0); w.WriteLong(0x7700); w.WriteLong(0x7701); }), Kms);
        Assert.That((rm.Key, rm.Uid), Is.EqualTo((new MeratKey(0, 0x7700), 0x7701L)));
        var st = Read(P(0x14, w => { w.WriteLong(5); w.WriteInt(0x3fa); w.WriteLong(777); }), Kms);
        Assert.That((st.Id, st.Result, st.Amount), Is.EqualTo((5L, 0x3fa, 777L)));
        var ss = Read(P(0x15, w => { w.WriteInt(0); w.WriteLong(0x7700); w.WriteLong(0x7702); w.WriteByte(3); w.WriteByte(2); w.WriteLong(0x6868); }), Kms);
        Assert.That((ss.Key.UgcId, ss.Uid, ss.State, ss.SaleKind, ss.Time), Is.EqualTo((0x7700L, 0x7702L, (byte) 3, (byte) 2, 0x6868L)));
        var nt = Read(P(0x1a, w => { w.WriteLong(0x1b0); w.WriteLong(0x1a0); }), Kms);
        Assert.That((nt.SalesTotal, nt.SaleEnd), Is.EqualTo((0x1b0L, 0x1a0L)));
        var e = Read(P(0x00, w => { w.WriteByte(0x1b); w.WriteInt(0x6a); w.WriteInt(4); w.WriteLong(0x7700); w.WriteLong(99); w.WriteByte(1); }), Gms).Error;
        Assert.That((e.Kind, e.Code, e.Key, e.Value, e.BlueprintDialog), Is.EqualTo(((byte) 0x1b, 0x6a, new MeratKey(4, 0x7700), 99L, (byte) 1)));
        var rp = Read(P(0x72, w => { w.WriteInt(140500131); w.WriteInt(250); w.WriteInt(15); w.WriteByte(3); w.WriteLong(0x7272); }), Kms).RandomPick;
        Assert.That(rp, Is.EqualTo(new MeratRandomPick(140500131, 250, 15, 3, 0x7272)));
        Assert.That(Read(P(0x6b, w => { w.WriteInt(1); w.WriteInt(2); w.WriteInt(3); w.WriteInt(4); }), Kms).Settings, Is.EqualTo(new[] { 1, 2, 3, 4 }));
        Assert.That(Read(P(0x6e, null), Kms).Known, Is.True);
    }

    [Test]
    public void ItemUpdateReadsTheBodyOnlyForAHeldItem() {
        var none = Read(P(0x22, w => w.WriteLong(0x2222)), Kms, _ => null);
        Assert.That((none.Uid, none.ItemFound, none.Item), Is.EqualTo((0x2222L, false, (EquipItem) null)));
        // the body bytes stay unread without the item, as the client leaves them (meratmarketman.cpp:2684)
        var d = P(0x22, w => { w.WriteLong(0x2222); w.WriteInt(1); });
        var r = new ByteReader(d);
        var m = MeretMarketBrowse.Read(r, Kms, _ => null);
        Assert.That((m.Known, r.Available), Is.EqualTo((true, 4)));
    }

    [Test]
    public void ItemUpdateReadsTheHeldItemsBodyIntoACopy() {
        var held = new EquipItem { Id = 11, Uid = 0x2222, Amount = 1 };
        var m = Read(P(0x22, w => { w.WriteLong(0x2222); ItemReader.WriteEmptyBody(w, 7); }), Kms, uid => uid == 0x2222 ? held : null);
        Assert.That((m.ItemFound, m.Item.Amount, held.Amount), Is.EqualTo((true, 7, 1)), "the held item is not changed");
    }

    [TestCase(false)] [TestCase(true)]
    public void BuyAnswersReadThroughTheBuyPacket(bool gms) {
        var buy = new MeretMarketBuy { Kind = 4, PremiumId = 140500130, Price = 360, PayType = 0x11 };
        var w = new ByteWriter(); w.WriteByte(0x1f); buy.Write(w, gms ? Gms : Kms); w.WriteInt(0x9d);
        var m = Read(w.ToArray(), gms ? Gms : Kms);
        Assert.That((m.Buy.Mode, m.Buy.Buy.PremiumId, m.Buy.Buy.Price, m.Buy.Error), Is.EqualTo(((byte) 0x1f, 140500130, 360L, gms ? 0x9e : 0x9d)), "the global number is one lower");
    }

    [Test]
    public void UnknownModeStaysUnread() {
        var r = new ByteReader(new byte[] { 0xc9, 0, 0, 0, 0 });
        var m = MeretMarketBrowse.Read(r, Kms);
        Assert.That((m.Known, m.Mode, r.Available), Is.EqualTo((false, (byte) 0xc9, 4)));
    }

    // ---- send modes: the client writers' bytes (meratmarketman.cpp:399-690, uimeratmarketdialog.cpp:2801, :3891, uimeratmarketcommon.cpp:561, :584) ----

    static byte[] Out(IOutPacket p) { var w = new ByteWriter(); p.Write(w); return w.ToArray(); }
    static byte[] B(params object[] parts) {
        var w = new ByteWriter();
        foreach (var o in parts) switch (o) {
            case byte b: w.WriteByte(b); break;
            case int i: w.WriteInt(i); break;
            case long l: w.WriteLong(l); break;
            case bool f: w.WriteBool(f); break;
            case string s: w.WriteUnicodeString(s); break;
        }
        return w.ToArray();
    }

    [Test]
    public void EverySendModeWritesTheClientBytes() {
        Assert.That(Out(new MeretMarketAddProductRequest(new MeratAddProduct(0x55, 0x66, true, "tags", "desc", 900))), Is.EqualTo(B((byte) 0x0d, 0x55L, 0x66L, (byte) 1, "tags", "desc", 900L)));
        Assert.That(Out(new MeretMarketProductRequest(0x0e, new MeratKey(0, 0x7700), 0x7701)), Is.EqualTo(B((byte) 0x0e, 0, 0x7700L, 0x7701L)));
        Assert.That(Out(new MeretMarketProductRequest(0x0f, new MeratKey(0, 0x7700), 0x7701)), Is.EqualTo(B((byte) 0x0f, 0, 0x7700L, 0x7701L)));
        Assert.That(Out(new MeretMarketResaleRequest(new MeratAddProduct(0x7701, 0x66, false, "t", "d", 800))), Is.EqualTo(B((byte) 0x12, 0x7701L, 0x66L, (byte) 0, "t", "d", 800L)));
        foreach (byte mode in new byte[] { 0x13, 0x14, 0x17, 0x18, 0x19 })
            Assert.That(Out(new MeretMarketIdRequest(mode, 0x1234)), Is.EqualTo(B(mode, 0x1234L)), $"mode 0x{mode:x2}");
        var cond = new MeratSearchCond(300, 3, 0xfff, 4, "", 2, 2, 5, 6, 7);
        Assert.That(Out(new MeretMarketSearchRequest(cond)), Is.EqualTo(B((byte) 0x1b, 300, (byte) 3, 0xfff, (byte) 4, "", 2, 2, (byte) 5, (byte) 6, (byte) 7)));
        Assert.That(Out(MeretMarketSearchRequest.Blueprint(cond)), Is.EqualTo(B((byte) 0x1c, 300, (byte) 3, 0xfff, (byte) 4, "", 2, 2, (byte) 5, (byte) 6, (byte) 7)));
        Assert.That(Out(MeretMarketSearchRequest.Blueprint(cond with { Text = "hat" })), Is.EqualTo(B((byte) 0x69, 300, (byte) 3, 0xfff, (byte) 4, "hat", 2, 2, (byte) 5, (byte) 6, (byte) 7, true)));
        Assert.That(Out(new MeretMarketSortedSearchRequest(cond, 9)), Is.EqualTo(B((byte) 0x68, 300, (byte) 3, 0xfff, (byte) 4, "", 2, 2, (byte) 5, (byte) 6, (byte) 7, (byte) 9)));
        Assert.That(MeratSearchCond.ForPage(cond, 9, shiftBack: true), Is.EqualTo(cond with { Page = 5, PageCopy = 9 }), "SendMeretMarketMode27 page fix-up");
        Assert.That(Out(new MeretMarketFindRequest(true, 0x4444, true)), Is.EqualTo(B((byte) 0x1d, (byte) 1, 0x4444L, true)));
        Assert.That(Out(new MeretMarketPremiumIdsRequest(new[] { 7, 8 })), Is.EqualTo(B((byte) 0x20, 2, 7, 8)));
        Assert.That(Out(new MeretMarketUgcIdsRequest(new[] { 7L, 8L })), Is.EqualTo(B((byte) 0x21, 2, 7L, 8L)));
        Assert.That(Out(new MeretMarketRandomSaleRequest(0x6f, 0x2c, 6, 7, 40, 120, 300)), Is.EqualTo(B((byte) 0x6f, 0x2c, (byte) 6, (byte) 7, 40, 120L, 300L)));
        Assert.That(Out(new MeretMarketRandomSaleRequest(0x70, 0x2c, 6, 7, 40, 120, 300)), Is.EqualTo(B((byte) 0x70, 0x2c, (byte) 6, (byte) 7, 40, 120L, 300L)));
        Assert.That(Out(new MeretMarketRandomCouponPickRequest(140500131, 7)), Is.EqualTo(B((byte) 0x72, 140500131, (byte) 7)));
        Assert.That(Out(new MeretMarketRandomCouponRequest(0x73, 140500131, 0x1b0, 0xd67)), Is.EqualTo(B((byte) 0x73, 140500131, 0x1b0, 0xd67)));
        Assert.That(Out(new MeretMarketRandomCouponRequest(0x74, 140500131, 0x1b0, 0xd68)), Is.EqualTo(B((byte) 0x74, 140500131, 0x1b0, 0xd68)));
        Assert.That(Out(new MeretMarketSaleProductRequest(140500131, 0x2c)), Is.EqualTo(B((byte) 0x76, 140500131, 0x2c)));
        Assert.That(Out(new MeretMarketModeRequest(0xc9)), Is.EqualTo(B((byte) 0xc9)));
    }

    /// <summary>Reads one recorded request by the client writer's layout into the packet class that writes it.</summary>
    static IOutPacket ParseRequest(ByteReader r) {
        byte mode = r.ReadByte();
        switch (mode) {
            case 0x0d: return new MeretMarketAddProductRequest(MeratAddProduct.Read(r));
            case 0x0e: case 0x0f: return new MeretMarketProductRequest(mode, MeratKey.Read(r), r.ReadLong());
            case 0x12: return new MeretMarketResaleRequest(MeratAddProduct.Read(r));
            case 0x13: case 0x14: case 0x17: case 0x18: case 0x19: return new MeretMarketIdRequest(mode, r.ReadLong());
            case 0x1b: case 0x1c: return new MeretMarketSearchRequest(MeratSearchCond.Read(r), mode);
            case 0x69: { var c = MeratSearchCond.Read(r); Assert.That(r.ReadBool(), Is.True); return new MeretMarketSearchRequest(c, 0x69); }
            case 0x68: return new MeretMarketSortedSearchRequest(MeratSearchCond.Read(r), r.ReadByte());
            case 0x1d: return new MeretMarketFindRequest(r.ReadByte() == 1, r.ReadLong(), r.ReadBool());
            case 0x20: return new MeretMarketPremiumIdsRequest(Enumerable.Range(0, r.ReadInt()).Select(_ => r.ReadInt()).ToArray());
            case 0x21: return new MeretMarketUgcIdsRequest(Enumerable.Range(0, r.ReadInt()).Select(_ => r.ReadLong()).ToArray());
            case 0x1e: return new MeretMarketBuyRequest(MeretMarketBuy.Read(r, Gms));
            case 0x65: return new MeretMarketTabRequest(r.ReadByte(), r.ReadByte());
            case 0x6f: case 0x70: return new MeretMarketRandomSaleRequest(mode, r.ReadInt(), r.ReadByte(), r.ReadByte(), r.ReadInt(), r.ReadLong(), r.ReadLong());
            case 0x72: return new MeretMarketRandomCouponPickRequest(r.ReadInt(), r.ReadByte());
            case 0x73: case 0x74: return new MeretMarketRandomCouponRequest(mode, r.ReadInt(), r.ReadInt(), r.ReadInt());
            case 0x76: return new MeretMarketSaleProductRequest(r.ReadInt(), r.ReadInt());
            case 0x0b: case 0x0c: case 0x16: case 0x66: case 0x67: case 0x6b: case 0xc9: return new MeretMarketModeRequest(mode);
            default: throw new InvalidDataException($"mode 0x{mode:x2} has no client writer");
        }
    }

    /// <summary>Every recorded GMS2 request (Outbound 0x3A) of every mode reads by the client writer's layout and is written back byte for byte.</summary>
    [Test]
    public void EveryRecordedRequestRewritesByteForByte() {
        var modes = new SortedSet<byte>(); int n = 0;
        foreach (var (file, d) in Gms2Sniffs.Outbound("gms2", 0x3A)) {
            var r = new ByteReader(d);
            var req = ParseRequest(r);
            Assert.That(r.Available, Is.EqualTo(0), $"{file} mode 0x{d[0]:x2}: bytes left");
            var w = new ByteWriter();
            if (req is IProfileOutPacket pp) pp.Write(w, Gms); else req.Write(w);
            Assert.That(w.ToArray(), Is.EqualTo(d), $"{file} mode 0x{d[0]:x2}");
            modes.Add(d[0]); n++;
        }
        Assert.That(n, Is.GreaterThan(0));
        TestContext.Out.WriteLine($"{n} recorded requests, modes {string.Join(" ", modes.Select(m => $"0x{m:x2}"))}");
    }

    [Test]
    public void IdListsOverTwentyAreNotSent() {
        Assert.That(new MeretMarketPremiumIdsRequest(Enumerable.Range(1, 21).ToArray()).SentOn(Kms), Is.False);
        Assert.That(new MeretMarketUgcIdsRequest(Enumerable.Range(1, 20).Select(i => (long) i).ToArray()).SentOn(Kms), Is.True);
    }

    [Test]
    public void RandomSaleRequestTakesTheProductRow() {
        var p = Read(P(0x0d, w => Product(w, false, true, 140500130, 6)), Kms).Products[0].Premium;
        var req = MeretMarketRandomSaleRequest.From(0x6f, p, now: 0x100);
        Assert.That(req, Is.EqualTo(new MeretMarketRandomSaleRequest(0x6f, 0x2c, 6, 7, 40, 0x88, 300)), "remain = random sale end less now; price = the row's sale price");
        Assert.That(MeretMarketRandomSaleRequest.From(0x70, p, now: 0x200).RemainSeconds, Is.EqualTo(0), "never negative");
    }
    [Test]
    public void SalesTotalIsTheFirstLongOfMySalesAndNoticeTimes() {
        // CMeratMarketMan::m_n1b0 (meratmarketman.cpp:2215, :2458) is what IsSellerLimitReached (:1623) compares with the seller limit
        var my = Read(P(0x0b, w => { w.WriteLong(0x0b0b); w.WriteInt(0); }), Kms);
        Assert.That(my.SalesTotal, Is.EqualTo(0x0b0bL));
    }

    [TestCase((byte) 0x73, (byte) 7, 0xd67)] [TestCase((byte) 0x73, (byte) 8, 0xd71)]
    [TestCase((byte) 0x74, (byte) 7, 0xd68)] [TestCase((byte) 0x74, (byte) 8, 0xd72)]
    public void RandomCouponRequestTakesTheNoticeOfItsType(byte mode, byte type, int notice) {
        var p = Read(P(0x0d, w => Product(w, false, true, 140500131, type)), Kms).Products[0].Premium;
        Assert.That(MeretMarketRandomCouponRequest.From(mode, p), Is.EqualTo(new MeretMarketRandomCouponRequest(mode, 140500131, p.RandomRate, notice)));
    }

    [TestCase((byte) 0x73, (byte) 6)] [TestCase((byte) 0x73, (byte) 0)] [TestCase((byte) 0x74, (byte) 3)] [TestCase((byte) 0x72, (byte) 7)]
    public void RandomCouponRequestIsNotBuiltForOtherTypesOrModes(byte mode, byte type) {
        // SendRandomSaleRequest (uimeratmarketdialog.cpp:2801) sends 0x73 only for types 7 and 8; 0x6f / 0x76 for the rest
        var p = Read(P(0x0d, w => Product(w, false, true, 140500131, type)), Kms).Products[0].Premium;
        Assert.That(() => MeretMarketRandomCouponRequest.From(mode, p), Throws.InstanceOf<ArgumentException>());
    }

    /// <summary>The global client has no sale of random items: its five requests stay unsent there.</summary>
    [Test]
    public void TheRandomSaleRequestsAreNotSentToAGlobalServer() {
        IProfileOutPacket[] all = {
            new MeretMarketRandomSaleRequest(0x6f, 1, 2, 3, 4, 5, 6), new MeretMarketRandomSaleRequest(0x70, 1, 2, 3, 4, 5, 6),
            new MeretMarketRandomCouponPickRequest(1, 7), new MeretMarketRandomCouponRequest(0x73, 1, 2, 0xd67), new MeretMarketRandomCouponRequest(0x74, 1, 2, 0xd68),
        };
        Assert.That(all.Select(p => p.SentOn(ProtocolProfile.Gms2)), Has.None.True);
        Assert.That(all.Select(p => p.SentOn(ProtocolProfile.Kms2525)), Has.None.False);
    }
}
