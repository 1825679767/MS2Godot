using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The merat a player's score takes (CanAffordProduct @0x140ebc630).</summary>
public partial class MeratMarketDialogTests
{
    [Test, GameData]
    public void AScoreIsNotPaidWithTheFourthKindOfMerat()
    {
        var run = LoadBuyAll();
        run.R.C.PreviewProduct(MusicProduct(ScoreItem(run.R)));
        long price = OnlyIcon(run.R).Product.Ugc.Price;
        Assert.That(price, Is.Positive);
        var pc = run.R.Model.Player;
        run.R.C.BlueBalance = () => CurrencyWallet.Merat(pc);
        run.R.C.ScoreBalance = () => CurrencyWallet.ScoreMerat(pc);
        pc.MeratWallet = new[] { price - 1, 0, 0, 5 };
        run.Refused("three kinds are too few");
        Assert.That(run.R.Boxes.Last().Msg, Is.EqualTo(GradeText(run.R.Model)));
        Assert.That(run.R.Notices, Has.None.EqualTo(run.R.Model.Tables.Common("s_err_lack_merat")), "there are enough of all kinds");
        int boxes = run.R.Boxes.Count;
        pc.MeratWallet = new[] { price - 1, 0, 0, 0L };
        run.Refused("all kinds are too few");
        Assert.That((run.R.Boxes.Count, run.R.Notices.Last()), Is.EqualTo((boxes, run.R.Model.Tables.Common("s_err_lack_merat"))));
        pc.MeratWallet = new[] { price - 1, 1, 0, 0L };
        run.BuyAll();
        Assert.That(run.Bills, Has.Count.EqualTo(1));
    }

    static string GradeText(UiModel model) =>
        model.Tables.Common("s_meratmarket_buy_fail_music_score_by_merat_grade") is { Length: > 0 } text ? text : MeratMarketDialogController.ScoreGradeText;

    /// <summary>Each score of a bill can be paid, all of them cannot: nothing is bought, as a purchase and as a gift.</summary>
    [Test, GameData]
    public void TheScoresOfOneBillShareTheMeratTheyMayTake([Values] bool gift)
    {
        var run = LoadBuyAll();
        var c = run.R.C;
        int item = ScoreItem(run.R);
        MeratProduct a = MusicProduct(item), b = MusicProduct(item);
        b.Key = new MeratKey(0, 10);
        b.Ugc.Uid = 10;
        long price = a.Ugc.Price;
        c.EmptySlotCount = _ => 20;
        c.BlueBalance = () => price * 3;
        c.ScoreBalance = () => price * 2 - 1;
        Assert.That(c.OpenBuyBill(new[] { (a, 0L, 1), (b, 0L, 1) }, 2, 1), Is.True, "each alone can be paid");
        var bill = run.Bills.Single();
        foreach (var row in bill.Rows) row.EnableGift = true;
        void Pay() { if (gift) bill.GiftBuy(bill, new Dictionary<int, long>(), "Friend", ""); else bill.Buy(bill, new Dictionary<int, long>()); }
        Pay();
        Assert.That((run.Buys.Count, run.R.Boxes.LastOrDefault()?.Msg), Is.EqualTo((0, GradeText(run.R.Model))));
        c.ScoreBalance = () => price * 2;
        Pay();
        Assert.That(run.Buys, Has.Count.EqualTo(1), "the first of the two is on its way");
    }

    /// <summary>The same for a score bought from its row (ValidateCanBuyProduct).</summary>
    [Test, GameData]
    public void AScoreBoughtAloneIsNotPaidWithTheFourthKindOfMerat()
    {
        var run = LoadBuyAll();
        var score = MusicProduct(ScoreItem(run.R));
        var c = run.R.C;
        c.Held.Apply(new MeretMarketBrowse { Mode = 0x1b, Page = 1, Count = 1, Total = 1, Products = new List<MeratProduct> { score } });
        void Buy() => c.OnCallback("OnClickBuy", new object[] { run.R.Host.Obj(("productOID", MeratMarketRows.Key(score.Key))) });
        c.BlueBalance = () => score.Ugc.Price + 4;
        c.ScoreBalance = () => score.Ugc.Price - 1;
        Buy();
        Assert.That(run.Bills, Is.Empty, "three kinds are too few");
        c.ScoreBalance = () => score.Ugc.Price;
        Buy();
        Assert.That(run.Bills, Has.Count.EqualTo(1));
    }
}
