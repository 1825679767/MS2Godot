using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class MeratMarketDialogTests
{
    /// <summary>A design item reported and banned from a market row: ReportProduct (uimeratmarketcommon.cpp:1223-1236) keeps the
    /// row's productOID as the report's key, FUN_141ab9b80 (uireportdialog.cpp:316-324) holds it as m_key, and OnSelectDesignItem's
    /// ban (:440-444) blocks the item id on list 3 and posts NotifyBlindTarget(3, m_key); the open merat market's OnBlindTarget
    /// (uimeratmarketdialog.cpp:5851) redraws that row blinded (ShowProduct), and the blueprint market's (uiblueprintmarketdialog.cpp:786)
    /// its own (UpdateItem).</summary>
    [Test, GameData]
    public void AReportedDesignItemsRowIsRedrawnBlindedInTheOpenMarkets()
    {
        var (_, model) = Tables();
        var blinded = new HashSet<long>();
        var asked = new List<long>();
        bool IsBlind(long uid) { asked.Add(uid); return blinded.Contains(uid); }
        (MeratKey Key, long Id, string Item, string Seller) reported = default;
        var c = new MeratMarketDialogController
        {
            OpenTab = 4, Send = _ => { }, CloseRegisterDialog = () => { }, IsBlindProduct = IsBlind,
            Report = (key, id, item, seller) => reported = (key, id, item, seller),
        };
        var (host, errs, tick) = Load(c, model);
        c.Held.Registered += c.OnRegisterItem;
        c.Held.Apply(Answer(0x0d, Blueprint(7), Blueprint(8)));
        tick();
        object Row(int i) => host.Get(host.Get(host.Get(c.Page(4), "m_itemList"), "dataProvider"), i.ToString());
        object RowOf(string oid)
        {
            for (int i = 0; i < 2; i++) if (Rt.ToString(host.Get(Row(i), "productOID")) == oid) return Row(i);
            return null;
        }
        Assert.That(Rt.ToBoolean(host.Get(RowOf("U_7"), "isBlind")), Is.False);

        Assert.That(c.OnCallback("onClickReport", new object[] { "U_7", "7", "plan7", "maker" }), Is.True);
        Assert.That(reported, Is.EqualTo((new MeratKey(0, 7), 7L, "plan7", "maker")), "the row's productOID is the report's key");

        var rep = new ReportDialogController { Common = model.Tables.Common, Send = _ => { }, ShowBox = _ => { } };
        rep.TargetBlocked += (kind, id, _) => { if (kind == ReportKind.DesignItem) blinded.Add(id); };
        var notified = new List<MeratKey>();
        rep.DesignItemBlinded += notified.Add;
        rep.DesignItemBlinded += key => c.OnBlindTarget(key);
        Assert.That(UserReportData.TryDesignItem("Hero", reported.Key, reported.Id, reported.Item, reported.Seller, out var data), Is.True);
        Assert.That(rep.ApplyReport(data), Is.True);
        var (rh, rerrs, _) = Load(rep, model);
        asked.Clear();
        Assert.That(rep.OnCallback("onReport", new object[] { "OnSelectDesignItem", 4, "copied design", true, false, false, false, false }), Is.True);
        rep.OnMessageBox(null, 0, "reportAndBan");
        tick();

        Assert.That(blinded, Is.EqualTo(new[] { 7L }), "BlockId(3, m_nItemId)");
        Assert.That(notified, Is.EqualTo(new[] { new MeratKey(0, 7) }), "NotifyBlindTarget(3, m_key)");
        Assert.That(asked, Does.Contain(7L), "ShowProduct redraws the reported row");
        Assert.That(Rt.ToBoolean(host.Get(RowOf("U_7"), "isBlind")), Is.True, "the reported row shows blinded");
        Assert.That(Rt.ToBoolean(host.Get(RowOf("U_8"), "isBlind")), Is.False, "another row is not blinded");
        Assert.That(c.OnBlindTarget(new MeratKey(0, 99)), Is.False, "a product the market does not hold");

        // the blueprint market: FUN_140ec2300 finds the held product, UpdateItem redraws it from the blind list
        var bpAsked = new List<long>();
        var bp = new BlueprintMarketDialogController { Send = _ => { }, IsBlindProduct = uid => { bpAsked.Add(uid); return blinded.Contains(uid); } };
        Assert.That(bp.OnBlindTarget(new MeratKey(0, 7)), Is.False, "a closed market redraws nothing");
        var (_, bperrs, _) = Load(bp, model);
        var browse = new MeretMarketBrowse { Mode = 0x1c, Page = 1, Total = 2, Count = 2, PerPage = 8 };
        browse.Products.Add(Blueprint(7));
        browse.Products.Add(Blueprint(8));
        bp.OnBrowse(browse);
        bpAsked.Clear();
        Assert.That(bp.OnBlindTarget(new MeratKey(0, 7)), Is.True);
        Assert.That(bpAsked, Is.EqualTo(new[] { 7L }), "the row is drawn from the blind list, not forced blinded");
        Assert.That(bp.OnBlindTarget(new MeratKey(0, 99)), Is.False);
        Assert.That(errs, Is.Empty);
        Assert.That(rerrs, Is.Empty);
        Assert.That(bperrs, Is.Empty);
    }

    /// <summary>UIMeratMarketDialog::OpenProduct (@0x1412f07e0, uimeratmarketdialog.cpp:1744-1751): refuses to preview an
    /// already-blinded UGC design item (BlindManager::IsBlockedId(3, m_ugc.m_n20)), while non-blinded UGC items and premium
    /// items still preview normally.</summary>
    [Test, GameData]
    public void PreviewProductRefusesAlreadyBlindedDesignItem()
    {
        var (_, model) = Tables();
        var blind = new BlindList { ServerNow = () => 1000 };
        blind.BlockId(3, 701UL);
        var asked = new List<long>();
        int previewChanges = 0;
        var c = new MeratMarketDialogController
        {
            OpenTab = 4,
            Send = _ => { },
            CloseRegisterDialog = () => { },
            IsBlindProduct = uid => { asked.Add(uid); return blind.IsBlockedId(3, (ulong)uid); },
        };
        c.PreviewChanged += () => previewChanges++;
        var (host, errs, tick) = Load(c, model);

        var blinded = new MeratProduct
        {
            Kind = 1,
            Key = new MeratKey(0, 701),
            Ugc = new MeratUgcProduct { Uid = 701, ItemId = 11400003, Title = "blinded", SellerName = "maker", State = 2 },
        };
        var allowed = new MeratProduct
        {
            Kind = 1,
            Key = new MeratKey(0, 702),
            Ugc = new MeratUgcProduct { Uid = 702, ItemId = 11400003, Title = "visible", SellerName = "maker", State = 2 },
        };
        var premium = new MeratProduct
        {
            Kind = 0,
            Key = new MeratKey(701, 0),
            Premium = new MeratPremiumProduct { Id = 701, ItemId = 11400003, Grade = 1, Name = "prem" },
        };
        c.Held.Registered += c.OnRegisterItem;
        c.Held.Apply(Answer(0x0d, blinded));
        c.Held.Apply(Answer(0x0d, allowed));
        tick();

        // Direct PreviewProduct and movie callback onSelectItem both refuse the blinded UGC item.
        asked.Clear();
        c.PreviewProduct(blinded);
        Assert.That(asked, Is.EqualTo(new[] { 701L }), "IsBlockedId(3, ugcUid) checked");
        Assert.That(c.SelectedProduct, Is.Null, "blinded design item is not selected");
        Assert.That(c.PreviewEquip, Is.Empty, "blinded design item is not equipped on the preview avatar");
        Assert.That(previewChanges, Is.EqualTo(0), "PreviewChanged does not fire for a blinded design item");

        Assert.That(c.OnCallback("onSelectItem", new object[] { host.Obj(("productOID", "U_701")) }), Is.True);
        Assert.That(c.SelectedProduct, Is.Null);
        Assert.That(c.PreviewEquip, Is.Empty);
        Assert.That(previewChanges, Is.EqualTo(0));

        // Non-blinded UGC item previews normally.
        c.PreviewProduct(allowed);
        Assert.That(c.SelectedProduct, Is.SameAs(allowed));
        Assert.That(c.PreviewEquip, Is.Not.Empty);
        Assert.That(previewChanges, Is.EqualTo(1));

        // Premium product with matching numeric id is not blocked by UGC blind list 3.
        asked.Clear();
        c.PreviewProduct(premium);
        Assert.That(asked, Is.Empty, "premium product does not consult UGC blind list 3");
        Assert.That(c.SelectedProduct, Is.SameAs(premium));
        Assert.That(previewChanges, Is.EqualTo(2));
        Assert.That(errs, Is.Empty);
    }

    /// <summary>ReportProduct (@0x140ec1340, uimeratmarketcommon.cpp:1223-1256): reporting one's own listing in either the
    /// merat market or the blueprint market refuses the report and shows system notice 0x8ae instead of silently dropping it.</summary>
    [Test, GameData]
    public void SelfReportShowsNotice0x8aeInBothMarkets()
    {
        var (_, model) = Tables();
        string expected = model.Tables.Common(UserReportData.SelfProductNotice);
        Assert.That(expected, Is.Not.Null.And.Not.Empty, "common string 0x8ae exists on both data sets");

        var meratNotices = new List<string>();
        var meratReports = new List<(MeratKey Key, long Id, string Item, string Seller)>();
        var merat = new MeratMarketDialogController
        {
            OpenTab = 4,
            Send = _ => { },
            CloseRegisterDialog = () => { },
            PlayerName = () => "Hero",
            Notice = meratNotices.Add,
            Report = (k, id, item, seller) => meratReports.Add((k, id, item, seller)),
        };
        var (_, merrs, _) = Load(merat, model);

        Assert.That(merat.OnCallback("onClickReport", new object[] { "U_50", "50", "Coat", "hero" }), Is.True);
        Assert.That(meratReports, Is.Empty, "own-seller report does not open report dialog");
        Assert.That(meratNotices, Is.EqualTo(new[] { expected }), "merat market shows notice 0x8ae on self-report");

        Assert.That(merat.OnCallback("onClickReport", new object[] { "U_51", "51", "Coat", "Other" }), Is.True);
        Assert.That(meratReports, Has.Count.EqualTo(1));
        Assert.That(meratNotices, Has.Count.EqualTo(1));

        var bpNotices = new List<string>();
        var bpReports = new List<(MeratKey Key, long Id, string Item, string Seller)>();
        var bp = new BlueprintMarketDialogController
        {
            Send = _ => { },
            PlayerName = () => "Hero",
            Notice = bpNotices.Add,
            Report = (k, id, item, seller) => bpReports.Add((k, id, item, seller)),
        };
        var (_, bperrs, _) = Load(bp, model);

        Assert.That(bp.OnCallback("onClickReport", new object[] { "U_60", "60", "Villa", "HERO" }), Is.True);
        Assert.That(bpReports, Is.Empty, "own-seller blueprint report does not open report dialog");
        Assert.That(bpNotices, Is.EqualTo(new[] { expected }), "blueprint market shows notice 0x8ae on self-report");

        Assert.That(bp.OnCallback("onClickReport", new object[] { "U_61", "61", "Villa", "Architect" }), Is.True);
        Assert.That(bpReports, Has.Count.EqualTo(1));
        Assert.That(bpNotices, Has.Count.EqualTo(1));

        Assert.That(merrs, Is.Empty);
        Assert.That(bperrs, Is.Empty);
    }
}
