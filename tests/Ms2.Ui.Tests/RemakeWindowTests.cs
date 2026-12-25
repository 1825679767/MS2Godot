using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The rules and places of the drawn Change Attributes window, without its controller.</summary>
public class RemakeWindowTests
{
    const double Tick = 1 / 60.0;

    sealed class Rig
    {
        public readonly RemakeWindow W = new();
        public readonly List<string> Told = new();
        public RemakeWait Wait;
        public bool Locks = true;

        public Rig(int items = 6)
        {
            W.Report = (n, a) =>
            {
                Told.Add(n + "(" + string.Join(",", a) + ")");
                if (n == "onSelectItem") Wait = RemakeWait.Select;
                if (n == "onClickRemake") Wait = RemakeWait.Remake;
            };
            W.Wait = () => Wait;
            W.LockAllowed = () => Locks;
            W.ItemAt = EnchantWindowState.UidOf;
            W.SlotMembers = (_, m) => { m.Add(("iconPath", "x")); return true; };
            W.Start();
            W.SetItems(Enumerable.Range(1, items).Select(i => ItemRemakeOptionDialogController.BagName(i)).ToList());
            Run(20);
        }

        public void Run(int ticks) { for (int i = 0; i < ticks; i++) W.Advance(Tick); }
        public void Click(RemakePart part, int index = 0) { var (x, y) = At(part, index); W.MouseDown(x, y); W.MouseUp(x, y, false); }
        public (double X, double Y) At(RemakePart part, int index = 0)
        {
            if (part == RemakePart.Change) return (RemakeWindow.ButtonX + 20, RemakeWindow.ButtonY + 20);
            if (part == RemakePart.Lock) { var (lx, ly) = W.LockPlace(index); return (lx + 12, ly + 9); }
            if (part == RemakePart.Set) return (RemakeWindow.BoxX + 200, RemakeWindow.SetTop(index) + 60);
            if (part == RemakePart.Option) return (RemakeWindow.BoxX + 200, RemakeWindow.OptionY + 60);
            if (part == RemakePart.Kept) return (RemakeWindow.BoxX + 200, RemakeWindow.KeptY + 60);
            var (x, y) = W.PlaceOf(new(part, index));
            return (x + 30, y + 30);
        }

        public static RemakeInfo Info(long uid = 1, uint options = 4, bool locks = true) => new()
        {
            Uid = uid, ItemName = "a", EnchantItem = ItemRemakeOptionDialogController.SelectedSlot, Option = "title\na\nb", OptionCount = options, EnableLock = locks,
            Ingredients = Enumerable.Range(0, 3).Select(i => new EnchantSlotLine(ItemRemakeOptionDialogController.IngredientPrefix + i, "1 / 1")).ToList(),
        };
        public static RemakeResult Rolled(long uid = 1) => new() { Uid = uid, ItemName = "a", Binding = ItemRemakeOptionDialogController.ResultSlot, Before = "old", After = "new" };

        public void Answer(RemakeInfo info) { Wait = RemakeWait.None; W.Show(info); Run(40); Told.Clear(); }
        public void Roll(int ticks = 120) { Wait = RemakeWait.None; W.Result(Rolled()); Run(ticks); }
    }

    [Test]
    public void EveryPartIsFoundAtItsPlace()
    {
        var r = new Rig(40);
        r.Answer(Rig.Info());
        foreach (var (part, index) in new[] { (RemakePart.Item, 0), (RemakePart.Item, 35), (RemakePart.Chosen, 0), (RemakePart.Ingredient, 0), (RemakePart.Ingredient, 2),
            (RemakePart.Lock, 0), (RemakePart.Lock, 3), (RemakePart.Option, 0), (RemakePart.Change, 0) })
        {
            var (x, y) = r.At(part, index);
            Assert.That(r.W.HitTest(x, y), Is.EqualTo(new RemakeHit(part, index)));
        }
        r.Roll();
        foreach (var (part, index) in new[] { (RemakePart.Set, 0), (RemakePart.Set, 1), (RemakePart.Outcome, 0) })
        {
            var (x, y) = r.At(part, index);
            Assert.That(r.W.HitTest(x, y), Is.EqualTo(new RemakeHit(part, index)));
        }
        r.Click(RemakePart.Change);
        r.W.Applied(new RemakeFinal { Text = "new" });
        r.Run(130);
        var (kx, ky) = r.At(RemakePart.Kept);
        Assert.That(r.W.HitTest(kx, ky).Part, Is.EqualTo(RemakePart.Kept));
    }

    /// <summary>The bag's button opens the window with an item: the answer comes without a click in the list.</summary>
    [Test]
    public void AnItemGivenFromOutsideIsMarkedAndTheFirstPressChanges()
    {
        var r = new Rig();
        r.Answer(Rig.Info(2));
        Assert.That((r.W.Marked, r.W.ButtonOn), Is.EqualTo((2L, true)));
        r.Click(RemakePart.Change);
        Assert.That(r.Told, Is.EqualTo(new[] { "onClickRemake(2,-1)" }));
    }

    [Test]
    public void AnItemIsMarkedAtOnceAndAskedForOnce()
    {
        var r = new Rig();
        Assert.That(r.W.ButtonOn, Is.False);
        r.Click(RemakePart.Item, 1);
        r.Click(RemakePart.Item, 1);
        Assert.That((r.W.Marked, r.W.Phase, r.W.ButtonOn), Is.EqualTo((2L, RemakePhase.Empty, false)), "nothing is told of it before the answer");
        Assert.That(r.Told, Is.EqualTo(new[] { "onSelectItem(2)" }));
        r.Answer(Rig.Info(2));
        Assert.That((r.W.Phase, r.W.Frame, r.W.ButtonOn), Is.EqualTo((RemakePhase.Chosen, RemakeWindowState.ChooseRest, true)));
        r.W.Show(Rig.Info(3));
        Assert.That(r.W.Frame, Is.EqualTo(RemakeWindowState.ChangeFrom));
        r.Run(60);
        Assert.That(r.W.Frame, Is.EqualTo(RemakeWindowState.ChangeRest));
        Assert.That(r.W.Counting, Is.False, "nothing runs at rest");
    }

    [Test]
    public void OneOptionIsLockedAtATimeAndGoesWithThePress()
    {
        var r = new Rig();
        r.Answer(Rig.Info());
        r.Click(RemakePart.Lock, 1);
        r.Click(RemakePart.Lock, 2);
        Assert.That(r.W.Locked, Is.EqualTo(2));
        r.Click(RemakePart.Lock, 2);
        Assert.That(r.W.Locked, Is.EqualTo(-1), "a second click opens it");
        r.Click(RemakePart.Lock, 0);
        r.Click(RemakePart.Change);
        r.Click(RemakePart.Change);
        Assert.That(r.Told.Where(t => t.StartsWith("onClickRemake")), Is.EqualTo(new[] { "onClickRemake(1,0)" }), "a second press pays nothing");
        r.Click(RemakePart.Lock, 1);
        Assert.That(r.W.Locked, Is.Zero, "the lock that was sent stays while the answer is out");
    }

    [Test]
    public void ALockThatIsNotAllowedStaysOpen()
    {
        var r = new Rig { Locks = false };
        r.Answer(Rig.Info());
        r.Click(RemakePart.Lock, 1);
        Assert.That(r.W.Locked, Is.EqualTo(-1));
        r.Answer(Rig.Info(locks: false));
        Assert.That(r.W.HasLocks, Is.False);
    }

    [Test]
    public void NothingOfAResultIsShownBeforeTheAnswer()
    {
        var r = new Rig();
        r.Answer(Rig.Info());
        r.Click(RemakePart.Change);
        r.Run(600);
        Assert.That((r.W.Phase, r.W.Outcome, r.W.ButtonOn), Is.EqualTo((RemakePhase.Chosen, (RemakeResult)null, false)));
        r.Roll(1);
        Assert.That(r.W.Phase, Is.EqualTo(RemakePhase.Film));
        r.Click(RemakePart.Change);
        r.Click(RemakePart.Item, 3);
        Assert.That(r.Told, Has.Count.EqualTo(1), "neither button nor list answers during the film");
        r.Run(RemakeWindowState.ChoiceTick + 2);
        Assert.That(r.Told.Count(t => t == "onEndRemakeAni()"), Is.EqualTo(1));
        Assert.That((r.W.Phase, r.W.ButtonOn), Is.EqualTo((RemakePhase.Choice, true)));
    }

    [TestCase(0)]
    [TestCase(1)]
    public void TheChosenSetIsAppliedOnce(int set)
    {
        var r = new Rig();
        r.Answer(Rig.Info());
        r.Roll();
        Assert.That(r.W.Selected, Is.Zero, "the old values are kept unless the player chooses");
        r.Click(RemakePart.Set, 1);
        r.Click(RemakePart.Set, set);
        r.Click(RemakePart.Item, 3);
        Assert.That(r.Told, Is.EqualTo(new[] { "onEndRemakeAni()" }), "choosing only marks, and another item waits for the choice");
        r.Click(RemakePart.Change);
        Assert.That(r.Told[^1], Is.EqualTo($"onClickApply({set})"));
        r.W.Applied(new RemakeFinal { Text = set == 0 ? "old" : "new" });
        r.Run(200);
        Assert.That((r.W.Phase, r.W.Frame, r.W.Counting), Is.EqualTo((RemakePhase.Applied, RemakeWindowState.KeepRest, false)));
        r.Click(RemakePart.Item, 3);
        Assert.That(r.Told[^1], Is.EqualTo("onSelectItem(4)"));
    }

    [Test]
    public void AnOldResultOpensTheChoice()
    {
        var r = new Rig();
        r.Roll();
        Assert.That((r.W.Phase, r.W.ButtonOn, r.W.Uid), Is.EqualTo((RemakePhase.Choice, true, 1L)));
    }

    [Test]
    public void ManyOptionsStandHigherSoTheLastOneIsRead()
    {
        var r = new Rig();
        for (uint n = 1; n <= 4; n++)
        {
            r.Answer(Rig.Info(options: n));
            var (_, first) = r.W.LockPlace(0);
            var (_, last) = r.W.LockPlace((int)n - 1);
            Assert.That(first, Is.GreaterThanOrEqualTo(RemakeWindow.OptionY + 20), "under the title");
            Assert.That(last + RemakeWindow.LockSize, Is.LessThanOrEqualTo(RemakeWindow.OptionY + RemakeWindow.BoxHeight), $"{n} options");
            Assert.That(last - first, Is.EqualTo((n - 1) * RemakeWindow.RowStep).Within(0.01));
        }
    }

    /// <summary>Larger texts stand further apart: the locks go with them, and the mouse finds each lock where it is drawn.</summary>
    [Test]
    public void TheLocksStandBesideTheRowsAsTheyAreDrawn()
    {
        var r = new Rig();
        r.Answer(Rig.Info(options: 3));
        var (_, before) = r.W.LockPlace(0);
        r.W.RowsDrawn(RemakeWindow.FirstRow + 11, 28);
        for (int i = 0; i < 3; i++)
        {
            var (x, y) = r.W.LockPlace(i);
            Assert.That(y, Is.EqualTo(before + 11 + 28 * i).Within(0.01));
            r.W.MouseMove(x + 12, y + 12);
            Assert.That((r.W.Hover.Part, r.W.Hover.Index), Is.EqualTo((RemakePart.Lock, i)));
        }
        r.W.RowsDrawn(0, 0);
        Assert.That(r.W.LockPlace(1).Y, Is.EqualTo(before + 11 + 28).Within(0.01), "an empty box moves nothing");
    }

    [Test]
    public void TheBagScrollsByRowsAndTheItemUnderTheMouseIsTheShownOne()
    {
        var r = new Rig(60);
        var (x, y) = r.At(RemakePart.Item, 0);
        r.W.MouseMove(x, y);
        r.W.Wheel(x, y, -1);
        Assert.That(r.W.ItemScroll.First, Is.GreaterThan(0));
        int first = r.W.ItemScroll.First;
        r.Click(RemakePart.Item, first * RemakeWindow.Columns);
        Assert.That(r.Told[^1], Is.EqualTo($"onSelectItem({first * RemakeWindow.Columns + 1})"));
        r.W.SetItems(new[] { ItemRemakeOptionDialogController.BagName(7) });
        Assert.That(r.W.ItemScroll.First, Is.Zero, "a shorter bag scrolls back");
    }

    [Test]
    public void APressThatLeavesTheButtonDoesNothing()
    {
        var r = new Rig();
        r.Answer(Rig.Info());
        var (x, y) = r.At(RemakePart.Change);
        r.W.MouseDown(x, y);
        r.W.MouseMove(5, 5);
        r.W.MouseUp(5, 5, false);
        Assert.That(r.Told, Is.Empty);
    }

    [Test]
    public void TheButtonNamesWhatThePressDoes()
    {
        var r = new Rig();
        Assert.That(r.W.ButtonKey, Is.EqualTo("$s_itemremake_try"));
        r.Answer(Rig.Info());
        Assert.That(r.W.ButtonKey, Is.EqualTo("$s_itemremake_try"));
        r.Roll(10);
        Assert.That((r.W.Phase, r.W.ButtonKey), Is.EqualTo((RemakePhase.Film, "$s_itemremake_try")), "during the film");
        r.Run(120);
        Assert.That((r.W.Phase, r.W.ButtonKey), Is.EqualTo((RemakePhase.Choice, "$s_itemremake_apply")));
        r.W.Applied(new RemakeFinal { Text = "new", Binding = ItemRemakeOptionDialogController.ResultSlot });
        Assert.That((r.W.Phase, r.W.ButtonKey), Is.EqualTo((RemakePhase.Applied, "$s_itemremake_retry")));
    }

    /// <summary>The bag's item keeps its golden mark while it is worked on: until a set is kept. An old result never had one.</summary>
    [Test]
    public void TheItemIsMarkedUntilASetIsKept()
    {
        var r = new Rig();
        r.Click(RemakePart.Item, 0);
        r.Answer(Rig.Info());
        r.Wait = RemakeWait.Remake;     // the change is out, then its answer comes
        r.Run(3);
        r.Roll(1);
        Assert.That((r.W.Phase, r.W.Marked), Is.EqualTo((RemakePhase.Film, 1L)));
        r.Run(120);
        Assert.That((r.W.Phase, r.W.Marked), Is.EqualTo((RemakePhase.Choice, 1L)));
        r.W.Applied(new RemakeFinal { Text = "new", Binding = ItemRemakeOptionDialogController.ResultSlot });
        Assert.That(r.W.Marked, Is.Zero);
        var old = new Rig();
        old.Roll();
        Assert.That((old.W.Phase, old.W.Marked), Is.EqualTo((RemakePhase.Choice, 0L)));
    }

    [Test]
    public void TheTextOfABoxStandsOverItsLeftPart()
    {
        var r = new Rig();
        r.Answer(Rig.Info());
        var tip = r.W.TextTooltip(new(RemakePart.Option, 0)).Value;
        Assert.That((tip.X, tip.Width), Is.EqualTo(((double)RemakeWindow.BoxX, 258.0)));
        Assert.That(tip.Width, Is.LessThan(RemakeWindow.BoxWidth));
    }

    [Test]
    public void AtRestNothingIsMade()
    {
        var r = new Rig();
        r.Answer(Rig.Info());
        r.Run(100);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++) r.W.Advance(Tick);
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(500));
    }
}
