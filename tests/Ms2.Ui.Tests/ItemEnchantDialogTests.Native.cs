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
    public void NativeWindow_AnItemThatIsSoldLeavesThePanel()
    {
        var r = new Rig(before: x => { x.Add(5, 3); x.Add(6, 3); }, native: true);
        r.Book.Select(5);
        r.Book.Apply(r.Info(5));
        Ticks(r, 60);
        r.Inv.Remove(5);
        r.C.BagChanged();
        Assert.That((r.N.Window.Phase, r.N.Window.ButtonOn, r.Book.SelectedUid, r.Book.Ready), Is.EqualTo((EnchantPhase.Empty, false, 0L, false)));
        Assert.That(r.N.Window.Catalysts, Is.Empty);
    }

    /// <summary>An item at the last level: nothing is asked for it but the smith's line, so nothing is waited for either. The window is
    /// at rest and empty, by a click in the list and by the retry after the enchant that got it there.</summary>
    [GameData]
    [Test]
    public void AnItemAtTheLastLevelLeavesTheWindowAtRest([Values(Look.Native, Look.Phone)] Look look, [Values] bool retry)
    {
        var r = Drawn(look, before: x => x.Add(5, retry ? 14 : 15));
        r.Book.CanEnchantItem = i => i.EnchantLevel < 15;
        var s = StateOf(r);
        if (retry)
        {
            r.Book.Select(5);
            r.Book.Apply(r.Info(5));
            Play(r, 60);
            s.Press();
            var after = new EquipItem { Id = r.Inv[5].ItemId, Uid = 5 };
            after.Enchant.Level = 15; after.Enchant.Version = 1; after.Options.Stat[0][1] = 200;
            r.Book.StoreItem = _ => r.Inv[5].EnchantLevel = 15;
            r.Book.Apply(new ItemEnchantMessage.Success(5, after, new Dictionary<int, int> { [1] = 100 }));
            Play(r, 400);
            Assert.That((s.Phase, r.Inv[5].EnchantLevel), Is.EqualTo((EnchantPhase.Done, 15)));
            r.Sent.Clear();
            s.Press();
        }
        else s.ChooseItem(5);
        Assert.That(r.Sent.OfType<ItemEnchantTalkRequest>().Count(), Is.EqualTo(1), "the smith tells why");
        Assert.That(r.Sent.OfType<ItemEnchantSelectRequest>(), Is.Empty);
        Assert.That((r.Book.Waits, s.Phase, s.ButtonOn, s.Marked, s.CanChoose), Is.EqualTo((EnchantWait.None, EnchantPhase.Empty, false, 0L, true)));
        Play(r, 60);
        Assert.That(r.N?.Window.Counting ?? r.P.Window.Counting, Is.False, "nothing runs");
        r.Sent.Clear();
        s.Press();
        Assert.That(r.Sent, Is.Empty);
    }

    public enum Look { Movie, Native, Phone }

    static Rig Drawn(Look look, Rig after = null, Action<Rig> before = null) =>
        new(before: before, native: look == Look.Native, phone: look == Look.Phone ? new PhoneScreen(2400, 1080, 400) : null, after: after);

    static EnchantWindowState StateOf(Rig r) => r.N?.Window ?? r.P?.Window.State;

    static void Play(Rig r, int ticks)
    {
        for (int i = 0; i < ticks; i++)
        {
            r.Host.Player.Tick();
            r.N?.Advance(1 / 60.0);
            if (r.P != null) { r.Now += 1 / 60.0; r.P.Advance(1 / 60.0); }
        }
    }

    /// <summary>The window is drawn another way while an enchant is out: what is paid stays, nothing is asked again, and the answer is
    /// shown in the new one.</summary>
    [GameData]
    [Test]
    public void AWindowDrawnAnotherWayGetsTheAnswer([Values] Look from, [Values] Look to, [Values] bool early)
    {
        var old = Drawn(from, before: x => x.Add(5, 3));
        old.Book.Select(5);
        old.Book.Apply(old.Info(5));
        Play(old, 60);
        old.C.OnCallback("onEnchant", Array.Empty<object>());
        var after = new EquipItem { Id = old.Inv[5].ItemId, Uid = 5 };
        after.Enchant.Level = 4; after.Enchant.Version = 1; after.Options.Stat[0][1] = 200;
        void Answer() => old.Book.Apply(new ItemEnchantMessage.Success(5, after, new Dictionary<int, int> { [1] = 100 }));
        if (early) { Answer(); Play(old, 20); }
        var stored = new List<EquipItem>();
        old.Book.StoreItem = stored.Add;
        old.Sent.Clear();

        var r = Drawn(to, old);
        Assert.That((r.Sent.Count, r.Book.IsOpen, r.Book.SelectedUid), Is.EqualTo((0, true, 5L)));
        if (!early)
        {
            Assert.That(r.Book.Waits, Is.EqualTo(EnchantWait.Enchant));
            Play(r, 30);
            r.C.OnCallback("onEnchant", Array.Empty<object>());
            Assert.That(r.Sent.OfType<ItemEnchantRequest>(), Is.Empty, "not paid again");
            if (StateOf(r) is { } s) Assert.That((s.Phase, s.ButtonOn), Is.EqualTo((EnchantPhase.Chosen, false)));
            Answer();
        }
        if (StateOf(r) is { } film) Assert.That((film.Phase, film.Outcome.Success, film.Outcome.Diff), Is.EqualTo((EnchantPhase.Film, true, true)));
        Assert.That(stored, Is.Empty, "the bag tells nothing before the film's end");
        Play(r, 400);
        if (StateOf(r) is { } done) Assert.That(done.Phase, Is.EqualTo(EnchantPhase.Done));
        Assert.That(r.Sent.OfType<ItemEnchantStepRequest>().Count(s => s.Type == 3), Is.EqualTo(1), "the smith hears of the result once");
        Assert.That(stored, Is.EqualTo(new[] { after }));
    }

    [GameData]
    [Test]
    public void AWindowDrawnAnotherWayGoesOnWithWhatIsChosen([Values] Look from, [Values] Look to)
    {
        var old = Drawn(from, before: x => { x.Add(5, 3); x.Add(6, 3); });
        old.Book.Select(5);
        old.Book.Apply(old.Info(5, failMode: 1));
        old.Book.Apply(new ItemEnchantMessage.FailStackInfo(0, 1, new long[] { 6 }, new EnchantRates(40, 0, 0, 10, 0)));
        Play(old, 60);
        old.Sent.Clear();
        var r = Drawn(to, old);
        Assert.That(r.Sent, Is.Empty, "what is put in stays, on the server too");
        Assert.That(r.Book.FailStackUids, Is.EqualTo(new long[] { 6 }));
        if (StateOf(r) is { } s) Assert.That((s.Phase, s.IsPut(6)), Is.EqualTo((EnchantPhase.Chosen, true)));
        Play(r, 60);
        r.C.OnCallback("onEnchant", Array.Empty<object>());
        r.Book.Apply(new ItemEnchantMessage.Failure(5, r.Inv[5].Record, 0, 0, 0, 1));
        Play(r, 400);
        r.Sent.Clear();
        var last = Drawn(from, r);
        Assert.That(last.Sent.OfType<ItemEnchantSelectRequest>(), Is.EqualTo(new[] { new ItemEnchantSelectRequest(1, 5) }), "what was paid is spent: the item is chosen again");
    }

    /// <summary>A movie that goes without a close (the scene ends, another look takes over) leaves nothing behind: no window hears the
    /// next answers, none of its questions stays, and what it followed is let go once.</summary>
    [GameData]
    [Test]
    public void AWindowThatGoesWithoutACloseLetsTheBookGo([Values] Look look, [Values] bool handsOver)
    {
        var r = Drawn(look, before: x => x.Add(5, 3));
        int gone = 0;
        r.C.Gone += () => gone++;
        r.Book.Select(5);
        r.Book.Apply(r.Info(5));
        r.Boxes.Clear();
        r.C.Step(EnchantStep.AskBindingCharacter);
        if (handsOver) r.C.HandOver();
        r.Host.Unload();
        Assert.That((gone, r.Book.IsOpen, r.Taken.Count), Is.EqualTo((1, handsOver, 1)));
        r.Sent.Clear();
        r.Boxes.Single().Callback(0, r.Boxes[0]);
        Assert.That(r.Sent, Is.Empty, "a window that is gone pays nothing");
        int heard = 0;
        r.C.NoticeText += _ => heard++;
        r.Book.Apply(new ItemEnchantMessage.Error(3));
        r.C.Close();
        Assert.That((heard, gone), Is.EqualTo((0, 1)));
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
