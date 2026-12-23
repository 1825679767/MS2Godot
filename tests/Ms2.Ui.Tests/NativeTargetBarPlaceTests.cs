using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class HudTests
{
    /// <summary>What stands under the target bar is placed below its root: the engine's bar says the same room as the movie's, with
    /// no target and with each of its forms.</summary>
    [Test, GameData]
    public void TheLinesUnderTheTargetBarStandWhereTheyDoUnderTheMovies()
    {
        var places = new List<string>[] { new(), new() };
        foreach (bool native in new[] { false, true })
        {
            uint now = 1000;
            var c = new UpperHpBarController { LocalTargetId = TrailRig.Self, TickMs = () => now };
            var h = native ? BarRig.LoadPart(c) : LoadWithLibraries(c, Model());
            void Note(int form)
            {
                var lines = new SystemTextController { UpperHpBar = c };
                var on = Load(lines, h.Model);
                places[native ? 1 : 0].Add($"{form}: lines {on.Get(on.Entity, "y")}, below {c.Bottom}, boss bar {c.BossBarBottom:0}");
            }
            Note(0);
            foreach (int form in new[] { 1, 3, 4, StagedBoss })
            {
                TrackedNpc(c, 30, form == StagedBoss ? 4 : form, boss: form != 1, tag5: form == StagedBoss);
                c.Damaged(30, TrailRig.Self, TrailRig.Self);
                for (int i = 0; i < 40; i++) { now += 17; c.Process(); h.Player.Tick(); }
                Note(form);
            }
        }
        Assert.That(places[1], Is.EqualTo(places[0]));
    }

    /// <summary>A target's effect that ends while the bar of its form shows another target is not there when it comes back.</summary>
    [Test, GameData]
    public void AnEffectThatEndedMeanwhileDoesNotComeBackWithItsTarget([Values] bool native, [Values(7, 8)] int ends)
    {
        var (c, h, _, list) = BossWithTwoEffects(native);
        TrackedNpc(c, 31, 4, boss: true);
        c.Damaged(31, TrailRig.Self, TrailRig.Self);
        c.Process();
        list.Apply(StripRemove(30, ends));
        c.Process();
        c.Damaged(30, TrailRig.Self, TrailRig.Self);
        c.Process();
        Assert.That(c.BuffKeysOf(30), Is.EqualTo(new[] { 15 - ends }));
        if (native) Assert.That(Icons(c.Bars.Single()), Is.EqualTo(1));
        list.Apply(StripRemove(30, 15 - ends));
        c.Process();
        if (native) Assert.That(Icons(c.Bars.Single()), Is.Zero);
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>More effects than the bar has places for: the number of the hidden ones stands where the movie's stands and looks the same.</summary>
    [Test, GameData]
    public void TheNumberOfHiddenEffectsLooksLikeTheMovies()
    {
        var says = new List<string>();
        string font = null;
        foreach (bool native in new[] { false, true })
        {
            uint now = 1000;
            var c = new UpperHpBarController { LocalTargetId = TrailRig.Self, TickMs = () => now, IconFont = font };
            var h = native ? BarRig.LoadPart(c) : LoadWithLibraries(c, Model());
            TrackedNpc(c, 30, 4, boss: true);
            var list = new AdditionalBuffList(StripLevel) { OwnerIsNpc = true, OwnerIsBoss = true, UpperBar = () => c, UpperTargetId = TrailRig.Self };
            c.Damaged(30, TrailRig.Self, TrailRig.Self);
            for (int i = 0; i < 24; i++) list.Apply(StripAdd(30, 100 + i, StripPlain));
            for (int i = 0; i < 30; i++) { now += 17; c.Process(); h.Player.Tick(); }
            var m = c.StripOf(30);
            var badge = m.BuffOverflowBadge ?? m.DebuffOverflowBadge;
            Assert.That(badge, Is.Not.Null);
            var (x, y) = badge.LocalToGlobal(0, 0);
            says.Add($"{badge.Text} {m.BuffOverflow + m.DebuffOverflow} at {x} {y} seen {badge.visible} font {badge.Format.font} {badge.Format.size} {badge.Format.color} {badge.Format.align} " +
                $"{badge.antiAliasType} box {badge.Box}");
            font ??= badge.Format.font as string;
            Assert.That(h.RT.Errors, Is.Empty);
        }
        Assert.That(font, Is.Not.Null.And.Not.Empty);
        Assert.That(says[1], Is.EqualTo(says[0]));
    }
}
