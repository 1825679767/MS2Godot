using System;
using System.Runtime.InteropServices;
using Godot;
using Godot.NativeInterop;

namespace Ms2Godot;

/// <summary>
/// Bytes handed to the engine from a span: a Variant holding the engine's own PackedByteArray of them, for a property or
/// method that takes a byte[] (AudioStreamWav.Data, Image.SetData), whose binding wants a managed array of exactly the
/// data's length (a new large-object array per call for a music segment or a pose texture). The span can be a view of a
/// reused buffer or of another element type's array. Dispose the Variant after the call.
/// </summary>
public static class PackedBytes
{
    public static Variant Of(ReadOnlySpan<byte> bytes)
    {
        // the engine only reads the bytes (a mem-copy into its new array); the writable view is the binding's parameter type
        var view = MemoryMarshal.CreateSpan(ref MemoryMarshal.GetReference(bytes), bytes.Length);
        using var native = Marshaling.ConvertSystemArrayToNativePackedByteArray(view);
        return Variant.CreateTakingOwnershipOfDisposableValue(VariantUtils.CreateFromPackedByteArray(native));
    }

    /// <summary>
    /// <see cref="Image.LoadPngFromBuffer"/> or <see cref="Image.LoadDdsFromBuffer"/> of a texture file's bytes in a reused read
    /// buffer (PackSet.ReadRented), with no managed array of the file. A DDS header Godot's reader refuses goes over fixed
    /// in place (DdsPixels.FixForGodotReader, the in-place ForGodotReader), so the caller hands over bytes it drops after.
    /// A DDS of a short mip chain goes over completed (DdsMipChain.Complete, a new array: Godot reads it as an empty image).
    /// An image that loads empty is <see cref="Error.FileCorrupt"/>, never Ok: CreateFromImage fails on an empty image.
    /// On a device without BC formats a DDS image comes back in one it has (<see cref="DeviceTextures"/>).
    /// </summary>
    public static Error LoadTexture(Image image, Span<byte> bytes)
    {
        bool png = bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47
            && bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A;
        byte[] full = null;
        if (!png)
        {
            Ms2.Formats.Pixels.DdsPixels.FixForGodotReader(bytes);
            if (Ms2.Formats.Pixels.DdsMipChain.IsShort(bytes)) full = Ms2.Formats.Pixels.DdsMipChain.Complete(bytes);
        }
        using var v = Of(full ?? (ReadOnlySpan<byte>)bytes);
        var err = (Error)image.Call(png ? Image.MethodName.LoadPngFromBuffer : Image.MethodName.LoadDdsFromBuffer, v).AsInt32();
        if (err == Error.Ok && image.IsEmpty()) return Error.FileCorrupt;
        if (err == Error.Ok && !png) DeviceTextures.Fit(image, bytes);
        return err;
    }

    /// <summary>An image of <paramref name="bytes"/> (<see cref="Image.CreateFromData"/> without its byte[]).</summary>
    public static Image NewImage(int width, int height, Image.Format format, ReadOnlySpan<byte> bytes)
    {
        var image = new Image();
        using var v = Of(bytes);
        image.Call(Image.MethodName.SetData, width, height, false, (int)format, v);
        return image;
    }
}
