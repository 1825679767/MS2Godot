using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The target bar changes between the movie's and the engine's while it runs, and is reset: the target, its effects and the
/// options it was given come along, nothing of the bar that is gone does.
/// </summary>
public partial class HudTests
{
    /// <summary>The bar of the other form takes this one's place, as the view does it (MovieDialog.ReplacedBy).</summary>
    static UiHost Switched(UpperHpBarController c, UiHost from, bool toNative)
    {
        from.Unload();
        c.PartHost?.Release();
        return toNative ? BarRig.LoadPart(c) : LoadWithLibraries(c, Model());
    }

    static (UpperHpBarController C, UiHost H, UpperHpBarController.Actor Boss, AdditionalBuffList List) BossWithTwoEffects(bool native)
    {
        uint tick = 1000;
        var c = new UpperHpBarController { LocalTargetId = TrailRig.Self, TickMs = () => tick += 16 };
        var h = native ? BarRig.LoadPart(c) : LoadWithLibraries(c, Model());
        var boss = TrackedNpc(c, 30, 4, boss: true);
        var list = new AdditionalBuffList(StripLevel) { OwnerIsNpc = true, OwnerIsBoss = true, UpperBar = () => c, UpperTargetId = TrailRig.Self };
        c.Damaged(30, TrailRig.Self, TrailRig.Self);
        list.Apply(StripAdd(30, 7, StripPlain));
        list.Apply(StripAdd(30, 8, StripCategory9));
        c.Process();
        return (c, h, boss, list);
    }

    [Test, GameData]
    public void TheTargetAndItsEffectsStayWhenTheBarsFormIsSwitched([Values] bool native)
    {
        var (c, h, boss, list) = BossWithTwoEffects(native);
        for (int turn = 0; turn < 3; turn++)
        {
            native = !native;
            boss.PrevHp = boss.Hp; boss.Hp -= 100;
            h = Switched(c, h, native);
            Assert.That((c.Shown, c.CurrentId, c.BossBarShown), Is.EqualTo((30, 30, true)), $"switch {turn}");
            Assert.That(c.BuffKeysOf(30), Is.EquivalentTo(new[] { 7, 8 }));
            c.Process();
            var strip = c.StripOf(30);
            Assert.That(strip.Strip != null, Is.EqualTo(native), "who draws the icons");
            Assert.That(strip.Host, Is.SameAs(h), "the strip is the new bar's");
            if (native)
            {
                var bar = c.Bars.Single();
                Assert.That((bar.Name, bar.Fill.Front), Is.EqualTo((boss.Name, bar.Is.Full * boss.Hp / boss.MaxHp)).Within(0.001));
                Assert.That(Icons(bar), Is.EqualTo(2));
            }
            else Assert.That(((AsTextField)h.Get(h.Get(c.ShownClip, "m_gauge"), "m_name")).text, Is.EqualTo(boss.Name));
            // the effects go on: one is changed, both can go
            list.Apply(StripModify(30, 7, StripPlain, 2 + turn));
            Assert.That(h.RT.Errors, Is.Empty);
        }
        list.Apply(StripRemove(30, 7));
        list.Apply(StripRemove(30, 8));
        Assert.That(c.BuffKeysOf(30), Is.Empty);
    }

    [Test, GameData]
    public void ADeadOrGoneTargetDoesNotComeUpAgainAfterTheSwitch([Values] bool native, [Values] bool dead)
    {
        var (c, h, boss, _) = BossWithTwoEffects(native);
        if (dead) { boss.Hp = 0; boss.Dead = true; } else c.Untrack(30);
        h = Switched(c, h, !native);
        c.Process();
        Assert.That(c.Shown, Is.Zero);
        if (!dead) Assert.That(c.BuffKeysOf(30), Is.Empty, "an actor that left takes its effects along");
        TrackedNpc(c, 31, 4, boss: true);
        c.Damaged(31, TrailRig.Self, TrailRig.Self);
        Assert.That(c.Shown, Is.EqualTo(31));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>The window is laid out again while a bar is up (its size changed): the clip in it is as wide as the bar, the place is not to go by it.</summary>
    [Test, GameData]
    public void TheBarStaysInTheMiddleOfTheStageWhateverBarItShows([Values] bool native, [Values(1, 3, 4)] int npcClass)
    {
        var c = new UpperHpBarController { LocalTargetId = TrailRig.Self, TickMs = () => 1000 };
        var h = native ? BarRig.LoadPart(c) : LoadWithLibraries(c, Model());
        var place = Place();
        Assert.That(place, Is.EqualTo((1920 / 2.0, 0.0)).Within(1), "before a target");
        TrackedNpc(c, 30, npcClass, boss: npcClass != 1);
        c.Damaged(30, TrailRig.Self, TrailRig.Self);
        c.Process();
        Assert.That(c.Shown, Is.EqualTo(30));
        Assert.That(Place(), Is.EqualTo(place), "with a bar up");

        (double, double) Place()
        {
            c.Layout(1920, 1080);
            return (Rt.ToNumber(h.Get(h.Entity, "x")), Rt.ToNumber(h.Get(h.Entity, "y")));
        }
    }

    [Test, GameData]
    public void TheHpNumberOptionHoldsForTheBarSwitchedTo([Values] bool native)
    {
        var (c, h, _, _) = BossWithTwoEffects(native);
        c.SetHpTextVisible(false);
        Switched(c, h, !native);
        if (!native) Assert.That(c.Bars.Single().HpShown, Is.False);
        else Assert.That(c.DisplayHpValue, Is.False, "what the movie is told when it loads");
    }

    [Test, GameData]
    public void AFieldMoveTakesTheIconsOffAndTheSwitchDoesNotBringThemBack([Values] bool native)
    {
        var (c, h, _, _) = BossWithTwoEffects(native);
        c.RemoveAllBuffDisplays();
        c.Process();
        if (native) Assert.That(Icons(c.Bars.Single()), Is.Zero);
        Switched(c, h, !native);
        Assert.That(c.BuffKeysOf(30), Is.Empty);
        Assert.That(c.PendingKeysOf(30), Is.Empty);
    }

    [Test, GameData]
    public void AnUnloadedNativeBarComesUpFreshAtTheNextHit()
    {
        var (c, h, boss, _) = BossWithTwoEffects(true);
        var bar = c.Bars.Single();
        c.Unloaded();
        Assert.That((c.Shown, bar.Clip.visible, Icons(bar)), Is.EqualTo((0, false, 0)));
        c.Process();
        Assert.That(bar.Clip.visible, Is.False, "it stays away without a hit");
        c.Damaged(30, TrailRig.Self, TrailRig.Self);
        Assert.That((c.Shown, bar.Clip.visible, bar.Name), Is.EqualTo((30, true, boss.Name)));
        Assert.That(c.BuffKeysOf(30), Is.Empty);
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void AllTargetsLeaveTheNativeBarWithTheField()
    {
        var (c, h, _, _) = BossWithTwoEffects(true);
        c.UntrackAll();
        for (int i = 0; i < 600; i++) c.Process();
        Assert.That((c.Shown, c.CurrentId, c.Bars.Single().Clip.visible), Is.EqualTo((0, 0, false)));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void APlayerOnTheNativeBarHasNoMarkAndFollowsStreamerMode()
    {
        var c = new UpperHpBarController { LocalTargetId = TrailRig.Self };
        var h = BarRig.LoadPart(c);
        bool hidden = false;
        h.Model.StreamerMode = () => hidden;
        var pc = c.Track(50);
        (pc.IsPc, pc.Name, pc.Hp, pc.MaxHp, pc.PrevHp, pc.Level, pc.SubJob) = (true, "Somebody", 500, 1000, 1000, 70, 1);
        c.Damaged(50, TrailRig.Self, TrailRig.Self);
        var bar = c.Bars.Single();
        Assert.That((bar.Is.Kind, bar.HasMark, bar.Name, bar.Level, bar.Job), Is.EqualTo((1, false, "Somebody", 70, 1)));
        Assert.That(bar.Type, Is.EqualTo(h.Model.Tables.JobNameOrEmpty(1)));
        bar.TakeMarks();
        hidden = true;
        c.OnStreamerModeChanged();
        Assert.That(bar.Name, Is.Not.EqualTo("Somebody").And.Not.Empty);
        Assert.That(bar.Marked & NativeTargetBar.Marks.Texts, Is.Not.EqualTo(NativeTargetBar.Marks.None), "the name is drawn again");
        c.Damaged(50, TrailRig.Self, TrailRig.Self);
        Assert.That(bar.Name, Is.Not.EqualTo("Somebody"), "a hit does not bring the name back");
        hidden = false;
        c.OnStreamerModeChanged();
        Assert.That(bar.Name, Is.EqualTo("Somebody"));
        // the next target of the same form is an npc: its mark is back, the job icon goes
        TrackedNpc(c, 30, 4, boss: true);
        c.Damaged(30, TrailRig.Self, TrailRig.Self);
        Assert.That((bar.HasMark, bar.Job), Is.EqualTo((true, 0)));
    }

    [Test, GameData]
    public void NothingIsAllocatedWhileANativeFillMovesOrStands()
    {
        uint tick = 1000;
        UpperHpBarController c = null!;
        var bar = default(NativeTargetBar)!;
        // the fill moves in the first frames and stands in the rest: every window builds the bar again, so each one measures the same frames
        long Window()
        {
            tick = 1000;
            c = new UpperHpBarController { LocalTargetId = TrailRig.Self, TickMs = () => tick };
            BarRig.LoadPart(c);
            var a = TrackedNpc(c, 30, 4, boss: true, tag4: true);
            c.Damaged(30, TrailRig.Self, TrailRig.Self);
            for (int i = 0; i < 60; i++) { tick += 16; c.Process(); }
            a.PrevHp = a.Hp; a.Hp = 300;
            c.Process();
            bar = c.Bars.Single();
            bar.TakeMarks();
            tick += 16; c.Process();
            Assert.That(bar.Fill.Moving, Is.True);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++) { tick += 7; c.Process(); }
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Assert.That(Alloc.Least(Window), Is.Zero);
        Assert.That(bar.Fill.Moving, Is.False);
        Assert.That(bar.TakeMarks(), Is.EqualTo(NativeTargetBar.Marks.Fill), "only the fill was drawn again");
        for (int i = 0; i < 100; i++) { tick += 16; c.Process(); }
        Assert.That(bar.Marked, Is.EqualTo(NativeTargetBar.Marks.None), "nothing is drawn while nothing changes");
    }

    const int StagedBoss = -4;

    /// <summary>The same HP text in the same room as the movie's bar gives it, for long names, races and numbers.</summary>
    [Test, GameData]
    public void TheNativeHpTextTakesTheRoomTheMoviesDoes([Values] BossHpFormat format, [Values(1, 3, 4, 5, StagedBoss)] int form)
    {
        bool stages = form == StagedBoss;
        int npcClass = stages ? 4 : form;
        var rigs = new[] { new BarRig(false), new BarRig(true) };
        foreach (string name in new[] { "Al", "A name of some length", "A target with a really very long name, and more" })
        foreach (long max in new[] { 900L, 1234567, 98765432109 })
        foreach (int part in new[] { 100, 37 })
        {
            foreach (var r in rigs)
            {
                r.C.SetHpFormat(format);
                var a = TrackedNpc(r.C, 30, npcClass);
                (a.Tag5, a.Name, a.Race, a.MaxHp, a.PrevHp, a.Hp, a.AccumDamage) = (stages, name, 3, max, max, max * part / 100, max * part / 30);
                r.C.Damaged(30, TrailRig.Self, TrailRig.Self);
            }
            var h = rigs[0].H;
            var g = h.Get(rigs[0].C.ShownClip, "m_gauge");
            var hp = (AsTextField)h.Get(g, "m_hp");
            var (nameField, type, mark) = (h.Get(g, "m_name") as AsTextField, h.Get(g, "m_type") as AsTextField, h.Get(g, "m_tag") as AsDisplayObject);
            var bar = rigs[1].C.Bars.Single(b => b.Clip.visible);
            var (x, w) = bar.Is.Kind switch { 0 => (342.0, 400.0), 1 => (410.6, 305.4), 2 => (316.25, 173.0), _ => (164.25, 180.0) };
            double left = 0;
            if (nameField is { text.Length: > 0 }) left = nameField.x + 2 + Math.Min(nameField.textWidth, nameField.width - 4);
            if (mark is { visible: true }) left = Math.Max(left, mark.x + mark.width);
            if (type is { text.Length: > 0 }) left = Math.Max(left, type.x + 2 + Math.Min(type.textWidth, type.width - 4));
            string text = hp.text;
            double width = hp.width, at = hp.x;
            var fit = bar.FitHp(x, w, left, format == BossHpFormat.Raw, s => { hp.text = s; double t = hp.TextW(); return t; });
            hp.text = text;
            Assert.That(fit.Text, Is.EqualTo(text), $"{name} {max} {part}");
            Assert.That((fit.Width, x + w - fit.Width), Is.EqualTo((width, at)).Within(0.06), $"{name} {max} {part}");
        }
    }

    /// <summary>The icons a bar shows; a row keeps the slots of the ones that went.</summary>
    static int Icons(NativeTargetBar bar)
    {
        int n = 0;
        foreach (var row in new[] { bar.Strip.Buffs, bar.Strip.Debuffs })
            for (int i = 0; i < row.Count; i++) if (row[i] != null) n++;
        return n;
    }
}
