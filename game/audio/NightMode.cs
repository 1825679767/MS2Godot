using Godot;
using Ms2.Formats.Options;

namespace Ms2Godot;

/// <summary>
/// Port extension, the Sound tab's night mode (<see cref="NightModeOptions"/>): an AudioEffectCompressor first on the
/// Master bus while <see cref="Settings.NightMode"/> is on, none while off (the sound before the option). Our effect is
/// found by reference, so other Master effects keep their places. A toggle never clicks: the compressor goes on at
/// Mix 0 (its output is then exactly its input) and fades in over <see cref="NightModeOptions.RampSeconds"/>; turning off
/// fades it out and takes it off the bus at Mix 0. The fade steps once per frame with the frame's real time clamped to
/// <see cref="NightModeOptions.MaxRampStepSeconds"/> (<see cref="NightModeOptions.RampStep"/>), so the long frame of the
/// options dialog's OK cannot take it in one jump. The threshold follows the main volume
/// (<see cref="NightModeOptions.ThresholdFor"/>), which the category buses carry before Master. Set when the option or the
/// volumes change and per frame during a fade only; the compressor runs on the audio thread only.
/// </summary>
public static class NightMode
{
    static AudioEffectCompressor compressor;
    static float appliedThreshold = float.NaN;
    static float rampTarget;
    static SceneTree stepping;
    static ulong lastStepUsec;

    /// <summary>Starts the compressor's fade in or out for <see cref="Settings.NightMode"/>; a toggle during a fade turns
    /// it around from where it is. Main thread only.</summary>
    public static void Apply()
    {
        bool on = Settings.NightMode;
        if (Index() < 0)
        {
            if (!on) { StopStepping(); return; }
            compressor ??= new AudioEffectCompressor
            {
                Ratio = NightModeOptions.Ratio,
                Gain = NightModeOptions.MakeupDb,
                AttackUs = NightModeOptions.AttackUs,
                ReleaseMs = NightModeOptions.ReleaseMs,
            };
            StopStepping();
            compressor.Mix = 0f;
            appliedThreshold = float.NaN;
            SyncThreshold();
            AudioServer.AddBusEffect(0, compressor, 0);
        }
        rampTarget = on ? 1f : 0f;
        if (compressor.Mix == rampTarget) { StopStepping(); if (!on) Remove(); return; }
        if (stepping != null) return;
        if (Engine.GetMainLoop() is not SceneTree tree)
        {
            compressor.Mix = rampTarget;
            if (!on) Remove();
            return;
        }
        stepping = tree;
        lastStepUsec = Time.GetTicksUsec();
        tree.ProcessFrame += Step;
    }

    /// <summary>One fade step per frame, hooked to the tree's process frame only while a fade runs.</summary>
    static void Step()
    {
        ulong now = Time.GetTicksUsec();
        double delta = (now - lastStepUsec) / 1e6;
        lastStepUsec = now;
        if (compressor == null) { StopStepping(); return; }
        compressor.Mix = NightModeOptions.RampStep(compressor.Mix, rampTarget, delta);
        if (compressor.Mix != rampTarget) return;
        StopStepping();
        if (rampTarget == 0f) Remove();
    }

    static void StopStepping()
    {
        if (stepping == null) return;
        if (GodotObject.IsInstanceValid(stepping)) stepping.ProcessFrame -= Step;
        stepping = null;
    }

    static void Remove()
    {
        int at = Index();
        if (at >= 0) AudioServer.RemoveBusEffect(0, at);
    }

    /// <summary>Puts the threshold for the main volume of <see cref="SoundMix.Shared"/> on the compressor when it changed
    /// (<see cref="SoundBuses.Sync"/> calls this after a volume change). The engine reads it every mix block, so nothing is
    /// rebuilt.</summary>
    public static void SyncThreshold()
    {
        if (compressor == null) return;
        float t = NightModeOptions.ThresholdFor(SoundMix.Shared.MainVolume);
        if (t == appliedThreshold) return;
        compressor.Threshold = t;
        appliedThreshold = t;
    }

    /// <summary>True while the compressor is on the Master bus (also during a fade out, until it is removed).</summary>
    public static bool On => Index() >= 0;

    /// <summary>True while a fade in or out runs.</summary>
    public static bool Ramping => stepping != null;

    /// <summary>The compressor's Mix now (0 when there is none).</summary>
    public static float Mix => compressor?.Mix ?? 0f;

    /// <summary>The compressor's threshold now (NaN when there is none).</summary>
    public static float Threshold => compressor?.Threshold ?? float.NaN;

    /// <summary>The compressor's place on the Master bus, -1 when absent.</summary>
    public static int Index()
    {
        if (compressor == null) return -1;
        int n = AudioServer.GetBusEffectCount(0);
        for (int i = 0; i < n; i++)
            if (AudioServer.GetBusEffect(0, i) == compressor) return i;
        return -1;
    }
}
