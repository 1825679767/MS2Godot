using Godot;
using Ms2.Formats.Options;

namespace Ms2Godot;

/// <summary>
/// Port extension, the Sound tab's Output rows (<see cref="AudioOutputOptions"/>): the output device the engine plays on and a
/// mono downmix on the Master bus. Off and the system default leave the engine as it was: no effect on Master, the device
/// untouched. The downmix is an AudioEffectStereoEnhance with no pan pull-out, time pull-out or surround, which sends
/// (L + R) / 2 to both sides.
/// </summary>
public static class AudioOutput
{
    static AudioEffectStereoEnhance mono;

    /// <summary>Both options as saved; at startup (<see cref="SoundBuses.ApplyAtStartup"/>) and after a settings reload.</summary>
    public static void Apply()
    {
        ApplyDevice();
        ApplyMono();
    }

    /// <summary>The device rows for the option: the system default first.</summary>
    public static (string Value, string Label)[] Choices() => AudioOutputOptions.Choices(AudioServer.GetOutputDeviceList());

    /// <summary>The device in force now (the engine's name).</summary>
    public static string Device => AudioServer.OutputDevice;

    /// <summary>Plays on the saved device, or on the system default when it is gone.</summary>
    public static void ApplyDevice()
    {
        string saved = Settings.AudioDevice;
        string device = AudioOutputOptions.Resolve(saved, AudioServer.GetOutputDeviceList(), out bool gone);
        if (gone) GD.PushWarning($"audio: output device '{saved}' not found, playing on the system default");
        if (AudioServer.OutputDevice != device) AudioServer.OutputDevice = device;
    }

    /// <summary>The downmix on Master while the option is on, and gone from it when off.</summary>
    public static void ApplyMono()
    {
        int at = MonoIndex();
        if (Settings.AudioMono)
        {
            if (at >= 0) return;
            mono ??= new AudioEffectStereoEnhance { PanPullout = 0f, TimePulloutMs = 0f, Surround = 0f };
            AudioServer.AddBusEffect(0, mono);
        }
        else if (at >= 0) AudioServer.RemoveBusEffect(0, at);
    }

    /// <summary>Whether the downmix is on the Master bus now (for checks).</summary>
    public static bool MonoOn => MonoIndex() >= 0;

    static int MonoIndex()
    {
        if (mono == null) return -1;
        for (int i = 0; i < AudioServer.GetBusEffectCount(0); i++)
            if (AudioServer.GetBusEffect(0, i) == mono) return i;
        return -1;
    }
}
