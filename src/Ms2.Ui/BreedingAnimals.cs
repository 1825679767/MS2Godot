using System;
using System.Collections.Generic;
using System.Numerics;

namespace Ms2.Ui;

/// <summary>
/// Tracks spawned animal entities (<c>m_entPet</c>) for breeding function cubes (<c>CBreedingCubeObject</c>, kind 7,
/// client/ms2/functioncubeobject.cpp:1451-1632):
/// <list type="bullet">
/// <item><c>vfunc_2</c> (:1463-1510): spawns <c>m_entPet</c> from <c>SpawnNpcId</c> (<c>pRow-&gt;m_nA4</c>) at cube
/// position + npc <c>ModelOffset</c>, rotation <c>(0, 0, cube.Rotation)</c>, scale <c>npc.Scale</c>, initial sequence
/// <c>Idle_A</c>, starting hidden (<c>0xa0b6b179 = 0</c>), then applies the cube's state.</item>
/// <item><c>vfunc_10</c> (:1592-1632): on still states (<c>0..2</c>), hides on state <c>0</c>, shows on states <c>1</c>
/// and <c>2</c>, and plays the state's sequence looped on <c>m_entPet</c> (skipping restart when already playing,
/// <c>vfunc_3</c> :1513-1526).</item>
/// <item><c>vfunc_5</c> (:1529-1538): rotates <c>m_entPet</c> yaw to <c>cube.Rotation</c> on <see cref="FunctionCubes.Turned"/>.</item>
/// <item><c>~CBreedingCubeObject</c> (:1451-1459): destroys <c>m_entPet</c> on <see cref="FunctionCubes.Removed"/> or dispose.</item>
/// </list>
/// </summary>
public sealed class BreedingAnimalTracker : IDisposable
{
    public sealed class Entry
    {
        public string CubeId;
        public int CellKey;
        public int NpcId;
        public Vector3 Position;
        public float Rotation;
        public bool Visible;
        public string Animation = "";
    }

    readonly FunctionCubes cubes;
    readonly List<Entry> entries = new();
    readonly Dictionary<string, Entry> byId = new(StringComparer.Ordinal);
    readonly List<Entry> disposing = new();

    public Action<Entry> AnimalAdded, AnimalStateChanged, AnimalTurned, AnimalRemoved;

    public BreedingAnimalTracker(FunctionCubes cubes)
    {
        this.cubes = cubes;
        if (cubes != null)
        {
            cubes.Added += OnAdded;
            cubes.Removed += OnRemoved;
            cubes.StateChanged += OnStateChanged;
            cubes.Turned += OnTurned;
            foreach (var c in cubes.Values) OnAdded(c);
        }
    }

    public int Count => entries.Count;
    public IReadOnlyList<Entry> All => entries;
    public Entry FindById(string cubeId) => cubeId != null && byId.TryGetValue(cubeId, out var e) ? e : null;

    public void Dispose()
    {
        if (cubes != null)
        {
            cubes.Added -= OnAdded;
            cubes.Removed -= OnRemoved;
            cubes.StateChanged -= OnStateChanged;
            cubes.Turned -= OnTurned;
        }
        disposing.Clear();
        disposing.AddRange(entries);
        entries.Clear();
        byId.Clear();
        for (int i = 0; i < disposing.Count; i++)
            AnimalRemoved?.Invoke(disposing[i]);
        disposing.Clear();
    }

    void OnAdded(FunctionCubes.Cube c)
    {
        if (c == null || c.Kind != 7 || c.Data is not { SpawnNpcId: > 0 }) return;
        if (byId.ContainsKey(c.Id)) return;
        var e = new Entry
        {
            CubeId = c.Id,
            CellKey = c.CellKey,
            NpcId = c.Data.SpawnNpcId,
            Position = c.Position,
            Rotation = c.Rotation,
            Visible = false,
            Animation = "",
        };
        ApplyState(e, c, emit: false);
        entries.Add(e);
        byId[c.Id] = e;
        AnimalAdded?.Invoke(e);
    }

    void OnStateChanged(FunctionCubes.Cube c)
    {
        if (c == null || !byId.TryGetValue(c.Id, out var e)) return;
        ApplyState(e, c, emit: true);
    }

    void ApplyState(Entry e, FunctionCubes.Cube c, bool emit)
    {
        if (c.State is not (0 or 1 or 2)) return;
        bool visible = c.State is 1 or 2;
        string seq = c.Data?.Sequences[c.State] ?? "";
        string nextAnim = seq.Length > 0 ? seq : e.Animation;
        if (visible == e.Visible && string.Equals(nextAnim, e.Animation, StringComparison.Ordinal)) return;
        e.Visible = visible;
        e.Animation = nextAnim;
        if (emit) AnimalStateChanged?.Invoke(e);
    }

    void OnTurned(FunctionCubes.Cube c)
    {
        if (c == null || !byId.TryGetValue(c.Id, out var e)) return;
        e.Rotation = c.Rotation;
        AnimalTurned?.Invoke(e);
    }

    void OnRemoved(FunctionCubes.Cube c)
    {
        if (c == null || !byId.Remove(c.Id, out var e)) return;
        entries.Remove(e);
        AnimalRemoved?.Invoke(e);
    }
}
