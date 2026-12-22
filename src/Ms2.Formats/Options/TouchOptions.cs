using System;
using System.Globalization;

namespace Ms2.Formats.Options;

/// <summary>The values of the touch controls' options ([touch] in the settings file). Not in the client, which has no touch input.</summary>
public static class TouchOptions
{
    /// <summary>Auto: on for a touch device; On: also at a desktop, where the mouse is one finger; Off: never.</summary>
    public enum Mode { Auto, On, Off }

    public const int SizeMin = 90, SizeMax = 150, SizeDefault = 100, SizeStep = 10;
    public const int OpacityMin = 30, OpacityMax = 100, OpacityDefault = 80, OpacityStep = 10;
    /// <summary>The quick slots a small button or the chain button can hold.</summary>
    public const int Slots = 22;
    /// <summary>The large button and the seven round it.</summary>
    public const int Places = 8;
    public const int ChainSteps = 4;
    /// <summary>A small button's slot: none, the next quick slot with an item, or a quick slot from 1.</summary>
    public const int ItemOff = -1, ItemAuto = 0;

    public static Mode ParseMode(string v) => (v ?? "").Trim().ToLowerInvariant() switch
    {
        "on" => Mode.On,
        "off" => Mode.Off,
        _ => Mode.Auto,
    };

    public static string ModeValue(Mode m) => m switch { Mode.On => "on", Mode.Off => "off", _ => "auto" };

    /// <summary>The number in <paramref name="v"/> within the limits, <paramref name="otherwise"/> when it is none.</summary>
    public static int ParseNumber(string v, int otherwise, int min, int max) =>
        int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? Math.Clamp(n, min, max) : otherwise;

    /// <summary>A size or opacity on its step.</summary>
    public static int Snap(int value, int min, int max, int step) => Math.Clamp((value + step / 2) / step * step, min, max);

    /// <summary>Whether the controls may show: the mode, and for Auto a touch device.</summary>
    public static bool Wanted(Mode m, bool touchDevice) => m == Mode.On || (m == Mode.Auto && touchDevice);
}
