using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The friends window's rules (<see cref="CommunityModel"/>), which both of its forms share, and what a tap on each part of the
/// page for fingers (<see cref="PhoneCommunityWindow"/>) reports.</summary>
[TestFixture]
public class PhoneCommunityWindowTests
{
    static CommunityRow Row(string id, string name, bool offline = false, bool waiting = false, bool home = false) =>
        new() { Id = id, Name = name, Info = "Lv.50", State = offline ? "away" : "here", Offline = offline, Waiting = waiting, HomeOpen = home };

    sealed class Win
    {
        public readonly PhoneCommunityWindow W;
        public readonly List<string> Sent = new();
        public double Now;
        public CommunityModel Model => W.Model;

        public Win(int tab, params CommunityRow[] rows) : this(true, null, 1, tab, rows) { }

        public Win(bool homeTab, PhoneScreen? screen, double text, int tab, params CommunityRow[] rows)
        {
            W = new PhoneCommunityWindow(new PhoneKit(new PhoneMetrics(screen ?? PhonePartsTests.Phone, PhoneCommunityWindow.LayoutWidth, text), new PhonePartsTests.Letters()), homeTab) { Clock = () => Now };
            Model.Report = (name, args) => Sent.Add(name + "(" + string.Join(",", args) + ")");
            W.CloseAsked = () => Sent.Add("close");
            W.MenuAsked = (row, _, _) => Sent.Add("menu " + Model.Rows[row].Id);
            W.Start();
            Model.SelectTab(tab);
            Model.SetRows(rows);
            Sent.Clear();
        }

        (double X, double Y) At(PhoneArea area, string name)
        {
            W.Settle();
            var p = area.Find(name);
            Assert.That(p, Is.Not.Null, name + " is there");
            var b = area.Parts.Contains(p) ? p.Box : p.Box.Moved(area.List.View.X, area.List.View.Y - area.List.Scroll.Offset);
            return (b.X + b.W / 2.0, b.Y + b.H / 2.0);
        }

        public void Tap(PhoneArea area, string name, int times = 1, Action between = null)
        {
            var (x, y) = At(area, name);
            for (int i = 0; i < times; i++)
            {
                W.MouseDown(x, y);
                between?.Invoke();
                W.Settle();
                W.MouseUp(x, y, false);
                Now += 0.05;
            }
            Now++;       // a second tap this soon after it would count for nothing
        }
        public void Row(string id) => Tap(W.List, "row " + id);
        public void Button(string name, int times = 1, Action between = null) => Tap(W.Detail, name, times, between);
        public bool Has(string name) { W.Settle(); return W.Detail.Find(name) != null; }
        public string Take() { string s = string.Join(" ", Sent); Sent.Clear(); return s; }
    }

    [Test]
    public void FriendsWhoAreHereComeFirstAndThoseWhoHaveNotAnsweredLast()
    {
        var c = new Win(CommunityModel.Friends, Row("1", "Zed"), Row("2", "bea", offline: true), Row("3", "Asked", waiting: true), Row("4", "ann"), Row("5", "Abe", offline: true));
        string Order() => string.Join(",", c.Model.Rows.Select(r => r.Name));
        Assert.That(Order(), Is.EqualTo("ann,Zed,Abe,bea,Asked"));
        c.Row("4");
        c.Model.UpdateRow(Row("4", "ann", offline: true));
        Assert.That(Order(), Is.EqualTo("Zed,Abe,ann,bea,Asked"), "one who leaves moves to those who are away");
        Assert.That(c.Model.Rows[c.W.Chosen].Id, Is.EqualTo("4"), "and stays the chosen one");
        c.Model.RemoveRow("4");
        Assert.That(c.W.Chosen, Is.EqualTo(-1), "a friend who is gone from the list is not chosen any more");
        Assert.That(c.Has("whisper"), Is.False);
    }

    [Test]
    public void TheButtonsOfAFriendReportTheFriend()
    {
        var c = new Win(CommunityModel.Friends, Row("1", "Ann", home: true), Row("2", "Bea", offline: true));
        c.Row("1");
        Assert.That(c.Take(), Is.Empty, "choosing a friend sends nothing");
        c.Button("whisper");
        Assert.That(c.Take(), Is.EqualTo("OnWhisper(1)"));
        c.Button("visit");
        Assert.That(c.Take(), Is.EqualTo("onHomeVisit(1)"));
        c.Button("more");
        Assert.That(c.Take(), Is.EqualTo("menu 1"));
        c.Row("2");
        c.Button("whisper");
        Assert.That(c.Take(), Is.Empty, "nobody whispers to a friend who is away");
        c.Tap(c.W.List, "add");
        Assert.That(c.Take(), Is.EqualTo("OnAddBuddy()"));
    }

    [TestCase("accept", "OnAcceptBuddy")]
    [TestCase("decline", "OnDeclineBuddy")]
    public void ARequestIsAnsweredOnce(string button, string report)
    {
        var c = new Win(CommunityModel.Requests, Row("1", "Ann"), Row("2", "Bea"));
        c.Row("1");
        c.Button(button, times: 2);
        c.Button("accept");
        c.Button("decline");
        Assert.That(c.Take(), Is.EqualTo(report + "(1)"), "a double tap and the other button beside it send nothing more");
        c.Row("2");
        c.Button("accept");
        Assert.That(c.Take(), Is.EqualTo("OnAcceptBuddy(2)"), "the next request does not wait for the first one's answer");
        c.Model.Advance(CommunityModel.AnswerSeconds + 0.1);
        Assert.That(c.Model.Counting, Is.False);
        c.Row("1");
        c.Button(button);
        Assert.That(c.Take(), Is.EqualTo(report + "(1)"), "without an answer it can be sent again");
        c.Model.RemoveRow("1");
        c.Model.Advance(CommunityModel.AnswerSeconds + 0.1);
        Assert.That((c.Has("accept"), c.Model.RowCount), Is.EqualTo((false, 1)), "the answer that comes late takes the request away");
    }

    /// <summary>Another tab, a list that comes anew and a row that changes are no answer.</summary>
    [Test]
    public void AnAnswerOnItsWayOutlivesTheTabAndTheList()
    {
        var c = new Win(CommunityModel.Requests, Row("1", "Ann"));
        c.Row("1");
        c.Button("accept");
        c.Model.SelectTab(CommunityModel.Friends);
        c.Model.SelectTab(CommunityModel.Requests);
        c.Model.SetRows(new[] { Row("1", "Ann") });
        c.Model.UpdateRow(Row("1", "Ann", offline: true));
        c.Take();
        c.Row("1");
        c.Button("accept");
        c.Button("decline");
        Assert.That(c.Take(), Is.Empty);
        c.Model.Advance(CommunityModel.AnswerSeconds + 0.1);
        c.Button("accept");
        Assert.That(c.Take(), Is.EqualTo("OnAcceptBuddy(1)"));
    }

    [Test]
    public void AnOwnRequestIsTakenBackOnce()
    {
        var c = new Win(CommunityModel.Friends, Row("1", "Ann", waiting: true));
        c.Row("1");
        c.Button("cancel", times: 2);
        c.Button("cancel");
        Assert.That(c.Take(), Is.EqualTo("OnCancelBuddy(1)"));
    }

    /// <summary>A list that changes under the finger never hands the tap to another player.</summary>
    [Test]
    public void ATapMeansThePlayerItBeganOn()
    {
        var c = new Win(CommunityModel.Requests, Row("1", "Ann"), Row("2", "Bea"));
        c.Row("1");
        c.Button("accept", between: () => { c.Model.RemoveRow("1"); c.W.Choose("2"); });
        Assert.That(c.Take(), Is.Empty);
        c = new Win(CommunityModel.Requests, Row("2", "Bea"), Row("3", "Cleo"));
        c.Tap(c.W.List, "row 2", between: () => c.Model.AddRow(Row("1", "Ann")));
        Assert.That(c.W.Chosen, Is.EqualTo(-1), "the row that slid under the finger is not chosen");
    }

    [Test]
    public void TheTabsAskForTheirListsOnce()
    {
        var c = new Win(CommunityModel.Friends, Row("1", "Ann"));
        c.Row("1");
        c.Tap(c.W.Tabs, "tab 3");
        Assert.That(c.Take(), Is.EqualTo("OnChangeTab(3)"));
        Assert.That((c.Model.RowCount, c.W.Chosen), Is.EqualTo((0, -1)), "the last tab's players are gone at once");
        c.Tap(c.W.Tabs, "tab 3");
        Assert.That(c.Take(), Is.Empty, "the open tab stays as it is");
        c.Tap(c.W.List, "add");
        Assert.That(c.Take(), Is.EqualTo("OnAddBan()"));
        c.Tap(c.W.Tabs, "tab 2");
        c.W.Settle();
        Assert.That(c.W.List.Find("add"), Is.Null, "nobody is added to the requests");
    }

    [Test]
    public void OnlyTheKoreanGameHasTheTabOfBlockedHomes()
    {
        foreach (bool homes in new[] { true, false })
        {
            var c = new Win(homes, null, 1, CommunityModel.Friends);
            c.W.Settle();
            Assert.That(c.W.Tabs.Find("tab 4") != null, Is.EqualTo(homes));
        }
    }

    [Test]
    public void TheWayBackClosesThePage()
    {
        var c = new Win(CommunityModel.Friends, Row("1", "Ann"));
        c.Row("1");
        c.W.Back();
        Assert.That(c.Take(), Is.EqualTo("close"));
    }

    /// <summary>A long list makes the rows in sight only.</summary>
    [Test]
    public void AHundredFriendsMakeAScreenfulOfRows()
    {
        var c = new Win(CommunityModel.Friends, Enumerable.Range(0, 100).Select(i => Row("" + (i + 1), $"Friend{i:000}")).ToArray());
        c.W.Settle();
        int made = Enumerable.Range(1, 100).Count(i => c.W.List.Find("row " + i) != null);
        Assert.That(made, Is.InRange(4, 20));
        Assert.That(c.W.Counting, Is.False, "nothing runs while nothing changes");
    }
}
