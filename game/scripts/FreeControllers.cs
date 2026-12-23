using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;

namespace Ms2Godot;

/// <summary>
/// A kfm model's own transform controllers beside its sequences (<see cref="KfAnimation.FreeControllers"/>): a node no sequence
/// of the kfm moves keeps the controller its nif gives it, and that one runs whatever sequence plays. The skeleton route plays
/// them with a second player on the same bones (<see cref="Play"/>), the baked route as a clip of the bake
/// (<see cref="AnimBake.FreeSeq"/>).
/// </summary>
public static class FreeControllers
{
    /// <summary>The second player's name, beside the body's "AnimationPlayer".</summary>
    public const string PlayerName = "FreeControllers";
    static readonly StringName ClipName = "free";
    static readonly StringName Library = "";
    static readonly NodePath PlayerPath = PlayerName, ModelPath = "Model";

    /// <summary>The controllers of the model's nif no sequence in <paramref name="clips"/> (as <see cref="KfAnimation.On"/> leaves
    /// them) moves, null for none; the nif is read again only when there is one. No engine call: a worker may run it.</summary>
    public static KfAnimation Read(PackSet packs, NifSpec spec, string archive, string nifEntry, ModelData md, IEnumerable<KfAnimation> clips)
    {
        if (md.Controlled.Count == 0) return null;
        var moved = new HashSet<string>(StringComparer.Ordinal);
        foreach (var kf in clips) if (kf != null) moved.UnionWith(kf.Channels.Keys);
        bool any = false;
        foreach (var n in md.Controlled) if (!moved.Contains(n)) { any = true; break; }
        return any ? KfAnimation.FreeControllers(NifFile.Load(spec, packs.Read(archive, nifEntry)), md, moved) : null;
    }

    // per model: its free controllers' clip, null for none
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ModelData, Made> made = new();
    sealed class Made { public Godot.Animation Clip; public float Reach; }

    /// <summary>
    /// The model's free controllers on a body the callers without a clip reader of their own build (field actors, mounts,
    /// tombstones, kfm items, reactors, effect objects): the second player on <paramref name="visual"/>'s Model node, null
    /// for a model with none. Found once per model: the kfs are read in the kfm's order only until every controlled node has a
    /// sequence that moves it. <paramref name="folder"/>: the kfm's folder in <paramref name="archive"/>.
    /// </summary>
    public static AnimationPlayer PlayOn(Node3D visual, PackSet packs, NifSpec spec, string archive, string folder, string nifEntry, KfmFile kfm, ModelData md)
    {
        if (visual == null || md == null || kfm == null || md.Controlled.Count == 0) return null;
        if (!made.TryGetValue(md, out var m))
        {
            m = new Made();
            try
            {
                if (Of(packs, spec, archive, folder, nifEntry, kfm, md) is { } kf)
                {
                    m.Clip = ClipCache.Build(kf, md);
                    m.Reach = World.OffscreenAnimation.Reach(md, kf);
                }
            }
            catch (Exception e) { GD.PushWarning($"{nifEntry} controllers: {e.Message}"); }
            made.AddOrUpdate(md, m);
        }
        return m.Clip == null ? null : Play(visual.GetNodeOrNull<Node3D>(ModelPath), m.Clip);
    }

    /// <summary>The off-screen gate's reach under the model's free controllers (<see cref="PlayOn"/> made them), 0 for none.</summary>
    public static float ReachOf(ModelData md) => md != null && made.TryGetValue(md, out var m) ? m.Reach : 0f;

    /// <summary>The controllers no sequence of the kfm moves, its kfs read only until every controlled node has one that does;
    /// a kf that is missing or does not load moves nothing.</summary>
    public static KfAnimation Of(PackSet packs, NifSpec spec, string archive, string folder, string nifEntry, KfmFile kfm, ModelData md)
    {
        var left = new HashSet<string>(md.Controlled, StringComparer.Ordinal);
        if (left.Count == 0) return null;
        var moved = new HashSet<string>(StringComparer.Ordinal);
        foreach (var seq in kfm.Sequences)
        {
            if (left.Count == 0) return null;
            string entry = KfmFile.ResolveIn(folder, seq.KfPath);
            if (!packs.Exists(archive, entry)) continue;
            KfAnimation kf;
            try { kf = KfAnimation.Read(spec, packs.Read(archive, entry), seq.Name).On(md, kfm.Root); }
            catch (Exception e) when (e is System.IO.IOException or System.IO.InvalidDataException or ArgumentException or IndexOutOfRangeException or NotSupportedException) { continue; }
            moved.UnionWith(kf.Channels.Keys);
            left.ExceptWith(kf.Channels.Keys);
        }
        return left.Count == 0 ? null : KfAnimation.FreeControllers(NifFile.Load(spec, packs.Read(archive, nifEntry)), md, moved);
    }

    /// <summary>Starts <paramref name="clip"/> on the built body's Model node, on a player of its own, where the app time puts it
    /// (<see cref="At"/>); null without a Model.</summary>
    public static AnimationPlayer Play(Node3D model, Godot.Animation clip)
    {
        if (model == null || clip == null) return null;
        var player = new AnimationPlayer { Name = PlayerName };
        var lib = new AnimationLibrary();
        lib.AddAnimation(ClipName, clip);
        player.AddAnimationLibrary(Library, lib);
        model.AddChild(player);
        player.Play(ClipName);
        player.Seek(At(clip.Length, clip.LoopMode switch
        {
            Godot.Animation.LoopModeEnum.Linear => AnimBake.LoopRepeat,
            Godot.Animation.LoopModeEnum.Pingpong => AnimBake.LoopPingPong,
            _ => AnimBake.LoopHold,
        }, AnimClock.Now), update: true);
        return player;
    }

    /// <summary>Where a clip of these controllers is at <paramref name="now"/>: they run on the app time
    /// (NiTimeController::ComputeScaledTime, APP_TIME: no such model has an APP_INIT one, KfmModelRootTests), so every body's
    /// are at the same place and a clamped one is over long ago.</summary>
    public static double At(double length, int loop, double now)
    {
        if (length <= 0) return 0;
        if (loop == AnimBake.LoopHold) return length;
        double at = now % (loop == AnimBake.LoopPingPong ? length * 2 : length);
        return at > length ? 0 : at;   // on the way back a player cannot be sought to: from its start
    }

    /// <summary>The body's player of <see cref="Play"/>, null when it has none.</summary>
    public static AnimationPlayer Of(Node model) => model?.GetNodeOrNull<AnimationPlayer>(PlayerPath);

    /// <summary>An off-screen gate's test for such a player: its clock drives nothing but the pose.</summary>
    public static readonly Func<bool> MayStop = static () => true;
}
