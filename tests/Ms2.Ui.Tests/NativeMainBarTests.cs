using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The main bar without its movie: what others look for stands where the movie's does, in every form of the bar.</summary>
public partial class HudTests
{
    static UiHost LoadNativeBar(MainPlayerInfoController c, UiModel m, IPartPlaces places)
    {
        var host = NativeMainBarHost.Of(c, places);
        Assert.That(host, Is.Not.Null, "the movie file has every place");
        var h = new UiHost(host.Player, c, m);
        Assert.That(h.Load(), Is.True, string.Join("; ", h.RT.Errors));
        return h;
    }

    /// <summary>A phone's HUD lifts the news line over the skill windows; the bar may be loaded before that or after it.</summary>
    [Test, GameData]
    public void TheNativeBarLiftsItsNewsLineToo([Values] bool beforeTheLoad)
    {
        var c = new MainPlayerInfoController { Send = _ => { } };
        if (beforeTheLoad) c.MessageLift = 40;
        LoadNativeBar(c, Model(), new MoviePlaces(Load(new MainPlayerInfoController { Send = _ => { } }, Model())));
        var info = c.Native.Info;
        info.TakeMarks();
        bool Drawn() => (info.TakeMarks() & NativeMainInfo.Marks.Message) != 0;
        c.MessageLift = 40;
        Assert.That((info.MessageLift, Drawn()), Is.EqualTo((40.0, !beforeTheLoad)));
        c.MessageLift = 0;
        Assert.That((info.MessageLift, Drawn()), Is.EqualTo((0.0, true)));
    }

    [Test, GameData]
    public void TheNativeBarStandsWhereTheMoviesStands([Values] bool prestige, [Values(1366, 1837, 1920, 3840)] int wide)
    {
        UiModel Made() { var m = Model(); if (prestige) m.Features.Add(AdventureLevelExpBarController.Feature); return m; }
        MainPlayerInfoController C() => new() { Send = _ => { } };
        int high = wide * 9 / 16;
        var (cm, cn, mm, mn) = (C(), C(), Made(), Made());
        var movie = Load(cm, mm);
        var native = LoadNativeBar(cn, mn, new MoviePlaces(Load(C(), Made())));
        var both = new[] { (H: movie, C: cm, M: mm), (H: native, C: cn, M: mn) };
        void Run(int ticks)
        {
            for (int i = 0; i < ticks; i++) { movie.Player.Tick(); cn.Native.Step(1000 / 60.0); }
        }
        void Same(string when)
        {
            string Where(UiHost h, MainPlayerInfoController c)
            {
                string At(object o) => o is AsDisplayObject d && d.LocalToGlobal(0, 0) is var (x, y) ? $"{x:0.00},{y:0.00}" : "none";
                var lines = new List<string> { "root " + At(h.Entity) };
                foreach (string part in new[] { "m_effectManager", "m_playerInfo", "m_slot" }) lines.Add($"{part} {At(h.Child(part))}");
                for (int i = 0; i < MainPlayerInfoController.SlotCount; i++)
                    lines.Add($"slot {i} {At(c.SlotObject(i))} {(c.VisibleSlotMask() >> i & 1) != 0}");
                return string.Join("\n", lines);
            }
            Assert.That(Where(native, cn), Is.EqualTo(Where(movie, cm)), when);
        }
        foreach (var b in both) { (b.H.Player.StageW, b.H.Player.StageH) = (wide, high); b.C.Layout(wide, high); }
        Run(60);
        Same("at rest");
        foreach (var b in both) b.C.SetGamePadMode(true);
        Run(60);
        Same("with a pad");
        foreach (var b in both) b.C.SetGamePadMode(false);
        Run(60);
        Same("keyboard again");
        Assert.That(native.RT.Errors, Is.Empty);
    }

    /// <summary>The field gets every click the movie's bar lets through (Player.HitTestShapes, what the field asks): the boxes that only
    /// say where a part stands keep none. Points within three units of what the movie keeps are left out.</summary>
    [Test, GameData]
    public void TheNativeBarKeepsNoClickTheMoviesLetsThrough([Values("rest", "mount", "pad")] string form)
    {
        const int Step = 3;
        MainPlayerInfoController C() => new() { Send = _ => { } };
        var (cm, cn, mm, mn) = (C(), C(), Model(), Model());
        var movie = Load(cm, mm);
        var native = LoadNativeBar(cn, mn, new MoviePlaces(Load(C(), Model())));
        foreach (var (h, c, m) in new[] { (movie, cm, mm), (native, cn, mn) })
        {
            (h.Player.StageW, h.Player.StageH) = (1920, 1080);
            c.Layout(1920, 1080);
            if (form == "mount")
            {
                (m.Player.Riding, m.Player.Ridee) = (true, new RideeRow(50600171, 0, true, true, true, false, false));
                m.Notify(StatusEvent.Riding);
            }
            if (form == "pad") c.SetGamePadMode(true);
        }
        for (int i = 0; i < 90; i++) { movie.Player.Tick(); cn.Native.Step(1000 / 60.0); }
        Assert.That(cn.Native.Info.OnMount, Is.EqualTo(form == "mount"));
        HashSet<(int X, int Y)> Kept(UiHost h)
        {
            var at = new HashSet<(int, int)>();
            for (int x = 300; x < 1620; x += Step) for (int y = 820; y < 1080; y += Step) if (h.Player.HitTestShapes(x + .5, y + .5)) at.Add((x, y));
            return at;
        }
        var (theirs, ours) = (Kept(movie), Kept(native));
        bool Near((int X, int Y) p)
        {
            for (int dx = -Step; dx <= Step; dx += Step) for (int dy = -Step; dy <= Step; dy += Step) if (theirs.Contains((p.X + dx, p.Y + dy))) return true;
            return false;
        }
        var more = ours.Where(p => !Near(p)).ToList();
        Assert.That(more, Is.Empty, $"{more.Count} of {ours.Count} points kept by ours only");
        for (int i = 0; i < MainPlayerInfoController.SlotCount; i++)
        {
            if ((cn.VisibleSlotMask() >> i & 1) == 0) continue;
            var (x, y) = ((AsDisplayObject)cn.SlotObject(i)).LocalToGlobal(NativeSlot.Size / 2.0, NativeSlot.Size / 2.0);
            Assert.That((native.Player.HitTestShapes(x, y), movie.Player.HitTestShapes(x, y)), Is.EqualTo((true, true)), $"slot {i}");
        }
    }
}

public partial class BuffBarGuardTests
{
    /// <summary>The option changes the bar while its player has buffs, is in a hide-and-seek game and a reason hides the bar.</summary>
    [Test, GameData]
    public void ABarThatChangesItsFormKeepsWhatItShowed()
    {
        var b = new Bar();
        var m = b.H.Model;
        b.Add(10, Ring(), 1000, 61000);
        b.Add(11, Ring(debuff: true), 1000, 61000);
        b.Run(3);
        var held = b.C.Effects.Held.Select(x => x.Key).ToArray();
        Assert.That(held, Has.Length.EqualTo(2));
        b.C.SetHideAndSeekSlotMode(true);
        b.C.SetHideReason(8, false);
        var touch = new NativeSlotRow(MainPlayerInfoController.SlotCount);
        b.C.SetTouchViews(touch.Views);
        var places = new MoviePlaces(new Bar().H);

        b.H.Unload();
        b.C.NativeBuffs = true;
        var host = NativeMainBarHost.Of(b.C, places);
        var h = new UiHost(host.Player, b.C, m);
        Assert.That(h.Load(), Is.True);
        Assert.That(h.RT.Errors, Is.Empty);
        Assert.That(b.C.Effects.Held.Select(x => x.Key), Is.EqualTo(held));
        b.C.UpdateEffects();
        Assert.That(b.C.BuffStrip.Buffs.Count + b.C.BuffStrip.Debuffs.Count, Is.EqualTo(2));
        Assert.That(((AsDisplayObject)h.Entity).visible, Is.False, "the reason hides the new one too");
        Assert.That((b.C.Native.Slots.ForMount, b.C.Native.Info.HideAndSeek), Is.EqualTo((true, true)));
        b.C.SetHideReason(8, true);
        Assert.That(((AsDisplayObject)h.Entity).visible, Is.True);

        // the bar without a movie has no icons of the movie's: an icon that cannot be made is not one more of its row each frame
        b.C.NativeBuffs = false;
        for (int i = 0; i < 40; i++) b.C.UpdateEffects();
        Assert.That(Texts((AsDisplayObject)h.Child("m_effectManager")), Is.Empty, "no count of icons left out");
        b.C.NativeBuffs = true;
        b.C.UpdateEffects();
        Assert.That(b.C.BuffStrip.Buffs.Count + b.C.BuffStrip.Debuffs.Count, Is.EqualTo(2));
        static IEnumerable<string> Texts(AsDisplayObject o) => !o.visible ? [] : o is AsTextField t ? [t.text]
            : o is AsContainer c ? c.Children.OfType<AsDisplayObject>().SelectMany(Texts) : [];

        h.Unload();
        Assert.That(b.C.Native, Is.Null);
        host.Release();
        b.C.NativeBuffs = false;
        var (_, p) = src.Open(b.C.Movie, r => r.Budget = 20_000_000);
        h = new UiHost(p, b.C, m);
        Assert.That(h.Load(), Is.True);
        Assert.That(b.C.Effects.Held.Select(x => x.Key), Is.EqualTo(held));
        b.C.SetHideAndSeekSlotMode(false);
        Assert.That(h.RT.Errors, Is.Empty);
    }
}
