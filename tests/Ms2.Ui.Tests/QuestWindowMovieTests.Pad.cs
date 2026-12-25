using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.Pad;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The quest journal used with the pad alone.</summary>
public partial class QuestWindowMovieTests
{
    static int RowWhere(QuestWindow w, Func<QuestLogNode, bool> which) => Enumerable.Range(0, w.RowCount).FirstOrDefault(i => which(w.Row(i)), -1);

    /// <summary>Chooses the first quest that is in progress and has a button.</summary>
    static bool ChooseQuestWith(Journal j, PadFocus f, string action)
    {
        for (int i = 0; i < j.Native.Window.RowCount; i++)
        {
            var w = j.Native.Window;
            var row = w.Row(i);
            if (row.Renderer != QuestWindowState.QuestRow || !row.Progress) continue;
            w.List.MoveTo(i);
            if (!f.StandOn((int)QuestSpot.Row, i)) continue;
            f.Act(PadAct.Confirm);
            Assert.That(w.Id, Is.EqualTo(row.Id));
            if (w.Actions.Any(a => a.Name == action)) return true;
        }
        return false;
    }

    [Test, GameData]
    public void ThePadReachesEveryPartOfTheNativeJournal([Values] bool chosen)
    {
        var j = Journal.Open(true, true);
        var f = PadWalk.On(j.Native);
        if (chosen) Assert.That(ChooseQuestWith(j, f, "gotoNpc"), Is.True);
        j.Native.Window.List.MoveTo(0);       // the way over the rows moves the list on
        PadWalk.ReachesAll(f);
        f.StandOn((int)QuestSpot.Settings, 0);
        f.Act(PadAct.Confirm);
        f.Tick(0, 0, 0, 0.016);
        Assert.That((j.Native.Window.SettingsOpen, f.At.Kind), Is.EqualTo((true, (int)QuestSpot.SettingBox)), "the open panel has the focus");
        PadWalk.ReachesAll(f);
        Assert.That(f.Act(PadAct.Cancel), Is.True);
        Assert.That(j.Native.Window.SettingsOpen, Is.False);
        Assert.That(f.Act(PadAct.Cancel), Is.False, "the next one is for the window");
    }

    /// <summary>The original gives a quest without a time limit up with the click alone.</summary>
    [Test, GameData]
    public void GivingAQuestUpIsAskedOnce()
    {
        var j = Journal.Open(true, true);
        var f = PadWalk.On(j.Native);
        Assert.That(ChooseQuestWith(j, f, "giveup"), Is.True);
        var w = j.Native.Window;
        if (j.C.GiveUpAsks((int)w.Id)) Assert.Ignore("the original asks for this one itself");
        int button = Enumerable.Range(0, w.Actions.Count).First(i => w.Actions[i].Name == "giveup");
        f.StandOn((int)QuestSpot.Action, button);
        uint quest = w.Id;
        j.Take();
        f.Act(PadAct.Confirm);
        Assert.That((f.Menu.Open, f.Menu.At, j.Take()), Is.EqualTo((true, 0, "")));
        f.Act(PadAct.Confirm);
        Assert.That((f.Menu.Open, j.Take()), Is.EqualTo((false, "")), "no");
        f.Act(PadAct.Confirm); f.Move(0, 1); f.Act(PadAct.Confirm);
        Assert.That(j.Take(), Is.EqualTo($"ongiveupquest({quest})"));
    }

    [Test, GameData]
    public void AQuestIsTrackedFromItsList()
    {
        var j = Journal.Open(true, true);
        j.CanAdd = true;
        var f = PadWalk.On(j.Native);
        var w = j.Native.Window;
        int row = RowWhere(w, n => QuestWindowState.CanCheck(n) && n.Regist == 0);
        Assert.That(row, Is.Not.Negative);
        uint quest = w.Row(row).Id;
        w.List.MoveTo(row);
        f.StandOn((int)QuestSpot.Row, row);
        j.Take();
        Assert.That(f.Act(PadAct.Menu), Is.True);
        f.Act(PadAct.Confirm);
        Assert.That(j.Take(), Does.Contain($"onregister({quest},true)"));
        Assert.That(w.Row(w.RowOf((int)quest)).Regist, Is.EqualTo(1));
    }

    [Test, GameData]
    public void TheShouldersGoThroughTheTabsAndTheTriggersThroughTheLists()
    {
        var j = Journal.Open(true, true);
        var f = PadWalk.On(j.Native);
        var w = j.Native.Window;
        int tab = w.Tab, list = w.SubTab;
        Assert.That(f.Act(PadAct.CategoryAfter), Is.True);
        Assert.That(w.SubTab, Is.EqualTo((list + 1) % w.SubTabs));
        for (int i = 0; i < w.Tabs; i++) f.Act(PadAct.TabAfter);
        Assert.That(w.Tab, Is.EqualTo(tab), "round");
        f.Act(PadAct.TabBefore);
        Assert.That(w.Tab, Is.EqualTo((tab + w.Tabs - 1) % w.Tabs));
        Assert.That(j.P.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void AFrameWithTheFocusOnTheJournalCostsNoMemory() => PadWalk.CostsNothing(PadWalk.On(Journal.Open(true, true).Native));
}
