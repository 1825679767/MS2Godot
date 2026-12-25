using Ms2.Ui.Phone;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Touch;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The same dialog with the window the engine draws in the place of its movie (<see cref="EnchantWindowHost"/>).</summary>
public partial class ItemEnchantDialogTests
{
    static void Ticks(Rig r, int n) { for (int i = 0; i < n; i++) { r.N.Player.Tick(); r.N.Advance(1 / 60.0); } }
    static void ClickOn(Rig r, EnchantPart part, int index = 0)
    {
        var (x, y) = part == EnchantPart.Enchant ? (EnchantWindow.ButtonX + 9, EnchantWindow.ButtonY + 9) : r.N.Window.PlaceOf(new(part, index));
        r.N.Window.MouseDown(x + 5, y + 5);
        r.N.Window.MouseUp(x + 5, y + 5, false);
    }

    [GameData]
    [Test]
    public void NativeWindow_StandsWhereTheMovieStands()
    {
        var (n, m) = (new Rig(native: true), new Rig());
        var (a, b) = ((AsDisplayObject)n.Host.Entity, (AsDisplayObject)m.Host.Entity);
        Assert.That(a.LocalToGlobal(0, 0), Is.EqualTo(b.LocalToGlobal(0, 0)));
    }

    [GameData]
    [Test]
    public void NativeWindow_AnEnchantFromTheChoiceToTheNextOne([Values] bool good)
    {
        var r = new Rig(before: x => { x.Add(5, 3); x.Add(6, 3); }, native: true);
        var w = r.N.Window;
        Assert.That(w.Items, Has.Count.EqualTo(2));
        long uid = EnchantWindowState.UidOf(w.Items[0]);
        r.Sent.Clear();
        ClickOn(r, EnchantPart.Item);
        ClickOn(r, EnchantPart.Item);
        Assert.That(r.Sent.OfType<ItemEnchantSelectRequest>().Count(), Is.EqualTo(1));
        Assert.That((w.Phase, w.Marked), Is.EqualTo((EnchantPhase.Empty, uid)));
        r.Book.Apply(r.Info(uid));
        Ticks(r, 60);
        Assert.That((w.Phase, w.Shown.Uid, w.Read(w.Shown.EnchantItem, new()).Empty), Is.EqualTo((EnchantPhase.Chosen, (long?)uid, false)));
        r.Sent.Clear();
        ClickOn(r, EnchantPart.Enchant);
        ClickOn(r, EnchantPart.Enchant);
        Ticks(r, 30);
        ClickOn(r, EnchantPart.Enchant);
        Assert.That(r.Sent.OfType<ItemEnchantRequest>().Count(), Is.EqualTo(1), "a second click never pays twice");
        Assert.That(w.Film, Is.EqualTo(-1), "no result before the answer");
        r.Book.Apply(good ? new ItemEnchantMessage.Success(uid, r.Inv[uid].Record, new Dictionary<int, int> { [1] = 100 }) : new ItemEnchantMessage.Failure(uid, r.Inv[uid].Record, 0, 0, 0, 0));
        Assert.That((w.Filming, w.Outcome.Success), Is.EqualTo((true, good)));
        Ticks(r, 40);
        ClickOn(r, EnchantPart.Enchant);
        ClickOn(r, EnchantPart.Item);
        Assert.That(r.Sent.OfType<ItemEnchantRequest>().Count() + r.Sent.OfType<ItemEnchantSelectRequest>().Count(), Is.EqualTo(1));
        Ticks(r, 60);
        Assert.That(w.Phase, Is.EqualTo(EnchantPhase.Done));
        Assert.That(r.Sent.OfType<ItemEnchantStepRequest>().Count(s => s.Type == 3), Is.EqualTo(1));
        r.Sent.Clear();
        ClickOn(r, EnchantPart.Enchant);
        Assert.That((r.Sent.OfType<ItemEnchantSelectRequest>().Count(), r.Sent.OfType<ItemEnchantRequest>().Count()), Is.EqualTo((1, 0)));
        r.Book.Apply(r.Info(uid));
        Assert.That((w.Phase, w.Outcome), Is.EqualTo((EnchantPhase.Chosen, (EnchantResult)null)));
    }

    [GameData]
    [Test]
    public void NativeWindow_AStillScrollBarsArrowKeepsAFinger()
    {
        (WindowLook Arrow, WindowLook Track) Bar(int items)
        {
            var r = new Rig(before: x => { for (int i = 0; i < items; i++) x.Add(5 + i, 3); }, native: true);
            Ticks(r, 60);
            WindowLook At(double down)
            {
                var (x, y) = ((AsDisplayObject)r.Host.Entity).LocalToGlobal(EnchantWindow.ScrollX + 12, EnchantWindow.ItemsY + EnchantWindow.ArrowHeight + down);
                return r.N.Look(x, y);
            }
            return (At(EnchantWindow.TrackHeight + 10), At(EnchantWindow.TrackHeight - 8));
        }
        var (still, track) = Bar(2);
        Assert.That((still.Hit, still.Off), Is.EqualTo((FingerHit.None, true)), "nothing to scroll: the arrow takes the finger from the items");
        Assert.That((track.Hit, track.Off), Is.EqualTo((FingerHit.None, false)), "the track is no button and leaves it to them");
        (still, track) = Bar(60);
        Assert.That((still.Hit, still.Off, track.Hit, track.Off), Is.EqualTo((FingerHit.Target, false, FingerHit.Target, false)));
    }

    [GameData]
    [Test]
    public void NativeWindow_ARefusalGivesTheButtonBack()
    {
        var r = new Rig(before: x => x.Add(5, 3), native: true);
        r.Book.Select(5);
        r.Book.Apply(r.Info(5));
        Ticks(r, 60);
        ClickOn(r, EnchantPart.Enchant);
        Assert.That(r.N.Window.ButtonOn, Is.False);
        r.Book.Apply(new ItemEnchantMessage.Error(3));
        Ticks(r, 2);
        Assert.That((r.N.Window.ButtonOn, r.N.Window.Film), Is.EqualTo((true, -1)));
    }

    [GameData]
    [Test]
    public void NativeWindow_TakesOverABagChange()
    {
        var r = new Rig(before: x => { x.Add(5, 3); x.Add(6, 3); }, native: true);
        r.Inv.Remove(6);
        r.C.BagChanged();
        Assert.That(r.N.Window.Items, Is.EqualTo(new[] { ItemEnchantDialogController.BagName(5) }));
        r.Book.Select(5);
        r.Book.Apply(r.Info(5));
        Ticks(r, 60);
        ClickOn(r, EnchantPart.Enchant);
        r.Add(7, 1);
        r.C.BagChanged();
        Assert.That(r.N.Window.Items, Has.Count.EqualTo(1), "not while the enchant is out");
        r.Book.Apply(new ItemEnchantMessage.Error(3));
        Ticks(r, 2);
        Assert.That(r.N.Window.Items, Has.Count.EqualTo(2));
    }

    /// <summary>A peachy try has no film: its answer can be here before the second click of a double click.</summary>
    [GameData]
    [Test]
    public void NativeWindow_ADoubleClickPaysForOnePeachyTry()
    {
        var r = new Rig(2, x => x.Add(5, 3), native: true);
        r.Book.Select(5);
        r.Book.Apply(r.Info(5, exp: 2));
        Ticks(r, 60);
        ClickOn(r, EnchantPart.Enchant);
        r.Book.Apply(new ItemEnchantMessage.ChargeChanged(5, 2000));
        Ticks(r, 6);
        ClickOn(r, EnchantPart.Enchant);
        Assert.That(r.Sent.OfType<ItemEnchantExpRequest>().Count(), Is.EqualTo(1));
        Ticks(r, 30);
        ClickOn(r, EnchantPart.Enchant);
        Assert.That(r.Sent.OfType<ItemEnchantExpRequest>().Count(), Is.EqualTo(2));
    }

    [GameData]
    [Test]
    public void NativeWindow_ADoubleClickOnTheRetryPaysNothing()
    {
        var r = new Rig(before: x => x.Add(5, 3), native: true);
        r.Book.Select(5);
        r.Book.Apply(r.Info(5));
        Ticks(r, 60);
        ClickOn(r, EnchantPart.Enchant);
        r.Book.Apply(new ItemEnchantMessage.Failure(5, r.Inv[5].Record, 0, 0, 0, 1));
        Ticks(r, 240);
        ClickOn(r, EnchantPart.Enchant);
        r.Book.Apply(r.Info(5));
        Ticks(r, 6);
        ClickOn(r, EnchantPart.Enchant);
        Assert.That(r.Sent.OfType<ItemEnchantRequest>().Count(), Is.EqualTo(1), "the new chance was not seen yet");
    }

    [GameData]
    [Test]
    public void NativeWindow_ReleasedGivesTheMovieBack()
    {
        var r = new Rig(native: true);
        r.N.Release();
        Assert.That(r.C.Native, Is.Null);
    }
}
