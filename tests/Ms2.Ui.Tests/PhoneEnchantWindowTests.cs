using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Phone;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The enchant window laid out for fingers (<see cref="PhoneEnchantWindow"/>) over its real controller and book: each tap
/// sends what the same act with a mouse sends, once, and no result is shown before the server's.</summary>
public partial class ItemEnchantDialogTests
{
    static readonly PhoneScreen SmallPhone = new(1280, 720, 267);

    sealed class Finger
    {
        public readonly Rig R;
        public PhoneEnchantWindow W => R.P.Window;

        public Finger(byte mode = 1, PhoneScreen? on = null, int items = 3, bool materials = false)
        {
            R = new Rig(mode, x => { for (int i = 0; i < items; i++) x.Add(5 + i); }, phone: on ?? PhonePartsTests.Phone);
            W.Settle();
            R.Sent.Clear();
        }

        public PhonePart Part(PhoneArea area, string name)
        {
            W.Settle();
            var p = area.Find(name);
            Assert.That(p, Is.Not.Null, name + " is there");
            return p;
        }

        public (double X, double Y) At(PhoneArea area, string name)
        {
            var p = Part(area, name);
            bool still = area.Parts.Contains(p);
            if (!still) area.List.Show(p);
            var b = still ? p.Box : p.Box.Moved(area.List.View.X, area.List.View.Y - area.List.Scroll.Offset);
            return (b.X + b.W / 2.0, b.Y + b.H / 2.0);
        }

        public void Tap(PhoneArea area, string name)
        {
            var (x, y) = At(area, name);
            W.MouseDown(x, y);
            W.MouseUp(x, y, false);
            R.Now += 0.05;
            W.Settle();
        }

        /// <summary>A finger that rests on a part.</summary>
        public void Hold(PhoneArea area, string name)
        {
            var (x, y) = At(area, name);
            int woken = 0;
            var changed = W.Changed;
            W.Changed = () => { woken++; changed?.Invoke(); };
            W.MouseDown(x, y);
            W.Changed = changed;
            Assert.That(woken, Is.GreaterThan(0), "a press asks for the frames that count how long it lasts");
            for (int i = 0; i < 20; i++) Pass(0.05);
            W.MouseUp(x, y, false);
            W.Settle();
        }

        public void Pass(double seconds) { R.Now += seconds; W.Advance(seconds); W.Settle(); }
        public void Enchant() => Tap(W.Materials, "enchant");
        public void Choose(int place, ItemEnchantMessage.Info info) { Tap(W.Items, "items " + place); R.Book.Apply(info); W.Settle(); }
        public int Tries => R.Sent.Count(p => p is ItemEnchantRequest or ItemEnchantExpRequest);
        public void Answer(int box, int button) => R.Boxes[box].Callback(button, R.Boxes[box]);
        public string ItemText => string.Join("\n", W.Item.List.Parts.Concat(W.Item.Parts).SelectMany(p => p.Texts).Select(t => t.Text));
    }

    static ItemEnchantMessage Good(Rig r, long uid) => new ItemEnchantMessage.Success(uid, r.Inv[uid].Record, new Dictionary<int, int> { [1] = 100 });
    static ItemEnchantMessage Bad(Rig r, long uid) => new ItemEnchantMessage.Failure(uid, r.Inv[uid].Record, 0, 0, 0, 1);

    [GameData]
    [Test]
    public void OnAPhoneATapAsksForTheItemOnceAndItsValuesWaitForTheAnswer()
    {
        var f = new Finger();
        Assert.That(f.W.Item.Find("item picture"), Is.Null, "nothing is chosen");
        f.Tap(f.W.Items, "items 1");
        f.Tap(f.W.Items, "items 1");
        long uid = EnchantWindowState.UidOf(f.W.State.Items[1]);
        Assert.That(f.R.Sent.OfType<ItemEnchantSelectRequest>().Select(p => p.Uid), Is.EqualTo(new[] { uid }), "the second tap asks nothing new");
        Assert.That(f.W.Item.Find("item picture"), Is.Null, "no values before the answer");
        Assert.That(f.Part(f.W.Materials, "enchant").Off, Is.True);
        f.R.Book.Apply(f.R.Info(uid));
        f.W.Settle();
        Assert.That(f.Part(f.W.Item, "item picture").Binding, Is.EqualTo(ItemEnchantDialogController.SelectedSlot));
        Assert.That(f.Part(f.W.Items, "items 1").Chosen, Is.True);
        Assert.That(f.Part(f.W.Materials, "enchant").Off, Is.False);
    }

    [GameData]
    [TestCase(1)]
    [TestCase(2)]
    public void OnAPhoneATwiceTappedButtonPaysOnce(byte mode)
    {
        var f = new Finger(mode);
        long uid = EnchantWindowState.UidOf(f.W.State.Items[0]);
        f.Choose(0, f.R.Info(uid, exp: mode));
        f.R.Sent.Clear();
        f.Enchant(); f.Enchant();
        Assert.That(f.Tries, Is.EqualTo(1));
        Assert.That(f.W.ShowsFilm, Is.False, "nothing is told before the server's answer");
        f.Pass(0.5);
        Assert.That(f.Part(f.W.Materials, "enchant").Off, Is.True, "the button waits");
        f.Enchant();
        Assert.That(f.Tries, Is.EqualTo(1));
        f.R.Book.Apply(Good(f.R, uid));
        f.W.Settle();
        Assert.That(f.W.ShowsFilm, Is.True);
    }

    [GameData]
    [Test]
    public void OnAPhoneTheBoxIsAskedOnceAndNoSendsNothing()
    {
        var f = new Finger();
        long uid = EnchantWindowState.UidOf(f.W.State.Items[0]);
        f.Choose(0, f.R.Info(uid, rates: new EnchantRates(40, 0, 25, 0, 0)));
        f.R.Sent.Clear();
        f.Enchant(); f.Enchant();
        Assert.That((f.R.Boxes.Count, f.Tries), Is.EqualTo((1, 0)));
        f.Answer(0, 1);
        f.W.Settle();
        Assert.That(f.R.Sent, Is.Empty, "no");
        f.Pass(0.5);        // a finger's second touch at once counts for nothing
        f.Enchant();
        Assert.That(f.R.Boxes, Has.Count.EqualTo(2), "asked again after a no");
        f.Answer(1, 0);
        Assert.That(f.Tries, Is.EqualTo(1), "yes");
    }

    [GameData]
    [Test]
    public void OnAPhoneThePageStaysAtTheCornerWithATalkOpen()
    {
        var f = new Finger();
        (f.R.C.LowerCutGlobalY, f.R.C.IllustGlobalX) = (() => 700, () => 640);
        f.R.C.Layout(f.R.Host.Player.StageW, f.R.Host.Player.StageH);
        var e = f.R.Host.Entity;
        Assert.That((Rt.ToNumber(f.R.Host.Get(e, "x")), Rt.ToNumber(f.R.Host.Get(e, "y"))), Is.EqualTo((0d, 0d)));
    }

    [GameData]
    [Test]
    public void OnAPhoneAnotherItemTakesTheOpenBoxBack()
    {
        var f = new Finger();
        long uid = EnchantWindowState.UidOf(f.W.State.Items[0]);
        f.Choose(0, f.R.Info(uid, rates: new EnchantRates(40, 0, 25, 0, 0)));
        f.R.Sent.Clear();
        f.Enchant();
        f.Tap(f.W.Items, "items 2");
        Assert.That(f.R.Taken, Is.EqualTo(f.R.Boxes).And.Count.EqualTo(1));
        f.Answer(0, 0);
        Assert.That(f.Tries, Is.Zero, "a yes to the box of the item before pays for nothing");
    }

    [GameData]
    [Test]
    public void OnAPhoneARefusedAttemptGivesTheButtonBackWithoutAResult()
    {
        var f = new Finger();
        long uid = EnchantWindowState.UidOf(f.W.State.Items[0]);
        f.Choose(0, f.R.Info(uid));
        f.Enchant();
        f.R.Book.Apply(new ItemEnchantMessage.Error(3));
        f.Pass(0.3);
        Assert.That(f.W.ShowsFilm, Is.False);
        Assert.That(f.Part(f.W.Materials, "enchant").Off, Is.False);
    }

    [GameData]
    [TestCase(true)]
    [TestCase(false)]
    public void OnAPhoneTheResultComesWithTheServersAnswerAndTheButtonAfterIt(bool good)
    {
        var f = new Finger();
        long uid = EnchantWindowState.UidOf(f.W.State.Items[0]);
        f.Choose(0, f.R.Info(uid));
        f.R.Sent.Clear();
        f.Enchant();
        f.R.Book.Apply(good ? Good(f.R, uid) : Bad(f.R, uid));
        f.W.Settle();
        Assert.That((f.W.State.Phase, f.W.State.Outcome != null), Is.EqualTo((EnchantPhase.Film, true)));
        Assert.That(f.W.Item.Parts.Any(p => p.Name == "item picture"), Is.False, "the film has the item's half");
        f.Enchant();
        Assert.That(f.Tries, Is.EqualTo(1), "no attempt during the film");
        for (int i = 0; i < 100; i++) f.Pass(1 / 20.0);
        Assert.That(f.W.State.Phase, Is.EqualTo(EnchantPhase.Done));
        Assert.That(f.W.Counting, Is.False, "at rest");
        var again = f.Part(f.W.Materials, "enchant");
        Assert.That((again.Off, again.Label), Is.EqualTo((false, "s_enchant_retry")));
        f.R.Sent.Clear();
        f.Enchant();
        Assert.That(f.R.Sent.OfType<ItemEnchantSelectRequest>().Count(), Is.EqualTo(1), "it is chosen again");
        Assert.That(f.Tries, Is.Zero);
    }

    [GameData]
    [Test]
    public void OnAPhoneAChangedBagIsTakenOver()
    {
        var f = new Finger();
        long uid = EnchantWindowState.UidOf(f.W.State.Items[0]);
        int have = 9;
        f.R.C.CountByTag = _ => have;
        f.Choose(0, f.R.Info(uid, ing: new[] { new EnchantIngredient(0, ItemTags.ByName("Onix"), 3) }));
        string Count() => string.Concat(f.Part(f.W.Materials, "material 0 count").Texts.Select(t => t.Text));
        string before = Count();
        have = 1;
        f.R.C.BagChanged();
        Assert.That(Count(), Is.Not.EqualTo(before));
        f.R.Inv.Remove(EnchantWindowState.UidOf(f.W.State.Items[2]));
        f.R.C.BagChanged();
        f.W.Settle();
        Assert.That(f.W.Items.Find("items 2"), Is.Null, "the item that left the bag left the list");
    }

    [GameData]
    [Test]
    public void OnAPhoneTheChargesAreTheOnesTheServerIsTold()
    {
        var f = new Finger();
        long uid = EnchantWindowState.UidOf(f.W.State.Items[0]);
        f.R.Inv[uid].Record.Enchant.FailStack = 10;
        f.Choose(0, f.R.Info(uid, failMode: 1));
        if (!f.W.State.HasStack) Assert.Ignore("this data has no charges to put in");
        f.R.Sent.Clear();
        f.Tap(f.W.Materials, "charge more");
        var told = f.R.Sent.OfType<ItemEnchantFailStackRequest>().ToList();
        Assert.That(told, Has.Count.EqualTo(1));
        f.Pass(0.4);
        f.Tap(f.W.Materials, "charge more");
        Assert.That(f.R.Sent.OfType<ItemEnchantFailStackRequest>().Count(), Is.EqualTo(1), "it waits for the answer to the first");
        f.R.Book.Apply(new ItemEnchantMessage.FailStackInfo(told[0].FailStack, told[0].FailStack, Array.Empty<long>(), new EnchantRates(30, 0, 0, 1, 0)));
        f.Pass(0.4);
        f.Tap(f.W.Materials, "charge more");
        Assert.That(f.R.Sent.OfType<ItemEnchantFailStackRequest>().Select(p => p.FailStack), Is.EqualTo(new[] { 1, 2 }));
    }

    [GameData]
    [Test]
    public void OnAPhoneBackClosesTheDetailsFirstAndThenTheWindow()
    {
        var f = new Finger();
        long uid = EnchantWindowState.UidOf(f.W.State.Items[0]);
        f.R.Sent.Clear();
        f.Hold(f.W.Items, "items 0");
        Assert.That(f.W.PopupName, Is.EqualTo("item"));
        Assert.That(f.R.Sent, Is.Empty, "holding an item does not choose it");
        Assert.That(f.R.C.EscapeKey(), Is.True);
        Assert.That((f.W.PopupName, f.R.Closed), Is.EqualTo(((string)null, 0)));
        f.R.C.EscapeKey();
        Assert.That(f.R.Closed, Is.EqualTo(1));
        f.R.C.EscapeKey();
        Assert.That(f.R.Closed, Is.EqualTo(1), "it closes once");
    }

    [GameData]
    [Test]
    public void OnAPhoneWhatAFailureGivesIsTold()
    {
        var f = new Finger();
        ((IEnchantWindow)f.W.Seam).Reward("title Onix x 3", 1200);
        f.W.Settle();
        Assert.That(f.W.Note.Hidden, Is.False);
        string told = string.Concat(f.W.Note.Parts.SelectMany(p => p.Texts).Select(t => t.Text));
        Assert.That(told, Does.Contain("Onix x 3").And.Contain("1,200"));
    }

    /// <summary>Every state on both phones: what a finger presses is large enough and inside its area, and nothing free lies on another.</summary>
    [GameData]
    [Test]
    public void OnAPhoneEveryButtonIsLargeEnoughAndApart([Values(1, 2)] int mode, [Values] bool small)
    {
        var f = new Finger((byte)mode, small ? SmallPhone : PhonePartsTests.Phone, items: 30);
        long uid = EnchantWindowState.UidOf(f.W.State.Items[0]);
        Look("nothing chosen");
        f.R.Inv[uid].Record.Enchant.FailStack = 10;
        f.Choose(0, f.R.Info(uid, exp: (short)mode, ing: new[] { new EnchantIngredient(0, ItemTags.ByName("Onix"), 3), new EnchantIngredient(0, ItemTags.ByName("ChaosOnix"), 3) }, resultCount: 2,
            options: new Dictionary<int, int> { [1] = 100, [26] = 60, [27] = 60 }, failMode: (byte)(mode == 1 ? 1 : 0)));
        Look("chosen");
        f.R.Book.Apply(Good(f.R, uid));
        Look("result");

        void Look(string state)
        {
            f.W.Settle();
            foreach (var a in f.W.Areas.Where(a => !a.Hidden))
            {
                foreach (var p in a.Parts.Where(p => p.Tap != null && p.Kind != PhoneKind.Slot).Concat(a.List?.Parts.Where(p => p.Tap != null) ?? Array.Empty<PhonePart>()))
                    Assert.That((p.Box.W >= f.W.M.Tap - 1, p.Box.H >= f.W.M.Tap - 1), Is.EqualTo((true, true)), $"{state}: {a.Name} {p.Name} {p.Box}, 7 mm are {f.W.M.Tap}");
                foreach (var p in a.Parts) Assert.That(a.Box.Has(p.Box), Is.True, $"{state}: {p.Name} {p.Box} in {a.Name} {a.Box}");
                var free = a.Parts.Where(p => p.Kind is PhoneKind.Button or PhoneKind.Slot).ToList();
                for (int i = 0; i < free.Count; i++)
                    for (int k = i + 1; k < free.Count; k++)
                        Assert.That(free[i].Box.Meets(free[k].Box), Is.False, $"{state}: {free[i].Name} and {free[k].Name}");
                if (a.List?.Parts.Count > 0)
                    foreach (var p in free) Assert.That(p.Box.Meets(a.List.View), Is.False, $"{state}: {p.Name} and the list of {a.Name}");
            }
        }
    }
}
