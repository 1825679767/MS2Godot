using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Cache;
using Ms2.Formats.Pack;
using Ms2.Formats.Pixels;
using Ms2Godot.Ui;

namespace Ms2Godot;

/// <summary>
/// The UI's DDS atlases (Resource/Gfx.m2d), kept per install next to the layouts (user://uigen/KEY/): one file per atlas,
/// its pixels as R, G, B, A bytes in one LZ4 block (<see cref="ImageBlob"/>), keyed by the hashes of Gfx.m2d and Gfx.m2h
/// and the atlas format (<see cref="ImageCache.Version"/>), not by the game build (see <see cref="BuildPart"/>). The setup step writes every atlas's file; a session reads an atlas's file instead of
/// the archive entry (decrypt, inflate and the pixel conversion), once per pack set. A missing, stale or damaged file
/// reads the archive as before and is not written here (a damaged one is removed, so the next setup step rebuilds it);
/// whatever goes wrong with a file (a read error, a reader's fault) reads the archive: the cache is never why an atlas fails.
/// MS2_UICACHE=off reads the archive; =check reads both and logs the first difference.
/// </summary>
public static class AtlasCache
{
    sealed class Set
    {
        public CacheStore Store;
        public string Config;
        public bool Ready;
    }

    static readonly PackCache<Set> sets = new();

    /// <summary>
    /// The build part of every atlas key: a constant. The key used to hold the module version id of Ms2.Formats, which changes
    /// with every build of that library, so each game update that touched it decoded all 863 atlases again at every player's
    /// setup (9.8 s on the restore data, 15.2 s on GMS2). What decides whether a file is current is now its data (the hashes of
    /// Gfx.m2d and Gfx.m2h, in the config) and its form (<see cref="ImageCache.Version"/>, in the config): a code change that
    /// alters what a file holds bumps the Version, and AtlasFormTests fails until it does (or the new hash is recorded).
    /// </summary>
    internal const string BuildPart = "form";

    /// <summary>The config part of an atlas key: the hashes of the archive and its index, and the atlas format.</summary>
    internal static string ConfigOf(string gfxHash, string indexHash) => gfxHash + "," + indexHash + ",atlas" + ImageCache.Version;

    /// <summary>The key of an atlas file (the piece of <paramref name="entry"/>, <see cref="BuildPart"/>, <paramref name="config"/>).</summary>
    internal static string KeyOf(string entry, string config) => CacheStore.Key(Piece(entry), config, BuildPart);

    // the archive's file names are found without case (PackSet.FindByFileName): one file per name
    internal static string Piece(string file) => "atlas-" + System.IO.Path.GetFileName(file).ToLowerInvariant();

    /// <summary>The store and the config of <paramref name="packs"/>'s atlas files (the store is null when there is none).</summary>
    internal static (CacheStore Store, string Config) StoreOf(PackSet packs) { var s = Of(packs); return (s.Store, s.Config); }

    static Set Of(PackSet packs)
    {
        var s = sets.GetOrCreateValue(packs);
        lock (s)
        {
            if (s.Ready) return s;
            s.Ready = true;
            try
            {
                var gfx = System.IO.Path.Combine(packs.DataDir, "Resource", "Gfx.m2d");
                s.Config = ConfigOf(UiCode.Stamps.Hash(gfx), UiCode.Stamps.Hash(System.IO.Path.ChangeExtension(gfx, ".m2h")));
                s.Store = new CacheStore(System.IO.Path.GetDirectoryName(UiCode.DllPath(packs.DataDir)));
            }
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
            {
                EngineCalls.Warn("atlas cache: " + e.Message);
            }
            return s;
        }
    }

    /// <summary>The image of a decoded body (null when the file is one Godot can't read either).</summary>
    static Image ToImage((ImageBlob.Kind kind, int w, int h, byte[] bytes) b, string entry) =>
        b.kind == ImageBlob.Kind.Rgba ? Image.CreateFromData(b.w, b.h, false, Image.Format.Rgba8, b.bytes) : DdsLoader.Load(b.bytes, GfxName(entry));

    /// <summary>The archive path of Gfx entry <paramref name="entry"/>, the key a failed decode is warned once under.</summary>
    static string GfxName(string entry) => "Resource/Gfx/" + entry;

    /// <summary>
    /// An atlas's cache file read and decoded (<see cref="ReadPixels"/>): the pixels are the first bytes of the reused
    /// buffers (<see cref="ImageCache.Buffers"/>), which go back at <see cref="Release"/> (the image is made from them, or
    /// the read was let go).
    /// </summary>
    public sealed class Pixels
    {
        public string Entry;
        /// <summary>The file was read: <see cref="Kind"/>, the size and the bytes hold its pixels (or its DDS file).</summary>
        public bool Found;
        public ImageBlob.Kind Kind;
        public int W, H;
        public ArraySegment<byte> Bytes;
        /// <summary>The body's length and the read's and the decode's times.</summary>
        public int Size;
        public double ReadMs, DecodeMs;
        /// <summary>Why the file did not read (a damaged one is removed, so the next setup step builds it again), or null.</summary>
        public string Diff;
        internal ImageCache.Buffers Buffers;
        /// <summary>The buffers are the main thread's own set (<see cref="MainSet"/>): they stay with it, not back to the spares.</summary>
        internal bool Owned;

        /// <summary>The buffers go back to the spares (an owned set stays with its owner); the bytes are not read after this.</summary>
        public void Release()
        {
            var b = Buffers;
            Buffers = null;
            Bytes = default;
            if (!Owned) ImageCache.Buffers.Return(b);
        }
    }

    /// <summary>
    /// Whether an atlas of <paramref name="packs"/> reads from its cache file (a store, MS2_UICACHE neither off nor check):
    /// the reads <see cref="ReadPixels"/> may make. The main thread asks first (the pack set's store is made here).
    /// </summary>
    public static bool ReadsCache(PackSet packs) => Of(packs).Store != null && CacheStore.Mode is not ("off" or "check");

    /// <summary>
    /// The cache file of atlas <paramref name="entry"/> read and decoded into the reused buffers, on any thread: a file read
    /// and the LZ4 decode (CacheStore, ImageBlob: no engine call). Null when the pack set's cache is not in use (see
    /// <see cref="ReadsCache"/>, asked on the main thread before a worker reads). Not found: the buffers are back already
    /// and <see cref="Pixels.Diff"/> says why (null: no file).
    /// </summary>
    public static Pixels ReadPixels(PackSet packs, string entry) => ReadPixels(packs, entry, null);

    /// <summary>
    /// The buffers of the atlases the main thread reads itself (<see cref="Load"/> with no read ahead). The shared spares
    /// are held weakly and every full collection clears them, so a main-thread read that found none free allocated a whole
    /// buffer set (5 MB for a 1024x1280 atlas) and counted it in the open's main bytes by the load of the machine. This set is
    /// held strongly and used by the main thread alone (UiAssets.Atlas, under the atlases' lock), so those reads allocate only
    /// when an atlas is larger than the arrays it holds.
    /// </summary>
    static readonly ImageCache.Buffers MainSet = new();

    static Pixels ReadPixels(PackSet packs, string entry, ImageCache.Buffers own)
    {
        if (!sets.TryGetValue(packs, out var s) || !s.Ready || s.Store == null || CacheStore.Mode is "off" or "check") return null;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var px = new Pixels { Entry = entry, Buffers = own ?? ImageCache.Buffers.Take(), Owned = own != null };
        (ImageBlob.Kind kind, int w, int h, ArraySegment<byte> bytes)? c;
        // a damaged file's removal can throw past the read's own catch: the buffers still go back to the spares
        try { c = ImageCache.Read(s.Store, Piece(entry), KeyOf(entry, s.Config), px.Buffers, out px.Size, out px.ReadMs, out px.Diff); }
        catch { px.Release(); throw; }
        px.DecodeMs = sw.Elapsed.TotalMilliseconds - px.ReadMs;
        if (c is { } v) { px.Found = true; px.Kind = v.kind; px.W = v.w; px.H = v.h; px.Bytes = v.bytes; }
        else px.Release();
        return px;
    }

    /// <summary>
    /// The atlas <paramref name="entry"/> of Resource/Gfx as an image: from its cache file, else from the archive. Null when
    /// the file is no image Godot reads. <paramref name="ahead"/> is the file already read by a worker
    /// (<see cref="ReadPixels"/>, <see cref="Ui.UiAssets.ReadAtlases"/>): only the image is made here, and its buffers go back.
    /// </summary>
    public static Image Load(PackSet packs, string entry, Pixels ahead = null, double waitedMs = 0)
    {
        var s = Of(packs);
        var mode = CacheStore.Mode;
        if (s.Store == null || mode == "off") { ahead?.Release(); return DdsLoader.Load(packs.Read("Resource/Gfx", entry), GfxName(entry)); }
        (ImageBlob.Kind kind, int w, int h, byte[] bytes)? cached = null;
        string diff;
        if (mode != "check")
        {
            // the body and the pixels are read into the reused buffers (ImageCache.Buffers) and the image copies the pixels
            // out of them: no array of the body or of the pixels per atlas
            var px = ahead ?? ReadPixels(packs, entry, MainSet);
            diff = px?.Diff;
            if (px is { Found: true })
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                Image img = null;
                try
                {
                    img = px.Kind == ImageBlob.Kind.Rgba ? Image.CreateFromData(px.W, px.H, false, Image.Format.Rgba8, px.Bytes.AsSpan())
                        : DdsLoader.Load(px.Bytes.ToArray(), GfxName(entry));
                }
                catch (Exception e) { diff = "unreadable: " + e.GetType().Name + ": " + e.Message; }
                finally { px.Release(); }
                if (img != null)
                {
                    if (PerfLog.On) PerfLog.Print($"atlas {entry}: cache {px.Size / 1048576.0:F1} MB read {px.ReadMs:F1} decode {px.DecodeMs:F1} image {sw.Elapsed.TotalMilliseconds:F1} ms"
                        + (ahead != null ? $", read on a worker (waited {waitedMs:F1} ms)" : ""));
                    return img;
                }
            }
        }
        else
        {
            ahead?.Release();
            cached = ImageCache.Read(s.Store, Piece(entry), KeyOf(entry, s.Config), out _, out _, out diff);
        }
        var sw2 = System.Diagnostics.Stopwatch.StartNew();
        var dds = packs.Read("Resource/Gfx", entry);
        if (cached is { } k)
        {
            try { diff = ImageCache.Compare(k, dds); }
            catch (Exception e) { diff = "the archive's file does not convert: " + e.GetType().Name + ": " + e.Message; }
            EngineCalls.Print($"atlas cache: {entry}: check" + (diff != null ? " DIFF " + diff : ""));
            return ToImage(k, entry);
        }
        var image = DdsLoader.Load(dds, GfxName(entry));
        if (PerfLog.On || diff != null)
            EngineCalls.Print($"atlas cache: {entry}: " + (diff ?? "miss") + $", archive read and decode {sw2.Elapsed.TotalMilliseconds:F1} ms");
        return image;
    }

    /// <summary>
    /// The setup step and each launch (a worker thread): writes the file of every DDS file of Resource/Gfx that needs one
    /// (<see cref="ImageCache.BuildAll"/>: at the setup step each body's checksum is checked, so a damaged body is built
    /// again there and never read at a dialog's open; at a launch only the headers are read); the count built. An atlas
    /// that fails is logged and left to the archive read; the others are built. The atlases a name finds are the archive's
    /// first of that name (<see cref="PackSet.FindByFileName"/>), as a session asks.
    /// </summary>
    public static int BuildAll(PackSet packs, Action<double> progress)
    {
        var s = Of(packs);
        if (s.Store == null || CacheStore.Mode == "off") return 0;
        return BuildAll(packs, s.Store, s.Config, progress);
    }

    /// <summary><see cref="BuildAll(PackSet, Action{double})"/> on a given store and config (the setup check's own folder).</summary>
    internal static int BuildAll(PackSet packs, CacheStore store, string config, Action<double> progress)
    {
        store.RemoveLeftovers();
        var names = packs.List("Resource/Gfx").Where(n => n.EndsWith(".dds", StringComparison.OrdinalIgnoreCase))
            .Select(n => packs.FindByFileName("Resource/Gfx", n)).Where(n => n != null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var r = ImageCache.BuildAll(store, names, Piece, n => KeyOf(n, config), n => packs.Read("Resource/Gfx", n), progress,
            (n, e) => EngineCalls.Warn($"atlas cache: {n}: not built ({e.GetType().Name}: {e.Message}); read from the archive"));
        if (PerfLog.On || r.Done + r.Failed > 0)
            EngineCalls.Print($"atlas cache: {r.Current} of {r.Listed} files current ({(CacheStore.CheckBodies ? "bodies" : "headers")} checked in {r.CheckMs:F0} ms)"
                + (r.Done + r.Failed > 0 ? $"; {r.Done} built" + (r.Failed > 0 ? $", {r.Failed} failed" : "") + $", {r.Bytes / 1048576.0:F0} MB, in {r.BuildMs / 1000:F1} s" : ""));
        return r.Done;
    }
}
