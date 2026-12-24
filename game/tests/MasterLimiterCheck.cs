using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Options;

namespace Ms2Godot.Tests;

/// <summary>
/// Check of the loud sound limiter (res://tests/master_limiter.tscn; run with --audio-driver Dummy, which still mixes).
/// One rendered mix goes through Master with a capture before the limiter and one after it: a marker click, 0.5 s of noise
/// at -6 dBFS (under the ceiling) and a burst of eight tones that add up to about +6 dBFS.
/// - The limiter is the last effect on Master while the row is on, the night mode compressor and the mono downmix stay before
///   it, and it is gone when the row is off (and back when it is on again).
/// - Under the ceiling the sound is the same: the noise after the limiter is sample for sample the noise before it, shifted
///   by the limiter's look-ahead delay (the largest sample difference and the level change are printed).
/// - The burst over full scale comes out under the ceiling (no clipping); the check prints both peaks.
/// Quits with 0 when every step holds, else 1.
/// </summary>
public partial class MasterLimiterCheck : Node
{
    const int LeadFrames = 4410, GapFrames = 1000, NoiseFrames = 22050, TailFrames = 4410, BurstFrames = 8820;
    float[] signal;
    int rate, pushed;
    AudioStreamPlayer player;
    AudioStreamGeneratorPlayback gen;
    AudioEffectCapture pre, post;
    readonly List<float> preFrames = new(), postFrames = new();
    int failures;
    ulong startedAt;

    void Fail(string why) { failures++; GD.PrintErr($"master limiter: FAIL {why}"); }

    public override void _Ready()
    {
        rate = (int)AudioServer.GetMixRate();

        // the row's switch puts the effect on Master and takes it off
        Settings.MasterLimiter = true;
        Settings.NightMode = true;
        NightMode.Apply();
        Settings.AudioMono = true;
        AudioOutput.ApplyMono();
        MasterLimiter.Apply();
        Settings.AudioMono = false;
        int n = AudioServer.GetBusEffectCount(0);
        if (!MasterLimiter.On) Fail("the limiter is not on Master with the row on");
        else if (MasterLimiter.Index() != n - 1) Fail($"the limiter is effect {MasterLimiter.Index()} of {n}, want the last");
        else if (n != 3) Fail($"Master has {n} effects with night mode, mono and the limiter, want 3");
        AudioOutput.ApplyMono();   // the downmix goes off again while the limiter stays last
        if (MasterLimiter.On && MasterLimiter.Index() != AudioServer.GetBusEffectCount(0) - 1) Fail("the limiter is not last after the mono downmix went away");
        Settings.NightMode = false;
        NightMode.Apply();
        Settings.MasterLimiter = false;
        MasterLimiter.Apply();
        if (MasterLimiter.On || AudioServer.GetBusEffectCount(0) > 1) Fail($"the limiter row off leaves {AudioServer.GetBusEffectCount(0)} effects on Master (night mode may still be fading out)");
        Settings.MasterLimiter = true;
        MasterLimiter.Apply();
        if (!MasterLimiter.On) Fail("the limiter is not back with the row on again");
        RemoveNightMode();

        BuildSignal();
        pre = new AudioEffectCapture { BufferLength = 2f };
        post = new AudioEffectCapture { BufferLength = 2f };
        AudioServer.AddBusEffect(0, pre, MasterLimiter.Index());   // before the limiter
        AudioServer.AddBusEffect(0, post);                         // after it
        player = new AudioStreamPlayer { Stream = new AudioStreamGenerator { MixRate = rate, BufferLength = 0.5f }, Bus = "Master" };
        AddChild(player);
        player.Play();
        gen = (AudioStreamGeneratorPlayback)player.GetStreamPlayback();
        startedAt = Time.GetTicksMsec();
    }

    static void RemoveNightMode()
    {
        // the night mode compressor was only there for the order check; its fade out may still be running
        Settings.NightMode = false;
        NightMode.Apply();
    }

    void BuildSignal()
    {
        int total = LeadFrames + 1 + GapFrames + NoiseFrames + TailFrames + BurstFrames + TailFrames;
        signal = new float[total];
        int at = LeadFrames;
        signal[at++] = 0.5f;                       // the marker click
        at += GapFrames;
        uint x = 12345;
        for (int i = 0; i < NoiseFrames; i++)      // noise, peak 0.5 (-6 dBFS)
        {
            x = x * 1664525u + 1013904223u;
            signal[at++] = ((int)((x >> 8) & 0xFFFF) - 32768) / 32768f * 0.5f;
        }
        at += TailFrames;
        double[] hz = { 220, 330, 440, 550, 660, 770, 880, 990 };
        for (int i = 0; i < BurstFrames; i++)      // eight tones of 0.25: the sum peaks over 1.0 (about +6 dBFS)
        {
            double v = 0;
            foreach (double f in hz) v += 0.25 * Math.Sin(2 * Math.PI * f * i / rate);
            signal[at++] = (float)v;
        }
    }

    public override void _Process(double delta)
    {
        if (signal == null) return;
        int room = gen.GetFramesAvailable();
        while (room-- > 0 && pushed < signal.Length) { float s = signal[pushed++]; gen.PushFrame(new Vector2(s, s)); }
        int a = pre.GetFramesAvailable(), b = post.GetFramesAvailable();
        if (a > 0) foreach (var f in pre.GetBuffer(a)) preFrames.Add(f.X);
        if (b > 0) foreach (var f in post.GetBuffer(b)) postFrames.Add(f.X);
        bool done = pushed >= signal.Length && preFrames.Count >= signal.Length + 3000 && postFrames.Count >= signal.Length + 3000;
        if (!done)
        {
            if (Time.GetTicksMsec() - startedAt > 20000) { Fail($"only {preFrames.Count} / {postFrames.Count} frames captured of {signal.Length} (does the audio driver mix?)"); Finish(); }
            return;
        }
        Analyse();
        Finish();
    }

    static int Marker(List<float> x)
    {
        for (int i = 0; i < x.Count; i++) if (Math.Abs(x[i]) > 0.2f) return i;
        return -1;
    }

    void Analyse()
    {
        int mPre = Marker(preFrames), mPost = Marker(postFrames);
        if (mPre < 0 || mPost < 0) { Fail($"no marker click found (before {mPre}, after {mPost})"); return; }
        int delay = mPost - mPre;
        double delayMs = delay * 1000.0 / rate;
        int noise = 1 + GapFrames;
        double maxDiff = 0, sumPre = 0, sumPost = 0;
        for (int i = 0; i < NoiseFrames; i++)
        {
            float p = preFrames[mPre + noise + i], q = postFrames[mPost + noise + i];
            maxDiff = Math.Max(maxDiff, Math.Abs(p - q));
            sumPre += p * p; sumPost += q * q;
        }
        double changeDb = 10 * Math.Log10(sumPost / Math.Max(sumPre, 1e-12));
        int burst = noise + NoiseFrames + TailFrames;
        float peakPre = 0, peakPost = 0;
        for (int i = 0; i < BurstFrames; i++)
        {
            peakPre = Math.Max(peakPre, Math.Abs(preFrames[mPre + burst + i]));
            peakPost = Math.Max(peakPost, Math.Abs(postFrames[mPost + burst + i]));
        }
        float ceiling = MathF.Pow(10f, MasterLimiterOptions.CeilingDb / 20f);
        GD.Print($"master limiter: delay {delay} frames = {delayMs:F2} ms (mix rate {rate}); noise under the ceiling: largest sample difference {maxDiff:E2}, level change {changeDb:F4} dB; " +
                 $"burst peak before {peakPre:F3} ({20 * Math.Log10(peakPre):F1} dBFS), after {peakPost:F3} ({20 * Math.Log10(Math.Max(peakPost, 1e-6f)):F1} dBFS), ceiling {ceiling:F3}");
        if (delay < 0 || delay > rate / 50) Fail($"the look-ahead delay is {delayMs:F2} ms, want 0 to 20 ms");
        if (maxDiff > 1e-3) Fail($"under the ceiling the sound changed: largest sample difference {maxDiff:E2}");
        if (Math.Abs(changeDb) > 0.01) Fail($"under the ceiling the level changed by {changeDb:F4} dB");
        if (peakPre < 1.5f) Fail($"the burst did not go over full scale before the limiter ({peakPre:F3}), the check proves nothing");
        if (peakPost > ceiling + 0.002f) Fail($"the burst still reaches {peakPost:F3} after the limiter, ceiling {ceiling:F3}");
    }

    void Finish()
    {
        SetProcess(false);
        GD.Print($"master limiter: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }
}
