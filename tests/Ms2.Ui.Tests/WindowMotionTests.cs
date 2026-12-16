using System;
using System.Collections.Generic;
using System.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>Window open/close animation speed presets (Classic / Snappy / Instant) and the OpenCloseTween.stopTweens close-tween fix.</summary>
[DataFixture]
public class WindowMotionTests
{
    sealed class MemoryFolder : ICharacterFolder
    {
        public readonly Dictionary<string, string> Files = new();
        public string Read(string file) => Files.TryGetValue(file, out var t) ? t : null;
        public void Write(string file, string text) => Files[file] = text;
    }

    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static UiHost OpenQuest(WindowAnimationMode mode, MemoryFolder folder = null)
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
        }
        var c = new QuestDialogController();
        var (rt, p) = src.Open(c.Movie, r => { r.Budget = 20_000_000; r.FixedWallClock = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc); });
        p.StageW = 1920;
        p.StageH = 1080;
        var model = new UiModel(tables) { WindowAnimation = () => mode };
        var h = new UiHost(p, c, model) { Folder = folder, ClientStageW = 1920, ClientStageH = 1080 };
        Assert.That(h.Load(), Is.True, string.Join("; ", rt.Errors));
        return h;
    }

    static object Slot(UiHost h, string local)
    {
        if (h.Entity?.Class?.InstanceTraits == null) return null;
        foreach (var b in h.Entity.Class.InstanceTraits.All)
            if (b.Local == local && b.Kind == BindingKind.Slot)
                return h.RT.GetProperty(h.Entity, new Name(local, new[] { b.Ns }));
        return null;
    }

    static double TweenDuration(UiHost h, string field)
    {
        var t = Slot(h, field);
        return Rt.IsNullish(t) ? -1.0 : Rt.ToNumber(h.Get(t, "duration"));
    }

    [Test]
    [GameData]
    public void CloseAtOnceStopsActiveCloseTweenWithoutStrayOnEndClose()
    {
        var h = OpenQuest(WindowAnimationMode.Classic);
        for (int i = 0; i < 30; i++) h.Player.Tick();

        int unloaded = 0;
        h.Controller.Unloaded += () => unloaded++;
        h.Controller.Close();
        Assert.That(h.Controller.IsClosed, Is.False, "close tween is running");
        Assert.That(Rt.IsNullish(Slot(h, "m_closeTween")), Is.False, "m_closeTween created by startClose");

        // CloseAtOnce must pause/clear m_closeTween so no stray OnEndClose fires on subsequent ticks.
        h.Controller.CloseAtOnce();
        Assert.That(h.Controller.IsClosed, Is.True);
        Assert.That(unloaded, Is.EqualTo(1));
        Assert.That(Rt.IsNullish(Slot(h, "m_closeTween")), Is.True, "stopTweens fix clears m_closeTween");

        for (int i = 0; i < 30; i++) h.Player.Tick();
        int endCloseCalls = h.Calls.Count(c => string.Equals(c, "OnEndClose", StringComparison.OrdinalIgnoreCase));
        Assert.That(endCloseCalls, Is.EqualTo(0), "paused close tween must not fire a stray OnEndClose");
    }

    [Test]
    [GameData]
    public void ClassicPresetKeepsRetailOpenAndCloseTweenDurations()
    {
        var h = OpenQuest(WindowAnimationMode.Classic);
        Assert.That(TweenDuration(h, "m_openTween"), Is.EqualTo(160.0).Within(0.01));
        Assert.That(TweenDuration(h, "m_openTween2"), Is.EqualTo(80.0).Within(0.01));
        Assert.That(Rt.ToNumber(h.Invoke(h.Entity, "getStartOffsetY")), Is.EqualTo(25.0).Within(0.01));
        Assert.That(Rt.ToNumber(h.Invoke(h.Entity, "getTopOffsetY")), Is.EqualTo(7.0).Within(0.01));

        for (int i = 0; i < 30; i++) h.Player.Tick();
        h.Controller.Close();
        Assert.That(TweenDuration(h, "m_closeTween"), Is.EqualTo(100.0).Within(0.01));
        Assert.That(h.Controller.IsClosed, Is.False);
        for (int i = 0; i < 30 && !h.Controller.IsClosed; i++) h.Player.Tick();
        Assert.That(h.Controller.IsClosed, Is.True);
    }

    [Test]
    [GameData]
    public void SnappyPresetHalvesDurationsAndReducesTravel()
    {
        var h = OpenQuest(WindowAnimationMode.Snappy);
        Assert.That(TweenDuration(h, "m_openTween"), Is.EqualTo(80.0).Within(0.01));
        Assert.That(TweenDuration(h, "m_openTween2"), Is.EqualTo(40.0).Within(0.01));
        Assert.That(Rt.ToNumber(h.Invoke(h.Entity, "getStartOffsetY")), Is.EqualTo(12.0).Within(0.01));
        Assert.That(Rt.ToNumber(h.Invoke(h.Entity, "getTopOffsetY")), Is.EqualTo(3.5).Within(0.01));

        int openTicks = 0;
        while (openTicks < 30 && !Rt.IsNullish(Slot(h, "m_openTween")))
        {
            h.Player.Tick();
            openTicks++;
        }
        Assert.That(openTicks, Is.LessThanOrEqualTo(12), "120 ms open completes well under 240 ms Classic (~16 ticks)");
        Assert.That(Rt.ToNumber(h.Get(h.Entity, "y")), Is.EqualTo(h.Controller.OpenPosition().Y).Within(0.5));

        h.Controller.Close();
        Assert.That(TweenDuration(h, "m_closeTween"), Is.EqualTo(50.0).Within(0.01));
        int closeTicks = 0;
        while (closeTicks < 30 && !h.Controller.IsClosed)
        {
            h.Player.Tick();
            closeTicks++;
        }
        Assert.That(h.Controller.IsClosed, Is.True);
        Assert.That(closeTicks, Is.LessThanOrEqualTo(6), "50 ms close completes faster than 100 ms Classic");
    }

    [Test]
    [GameData]
    public void InstantPresetOpensAtFinalPositionAndClosesSynchronously()
    {
        var folder = new MemoryFolder();
        var h = OpenQuest(WindowAnimationMode.Instant, folder);
        Assert.That(Rt.IsNullish(Slot(h, "m_openTween")), Is.True, "Instant skips startOpen tween");
        Assert.That(Rt.ToNumber(h.Get(h.Entity, "alpha")), Is.EqualTo(1.0).Within(0.01));
        Assert.That(Rt.ToNumber(h.Get(h.Entity, "y")), Is.EqualTo(h.Controller.OpenPosition().Y).Within(0.01));

        int unloaded = 0;
        h.Controller.Unloaded += () => unloaded++;
        h.Controller.Close();
        Assert.That(h.Controller.IsClosed, Is.True, "Instant closes synchronously without waiting for frames");
        Assert.That(unloaded, Is.EqualTo(1), "Instant fires Unloaded synchronously");
        Assert.That(Rt.IsNullish(Slot(h, "m_closeTween")), Is.True, "Instant skips startClose tween");
        Assert.That(folder.Read("QuestDialog.xml"), Is.Not.Null, "Instant still saves dialog transform on close");
    }
}
