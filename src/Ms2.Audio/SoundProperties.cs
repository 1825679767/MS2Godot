namespace Ms2.Audio;

/// <summary>
/// How a sound definition picks and plays its sounds: a 74-byte record of the FEV's table before its definitions, which a
/// definition names by index. Laid out against the FMOD Designer 4.44 example project's .fdp and .fev, and against the
/// client's fmod_event64 loader (0x18003af30). Not kept, as no record of either data set uses them: the other volume and
/// pitch methods, the 3D position's random part and the trigger delay (all at their defaults), and the sounds one event may
/// start in all (+72), which only definitions that start one sound set.
/// </summary>
public sealed class SoundProperties
{
    /// <summary>The bytes of one record.</summary>
    internal const int Size = 74;

    /// <summary>The order bits of <see cref="PlayMode"/>: by weight at random, a shuffled order, in order, or the
    /// program's choice (a programmer sound).</summary>
    public const int OrderMask = 0xc, OrderRandom = 0, OrderShuffled = 4, OrderSequential = 8, OrderProgrammer = 12;
    /// <summary>The low bits of a random mode: a wave may follow itself, a silence may follow a silence.</summary>
    public const int WaveMayRepeat = 1, SilenceMayRepeat = 2;
    /// <summary>In order, the low bit keeps the position from one event to the next (9); 8 begins again with each event.</summary>
    public const int KeepsPosition = 1;

    /// <summary>+0: the order (<see cref="OrderMask"/>) and its low bits, 0..12 (FMOD Designer: 0 randomnorepeat, 4 shuffle,
    /// 8 sequential, 9 sequentialnoeventrestart, 12 programmerselected).</summary>
    public int PlayMode;
    /// <summary>+4, +8: the time between two sounds of one event in milliseconds, drawn anew for each; both 0 for a sound
    /// that starts once.</summary>
    public int SpawnMin, SpawnMax;
    /// <summary>+12: how many of the event's sounds of this definition may play at once.</summary>
    public int MaxSpawned = 1;
    /// <summary>+16 the volume and +32 the lowest factor its random part gives, both linear (1 and 1: always full).</summary>
    public float Volume = 1f, VolumeRandom = 1f;
    /// <summary>+36 the pitch and +52 its random part either way, in units of four octaves.</summary>
    public float Pitch, PitchRandom;
    /// <summary>The definition starts sounds again and again while its event plays.</summary>
    public bool Spawns => SpawnMax > 0 && SpawnMin <= SpawnMax;

    /// <summary>A sound's volume: the base times a factor between the lowest and 1 (fmod_event64 0x180046990).</summary>
    public float NextVolume(Random rng) =>
        VolumeRandom is >= 0 and < 1 ? Math.Clamp(Volume * (VolumeRandom + (1 - VolumeRandom) * rng.NextSingle()), 0, 1) : Volume;

    /// <summary>A sound's playback rate: 2 to the power of four times the pitch, moved by up to the random part either way
    /// (fmod_event64 0x180046820).</summary>
    public float NextRate(Random rng)
    {
        float octaves = 4 * Pitch;
        if (PitchRandom > 0) octaves += 4 * PitchRandom * (2 * rng.NextSingle() - 1);
        return octaves == 0 ? 1f : MathF.Pow(2, octaves);
    }

    /// <summary>The milliseconds from one sound's start to the next one's.</summary>
    public int NextSpawn(Random rng) => SpawnMax > SpawnMin ? rng.Next(SpawnMin, SpawnMax) : SpawnMin;
}
