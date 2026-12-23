using System.Collections.Generic;
using System.Xml.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class HudTests
{
    /// <summary>
    /// UIQuestGuideDialog::vfunc_67 (@0x141aa9cb0, uiquesteventlistener.cpp:367-372) saves m_pageIndex keyed by character id
    /// (DAT_143ab2828), and OnLoadComplete (@0x141aa9f60, :398-399) restores it after a field move or dialog reload while
    /// keeping different characters' pages separate.
    /// </summary>
    [Test, GameData]
    public void QuestGuideSavesAndRestoresPageIndexPerCharacterAcrossFieldMoves()
    {
        var model = Model();
        var t = new QuestTable("KR", _ => true) { Common = k => k == "s_quest_name_with_level" ? "{0} (Lv. {1})" : "" };
        t.AddQuests(XDocument.Parse(@"<ms2>
            <quest id=""1""><basic questType=""0"" standardLevel=""1"" /><condition type=""npc"" code=""7"" value=""1"" /></quest>
            <quest id=""2""><basic questType=""0"" standardLevel=""2"" /><condition type=""npc"" code=""7"" value=""1"" /></quest>
            <quest id=""3""><basic questType=""0"" standardLevel=""3"" /><condition type=""npc"" code=""7"" value=""1"" /></quest>
            <quest id=""4""><basic questType=""0"" standardLevel=""4"" /><condition type=""npc"" code=""7"" value=""1"" /></quest>
            <quest id=""5""><basic questType=""0"" standardLevel=""5"" /><condition type=""npc"" code=""7"" value=""1"" /></quest>
            <quest id=""6""><basic questType=""0"" standardLevel=""6"" /><condition type=""npc"" code=""7"" value=""1"" /></quest></ms2>"));
        t.BuildIndexes();
        t.AddDescriptions(XDocument.Parse(@"<ms2>
            <quest questID=""1"" name=""Q1"" /><quest questID=""2"" name=""Q2"" /><quest questID=""3"" name=""Q3"" />
            <quest questID=""4"" name=""Q4"" /><quest questID=""5"" name=""Q5"" /><quest questID=""6"" name=""Q6"" /></ms2>"));
        var state = new ChangingQuests();
        for (int i = 1; i <= 6; i++) state.Set(new QuestRecord(i, 1, i * 100, 0, 1, false, false, new long[] { 0 }));

        var savedPages = new Dictionary<long, int>();
        QuestGuideController Make(long charId) => new()
        {
            Table = t,
            State = state,
            CharacterId = () => charId,
            SavedPages = savedPages,
        };

        static int PageIndex(UiHost host) => (int)Rt.ToInt32(host.Get(host.Entity, "m_pageIndex"));
        static string PageLabel(UiHost host) => Rt.ToString(host.Get(host.Get(host.Get(host.Entity, "m_pageBar"), "page"), "text"));
        static int RowCount(UiHost host) => ((AsContainer)host.Get(host.Entity, "m_dragContainer")).Children.Count;

        // Character A starts on page 0 (4 quests), advances to page 1 (2 quests)
        var cA = Make(1001);
        var hA = Load(cA, model);
        Assert.That((PageIndex(hA), PageLabel(hA), RowCount(hA)), Is.EqualTo((0, "1", 4)));
        hA.Invoke("onClickNextPage", (object)null);
        Assert.That((PageIndex(hA), PageLabel(hA), RowCount(hA)), Is.EqualTo((1, "2", 2)));

        // In-place field move (FieldEntered + Tick) keeps page 1
        cA.FieldEntered();
        cA.Tick();
        Assert.That((PageIndex(hA), PageLabel(hA), RowCount(hA)), Is.EqualTo((1, "2", 2)), "in-place field move preserves page");

        // Close and reload (client field transition / scene reload) restores page 1 for character A
        cA.Close();
        Assert.That(savedPages[1001], Is.EqualTo(1));
        var cA2 = Make(1001);
        var hA2 = Load(cA2, model);
        Assert.That((PageIndex(hA2), PageLabel(hA2), RowCount(hA2)), Is.EqualTo((1, "2", 2)), "reopen after field move restores page 2");
        Assert.That(hA2.RT.Errors, Is.Empty);

        // Teardown after LiveSession clears entry (CharacterId() == 0 on HudScene._ExitTree) still saves under the loaded character id
        long liveCharId = 3003;
        var cC = new QuestGuideController { Table = t, State = state, CharacterId = () => liveCharId, SavedPages = savedPages };
        var hC = Load(cC, model);
        hC.Invoke("onClickNextPage", (object)null);
        Assert.That(PageIndex(hC), Is.EqualTo(1));
        liveCharId = 0;
        cC.SavePageIndex();
        Assert.That(savedPages[3003], Is.EqualTo(1), "saves under the loaded character id when session entry is already cleared");
        liveCharId = 3003;
        var cC2 = new QuestGuideController { Table = t, State = state, CharacterId = () => liveCharId, SavedPages = savedPages };
        var hC2 = Load(cC2, model);
        Assert.That((PageIndex(hC2), PageLabel(hC2)), Is.EqualTo((1, "2")), "re-entering same character restores saved page");

        // Character B starts on page 0 without overwriting character A's saved page
        var cB = Make(2002);
        var hB = Load(cB, model);
        Assert.That((PageIndex(hB), PageLabel(hB), RowCount(hB)), Is.EqualTo((0, "1", 4)), "another character starts on page 1");
        cB.Close();
        Assert.That(savedPages[1001], Is.EqualTo(1), "character A keeps its saved page");
        Assert.That(savedPages[2002], Is.EqualTo(0), "character B saves its own page");
    }

    /// <summary>A page of fewer quests, for a place with less room: the rest are on the next pages, every quest is still there, and
    /// taking the limit off gives the client's page back.</summary>
    [Test, GameData]
    public void QuestGuideShowsFewerRowsWhereThereIsLessRoomAndAllOfThemAgainAfter()
    {
        var t = new QuestTable("KR", _ => true) { Common = k => k == "s_quest_name_with_level" ? "{0} (Lv. {1})" : "" };
        var state = new ChangingQuests();
        var quests = new XElement("ms2");
        var names = new XElement("ms2");
        for (int i = 1; i <= 6; i++)
        {
            quests.Add(XElement.Parse($@"<quest id=""{i}""><basic questType=""0"" standardLevel=""{i}"" /><condition type=""npc"" code=""7"" value=""1"" /></quest>"));
            names.Add(XElement.Parse($@"<quest questID=""{i}"" name=""{(i == 3 ? "A title that is long enough for a second line of the guide" : $"Q{i}")}"" />"));
            state.Set(new QuestRecord(i, 1, i * 100, 0, 1, false, false, new long[] { 0 }));
        }
        t.AddQuests(new XDocument(quests));
        t.BuildIndexes();
        t.AddDescriptions(new XDocument(names));
        var c = new QuestGuideController { Table = t, State = state, CharacterId = () => 1001, SavedPages = new Dictionary<long, int>() };
        var h = Load(c, Model());
        int Rows() => ((AsContainer)h.Get(h.Entity, "m_dragContainer")).Children.Count;

        Assert.That((Rows(), c.ListedRows), Is.EqualTo((4, 4)));
        float top = c.ListTop;
        c.SetPageRows(2);
        Assert.That((Rows(), c.ListedRows, c.ListTop), Is.EqualTo((2, 4, top)), "what a full page takes does not follow the limit");
        for (int page = 1; page <= 2; page++)
        {
            h.Invoke("onClickNextPage", (object)null);
            Assert.That(Rows(), Is.EqualTo(2), $"page {page + 1}");
        }
        int Page() => Rt.ToInt32(h.Get(h.Entity, "m_pageIndex"));
        c.SetPageRows(0);
        Assert.That((Rows(), Page()), Is.EqualTo((1, 4)), "never none, and the page's first quest stays");
        c.SetPageRows(QuestGuideController.AllRows);
        Assert.That((Rows(), Page()), Is.EqualTo((2, 1)));
        h.Invoke("onClickPrevPage", (object)null);
        Assert.That((Rows(), Page()), Is.EqualTo((4, 0)));
        Assert.That(h.RT.Errors, Is.Empty);

        // the room a page needs is that of its tallest quests, also of those on another page
        var list = (AsContainer)h.Get(h.Entity, "m_dragContainer");
        double Row(int i) => list.Children[i + 1].y - list.Children[i].y;
        Assert.That(Row(2), Is.GreaterThan(Row(0) + 10), "the third title has two lines");
        Assert.That(c.ListHeight(1), Is.EqualTo(Row(2)).Within(.1));
        Assert.That(c.ListHeight(4), Is.EqualTo(Row(2) + 3 * Row(0)).Within(.1));
        c.SetPageRoom(c.ListHeight(2));
        Assert.That(Rows(), Is.EqualTo(2));
        c.SetPageRoom(c.ListHeight(2) - 1f);
        Assert.That(Rows(), Is.EqualTo(1));
        c.SetPageRoom(0f);
        Assert.That(Rows(), Is.EqualTo(1));
        c.SetPageRoom(c.ListHeight(4));
        Assert.That((Rows(), Page()), Is.EqualTo((4, 0)));

        // the saved page is the client's, whatever the limit
        h.Invoke("onClickNextPage", (object)null);
        c.SetPageRows(2);
        Assert.That(Page(), Is.EqualTo(2));
        c.Close();
        Assert.That(c.SavedPages[1001], Is.EqualTo(1));
    }

    /// <summary>The touch controls on and off again, or a save in between, leave the page the player had: three quests a page do not
    /// divide the client's four. A page the player turned to counts by its first quest.</summary>
    [Test, GameData]
    public void QuestGuideGivesThePageBackAfterAnyLimit([Values(1, 2, 3)] int rows)
    {
        var t = new QuestTable("KR", _ => true) { Common = k => k == "s_quest_name_with_level" ? "{0} (Lv. {1})" : "" };
        var state = new ChangingQuests();
        var quests = new XElement("ms2");
        for (int i = 1; i <= 11; i++)
        {
            quests.Add(XElement.Parse($@"<quest id=""{i}""><basic questType=""0"" standardLevel=""{i}"" /><condition type=""npc"" code=""7"" value=""1"" /></quest>"));
            state.Set(new QuestRecord(i, 1, i * 100, 0, 1, false, false, new long[] { 0 }));
        }
        t.AddQuests(new XDocument(quests));
        t.BuildIndexes();
        for (int saved = 0; saved <= 2; saved++)
        {
            var c = new QuestGuideController { Table = t, State = state, CharacterId = () => 1001, SavedPages = new Dictionary<long, int> { [1001] = saved } };
            var h = Load(c, Model());
            int Page() => Rt.ToInt32(h.Get(h.Entity, "m_pageIndex"));
            Assert.That(Page(), Is.EqualTo(saved));
            c.SetPageRows(rows);
            c.SavePageIndex();
            Assert.That(c.SavedPages[1001], Is.EqualTo(saved), "saved under the limit");
            c.FieldEntered();
            c.Tick();
            c.SetPageRows(rows == 1 ? 2 : 1);       // the room changed
            c.SavePageIndex();
            Assert.That(c.SavedPages[1001], Is.EqualTo(saved), "saved under another limit");
            c.SetPageRows(QuestGuideController.AllRows);
            Assert.That(Page(), Is.EqualTo(saved), "the limit is off");
            if (saved != 0) continue;
            c.SetPageRows(rows);
            for (int i = 0; i < 3; i++) h.Invoke("onClickNextPage", (object)null);
            c.SetPageRows(QuestGuideController.AllRows);
            Assert.That(Page(), Is.EqualTo(3 * rows / 4), "the page with the quest the player went to");
        }
    }
}
