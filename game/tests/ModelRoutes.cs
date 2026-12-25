using System;
using System.Collections.Generic;
using System.IO;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;

namespace Ms2Godot.Tests;

/// <summary>An npc model's two forms with no skeleton, made at once for the checks: the bake (<see cref="AnimBake.Bake"/>, what the
/// players' bodies draw from) and the live one (<see cref="AnimBake.MakeLive"/>, what the engine poses).</summary>
static class ModelRoutes
{
    const string Archive = "Resource/Model/Npc";

    static List<(KfmFile.Sequence Seq, byte[] Raw, KfAnimation Kf)> Clips(PackSet packs, ModelBuilder mb, string entry, KfmFile kfm, ModelData md)
    {
        var list = new List<(KfmFile.Sequence, byte[], KfAnimation)>();
        foreach (var seq in kfm.Sequences)
        {
            string e = KfmFile.ResolveIn(entry[..entry.LastIndexOf('/')], seq.KfPath);
            if (!packs.Exists(Archive, e)) continue;
            var raw = packs.Read(Archive, e);
            try { list.Add((seq, raw, KfAnimation.Read(mb.Spec, raw, seq.Name).On(md, kfm.Root))); }
            catch (Exception x) when (x is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException or NotSupportedException) { }
        }
        return list;
    }

    /// <summary>The routes an npc can take in this engine: the engine's own (true) first, and the skeleton's. An engine build without
    /// the pose module has the skeleton's alone, and the check's log says so.</summary>
    public static bool[] Routes()
    {
        bool was = Settings.NativeNpcPoses;
        Settings.NativeNpcPoses = true;
        bool here = NativePoses.On;
        Settings.NativeNpcPoses = was;
        if (here) return new[] { true, false };
        Godot.GD.Print("SKIPPED the engine's route: this engine build has no MS2PoseServer; the skeleton's route alone is checked");
        return new[] { false };
    }

    public static AnimBake Bake(PackSet packs, ModelBuilder mb, string entry, KfmFile kfm, ModelData md) =>
        AnimBake.Bake(md, mb, Clips(packs, mb, entry, kfm, md).ConvertAll(c => (c.Seq.Id, c.Kf, AnimBake.LoopOf(c.Kf.Cycle))), kfm.ByName("Idle_A")?.Id ?? -1);

    /// <summary>Null in an engine with no poses of its own.</summary>
    public static AnimBake Live(PackSet packs, ModelBuilder mb, string entry, KfmFile kfm, ModelData md)
    {
        if (!NativePoses.On) return null;
        var b = AnimBake.MakeLive(md, kfm.Root);
        var clips = Clips(packs, mb, entry, kfm, md);
        foreach (var (seq, raw, _) in clips) b.AddClip(seq.Id, raw, seq.Name, false);
        b.FillFrom(kfm.ByName("Idle_A")?.Id ?? -1, clips.ConvertAll(c => c.Seq.Id));
        b.FinishLive(mb);
        return b;
    }

    /// <summary><paramref name="body"/> put on the form, whichever it is.</summary>
    public static BakedPlayer Put(AnimBake b, Godot.Node3D body) => b.Live == null ? b.Apply(body) : b.Apply(body, false, NativePoses.Slot.Of(b.Live));
}
