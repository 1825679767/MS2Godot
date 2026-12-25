using System.Collections.Generic;
using Ms2.Avm2;
using Ms2.Formats.Options;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The upper HP bar's right-aligned <c>m_hp</c> text never paints over the name, race or tag text on its left, on the real
/// <c>uiupperhpbar</c> movie: every bar kind (normal, elite, boss, accumulated damage) x name lengths (up to longer than the
/// name field) x race texts (none, the "unknown" race, the longest race text) x HP sizes (1 to 13 digits) x every
/// <see cref="BossHpFormat"/>, on both data sets. The overlap is judged by the drawn text: right aligned in the box less its
/// 2 px gutters and, being TEXTAUTOSZ_SHRINK, drawn no wider than that view. Raw keeps the movie's box exactly when it fits.
/// </summary>
[DataFixture]
public class UpperHpBarFitTests
{
    const int Self = 1;
    /// <summary>UpperHpBarController's HpTextGap: the drawn HP text starts this far right of the name / race / tag end.</summary>
    const double Gap = 6;

    /// <summary>What the fit did to one bar: the percent dropped, the compact number used for Commas + %, the HP box
    /// narrowed, the race field cut. Judged against the full text (every bar here has a percent) and the movie's widths.</summary>
    sealed class Fallbacks
    {
        public int Bars, PercentDropped, Compact, Narrowed, RaceCut;
        public void Count(UiHost h, BossHpFormat fmt, object g, double hpBaseW, double typeBaseW)
        {
            Bars++;
            string text = Rt.ToString(h.Get(h.Get(g, "m_hp"), "text"));
            if (fmt != BossHpFormat.Raw && !text.Contains('(')) PercentDropped++;
            if (fmt == BossHpFormat.CommasPercent && text.IndexOfAny(new[] { 'M', 'B', 'T' }) >= 0) Compact++;
            if (Num(h, h.Get(g, "m_hp"), "width") < hpBaseW - 0.01) Narrowed++;
            if (Num(h, h.Get(g, "m_type"), "width") < typeBaseW - 0.01) RaceCut++;
        }
        public override string ToString() =>
            $"bars={Bars} percentDropped={PercentDropped} compact={Compact} narrowed={Narrowed} raceCut={RaceCut}";
    }

    /// <summary>The movie's own m_hp / m_type widths of every bar kind, read on a short name with no race before any fit
    /// could change them, by clip.</summary>
    static Dictionary<object, (double Hp, double Type)> BaseWidths(UpperHpBarController c, UiHost h)
    {
        var r = new Dictionary<object, (double, double)>();
        int id = 900;
        foreach (var (cls, tag5) in new[] { (1, false), (2, false), (3, false), (4, false), (4, true) })
        {
            Npc(c, ++id, cls, tag5, "Imp", 0, 100, 50, 50);
            c.Damaged(id, Self, Self);
            var g = h.Get(c.ShownClip, "m_gauge");
            r.TryAdd(c.ShownClip, (Num(h, h.Get(g, "m_hp"), "width"), Num(h, h.Get(g, "m_type"), "width")));
        }
        return r;
    }

    static double Num(UiHost h, object f, string p) => Rt.ToNumber(h.Get(f, p));

    static double DrawnEnd(UiHost h, object f)
    {
        if (f == null || string.IsNullOrEmpty(Rt.ToString(h.Get(f, "text")))) return 0;
        return Num(h, f, "x") + 2 + System.Math.Min(Num(h, f, "textWidth"), System.Math.Max(0, Num(h, f, "width") - 4));
    }

    static double LeftEnd(UiHost h, object g)
    {
        double r = System.Math.Max(DrawnEnd(h, h.Get(g, "m_name")), DrawnEnd(h, h.Get(g, "m_type")));
        if (h.Get(g, "m_tag") is { } tag && h.Get(tag, "visible") is true) r = System.Math.Max(r, Num(h, tag, "x") + Num(h, tag, "width"));
        return r;
    }

    static double HpDrawnStart(UiHost h, object hp)
    {
        double w = Num(h, hp, "width");
        return Num(h, hp, "x") + w - 2 - System.Math.Min(Num(h, hp, "textWidth"), w - 4);
    }

    static UpperHpBarController.Actor Npc(UpperHpBarController c, int id, int cls, bool tag5, string name, int race, long max, long hp, long accum)
    {
        var a = c.Track(id);
        a.IsNpc = true; a.NpcId = 21900097; a.NpcClass = cls; a.Tag5 = tag5; a.IsBoss = cls >= 3;
        a.Name = name; a.Level = 50; a.Race = race;
        a.MaxHp = max; a.PrevHp = max; a.Hp = hp; a.AccumDamage = accum;
        return a;
    }

    [Test, GameData]
    public void HpTextNeverOverlapsNameRaceOrTagAcrossKindsNamesRacesSizesAndFormats()
    {
        var model = HudTests.Model();
        int longestRace = 0;
        for (int r = 1; r < Ms2.Formats.World.NpcTable.RaceKeys.Length; r++)
            if ((model.Tables.RaceName(r)?.Length ?? 0) > (model.Tables.RaceName(longestRace)?.Length ?? 0)) longestRace = r;
        Assert.That(model.Tables.RaceName(1), Is.Not.Empty, "the unknown race has a text on this data set");
        Assert.That(longestRace, Is.GreaterThan(0));

        var names = new[] { "Imp", "Blackstar Gangster", "Blackstar Gangster Lieutenant", "Blackstar Gangster Lieutenant Commander of Kandura" };
        var races = new[] { 0, 1, longestRace };
        var maxes = new long[] { 9, 19_630, 1_234_567, 987_654_321, 5_161_260_047_113 };
        var kinds = new (int Cls, bool Tag5, bool Over)[] { (1, false, false), (3, false, false), (4, false, false), (4, true, false), (4, true, true) };
        int hits = 0, overlaps = 0, moved = 0, rawBoxChanged = 0;
        var fails = new List<string>();
        foreach (var fmt in new[] { BossHpFormat.CompactPercent, BossHpFormat.CommasPercent, BossHpFormat.Raw })
        {
            var c = new UpperHpBarController { LocalTargetId = Self, HpFormat = fmt };
            var h = HudTests.Load(c, model);
            var widths = BaseWidths(c, h);
            var fb = new Fallbacks();
            var baseBox = new Dictionary<int, (double X, double W)>();
            int id = 1000;
            foreach (var k in kinds)
                foreach (var name in names)
                    foreach (int race in races)
                        foreach (long max in maxes)
                        {
                            long hp = max * 781 / 1000;
                            long accum = k.Over ? max * 2 + max / 3 : max - hp;
                            Npc(c, ++id, k.Cls, k.Tag5, name, race, max, hp, accum);
                            c.Damaged(id, Self, Self);
                            hits++;
                            var g = h.Get(c.ShownClip, "m_gauge");
                            var f = h.Get(g, "m_hp");
                            int slot = k.Tag5 ? 0 : k.Cls;
                            if (!baseBox.ContainsKey(slot)) baseBox[slot] = (Num(h, f, "x"), Num(h, f, "width"));
                            double left = LeftEnd(h, g), start = HpDrawnStart(h, f);
                            string what = $"{fmt} cls={k.Cls} tag5={k.Tag5} over={k.Over} '{name}' race={race} max={max}: text='{Rt.ToString(h.Get(f, "text"))}' start={start:0.#} leftEnd={left:0.#}";
                            if (start < left + Gap - 0.01) { overlaps++; if (fails.Count < 12) fails.Add("overlap " + what); }
                            var (hpW, typeW) = widths[c.ShownClip];
                            if (!k.Over) fb.Count(h, fmt, g, hpW, typeW);   // an over-max accumulation has no percent
                            var (bx, bw) = baseBox[slot];
                            // a twip (0.05) is the grid the field is set on
                            if (System.Math.Abs(Num(h, f, "x") + Num(h, f, "width") - (bx + bw)) > 0.06) { moved++; if (fails.Count < 12) fails.Add($"right edge moved {Num(h, f, "x") + Num(h, f, "width") - (bx + bw):0.####} {what}"); }
                            if (fmt == BossHpFormat.Raw
                                && System.Math.Min(((Ms2.Avm2.Flash.AsTextField)f).TextW(), bw - 4) <= bx + bw - 2 - 6 - left
                                && (Num(h, f, "width") != bw || Num(h, f, "x") != bx)) { rawBoxChanged++; if (fails.Count < 12) fails.Add("raw box changed " + what); }
                        }
            TestContext.Progress.WriteLine($"{DataSets.Name} upper hp fit sweep {fmt}: {fb}");
            Assert.That(h.RT.Errors, Is.Empty);
        }
        TestContext.Progress.WriteLine($"{DataSets.Name} upper hp fit sweep: hits={hits} overlaps={overlaps} rightEdgeMoved={moved} rawBoxChanged={rawBoxChanged}");
        Assert.That(fails, Is.Empty, string.Join("\n", fails));
    }

    /// <summary>Loose ceilings on the fallbacks over the whole npc list, so a change that silently shortens many more bars
    /// shows up. The counts follow the length of the npc names and race texts, so they differ by text language: ceilings are
    /// shares of the bars, about 1.25x the largest of the three text sets. Measured when written (KMS Korean / KMS with English
    /// texts / GMS2, of 3737 / 3737 / 3162 bars): Compact+% dropped 854 / 945 / 666; Commas+% dropped 1743 / 1744 / 1499,
    /// compact 1230 / 1272 / 884; narrowed 305 / 561 / 306 (Raw 857 / 954 / 675); race cut 305 / 315 / 54 in every format.</summary>
    static void LooseFallbackBounds(BossHpFormat fmt, Fallbacks fb)
    {
        Assert.That(fb.Bars, Is.GreaterThan(0));
        double share(int n) => (double)n / fb.Bars;
        Assert.That(share(fb.RaceCut), Is.LessThanOrEqualTo(0.11), $"race cut: {fb}");
        switch (fmt)
        {
            case BossHpFormat.Raw:
                Assert.That(fb.PercentDropped + fb.Compact, Is.Zero, $"raw text never changes: {fb}");
                Assert.That(share(fb.Narrowed), Is.LessThanOrEqualTo(0.32), $"narrowed: {fb}");
                break;
            case BossHpFormat.CompactPercent:
                Assert.That(fb.Compact, Is.Zero, $"already compact: {fb}");
                Assert.That(share(fb.PercentDropped), Is.LessThanOrEqualTo(0.32), $"percent dropped: {fb}");
                Assert.That(share(fb.Narrowed), Is.LessThanOrEqualTo(0.19), $"narrowed: {fb}");
                break;
            default:
                Assert.That(share(fb.PercentDropped), Is.LessThanOrEqualTo(0.59), $"percent dropped: {fb}");
                Assert.That(share(fb.Compact), Is.LessThanOrEqualTo(0.43), $"compact: {fb}");
                Assert.That(share(fb.Narrowed), Is.LessThanOrEqualTo(0.19), $"narrowed: {fb}");
                break;
        }
    }

    [Test, GameData]
    public void LongNameAndRaceOnNormalBarDropsThePercentAndKeepsTheNumber()
    {
        // the reported case: a level 50 normal mob named "Blackstar Gangster" whose race is the unknown race (raceString
        // "unknown" in its npc data on both data sets), 15331 of 19630 HP, Compact + %
        var model = HudTests.Model();
        var c = new UpperHpBarController { LocalTargetId = Self, HpFormat = BossHpFormat.CompactPercent };
        var h = HudTests.Load(c, model);
        Npc(c, 500, 1, false, "Blackstar Gangster", 1, 19_630, 15_331, 0);
        c.Damaged(500, Self, Self);
        var g = h.Get(c.ShownClip, "m_gauge");
        var f = h.Get(g, "m_hp");
        Assert.That(Rt.ToString(h.Get(h.Get(g, "m_type"), "text")), Does.StartWith("| "));
        Assert.That(Rt.ToString(h.Get(f, "text")), Is.EqualTo("15,331"), "the percent goes first when the full text reaches the race");
        Assert.That(HpDrawnStart(h, f), Is.GreaterThanOrEqualTo(LeftEnd(h, g) + 6));

        // a short name keeps the full text, and the next hit on a long name gets its own fit again
        Npc(c, 501, 1, false, "Imp", 0, 19_630, 15_331, 0);
        c.Damaged(501, Self, Self);
        Assert.That(Rt.ToString(h.Get(f, "text")), Is.EqualTo("15,331 (78.1%)"));
        Assert.That(HpDrawnStart(h, f), Is.GreaterThanOrEqualTo(LeftEnd(h, g) + 6));

        // switching to Raw restores the movie's own box and digits
        c.SetHpFormat(BossHpFormat.Raw);
        Assert.That(Rt.ToString(h.Get(f, "text")), Is.EqualTo("15331"));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>The whole npc list: every hostile npc with a name, on the bar its class and tags pick, with its own race text,
    /// at 78.1% of a 13-digit HP in every format.</summary>
    [Test, GameData]
    public void EveryHostileNpcNameAndRaceLeavesTheHpTextClear()
    {
        var model = HudTests.Model();
        using var packs = new Ms2.Formats.Pack.PackSet(DataSets.Dir());
        var rows = new List<Ms2.Formats.World.NpcRow>();
        foreach (var r in new Ms2.Formats.World.NpcTable(packs).Rows)
            if (r.Friendly == 0 && !string.IsNullOrEmpty(r.Name)) rows.Add(r);
        Assert.That(rows.Count, Is.GreaterThan(1000));
        var counts = new List<(BossHpFormat Fmt, Fallbacks Fb)>();
        int hits = 0, overlaps = 0;
        var fails = new List<string>();
        foreach (var fmt in new[] { BossHpFormat.CompactPercent, BossHpFormat.CommasPercent, BossHpFormat.Raw })
        {
            var c = new UpperHpBarController { LocalTargetId = Self, HpFormat = fmt };
            var h = HudTests.Load(c, model);
            var widths = BaseWidths(c, h);
            var fb = new Fallbacks();
            int id = 1000;
            foreach (var r in rows)
            {
                var a = c.Track(++id);
                a.FromRow(r);
                a.MaxHp = 5_161_260_047_113; a.PrevHp = a.MaxHp; a.Hp = a.MaxHp * 781 / 1000; a.AccumDamage = a.MaxHp - a.Hp;
                c.Damaged(id, Self, Self);
                hits++;
                var g = h.Get(c.ShownClip, "m_gauge");
                var f = h.Get(g, "m_hp");
                double left = LeftEnd(h, g), start = HpDrawnStart(h, f);
                var (hpW, typeW) = widths[c.ShownClip];
                fb.Count(h, fmt, g, hpW, typeW);
                if (start < left + Gap - 0.01)
                {
                    overlaps++;
                    if (fails.Count < 12) fails.Add($"{fmt} npc {r.Id} class={r.Class} '{r.Name}' race={r.Race}: text='{Rt.ToString(h.Get(f, "text"))}' start={start:0.#} leftEnd={left:0.#}");
                }
            }
            TestContext.Progress.WriteLine($"{DataSets.Name} upper hp fit npc list {fmt}: {fb}");
            counts.Add((fmt, fb));
            Assert.That(h.RT.Errors, Is.Empty);
        }
        TestContext.Progress.WriteLine($"{DataSets.Name} upper hp fit npc list: npcs={rows.Count} hits={hits} overlaps={overlaps}");
        Assert.That(fails, Is.Empty, string.Join("\n", fails));
        foreach (var (fmt, fb) in counts) LooseFallbackBounds(fmt, fb);   // last, so every format's counts are printed
    }
}
