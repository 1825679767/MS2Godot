using System;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Cache;
using Ms2.Formats.Pixels;

namespace Ms2Godot;

/// <summary>
/// The client's block-compressed textures (BC1, BC2, BC3) on a device that has no BC formats, as nearly every phone's: each is
/// made ETC2 of the same size in memory (DXT1 as RGB, DXT3 and DXT5 as RGBA) the first time it is read and kept per install
/// (<see cref="TextureStore"/>, user://textures). Without it the engine uploads such a texture as RGBA8, 4 to 8 times the memory.
/// A texture of up to 64x64 stays that way (a file each costs more than the memory), as does one whose side is no multiple of 4
/// (the encoder would resize it). A device with BC, every desktop, asks once and does nothing else.
/// </summary>
public static class DeviceTextures
{
    const string Root = "user://textures";

    /// <summary>The folder's size limit: a map's textures are 100 to 300 MB, so several maps' worth.</summary>
    const long Limit = 1L << 30;

    /// <summary>The largest texture, in pixels, left to the engine's RGBA8.</summary>
    const int SmallPixels = 64 * 64;

    /// <summary>The most bytes that wait to be written; past it a texture is not kept, and its next load converts it again.</summary>
    const long MaxPending = 64L << 20;

    static readonly Lazy<bool> convert = new(Needed);
    static readonly Lazy<TextureStore> store = new(Open);
    static volatile bool noEncoder;
    static long pending;

    /// <summary>What the conversion did in this run, for the load's log line and the tests.</summary>
    public static int Converted, FromStore;
    /// <summary>The time of the conversions and of the reads, in Stopwatch ticks.</summary>
    public static long ConvertTicks, ReadTicks;

    /// <summary>Whether this device needs the conversion.</summary>
    public static bool Converts => convert.Value;

    static bool Needed()
    {
        if (TestHooks.Env(Hook.NO_BC) == "1") return true;
        // null without a RenderingDevice (headless): nothing is uploaded
        if (RenderingServer.GetRenderingDevice() is not { } rd) return false;
        const RenderingDevice.TextureUsageBits use = RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.CanUpdateBit;
        bool Has(RenderingDevice.DataFormat f) => rd.TextureIsFormatSupportedForUsage(f, use);
        bool bc = Has(RenderingDevice.DataFormat.Bc1RgbUnormBlock) && Has(RenderingDevice.DataFormat.Bc2UnormBlock) && Has(RenderingDevice.DataFormat.Bc3UnormBlock);
        if (bc) return false;
        bool etc2 = Has(RenderingDevice.DataFormat.Etc2R8G8B8UnormBlock) && Has(RenderingDevice.DataFormat.Etc2R8G8B8A8UnormBlock);
        EngineCalls.Print(etc2 ? "textures: no BC formats on this device, converted to ETC2" : "textures: neither BC nor ETC2 formats on this device, uploaded as RGBA8");
        return etc2;
    }

    static TextureStore Open()
    {
        var s = new TextureStore(ProjectSettings.GlobalizePath(Root), Limit);
        Task.Run(() =>
        {
            try { s.Trim(); }
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { EngineCalls.Warn("texture store: " + e.Message); }
        });
        return s;
    }

    /// <summary>
    /// Makes <paramref name="image"/>, just loaded from the DDS file <paramref name="file"/>, one this device can show; nothing on a
    /// device that shows it as it is. Under <see cref="EngineCalls.Gate"/> when not on the main thread, as every engine call.
    /// </summary>
    public static void Fit(Image image, ReadOnlySpan<byte> file)
    {
        if (!convert.Value || noEncoder || !DdsPixels.IsBlockCompressed(file)) return;
        int w = image.GetWidth(), h = image.GetHeight();
        if ((w & 3) != 0 || (h & 3) != 0 || (long)w * h <= SmallPixels) return;
        TextureStore.Layout layout;
        switch (image.GetFormat())
        {
            // the engine samples a DXT1 texture's alpha as 1 on every device, so its one-bit alpha has nothing to keep
            case Image.Format.Dxt1: layout = TextureStore.Layout.Etc2Rgb8; break;
            case Image.Format.Dxt3 or Image.Format.Dxt5: layout = TextureStore.Layout.Etc2Rgba8; break;
            default: return;
        }
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var key = TextureStore.KeyOf(file);
        if (store.Value.Read(key) is { } kept && kept.Width == w && kept.Height == h && kept.Mipmaps == image.HasMipmaps() && kept.Layout == layout)
        {
            Set(image, kept);
            Interlocked.Increment(ref FromStore);
            Interlocked.Add(ref ReadTicks, System.Diagnostics.Stopwatch.GetTimestamp() - t0);
            return;
        }
        if (!Encode(image, layout, out var bytes)) return;
        Interlocked.Increment(ref Converted);
        var made = new TextureStore.Texture(w, h, image.HasMipmaps(), layout, bytes);
        Set(image, made);
        Interlocked.Add(ref ConvertTicks, System.Diagnostics.Stopwatch.GetTimestamp() - t0);
        Keep(key, made);
    }

    static void Set(Image image, in TextureStore.Texture t)
    {
        using var v = PackedBytes.Of(t.Bytes);
        image.Call(Image.MethodName.SetData, t.Width, t.Height, t.Mipmaps, (int)FormatOf(t.Layout), v);
    }

    static Image.Format FormatOf(TextureStore.Layout l) => l == TextureStore.Layout.Etc2Rgb8 ? Image.Format.Etc2Rgb8 : Image.Format.Etc2Rgba8;

    /// <summary>The image as ETC2, every mip level; false when this build has no encoder.</summary>
    static bool Encode(Image image, TextureStore.Layout layout, out byte[] bytes)
    {
        bytes = null;
        using var plain = (Image)image.Duplicate();
        if (plain.Decompress() != Error.Ok) return false;
        var err = plain.CompressFromChannels(Image.CompressMode.Etc2, layout == TextureStore.Layout.Etc2Rgb8 ? Image.UsedChannels.Rgb : Image.UsedChannels.Rgba);
        if (err == Error.Ok && plain.GetFormat() == FormatOf(layout))
        {
            bytes = plain.GetData();
            Etc2Refine.Run(image.GetData(), bytes, layout == TextureStore.Layout.Etc2Rgb8 ? 8 : 16);
            return true;
        }
        noEncoder = true;
        EngineCalls.WarnOnce("etc2 encoder", $"textures: no ETC2 encoder in this engine build ({err}), uploaded as RGBA8");
        return false;
    }

    static void Keep(string key, TextureStore.Texture t)
    {
        if (Interlocked.Add(ref pending, t.Bytes.Length) > MaxPending) { Interlocked.Add(ref pending, -t.Bytes.Length); return; }
        Task.Run(() =>
        {
            try { store.Value.Write(key, t); }
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { EngineCalls.WarnOnce("texture store", "texture store: " + e.Message); }
            finally { Interlocked.Add(ref pending, -t.Bytes.Length); }
        });
    }

    /// <summary>The bytes that still wait to be written (tests).</summary>
    internal static long Pending => Interlocked.Read(ref pending);
}
