using System;
using Godot;
using Ms2.Formats.Options;

namespace Ms2Godot.Tests;

/// <summary>
/// Check of the Sound tab's Output rows (res://tests/audio_output.tscn; run with --audio-driver Dummy, which still mixes).
/// A tone on the left channel only goes through Master into a capture: with mono off (the default) Master has no added effect
/// and the right channel stays silent; with mono on both channels carry the same signal at half the left level; mono off
/// again takes the effect away and the tone is left-only again. The device rows start with the system default, and a saved
/// device that is not in the engine's list plays on the system default, stays in the rows as "not connected" and is looked
/// at again on window focus. Quits with 0 when every step holds, else 1.
/// </summary>
public partial class AudioOutputCheck : Node
{
    const float Rate = 44100f, Hz = 440f, Amp = 0.5f;
    AudioStreamPlayer player;
    AudioStreamGeneratorPlayback gen;
    AudioEffectCapture capture;
    double phase;
    int step, failures, frames;
    double sumL, sumR, sumDiff;
    ulong stepAt;

    void Fail(string why) { failures++; GD.PrintErr($"audio output: FAIL {why}"); }

    public override void _Ready()
    {
        Settings.AudioMono = false;
        Settings.AudioDevice = AudioOutputOptions.DefaultDevice;
        AudioOutput.Apply();
        if (AudioServer.GetBusEffectCount(0) != 0) Fail($"mono off: Master has {AudioServer.GetBusEffectCount(0)} effects, want none");

        var choices = AudioOutput.Choices();
        if (choices.Length == 0 || choices[0] != (AudioOutputOptions.DefaultDevice, AudioOutputOptions.DefaultLabel))
            Fail($"the device rows do not start with the system default: {string.Join(", ", choices)}");
        Settings.AudioDevice = "No such device";
        AudioOutput.ApplyDevice();
        if (AudioOutput.Device != AudioOutputOptions.DefaultDevice) Fail($"a gone device plays on '{AudioOutput.Device}'");
        var missing = AudioOutput.Choices();
        if (missing.Length == 0 || missing[^1] != ("No such device", "No such device" + AudioOutputOptions.NotConnectedSuffix))
            Fail($"a saved device that is gone is not the last row as not connected: {string.Join(", ", missing)}");
        AudioOutput.OnWindowFocus();   // focus with the device still missing: the system default stays
        if (AudioOutput.Device != AudioOutputOptions.DefaultDevice) Fail($"focus with the device missing plays on '{AudioOutput.Device}'");
        Settings.AudioDevice = AudioOutputOptions.DefaultDevice;
        AudioOutput.ApplyDevice();
        AudioOutput.OnWindowFocus();
        if (AudioOutput.Choices().Length != choices.Length) Fail("the not connected row stays after the system default is picked");

        player = new AudioStreamPlayer { Stream = new AudioStreamGenerator { MixRate = Rate, BufferLength = 0.25f }, Bus = "Master" };
        AddChild(player);
        player.Play();
        gen = (AudioStreamGeneratorPlayback)player.GetStreamPlayback();
        Begin(false);
    }

    /// <summary>Mono set, then a fresh capture last on Master (after the downmix when it is on).</summary>
    void Begin(bool mono)
    {
        Settings.AudioMono = mono;
        AudioOutput.ApplyMono();
        if (AudioOutput.MonoOn != mono) Fail($"mono {mono}: the downmix on Master is {AudioOutput.MonoOn}");
        if (!mono && AudioServer.GetBusEffectCount(0) != 0 && capture == null) Fail("mono off: Master is not bare");
        if (capture != null)
            for (int i = AudioServer.GetBusEffectCount(0) - 1; i >= 0; i--)
                if (AudioServer.GetBusEffect(0, i) == capture) AudioServer.RemoveBusEffect(0, i);
        if (!mono && AudioServer.GetBusEffectCount(0) != 0) Fail($"mono off: Master keeps {AudioServer.GetBusEffectCount(0)} effects");
        capture = new AudioEffectCapture { BufferLength = 1f };
        AudioServer.AddBusEffect(0, capture);
        frames = 0; sumL = sumR = sumDiff = 0;
        stepAt = Time.GetTicksMsec();
    }

    public override void _Process(double delta)
    {
        for (int n = gen.GetFramesAvailable(); n > 0; n--)
        {
            gen.PushFrame(new Vector2((float)(Amp * Math.Sin(phase)), 0f));
            phase += 2 * Math.PI * Hz / Rate;
        }
        int got = capture.GetFramesAvailable();
        if (got > 0 && Time.GetTicksMsec() - stepAt > 150)   // skip what was mixed before the effect change
            foreach (var f in capture.GetBuffer(got))
            {
                sumL += Math.Abs(f.X); sumR += Math.Abs(f.Y); sumDiff += Math.Abs(f.X - f.Y); frames++;
            }
        else if (got > 0) capture.GetBuffer(got);
        if (frames < 8000)
        {
            if (Time.GetTicksMsec() - stepAt > 5000) { Fail($"step {step}: only {frames} frames captured (does the audio driver mix?)"); Finish(); }
            return;
        }
        double l = sumL / frames, r = sumR / frames, d = sumDiff / frames;
        GD.Print($"audio output: step {step} mono {step == 1}: mean |L| {l:F4} |R| {r:F4} |L-R| {d:F4} over {frames} frames");
        if (l < 0.1) Fail($"step {step}: the left channel is near silent ({l:F4})");
        else if (step == 1)
        {
            if (d > l * 0.01) Fail($"mono on: L and R differ ({d:F4} against {l:F4})");
            double half = Amp * 2 / Math.PI / 2;   // mean |sin| of the left tone, halved
            if (Math.Abs(l - half) > half * 0.1) Fail($"mono on: level {l:F4}, want about {half:F4} ((L + R) / 2)");
        }
        else if (r > l * 0.01) Fail($"mono off: the right channel carries {r:F4} of a left-only tone");
        step++;
        if (step == 3) { Finish(); return; }
        Begin(step == 1);
    }

    void Finish()
    {
        SetProcess(false);
        Settings.AudioMono = false;
        AudioOutput.ApplyMono();
        GD.Print($"audio output: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }
}
