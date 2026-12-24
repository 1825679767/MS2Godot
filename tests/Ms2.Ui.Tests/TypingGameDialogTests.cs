using Maple2.PacketLib.Tools;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Guide;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The typing game 0x4f89 (UITypingGameDialog, uitypinggamedialog.cpp) on its movie (needs MS2_DATA): the digits, the
/// countdown, the key polling and the result, and the Trigger sub 0xc that opens it (CTriggerService::OnTypingGame).</summary>
[DataFixture]
public class TypingGameDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static void Setup()
    {
        var d = DataSets.Dir();
        packs ??= TestData.Packs(d);
        src ??= TestData.Movies(packs);
        tables ??= GameTables.Shared(packs, "en");
    }

    static (UiHost Host, Runtime Run) Load(UiController c)
    {
        Setup();
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, new UiModel(tables)) { ClientStageW = 1920, ClientStageH = 1080 };
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 3; i++) p.Tick();
        return (h, rt);
    }

    sealed class Run
    {
        public readonly List<string> Sounds = new(), Calls = new();
        public readonly List<bool> Results = new();
        public readonly HashSet<int> Down = new();
        public readonly List<bool> Modifier = new();
        public int[] Digits = { 3, 1, 4, 1 };
        int next;
        public TypingGameDialogController C;

        public Run()
        {
            C = new TypingGameDialogController
            {
                RandomDigit = () => Digits[next++ % Digits.Length],
                DigitPressed = Down.Contains,
                Sound = Sounds.Add,
                SetCountdown = ms => Calls.Add("countdown " + ms),
                CloseCountdown = () => Calls.Add("closecountdown"),
                SendResult = Results.Add,
                KeyModifier = Modifier.Add,
            };
        }
    }

    /// <summary>The movie has the four calls the client makes; the load gives it count digits and plays the pop up sound.</summary>
    [Test, GameData]
    public void TheLoadGivesTheDigitsAndPlaysThePopUpSound()
    {
        Setup();
        var run = new Run();
        run.C.SetCountAndLimit(4, 5000);
        var (h, _) = Load(run.C);
        foreach (var m in new[] { "setData", "successKeyInput", "failKeyInput", "failGame", "failGameTimeout", "successGame" })
            Assert.That(h.Has(h.Entity, m), Is.True, m);
        Assert.That(run.C.Answer, Is.EqualTo(new[] { 3, 1, 4, 1 }));
        Assert.That(run.Sounds, Is.EqualTo(new[] { "System_TypingGame_Key_PopUp_01" }));
        Assert.That(run.C.Playing, Is.False, "the keys are polled after the movie has shown the digits");
    }

    /// <summary>OnShowNumberComplete starts the countdown with the limit; typing the row right ends in successGame and the sound, and
    /// the movie's SuccessGameProgress sends the result 1 and closes.</summary>
    [Test, GameData]
    public void TypingTheRowRightSucceeds()
    {
        Setup();
        var run = new Run();
        run.C.SetCountAndLimit(4, 60000);
        var (h, _) = Load(run.C);
        run.C.Opened();
        Assert.That(run.C.OnCallback("OnShowNumberComplete", System.Array.Empty<object>()), Is.True);
        Assert.That(run.Calls, Is.EqualTo(new[] { "countdown 60000" }));
        Assert.That(run.C.Playing, Is.True);
        foreach (int d in run.C.Answer.ToArray())
        {
            run.Down.Clear(); run.Down.Add(d);
            run.C.Update();
        }
        Assert.That(run.C.Index, Is.EqualTo(4));
        run.Down.Clear();
        run.C.Update();
        Assert.That(run.C.Playing, Is.False);
        Assert.That(run.Calls, Is.EqualTo(new[] { "countdown 60000", "closecountdown" }));
        Assert.That(run.Sounds.Count(s => s == "System_TypingGame_Key_Hit_01"), Is.EqualTo(4));
        Assert.That(run.Sounds, Does.Contain("System_TypingGame_Success_01"));
        Assert.That(run.C.OnCallback("SuccessGameProgress", System.Array.Empty<object>()), Is.True);
        Assert.That(run.Results, Is.EqualTo(new[] { true }));
        Assert.That(run.C.IsClosed, Is.True);
        Assert.That(run.Modifier, Is.EqualTo(new[] { true, false }));
    }

    /// <summary>A wrong key fails at once (fail sound, countdown closed, failGame); the movie's FailGameProgress sends the result 0.</summary>
    [Test, GameData]
    public void AWrongKeyFails()
    {
        Setup();
        var run = new Run();
        run.C.SetCountAndLimit(4, 60000);
        Load(run.C);
        run.C.OnCallback("OnShowNumberComplete", System.Array.Empty<object>());
        run.Down.Add((run.C.Answer[0] + 1) % 10);
        run.C.Update();
        Assert.That(run.C.Playing, Is.False);
        Assert.That(run.C.Index, Is.EqualTo(0));
        Assert.That(run.Sounds, Does.Contain("System_TypingGame_Fail_01"));
        Assert.That(run.Calls, Does.Contain("closecountdown"));
        Assert.That(run.C.OnCallback("FailGameProgress", System.Array.Empty<object>()), Is.True);
        Assert.That(run.Results, Is.EqualTo(new[] { false }));
        Assert.That(run.C.IsClosed, Is.True);
    }

    /// <summary>Keys before the movie finished showing the digits count for nothing (the polling starts at OnShowNumberComplete).</summary>
    [Test, GameData]
    public void NoKeysAreReadBeforeTheDigitsAreShown()
    {
        Setup();
        var run = new Run();
        Load(run.C);
        run.Down.Add(run.C.Answer[0]);
        run.C.Update();
        Assert.That(run.C.Index, Is.EqualTo(0));
        Assert.That(run.Sounds, Is.EqualTo(new[] { "System_TypingGame_Key_PopUp_01" }));
    }

    /// <summary>Opening holds the keyboard and closing releases it; the ctor's defaults are 4 digits and 10000 ms.</summary>
    [Test, GameData]
    public void TheDialogHoldsTheKeyboardWhileOpen()
    {
        Setup();
        var run = new Run();
        Assert.That(run.C.Count, Is.EqualTo(4));
        Assert.That(run.C.LimitMs, Is.EqualTo(10000));
        Load(run.C);
        run.C.Opened();
        run.C.Close();
        Assert.That(run.Modifier, Is.EqualTo(new[] { true, false }));
    }

    /// <summary>A game replaced by the next one, or one whose field goes, never gets its close: the unload lets the keyboard go.</summary>
    [Test, GameData]
    public void AGameWhoseMovieGoesWithoutACloseLetsTheKeyboardGo()
    {
        Setup();
        var run = new Run();
        var (h, _) = Load(run.C);
        run.C.Opened();
        h.Unload();
        h.Release();
        Assert.That(run.Modifier, Is.EqualTo(new[] { true, false }));
    }

    /// <summary>Ours has a dialog per game: the late end of the first one leaves the keyboard to the second.</summary>
    [Test, GameData]
    public void TheLateEndOfTheLastGameLeavesTheNextOnesHold()
    {
        bool held = false;
        var first = new TypingGameDialogController { KeyModifier = on => held = on };
        var second = new TypingGameDialogController { KeyModifier = on => held = on };
        Load(first);
        Load(second);
        first.Opened();
        first.GiveKeys();
        Assert.That(held, Is.False);
        second.Opened();
        first.Close();
        Assert.That(held, Is.True);
        second.GiveKeys();
        Assert.That(held, Is.False);
    }

    static byte[] UiBody(byte type, params int[] ints)
    {
        var w = new ByteWriter();
        w.WriteByte(type);
        w.WriteByte(0xC);
        foreach (int i in ints) w.WriteInt(i);
        return w.Buffer.AsSpan(0, w.Length).ToArray();
    }

    /// <summary>The Trigger Ui sub 0xc carries the digit count and the limit in ms, on the KMS2 type 9 and the GMS2 type 8; it reaches the
    /// host as the unapplied sub, to open the dialog.</summary>
    [Test]
    public void TheTriggerSubReadsTheCountAndTheLimit()
    {
        var left = new List<TriggerUiCommand>();
        Assert.That(TriggerGuide.Apply(UiBody(9, 5, 7000), ProtocolProfile.Kms2525, null, null, null, null, left.Add), Is.True);
        Assert.That(TriggerGuide.Apply(UiBody(8, 6, 9000), ProtocolProfile.Gms2, null, null, null, null, left.Add), Is.True);
        Assert.That(left.Select(c => (c.Sub, c.Id, c.Value)), Is.EqualTo(new[] { ((byte)0xC, 5, 7000), ((byte)0xC, 6, 9000) }));
    }
}
