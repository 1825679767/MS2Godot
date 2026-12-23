using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class MeratMarketDialogTests
{
    /// <summary>A refused search of the blueprint market (ClearSearchResults(0x4f7f), meratmarketman.cpp:2788): the shown page empties; a refused word leaves the input (uiblueprintmarketdialog.cpp:456).</summary>
    [Test, GameData]
    public void ARefusedBlueprintSearchEmptiesThePage()
    {
        var (_, model) = Tables();
        var c = new BlueprintMarketDialogController();
        var (host, errs, _) = Load(c, model);
        c.Tick();
        c.SearchText("chair");
        c.Tick();
        var answer = new MeretMarketBrowse { Mode = 0x1c, Page = 1, Total = 1, Count = 1, PerPage = 8 };
        answer.Products.Add(Blueprint(1));
        BlueprintAnswer(c, answer);
        c.SearchText("table");
        c.Tick();
        var pages = new List<int>();
        host.Invoked += (_, method, args) => { if (method == "buildItemList") pages.Add((int)Rt.ToNumber(args[1])); };
        BlueprintAnswer(c, new MeretMarketBrowse { Mode = 0x00, Error = new MeratMarketError(0x1c, 0xad, default, 0, 1) });
        Assert.That(c.Products, Is.Empty);
        Assert.That(pages, Is.EqualTo(new[] { 0 }), "the list is drawn again, empty");
        host.Set(host.Child("m_inputSearch"), "text", "table");
        c.ClearSearchInput();
        Assert.That(Rt.ToString(host.Get(host.Child("m_inputSearch"), "text")), Is.Empty);
        Assert.That(errs, Is.Empty);
    }

    /// <summary>UIMeratMarketDialog::ClearSearchInput (uimeratmarketdialog.cpp:6727).</summary>
    [Test, GameData]
    public void ARefusedWordLeavesTheMarketsSearchInput()
    {
        var (_, model) = Tables();
        var c = new MeratMarketDialogController();
        var (host, _, _) = Load(c, model);
        var input = host.Child("m_inputSearchAll");
        Assert.That(input, Is.Not.Null);
        host.Set(input, "text", "word");
        c.ClearSearchInput();
        Assert.That(Rt.ToString(host.Get(input, "text")), Is.Empty);
    }

    /// <summary>A search answer fills the list only on the tab this window sent a search from: not before the first search,
    /// not on another tab, and again after going back.</summary>
    [Test, GameData]
    public void ASearchAnswerFillsOnlyTheListItWasAskedFor()
    {
        var (_, model) = Tables();
        var sent = new List<IOutPacket>();
        var c = new MeratMarketDialogController { Categories = ShopCategoryTable.Of(packs), Send = sent.Add };
        var (h, errs, tick) = Load(c, model);
        tick();
        int drawn = 0;
        h.Invoked += (_, method, _) => { if (method == "buildPage") drawn++; };
        c.Held.SearchResultArrived += c.ShowSearchPage;
        c.OnCallback("onChangeTab", new object[] { 1 });
        c.Held.Apply(EmptySearchPage());
        Assert.That(drawn, Is.Zero, "an answer to a search of an earlier window");
        h.Set(h.Child("m_inputSearchAll"), "text", "Sword");
        c.OnCallback("onClickSearchAll", new object[] { h.Obj() });
        tick();
        c.Tick();
        Assert.That(sent.OfType<MeretMarketSearchRequest>(), Is.Not.Empty);
        int tab = c.Tab;
        c.Held.Apply(EmptySearchPage());
        Assert.That(drawn, Is.EqualTo(1), "its own answer");
        c.OnCallback("onChangeTab", new object[] { tab == 2 ? 1 : 2 });
        c.Held.Apply(EmptySearchPage());
        Assert.That(drawn, Is.EqualTo(1), "an answer on another tab");
        c.OnCallback("onChangeTab", new object[] { tab });
        c.Held.Apply(EmptySearchPage());
        Assert.That(drawn, Is.EqualTo(2), "back on its tab");
        Assert.That(errs, Is.Empty);
    }

    /// <summary>The design market fills its page only with an answer to a search this window sent: not before its first search and
    /// not after it was closed and opened again.</summary>
    [Test, GameData]
    public void ADesignAnswerOfAnEarlierWindowFillsNothing()
    {
        var (_, model) = Tables();
        var c = new BlueprintMarketDialogController();
        Load(c, model);
        var answer = new MeretMarketBrowse { Mode = 0x1c, Page = 1, Total = 1, Count = 1, PerPage = 8 };
        answer.Products.Add(Blueprint(1));
        c.OnBrowse(answer);
        Assert.That(c.Products, Is.Empty, "before its first search");
        c.Tick();
        c.OnBrowse(answer);
        Assert.That(c.Products, Has.Count.EqualTo(1));
        c.Close();
        int kept = c.Products.Count;
        answer.Products.Add(Blueprint(2));
        c.OnBrowse(answer);
        Assert.That(c.Products, Has.Count.EqualTo(kept), "after the close");
    }
}
