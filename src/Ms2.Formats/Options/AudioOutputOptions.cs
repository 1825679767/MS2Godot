using System;
using System.Collections.Generic;

namespace Ms2.Formats.Options;

/// <summary>
/// Port extension: the sound output device and mono downmix (Sound tab, Output). The device list is the engine's output
/// devices with the system's default first, shown as "System default"; a saved device that is no longer there plays on the
/// system default (and stays saved, so it is used again once it is back). The defaults are the sound before the options: the
/// system default device and stereo.
/// </summary>
public static class AudioOutputOptions
{
    /// <summary>The engine's name for the system default device (AudioServer.get_output_device_list's first entry).</summary>
    public const string DefaultDevice = "Default";
    public const string DefaultLabel = "System default";

    /// <summary>The device rows (value, label): the system default first, then every other device once, in the engine's order.</summary>
    public static (string Value, string Label)[] Choices(IReadOnlyList<string> devices)
    {
        var rows = new List<(string, string)> { (DefaultDevice, DefaultLabel) };
        if (devices != null)
            foreach (var d in devices)
            {
                if (string.IsNullOrEmpty(d) || IsDefault(d)) continue;
                bool seen = false;
                foreach (var (v, _) in rows) if (v == d) { seen = true; break; }
                if (!seen) rows.Add((d, d));
            }
        return rows.ToArray();
    }

    public static bool IsDefault(string device) =>
        string.IsNullOrWhiteSpace(device) || string.Equals(device.Trim(), DefaultDevice, StringComparison.OrdinalIgnoreCase);

    /// <summary>The device to play on for the saved <paramref name="saved"/>: it when the engine lists it, else the system
    /// default, with <paramref name="gone"/> true when a saved device is missing.</summary>
    public static string Resolve(string saved, IReadOnlyList<string> devices, out bool gone)
    {
        gone = false;
        if (IsDefault(saved)) return DefaultDevice;
        if (devices != null)
            foreach (var d in devices)
                if (d == saved) return saved;
        gone = true;
        return DefaultDevice;
    }
}
