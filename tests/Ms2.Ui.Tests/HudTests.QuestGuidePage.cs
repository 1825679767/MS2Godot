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
}
