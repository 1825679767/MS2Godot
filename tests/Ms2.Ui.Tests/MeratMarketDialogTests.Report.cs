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
}
