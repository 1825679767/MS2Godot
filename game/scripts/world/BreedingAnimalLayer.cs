using System.Collections.Generic;
using System.Globalization;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;

namespace Ms2Godot.World;

/// <summary>
/// Live Godot presenter for <see cref="BreedingAnimalTracker"/> (<c>CBreedingCubeObject::m_entPet</c>,
/// functioncubeobject.cpp:1451-1632): spawns each breeding pen's animal KFM at cube position + npc <c>ModelOffset</c>,
/// scale <c>npc.Scale</c>, facing <c>cube.Rotation</c>, toggles visibility (state 0 hidden, states 1/2 visible), plays
/// its state sequence looped (<c>Idle_A</c>), rotates on <c>Turned</c>, and frees on <c>Removed</c> or exit.
/// </summary>
public sealed partial class BreedingAnimalLayer : Node
{
    sealed class Spawned
    {
        public FieldNpcs.TriggerActor Actor;
        public System.Numerics.Vector3 At;
    }

    readonly NpcTable npcs;
    readonly Dictionary<string, Spawned> spawned = new(System.StringComparer.Ordinal);
    FunctionCubes cubes;
    BreedingAnimalTracker tracker;

    /// <summary>The active field's breeding animal layer (null when no field is loaded).</summary>
    public static BreedingAnimalLayer Live { get; private set; }
    public Player Viewer;
    public FieldNpcs Spawner;
    public Node3D ActorParent;
    public int AnimalCount => spawned.Count;

    public BreedingAnimalLayer(PackSet packs)
    {
        Name = "BreedingAnimals";
        npcs = FieldContents.Npcs(packs);
    }

    public BreedingAnimalLayer() { }

    public override void _EnterTree() => Live = this;

    public override void _ExitTree()
    {
        if (ReferenceEquals(Live, this)) Live = null;
        Unbind();
    }

    public override void _Process(double delta)
    {
        var grid = Viewer != null && IsInstanceValid(Viewer) ? Viewer.Cubes?.Cells.Functions : null;
        if (grid != cubes)
        {
            if (grid == null) Unbind();
            else Bind(grid);
        }
    }

    void Bind(FunctionCubes c)
    {
        Unbind();
        cubes = c;
        tracker = new BreedingAnimalTracker(c);
        tracker.AnimalAdded += OnAdded;
        tracker.AnimalStateChanged += OnStateChanged;
        tracker.AnimalTurned += OnTurned;
        tracker.AnimalRemoved += OnRemoved;
        var all = tracker.All;
        for (int i = 0; i < all.Count; i++) OnAdded(all[i]);
    }

    void Unbind()
    {
        if (tracker != null)
        {
            tracker.AnimalAdded -= OnAdded;
            tracker.AnimalStateChanged -= OnStateChanged;
            tracker.AnimalTurned -= OnTurned;
            tracker.AnimalRemoved -= OnRemoved;
            tracker.Dispose();
            tracker = null;
        }
        foreach (var s in spawned.Values)
            if (IsInstanceValid(s.Actor.Root)) s.Actor.Root.QueueFree();
        spawned.Clear();
        cubes = null;
    }

    void OnAdded(BreedingAnimalTracker.Entry e)
    {
        if (e == null || spawned.ContainsKey(e.CubeId)) return;
        var row = npcs?.Find(e.NpcId);
        if (row == null || string.IsNullOrEmpty(row.Kfm) || Spawner == null || ActorParent == null || !IsInstanceValid(ActorParent)) return;
        var at = e.Position + row.ModelOffset;
        var raw = new XEntity { Id = "BreedingAnimal_" + e.CubeId, ModelName = "MS2InteractActor", Name = "BreedingAnimal_" + e.CubeId };
        raw.Props["KfmAsset"] = "urn:gamebryo-animation:" + row.Kfm;
        raw.Props["InitialSequence"] = "Idle_A";
        raw.Props["Position"] = string.Create(CultureInfo.InvariantCulture, $"{at.X:R}, {at.Y:R}, {at.Z:R}");
        raw.Props["Rotation"] = string.Create(CultureInfo.InvariantCulture, $"0, 0, {e.Rotation:R}");
        raw.Props["Scale"] = row.Scale.ToString("R", CultureInfo.InvariantCulture);
        var actor = Spawner.PlaceSpawned(ActorParent, new FieldEntity { Raw = raw }, row.Kfm);
        if (actor == null) return;
        actor.Root.Visible = e.Visible;
        if (!string.IsNullOrEmpty(e.Animation)) actor.PlayAnimation(e.Animation);
        spawned[e.CubeId] = new Spawned { Actor = actor, At = at };
    }

    void OnStateChanged(BreedingAnimalTracker.Entry e)
    {
        if (e == null || !spawned.TryGetValue(e.CubeId, out var s) || !IsInstanceValid(s.Actor.Root)) return;
        s.Actor.Root.Visible = e.Visible;
        if (!string.IsNullOrEmpty(e.Animation)) s.Actor.PlayAnimation(e.Animation);
    }

    void OnTurned(BreedingAnimalTracker.Entry e)
    {
        if (e == null || !spawned.TryGetValue(e.CubeId, out var s) || !IsInstanceValid(s.Actor.Root)) return;
        s.Actor.Pose(new Vec3(s.At.X, s.At.Y, s.At.Z), e.Rotation);
    }

    void OnRemoved(BreedingAnimalTracker.Entry e)
    {
        if (e == null || !spawned.Remove(e.CubeId, out var s)) return;
        if (IsInstanceValid(s.Actor.Root)) s.Actor.Root.QueueFree();
    }
}
