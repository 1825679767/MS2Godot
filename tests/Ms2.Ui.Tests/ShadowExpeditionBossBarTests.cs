using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.World;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The shadow expedition boss bar (UIShadowExpeditionBossBar, uishadowexpeditionbossbar.cpp) and its listener FieldGameScoreBoardCli.
/// The listener tests need no data; the movie tests need MS2_DATA. No test asserts a language-specific string.
/// </summary>
[DataFixture]
public class ShadowExpeditionBossBarTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static GameTables Tables()
    {
        var d = DataSets.Dir();
        packs ??= TestData.Packs(d);
        src ??= TestData.Movies(packs);
        return tables ??= GameTables.Shared(packs, "en");
    }

    static ShadowExpeditionBossBarController Open(int cur, int max, string title, out UiHost host)
    {
        var t = Tables();
        var c = new ShadowExpeditionBossBarController();
        c.SetCurMax(cur, max);
        c.SetTitle(title);
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        host = new UiHost(p, c, new UiModel(t));
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors) + " missing: " + string.Join("; ", rt.Missing.Keys));
        for (int i = 0; i < 5; i++) p.Tick();
        return c;
    }

    static string Text(UiHost h, object gauge, string name)
    {
        var n = h.Child(name, gauge);
        Assert.That(n, Is.Not.Null, name);
        var f = h.Has(n, "htmlText") ? n : h.Child("textField", n);
        return Rt.ToString(h.Get(f, "text"));
    }

    // ---- the listener (no data) ----

    static (FieldGameScoreBoard board, List<UiController> opened, Func<ShadowExpeditionBossBarController> bar) Board(bool exists = true)
        => Board(out _, exists);

    static (FieldGameScoreBoard board, List<UiController> opened, Func<ShadowExpeditionBossBarController> bar) Board(out DarkStreamScoreDialogController score, bool exists = true)
    {
        var board = new FieldGameScoreBoard();
        var opened = new List<UiController>();
        var bar = new ShadowExpeditionBossBarController();
        var dialog = new DarkStreamScoreDialogController();
        score = dialog;
        board.FindBossBar = () => exists ? bar : null;
        board.FindScoreDialog = () => exists ? dialog : null;
        board.Open = c => opened.Add(c);
        return (board, opened, () => bar);
    }

    [Test]
    public void TheClientsTypeNameUiIdAndOffsetAreTheDialogs()
    {
        Assert.That(new ShadowExpeditionBossBarController().TypeName, Is.EqualTo("ShadowExpeditionBossBar"));
        Assert.That(ShadowExpeditionBossBarController.UiId, Is.EqualTo(0x4f0e));
        Assert.That(ShadowExpeditionBossBarController.TopOffset, Is.EqualTo(0x8c));
        Assert.That(new DarkStreamScoreDialogController().TypeName, Is.EqualTo("DarkStreamScoreDialog"));
        Assert.That(DarkStreamScoreDialogController.UiId, Is.EqualTo(0x4ee4));
        Assert.That(DarkStreamScoreDialogController.TopOffset, Is.EqualTo(0x82));
        // SetFlag(1, 1) in both ctors (@0x140f9cc60, @0x140f35340): CloseAllDialogs and the Esc key pass them by
        Assert.That((new ShadowExpeditionBossBarController().NotClosable, new DarkStreamScoreDialogController().NotClosable), Is.EqualTo((true, true)));
    }

    [Test]
    public void OpenModeOneGivesTheBarThePointsAndTheTranslatedTitleAndOpensIt()
    {
        var (board, opened, bar) = Board();
        board.ServerString = s => "<" + s + ">";
        board.OnPacket(new FieldGameScoreBoardPacket(FieldGameScoreBoardPacket.Open, 1, "t", 30, 200));
        Assert.That((bar().Cur, bar().Max, bar().Title), Is.EqualTo((30, 200, "<t>")));
        Assert.That(board.Mode, Is.EqualTo(1));
        Assert.That(opened, Is.EqualTo(new[] { bar() }));
    }

    [Test]
    public void OpenWithoutAFoundDialogDoesNothing()
    {
        var (board, opened, _) = Board(exists: false);
        board.OnPacket(new FieldGameScoreBoardPacket(FieldGameScoreBoardPacket.Open, 1, "t", 30, 200));
        Assert.That(opened, Is.Empty);
        Assert.That(board.Dialog, Is.Null);
    }

    [Test]
    public void TheDarkStreamModesDriveTheScoreDialogNotTheBossBar()
    {
        foreach (var (mode, offset, align) in new (byte, int, int)[] { (2, 0, 1), (3, -80, 6) })
        {
            var (board, opened, bar) = Board(out var score);
            board.OnPacket(new FieldGameScoreBoardPacket(FieldGameScoreBoardPacket.Open, mode, "t", 30, 200));
            Assert.That(opened, Is.EqualTo(new UiController[] { score }), "mode " + mode);
            Assert.That((score.Score, score.OffsetY, score.Align), Is.EqualTo((30, offset, align)), "mode " + mode);
            Assert.That(bar().Max, Is.EqualTo(0));
            Assert.That(board.Mode, Is.EqualTo(mode));
            Assert.That(board.Dialog, Is.SameAs(score));
        }
    }

    [Test]
    public void TheUpdateSetsOnlyTheCurrentPoints()
    {
        var (board, _, bar) = Board();
        board.OnPacket(new FieldGameScoreBoardPacket(FieldGameScoreBoardPacket.Open, 1, "t", 30, 200));
        board.OnPacket(new FieldGameScoreBoardPacket(FieldGameScoreBoardPacket.SetCurrent, 0, "", 90, 0));
        Assert.That((bar().Cur, bar().Max), Is.EqualTo((90, 200)));
    }

    [Test]
    public void TheOwnersDropOfTheClosedDialogMakesTheNextUpdateWaitForAnOpen()
    {
        var (board, opened, bar) = Board();
        board.OnPacket(new FieldGameScoreBoardPacket(FieldGameScoreBoardPacket.Open, 1, "t", 30, 200));
        board.DropDialog();                       // the scene leave closed the bar: the stored dialog is stale
        Assert.That(board.Dialog, Is.Null);
        board.OnPacket(new FieldGameScoreBoardPacket(FieldGameScoreBoardPacket.SetCurrent, 0, "", 90, 0));
        Assert.That(bar().Cur, Is.EqualTo(30), "no stored dialog: the update has nothing to change");
        board.OnPacket(new FieldGameScoreBoardPacket(FieldGameScoreBoardPacket.Open, 1, "t", 10, 100));
        Assert.That(opened.Count, Is.EqualTo(2));
    }

    [Test]
    public void TheUpdateBeforeAnyOpenChangesNothing()
    {
        var (board, opened, bar) = Board();
        board.OnPacket(new FieldGameScoreBoardPacket(FieldGameScoreBoardPacket.SetCurrent, 0, "", 90, 0));
        Assert.That(bar().Cur, Is.EqualTo(0));
        Assert.That(opened, Is.Empty);
    }

    [Test]
    public void ACloseBeforeAnyOpenChangesNothing()
    {
        var (board, _, _) = Board();
        Assert.DoesNotThrow(() => board.OnPacket(new FieldGameScoreBoardPacket(FieldGameScoreBoardPacket.Close, 0, "", 0, 0)));
    }

    [Test]
    public void AnotherTypeDoesNothing()
    {
        var (board, opened, _) = Board();
        board.OnPacket(new FieldGameScoreBoardPacket(9, 1, "t", 30, 200));
        Assert.That(opened, Is.Empty);
    }

    // ---- the movie ----

    [Test]
    [GameData]
    public void ATitleSelectsTheGaugeWithATitleAndTheGaugeIsOnTheRoot()
    {
        var c = Open(30, 200, "x", out var h);
        Assert.That(c.Gauge, Is.Not.Null);
        Assert.That(h.Child("m_gauge", c.Gauge), Is.Not.Null);
        Assert.That(Text(h, c.Gauge, "m_title"), Is.EqualTo("x"));
    }

    [Test]
    [GameData]
    public void NoTitleSelectsTheGaugeWithoutATitle()
    {
        var withTitle = Open(30, 200, "x", out _);
        var without = Open(30, 200, "", out var h);
        Assert.That(without.Gauge, Is.Not.Null);
        Assert.That(h.Child("m_gauge", without.Gauge), Is.Not.Null);
        Assert.That(without.Gauge, Is.Not.SameAs(withTitle.Gauge));
    }

    [Test]
    [GameData]
    public void TheProgressTextCarriesThePercentOfTheClientsIntegerDivision()
    {
        var c = Open(30, 200, "x", out var h);
        Assert.That(Text(h, c.Gauge, "m_progressText"), Does.Contain("15"));
        c.SetCur(100); c.Refresh();
        Assert.That(Text(h, c.Gauge, "m_progressText"), Does.Contain("50"));
        c.SetCur(500); c.Refresh();
        Assert.That(Text(h, c.Gauge, "m_progressText"), Does.Contain("100"));
    }

    [Test]
    [GameData]
    public void AMostOfZeroLeavesTheGauge()
    {
        var c = Open(0, 0, "x", out var h);
        Assert.That(Text(h, c.Gauge, "m_progressText"), Does.Not.Contain("NaN"));
        c.SetCur(5); Assert.DoesNotThrow(c.Refresh);
    }

    [Test]
    [GameData]
    public void UnloadClearsTheGaugeAndTheTitleButNotThePoints()
    {
        var c = Open(30, 200, "x", out var h);
        c.Close();                                  // the movie's OnEndClose raises Unloaded (vfunc_26 @0x140f9d0f0)
        for (int i = 0; i < 120 && c.Gauge != null; i++) h.Player.Tick();
        Assert.That(c.Gauge, Is.Null);
        Assert.That(c.Title, Is.Empty);
        Assert.That((c.Cur, c.Max), Is.EqualTo((30, 200)));
    }
}
