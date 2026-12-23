using System.Text.RegularExpressions;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UITalkManager's queue of the dialogs the talk actions open (OpenOrQueueDialog @0x141b21ae0 and OpenPendingDialogs @0x141b21a30,
/// uitalkcinematic.cpp:1917-1942) and the dispatch table that feeds it (FUN_141b1eb90, :1121-1260).
/// </summary>
public class TalkDialogQueueTests
{
    sealed class Rig
    {
        public readonly TalkDialogQueue Queue = new();
        public bool Loaded;
        public readonly List<string> Opened = new();
        public readonly List<string> Events = new();
        public HashSet<string> Here = new(StringComparer.OrdinalIgnoreCase)
            { "JobChangeDialog", "GambleDialog", "ItemEnchantDialog", "ItemTreasureMapDialog", "ItemRemakeOptionDialog", "MaidDialog", "ManufactureDialog", "WeddingHallReservationDialog" };

        public Rig()
        {
            Queue.TalkLoaded = () => Loaded;
            Queue.Resolves = Here.Contains;
            Queue.Prepare = (d, a) => { Events.Add($"prepare {d} {a}"); return true; };
            Queue.Open = (d, a) => { Opened.Add($"{d}({a})"); Events.Add($"open {d} {a}"); };
        }
    }

    /// <summary>With the talk window not loaded the action lists its dialog and opens nothing; the window's load completes
    /// (OnLoadComplete :276-279) and OpenPendingDialogs opens each in the order added, then empties the list.</summary>
    [Test]
    public void DialogsOpenInTheOrderAddedAfterTheTalkWindowLoads()
    {
        var r = new Rig();
        Assert.That(r.Queue.Dispatch("ItemEnchantDialog", "ophelia"), Is.True);
        Assert.That(r.Queue.Dispatch("JobChangeDialog", "20"), Is.True);
        Assert.That(r.Queue.Dispatch("ItemTreasureMapDialog", "free"), Is.True);
        Assert.That(r.Opened, Is.Empty, "the window is not loaded: nothing opens");
        Assert.That(r.Queue.Pending, Is.EqualTo(new[] { "ItemEnchantDialog", "JobChangeDialog", "ItemTreasureMapDialog" }));
        r.Loaded = true;
        r.Queue.OpenPending();
        Assert.That(r.Opened, Is.EqualTo(new[] { "ItemEnchantDialog(ophelia)", "JobChangeDialog(20)", "ItemTreasureMapDialog(free)" }));
        Assert.That(r.Queue.Pending, Is.Empty, "RemoveAll");
        r.Queue.OpenPending();
        Assert.That(r.Opened, Has.Count.EqualTo(3), "a second flush opens nothing");
    }

    /// <summary>The window loaded: CUIService::OpenDialog at once, nothing listed.</summary>
    [Test]
    public void WithTheTalkWindowLoadedTheDialogOpensAtOnce()
    {
        var r = new Rig { Loaded = true };
        r.Queue.Dispatch("ItemRemakeOptionDialog", "");
        Assert.That(r.Opened, Is.EqualTo(new[] { "ItemRemakeOptionDialog()" }));
        Assert.That(r.Queue.Pending, Is.Empty);
    }

    /// <summary>There is no dedupe: a dialog named twice is listed twice and opened twice (the second open finds it open).</summary>
    [Test]
    public void ADialogNamedTwiceIsListedAndOpenedTwiceWithItsLatestArgument()
    {
        var r = new Rig();
        r.Queue.Dispatch("JobChangeDialog", "10");
        r.Queue.Dispatch("JobChangeDialog", "20");
        Assert.That(r.Queue.Pending, Is.EqualTo(new[] { "JobChangeDialog", "JobChangeDialog" }));
        r.Loaded = true;
        r.Queue.OpenPending();
        Assert.That(r.Opened, Is.EqualTo(new[] { "JobChangeDialog(20)", "JobChangeDialog(20)" }),
            "the job lives on the dialog, so both opens see the one set last");
    }

    /// <summary>Nothing else empties the list: the manager is a singleton, so the talk ending (the window no longer loaded) or the
    /// field changing (the HUD that opens the dialogs gone) leaves the dialogs listed for the next load.</summary>
    [Test]
    public void ATalkEndOrAFieldChangeLeavesTheListAsItIs()
    {
        var r = new Rig();
        r.Queue.Dispatch("ItemEnchantDialog", "ophelia");
        r.Loaded = true;
        r.Loaded = false;                                   // the talk ended before the window's load completed:
        Assert.That(r.Queue.Pending, Has.Count.EqualTo(1), "no call empties the list but OpenPendingDialogs");
        var open = r.Queue.Open;
        r.Queue.Open = null;                                // the field changed: the HUD is gone
        r.Loaded = true;
        r.Queue.OpenPending();
        Assert.That(r.Queue.Pending, Has.Count.EqualTo(1), "no HUD to open it: it stays listed");
        r.Queue.Open = open;                                // the next field's HUD, and the next talk's load
        r.Queue.OpenPending();
        Assert.That(r.Opened, Is.EqualTo(new[] { "ItemEnchantDialog(ophelia)" }));
        Assert.That(r.Queue.Pending, Is.Empty);
    }

    /// <summary>The dialog is found by name first (Unk_GaGetUIByName): a name nothing has is dropped before the list.</summary>
    [Test]
    public void ADialogNobodyHasIsDroppedBeforeTheList()
    {
        var r = new Rig();
        r.Queue.Dispatch("NoSuchDialog", "");
        Assert.That(r.Queue.Pending, Is.Empty);
        Assert.That(r.Events, Is.Empty.Or.All.StartWith("prepare"), "nothing opened");
        Assert.That(r.Opened, Is.Empty);
    }

    /// <summary>The action's own state is set first (the job, the enchant mode, the map argument), then the dialog is opened or
    /// listed; an action that ends early (a job without a row) lists nothing.</summary>
    [Test]
    public void TheActionsStateComesBeforeTheOpenAndARefusalListsNothing()
    {
        var r = new Rig { Loaded = true };
        r.Queue.Dispatch("ItemEnchantDialog", "ophelia");
        Assert.That(r.Events, Is.EqualTo(new[] { "prepare ItemEnchantDialog ophelia", "open ItemEnchantDialog ophelia" }));
        r.Events.Clear();
        r.Queue.Prepare = (_, _) => false;                  // FUN_141b1eb90 returns: no JobData row
        r.Loaded = false;
        r.Queue.Dispatch("JobChangeDialog", "12345");
        Assert.That(r.Queue.Pending, Is.Empty);
        Assert.That(r.Opened, Has.Count.EqualTo(1));
    }

    /// <summary>The whole table: the client's fifteen action names, what each is and whether this port runs it.</summary>
    [Test]
    public void TheDispatchTableListsEveryClientActionWithItsRoute()
    {
        var names = TalkDialogQueue.Actions.Select(a => a.Name).ToList();
        Assert.That(names, Is.EqualTo(new[]
        {
            "JobChangeDialog", "RouletteDialog", "OpenGambleDialog", "StartGambleDialog", "CloseGambleDialog", "OpenMaidDialog",
            "CloseMaidDialog", "OpenManufactureDialog", "CloseManufactureDialog", "BeautyShopDialog", "BeautyStyleDialog",
            "ItemEnchantDialog", "AttendGiftDialog", "ItemTreasureMapDialog", "WeddingHallReservationDialog",
        }), "uitalkcinematic.cpp:1123-1229 in its order");
        Assert.That(TalkDialogQueue.Actions.Count(a => a.Route == TalkActionRoute.Queued), Is.EqualTo(7));
        Assert.That(TalkDialogQueue.Actions.Where(a => a.Ported).Select(a => a.Name),
            Is.EquivalentTo(new[] { "JobChangeDialog", "RouletteDialog", "OpenGambleDialog", "StartGambleDialog", "CloseGambleDialog", "OpenMaidDialog", "CloseMaidDialog",
                "OpenManufactureDialog", "CloseManufactureDialog", "BeautyShopDialog", "BeautyStyleDialog", "ItemEnchantDialog", "AttendGiftDialog", "ItemTreasureMapDialog", "WeddingHallReservationDialog" }));
        Assert.That(TalkDialogQueue.Actions.All(a => a.Cite.StartsWith("uitalkcinematic.cpp:")));
        Assert.That(TalkDialogQueue.IsListed("jobchangedialog"), Is.True, "CompareNoCase");
        Assert.That(TalkDialogQueue.IsListed("ItemRemakeOptionDialog"), Is.False, "the last branch queues a name the table does not list");
    }

    /// <summary>No action of the table opens a dialog outside the queue: each ported queued one (and the table's last branch)
    /// lists its dialog while the window loads; the others the queue does not take (the beauty sub scene messages, the sends,
    /// the closes, the direct open) are left to their own handlers or not ported, and never reach the open hook.</summary>
    [Test]
    public void NoActionOpensADialogOutsideTheQueue()
    {
        foreach (var a in TalkDialogQueue.Actions)
        {
            var r = new Rig();
            bool taken = r.Queue.Dispatch(a.Name, "1");
            Assert.That(r.Opened, Is.Empty, a.Name + ": nothing opens while the window loads");
            Assert.That(taken, Is.EqualTo(a.Route == TalkActionRoute.Queued && a.Ported), a.Name + ": the queue takes the ported queued actions");
            Assert.That(r.Queue.Pending.Count, Is.EqualTo(taken ? 1 : 0), a.Name);
        }
        var last = new Rig();
        Assert.That(last.Queue.Dispatch("ItemRemakeOptionDialog", ""), Is.True, "the table's last branch");
        Assert.That(last.Opened, Is.Empty);
        Assert.That(last.Queue.Pending, Is.EqualTo(new[] { "ItemRemakeOptionDialog" }));
    }

    /// <summary>The HUD opens these four dialogs only from its queue hook (and the enchant's two direct ways below, which the
    /// client does not take through a talk action): a call anywhere else would open one while the window loads.</summary>
    [Test]
    public void TheHudOpensTheTalkDialogsOnlyThroughTheQueueHook()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MS2Godot.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null);
        var calls = new Dictionary<string, List<string>>();
        foreach (string file in Directory.GetFiles(Path.Combine(dir.FullName, "game", "ui"), "HudScene*.cs"))
        {
            string text = File.ReadAllText(file);
            foreach (Match m in Regex.Matches(text, @"(?<!void )\b(OpenJobChangeDialog|OpenTreasureMapDialog|OpenItemRemake|OpenItemEnchant)\("))
                (calls.TryGetValue(m.Groups[1].Value, out var l) ? l : calls[m.Groups[1].Value] = new()).Add(Path.GetFileName(file));
        }
        Assert.That(calls["OpenJobChangeDialog"], Is.EqualTo(new[] { "HudScene.TalkDialogs.cs" }));
        Assert.That(calls["OpenTreasureMapDialog"], Is.EqualTo(new[] { "HudScene.TalkDialogs.cs" }));
        // the bag's Change Attributes button (MyPC::FUN_141528970, mypc.cpp:2697-2716) begins the talk and opens the window
        // through the talk action too (FUN_141b1eb90("ItemRemakeOptionDialog")), so the queue hook is its only open
        Assert.That(calls["OpenItemRemake"], Is.EqualTo(new[] { "HudScene.TalkDialogs.cs" }));
        Assert.That(calls["OpenItemEnchant"], Is.EquivalentTo(new[] { "HudScene.TalkDialogs.cs", "HudScene.cs", "HudScene.LiveEnchant.cs" }),
            "the bag's own button and the live check's scripted open, not talk actions");
    }
}
