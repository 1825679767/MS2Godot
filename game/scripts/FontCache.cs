using System;
using Ms2.Formats.Cache;
using Ms2.Formats.Pack;
using Ms2Godot.Ui;

namespace Ms2Godot;

/// <summary>
/// The UI fonts' TTFs (a flash font class of gfxfontlib, or of the client's own font movie, built by <see cref="Ms2.Swf.TtfWriter"/>), kept per install in the
/// layouts' folder (<see cref="LayoutCache"/>): one file per font class, keyed by the hashes of Gfx.m2d and Gfx.m2h and
/// the build of the code that makes them (the SWF parse and the TTF writer). Building the two text fonts took 0.4 to 0.9 s
/// of a worker and ~215 MB of allocations on every load; the file is the TTF itself (4.8 MB and 1.0 MB).
/// A missing or damaged file builds the TTF as before, and writes the file.
/// MS2_UICACHE=off builds every TTF as without the cache; =check builds it too and logs the first difference.
/// </summary>
public static class FontCache
{
    /// <summary>The font classes every field load shows (the HUD's and the shared components' text): their files are
    /// written at setup.</summary>
    public static readonly string[] TextFonts = { "$Font_SD_Neo_1", "$Font_SD_Neo_3" };

    static string Build => CacheStore.Build(typeof(Ms2.Swf.TtfWriter).Assembly);

    static string Piece(string fontClass) => "font-" + fontClass;

    // the archive's hashes and the class; and, for a class the client's font config gives another font (outside the
    // archive, Ms2.Ui.ClientFonts), which font that is
    static string Key(PackSet packs, string config, string fontClass) =>
        Ms2.Ui.ClientFonts.Of(packs) is { } c && c.FontOf(fontClass) is { } font ? $"{config},{fontClass}={c.Library}/{font}" : config + "," + fontClass;

    /// <summary>The TTF bytes of <paramref name="fontClass"/>: the install's file, else <paramref name="build"/> (null when
    /// the class has no font; nothing is written then).</summary>
    public static byte[] Get(PackSet packs, string fontClass, Func<byte[]> build)
    {
        var (store, config) = LayoutCache.StoreOf(packs);
        if (store == null || CacheStore.Mode == "off") return build();
        var bytes = store.Get(Piece(fontClass), Key(packs, config, fontClass), Build, build, b => b ?? throw new InvalidOperationException("no font"), b => b,
            Diff, out var outcome, onlyConfig: true);
        if (outcome != null && (PerfLog.On || (outcome.Diff != null && bytes != null))) EngineCalls.Print("font cache: " + outcome);
        return bytes;
    }

    static string Diff(byte[] a, byte[] b)
    {
        if (b == null) return "the class has no font now";
        int n = Math.Min(a.Length, b.Length);
        int i = a.AsSpan(0, n).CommonPrefixLength(b.AsSpan(0, n));
        return i == n && a.Length == b.Length ? null : $"bytes differ at {i} (lengths {a.Length}, {b.Length})";
    }

    /// <summary>The setup step (a worker thread): writes the file of each <see cref="TextFonts"/> class that has none; the
    /// count built.</summary>
    public static int BuildAll(PackSet packs)
    {
        var (store, config) = LayoutCache.StoreOf(packs);
        if (store == null || CacheStore.Mode == "off") return 0;
        var ui = new UiAssets(packs);
        int built = 0;
        foreach (var f in TextFonts)
            try
            {
                if (store.Ensure(Piece(f), Key(packs, config, f), Build, () => ui.BuildFontBytes(f), b => b ?? throw new InvalidOperationException("no font"), onlyConfig: true))
                    built++;
            }
            catch (Exception e) { EngineCalls.Warn($"font cache: {f}: {e.Message}"); }   // a client without the class: its text uses the fallback
        return built;
    }
}
