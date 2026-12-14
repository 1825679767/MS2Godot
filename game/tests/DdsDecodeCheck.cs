using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.Pixels;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless run (res://tests/dds_decode.tscn, MS2_DATA = the data folder): every .dds of every archive loads through the
/// game's two DDS paths, PackedBytes.LoadTexture (the model, effect and backdrop textures, in a read buffer) and
/// DdsPixels.ForGodotReader + Image.LoadDdsFromBuffer (the shadow and the UI pictures), into an image that is not empty, of one
/// level or the full chain. A short mip chain (DdsMipChain) loaded as an empty image before. The one file that is not a DDS
/// (Model/Effect textures/toyball_in_001_g.dds, no NIF names it) must fail on both paths, never load; the UI's reader
/// (DdsLoader) returns null for it and for a file with a broken header, warning once per file (LoaderFailures). Quits with 0 when it holds,
/// else 1.
/// </summary>
public partial class DdsDecodeCheck : Node
{
    static readonly HashSet<string> NotDds = new(StringComparer.Ordinal) { "Resource/Model/Effect/textures/toyball_in_001_g.dds" };

    public override void _Ready()
    {
        int rc = 0, files = 0, shortChains = 0;
        var bad = new List<string>();
        try
        {
            var packs = PackSet.Shared(Settings.DataDir);
            var root = Path.GetFullPath(Settings.DataDir);
            foreach (var m2d in Directory.EnumerateFiles(root, "*.m2d", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                var archive = Path.GetRelativePath(root, m2d)[..^4].Replace('\\', '/');
                foreach (var name in packs.List(archive).Where(n => n.EndsWith(".dds", StringComparison.OrdinalIgnoreCase)))
                {
                    files++;
                    var path = $"{archive}/{name}";
                    var d = packs.Read(archive, name);
                    if (DdsMipChain.IsShort(d)) shortChains++;
                    bool notDds = NotDds.Contains(path);
                    // the read-buffer path: LoadTexture fixes the header in the buffer it is handed, so a copy
                    var buf = (byte[])d.Clone();
                    using (var a = new Image())
                    {
                        var err = PackedBytes.LoadTexture(a, buf);
                        string why = Bad(a, err);
                        if (notDds ? why == null : why != null) bad.Add($"{path} LoadTexture: {why ?? "loaded"}");
                    }
                    if (!notDds && !DdsPixels.IsBlockCompressed(d)) continue;   // the UI converts the others itself (DdsPixels.ToRgba)
                    using (var b = new Image())
                    {
                        var err = b.LoadDdsFromBuffer(DdsPixels.ForGodotReader(d));
                        string why = Bad(b, err);
                        if (notDds ? why == null : why != null) bad.Add($"{path} ForGodotReader: {why ?? "loaded"}");
                    }
                }
            }
            LoaderFailures(packs, bad);
            GD.Print($"dds decode: {files} files, {shortChains} short mip chains, {bad.Count} bad");
            foreach (var s in bad.Take(40)) GD.Print("dds decode: FAIL " + s);
            if (files < 40000) { GD.Print($"dds decode: FAIL only {files} files read"); rc = 1; }
            if (bad.Count > 0) rc = 1;
            if (rc == 0) GD.Print("dds decode: ok");
        }
        catch (Exception e) { GD.Print("dds decode: FAIL " + e); rc = 1; }
        GetTree().Quit(rc);
    }

    /// <summary>The UI's DDS reader (DdsLoader.Load) on two files it cannot read, each twice: the one file that is not a DDS (the
    /// converter's path) and the first block-compressed file with a broken header size (Godot's reader's path). Each comes back
    /// null; the run's log must hold one "dds &lt;name&gt;:" warning per name (the run script counts them).</summary>
    static void LoaderFailures(PackSet packs, List<string> bad)
    {
        const string Archive = "Resource/Model/Effect";
        var notDds = NotDds.First();
        var hdr = packs.List(Archive).First(n => n.EndsWith(".dds", StringComparison.OrdinalIgnoreCase)
            && $"{Archive}/{n}" != notDds && DdsPixels.IsBlockCompressed(packs.Read(Archive, n)));
        // a whole file with its header's size field (dwSize, 124) zeroed: Godot's reader refuses the header. A file cut after
        // its header is no failure case: the reader fills the missing bytes and loads it.
        var hdrBytes = (byte[])packs.Read(Archive, hdr).Clone();
        BitConverter.TryWriteBytes(hdrBytes.AsSpan(4), 0u);
        foreach (var (name, d) in new[] { (notDds, packs.Read(Archive, notDds[(Archive.Length + 1)..])), ("header:" + hdr, hdrBytes) })
            for (int k = 0; k < 2; k++)
            {
                var img = DdsLoader.Load(d, name);
                if (img != null) { bad.Add($"{name} DdsLoader: loaded"); img.Dispose(); }
            }
        GD.Print($"dds decode: loader failures {notDds} header:{hdr}");
    }

    /// <summary>Why the loaded image is not a texture (null when it is): an error, an empty image, or levels that are neither
    /// one nor the full chain.</summary>
    static string Bad(Image img, Error err)
    {
        if (err != Error.Ok) return err.ToString();
        if (img.IsEmpty()) return "empty image";
        int full = DdsMipChain.FullCount(img.GetWidth(), img.GetHeight());
        int levels = img.HasMipmaps() ? img.GetMipmapCount() + 1 : 1;
        return levels == 1 || levels == full ? null : $"{levels} levels of {full}";
    }
}
