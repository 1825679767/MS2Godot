using System.Collections.Generic;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// P2 boss HP bar readability on the real <c>uiupperhpbar</c> movie across both KMS and GMS2 data:
/// default-on compact + % formatting for 12- and 13-digit raid bosses (Black Bean, Blue Rook), live switching to
/// Commas + % and back to Raw (Original), non-clipping <c>m_hp</c> width adjustment, Experimental option note width,
/// and zero allocation while idle.
/// </summary>
[DataFixture]
public class UpperHpBarFormatTests
{
    static string HpTextOf(UiHost h, object clip) =>
        Rt.ToString(h.Get(h.Get(clip, "m_gauge"), "m_hp") is { } f ? h.Get(f, "text") : null);

    static (double TextW, double FieldW) HpWidthsOf(UiHost h, object clip)
    {
        var f = h.Get(h.Get(clip, "m_gauge"), "m_hp");
        return (Rt.ToNumber(h.Get(f, "textWidth")), Rt.ToNumber(h.Get(f, "width")));
    }

    [Test, GameData]
    public void BossHpBarDefaultsToCompactPercent()
    {
        const int self = 1, bossId = 100;
        var c = new UpperHpBarController { LocalTargetId = self };
        var h = HudTests.Load(c, HudTests.Model());
        var boss = c.Track(bossId);
        boss.IsNpc = true; boss.NpcId = 23000101; boss.NpcClass = 4; boss.IsBoss = true;
        boss.Name = "Black Bean"; boss.Level = 70;
        boss.MaxHp = 510_564_440_087; boss.PrevHp = boss.MaxHp; boss.Hp = 510_053_875_647;

        c.Damaged(bossId, self, self);
        Assert.That(h.RT.Errors, Is.Empty);
        Assert.That(HpTextOf(h, c.ShownClip), Is.EqualTo("510.1B (99.9%)"), "default-on Compact + %");
        var (twCompact, fwCompact) = HpWidthsOf(h, c.ShownClip);
        TestContext.Progress.WriteLine($"{DataSets.Name} Black Bean compact: textWidth={twCompact:0.#} width={fwCompact:0.#}");
        Assert.That(twCompact, Is.LessThanOrEqualTo(fwCompact), "compact text must not clip m_hp");
    }

    [Test, GameData]
    public void BossHpBarSwitchesLiveBetweenFormatsWithoutClippingAndZeroIdleAlloc()
    {
        const int self = 1, bossId = 100;
        var c = new UpperHpBarController { LocalTargetId = self };
        var h = HudTests.Load(c, HudTests.Model());
        var boss = c.Track(bossId);
        boss.IsNpc = true; boss.NpcId = 23000400; boss.NpcClass = 4; boss.IsBoss = true;
        boss.Name = "Blue Rook"; boss.Level = 70;
        boss.MaxHp = 5_161_260_047_113; boss.PrevHp = boss.MaxHp; boss.Hp = 5_161_260_047_113;

        c.Damaged(bossId, self, self);
        Assert.That(HpTextOf(h, c.ShownClip), Is.EqualTo("5.16T (100%)"));
        var (_, fwBase) = HpWidthsOf(h, c.ShownClip);

        // Switch live to Commas + % on a 13-digit boss (Blue Rook)
        c.SetHpFormat(BossHpFormat.CommasPercent);
        Assert.That(HpTextOf(h, c.ShownClip), Is.EqualTo("5,161,260,047,113 (100%)"));
        var (twCommas, fwCommas) = HpWidthsOf(h, c.ShownClip);
        TestContext.Progress.WriteLine($"{DataSets.Name} Blue Rook commas: textWidth={twCommas:0.#} width={fwCommas:0.#}");
        Assert.That(twCommas, Is.LessThanOrEqualTo(fwCommas), "widened m_hp must fit 13-digit Commas + % without clipping");

        // Switch live back to Raw (Original): matches GetHpBarValues (@0x141b4a150)
        c.SetHpFormat(BossHpFormat.Raw);
        Assert.That(HpTextOf(h, c.ShownClip), Is.EqualTo("5161260047113"));
        var (twRaw, fwRaw) = HpWidthsOf(h, c.ShownClip);
        Assert.That(fwRaw, Is.EqualTo(fwBase).Within(0.5), "switching back restores base m_hp width");
        Assert.That(twRaw, Is.LessThanOrEqualTo(fwRaw));

        // Zero per-frame allocation while HP holds under CompactPercent
        c.SetHpFormat(BossHpFormat.CompactPercent);
        c.Process();
        long used = Alloc.Least(() => { for (int i = 0; i < 400; i++) c.Process(); });
        Assert.That(used, Is.EqualTo(0), "formatted boss bar allocates 0 bytes while idle");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void Tag5AccumOverPhaseOmitsPercentageAndShieldPhaseShowsIt()
    {
        const int self = 1, bossId = 101;
        var c = new UpperHpBarController { LocalTargetId = self };
        var h = HudTests.Load(c, HudTests.Model());
        var boss = c.Track(bossId);
        boss.IsNpc = true; boss.NpcId = 21000001; boss.NpcClass = 4; boss.IsBoss = true; boss.Tag5 = true;
        boss.Name = "AccumBoss"; boss.Level = 50;
        boss.Hp = 10_000_000; boss.MaxHp = 10_000_000; boss.PrevHp = 10_000_000;
        boss.AccumDamage = 2_500_000;   // shield left: 7.5M of 10M (75.0%)

        c.Damaged(bossId, self, self);
        Assert.That(HpTextOf(h, c.ShownClip), Is.EqualTo("7.50M (75.0%)"));

        // Past first bar: unbounded cumulative damage over unit -> formatted compact without %
        boss.AccumDamage = 152_800_000; // over = 142.8M
        c.Process();
        Assert.That(HpTextOf(h, c.ShownClip), Is.EqualTo("142.8M"));

        c.SetHpFormat(BossHpFormat.Raw);
        Assert.That(HpTextOf(h, c.ShownClip), Is.EqualTo("142800000"));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void BossAndEliteHpBarWideningNeverOverlapsLongNameOrRaceLabel()
    {
        const int self = 1;
        var model = HudTests.Model();
        var c = new UpperHpBarController { LocalTargetId = self, HpFormat = BossHpFormat.CommasPercent };
        var h = HudTests.Load(c, model);

        static double NameRightOf(UiHost host, object clip)
        {
            var g = host.Get(clip, "m_gauge");
            double r = 0;
            if (host.Get(g, "m_name") is { } nf && !string.IsNullOrEmpty(Rt.ToString(host.Get(nf, "text"))))
                r = System.Math.Max(r, Rt.ToNumber(host.Get(nf, "x")) + Rt.ToNumber(host.Get(nf, "textWidth")));
            if (host.Get(g, "m_type") is { } tf && !string.IsNullOrEmpty(Rt.ToString(host.Get(tf, "text"))))
                r = System.Math.Max(r, Rt.ToNumber(host.Get(tf, "x")) + Rt.ToNumber(host.Get(tf, "textWidth")));
            return r;
        }

        // Find a real non-empty race id in the active dataset (works on both KMS and GMS2)
        int raceId = 0;
        for (int r = 1; r <= 30; r++)
        {
            if (!string.IsNullOrEmpty(model.Tables.RaceName(r))) { raceId = r; break; }
        }
        Assert.That(raceId, Is.GreaterThan(0), "dataset should provide a non-empty race label");

        // 1. Boss whose name + race fits left of the movie's base m_hp.x (~411), under 13-digit Commas + %:
        //    m_hp widens only as far as nameRight + 8 and never overlaps m_name or m_type.
        var boss = c.Track(201);
        boss.IsNpc = true; boss.NpcId = 23000101; boss.NpcClass = 4; boss.IsBoss = true;
        boss.Name = "Black Bean"; boss.Level = 70; boss.Race = raceId;
        boss.MaxHp = 5_161_260_047_113; boss.PrevHp = boss.MaxHp; boss.Hp = 5_161_260_047_113;
        c.Damaged(201, self, self);

        var bossHp = h.Get(h.Get(c.ShownClip, "m_gauge"), "m_hp");
        double bossHpX = Rt.ToNumber(h.Get(bossHp, "x"));
        double bossHpW = Rt.ToNumber(h.Get(bossHp, "width"));
        double bossNameRight = NameRightOf(h, c.ShownClip);
        TestContext.Progress.WriteLine($"{DataSets.Name} Black Bean + race: nameRight={bossNameRight:0.#} hpX={bossHpX:0.#} hpW={bossHpW:0.#}");
        Assert.That(bossHpX, Is.GreaterThanOrEqualTo(bossNameRight + 4),
            "widening m_hp on m_boss must stay clear of m_name / m_type");

        // 2. Extra-long boss name whose label already reaches past base m_hp.x: FitHpField must keep base m_hp.x instead
        //    of widening further left across the name.
        var longBoss = c.Track(203);
        longBoss.IsNpc = true; longBoss.NpcId = 23000401; longBoss.NpcClass = 4; longBoss.IsBoss = true;
        longBoss.Name = "Chaos Papulatus"; longBoss.Level = 70; longBoss.Race = raceId;
        longBoss.MaxHp = 5_161_260_047_113; longBoss.PrevHp = longBoss.MaxHp; longBoss.Hp = 5_161_260_047_113;
        c.Damaged(203, self, self);

        double longBossHpX = Rt.ToNumber(h.Get(bossHp, "x"));
        double longBossNameRight = NameRightOf(h, c.ShownClip);
        TestContext.Progress.WriteLine($"{DataSets.Name} Chaos Papulatus + race: nameRight={longBossNameRight:0.#} hpX={longBossHpX:0.#}");
        Assert.That(longBossHpX, Is.GreaterThanOrEqualTo(408.0),
            "m_hp must not widen left of its movie base position when name+type already reach it");

        // 3. Elite with name + race fitting left of base m_hp.x (~316) and 12-digit Commas + %
        var elite = c.Track(202);
        elite.IsNpc = true; elite.NpcId = 21000002; elite.NpcClass = 3; elite.IsBoss = true;
        elite.Name = "Imp"; elite.Level = 70; elite.Race = raceId;
        elite.MaxHp = 510_053_875_647; elite.PrevHp = elite.MaxHp; elite.Hp = 510_053_875_647;
        c.Damaged(202, self, self);

        var eliteHp = h.Get(h.Get(c.ShownClip, "m_gauge"), "m_hp");
        double eliteHpX = Rt.ToNumber(h.Get(eliteHp, "x"));
        double eliteNameRight = NameRightOf(h, c.ShownClip);
        TestContext.Progress.WriteLine($"{DataSets.Name} Imp + race elite: nameRight={eliteNameRight:0.#} hpX={eliteHpX:0.#}");
        Assert.That(eliteHpX, Is.GreaterThanOrEqualTo(eliteNameRight + 4),
            "widening m_hp on m_elite must stay clear of m_name / m_type");
        Assert.That(h.RT.Errors, Is.Empty);
    }
}
