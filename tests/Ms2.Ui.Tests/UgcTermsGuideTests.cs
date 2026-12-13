using System.Collections.Generic;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public class UgcTermsGuideTests
{
    static (UgcTermsGuide Guide, List<string> Log) Make()
    {
        var log = new List<string>();
        var svc = new WebBrowserService();
        svc.ServerEnter("http://m:1", "", "");
        var g = new UgcTermsGuide
        {
            StoryBookId = 7, DetailViewPage = "maview:/ugc",
            ExpandUrlPrefix = svc.ExpandUrlPrefix,
            OpenExternal = url => log.Add("web " + url),
            OpenBook = id => log.Add("book " + id),
            CloseBookIfShown = id => log.Add("close " + id),
        };
        return (g, log);
    }

    [Test]
    public void TheGuideButtonsOpenTheBookAndTheExpandedPageAndKeepTheBox()
    {
        var (g, log) = Make();
        Assert.That(g.Answer(2), Is.False);
        Assert.That(g.Answer(3), Is.False);
        Assert.That(log, Is.EqualTo(new[] { "book 7", "web http://m:1/ugc" }));
    }

    [Test]
    public void OtherAnswersCloseTheStoryBookAndTheBox()
    {
        var (g, log) = Make();
        Assert.That(g.Answer(0), Is.True);
        Assert.That(g.Answer(1), Is.True);
        Assert.That(log, Is.EqualTo(new[] { "close 7", "close 7" }));
    }

    [Test]
    public void TheTermsBoxSendsTheGuideButtonFlagsFromTheConstants()
    {
        var o = new MessageBoxData(0x1e).FillObj(false);
        Assert.That((o["boxType"], o["ugcAttention"], o["ugcInfringementCenter"]), Is.EqualTo(("ugcterms", 1, 1)), "Define defaults 1 and 1");
        Assert.That(new MessageBoxData(0x1b).FillObj(false).ContainsKey("ugcAttention"), Is.False, "only the ugcterms box");
    }
}
