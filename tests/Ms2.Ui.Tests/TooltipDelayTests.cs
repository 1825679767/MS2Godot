using Ms2.Avm2;
using Ms2.Avm2.Flash;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The tooltip delay option (<see cref="TooltipDelay"/>, applied by <see cref="TooltipController"/>): Classic keeps
/// the movie's own delays (labels 300 ms, items at once), Instant shows every tooltip at once, Smooth waits 100 ms for the
/// first and shows the next at once while the pointer moves on within 250 ms of the last one closing.</summary>
[NonParallelizable]
[DataFixture]
public class TooltipDelayTests
{
    [TearDown]
    public void Drop()
    {
        TooltipDelay.Mode = TooltipDelay.Classic;
        UiHost.Tooltips = null;
    }

    [Test]
    public void EachModesWait()
    {
        Assert.That(TooltipDelay.Wait(TooltipDelay.Classic, double.PositiveInfinity), Is.Null, "classic: the movie's own");
        Assert.That(TooltipDelay.Wait(TooltipDelay.Classic, 10), Is.Null);
        Assert.That(TooltipDelay.Wait(TooltipDelay.Instant, double.PositiveInfinity), Is.EqualTo(0));
        Assert.That(TooltipDelay.Wait(TooltipDelay.Smooth, double.PositiveInfinity), Is.EqualTo(100), "smooth: the first");
        Assert.That(TooltipDelay.Wait(TooltipDelay.Smooth, 0), Is.EqualTo(0), "smooth: closed this moment");
        Assert.That(TooltipDelay.Wait(TooltipDelay.Smooth, 250), Is.EqualTo(0), "smooth: within the grace");
        Assert.That(TooltipDelay.Wait(TooltipDelay.Smooth, 251), Is.EqualTo(100), "smooth: past the grace");
    }

    static Dictionary<string, object> Rect(double x, double y) => new() { ["x"] = x, ["y"] = y, ["width"] = 40.0, ["height"] = 20.0 };
    static Dictionary<string, object> Label(string text) => new(AsTooltip.Text(text));

    static bool Shown(TooltipPlacementTests.Movie m, int id)
    {
        var t = m.C.TooltipById(id);
        Assert.That(t, Is.Not.Null, "tooltip " + id);
        return t.visible;
    }

    static void Destroy(TooltipPlacementTests.Movie m, int id) => m.C.Call("destroyTooltip", new object[] { id });

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void ClassicKeepsTheMoviesDelays(string env)
    {
        // TooltipLabel.setData: hidden, then shown after onDelay (300); an item tooltip has no delay and is drawn at create
        var m = TooltipPlacementTests.Movie.Open(720);
        m.Create(1, Label("Hello"), Rect(600, 300));
        Assert.That(Shown(m, 1), Is.False, "a label: hidden at create");
        m.P.AdvanceTime(250);
        Assert.That(Shown(m, 1), Is.False, "a label: hidden at 250 ms");
        m.P.AdvanceTime(60);
        Assert.That(Shown(m, 1), Is.True, "a label: shown after 300 ms");
        Destroy(m, 1);
        m.Create(2, TooltipPlacementTests.ItemData(), Rect(600, 300));
        Assert.That(Shown(m, 2), Is.True, "an item: shown at create, no frame needed");
        Assert.That(m.Bounds(2).H, Is.GreaterThan(100), "an item: drawn at create");
        Assert.That(m.Errors, Is.Empty, string.Join("; ", m.Errors));
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void InstantShowsEveryTooltipAtOnce(string env)
    {
        TooltipDelay.Mode = TooltipDelay.Instant;
        var m = TooltipPlacementTests.Movie.Open(720);
        m.Create(1, Label("Hello"), Rect(600, 300));
        Assert.That(Shown(m, 1), Is.True, "a label: shown at create");
        m.P.AdvanceTime(500);
        Assert.That(Shown(m, 1), Is.True, "a label: still shown");
        m.Create(2, TooltipPlacementTests.ItemData(), Rect(600, 300));
        Assert.That(Shown(m, 2), Is.True, "an item: shown at create");
        Assert.That(m.Errors, Is.Empty, string.Join("; ", m.Errors));
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void SmoothWaitsForTheFirstAndShowsTheNextAtOnce(string env)
    {
        TooltipDelay.Mode = TooltipDelay.Smooth;
        var m = TooltipPlacementTests.Movie.Open(720);
        var item = TooltipPlacementTests.ItemData();
        m.Create(1, item, Rect(600, 300));
        Assert.That(Shown(m, 1), Is.False, "the first item: hidden at create");
        m.P.AdvanceTime(60);
        Assert.That(Shown(m, 1), Is.False, "the first item: hidden at 60 ms");
        m.P.AdvanceTime(50);
        Assert.That(Shown(m, 1), Is.True, "the first item: shown after 100 ms");
        Destroy(m, 1);
        m.P.AdvanceTime(200);
        m.Create(2, item, Rect(640, 300));
        Assert.That(Shown(m, 2), Is.True, "the next slot within 250 ms: shown at create");
        Destroy(m, 2);
        m.P.AdvanceTime(400);
        m.Create(3, Label("Hello"), Rect(600, 300));
        Assert.That(Shown(m, 3), Is.False, "a label past the grace: hidden at create");
        m.P.AdvanceTime(110);
        Assert.That(Shown(m, 3), Is.True, "a label: shown after 100 ms, not the movie's 300");
        Destroy(m, 3);
        m.P.AdvanceTime(100);
        m.Create(4, Label("Hello"), Rect(640, 300));
        Assert.That(Shown(m, 4), Is.True, "a label within the grace: shown at create");
        m.Create(5, item, Rect(700, 300));
        Destroy(m, 5);
        Assert.That(m.Errors, Is.Empty, string.Join("; ", m.Errors));
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void ATooltipClosedBeforeItShowedStartsNoGrace(string env)
    {
        // a sweep over a bag: each slot's tooltip closes while it still waits, so the next slot waits its own 100 ms
        TooltipDelay.Mode = TooltipDelay.Smooth;
        var m = TooltipPlacementTests.Movie.Open(720);
        var item = TooltipPlacementTests.ItemData();
        m.Create(1, item, Rect(600, 300));
        m.P.AdvanceTime(20);
        Destroy(m, 1);
        m.P.AdvanceTime(5);
        m.Create(2, item, Rect(640, 300));
        Assert.That(Shown(m, 2), Is.False, "the next slot: hidden at create");
        m.P.AdvanceTime(60);
        Assert.That(Shown(m, 2), Is.False, "the next slot: hidden at 60 ms");
        m.P.AdvanceTime(50);
        Assert.That(Shown(m, 2), Is.True, "the next slot: shown after 100 ms");
        Destroy(m, 2);
        m.P.AdvanceTime(400);
        // a label closed while it waits on its own onDelay timer did not show either
        m.Create(3, Label("Hello"), Rect(600, 300));
        m.P.AdvanceTime(20);
        Destroy(m, 3);
        m.P.AdvanceTime(5);
        m.Create(4, item, Rect(640, 300));
        Assert.That(Shown(m, 4), Is.False, "after a label that never showed: hidden at create");
        Destroy(m, 4);
        Assert.That(m.Errors, Is.Empty, string.Join("; ", m.Errors));
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void AWaitingTooltipIsNotAShownOne(string env)
    {
        // a second tooltip made while the first still waits: none shows yet, so the second waits as well
        TooltipDelay.Mode = TooltipDelay.Smooth;
        var m = TooltipPlacementTests.Movie.Open(720);
        var item = TooltipPlacementTests.ItemData();
        m.Create(1, item, Rect(600, 300));
        m.P.AdvanceTime(20);
        m.Create(2, item, Rect(640, 300));
        Assert.That(Shown(m, 2), Is.False, "the second: hidden at create");
        m.P.AdvanceTime(110);
        Assert.That(Shown(m, 1), Is.True, "the first: shown after its 100 ms");
        Assert.That(Shown(m, 2), Is.True, "the second: shown after its 100 ms");
        m.Create(3, item, Rect(700, 300));
        Assert.That(Shown(m, 3), Is.True, "made while another shows: shown at create");
        m.C.DestroyTooltips();
        Assert.That(m.Errors, Is.Empty, string.Join("; ", m.Errors));
    }

    // every way a held tooltip ends: the timer never shows a tooltip the movie no longer holds, and no timer is left

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void AClosedTooltipLeavesNoTimer(string env)
    {
        // destroyTooltip (the pointer leaves the owner) before the wait ends
        TooltipDelay.Mode = TooltipDelay.Smooth;
        var m = TooltipPlacementTests.Movie.Open(720);
        m.Create(1, TooltipPlacementTests.ItemData(), Rect(600, 300));
        var tip = m.C.TooltipById(1);
        Assert.That(m.C.Held, Is.EqualTo(1), "held at create");
        m.P.AdvanceTime(50);
        Destroy(m, 1);
        Assert.That(m.C.Held, Is.EqualTo(0), "the timer stopped");
        m.P.AdvanceTime(200);
        Assert.That(tip.visible, Is.False, "never shown");
        Assert.That(m.Errors, Is.Empty, string.Join("; ", m.Errors));
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void CloseTooltipsLeavesNoTimer(string env)
    {
        // DestroyTooltips: the first Esc on the field (CloseTooltips) and a relog or session reset
        TooltipDelay.Mode = TooltipDelay.Smooth;
        var m = TooltipPlacementTests.Movie.Open(720);
        m.Create(1, TooltipPlacementTests.ItemData(), Rect(600, 300));
        var tip = m.C.TooltipById(1);
        Assert.That(m.C.DestroyTooltips(), Is.True);
        Assert.That(m.C.Held, Is.EqualTo(0), "the timer stopped");
        Assert.That(m.C.Open, Is.Empty);
        m.P.AdvanceTime(200);
        Assert.That(tip.visible, Is.False, "never shown");
        Assert.That(m.Errors, Is.Empty, string.Join("; ", m.Errors));
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void CloseTooltipsEndsTheGrace(string env)
    {
        // Esc, a relog or a session reset (DestroyTooltips): the next tooltip waits as a first one does
        TooltipDelay.Mode = TooltipDelay.Smooth;
        var m = TooltipPlacementTests.Movie.Open(720);
        var item = TooltipPlacementTests.ItemData();
        m.Create(1, item, Rect(600, 300));
        m.P.AdvanceTime(110);
        Assert.That(Shown(m, 1), Is.True, "shown after 100 ms");
        Assert.That(m.C.DestroyTooltips(), Is.True, "one was open");
        m.P.AdvanceTime(10);
        m.Create(2, item, Rect(640, 300));
        Assert.That(Shown(m, 2), Is.False, "the next: hidden at create");
        m.P.AdvanceTime(110);
        Assert.That(Shown(m, 2), Is.True, "the next: shown after 100 ms");
        Assert.That(m.C.DestroyTooltips(), Is.True);
        Assert.That(m.C.DestroyTooltips(), Is.False, "none open: the Esc goes on");
        Assert.That(m.Errors, Is.Empty, string.Join("; ", m.Errors));
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void AReplacedTooltipLeavesNoTimerWhenItsIdCloses(string env)
    {
        // the movie replaced a waiting tooltip under its id (the old one is off the root, its timer still runs); closing the
        // id, or closing every tooltip, stops both timers
        TooltipDelay.Mode = TooltipDelay.Smooth;
        var m = TooltipPlacementTests.Movie.Open(720);
        var item = TooltipPlacementTests.ItemData();
        AsDisplayObject Replace(int id)
        {
            m.Create(id, item, Rect(600, 300));
            var old = m.C.TooltipById(id);
            old.Parent.removeChild(old);
            m.Create(id, item, Rect(640, 300));
            Assert.That(m.C.Held, Is.EqualTo(2), "both wait");
            return old;
        }
        var first = Replace(1);
        Destroy(m, 1);
        Assert.That(m.C.Held, Is.EqualTo(0), "destroyTooltip: both timers stopped");
        var second = Replace(2);
        m.C.DestroyTooltips();
        Assert.That(m.C.Held, Is.EqualTo(0), "DestroyTooltips: both timers stopped");
        m.P.AdvanceTime(200);
        Assert.That(first.visible || second.visible, Is.False, "the old ones never show");
        Assert.That(m.Errors, Is.Empty, string.Join("; ", m.Errors));
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void TheOptionChangedWhileATooltipWaitsShowsIt(string env)
    {
        // the option set to Instant or Classic while a Smooth tooltip waits: it shows at once and no timer is left
        foreach (int to in new[] { TooltipDelay.Instant, TooltipDelay.Classic })
        {
            TooltipDelay.Mode = TooltipDelay.Smooth;
            var m = TooltipPlacementTests.Movie.Open(720);
            UiHost.Tooltips = m.C;
            m.Create(1, TooltipPlacementTests.ItemData(), Rect(600, 300));
            Assert.That(Shown(m, 1), Is.False, "hidden at create");
            TooltipDelay.Mode = to;
            Assert.That(m.C.Held, Is.EqualTo(0), $"mode {to}: the timer stopped");
            Assert.That(Shown(m, 1), Is.True, $"mode {to}: shown at once");
            m.P.AdvanceTime(200);
            Assert.That(Shown(m, 1), Is.True, $"mode {to}: still shown");
            Destroy(m, 1);
            Assert.That(m.Errors, Is.Empty, string.Join("; ", m.Errors));
        }
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void TheOptionChangedEndsTheGrace(string env)
    {
        // Smooth set again right after a tooltip closed: the next one waits as a first one does
        TooltipDelay.Mode = TooltipDelay.Smooth;
        var m = TooltipPlacementTests.Movie.Open(720);
        UiHost.Tooltips = m.C;
        var item = TooltipPlacementTests.ItemData();
        m.Create(1, item, Rect(600, 300));
        m.P.AdvanceTime(110);
        Assert.That(Shown(m, 1), Is.True, "shown after 100 ms");
        Destroy(m, 1);
        TooltipDelay.Mode = TooltipDelay.Instant;
        TooltipDelay.Mode = TooltipDelay.Smooth;
        m.P.AdvanceTime(10);
        m.Create(2, item, Rect(640, 300));
        Assert.That(Shown(m, 2), Is.False, "the next: hidden at create");
        m.P.AdvanceTime(110);
        Assert.That(Shown(m, 2), Is.True, "the next: shown after 100 ms");
        Destroy(m, 2);
        Assert.That(m.Errors, Is.Empty, string.Join("; ", m.Errors));
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void AFieldChangeLeavesNoTimer(string env)
    {
        // a field or scene change: the owner movie leaves the tree (MovieDialog._ExitTree: DestroyOwnedTooltips) or unloads
        // (UiHost.Unload); its waiting tooltip never shows and no timer is left
        TooltipDelay.Mode = TooltipDelay.Smooth;
        var m = TooltipPlacementTests.Movie.Open(720);
        UiHost.Tooltips = m.C;
        var packs = TestData.Packs(DataSets.Dir());
        foreach (bool unload in new[] { false, true })
        {
            var c = new MouseCursorController();
            var (_, p) = TestData.Movies(packs).Open(c.Movie, r => r.Budget = 20_000_000);
            var owner = new UiHost(p, c, new UiModel(GameTables.Shared(packs, "en")));
            owner.Load();      // a movie with no UI entity (false): its ExternalInterface calls still reach the host
            owner.Player.External("Tooltip", new object[] { "createTooltip", 1, owner.ToAs(TooltipPlacementTests.ItemData()), owner.ToAs(Rect(600, 300)) });
            Assert.That(m.C.Held, Is.EqualTo(1), "held at create");
            var tip = m.C.TooltipById(m.C.Open[0]);
            if (unload) owner.Unload(); else owner.DestroyOwnedTooltips();
            string how = unload ? "Unload" : "DestroyOwnedTooltips";
            Assert.That(m.C.Held, Is.EqualTo(0), how + ": the timer stopped");
            Assert.That(m.C.Open, Is.Empty, how + ": closed");
            m.P.AdvanceTime(200);
            Assert.That(tip.visible, Is.False, how + ": never shown");
        }
        Assert.That(m.Errors, Is.Empty, string.Join("; ", m.Errors));
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void ATooltipTheMovieDroppedFirstLeavesNoTimer(string env)
    {
        // the movie takes the tooltip off its root before its own "Tooltip" close call reaches the host
        TooltipDelay.Mode = TooltipDelay.Smooth;
        var m = TooltipPlacementTests.Movie.Open(720);
        m.Create(1, TooltipPlacementTests.ItemData(), Rect(600, 300));
        var tip = m.C.TooltipById(1);
        tip.Parent.removeChild(tip);
        Destroy(m, 1);
        Assert.That(m.C.Held, Is.EqualTo(0), "the timer stopped");
        m.P.AdvanceTime(200);
        Assert.That(tip.visible, Is.False, "never shown");
        Assert.That(m.Errors, Is.Empty, string.Join("; ", m.Errors));
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void ATooltipMadeAgainUnderItsIdShowsOnlyTheNewOne(string env)
    {
        // createTooltip of an id already shown: the movie replaces the old tooltip; only the new one shows when its wait ends
        TooltipDelay.Mode = TooltipDelay.Smooth;
        var m = TooltipPlacementTests.Movie.Open(720);
        m.Create(1, TooltipPlacementTests.ItemData(), Rect(600, 300));
        var old = m.C.TooltipById(1);
        old.Parent.removeChild(old);
        m.Create(1, TooltipPlacementTests.ItemData(), Rect(640, 300));
        var now = m.C.TooltipById(1);
        Assert.That(now, Is.Not.SameAs(old));
        m.P.AdvanceTime(150);
        Assert.That(now.visible, Is.True, "the new one shown");
        Assert.That(old.visible, Is.False, "the old one stays hidden");
        Assert.That(m.C.Held, Is.EqualTo(0));
        Destroy(m, 1);
        Assert.That(m.Errors, Is.Empty, string.Join("; ", m.Errors));
    }
}
