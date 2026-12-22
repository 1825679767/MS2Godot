using System;

namespace Ms2.Formats.Options;

/// <summary>
/// What the settings start with on a phone, where nothing is stored (ours; the client has no phone). A phone's GPU has a
/// fraction of a desktop card's fill rate and its screen as many pixels or more, so the 3D image is drawn at about 720 lines
/// and scaled up, the frame rate is held at 60 (many screens run at 120, which only warms the phone), the night lamps
/// cast no shadows and the graphic quality is the client's second lowest at most: shadow level 1 and the fewest effect
/// particles (the HDR bloom stays as the client's table has it for that quality: on). Every one is an ordinary setting: what
/// the player stores wins, and no desktop reads this.
/// </summary>
public static class PhonePreset
{
    /// <summary>The highest quality row (0-3) a phone starts with.</summary>
    public const int MaxQuality = 1;

    public const int FrameLimit = 60;

    /// <summary>The text a [render] key has on a phone when the settings file has none; null: the key's own default.</summary>
    /// <param name="shortSide">The screen's shorter side in pixels (the picture's height, the game is landscape).</param>
    public static string TextOf(string key, int shortSide) => key switch
    {
        "fsr" => FsrName(shortSide),
        "frame_limit" => FrameLimit.ToString(System.Globalization.CultureInfo.InvariantCulture),
        "lamp_shadows" => "0",
        _ => null,
    };

    /// <summary>The resolution scale that draws the 3D image at 700 to 800 lines on the usual screens (1080 and 1440 lines).</summary>
    static string FsrName(int shortSide) => shortSide switch
    {
        <= 800 => null,
        <= 1200 => FsrScaling.Name(FsrScaling.Quality),
        _ => FsrScaling.Name(FsrScaling.Performance),
    };

    /// <summary>The benchmark's quality row held to what a phone starts with.</summary>
    public static int Quality(int benchmark) => Math.Min(benchmark, MaxQuality);
}
