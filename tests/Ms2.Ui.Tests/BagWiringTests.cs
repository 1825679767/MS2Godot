using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public class BagWiringTests
{
    /// <summary>Every event of the bag is wired once: a second <c>NoticeText +=</c> showed each notice twice.</summary>
    [Test]
    public void TheHudWiresEachBagEventOnce()
    {
        string body = HudSource.Body("HudScene.cs", " CreateInventoryController(");
        var wired = Regex.Matches(body, @"\bc\.(\w+) \+= ([\w.]+);").Select(m => m.Groups[1].Value + " += " + m.Groups[2].Value).ToList();
        Assert.That(wired, Does.Contain("NoticeText += SystemNoticeText"));
        Assert.That(wired, Is.Unique);
    }
}
