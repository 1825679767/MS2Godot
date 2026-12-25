using Godot;
using Ms2.Formats.World;
using Ms2.Ui;

namespace Ms2Godot.World;

/// <summary>
/// Animated/KFM function cube entities (<c>MS2FunctionCubeKFM</c> and actor-preset function cubes,
/// cubemapinformationservice_3.cpp:2619-2665, functioncubeobject.cpp:640-715).
/// Excludes FittingDoll (<c>ControlType == 3 &amp;&amp; UiFunction == 2</c>) and InstallNPC (<c>ControlType == 0xb</c>).
/// Ticks all animated function cubes via <see cref="AnimatedFunctionCubeTracker"/> in a flat list with 0 B/frame allocation;
/// the node processes only while the tracker holds a cube or a placed cube turn (CubeTurns) is in flight.
/// </summary>
public sealed partial class FieldCubes
{
    readonly List<AnimatedNode> animNodes = new();
    readonly Dictionary<int, AnimatedNode> animByCell = new();
    // KFM function cubes placed before the spawner was bound (BindSpawner backfills them)
    readonly Dictionary<int, Ms2.Net.Packets.CubeItemInfo> kfmWaiting = new();
    AnimatedFunctionCubeTracker animTracker;
    FieldNpcs spawner;
#if MS2_TESTHOOKS
    /// <summary>The live harness: a KFM function cube's actor stands at this cell key.</summary>
    public bool AnimatedAtScripted(int key) => animByCell.ContainsKey(key);
    /// <summary>The live harness: the placed cube at this cell key is mid-turn, at these degrees.</summary>
    public bool TurningScripted(int key, out float degrees) => turns.TryAt(key, out degrees);
#endif
    Node3D actorParent;

    sealed class AnimatedNode
    {
        public int CellKey;
        public FieldNpcs.TriggerActor Actor;
        public AnimatedFunctionCubeTracker.Entry Entry;
        // the furniture bone asked for last (FieldCubes.Furniture.cs): its skeleton index, RootBone for the scene root,
        // -1 for none
        public string BoneName;
        public int Bone = -1;
        public Skeleton3D Skeleton;
        public Node3D Model;
    }

    /// <summary>
    /// The actor spawner for KFM function cube models (<see cref="FieldNpcs.PlaceSpawned"/>) and the Y-up actor parent it
    /// places into (the field's ActorParent: <see cref="FieldNpcs.PlaceSpawned"/> converts the entity's MS2 position itself,
    /// so the cubes' Z-up <see cref="Root"/> would turn it twice). The KFM cubes placed before the bind (the field's own
    /// cubes, added when this node entered the tree) are spawned now.
    /// </summary>
    public void BindSpawner(FieldNpcs actors, Node3D parentNode)
    {
        spawner = actors;
        actorParent = parentNode;
        if (spawner == null || actorParent == null || kfmWaiting.Count == 0) return;
        var keys = new List<int>(kfmWaiting.Keys);
        foreach (int key in keys)
        {
            if (!kfmWaiting.Remove(key, out var item)) continue;
            if (!placed.TryGetValue(key, out var p))
            {
                // Add left it out (no model to draw and no generated body); counted as NoModel then
                NoModel--;
                Add(key, item, cells.TryRotation(key, out var r) ? r : 0f);
                NodeChanged?.Invoke(key);
                continue;
            }
            var root = TrySpawnAnimatedFunctionCube(key, p.Entity, itemOf?.Invoke(item.ItemId));
            if (root == null) continue;
            Fade?.RemovePlaced(p.Entity);
            if (p.ByProps) { Props?.Forget(p.Entity); p.ByProps = false; }
            if (p.Node != null) { p.Node.GetParent()?.RemoveChild(p.Node); p.Node.QueueFree(); }
            p.Node = root;
            p.Xf = root.Transform;
            p.YUp = true;
            ApplyPlaced(p);
            NodeChanged?.Invoke(key);
        }
    }

    void AttachAnimatedTracker()
    {
        if (animTracker != null || cells?.Functions == null) return;
        animTracker = new AnimatedFunctionCubeTracker(cells.Functions);
        animTracker.SequenceChanged = OnAnimatedSequenceChanged;
        animTracker.EntryRemoved = e => RemoveAnimatedCube(e.CellKey);
        animTracker.CountChanged = UpdateAnimatedProcess;
        UpdateAnimatedProcess();
    }

    void DetachAnimatedTracker()
    {
        if (animTracker != null)
        {
            animTracker.Dispose();
            animTracker = null;
        }
        for (int i = animNodes.Count - 1; i >= 0; i--)
        {
            var a = animNodes[i].Actor;
            if (a?.Root != null && IsInstanceValid(a.Root)) a.Root.QueueFree();
        }
        animNodes.Clear();
        animByCell.Clear();
        kfmWaiting.Clear();
        UpdateAnimatedProcess();
    }

    void UpdateAnimatedProcess() => SetProcess((animTracker != null && animTracker.Count > 0) || turns.Count > 0 || Scales.Count > 0);

    /// <summary>
    /// The KFM a function cube's actor loads (cubemapinformationservice_3.cpp:2636-2642): with an install preset the entity
    /// is the preset's, so its KfmAsset: a "urn:llid:" asset id as it is (the catalog resolves it,
    /// <see cref="FieldNpcs.PlaceSpawned"/>), else the text after the last ':'; without one, MS2FunctionCubeKFM with the
    /// install asset's file name.
    /// </summary>
    static string KfmNameOf(FieldEntity e, Ms2.Ui.Items.ItemData d)
    {
        if (!string.IsNullOrEmpty(d.InstallPreset))
        {
            if (e.Get("KfmAsset") is not { Length: > 0 } ka) return "";
            if (ka.StartsWith(FieldNpcs.LlidPrefix, System.StringComparison.OrdinalIgnoreCase)) return ka;
            int colon = ka.LastIndexOf(':');
            return colon >= 0 ? ka[(colon + 1)..] : ka;
        }
        string asset = d.InstallAsset ?? "";
        if (asset.Length == 0) return "";
        int slash = asset.LastIndexOf('/');
        string file = slash >= 0 ? asset[(slash + 1)..] : asset;
        int dot = file.LastIndexOf('.');
        return dot >= 0 ? file[..dot] : file;
    }

    /// <summary>Spawns a KFM actor visual for an animated function cube (<c>MS2FunctionCubeKFM</c> or actor preset); with no
    /// spawner bound yet the cube waits for <see cref="BindSpawner"/>.</summary>
    Node3D TrySpawnAnimatedFunctionCube(int key, FieldEntity e, Ms2.Ui.Items.ItemData d, Ms2.Net.Packets.CubeItemInfo item = null)
    {
        if (e == null || d == null) return null;
        if (spawner == null || actorParent == null)
        {
            if (item != null) kfmWaiting[key] = item;
            return null;
        }
        string kfmName = KfmNameOf(e, d);
        if (string.IsNullOrEmpty(kfmName)) return null;
        var actor = spawner.PlaceSpawned(actorParent, e, kfmName);
        if (actor == null) return null;
        AttachAnimatedTracker();
        var entry = animTracker?.FindByCell(key);
        var node = new AnimatedNode { CellKey = key, Actor = actor, Entry = entry };
        animNodes.Add(node);
        animByCell[key] = node;
        if (entry != null && !string.IsNullOrEmpty(entry.Sequence)) PlaySequence(node, entry);
        PlaySetSequence(key, node);   // its set's aniWork / aniIdle, played before it spawned (FieldCubes.Sets.cs)
        return actor.Root;
    }

    /// <summary>vfunc_10 (functioncubeobject.cpp:646-651): the state's sequence plays forced (PlayAnimation(.., true)), so the
    /// same name starts again; its length is how long a move state lasts before EndOfSequence (:742-758) takes it to its
    /// still state. A sequence the actor cannot play ends the move at once, as a state without a sequence does (:638-643).</summary>
    void PlaySequence(AnimatedNode node, AnimatedFunctionCubeTracker.Entry entry)
    {
        entry.NeedsPlay = false;
        if (node.Actor.PlayAnimation(entry.Sequence, force: true))
            entry.SequenceDuration = (float)node.Actor.SequenceLength;
        else if (entry.IsTransition)
            animTracker?.Complete(entry);
    }

    void OnAnimatedSequenceChanged(AnimatedFunctionCubeTracker.Entry entry)
    {
        if (entry == null || !animByCell.TryGetValue(entry.CellKey, out var node)) return;
        node.Entry = entry;
        if (!string.IsNullOrEmpty(entry.Sequence)) PlaySequence(node, entry);
    }

    /// <summary>The live harness's line: each animated function cube actor's cell, sequence and how upright it stands
    /// (its up axis against the world's up, 1 = upright).</summary>
    internal string DescribeAnimated()
    {
        var sb = new System.Text.StringBuilder();
        sb.Append(animNodes.Count);
        for (int i = 0; i < animNodes.Count; i++)
        {
            var a = animNodes[i].Actor;
            bool live = a?.Root != null && IsInstanceValid(a.Root);
            float up = live ? a.Root.GlobalTransform.Basis.Y.Normalized().Dot(Vector3.Up) : float.NaN;
            sb.Append($" [0x{animNodes[i].CellKey:x} {a?.Sequence ?? "-"} up {up:F2}{(live && a.Root.IsInsideTree() ? "" : " out of tree")}]");
        }
        return sb.ToString();
    }

    void RemoveAnimatedCube(int key)
    {
        kfmWaiting.Remove(key);
        if (!animByCell.Remove(key, out var node)) return;
        animNodes.Remove(node);
    }

    public override void _Ready() => UpdateAnimatedProcess();

    public override void _Process(double delta)
    {
        if (turns.Count > 0)
        {
            turns.Update((float)(delta * 1000.0), applyTurn ??= TurnAt);
            if (turns.Count == 0) UpdateAnimatedProcess();
        }
        if (Scales.Count > 0)
        {
            Scales.Update((float)(delta * 1000.0), applyScale ??= SizeAt);
            if (Scales.Count == 0) UpdateAnimatedProcess();
        }
        if (animTracker == null || animTracker.Count == 0) return;
        animTracker.Tick((float)delta);
    }
}
