using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The string update events (GameEventUpdateStringCli::OnStart @0x140ce4a20, client/ms2/gameeventcli.cpp:798): <see cref="StringUpdates"/>
/// writes an event's rows over the tables the HUD reads. The end of an event keeps them (its vfunc_6 is empty), the end of the session
/// takes them out. The class is new, so these do not compile on the old code, which dropped the event.
/// </summary>
[DataFixture]
public class StringUpdatesTests
{
    static GameEventMessage Started(params UpdateStringEvent[] e) =>
        new(0, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false) { EventContexts = e.Cast<object>().ToList() };

    static GameEventMessage Ended(params int[] ids) => new(2, Array.Empty<ShutdownInteractObjectEvent>(), ids, false);

    // own tables: the shared ones are read by the tests beside these
    static GameTables Tables() => new(TestData.Packs(DataSets.Dir()), "en");

    const string Key = "s_systemmail_notify_remain_text";

    [Test, GameData]
    public void AnEventsRowsReplaceTheFilesUntilTheSessionEnds()
    {
        var t = Tables();
        int item = new[] { 20300327, 11400001, 15000001 }.First(id => t.Items.Get(id) != null);
        string common = t.Common(Key), tip = t.ItemDescription(item, "tooltipDescription");
        var s = new StringUpdates();
        s.Apply(Started(new UpdateStringEvent(1, $"""
            <ms2>
              <stringCommon><key id="{Key}" value="first\nsecond" /></stringCommon>
              <itemDescription><key id="{item}" tooltipDescription="A new text" /></itemDescription>
              <systemMailContent><mail id="77" sender="S" subject="T" content="C" /></systemMailContent>
            </ms2>
            """)));
        Assert.That(t.Common(Key), Is.EqualTo(common), "no HUD yet");
        s.Attach(t);
        void Updated(string when)
        {
            Assert.That(t.Common(Key), Is.EqualTo("first\nsecond"), when);
            Assert.That(t.ItemDescription(item, "tooltipDescription"), Is.EqualTo("A new text"), when);
            Assert.That(t.UpdatedMail(77)?.Subject, Is.EqualTo("T"), when);
        }
        Updated("attached");
        s.Apply(Ended(1));
        Updated("the end of the event leaves the rows");
        s.Attach(t);
        Updated("a second HUD");
        s.Clear();
        Assert.That(t.Common(Key), Is.EqualTo(common));
        Assert.That(t.ItemDescription(item, "tooltipDescription"), Is.EqualTo(tip));
        Assert.That(t.UpdatedMail(77), Is.Null);
    }

    [Test, GameData]
    public void ALaterEventReplacesOneRowAndABrokenOneNothing()
    {
        var t = Tables();
        var s = new StringUpdates();
        s.Attach(t);
        s.Apply(Started(new UpdateStringEvent(1, $"<a><stringCommon><key id=\"{Key}\" value=\"one\"/><key id=\"s_made_up\" value=\"kept\"/></stringCommon></a>")));
        s.Apply(Started(new UpdateStringEvent(2, $"<a><stringCommon><key id=\"{Key}\" value=\"two\"/></stringCommon></a>")));
        s.Apply(Started(new UpdateStringEvent(3, "<a><stringCommon>"), new UpdateStringEvent(4, "")));
        Assert.That((t.Common(Key), t.Common("s_made_up")), Is.EqualTo(("two", "kept")));
    }

    [Test, GameData]
    public void AnUpdatedMailIsUsedInsteadOfTheFiles()
    {
        var t = Tables();
        var texts = MailTexts.Empty();
        texts.Updated = t.UpdatedMail;
        Assert.That(texts.GetMail(77)?.Subject, Is.Not.EqualTo("T"));
        t.TakeStringUpdate("<a><systemMailContent><mail id=\"77\" sender=\"S\" subject=\"T\" content=\"C\"/></systemMailContent></a>");
        Assert.That(texts.GetMail(77)?.Subject, Is.EqualTo("T"));
    }
}
