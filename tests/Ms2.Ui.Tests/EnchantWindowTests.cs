using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The rules and places of the enchant window the engine draws, without its controller.</summary>
public class EnchantWindowTests
{
    const double Tick = 1 / 60.0;

    sealed class Rig
    {
        public readonly EnchantWindow W = new();
        public readonly List<string> Told = new();
        public EnchantWait Wait;
        /// <summary>What a report makes the book wait for.</summary>
        public Func<string, EnchantWait> Answers = static n => n switch
        {
            "onSelectItem" => EnchantWait.Select, "onSelectEquipIngredient" => EnchantWait.Material,
            "onEnchant" => EnchantWait.Enchant, "onComplete" => EnchantWait.None, _ => EnchantWait.Material,
        };
        public int Ended;

        public Rig(int items = 6, int catalysts = 3)
        {
            W.Report = (n, a) => { Told.Add(n + "(" + string.Join(",", a) + ")"); if (Answers(n) is not EnchantWait.None and var w) Wait = w; };
            W.Wait = () => Wait;
            W.WaitEnded = () => Ended++;
            W.ItemAt = EnchantWindowState.UidOf;
            W.SlotMembers = (_, m) => { m.Add(("iconPath", "x")); return true; };
            W.ChanceHeight = 15;   // one line, as the window's drawing measures it
            W.Start(0);
            W.SetItems(Enumerable.Range(1, items).Select(i => ItemEnchantDialogController.BagName(i)).ToList());
            W.SetIngredients(Enumerable.Range(101, catalysts).Select(i => ItemEnchantDialogController.EquipName(i)).ToList());
            Run(20);
        }

        public void Run(int ticks) { for (int i = 0; i < ticks; i++) W.Advance(Tick); }
        public void Click(double x, double y) { W.MouseDown(x, y); W.MouseUp(x, y, false); }
        public void Click(EnchantPart part, int index = 0) { var (x, y) = At(part, index); Click(x, y); }
        public (double X, double Y) At(EnchantPart part, int index = 0)
        {
            if (part == EnchantPart.Enchant) return (EnchantWindow.ButtonX + 20, EnchantWindow.ButtonY + 20);
            double sx = EnchantWindow.ListX + EnchantWindow.StackX, sy = EnchantWindow.ListY + W.Rows.Stack;
            if (part == EnchantPart.StackUp) return (sx + EnchantWindow.StackUpX + 9, sy + EnchantWindow.StackButtonY + 9);
            if (part == EnchantPart.StackDown) return (sx + EnchantWindow.StackDownX + 9, sy + EnchantWindow.StackButtonY + 9);
            if (part == EnchantPart.StackInfo) return (sx + W.StackInfoX + 9, sy + 9);
            var (x, y) = W.PlaceOf(new(part, index));
            return (x + 30, y + 30);
        }

        public static EnchantInfo Info(long uid = 1, int ingredients = 2, string frame = EnchantInfo.PlainFrame, string prop = "45%", (int, int)? stack = null) => new()
        {
            Uid = uid, Frame = frame, Prop = prop, ItemName = "a", EnchantItem = ItemEnchantDialogController.SelectedSlot, FailStack = stack,
            Ingredients = Enumerable.Range(0, ingredients).Select(i => new EnchantSlotLine(ItemEnchantDialogController.IngredientPrefix + i, "1 / 1")).ToList(),
            EquipIngredient = new(ItemEnchantDialogController.EquipIngredientSlot, "0 / 1"),
            Options = new() { new("d", "1", "2") },
        };

        public void Answer(EnchantInfo info) { Wait = EnchantWait.None; W.Show(info); Run(40); Told.Clear(); }
        public void Result(bool good) { Wait = EnchantWait.None; W.Result(new EnchantResult { Success = good, Binding = ItemEnchantDialogController.ResultSlot }); }
    }

    [Test]
    public void EveryPartIsFoundAtItsPlace()
    {
        var r = new Rig();
        r.Answer(Rig.Info(frame: EnchantInfo.FailStackFrame, stack: (1, 5)));
        foreach (var (part, index) in new[] { (EnchantPart.Item, 5), (EnchantPart.Catalyst, 2), (EnchantPart.Chosen, 0), (EnchantPart.Equip, 0), (EnchantPart.Ingredient, 0),
            (EnchantPart.Ingredient, 1), (EnchantPart.Enchant, 0), (EnchantPart.StackUp, 0), (EnchantPart.StackDown, 0), (EnchantPart.StackInfo, 0) })
        {
            var (x, y) = r.At(part, index);
            Assert.That(r.W.HitTest(x, y), Is.EqualTo(new EnchantHit(part, index)));
        }
        // the measured places of the original at rest (stage 1280: the window stands at 222, 0)
        Assert.That(r.W.HitTest(490 - 222, 631).Part, Is.EqualTo(EnchantPart.Enchant));
        Assert.That(r.W.HitTest(730 - 222, 122), Is.EqualTo(new EnchantHit(EnchantPart.Item, 0)));
        Assert.That(r.W.HitTest(730 - 222, 437), Is.EqualTo(new EnchantHit(EnchantPart.Catalyst, 0)));
        Assert.That(r.W.HitTest(557 - 222, 310).Part, Is.EqualTo(EnchantPart.StackUp));
        Assert.That(r.W.HitTest(431 - 222, 310).Part, Is.EqualTo(EnchantPart.StackDown));
        Assert.That(r.W.HitTest(EnchantWindow.BagX + 1, EnchantWindow.ItemsY + 3 * 63 + 5).Part, Is.EqualTo(EnchantPart.Body), "an empty slot");
        Assert.That(r.W.HitTest(465, 30).Part, Is.EqualTo(EnchantPart.None), "beside the panel");
    }

    [TestCase(EnchantInfo.PlainFrame, "45%", 2, 18, 27, 55, 72)]
    [TestCase(EnchantInfo.PlainFrame, "45%\nevent", 0, 44, 27, 81, 152)]
    [TestCase(EnchantInfo.FailStackFrame, "45%", 3, 18, 26, 122, 32)]
    [TestCase(EnchantInfo.FailStackFrame, "45%\nevent", 1, 44, 26, 148, 112)]
    [TestCase(EnchantInfo.GaugeFrame, "", 1, 0, 26, 72, 112)]
    public void TheLinesFollowWhatThereIsToTell(string frame, string prop, int ingredients, double chance, double propY, double slots, double equip)
    {
        var i = Rig.Info(1, ingredients, frame, prop);
        i.Options = new() { new("a", "1", "2"), new("b", "1", "2") };
        var rows = EnchantRows.Of(i, chance);
        Assert.That((rows.Prop, rows.Slots, rows.EquipX), Is.EqualTo((propY, slots, equip)));
        Assert.That((rows.Success, rows.Sale), Is.EqualTo((slots + 112 + 82, slots + 112 + 102)), "a row of two values is 41 high");
        i.Options = new() { new("a", null, "2"), new("b", null, "2") };
        i.Fee = "100";
        rows = EnchantRows.Of(i, chance);
        Assert.That((rows.Fee, rows.Options, rows.Success), Is.EqualTo((slots + 112, slots + 136, slots + 198)));
        i.Options = Enumerable.Repeat(new EnchantOptionLine("a", null, "2"), 5).ToList();
        Assert.That(EnchantRows.Of(i, chance).OptionCount, Is.EqualTo(3));
    }

    /// <summary>Charges, three rows and a discount are longer than the panel: every line is still whole, and none stands on another.</summary>
    [Test]
    public void ALongListStaysInThePanel([Values(18, 27)] double line, [Values(1, 2)] int chances, [Values] bool global, [Values] bool sale)
    {
        bool before = global, fee = !global;   // the substitute's cost is in the KMS data only, the wide rows in the other
        var i = Rig.Info(1, 3, EnchantInfo.FailStackFrame, "45%");
        i.Options = Enumerable.Repeat(new EnchantOptionLine("a", before ? "1" : null, "2"), 3).ToList();
        i.Fee = fee ? "100" : "";
        i.SaleDesc = sale ? "10%" : "";
        double off = line * 1.4;
        var r = EnchantRows.Of(i, line * chances, line, off);
        double edge = 15.95 + EnchantWindow.PanelHeight - (EnchantWindow.ListY - EnchantWindow.PanelY);
        Assert.Multiple(() =>
        {
            Assert.That(r.Success + line, Is.LessThan(edge));
            Assert.That(r.Sale + (sale ? off : 0), Is.LessThan(sale ? edge : double.MaxValue));
            if (r.Sale > 0) Assert.That(r.Sale - r.Success, Is.GreaterThanOrEqualTo(18));
            Assert.That(r.Stack, Is.GreaterThanOrEqualTo(r.Prop + line * chances));
            Assert.That(r.Slots - r.Stack, Is.GreaterThanOrEqualTo(EnchantWindow.StackButtonY + EnchantWindow.StackButtonSize));
            Assert.That(r.Fee - r.Slots, Is.GreaterThanOrEqualTo(100), "the counts under the slots");
            Assert.That(r.OptionStep, Is.GreaterThanOrEqualTo(before ? 38 : 28), "a row's picture");
        });
    }

    /// <summary>The bag's enchant button opens the window with an item: the answer comes without a click in the list.</summary>
    [Test]
    public void AnItemGivenFromOutsideIsMarkedAndTheFirstPressEnchants()
    {
        var r = new Rig();
        r.Answer(Rig.Info(2));
        Assert.That((r.W.Marked, r.W.ButtonOn), Is.EqualTo((2L, true)));
        r.Click(EnchantPart.Enchant);
        Assert.That(r.Told, Is.EqualTo(new[] { "onEnchant(2)" }));
    }

    [Test]
    public void AClickedItemIsMarkedAtOnceAndAskedForOnce()
    {
        var r = new Rig();
        r.Click(EnchantPart.Item, 1);
        Assert.That((r.W.Marked, r.W.Phase), Is.EqualTo((2L, EnchantPhase.Empty)), "nothing is told of it before the answer");
        r.Click(EnchantPart.Item, 1);
        Assert.That(r.Told, Is.EqualTo(new[] { "onSelectItem(2,False)" }));
        r.Answer(Rig.Info(2));
        Assert.That((r.W.Phase, r.W.Frame, r.W.Shown.Uid), Is.EqualTo((EnchantPhase.Chosen, EnchantWindowState.ChooseRest, (long?)2)));
        r.W.Show(Rig.Info(3));
        Assert.That(r.W.Frame, Is.EqualTo(EnchantWindowState.ChangeFrom));
    }

    [Test]
    public void AnUnansweredChoiceGoesBackToTheItemShown()
    {
        var r = new Rig();
        r.Answer(Rig.Info(1));
        r.Click(EnchantPart.Item, 3);
        Assert.That(r.W.Marked, Is.EqualTo(4));
        r.Wait = EnchantWait.None;   // refused, or silent for too long
        r.Run(2);
        Assert.That((r.W.Marked, r.Ended, r.W.Shown.Uid), Is.EqualTo((1L, 1, (long?)1)));
        r.Answers = _ => EnchantWait.None;   // the book did not even ask
        r.Click(EnchantPart.Item, 3);
        Assert.That(r.W.Marked, Is.EqualTo(1));
    }

    [Test]
    public void TheEnchantIsAskedForOnceUntilItsAnswer()
    {
        var r = new Rig();
        Assert.That(r.W.ButtonOn, Is.False);
        r.Click(EnchantPart.Enchant);
        Assert.That(r.Told, Is.Empty);
        r.Answer(Rig.Info());
        Assert.That(r.W.ButtonOn, Is.True);
        for (int i = 0; i < 5; i++) r.Click(EnchantPart.Enchant);
        r.Click(EnchantPart.Item, 2);
        r.Click(EnchantPart.Catalyst, 0);
        r.Run(120);
        r.Click(EnchantPart.Enchant);
        Assert.That(r.Told, Is.EqualTo(new[] { "onEnchant(1)" }), "nothing else is asked while the enchant is out");
        Assert.That((r.W.ButtonOn, r.W.Phase, r.W.Film), Is.EqualTo((false, EnchantPhase.Chosen, -1)), "no result before the answer");
        r.Wait = EnchantWait.None;
        r.Run(1);
        Assert.That(r.W.ButtonOn, Is.True, "a silent refusal gives the button back");
        r.Click(EnchantPart.Enchant);
        Assert.That(r.Told, Has.Count.EqualTo(2));
    }

    [Test]
    public void TheFilmTellsItsEndOnceAndTakesNoClicks([Values] bool good)
    {
        var r = new Rig();
        r.Answer(Rig.Info());
        r.Click(EnchantPart.Enchant);
        r.Result(good);
        r.Told.Clear();
        r.Run(EnchantWindowState.CompleteTick - 1);
        foreach (var p in new[] { EnchantPart.Enchant, EnchantPart.Item, EnchantPart.Catalyst }) r.Click(p);
        Assert.That((r.W.Filming, r.W.ButtonOn, r.W.Marked), Is.EqualTo((true, false, 1L)), "the item keeps its mark until the film's end");
        Assert.That(r.Told, Is.Empty);
        r.Run(2);
        Assert.That(r.Told, Is.EqualTo(new[] { "onComplete()" }));
        Assert.That((r.W.Phase, r.W.ButtonOn, r.W.ButtonKey, r.W.Marked), Is.EqualTo((EnchantPhase.Done, true, "$s_enchant_retry", 0L)));
        r.Run(300);
        Assert.That((r.W.Counting, r.W.Film, r.W.Frame), Is.EqualTo((false, EnchantWindowState.FilmTicks, EnchantWindowState.FilmRest)), "at rest");
        Assert.That(r.Told, Has.Count.EqualTo(1));
        r.Click(EnchantPart.Enchant);
        r.Click(EnchantPart.Enchant);
        Assert.That(r.Told[1..], Is.EqualTo(new[] { "onSelectItem(1,True)" }), "again: the item is taken once more, nothing is paid");
        Assert.That((r.W.ButtonKey, r.W.Outcome != null), Is.EqualTo(("$s_enchant_try", true)), "the result stands until the answer");
        r.Answer(Rig.Info());
        Assert.That((r.W.Outcome, r.W.Film), Is.EqualTo(((EnchantResult)null, -1)));
    }

    [Test]
    public void ALongFrameDoesNotSkipTheFilm()
    {
        var r = new Rig();
        r.Answer(Rig.Info());
        r.Result(true);
        r.W.Advance(5);
        Assert.That(r.W.Film, Is.LessThan(10));
        Assert.That(r.Told, Is.Empty);
    }

    [Test]
    public void ACatalystIsMarkedByTheServersListOnly()
    {
        var r = new Rig();
        r.Answer(Rig.Info());
        r.Click(EnchantPart.Catalyst, 1);
        Assert.That((r.Told[^1], r.W.IsPut(102)), Is.EqualTo(("onSelectEquipIngredient(102,True)", false)));
        r.Wait = EnchantWait.None;
        r.W.Update(new EnchantInfo { EquipList = new long[] { 102 }, Prop = "50%" });
        Assert.That((r.W.IsPut(102), r.W.Shown.Prop, r.W.Shown.ItemName), Is.EqualTo((true, "50%", "a")));
        r.Click(EnchantPart.Catalyst, 1);
        Assert.That(r.Told[^1], Is.EqualTo("onSelectEquipIngredient(102,False)"));
    }

    [Test]
    public void TheChargesStopAtTheirEnds()
    {
        var r = new Rig();
        r.Answer(Rig.Info(frame: EnchantInfo.FailStackFrame, stack: (0, 1)));
        r.Click(EnchantPart.StackDown);
        r.Click(EnchantPart.StackUp);
        r.Click(EnchantPart.StackUp);
        Assert.That(r.Told, Is.EqualTo(new[] { "onClickFailStackUp()" }), "one answer after the other");
        r.Wait = EnchantWait.None;
        r.W.Update(new EnchantInfo { FailStack = (1, 1) });
        r.Click(EnchantPart.StackUp);
        r.Click(EnchantPart.StackDown);
        Assert.That(r.Told[1..], Is.EqualTo(new[] { "onClickFailStackDown()" }));
    }

    [Test]
    public void AShortWaitDoesNotFlickerTheButton()
    {
        var r = new Rig();
        r.Answer(Rig.Info());
        r.W.TakeDirty();
        r.Click(EnchantPart.Catalyst, 0);
        r.Run(5);
        Assert.That(r.W.ButtonOn, Is.True);
        r.Click(EnchantPart.Enchant);
        Assert.That(r.Told, Has.Count.EqualTo(1), "but it does not send before the answer");
        r.Run(20);
        Assert.That(r.W.ButtonOn, Is.False);
    }

    [Test]
    public void AClickCountsOnlyWhereItBeganAndForTheItemItBeganOn()
    {
        var r = new Rig(items: 20);
        var (x, y) = r.At(EnchantPart.Item, 0);
        r.W.MouseDown(x, y);
        r.W.MouseUp(x + 63, y, false);
        Assert.That(r.Told, Is.Empty);
        r.W.MouseDown(x, y);
        r.W.SetItems(Enumerable.Range(2, 8).Select(i => ItemEnchantDialogController.BagName(i)).ToList());
        r.W.MouseUp(x, y, false);
        Assert.That(r.Told, Is.Empty, "another item moved under the finger");
        r.W.MouseDown(x, y);
        r.W.MouseGone();
        r.W.MouseUp(x, y, false);
        Assert.That(r.Told, Is.Empty);
        r.Click(x, y);
        Assert.That(r.Told, Is.EqualTo(new[] { "onSelectItem(2,False)" }));
    }

    [Test]
    public void AMovedPressDragsTheItemOnce()
    {
        var r = new Rig();
        var drags = new List<string>();
        r.W.SlotDrag = drags.Add;
        var (x, y) = r.At(EnchantPart.Item, 2);
        r.W.MouseDown(x, y);
        for (int i = 0; i < 40; i++) r.W.MouseMove(x + i, y);
        r.W.MouseUp(x, y, false);
        Assert.That(drags, Is.EqualTo(new[] { ItemEnchantDialogController.BagName(3) }));
        Assert.That(r.Told, Is.Empty);
    }

    [Test]
    public void BothBagsScrollByWheelArrowAndThumb([Values] bool catalysts)
    {
        var r = new Rig(items: 40, catalysts: 40);
        var scroll = catalysts ? r.W.CatalystScroll : r.W.ItemScroll;
        var other = catalysts ? r.W.ItemScroll : r.W.CatalystScroll;
        double x = EnchantWindow.ScrollX + 12, top = catalysts ? EnchantWindow.CatalystsY - 1 : EnchantWindow.ItemsY - 1;
        Assert.That(scroll.Last, Is.EqualTo(6));
        Assert.That(r.W.Wheel(x - 100, top + 40, -1), Is.True);
        Assert.That((scroll.First, other.First), Is.EqualTo((1, 0)));
        r.Click(x, top + 5);
        Assert.That(scroll.First, Is.Zero);
        Assert.That(r.W.Enabled(r.W.HitTest(x, top + 5)), Is.False);
        r.Click(x, top + 235);
        Assert.That(scroll.First, Is.EqualTo(1));
        r.W.Wheel(x - 100, top + 40, 1);
        r.W.MouseDown(x, top + 25 + 13);
        r.W.MouseMove(x, top + 400);
        r.W.MouseUp(x, top + 400, false);
        Assert.That((scroll.First, r.Told.Count), Is.EqualTo((6, 0)));
        Assert.That(catalysts ? r.W.CatalystBinding(0) : r.W.ItemBinding(0),
            Is.EqualTo(catalysts ? ItemEnchantDialogController.EquipName(125) : ItemEnchantDialogController.BagName(25)));
    }

    [Test]
    public void ThePeachyGaugePlaysItsEffectForAGainOnly()
    {
        var r = new Rig();
        r.Answer(Rig.Info(frame: EnchantInfo.GaugeFrame, prop: ""));
        r.W.Charge(new EnchantInfo { ExpPercent = 20 }, false);
        Assert.That((r.W.ChargeFrame, r.W.Shown.ExpPercent), Is.EqualTo((0, (int?)20)));
        r.W.Charge(new EnchantInfo { ExpPercent = 40 }, true);
        Assert.That(r.W.ChargeFrame, Is.EqualTo(EnchantWindowState.ChargeFrom));
        r.Run(80);
        Assert.That((r.W.ChargeFrame, r.W.Counting, r.W.Phase), Is.EqualTo((0, false, EnchantPhase.Chosen)), "no film");
    }

    [Test]
    public void OnlyWhatChangedIsDrawnAgainAndNothingRunsAtRest()
    {
        var r = new Rig();
        r.Answer(Rig.Info());
        r.W.TakeDirty();
        Assert.That(r.W.Counting, Is.False);
        r.W.Advance(Tick);
        Assert.That(r.W.TakeDirty(), Is.EqualTo(EnchantDirty.None));
        var (x, y) = r.At(EnchantPart.Item, 1);
        r.W.MouseMove(x, y);
        Assert.That(r.W.TakeDirty(), Is.EqualTo(EnchantDirty.Light));
        (x, y) = r.At(EnchantPart.Enchant);
        r.W.MouseMove(x, y);
        Assert.That(r.W.TakeDirty(), Is.EqualTo(EnchantDirty.Light | EnchantDirty.Button));
        int changed = 0;
        r.W.Changed = () => changed++;
        r.W.SetItems(new[] { ItemEnchantDialogController.BagName(9) });
        Assert.That(changed, Is.EqualTo(1));
        Assert.That(r.W.TakeDirty(), Is.EqualTo(EnchantDirty.Items | EnchantDirty.ItemBar));
    }

    [Test]
    public void ResetForgetsTheItemAndTheFilm()
    {
        var r = new Rig();
        r.Answer(Rig.Info());
        r.Result(true);
        r.Run(10);
        r.W.Reset();
        r.Run(200);
        Assert.That((r.W.Phase, r.W.Shown, r.W.Outcome, r.W.ButtonOn), Is.EqualTo((EnchantPhase.Empty, (EnchantInfo)null, (EnchantResult)null, false)));
        Assert.That(r.Told, Is.Empty, "the dropped film tells no end");
    }

    [Test]
    public void MovingTheMouseAllocatesNothing()
    {
        var r = new Rig(40, 40);
        r.Answer(Rig.Info());
        void Move() { for (int i = 0; i < 800; i++) r.W.MouseMove(i, 100 + i % 500); }
        Move(); Move();
        long before = GC.GetAllocatedBytesForCurrentThread();
        Move();
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(1024));
    }
}
