using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;

namespace Ms2Godot.Net;

/// <summary>The PC an actor node belongs to, for the effect objects its effects make (CEffectObject::Init's owner id): the
/// own player is its node's owner, another player's body is registered with its RemotePc.</summary>
public static class EffectObjectOwners
{
    static readonly ConditionalWeakTable<Node, IEffectObjectOwner> owners = new();

    public static void Register(Node node, IEffectObjectOwner owner) => owners.AddOrUpdate(node, owner);

    /// <summary>The owner of <paramref name="node"/> or of a parent of it; null when none is a PC.</summary>
    public static IEffectObjectOwner Of(Node node)
    {
        for (int i = 0; node != null && i < 8; i++, node = node.GetParent())
        {
            if (node is IEffectObjectOwner o) return o;
            if (owners.TryGetValue(node, out var r)) return r;
        }
        return null;
    }
}

/// <summary>
/// An effect object's model, read once per process (the kfm, its nif, its sequences as animations, its built meshes): the
/// npc models' archive first, then the effect models'. Null for a kfm found in neither.
/// </summary>
public sealed class EffectObjectModel
{
    public const string NpcArchive = "Resource/Model/Npc", EffectArchive = "Resource/Model/Effect";
    /// <summary>The models of each data set (pack caches hold per-pack-set values), by kfm name.</summary>
    static readonly PackCache<Dictionary<string, EffectObjectModel>> models = new();

    public KfmFile Kfm { get; private init; }
    public ModelData Data { get; private init; }
    /// <summary>The model's built meshes, shared by every actor of it (<see cref="ModelBuilder.Build(ModelData, string, Dictionary{ModelMesh, ArrayMesh})"/>).</summary>
    public readonly Dictionary<ModelMesh, ArrayMesh> Meshes = new();
    string archive, folder, nif;
    readonly Dictionary<int, Clip> clips = new();

    public sealed class Clip
    {
        public KfAnimation Kf;
        public Godot.Animation Anim;
        public StringName Name;
    }

    /// <summary>The model of <paramref name="kfmName"/>, loaded the first time its data set asks for it.</summary>
    public static EffectObjectModel Get(PackSet packs, ModelBuilder mb, string kfmName)
    {
        if (string.IsNullOrEmpty(kfmName) || packs == null || mb == null) return null;
        var set = models.GetValue(packs, static _ => new Dictionary<string, EffectObjectModel>(StringComparer.OrdinalIgnoreCase));
        if (set.TryGetValue(kfmName, out var m)) return m;
        m = null;
        try { m = Load(packs, mb, kfmName); }
        catch (Exception ex) { GD.PushWarning($"effect object kfm {kfmName}: {ex.Message}"); }
        return set[kfmName] = m;
    }

    static EffectObjectModel Load(PackSet packs, ModelBuilder mb, string kfmName)
    {
        string file = kfmName.ToLowerInvariant() + ".kfm";
        foreach (string archive in (ReadOnlySpan<string>)[NpcArchive, EffectArchive])
        {
            if (packs.FindByFileName(archive, file) is not { } entry) continue;
            string folder = entry[..entry.LastIndexOf('/')];
            var kfm = KfmFile.Load(packs, archive, entry);
            string nif = $"{folder}/{Path.GetFileName(kfm.Nif.Replace('\\', '/')).ToLowerInvariant()}";
            if (!packs.Exists(archive, nif)) return null;
            // the model's textures sit with the effect textures (or the npc ones)
            foreach (string a in (ReadOnlySpan<string>)[EffectArchive, NpcArchive])
                if (Array.IndexOf(mb.TextureArchives, a) < 0) mb.TextureArchives = [.. mb.TextureArchives, a];
            return new EffectObjectModel { Kfm = kfm, Data = mb.LoadModel(archive, nif), archive = archive, folder = folder, nif = nif };
        }
        return null;
    }

    /// <summary>The kfm sequence id named exactly <paramref name="name"/> (GetAnimationIdFromName), -1 for none.</summary>
    public int Find(string name)
    {
        foreach (var s in Kfm.Sequences)
            if (string.Equals(s.Name, name, StringComparison.Ordinal)) return s.Id;
        return -1;
    }

    /// <summary>The sequence's kf and animation, built the first time (looping as its cycle type says); null when it fails.</summary>
    public Clip ClipOf(PackSet packs, ModelBuilder mb, int id)
    {
        if (clips.TryGetValue(id, out var c)) return c;
        c = null;
        if (Kfm.ById(id) is { } seq)
        {
            string entry = $"{folder}/{Path.GetFileName(seq.KfPath.Replace('\\', '/')).ToLowerInvariant()}";
            try
            {
                if (packs.Exists(archive, entry))
                {
                    var kf = KfAnimation.Read(mb.Spec, packs.Read(archive, entry), seq.Name).On(Data, Kfm.Root);
                    var anim = ClipCache.Build(kf, Data);
                    c = new Clip { Kf = kf, Anim = anim, Name = new StringName("e" + seq.Id) };
                }
            }
            catch (Exception ex) { GD.PushWarning($"effect object kf {entry}: {ex.Message}"); }
        }
        return clips[id] = c;
    }

    /// <summary>The nif's own controllers beside the sequences on the actor <paramref name="visual"/> (<see cref="FreeControllers.PlayOn"/>).</summary>
    public void PlayFree(Node3D visual, PackSet packs, ModelBuilder mb) => FreeControllers.PlayOn(visual, packs, mb.Spec, archive, folder, nif, Kfm, Data);

    /// <summary>Every sequence built, for the preload (the cast then builds nothing).</summary>
    public void BuildAll(PackSet packs, ModelBuilder mb)
    {
        foreach (var s in Kfm.Sequences) ClipOf(packs, mb, s.Id);
    }
}

/// <summary>
/// A nif part with an effectObjectKfmName (CNifEffect::vfunc_3, nifeffectparam.cpp:685-691): the effect root it stands for
/// (placed like a nif part's) and the <see cref="EffectObject"/> made on it after the start delay, whose kfm actor stands at
/// the root's world translate and turns to its rotation each frame (CNifEffect::vfunc_9, :845-853). Freed with the effect
/// (CNifEffect::vfunc_7, :927-931): the object leaves the world and its owner's set.
/// </summary>
public sealed partial class EffectObjectNode : Node3D, IEffectObjectClips
{
    static readonly Transform3D ZUp = Ui.EffectNif.ZUp, YUp = Ui.EffectNif.ZUp.AffineInverse();
    static readonly NodePath PlayerPath = "Model/AnimationPlayer";

    readonly Node3D z = new() { Name = "Root" };
    readonly PackSet packs;
    readonly ModelBuilder mb;
    readonly EffectObjectModel model;
    readonly EffectPart part;
    readonly IEffectObjectOwner owner;
    readonly EffectObjectWorld world;
    float delay, life;
    NifEffectFade fade;
    bool reparenting;
    EffectObject obj;
    Node3D actor;
    AnimationPlayer player;
    AnimationLibrary lib;

    /// <summary>The object made after the delay, null before it and after the free.</summary>
    public EffectObject Object => obj;
    /// <summary>The kfm actor, null before the object is made.</summary>
    public Node3D Actor => actor;
    public bool NotForceStop => part.NotForceStop;
    public bool OffFadeOut => part.OffFadeOut;
    public bool LoopPart => part.Loop;
    public bool AttachNode => part.AttachKind == 1;
    public bool Finished { get; private set; }

    /// <summary>CNifEffect::vfunc_6 (@0x14154af40, nifeffectparam.cpp:899-918): ends the object when the fade time ends
    /// (ignored when <see cref="OffFadeOut"/> is set).</summary>
    public void StartFadeOut(float seconds)
    {
        if (Finished || OffFadeOut) return;
        fade.Start(seconds, false);
        if (fade.Duration <= 1e-6f) { Finished = true; Leave(); QueueFree(); }
    }

    /// <summary>Moves the node under <paramref name="parent"/> keeping its world placement (CNifEffect::vfunc_11).</summary>
    public void MoveUnder(Node3D parent)
    {
        var worldPlace = GlobalTransform;
        reparenting = true;
        try
        {
            GetParent()?.RemoveChild(this);
            Transform = parent.GlobalTransform.AffineInverse() * worldPlace;
            parent.AddChild(this);
        }
        finally { reparenting = false; }
    }

    /// <summary>Placement of the root in file space (Z up), as <see cref="EffectInstance.FileSpace"/>.</summary>
    public Transform3D FileSpace { set => z.Transform = ZUp * value; }

    /// <param name="duration">The part's life in seconds, below 0 for a loop (kept until the effect stops).</param>
    public EffectObjectNode(PackSet packs, ModelBuilder mb, EffectObjectModel model, EffectPart part, IEffectObjectOwner owner,
        float duration, EffectObjectWorld world = null)
    {
        this.packs = packs; this.mb = mb; this.model = model; this.part = part; this.owner = owner;
        this.world = world ?? EffectObjectWorld.Shared;
        delay = part.StartDelay;
        life = duration;
        AddChild(z);
    }

    public override void _Process(double delta) => Step((float)delta);

    /// <summary>One frame: the delay, then the object made, then the part's life, then the object placed and played.
    /// STILL-OPEN: the client makes the object at spawn, before the part's start delay (CreateEffect calls vfunc_3,
    /// effectservice.cpp:335; the object is made in nifeffectparam.cpp:685-691), and places it every tick
    /// (nifeffectparam.cpp:845-852) at the root's world translate, while the root is attached and updated only at the start
    /// (vfunc_4, :874-880). Where the object stands during a delay is therefore unread, so it is made at the start here.
    /// No data part has a delay (the one effect object part in every data set has 0).</summary>
    public void Step(float dt)
    {
        if (Finished) return;
        if (fade.Active && fade.Step(dt)) { Finished = true; Leave(); QueueFree(); return; }
        if (delay > 0) { delay -= dt; return; }
        if (obj == null && !Make()) return;
        if (life >= 0)
        {
            life -= dt;
            if (life <= 0) { Finished = true; Leave(); QueueFree(); return; }
        }
        if (!z.IsInsideTree()) return;
        StepHold(dt);
        var w = YUp * z.GlobalTransform;
        var q = w.Basis.Orthonormalized().GetRotationQuaternion();
        obj.Update(dt, new System.Numerics.Vector3(w.Origin.X, w.Origin.Y, w.Origin.Z), new System.Numerics.Quaternion(q.X, q.Y, q.Z, q.W));
        var p = obj.Position;
        var d = obj.Direction;
        float s = obj.Scale;
        var b = new Basis(new Quaternion(d.X, d.Y, d.Z, d.W)).Scaled(new Vector3(s, s, s));
        actor.GlobalTransform = ZUp * new Transform3D(b, new Vector3(p.X, p.Y, p.Z)) * YUp;
    }

    bool Make()
    {
        if (model == null || mb == null) return false;
        actor = mb.Build(model.Data, "EffectObject", model.Meshes);
        actor.TopLevel = true;
        AddChild(actor);
        model.PlayFree(actor, packs, mb);
        player = actor.GetNodeOrNull<AnimationPlayer>(PlayerPath);
        if (player != null)
        {
            if (player.HasAnimationLibrary("")) lib = player.GetAnimationLibrary("");
            else player.AddAnimationLibrary("", lib = new AnimationLibrary());
        }
        obj = world.Create(owner, new EffectObjectAnim(model.Kfm, this), part.Scale <= 0 ? 1 : part.Scale, BirdMovement.For(part));
        return true;
    }

    void Leave()
    {
        if (obj == null) return;
        world.Destroy(obj);
    }

    public override void _ExitTree() { if (!reparenting) Leave(); }

    // ---- IEffectObjectClips -------------------------------------------------------------------------------------------

    int IEffectObjectClips.Find(string name) => model.Find(name);

    KfAnimation IEffectObjectClips.Kf(int id) => model.ClipOf(packs, mb, id)?.Kf;

    void IEffectObjectClips.Play(int id, float blend, float speed, bool hold)
    {
        if (player == null || lib == null || model.ClipOf(packs, mb, id) is not { Anim: not null } c) return;
        if (!lib.HasAnimation(c.Name)) lib.AddAnimation(c.Name, c.Anim);
        // a new play drops the hold of the one before (each BLEND ends at its own start plus its own duration)
        holdLeft = hold ? blend : 0;
        holdSpeed = speed;
        holdName = c.Name;
        player.Play(c.Name, blend, hold ? 0 : speed);
    }

    // a kfm BLEND's held destination: the seconds left of its hold and the speed it then plays at
    float holdLeft, holdSpeed;
    StringName holdName;

    /// <summary>The end of a BLEND (NiControllerSequence.cpp:389-406): the held destination plays from its first frame.</summary>
    void StepHold(float dt)
    {
        if (holdLeft <= 0) return;
        holdLeft -= dt;
        if (holdLeft > 0 || player == null) return;
        holdLeft = 0;
        player.Play(holdName, 0, holdSpeed);
        player.Seek(0, true);
    }

    /// <summary>Whether a kfm BLEND holds the playing sequence on its first frame; for checks.</summary>
    public bool Holding => holdLeft > 0;

    void IEffectObjectClips.Seek(double time) => player?.Seek(time, true);
}
