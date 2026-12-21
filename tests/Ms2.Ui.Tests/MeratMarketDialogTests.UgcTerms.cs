using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The designers' terms box: OnChangeTab (@0x1412fdf30) -> ShowUgcTerms (@0x1412ee460) with the tab left and the tab
/// opened, answered by OnUgcTermsConfirm (@0x141306850); ResetUgcTermsAgreed (@0x141310fe0).</summary>
public partial class MeratMarketDialogTests
{
    static (MeratMarketDialogController, List<MessageBoxData>, Action) WithTerms(int region, List<int> books = null, List<(string, object[])> calls = null)
    {
        var (_, model) = Tables();
        var boxes = new List<MessageBoxData>();
        var c = new MeratMarketDialogController
        {
            Categories = ShopCategoryTable.Of(packs), Send = _ => { }, ShowData = boxes.Add, Region = () => region,
            TermsGuide = () => new UgcTermsGuide { StoryBookId = 9, OpenBook = id => books?.Add(id) },
        };
        var (host, errs, tick) = Load(c, model);
        tick();
        Assert.That(errs, Is.Empty);
        if (calls != null) host.Invoked += (_, n, a) => calls.Add((n, a));
        return (c, boxes, () => { tick(); c.Tick(); });
    }

    static void Tab(MeratMarketDialogController c, Action step, int tab)
    {
        c.OnCallback("onChangeTab", new object[] { tab });
        step();
    }

    [Test, GameData]
    public void TheDesignersTabAtRegionOneAsksForTheTermsWithTheTabLeft()
    {
        var (c, boxes, step) = WithTerms(1);
        Tab(c, step, 1);
        Assert.That(boxes, Is.Empty);
        Tab(c, step, 3);
        var box = boxes.Single();
        Assert.That((box.Type, box.Msg, box.Title), Is.EqualTo((0x1e, "$s_msgbox_ugc_shop_terms_content", "$s_msgbox_ugc_shop_terms_title")));
        Assert.That(box.ArgInt(0, -1), Is.EqualTo(1));
    }

    [Test, GameData]
    public void AgreeingKeepsTheBoxAwayUntilTheAgreementIsReset()
    {
        var (c, boxes, step) = WithTerms(1);
        Tab(c, step, 3);
        Assert.That(boxes[0].Callback(0, boxes[0]), Is.True);
        Assert.That(c.UgcTermsAgreed, Is.True);
        Tab(c, step, 0);
        Tab(c, step, 3);
        Assert.That(boxes, Has.Count.EqualTo(1));
        c.ResetUgcTermsAgreed();
        Tab(c, step, 0);
        Tab(c, step, 3);
        Assert.That(boxes, Has.Count.EqualTo(2));
    }

    [Test, GameData]
    public void TheResetOpendUgcTermsCommandResetsTheAgreementAndSaysSo()
    {
        // ResetOpenedUgcTerms (@0x14136c550, usercommandcli.cpp:1949): the open dialog's ResetUgcTermsAgreed, then the kind 20
        // line; no GM test.
        var (c, boxes, step) = WithTerms(1);
        Tab(c, step, 3);
        Assert.That(boxes[0].Callback(0, boxes[0]), Is.True);
        var lines = new List<(string, int)>();
        var unported = new List<string>();
        var hooks = new UserCommands.Hooks
        {
            ResetUgcTerms = c.ResetUgcTermsAgreed,
            ChatLine = (t, k) => lines.Add((t, k)),
            Unported = (n, _) => { unported.Add(n); return 1; },
        };
        Assert.That(UserCommands.Empty.Execute("/" + UserCommands.ResetOpendUgcTerms, hooks), Is.EqualTo(1));
        Assert.That(c.UgcTermsAgreed, Is.False);
        Assert.That(lines, Is.EqualTo(new[] { ("reset 'OpenedUgcTerms'.", TalkKind.SystemNotice) }));
        Assert.That(unported, Is.Empty);
        Tab(c, step, 0);
        Tab(c, step, 3);
        Assert.That(boxes, Has.Count.EqualTo(2), "the terms box asks again");
        Assert.That(UserCommands.Empty.Execute("/" + UserCommands.ResetOpendUgcTerms, new UserCommands.Hooks()), Is.EqualTo(1),
            "1 without either dialog");
    }

    [Test, GameData]
    public void DecliningGoesBackToTheTabLeftAndAsksAgainNextTime()
    {
        var calls = new List<(string, object[])>();
        var (c, boxes, step) = WithTerms(1, calls: calls);
        Tab(c, step, 2);
        Tab(c, step, 3);
        Assert.That(c.Tab, Is.EqualTo(3));
        calls.Clear();
        Assert.That(boxes[0].Callback(1, boxes[0]), Is.True);
        Assert.That(calls.Where(x => x.Item1 == "changeTab").Select(x => Convert.ToInt32(x.Item2.Single())), Is.EqualTo(new[] { 2 }),
            "changeTab with the box's argument");
        Tab(c, step, 2);   // the movie's tab bar answers with onChangeTab
        Assert.That(c.UgcTermsAgreed, Is.False);
        Tab(c, step, 3);
        Assert.That(boxes, Has.Count.EqualTo(2));
    }

    [Test, GameData]
    public void TheGuideButtonsKeepTheBoxOpenAndChangeNothing()
    {
        var books = new List<int>();
        var calls = new List<(string, object[])>();
        var (c, boxes, step) = WithTerms(1, books, calls);
        Tab(c, step, 3);
        calls.Clear();
        Assert.That(boxes[0].Callback(2, boxes[0]), Is.False);
        Assert.That(calls.Select(x => x.Item1), Has.None.EqualTo("changeTab"));
        step();
        Assert.That(books, Is.EqualTo(new[] { 9 }));
        Assert.That((c.Tab, c.UgcTermsAgreed), Is.EqualTo((3, false)));
    }

    [Test, GameData]
    public void OtherRegionsAndTabsShowNoTerms()
    {
        foreach (int region in new[] { 0, 2, 3 })
        {
            var (c, boxes, step) = WithTerms(region);
            Tab(c, step, 3);
            Assert.That(boxes, Is.Empty, $"region {region}");
        }
        var (c1, boxes1, step1) = WithTerms(1);
        foreach (int tab in new[] { 1, 2, 4, 5, 0 }) Tab(c1, step1, tab);
        Assert.That(boxes1, Is.Empty);
    }
}
