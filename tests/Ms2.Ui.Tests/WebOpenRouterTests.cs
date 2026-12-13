using System.Collections.Generic;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public class WebOpenRouterTests
{
    static (WebOpenRouter Router, List<string> Log, HashSet<int> Features) Make(bool rankingDialog = true)
    {
        var log = new List<string>();
        var features = new HashSet<int>();
        var svc = new WebBrowserService();
        svc.ServerEnter("http://m:1", "", "");
        var r = new WebOpenRouter
        {
            FeatureEnabled = features.Contains,
            ExpandUrlPrefix = svc.ExpandUrlPrefix,
            OpenRankingByUrl = url => { log.Add("rank " + url); return rankingDialog; },
            Navigate = url => log.Add("nav " + url),
            OpenExternal = url => log.Add("ext " + url),
            ScheduleTick = () => log.Add("tick"),
        };
        return (r, log, features);
    }

    [Test]
    public void TypeOneOpensTheRankingDialogWithTheRawAddressElseTheMaviewPage()
    {
        var (r, log, f) = Make();
        r.Handle(1, "maview:/rank/x");
        Assert.That(log, Is.Empty, "no feature, nothing opens");
        f.Add(WebOpenRouter.MaviewFeature);
        r.Handle(1, "maview:/rank/x");
        f.Add(WebOpenRouter.RankingFeature);
        r.Handle(1, "maview:/rank/x");
        Assert.That(log, Is.EqualTo(new[] { "nav http://m:1/rank/x", "rank maview:/rank/x" }));

        var (r2, log2, f2) = Make(rankingDialog: false);
        f2.Add(WebOpenRouter.RankingFeature); f2.Add(WebOpenRouter.MaviewFeature);
        r2.Handle(1, "maview:/rank/x");
        Assert.That(log2, Is.EqualTo(new[] { "rank maview:/rank/x", "nav http://m:1/rank/x" }), "no dialog falls through to the page");
    }

    [Test]
    public void TypeZeroOpensTheLastExpandedAddressExternallyOnTheNextTick()
    {
        var (r, log, _) = Make();
        r.Handle(0, "maview:/a");
        r.Handle(0, "maview:/b");
        Assert.That(r.PendingExternal, Is.EqualTo("http://m:1/b"));
        r.Tick();
        r.Tick();
        Assert.That(log, Is.EqualTo(new[] { "tick", "tick", "ext http://m:1/b" }));
        Assert.That(r.PendingExternal, Is.Empty);
    }

    [Test]
    public void TypeTwoNeedsTheAdventureBarFeatureAndOtherTypesDoNothing()
    {
        var (r, log, f) = Make();
        f.Add(WebOpenRouter.MaviewFeature); f.Add(WebOpenRouter.RankingFeature);
        r.Handle(2, "maview:/adv");
        r.Handle(3, "maview:/adv");
        Assert.That(log, Is.Empty);
        f.Add(WebOpenRouter.AdventureBarFeature);
        r.Handle(2, "maview:/adv");
        Assert.That(log, Is.EqualTo(new[] { "nav http://m:1/adv" }));
    }
}
