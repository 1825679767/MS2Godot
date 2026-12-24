using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>Every kind of link a chat line can carry reaches the controller under the name and with the fields it answers.</summary>
public class ChatLinksTests
{
    sealed class Asked : UiController
    {
        public string Line;
        public readonly Dictionary<string, object> Tooltip = [];
        public override string Movie => "none";
        protected override string EntityMethod => "setData";
        public override IDictionary<string, object> GetUserData(string name, object[] args)
        {
            Line = name + "(" + string.Join("|", args) + ")";
            return name is "getTooltip" or "getAchieve" ? Tooltip : null;
        }
    }

    [TestCase("itemTooltip,77,3", "getTooltip(77)", true)]
    [TestCase("achieveTooltip,23000001,4,2,text,date", "getAchieve(23000001|2|text|date)", true)]
    [TestCase("userSelect,Name,5,6", "menu(Name|5|6|120|340)", false)]
    [TestCase("moveToHome,Name,5,6", "moveToHome(Name|5|6)", false)]
    [TestCase("moveToWeddingHall,9,1,2,A,B", "moveToWeddingHall(9|1|2|A|B)", false)]
    [TestCase("joinUGCEvent,Name,5,6,100,20,3", "joinUGCEvent(Name|5|6|100|20|3)", false)]
    [TestCase("billDialog,12", "billDialog(12)", false)]
    [TestCase("searchFromMeratmarket,key,1,text,8", "searchFromMeratmarket(key|1|text|8)", false)]
    [TestCase("itemSelect,HongBao,31", "itemSelect(itemSelect,HongBao,31)", false)]
    [TestCase("dungeonParty,1,2", "hyperLinkLeft(dungeonParty,1,2)", false)]
    public void ALinkAsksTheController(string link, string asked, bool opensTooltip)
    {
        var chat = new Asked();
        object got = ChatLinks.Follow(chat, link, 120, 340);
        Assert.That(chat.Line, Is.EqualTo(asked));
        Assert.That(got, opensTooltip ? Is.SameAs(chat.Tooltip) : Is.Null);
    }

    [Test]
    public void AShortLinkGivesEmptyFields()
    {
        var chat = new Asked();
        ChatLinks.Follow(chat, "moveToHome,Name", 0, 0);
        Assert.That(chat.Line, Is.EqualTo("moveToHome(Name||)"));
    }

    [Test]
    public void NoLinkAsksNothing()
    {
        var chat = new Asked();
        Assert.That(ChatLinks.Follow(chat, null, 0, 0), Is.Null);
        Assert.That(ChatLinks.Follow(chat, "", 0, 0), Is.Null);
        Assert.That(chat.Line, Is.Null);
    }

    [TestCase("itemTooltip,77,3", true, "itemPreview(77)")]
    [TestCase("itemTooltip,77", true, "itemPreview(77)")]
    [TestCase("userSelect,Name,5,6", false, null)]
    [TestCase(null, false, null)]
    public void ARightClickShowsAnItemOnly(string link, bool shown, string asked)
    {
        var chat = new Asked();
        Assert.That(ChatLinks.Show(chat, link), Is.EqualTo(shown));
        Assert.That(chat.Line, Is.EqualTo(asked));
    }
}
