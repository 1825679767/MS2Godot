using System;
using Godot;

namespace Ms2Godot;

/// <summary>
/// PCM into an <see cref="AudioStreamWav"/> from a span (<see cref="PackedBytes"/>): the bytes go straight into the
/// engine's own array, where the Data property takes a managed array of exactly the data's length (a music segment's
/// 10-30 MB, a new large-object array per decode). The span can be a view of a reused buffer
/// (<see cref="Ms2.Audio.EventLoopPcm"/>'s kept buffers).
/// </summary>
public static class WavData
{
    public static void Set(AudioStreamWav wav, ReadOnlySpan<byte> pcm)
    {
        using var v = PackedBytes.Of(pcm);
        wav.Set(AudioStreamWav.PropertyName.Data, v);
    }

    /// <summary>16-bit <paramref name="pcm"/> that loops over its frames [<paramref name="begin"/>, <paramref name="end"/>), with the
    /// frame the engine's mixer reads at the loop's end (<see cref="Ms2.Audio.LoopTail"/>). Every looping stream is set here.
    /// <paramref name="wav"/> has its Stereo already. PCM without a frame stays silent.</summary>
    public static void SetLoop(AudioStreamWav wav, ReadOnlySpan<byte> pcm, int begin, int end)
    {
        if (end <= begin) { Set(wav, pcm); return; }
        int frameBytes = wav.Stereo ? 4 : 2, size = Ms2.Audio.LoopTail.Size(pcm.Length, frameBytes, end);
        var pool = System.Buffers.ArrayPool<byte>.Shared;
        var with = pool.Rent(size);
        try
        {
            Ms2.Audio.LoopTail.Write(pcm, with, frameBytes, begin, end);
            Set(wav, with.AsSpan(0, size));
        }
        finally { pool.Return(with); }
        (wav.LoopMode, wav.LoopBegin, wav.LoopEnd) = (AudioStreamWav.LoopModeEnum.Forward, begin, end);
    }
}
