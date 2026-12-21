using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>Our day and night cycle (<see cref="DayNight"/>): the clock, the blend and which fields it runs on.</summary>
[DataFixture]
public class DayNightTests
{
    static readonly Vector3 TriaAmbient = new(0.55f, 0.6f, 0.7f);

    [Test]
    public void ClockRunsOverTheCycleFromUtc()
    {
        var epoch = DateTime.UnixEpoch;
        Assert.That(DayNight.TimeOfDay(epoch), Is.EqualTo(0).Within(1e-9));
        Assert.That(DayNight.TimeOfDay(epoch.AddSeconds(DayNight.CycleSeconds / 2)), Is.EqualTo(0.5).Within(1e-9));
        Assert.That(DayNight.TimeOfDay(epoch.AddSeconds(DayNight.CycleSeconds * 1000 + 1800)), Is.EqualTo(0.25).Within(1e-9));
        Assert.That(DayNight.TimeOfDay(epoch.AddSeconds(-1800)), Is.EqualTo(0.75).Within(1e-9));
        Assert.That(DayNight.Step(0.999999), Is.EqualTo(DayNight.Steps - 1));
        Assert.That(DayNight.Step(DayNight.TimeOfStep(77)), Is.EqualTo(77));
        Assert.That(DayNight.Forced("0.75"), Is.EqualTo(0.75));
        Assert.That(DayNight.Forced("1"), Is.EqualTo(0));
        Assert.That(DayNight.Forced("2"), Is.Null);
        Assert.That(DayNight.Forced("dusk"), Is.Null);
        Assert.That(DayNight.Forced(null), Is.Null);
    }

    /// <summary>Noon is the field's own look: every multiplier one, no grey, the field's own sun direction.</summary>
    [Test]
    public void NoonIsTheFieldsOwnLook()
    {
        var s = DayNight.State.Noon;
        Assert.That((s.Day, s.Twilight, s.SunStrength, s.Moon), Is.EqualTo((1f, 0f, 1f, false)));
        Assert.That(DayNight.Ambient(s), Is.EqualTo(Vector3.One));
        Assert.That(DayNight.Sun(s), Is.EqualTo(Vector3.One));
        Assert.That(DayNight.Sky(s), Is.EqualTo(Vector3.One));
        Assert.That(DayNight.Lamps(s), Is.EqualTo(1f));
        Assert.That(DayNight.Apply(TriaAmbient, DayNight.Ambient(s), s), Is.EqualTo(TriaAmbient));
        var d = Vector3.Normalize(new Vector3(0.3f, -0.8f, 0.5f));
        var n = DayNight.Direction(d, s);
        Assert.That((n - d).Length(), Is.LessThan(1e-5f));
    }

    /// <summary>A server colour is the field's own when every channel is within one byte step of it (the field property
    /// carries a byte per channel), so the cycle takes the light back after a re-send of the field's own colour.</summary>
    [Test]
    public void OwnColourWithinAByte()
    {
        var own = new Vector3(0.62f, 0.55f, 0.48f);
        var resent = new Vector3(MathF.Round(own.X * 255) / 255, MathF.Round(own.Y * 255) / 255, MathF.Round(own.Z * 255) / 255);
        Assert.That(DayNight.SameColour(own, own), Is.True);
        Assert.That(DayNight.SameColour(resent, own), Is.True);
        Assert.That(DayNight.SameColour(own + new Vector3(0, 2.5f / 255, 0), own), Is.False);
        Assert.That(DayNight.SameColour(new Vector3(0.9f, 0.2f, 0.2f), own), Is.False);
    }

    /// <summary>Night reads from colour, not darkness: the ambient turns blue (its blue over one, which costs next to no
    /// brightness) without getting much darker, the moon is a cool key well under the sun; dusk warms the sun; dawn is warm;
    /// the lamps rise at night.</summary>
    [Test]
    public void NightIsDarkBlueAndDuskWarm()
    {
        var night = DayNight.At(0);
        Assert.That((night.Day, night.Moon), Is.EqualTo((0f, true)));
        var a = DayNight.Apply(TriaAmbient, DayNight.Ambient(night), night);
        Assert.That(Luma(a), Is.LessThan(Luma(TriaAmbient)));
        Assert.That(Luma(a), Is.GreaterThan(0.6f * Luma(TriaAmbient)));
        Assert.That(a.Z / TriaAmbient.Z, Is.GreaterThan(1.3f * a.X / TriaAmbient.X), "the ambient turns blue");
        var moon = DayNight.Sun(night);
        Assert.That(Luma(moon), Is.InRange(0.4f, 0.7f), "the moon is a key, well under the sun");
        Assert.That(moon.Z, Is.GreaterThan(moon.X * 1.5f));
        Assert.That(DayNight.Lamps(night), Is.EqualTo(DayNight.NightLampBoost));
        var dusk = DayNight.At(0.74);
        Assert.That(dusk.Twilight, Is.GreaterThan(0.5f));
        var sun = DayNight.Sun(dusk);
        Assert.That(sun.X, Is.GreaterThan(sun.Z * 1.5f));
        // dawn's ambient is warm, not mauve: the dusk tint lerped with the night's blue keeps blue near green
        var dawn = DayNight.Ambient(DayNight.At(0.27));
        Assert.That(dawn.X, Is.GreaterThan(dawn.Z));
        Assert.That(dawn.Z - dawn.Y, Is.LessThan(0.03f));
    }

    /// <summary>The blend is continuous over the cycle (no step larger than a small share between neighbouring steps), and
    /// the sun's dimmer share is zero where the sun turns into the moon, so the direction swap at the horizon shows nothing.</summary>
    [Test]
    public void BlendIsContinuousAndTheSwapIsDark() => Continuous(Vector3.Normalize(new Vector3(-0.4f, -0.7f, 0.3f)));

    /// <summary>A field sun lower than the cycle's lowest elevation (3 degrees) moves as smoothly, with no jump at noon, and
    /// noon keeps it.</summary>
    [Test]
    public void LowFieldSunHasNoNoonJump()
    {
        float e = 3f * MathF.PI / 180f, az = 30f * MathF.PI / 180f;
        var fieldDir = -new Vector3(MathF.Cos(e) * MathF.Cos(az), MathF.Sin(e), MathF.Cos(e) * MathF.Sin(az));
        Continuous(fieldDir);
        Assert.That((DayNight.Direction(fieldDir, DayNight.State.Noon) - fieldDir).Length(), Is.LessThan(1e-5f));
    }

    static void Continuous(Vector3 fieldDir)
    {
        var prev = DayNight.At(0);
        var prevDir = DayNight.Direction(fieldDir, prev);
        float worstLight = 0, worstDir = 0;
        for (int i = 1; i <= DayNight.Steps; i++)
        {
            var s = DayNight.At(DayNight.TimeOfStep(i % DayNight.Steps));
            worstLight = Math.Max(worstLight, (DayNight.Ambient(s) - DayNight.Ambient(prev)).Length());
            worstLight = Math.Max(worstLight, (DayNight.Sky(s) - DayNight.Sky(prev)).Length());
            var dir = DayNight.Direction(fieldDir, s);
            if (s.Moon == prev.Moon)
                worstDir = Math.Max(worstDir, MathF.Acos(Math.Clamp(Vector3.Dot(dir, prevDir), -1f, 1f)));
            else
                Assert.That(Math.Max(s.SunStrength, prev.SunStrength), Is.LessThan(0.01f), $"swap at step {i}");
            Assert.That(dir.Y, Is.LessThan(0f), $"the light shines down at step {i}");
            prev = s; prevDir = dir;
        }
        Assert.That(worstLight, Is.LessThan(0.02f));
        Assert.That(worstDir * 180 / MathF.PI, Is.LessThan(0.5f));
    }

    [Test]
    public void OpenSkyPictures()
    {
        Assert.That(DayNightFields.OpenSky("BG_Tria.dds"), Is.True);
        Assert.That(DayNightFields.OpenSky("BG_Henesys_A.dds,BG_Henesys_B.dds"), Is.True);
        Assert.That(DayNightFields.OpenSky("BG_Indoor_A.dds"), Is.False);
        Assert.That(DayNightFields.OpenSky("BG_Cave_B.dds"), Is.False);
        Assert.That(DayNightFields.OpenSky("BG_Lith_night.dds"), Is.False);
        Assert.That(DayNightFields.OpenSky("SW_Bg_A.dds"), Is.False);
        Assert.That(DayNightFields.OpenSky(""), Is.False);
        Assert.That(DayNightFields.OpenSky(null), Is.False);
    }

    [Test]
    public void FieldRule()
    {
        Assert.That(DayNightFields.Applies(2000001, 102, 1, "BG_Tria.dds"), Is.True);          // Tria
        Assert.That(DayNightFields.Applies(2000001, 102, 1, "BG_Indoor_A.dds"), Is.False);
        Assert.That(DayNightFields.Applies(2000001, 202, 1, "BG_Tria.dds"), Is.False);         // the shadow world
        Assert.That(DayNightFields.Applies(2000001, 102, 5, "BG_Tria.dds"), Is.False);         // a dungeon
        Assert.That(DayNightFields.Applies(52000012, 102, 1, "BG_Tria.dds"), Is.False);        // a quest instance
        Assert.That(DayNightFields.Applies(2000203, 102, 1, "BG_Henesys_A.dds"), Is.False);    // a misfit
    }

    [Test] [GameData("kms")] public void KmsFields() => Census("MS2_DATA", 150);
    [Test] [GameData("gms2")] public void Gms2Fields() => Census("MS2_GMS2_DATA", 150);

    /// <summary>Every field of the table through the rule: the home towns are in, no dungeon, home, pvp or shadow world field
    /// is, and every misfit is a field the rest of the rule takes (so the table holds no stale row).</summary>
    static void Census(string variable, int atLeast)
    {
        using var packs = new PackSet(DataSets.Dir());
        var taken = new List<FieldData>();
        int fields = 0;
        var misfitsTaken = new HashSet<int>();
        foreach (var e in FieldData.Document(packs).Root!.Elements("fieldData"))
        {
            var fd = FieldData.FromEntry(packs, e);
            if (fd?.XBlock == null) continue;
            fields++;
            string bg = null;
            try { bg = (string)MapXBlock.Load(packs, fd.XBlock)?.Root?.Element("clientProperty")?.Attribute("bgDay"); }
            catch (Exception) { continue; }
            if (Array.IndexOf(DayNightFields.Misfits, fd.Id) >= 0 && DayNightFields.Applies(fd.Id, fd.ContinentCode, fd.MapType, bg) == false
                && fd.Id / 1_000_000 == 2 && fd.ContinentCode is >= 101 and <= 105 && fd.MapType is 1 or 2 or 4 && DayNightFields.OpenSky(bg))
                misfitsTaken.Add(fd.Id);
            if (DayNightFields.Applies(fd, bg)) taken.Add(fd);
        }
        TestContext.Progress.WriteLine($"{variable}: {taken.Count} of {fields} fields; by continent "
            + string.Join(", ", taken.GroupBy(f => f.ContinentCode).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}"))
            + "; by map type " + string.Join(", ", taken.GroupBy(f => f.MapType).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}")));
        // the later GMS2 build (Steam depot) takes 149: its feature list gates more fields off
        if (DataSets.IsLaterGms2Build(packs)) atLeast = 140;
        Assert.That(taken.Count, Is.GreaterThan(atLeast));
        Assert.That(taken.Select(f => f.Id), Does.Contain(2000001));                         // Tria
        Assert.That(taken.All(f => f.MapType is 1 or 2 or 4 && f.ContinentCode != 202), Is.True);
        Assert.That(misfitsTaken, Is.EquivalentTo(DayNightFields.Misfits));
        foreach (var t in DayNightFields.Table.Where(t => !t.Off))
            Assert.That(taken.Select(f => f.Id), Does.Contain(t.Field), $"tuned row {t.Field} is a cycle field");
    }

    /// <summary>The dusk never falls below the night: the ambient stays at or over midnight's brightness and the sky at or
    /// over midnight's per channel at every step (the dusk tint outlasts the day, and took them under it), and around the
    /// horizon swap and while the moon is low the ambient carries the fill for the missing moonlight (the low moon left
    /// Kritias darker at 0.78 than at midnight), which is zero by day and at midnight and never over its bound.</summary>
    [Test]
    public void DuskIsNeverDarkerThanNight()
    {
        var mid = DayNight.At(0);
        for (int i = 0; i < DayNight.Steps; i++)
        {
            var s = DayNight.At(DayNight.TimeOfStep(i));
            // by brightness: the night's blue over one fades through the twilight, so a channel may sit under the midnight's
            Assert.That(Luma(DayNight.Ambient(s)), Is.GreaterThanOrEqualTo(Luma(DayNight.Ambient(mid)) - 1e-5f), $"ambient at step {i}");
            Assert.That(Vector3.Min(DayNight.Sky(s) - DayNight.Sky(mid), Vector3.Zero), Is.EqualTo(Vector3.Zero), $"sky at step {i}");
            Assert.That(DayNight.MoonFill(s), Is.InRange(0f, DayNight.DefaultNight.Fill));
            if (!s.Moon && s.Day >= 1f) Assert.That(DayNight.MoonFill(s), Is.Zero, "no fill by day");
        }
        Assert.That(DayNight.MoonFill(mid), Is.EqualTo(0f).Within(1e-6f));
        foreach (var t in new[] { 0.78, 0.22 })
        {
            var low = DayNight.At(t);
            Assert.That(DayNight.MoonFill(low), Is.GreaterThan(0.1f), $"{t}");
            Assert.That(Luma(DayNight.Ambient(low)) - Luma(DayNight.Ambient(mid)), Is.GreaterThan(0.03f), $"{t}");
        }
        Assert.That(DayNight.MoonFill(DayNight.At(0.78)), Is.EqualTo(DayNight.MoonFill(DayNight.At(0.22))).Within(1e-4f), "dusk and dawn alike");
    }

    /// <summary>The light on flat open ground: the ambient plus the key times its slope (the sun's by day, the moon's by night).</summary>
    static float Flat(in DayNight.State s, Vector3 sunDir, float night) =>
        Luma(DayNight.Ambient(s, night)) + Luma(DayNight.Sun(s, night)) * MathF.Max(0f, -DayNight.Direction(sunDir, s).Y);

    /// <summary>Once the sun is down the scene never brightens again before midnight (nor after it before sunrise): the total
    /// light on flat ground stays within a tenth over the sunset's, across the brightness, the field's night and a high and a
    /// low field sun. A cap on the dusk ambient alone dropped the swap under midnight and climbed back within the hour.</summary>
    [Test]
    public void NoBrighteningAfterSunset()
    {
        foreach (var dir in new[] { new Vector3(0.501f, -0.839f, 0.214f), Vector3.Normalize(new(0.3f, -0.5f, 0.8f)) })
        foreach (int b in new[] { DayNight.DarkestNight, DayNight.DefaultBrightness, DayNight.BrightestNight })
        foreach (float night in new[] { 1f, 0.8f })
        {
            float dusk = Flat(DayNight.At(0.75, b), dir, night), dawn = Flat(DayNight.At(0.25, b), dir, night);
            for (int i = 0; i <= 200; i++)
            {
                double t = 0.75 + 0.25 * i / 200.0, u = 0.25 - 0.25 * i / 200.0;
                Assert.That(Flat(DayNight.At(t, b), dir, night), Is.LessThanOrEqualTo(dusk * 1.10f), $"after sunset t {t} b {b} night {night}");
                Assert.That(Flat(DayNight.At(u, b), dir, night), Is.LessThanOrEqualTo(dawn * 1.10f), $"before sunrise t {u} b {b} night {night}");
            }
        }
    }

    /// <summary>The hand rows: one per field, each with a reason; the off rows are the misfits; a tuned field's night is its
    /// row's strength and its noon stays the field's own; a field without a row is as the rule makes it.</summary>
    /// <summary>The environment map highlight's tone (glass and painted highlights no light scales): one at noon, dark and
    /// blue at night, warm at dusk, never darker than the night's and never above one.</summary>
    [Test]
    public void EnvHighlightFollowsTheSky()
    {
        Assert.That(DayNight.EnvTone(DayNight.At(0.5)), Is.EqualTo(Vector3.One));
        var night = DayNight.EnvTone(DayNight.At(0));
        Assert.That(night.X + night.Y + night.Z, Is.LessThan(1.5f), "a window's highlight dims at night");
        Assert.That(night.Z, Is.GreaterThan(night.X));
        var dusk = DayNight.EnvTone(DayNight.At(0.74));
        Assert.That(dusk.X, Is.GreaterThan(dusk.Z));
        for (int i = 0; i < DayNight.Steps; i++)
        {
            var t = DayNight.EnvTone(DayNight.At(DayNight.TimeOfStep(i)));
            Assert.That(Vector3.Min(t, night), Is.EqualTo(night), $"step {i} under the night");
            Assert.That(Vector3.Max(t, Vector3.One), Is.EqualTo(Vector3.One), $"step {i} over one");
        }
    }

    [Test]
    public void MoonHangsInFrontOfTheView()
    {
        var fieldDir = Vector3.Normalize(new Vector3(-0.4f, -0.7f, 0.3f));
        float view = 1.1f;   // the camera's default facing, Atan2(z, x)
        for (double t = 0.76; t < 1.24; t += 0.02)
        {
            var s = DayNight.At(t);
            Assert.That(s.Moon, Is.True, $"{t}");
            var to = -DayNight.Direction(fieldDir, s, view);
            float rel = MathF.Atan2(MathF.Sin(MathF.Atan2(to.Z, to.X) - view), MathF.Cos(MathF.Atan2(to.Z, to.X) - view)) * 180f / MathF.PI;
            Assert.That(MathF.Abs(rel), Is.LessThanOrEqualTo(25f + 1e-3f), $"within the swing of the view at {t}");
            Assert.That(to.Y, Is.GreaterThan(0f), $"above the horizon at {t}");
        }
        // midnight: straight ahead at the peak
        var m = -DayNight.Direction(fieldDir, DayNight.At(0), view);
        Assert.That(MathF.Atan2(m.Z, m.X), Is.EqualTo(view).Within(1e-4f));
        Assert.That(MathF.Asin(m.Y) * 180f / MathF.PI, Is.EqualTo(DayNight.MoonHighDeg).Within(1e-3f));
        // the sun's path is the field's own whatever the view
        for (double t = 0.3; t < 0.7; t += 0.05)
            Assert.That((DayNight.Direction(fieldDir, DayNight.At(t), view) - DayNight.Direction(fieldDir, DayNight.At(t))).Length(), Is.LessThan(1e-6f), $"{t}");
    }

    [Test]
    public void MoonDiscOnlyAtNight()
    {
        for (int i = 0; i < 100; i++)
        {
            var s = DayNight.At(i / 100.0);
            float v = DayNight.MoonDisc(s);
            Assert.That(v, Is.InRange(0f, 1f));
            if (!s.Moon || s.Night < 0.3f) Assert.That(v, Is.Zero, $"none by day ({i / 100.0})");
        }
        Assert.That(DayNight.MoonDisc(DayNight.At(0)), Is.EqualTo(1f).Within(1e-5f), "midnight");
        Assert.That(DayNight.MoonDisc(DayNight.At(0.75)), Is.Zero, "the moon has not risen at dusk");
        Assert.That(DayNight.MoonDisc(DayNight.At(0.25)), Is.Zero, "set at dawn");
    }

    [Test]
    public void MoonDiscPlace()
    {
        float low = DayNight.MoonLowDeg * MathF.PI / 180f, high = DayNight.MoonHighDeg * MathF.PI / 180f;
        Assert.That(DayNight.MoonPictureV(low), Is.EqualTo(DayNight.MoonLowV));
        Assert.That(DayNight.MoonPictureV(high), Is.EqualTo(DayNight.MoonHighV).Within(1e-6f));
        Assert.That(DayNight.MoonPictureV((low + high) / 2), Is.LessThan(DayNight.MoonLowV).And.GreaterThan(DayNight.MoonHighV), "higher up the picture as it climbs");
        Assert.That(DayNight.MoonPictureV(0f), Is.EqualTo(DayNight.MoonLowV), "clamped");
        // a camera facing -z (Godot's own), right +x, half field of view 45 degrees across
        var fw = new Vector3(0, -0.6f, -0.8f); var right = Vector3.UnitX;
        Assert.That(DayNight.MoonScreenX(new Vector3(0, 0.7f, -0.7f), right, fw, 1f, out float x), Is.True);
        Assert.That(x, Is.EqualTo(0.5f).Within(1e-6f), "ahead: the middle");
        Assert.That(DayNight.MoonScreenX(Vector3.Normalize(new Vector3(1, 0.5f, -1)), right, fw, 1f, out x), Is.True);
        Assert.That(x, Is.EqualTo(1f).Within(1e-5f), "45 degrees right: the right edge");
        Assert.That(DayNight.MoonScreenX(Vector3.Normalize(new Vector3(-1, 0.5f, -1)), right, fw, 1f, out x), Is.True);
        Assert.That(x, Is.EqualTo(0f).Within(1e-5f), "45 degrees left: the left edge");
        Assert.That(DayNight.MoonScreenX(new Vector3(0, 0.5f, 0.8f), right, fw, 1f, out _), Is.False, "behind");
    }

    [Test]
    public void OwnLightFadesInAtDusk()
    {
        Assert.That(DayNight.OwnLight(DayNight.At(0.5)), Is.Zero, "noon");
        Assert.That(DayNight.OwnLight(DayNight.At(0)), Is.EqualTo(1f).Within(1e-5f), "midnight");
        float last = 0f;
        bool between = false;
        for (int i = 0; i <= 50; i++)
        {
            float v = DayNight.OwnLight(DayNight.At(0.5 + i * 0.01));   // noon to midnight
            Assert.That(v, Is.InRange(0f, 1f));
            Assert.That(v, Is.GreaterThanOrEqualTo(last - 1e-6f), "rises through the evening");
            between |= v > 0.05f && v < 0.95f;
            last = v;
        }
        Assert.That(between, "a fade, not a switch");
        Assert.That(DayNight.OwnLightColour.X, Is.GreaterThanOrEqualTo(DayNight.OwnLightColour.Z), "warm, not blue");
    }

    [Test]
    public void StarsComeOutAfterTheSkyDarkens()
    {
        Assert.That(DayNight.Stars(DayNight.At(0.5)), Is.Zero, "noon");
        Assert.That(DayNight.Stars(DayNight.At(0)), Is.EqualTo(1f).Within(1e-5f), "midnight");
        float last = 0f;
        for (int i = 0; i <= 50; i++)
        {
            var s = DayNight.At(0.5 + i * 0.01);   // noon to midnight
            float v = DayNight.Stars(s);
            Assert.That(v, Is.InRange(0f, 1f));
            Assert.That(v, Is.GreaterThanOrEqualTo(last - 1e-6f), "rises through the evening");
            if (s.Night < 0.5f) Assert.That(v, Is.Zero, "none before the night share is one half");
            last = v;
        }
    }

    [Test]
    public void FieldTable()
    {
        var t = DayNightFields.Table;
        Assert.That(t.Select(r => r.Field), Is.Unique);
        Assert.That(t.All(r => !string.IsNullOrWhiteSpace(r.Reason)), Is.True);
        Assert.That(t.All(r => r.Off || r.Night is > 0f and <= 1.5f), Is.True);
        Assert.That(DayNightFields.Misfits, Is.EquivalentTo(t.Where(r => r.Off).Select(r => r.Field)));
        Assert.That(DayNightFields.Night(2000001), Is.LessThan(1f));               // Tria
        Assert.That(DayNightFields.Night(2000062), Is.LessThan(1f));               // Lith Harbor
        Assert.That(DayNightFields.Night(2010002), Is.LessThan(1f));               // Ludari
        Assert.That(DayNightFields.Night(2000100), Is.LessThan(1f));               // Kerning City
        Assert.That(DayNightFields.Night(2000023), Is.EqualTo(1f));                // Ellinia: no row
        Assert.That(DayNightFields.Night(2000203), Is.EqualTo(1f));                // off rows never run, the strength is moot

        float m = DayNightFields.Night(2000001);
        var noon = DayNight.State.Noon;
        Assert.That(DayNight.Ambient(noon, m), Is.EqualTo(Vector3.One));
        Assert.That(DayNight.Sun(noon, m), Is.EqualTo(Vector3.One));
        var night = DayNight.At(0);
        Assert.That((DayNight.Ambient(night, m) - DayNight.Ambient(night) * m).Length(), Is.LessThan(1e-6f));
        Assert.That((DayNight.Sun(night, m) - DayNight.Sun(night) * m).Length(), Is.LessThan(1e-6f));
        var dusk = DayNight.At(0.7);
        Assert.That(DayNight.Sun(dusk, m), Is.EqualTo(DayNight.Sun(dusk)), "the sun side is the field's own");
    }

    [Test]
    public void NightBrightnessMapsDarkDefaultBright()
    {
        // 0 uses the night colours from before the option, the default is the plain cycle, and only the night moves
        var dark = DayNight.Look(0);
        Assert.That(dark.Ambient, Is.EqualTo(new Vector3(0.44f, 0.50f, 0.76f)));
        Assert.That(dark.Sky, Is.EqualTo(new Vector3(0.10f, 0.13f, 0.28f)));
        Assert.That(dark.MoonStrength, Is.EqualTo(0.30f));
        Assert.That(DayNight.Look(DayNight.DefaultBrightness), Is.EqualTo(DayNight.DefaultNight));
        Assert.That(DayNight.Look(100), Is.EqualTo(DayNight.BrightNight));
        Assert.That(DayNight.Look(-20), Is.EqualTo(DayNight.Look(0)), "clamped");
        Assert.That(DayNight.Look(250), Is.EqualTo(DayNight.Look(100)), "clamped");
        for (int i = 0; i < DayNight.Steps; i += 37)
        {
            double t = DayNight.TimeOfStep(i);
            Assert.That(DayNight.Ambient(DayNight.At(t, DayNight.DefaultBrightness)), Is.EqualTo(DayNight.Ambient(DayNight.At(t))));
            Assert.That(DayNight.EnvTone(DayNight.At(t, DayNight.DefaultBrightness)), Is.EqualTo(DayNight.EnvTone(DayNight.At(t))));
        }
        float last = -1f, lastSky = -1f, lastMoon = -1f;
        for (int b = 0; b <= 100; b += 5)
        {
            var noon = DayNight.At(0.5, b);
            Assert.That(DayNight.Ambient(noon), Is.EqualTo(Vector3.One), $"noon at {b}");
            Assert.That(DayNight.Sun(noon), Is.EqualTo(Vector3.One), $"noon at {b}");
            Assert.That(DayNight.EnvTone(noon), Is.EqualTo(Vector3.One), $"noon at {b}");
            var mid = DayNight.At(0, b);
            float a = Luma(DayNight.Ambient(mid)), sky = Luma(DayNight.EnvTone(mid)), moon = Luma(DayNight.Sun(mid));
            Assert.That(a, Is.GreaterThan(last), $"midnight ambient rises with the brightness at {b}");
            Assert.That(sky, Is.GreaterThan(lastSky), $"midnight sky rises at {b}");
            Assert.That(moon, Is.GreaterThan(lastMoon), $"moonlight rises at {b}");
            Assert.That(a, Is.LessThan(1f), $"still night at {b}");
            Assert.That(DayNight.Ambient(mid).Z / DayNight.Ambient(mid).X, Is.GreaterThan(1.5f), $"still blue at {b}");
            Assert.That(sky, Is.LessThan(0.7f), $"the sky still dark at {b}");
            Assert.That(DayNight.Stars(mid), Is.EqualTo(1f).Within(1e-5f), $"stars at {b}");
            Assert.That(DayNight.MoonDisc(mid), Is.EqualTo(1f).Within(1e-5f), $"the moon disc at {b}");
            last = a; lastSky = sky; lastMoon = moon;
        }
    }

    [Test]
    public void NightBrightnessCycleStaysSmooth()
    {
        // every brightness keeps the cycle's continuity and dusk never darker than its own midnight
        foreach (int b in new[] { 0, 25, 75, 100 })
        {
            var prev = DayNight.At(0, b);
            float mid = Luma(DayNight.Ambient(prev));
            for (int i = 1; i <= DayNight.Steps; i++)
            {
                var s = DayNight.At(DayNight.TimeOfStep(i % DayNight.Steps), b);
                Assert.That((DayNight.Ambient(s) - DayNight.Ambient(prev)).Length(), Is.LessThan(0.02f), $"ambient at {b}, step {i}");
                Assert.That((DayNight.EnvTone(s) - DayNight.EnvTone(prev)).Length(), Is.LessThan(0.02f), $"sky at {b}, step {i}");
                Assert.That(Luma(DayNight.Ambient(s)), Is.GreaterThanOrEqualTo(mid - 1e-5f), $"darker than midnight at {b}, step {i}");
                prev = s;
            }
        }
    }

    [TestCase("50", 50)]
    [TestCase(" 30 ", 30)]
    [TestCase("0", 0)]
    [TestCase("100", 100)]
    [TestCase("140", 100)]
    [TestCase("-5", 0)]
    [TestCase("62.5", 63)]
    [TestCase("", DayNight.DefaultBrightness)]
    [TestCase(null, DayNight.DefaultBrightness)]
    [TestCase("bright", DayNight.DefaultBrightness)]
    [TestCase("NaN", DayNight.DefaultBrightness)]
    public void NightBrightnessParses(string text, int want) => Assert.That(DayNight.ParseBrightness(text), Is.EqualTo(want));

    [Test]
    public void NightBrightnessRoundTrips()
    {
        for (int b = 0; b <= 100; b++)
            Assert.That(DayNight.ParseBrightness(DayNight.FormatBrightness(b)), Is.EqualTo(b));
        Assert.That(DayNight.FormatBrightness(130), Is.EqualTo("100"));
    }

    static float Luma(Vector3 c) => DayNight.Luma(c);
}
