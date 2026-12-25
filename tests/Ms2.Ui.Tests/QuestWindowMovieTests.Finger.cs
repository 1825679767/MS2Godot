using Ms2.Ui.Hud;
using Ms2.Ui.Touch;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class QuestWindowMovieTests
{
    /// <summary>What a finger finds in the native journal: the rows and the links with the list they move, the slots, the bars'
    /// handles, and the button that gives a quest up only when it is hit itself.</summary>
    [Test, GameData]
    public void AFingerFindsTheNativeJournalsParts()
    {
        var j = Journal.Open(native: true, factions: false);
        var n = j.Native;
        var w = n.Window;
        WindowLook At(double x, double y) { var (sx, sy) = n.Entity.LocalToGlobal(x, y); return n.Look(sx, sy); }
        var seen = new Dictionary<QuestHit, WindowLook>();
        void Sweep()
        {
            seen.Clear();
            for (int y = 2; y < 720; y += 4)
                for (int x = 2; x < 1040; x += 4) seen.TryAdd(w.HitTest(x, y), At(x, y));
        }

        w.TextHeight = (story, _) => story ? 400 : 19;   // there are no fonts here
        var table = j.C.Log.Table;
        var quests = j.State.Records.Where(r => table.Quest(r.Id) != null).OrderBy(r => r.IsRewarded).ToList();
        var items = quests.Where(q => table.Quest(q.Id).Conditions.Any(k => k.Type == 2)).Take(10).ToList();   // a goal with the item's slot: one of the two data sets has none
        quests = quests.Where(q => !q.IsRewarded).Take(60).Concat(quests.Where(q => q.IsRewarded).Take(10)).Concat(items).Distinct().ToList();
        var named = new Dictionary<string, FingerHit>();
        bool goal = false, reward = false, scrolled = false;
        foreach (var q in quests)
        {
            int id = (int)q.Id;
            j.C.SetSubTab(q.IsRewarded ? 2 : 1); j.C.SelectQuest(id); j.Pass(4);
            if (w.Id == 0) continue;
            for (int i = 0; i < w.Actions.Count; i++)
                for (int x = (int)w.ActionX(i); x < w.ActionX(i) + 200; x += 5)
                    for (int y = 560; y < 700; y += 5)
                        if (w.HitTest(x, y) == new QuestHit(QuestSpot.Action, i)) named[w.Actions[i].Name] = At(x, y).Hit;
            double row = w.Content.Last > 0 ? QuestWindow.DetailStep : 0;
            Assert.That(At(QuestWindow.ViewX + 20, QuestWindow.ViewY + 60).Row, Is.EqualTo(row), $"quest {id}");
            scrolled |= row > 0;
            w.Wheel(QuestWindow.ViewX + 20, QuestWindow.ViewY + 60, 1000);
            for (int seenAt = -1; seenAt != w.Content.First; w.Wheel(QuestWindow.ViewX + 20, QuestWindow.ViewY + 60, -1))
            {
                seenAt = w.Content.First;
                for (int i = 0; i < w.Goals.Count; i++) goal |= Slot(new(QuestSpot.Goal, i));
                for (int i = 0; i < w.Rewards.Slots.Count; i++) reward |= Slot(new(QuestSpot.Reward, i));
            }
            bool Slot(QuestHit slot)
            {
                if (slot.Part == QuestSpot.Goal && w.GoalPlace(slot.Index).Slot < 0) return false;
                var (x, y) = w.SlotPlace(slot);
                if (w.HitTest(x + 30, y + 30) != slot) return false;
                Assert.That(At(x + 30, y + 30), Is.EqualTo(new WindowLook(FingerHit.Target, FingerSpot.Slot, row)), $"quest {id} {slot}");
                return true;
            }
        }
        Assert.Multiple(() =>
        {
            Assert.That((goal, reward, scrolled), Is.EqualTo((items.Count > 0, true, true)), $"a goal with a slot, a reward and a detail pane that scrolls came up in {quests.Count} quests, {items.Count} with an item");
            Assert.That(named.Keys, Does.Contain("giveup").And.Contain("gotoNpc"));
            foreach (var (name, hit) in named) Assert.That(hit, Is.EqualTo(name == "giveup" ? FingerHit.Risky : FingerHit.Target), name);
        });

        Sweep();
        Assert.Multiple(() =>
        {
            foreach (var part in new[] { QuestSpot.Close, QuestSpot.Settings, QuestSpot.Filter, QuestSpot.Search, QuestSpot.SearchButton })
                Assert.That(seen[new(part)], Is.EqualTo(new WindowLook(FingerHit.Target, FingerSpot.Plain)), part.ToString());
            Assert.That(seen[new(QuestSpot.Tab, 0)].Hit, Is.EqualTo(FingerHit.Target));
            Assert.That(seen[new(QuestSpot.SubTab, 0)].Hit, Is.EqualTo(FingerHit.Target));
            foreach (var part in new[] { QuestSpot.DragBar, QuestSpot.Body })
                Assert.That(seen[new(part)], Is.EqualTo(new WindowLook(FingerHit.None, FingerSpot.Plain)), part.ToString());
            foreach (var (h, look) in seen.Where(s => s.Key.Part is >= QuestSpot.ListUp and <= QuestSpot.ListTrack or >= QuestSpot.DetailUp and <= QuestSpot.DetailTrack))
                Assert.That(look, Is.EqualTo(new WindowLook(w.Enabled(h) ? FingerHit.Target : FingerHit.None, FingerSpot.Handle, Off: !w.Enabled(h))), h.ToString());
        });
        Assert.That(At(-20, -20).Hit, Is.EqualTo(FingerHit.None));

        for (int sub = 0; sub < 3 && w.List.Last == 0; sub++) { j.C.SetSubTab(sub); j.Pass(4); }
        Assert.That(w.List.Last, Is.GreaterThan(0), "a list longer than its place");
        Assert.That(At(QuestWindow.ListX + 200, QuestWindow.ListY + 16), Is.EqualTo(new WindowLook(FingerHit.Target, FingerSpot.Plain, QuestWindow.RowHeight)));
        int at = w.List.First;
        w.Wheel(QuestWindow.ListX + 200, QuestWindow.ListY + 16, at > 0 ? 1 : -1);
        Assert.That(Math.Abs(w.List.First - at), Is.EqualTo(1), "one step is one row");
        if (w.SettingsOpen) Assert.Fail("the options are shut when the journal opens");
        var (bx, by, bw, bh) = QuestWindow.Box(QuestSpot.Settings);
        w.MouseDown(bx + bw / 2, by + bh / 2); w.MouseUp(bx + bw / 2, by + bh / 2, false);
        Assert.That(w.SettingsOpen, Is.True);
        Assert.That(At(QuestWindow.PanelX + 5, QuestWindow.PanelY + 5).Row, Is.Zero, "nothing under the options moves");
    }
}
