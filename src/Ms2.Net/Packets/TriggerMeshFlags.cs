namespace Ms2.Net.Packets;

/// <summary>
/// What a mesh record's second byte (<see cref="TriggerObjectEvent.Flag"/>) means on this connection. The original's is the
/// mesh's own animation: TriggerObjectMesh::vfunc_2 starts (1) or stops (0) every controller under the entity at each record
/// (triggeractioncli.cpp:643-686, FUN_141545250), and its server sends 0 until the field's script runs set_mesh_animation. The
/// community servers send the map's MinimapInVisible there, which says nothing about animation: read as the original's it
/// would stop water and neon that must run. The two are told apart by the records themselves: a server that sends the map's
/// value never sends another one, so the first record that differs from the entity's MinimapInVisible shows that the byte
/// is the real flag. Until then no mesh is stopped.
/// </summary>
public sealed class TriggerMeshFlags
{
    /// <summary>A record showed that the byte is the original's animation flag.</summary>
    public bool Animates { get; private set; }

    /// <summary>One mesh record: true when it is the one that shows the byte to be the animation flag.</summary>
    /// <param name="mapValue">the entity's MinimapInVisible</param>
    public bool Heard(bool mapValue, byte flag)
    {
        if (Animates || (flag != 0) == mapValue) return false;
        return Animates = true;
    }

    /// <summary>Another connection: its server may be another kind.</summary>
    public void Clear() => Animates = false;
}
