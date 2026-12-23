using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>A design's or score's name as its maker typed it: escaped in the fields that read markup, as typed in the others.</summary>
public partial class MeratMarketDialogTests
{
    const string Typed = "<a href='event:x'>R&B</a>", Escaped = "&lt;a href='event:x'&gt;R&B&lt;/a&gt;";

    static IEnumerable<(string What, MeratProduct Product)> NamedByAPlayer(GameTables t)
    {
        var design = Listing(7, OtherItem(t));
        design.Ugc.Look = new UgcLook { Uid = 1, Flag30 = 1, Url = "item/1", ItemName = Typed };
        yield return ("design", design);
        var score = MusicProduct(0);
        score.Ugc.Music = new MeratMusicNote(5, 61000, 3, "writer", Typed, "", 0, 0, 0, "");
        yield return ("score", score);
        var untitled = MusicProduct(0);
        untitled.Ugc.Music = new MeratMusicNote(5, 61000, 3, "writer", "", "", 0, 0, 0, "");
        untitled.Ugc.Title = Typed;
        yield return ("tags", untitled);
    }

    [Test, GameData]
    public void ANameAPlayerTypedIsNoMarkupInARowAndAsTypedInTheOwnShop()
    {
        var (t, model) = Tables();
        var env = new MeratRowEnv { Model = model, Now = Now };
        foreach (var (what, p) in NamedByAPlayer(t))
        {
            Assert.That(MeratMarketRows.Product(p, env)["itemName"], Is.EqualTo(Escaped), what);
            Assert.That(MeratMarketRows.BasketRow(new MeratBasketEntry { Product = p }, 0, env)["itemName"], Is.EqualTo(Escaped), what + " in the basket");
            Assert.That(MeratMarketRows.Product(p, env, myShop: true)["itemName"], Is.EqualTo(Typed), what + ": the own shop's field is plain");
        }
    }

    [Test, GameData]
    public void ABillNamesAScoreWithoutItsMarkup()
    {
        var run = LoadBuyAll();
        foreach (var (what, p) in NamedByAPlayer(run.R.Model.Tables).Take(2))
        {
            run.Bills.Clear();
            Assert.That(run.R.C.OpenBuyBill(new[] { (p, 0L, 1) }, 1, 1, validate: false), Is.True);
            Assert.That(run.Bills.Single().Rows.Single().Name, Is.EqualTo(Escaped), what);
        }
    }

    [Test, GameData]
    public void AReportAPreviewAndASavedSearchNameTheDesignAsTyped()
    {
        var r = LoadModelHouse();
        var p = NamedByAPlayer(r.Model.Tables).First().Product;
        var reported = new List<string>();
        r.C.PlayerName = () => "Hero";
        r.C.Report = (_, _, name, _) => reported.Add(name);
        r.C.Held.Apply(Answer(0x0d, p));
        r.C.OnCallback("OnClickReport", new object[] { MeratMarketRows.Key(p.Key), "7", Escaped, "maker" });
        Assert.That(reported, Is.EqualTo(new[] { Typed }));
        r.C.OnCallback("OnClickReport", new object[] { "U_999", "999", "Villa", "maker" });
        Assert.That(reported.Last(), Is.EqualTo("Villa"), "a product no longer held");
        r.C.OnCallback("OnClickReport", new object[] { MeratMarketRows.Key(p.Key), "7", "Villa", "maker" });
        Assert.That(reported.Last(), Is.EqualTo("Villa"), "another name than the product's own stays");

        var info = new List<string>();
        var plans = new BlueprintMarketDialogController { Send = _ => { }, HomeItemInfo = (n, _) => info.Add(n) };
        Load(plans, r.Model);
        plans.Preview(p);
        Assert.That(info, Is.EqualTo(new[] { Typed }), "the home info's field is plain");
    }

    [Test, GameData]
    public void AResaleFormShowsTheNameAsTyped()
    {
        var (t, model) = Tables();
        var product = NamedByAPlayer(t).First().Product;
        var c = new MeratMarketRegisterDialogController { ResaleKey = product.Key, Mode = 1, FindProduct = k => k == product.Key ? product : null };
        var (host, _, _) = Load(c, model);
        Assert.That(c.IsClosed, Is.False);
        Assert.That(Ms2.Avm2.Rt.ToString(host.Get(host.Child("m_itemName"), "text")), Is.EqualTo(Typed));
    }

    [Test, GameData]
    public void AChatLinkEscapesAPlayersNameOnce()
    {
        var (t, model) = Tables();
        var chat = new MessengerBrowser { Model = model };
        foreach (var (what, p) in NamedByAPlayer(t).Take(2))
        {
            p.Ugc.CategoryId = what == "score" ? 401 : 13;
            Assert.That(chat.MeratProductLink(p), Does.Contain("&lt;a href='event:x'&gt;R&amp;B&lt;/a&gt;"), what);
        }
        Assert.That(MessengerBrowser.LinkMarkup("'h'", "#1", "&lt;b&gt;&"), Is.EqualTo("<a href='h'><FONT color='#1'>[&lt;b&gt;&amp;]</FONT></a>"));
    }
}
