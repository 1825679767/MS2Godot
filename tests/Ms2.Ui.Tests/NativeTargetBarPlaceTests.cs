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
}
