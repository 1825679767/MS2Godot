using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Phone;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The Change Attributes window laid out for fingers, over the same controller as the desktop window.</summary>
public partial class ItemRemakeOptionDialogTests
{
    /// <summary>A finger on the phone's window.</summary>
    sealed class Finger
    {
        public readonly Rig R;
        public PhoneRemakeWindow W => R.P.Window;

        public Finger(PhoneScreen? on = null, bool locks = false)
        {
            R = new Rig(phone: on ?? PhonePartsTests.Phone);
            if (locks) { R.ByTag[0x66] = 1; R.Model.Features.UnionWith(new[] { 0x89, 0x8a, 0x8b }); }
            R.AddGood(41); R.AddGood(42);
            R.Open();
            W.Settle();
        }

        public PhonePart Part(PhoneArea area, string name)
        {
            W.Settle();
            var p = area.Find(name);
            Assert.That(p, Is.Not.Null, name + " is there");
            return p;
        }

        public void Tap(PhoneArea area, string name)
        {
            var p = Part(area, name);
            bool still = area.Parts.Contains(p);
            if (!still) area.List.Show(p);
            var b = still ? p.Box : p.Box.Moved(area.List.View.X, area.List.View.Y - area.List.Scroll.Offset);
            W.MouseDown(b.X + b.W / 2.0, b.Y + b.H / 2.0);
            W.MouseUp(b.X + b.W / 2.0, b.Y + b.H / 2.0, false);
            R.Now += 50;
            W.Settle();
        }

        public void Run(int ticks)
        {
            for (int i = 0; i < ticks; i++) { R.Now += 17; W.Advance(1 / 60.0); }
            W.Settle();
        }

        public void Change() => Tap(W.Materials, "change");
        public PhonePart Button => Part(W.Materials, "change");
        public void Choose(int place = 0, long uid = 41) { Tap(W.Items, "items " + place); R.Accept(uid); Run(60); }
        public void Roll() { R.Rolled(41); Run(130); }
        /// <summary>The attributes a part shows, without their title.</summary>
        public static string TextOf(PhonePart p) => string.Join(" ", string.Join(" ", p.Texts.Skip(1).Select(t => t.Text)).Split(' ', System.StringSplitOptions.RemoveEmptyEntries));
    }

    [GameData]
    [Test]
    public void OnAPhoneATwiceTappedChangePaysOnce()
    {
        var f = new Finger();
        Assert.That(f.Button.Off, Is.True, "nothing is chosen");
        f.Tap(f.W.Items, "items 0"); f.Tap(f.W.Items, "items 0");
        Assert.That(f.R.Sent, Has.Count.EqualTo(1), "the second tap asks nothing new");
        Assert.That(f.W.Item.Find("item picture"), Is.Null, "no values before the answer");
        f.R.Accept(41);
        f.Run(60);
        Assert.That(f.Part(f.W.Item, "item picture").Binding, Is.EqualTo(ItemRemakeOptionDialogController.SelectedSlot));
        f.Change(); f.Change();
        f.Run(30);
        f.Change();
        Assert.That(f.R.Sent.Select(Hex), Is.EqualTo(new[] { Hex(ChangeAttributesRequest.Remake(41)) }));
        Assert.That((f.W.ShowsFilm, f.Button.Off), Is.EqualTo((false, true)), "nothing is told before the server's answer");
        f.R.Rolled(41);
        f.W.Settle();
        Assert.That(f.W.ShowsFilm, Is.True);
        Assert.That(f.W.Items.Find("set 0"), Is.Null, "the sets wait for the film");
    }

    /// <summary>The attribute lines of a box: the ones with a value (its title has none).</summary>
    static uint Rows(string text) => (uint)System.Linq.Enumerable.Count(System.Text.RegularExpressions.Regex.Replace(text, "<[^>]*>", "").Split('\n'), l => System.Linq.Enumerable.Any(l, char.IsDigit));

    [GameData]
    [TestCase(0)]
    [TestCase(1)]
    public void OnAPhoneTheChosenSetIsAppliedOnce(int set)
    {
        var f = new Finger();
        f.Choose(); f.Change(); f.Roll();
        f.R.Sent.Clear();
        var o = f.W.State.Outcome;
        Assert.That((o.BeforeCount, o.AfterCount), Is.EqualTo((Rows(o.Before), Rows(o.After))).And.Not.EqualTo((0u, 0u)), "each set comes with its number of attributes: " + o.Before);
        Assert.That((f.Part(f.W.Items, "set 0").Chosen, f.Part(f.W.Items, "set 1").Chosen), Is.EqualTo((true, false)), "the old set is chosen first");
        Assert.That(Finger.TextOf(f.Part(f.W.Items, "set 0")), Is.Not.EqualTo(Finger.TextOf(f.Part(f.W.Items, "set 1"))).And.Not.Empty);
        f.Tap(f.W.Items, "set " + set);
        Assert.That(f.R.Sent, Is.Empty, "a tap only chooses");
        Assert.That(f.Part(f.W.Items, "set " + set).Chosen, Is.True);
        string chosen = Finger.TextOf(f.Part(f.W.Items, "set " + set));
        f.Change(); f.Change();
        Assert.That(f.R.Sent.Select(Hex), Is.EqualTo(new[] { set == 0 ? Hex(ChangeAttributesRequest.Keep()) : Hex(ChangeAttributesRequest.Apply(41)) }));
        if (set == 1) f.R.Applied(41);
        f.Run(130);
        Assert.That(f.W.State.Phase, Is.EqualTo(RemakePhase.Applied));
        Assert.That(Finger.TextOf(f.Part(f.W.Item, "kept")), Is.EqualTo(chosen), "the item shows what was kept");
        Assert.That(f.W.State.Kept.OptionCount, Is.EqualTo(set == 0 ? o.BeforeCount : o.AfterCount));
        Assert.That(f.W.Items.Find("items 0"), Is.Not.Null, "the bag is back");
    }

    /// <summary>One attribute is locked at a time; the box about it is asked once, no sends nothing, yes sends once.</summary>
    [GameData]
    [Test]
    public void OnAPhoneALockIsAskedAboutOnce()
    {
        var f = new Finger(locks: true);
        f.Choose();
        f.Tap(f.W.Item, "lock 1");
        f.Tap(f.W.Item, "lock 0");
        Assert.That(f.W.State.Locked, Is.Zero);
        Assert.That((f.Part(f.W.Item, "lock 0").Look, f.Part(f.W.Item, "lock 1").Look), Is.EqualTo((PhoneLook.CardOn, PhoneLook.Card)));
        f.Change(); f.Change();
        Assert.That((f.R.Boxes.Count, f.R.Sent.Count), Is.EqualTo((1, 0)));
        f.R.Boxes[0].Callback(1, f.R.Boxes[0]);
        f.Run(30);
        Assert.That(f.R.Sent, Is.Empty);
        f.Change();
        Assert.That(f.R.Boxes, Has.Count.EqualTo(2));
        f.R.Boxes[1].Callback(0, f.R.Boxes[1]);
        f.Run(30);
        f.Change();
        Assert.That((f.R.Boxes.Count, f.R.Sent.Count), Is.EqualTo((2, 1)));
        f.Tap(f.W.Item, "lock 1");
        Assert.That(f.W.State.Locked, Is.Zero, "what is paid for is not changed");
    }

    [GameData]
    [Test]
    public void OnAPhoneARefusedChangeGivesTheButtonBack()
    {
        var f = new Finger();
        f.Choose(); f.Change();
        f.R.Error(0, 1);
        f.Run(30);
        Assert.That((f.Button.Off, f.W.ShowsFilm, f.R.Notices.Count), Is.EqualTo((false, false, 1)));
        f.Change();
        Assert.That(f.R.Sent, Has.Count.EqualTo(2), "it can be tried again");
    }

    [GameData]
    [Test]
    public void OnAPhoneTheCloseButtonEndsTheTalkAndReopeningDoesNot()
    {
        var f = new Finger();
        int left = 0;
        f.R.C.Leave = () => left++;
        f.W.CloseAsked();
        Assert.That((left, f.R.C.IsClosed, f.R.ClosedCount), Is.EqualTo((1, true, 1)));
        var g = new Finger();
        g.R.C.Leave = () => left++;
        g.R.C.Close();
        Assert.That(left, Is.EqualTo(1));
    }

    /// <summary>The PC's window stands beside the open talk, a phone's page fills the screen: it stays at the corner.</summary>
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

    /// <summary>Every part stands inside its area on every screen, in each state, and the button is large enough for a thumb.</summary>
    [GameData]
    [Test]
    public void OnAPhoneEveryPartIsInsideItsArea([Values(720, 1080, 1440)] int height, [Values] bool locks)
    {
        var f = new Finger(height switch { 720 => new PhoneScreen(1280, 720, 267), 1080 => new PhoneScreen(2400, 1080, 400), _ => new PhoneScreen(3120, 1440, 512) }, locks);
        void All(string when)
        {
            f.W.Settle();
            foreach (var a in f.W.Areas)
            {
                foreach (var p in a.Parts) Assert.That(a.Box.Has(p.Box), Is.True, $"{when}: {p.Name} in {a.Name}");
                if (a.List == null) continue;
                foreach (var p in a.List.Parts) Assert.That(p.Box.X >= 0 && p.Box.Right <= a.List.View.W, Is.True, $"{when}: {p.Name} in the list of {a.Name}");
            }
            Assert.That(f.Button.Box.H, Is.GreaterThanOrEqualTo(f.W.M.Tap), when);
        }
        All("empty");
        f.Choose(); All("chosen");
        f.Change();
        if (f.R.Boxes.Count > 0) f.R.Boxes[0].Callback(0, f.R.Boxes[0]);
        f.Roll(); All("choice");
        f.Change(); f.Run(130); All("kept");
    }

    /// <summary>An attribute's range is not divided between two lines, and the counts of the materials are of one size.</summary>
    [GameData]
    [Test]
    public void OnAPhoneARangeStaysInOneLineAndTheCountsAreOfOneSize([Values] bool locks)
    {
        var f = new Finger(new PhoneScreen(1280, 720, 267), locks);
        void Whole(PhonePart p)
        {
            foreach (var line in p.Texts.GroupBy(t => t.Y))
            {
                string text = string.Concat(line.Select(t => t.Text));
                Assert.That(text.Count(c => c == '('), Is.EqualTo(text.Count(c => c == ')')), text);
            }
        }
        f.Tap(f.W.Items, "items 0");
        f.R.Accept(41, new(40100001, 0, 4), new(40100002, 0, 12345), new(40100003, 0, 7));
        f.Run(60);
        foreach (var p in f.W.Item.List?.Parts ?? new()) Whole(p);
        var counts = f.W.Materials.Parts.Where(p => p.Name.EndsWith(" count")).SelectMany(p => p.Texts).ToList();
        Assert.That(counts.Select(t => t.Y).Count(), Is.GreaterThanOrEqualTo(3));
        Assert.That(counts.Select(t => t.Size).Distinct().Count(), Is.EqualTo(1));
        f.Change();
        if (f.R.Boxes.Count > 0) f.R.Boxes[0].Callback(0, f.R.Boxes[0]);
        f.Roll();
        for (int i = 0; i < 2; i++) Whole(f.Part(f.W.Items, "set " + i));
    }
}
