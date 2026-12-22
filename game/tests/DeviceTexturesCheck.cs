using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.Pixels;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless run (res://tests/device_textures.tscn, MS2_DATA = the data folder, MS2_NO_BC=1, an empty user folder): an even
/// sample of the block-compressed textures of the model, map and UI archives loads through PackedBytes.LoadTexture as on a
/// device without BC formats. Each large enough one must come back as ETC2 of the same size and mip count, its bytes no more
/// than BC's, and again, from the store, with the same bytes; a DXT1 texture is always RGB (a flipbook's frames share one format). The
/// decoded picture is compared with the BC one's (PSNR over the colour, and over the alpha of the DXT3 and DXT5 ones).
/// MS2_DEVTEX_OUT = a folder for the worst pictures, side by side. Quits with 0 when it holds, else 1.
/// </summary>
public partial class DeviceTexturesCheck : Node
{
    const int Sample = 600;

    public override void _Ready()
    {
        int rc = 0;
        try { rc = Run() ? 0 : 1; }
        catch (Exception e) { GD.Print("device textures: FAIL " + e); rc = 1; }
        GetTree().Quit(rc);
    }

    static bool Run()
    {
        var bad = new List<string>();
        if (!DeviceTextures.Converts) { GD.Print("device textures: FAIL MS2_NO_BC=1 not seen"); return false; }
        var packs = PackSet.Shared(Settings.DataDir);
        var root = Path.GetFullPath(Settings.DataDir);
        var all = new List<(string Archive, string Name)>();
        foreach (var m2d in Directory.EnumerateFiles(root, "*.m2d", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var archive = Path.GetRelativePath(root, m2d)[..^4].Replace('\\', '/');
            all.AddRange(packs.List(archive).Where(n => n.EndsWith(".dds", StringComparison.OrdinalIgnoreCase)).Select(n => (archive, n)));
        }
        int step = Math.Max(1, all.Count / Sample), large = 0, small = 0, odd = 0, other = 0;
        long bc = 0, etc = 0, rgba = 0;
        var psnr = new List<(double Db, string Name, Image A, Image B)>();
        var alpha = new List<double>();
        var made = new List<(string Name, byte[] File, byte[] Bytes)>();
        for (int i = 0; i < all.Count; i += step)
        {
            var (archive, name) = all[i];
            var file = packs.Read(archive, name);
            if (!DdsPixels.IsBlockCompressed(file)) { other++; continue; }
            using var plain = new Image();
            if (plain.LoadDdsFromBuffer(DdsPixels.ForGodotReader(file)) != Error.Ok || plain.IsEmpty()) { other++; continue; }
            var from = plain.GetFormat();
            using var img = new Image();
            var err = PackedBytes.LoadTexture(img, (byte[])file.Clone());
            string at = $"{archive}/{name} {plain.GetWidth()}x{plain.GetHeight()} {from}";
            if (err != Error.Ok) { bad.Add($"{at}: {err}"); continue; }
            bool isOdd = (plain.GetWidth() & 3) != 0 || (plain.GetHeight() & 3) != 0;
            if (isOdd || plain.GetWidth() * plain.GetHeight() <= 64 * 64)
            {
                if (isOdd) odd++; else small++;
                if (img.GetFormat() != from) bad.Add($"{at}: converted to {img.GetFormat()}");
                continue;
            }
            large++;
            var want = from == Image.Format.Dxt1 ? Image.Format.Etc2Rgb8 : Image.Format.Etc2Rgba8;
            if (img.GetFormat() != want || img.GetSize() != plain.GetSize() || img.GetMipmapCount() != plain.GetMipmapCount())
            { bad.Add($"{at}: came back {img.GetSize()} {img.GetFormat()} {img.GetMipmapCount()} levels for {plain.GetMipmapCount()}"); continue; }
            var bytes = img.GetData();
            if (bytes.Length > plain.GetDataSize()) bad.Add($"{at}: {bytes.Length} bytes for {plain.GetDataSize()}");
            bc += plain.GetDataSize();
            etc += bytes.Length;
            made.Add((at, file, bytes));
            Image a = (Image)plain.Duplicate(), b = (Image)img.Duplicate();
            a.Decompress(); b.Decompress();
            a.ClearMipmaps(); b.ClearMipmaps();
            a.Convert(Image.Format.Rgba8); b.Convert(Image.Format.Rgba8);
            rgba += (long)plain.GetWidth() * plain.GetHeight() * 4 * (plain.HasMipmaps() ? 4 : 3) / 3;
            var (rgb, al) = Psnr(a.GetData(), b.GetData(), from != Image.Format.Dxt1);
            if (from != Image.Format.Dxt1) alpha.Add(al);
            psnr.Add((rgb, at, a, b));
            if (psnr.Count > 24)
            {
                // the worst dozen keep their pictures
                psnr.Sort((x, y) => x.Db.CompareTo(y.Db));
                for (int k = 12; k < psnr.Count; k++) if (psnr[k].A is { } pa) { pa.Dispose(); psnr[k].B.Dispose(); psnr[k] = (psnr[k].Db, psnr[k].Name, null, null); }
            }
        }
        var wait = System.Diagnostics.Stopwatch.StartNew();
        while (DeviceTextures.Pending > 0 && wait.ElapsedMilliseconds < 20000) System.Threading.Thread.Sleep(10);
        int converted = DeviceTextures.Converted, kept0 = DeviceTextures.FromStore;
        foreach (var (at, file, bytes) in made)
        {
            using var again = new Image();
            if (PackedBytes.LoadTexture(again, (byte[])file.Clone()) != Error.Ok || !again.GetData().AsSpan().SequenceEqual(bytes)) bad.Add($"{at}: another picture from the store");
        }
        int kept = DeviceTextures.FromStore - kept0;
        if (kept != made.Count) bad.Add($"{kept} of {made.Count} came from the store the second time");
        if (large < 100) bad.Add($"only {large} textures converted");
        double Ms(long ticks) => ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        long disk = new DirectoryInfo(ProjectSettings.GlobalizePath("user://textures")).EnumerateFiles("*.tex", SearchOption.AllDirectories).Sum(f => f.Length);
        psnr.Sort((x, y) => x.Db.CompareTo(y.Db));
        alpha.Sort();
        GD.Print($"device textures: {all.Count} dds files, sample {large} converted, {small} small, {odd} odd-sized, {other} other");
        GD.Print($"device textures: BC {bc / 1048576.0:F1} MB, ETC2 {etc / 1048576.0:F1} MB, RGBA8 {rgba / 1048576.0:F1} MB, on disk {disk / 1048576.0:F1} MB");
        GD.Print($"device textures: {converted} conversions {Ms(DeviceTextures.ConvertTicks):F0} ms, {DeviceTextures.FromStore} store reads {Ms(DeviceTextures.ReadTicks):F0} ms");
        double At(double q) => psnr[(int)(q * (psnr.Count - 1))].Db;
        GD.Print($"device textures: colour PSNR worst {At(0):F1}, 5% {At(0.05):F1}, median {At(0.5):F1} dB; alpha 5% {(alpha.Count > 0 ? alpha[(int)(0.05 * (alpha.Count - 1))] : 0):F1} dB");
        foreach (var p in psnr.Take(5)) GD.Print($"device textures: {p.Db:F1} dB {p.Name}");
        if (TestHooks.Env("MS2_DEVTEX_OUT") is { Length: > 0 } dir)
            for (int i = 0; i < Math.Min(12, psnr.Count); i++)
            {
                var (_, _, a, b) = psnr[i];
                using var pair = Image.CreateEmpty(a.GetWidth() * 2 + 8, a.GetHeight(), false, Image.Format.Rgba8);
                pair.BlitRect(a, new Rect2I(Vector2I.Zero, a.GetSize()), Vector2I.Zero);
                pair.BlitRect(b, new Rect2I(Vector2I.Zero, b.GetSize()), new Vector2I(a.GetWidth() + 8, 0));
                pair.Convert(Image.Format.Rgb8);
                pair.SavePng(Path.Combine(dir, $"worst{i:D2}.png"));
            }
        foreach (var s in bad.Take(40)) GD.Print("device textures: FAIL " + s);
        if (bad.Count == 0) GD.Print("device textures: ok");
        return bad.Count == 0;
    }

    /// <summary>The PSNR of two RGBA pictures' colours, where either shows (alpha above 0) when <paramref name="hasAlpha"/>, and of their alphas.</summary>
    static (double Rgb, double Alpha) Psnr(byte[] a, byte[] b, bool hasAlpha)
    {
        double c = 0, al = 0;
        long n = 0;
        for (int i = 0; i < a.Length; i += 4)
        {
            int d = a[i + 3] - b[i + 3];
            al += d * d;
            if (hasAlpha && a[i + 3] == 0 && b[i + 3] == 0) continue;
            for (int k = 0; k < 3; k++) { d = a[i + k] - b[i + k]; c += d * d; }
            n += 3;
        }
        static double Db(double sum, long count) => count == 0 || sum == 0 ? 99 : Math.Min(99, 10 * Math.Log10(255.0 * 255.0 * count / sum));
        return (Db(c, n), Db(al, a.Length / 4));
    }
}
