using Ms2.Avm2;
using Ms2.Net.Packets;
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
}
