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
        string grade = run.R.Model.Tables.Common("s_meratmarket_buy_fail_music_score_by_merat_grade");
        if (string.IsNullOrEmpty(grade)) Assert.That(run.R.Notices.Last(), Is.EqualTo(run.R.Model.Tables.Common("s_err_lack_merat")), "no text of its own");
        else Assert.That(run.R.Boxes.Last().Msg, Is.EqualTo(grade));
        int boxes = run.R.Boxes.Count;
        pc.MeratWallet = new[] { price - 1, 0, 0, 0L };
        run.Refused("all kinds are too few");
        Assert.That((run.R.Boxes.Count, run.R.Notices.Last()), Is.EqualTo((boxes, run.R.Model.Tables.Common("s_err_lack_merat"))));
        pc.MeratWallet = new[] { price - 1, 1, 0, 0L };
        run.BuyAll();
        Assert.That(run.Bills, Has.Count.EqualTo(1));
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
