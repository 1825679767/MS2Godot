using Ms2.Formats.World;

namespace Ms2.Ui;

/// <summary>
/// Tracks animated/KFM function cubes (<c>MS2FunctionCubeKFM</c> and actor-preset cubes, excluding FittingDoll
/// <c>ControlType == 3 &amp;&amp; UiFunction == 2</c> and InstallNPC <c>0xb</c>; cubemapinformationservice_3.cpp:2619-2665,
/// functioncubeobject.cpp:640-715).
/// Stores active cubes in a flat list so <see cref="Tick"/> advances every animated cube with 0 bytes allocated per frame.
/// </summary>
public sealed class AnimatedFunctionCubeTracker : IDisposable
{
    public sealed class Entry
    {
        public string CubeId;
        public int CellKey;
        public int State;
        public string Sequence = "";
        public string Sound = "";
        public float Elapsed;
        public float SequenceDuration;
        public bool IsTransition;
        public bool NeedsPlay;
    }

    readonly FunctionCubes cubes;
    readonly List<Entry> entries = new();
    readonly Dictionary<string, Entry> byId = new(StringComparer.Ordinal);
    readonly Dictionary<int, Entry> byCell = new();

    public Action<Entry> EntryAdded, EntryRemoved, SequenceChanged;
    /// <summary>An entry was added or removed (the host processes only while there is one).</summary>
    public Action CountChanged;

    public AnimatedFunctionCubeTracker(FunctionCubes cubes)
    {
        this.cubes = cubes;
        if (cubes != null)
        {
            cubes.Added += OnAdded;
            cubes.Removed += OnRemoved;
            cubes.StateChanged += OnStateChanged;
            foreach (var c in cubes.All) OnAdded(c);
        }
    }

    public void Dispose()
    {
        if (cubes == null) return;
        cubes.Added -= OnAdded;
        cubes.Removed -= OnRemoved;
        cubes.StateChanged -= OnStateChanged;
        entries.Clear();
        byId.Clear();
        byCell.Clear();
    }

    public int Count => entries.Count;
    public IReadOnlyList<Entry> All => entries;
    public Entry FindByCell(int cellKey) => byCell.TryGetValue(cellKey, out var e) ? e : null;
    public Entry FindById(string cubeId) => cubeId != null && byId.TryGetValue(cubeId, out var e) ? e : null;

    /// <summary>
    /// Whether a function cube uses the animated KFM path (<c>MS2FunctionCubeKFM</c>, cubemapinformationservice_3.cpp:2640):
    /// excludes FittingDoll (UiFunction 2), Breeding (ControlType 7, whose CBreedingCubeObject::vfunc_10 drives m_entPet,
    /// functioncubeobject.cpp:1592-1632), and InstallNPC (ControlType 0xb).
    /// </summary>
    public static bool IsAnimatedFunctionCube(ObjectData.FunctionCube cube) =>
        cube is { Enabled: true, UseKfm: not 0 }
        && !(cube.ControlType == 3 && cube.UiFunction == 2)
        && cube.ControlType != 7
        && cube.ControlType != 0xb;

    void OnAdded(FunctionCubes.Cube c)
    {
        if (c == null || !IsAnimatedFunctionCube(c.Data)) return;
        if (byId.ContainsKey(c.Id)) return;
        var e = new Entry
        {
            CubeId = c.Id,
            CellKey = c.CellKey,
            State = c.State,
            Sequence = c.Sequence ?? "",
            Sound = c.Sound ?? "",
            Elapsed = 0f,
            IsTransition = c.State is 3 or 4 or 5,
            NeedsPlay = !string.IsNullOrEmpty(c.Sequence),
        };
        entries.Add(e);
        byId[c.Id] = e;
        byCell[c.CellKey] = e;
        EntryAdded?.Invoke(e);
        CountChanged?.Invoke();
    }

    void OnRemoved(FunctionCubes.Cube c)
    {
        if (c == null || !byId.Remove(c.Id, out var e)) return;
        byCell.Remove(c.CellKey);
        entries.Remove(e);
        EntryRemoved?.Invoke(e);
        CountChanged?.Invoke();
    }

    void OnStateChanged(FunctionCubes.Cube c)
    {
        if (c == null || !byId.TryGetValue(c.Id, out var e)) return;
        SyncEntry(e, c);
    }

    void SyncEntry(Entry e, FunctionCubes.Cube c)
    {
        e.State = c.State;
        e.Sequence = c.Sequence ?? "";
        e.Sound = c.Sound ?? "";
        e.Elapsed = 0f;
        e.SequenceDuration = 0f;   // the new state's sequence sets its own length when it plays
        e.IsTransition = c.State is 3 or 4 or 5;
        e.NeedsPlay = !string.IsNullOrEmpty(e.Sequence);
        SequenceChanged?.Invoke(e);
    }

    /// <summary>EndOfSequence (functioncubeobject.cpp:742-758) now: a move state goes to its still state. A cube the
    /// cubes no longer hold stops being a move here.</summary>
    public void Complete(Entry e)
    {
        if (e == null || !e.IsTransition) return;
        if (cubes == null || !cubes.CompleteMoveSequence(e.CubeId)) e.IsTransition = false;
    }

    /// <summary>
    /// Advances all animated function cubes in place with 0 bytes allocated per frame.
    /// Any move state (3/4/5) whose <see cref="Entry.SequenceDuration"/> elapsed calls
    /// <see cref="FunctionCubes.CompleteMoveSequence"/> to transition to its still state (0/1/2).
    /// </summary>
    public void Tick(float dt)
    {
        if (dt <= 0f) return;
        for (int i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            if (!e.IsTransition || e.SequenceDuration <= 0f) continue;
            e.Elapsed += dt;
            if (e.Elapsed >= e.SequenceDuration) Complete(e);
        }
    }
}
