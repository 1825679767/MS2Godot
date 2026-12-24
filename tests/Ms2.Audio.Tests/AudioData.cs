using System.Collections.Concurrent;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Audio.Tests;

/// <summary>Shared PackSet cache and KR/GMS2 region check for Ms2.Audio.Tests (one PackSet per data folder).</summary>
static class AudioData
{
    static readonly ConcurrentDictionary<string, PackSet> packsByDir = new(StringComparer.Ordinal);

    public static PackSet Packs(string dir) => packsByDir.GetOrAdd(dir, d => new PackSet(d));

    public static PackSet DataPacks()
    {
        var data = DataSets.Dir();
        return Packs(data);
    }

    public static bool IsKr(PackSet packs)
    {
        ArgumentNullException.ThrowIfNull(packs);
        return TablePath.Region(e => packs.Exists("Xml", e)) == "kr";
    }

    public static bool IsKr() => IsKr(DataPacks());

    /// <summary>The data's sound library with the voices it has: Korean ones, or the English ones of the GMS2 data.</summary>
    public static SoundLibrary Library()
    {
        string sound = Path.Combine(DataSets.Dir(), "Sound");
        if (!File.Exists(Path.Combine(sound, "MS2Sound.fev"))) NUnit.Framework.Assert.Ignore($"no Sound/MS2Sound.fev under {DataSets.Var}");
        return new SoundLibrary(sound, File.Exists(Path.Combine(sound, "MS2Sound_Voice_Kor_def.fsb")) ? 0 : 2);
    }

    /// <summary>A clip of the event at its own volume, whatever a play of it would pick; null when it has no sound.</summary>
    public static SoundClip AnyClip(SoundLibrary lib, string path) => lib.ResolveEventClips(path)?.FirstOrDefault(c => c != null);
}
