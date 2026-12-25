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
    /// An event's PCM has that frame (<see cref="Ms2.Audio.EventFadeIn"/>) and goes over as it is; other PCM (a short music
    /// segment) is copied with it. <paramref name="wav"/> has its Stereo already. PCM without a frame stays silent.</summary>
    public static void SetLoop(AudioStreamWav wav, ReadOnlySpan<byte> pcm, int begin, int end)
    {
        if (end <= begin) { Set(wav, pcm); return; }
        int frameBytes = wav.Stereo ? 4 : 2;
        if (Ms2.Audio.LoopTail.Has(pcm, frameBytes, begin, end)) Set(wav, pcm);
        else
        {
            var with = new byte[Ms2.Audio.LoopTail.Size(pcm.Length, frameBytes, end)];
            Ms2.Audio.LoopTail.Write(pcm, with, frameBytes, begin, end);
            Set(wav, with);
        }
        (wav.LoopMode, wav.LoopBegin, wav.LoopEnd) = (AudioStreamWav.LoopModeEnum.Forward, begin, end);
    }
}
