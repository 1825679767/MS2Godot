using System.Text.RegularExpressions;
using Ms2Godot;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// <see cref="SceneClock.Advance"/>, the scene time the field and character shaders run their controllers on (ms2_scene_time):
/// the client's GameTimeClock (GameTimeClock::Update, GameTimeClock.cpp:83-128), which MS2SceneGraphService::
/// UpdateDynamicEntities (@0x1414f12f0, ms2scenegraphservice.cpp:299) reads as a float every tick. It never wraps, a tick
/// moves it by at most m_maxDelta (0.25 s), and it never moves back. Before, the time wrapped at 3600 s: every looping
/// controller whose span does not divide the hour jumped back at the wrap.
/// </summary>
public class SceneClockTests
{
    // field_uv.gdshaderinc loop_time in the shader's float math: start + mod(freq * t + phase - start, span), GLSL mod
    static float LoopTime(float start, float stop, float freq, float phase, float t)
    {
        float span = stop - start, x = freq * t + phase - start;
        return start + (x - span * MathF.Floor(x / span));
    }

    [Test]
    public void ALoopingControllerStepsEvenlyAcrossTheHour()
    {
        // a 7 s loop (3600 is no multiple of 7) and a 0.4 s one at freq 1.3, stepped at 60 fps from 3599.5 s to 3601 s
        (float Start, float Stop, float Freq, float Phase)[] loops = [(0f, 7f, 1f, 0f), (0.1f, 0.5f, 1.3f, 0.05f)];
        const double Step = 1.0 / 60.0;
        double t = 3599.5;
        int steps = 0;
        while (t < 3601.0)
        {
            double next = SceneClock.Advance(t, Step);
            Assert.That(next, Is.GreaterThan(t), $"the time moved back at {t:F4}");
            foreach (var (start, stop, freq, phase) in loops)
            {
                float span = stop - start;
                float d = LoopTime(start, stop, freq, phase, (float)next) - LoopTime(start, stop, freq, phase, (float)t);
                if (d < 0f) d += span;   // the loop's own wrap
                Assert.That(d, Is.EqualTo((float)(freq * Step)).Within(2e-3f), $"loop {start}..{stop} x{freq} stepped {d} at {t:F4} -> {next:F4}");
            }
            t = next;
            steps++;
        }
        Assert.That(steps, Is.EqualTo(90));
    }

    [Test]
    public void TenHoursInTheLoopPhaseKeepsToTheFloatSpacing()
    {
        // after 10 hours the shader's float time steps by 2^-8 s (3.9 ms): each 60 fps step of a loop is off by at most a few
        // of those, and a second of steps adds up to the loop's second within them (no drift from the float read)
        const double Step = 1.0 / 60.0;
        const float Spacing = 1f / 256f;
        (float Start, float Stop, float Freq, float Phase)[] loops = [(0f, 7f, 1f, 0f), (0.1f, 0.5f, 1.3f, 0.05f)];
        foreach (var (start, stop, freq, phase) in loops)
        {
            float span = stop - start;
            double t = 36000.0;
            float sum = 0f;
            for (int i = 0; i < 60; i++)
            {
                double next = SceneClock.Advance(t, Step);
                float d = LoopTime(start, stop, freq, phase, (float)next) - LoopTime(start, stop, freq, phase, (float)t);
                if (d < -span / 2) d += span;
                Assert.That(d, Is.EqualTo((float)(freq * Step)).Within(3 * Spacing), $"loop {start}..{stop} x{freq} stepped {d} at {t:F4}");
                sum += d;
                t = next;
            }
            Assert.That(sum, Is.EqualTo(freq).Within(3 * Spacing), $"loop {start}..{stop} x{freq}: a second at 10 h moved its phase {sum}");
        }
    }

    [Test]
    public void TheShadersReadTheSceneClock()
    {
        // FrameRateClock moves ShaderTime by SceneClock (the cap, no wrap), and nothing under game/ wraps it again
        string game = GameDir();
        string clock = File.ReadAllText(Path.Combine(game, "scripts", "FrameRateClock.cs"));
        Assert.That(clock, Does.Contain("SceneClock.Advance("), "FrameRateClock does not move the shader time by SceneClock");
        var wrap = new Regex(@"(%|fmod|Mathf\.PosMod|Math\.IEEERemainder)\s*\(?[^;\n]*3600|ShaderTime[^;\n]*%");
        var hits = new List<string>();
        foreach (var f in Directory.EnumerateFiles(game, "*.*", SearchOption.AllDirectories))
        {
            if (f.Contains($"{Path.DirectorySeparatorChar}.godot{Path.DirectorySeparatorChar}")) continue;
            string ext = Path.GetExtension(f);
            if (ext != ".cs" && ext != ".gdshader" && ext != ".gdshaderinc") continue;
            string text = File.ReadAllText(f);
            if (ext == ".cs" && !text.Contains("ShaderTime")) continue;
            if (ext != ".cs" && !text.Contains("ms2_scene_time")) continue;
            foreach (Match m in wrap.Matches(text)) hits.Add($"{Path.GetRelativePath(game, f)}: {m.Value}");
            if (ext != ".cs" && Regex.IsMatch(text, @"mod\s*\([^;\n]*ms2_scene_time[^;\n]*3600")) hits.Add($"{Path.GetRelativePath(game, f)}: an hourly mod");
        }
        Assert.That(hits, Is.Empty, "the shader time is wrapped again: " + string.Join("; ", hits));
    }

    static string GameDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Formats")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return Path.Combine(d.FullName, "game");
        Assert.Fail("source tree not found");
        return null!;
    }

    [Test]
    public void ATickMovesTheTimeAtMostAQuarterSecond()
    {
        Assert.That(SceneClock.Advance(100.0, 2.0), Is.EqualTo(100.25));   // a stall: m_maxDelta caps it
        Assert.That(SceneClock.Advance(100.0, 0.25), Is.EqualTo(100.25));
        Assert.That(SceneClock.Advance(100.0, 0.1), Is.EqualTo(100.1).Within(1e-12));
    }

    [Test]
    public void TheTimeNeverMovesBack()
    {
        Assert.That(SceneClock.Advance(100.0, 0.0), Is.EqualTo(100.0));
        Assert.That(SceneClock.Advance(100.0, -0.5), Is.EqualTo(100.0));
    }
}
