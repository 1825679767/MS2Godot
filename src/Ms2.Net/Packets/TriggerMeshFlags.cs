using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

/// <summary>
/// What a mesh record's second byte (<see cref="TriggerObjectEvent.Flag"/>) means on this connection. The original's is the
/// mesh's own animation: TriggerObjectMesh::vfunc_2 starts (1) or stops (0) every controller under the entity at each record
/// (triggeractioncli.cpp:643-686, FUN_141545250), and its server sends 0 until the field's script runs set_mesh_animation. The
/// community servers send the map's MinimapInVisible there, which says nothing about animation: read as the original's it
/// would stop water and neon that must run. Two things tell them apart:
/// <list type="bullet">
/// <item>A server that offers the seamless channel switch sends the original's flag (docs/server-extensions.md, bit 7): the byte
/// counts from the first record on, on every map.</item>
/// <item>Any other server is judged by its records: one that sends the map's value never sends another one, so the first record
/// that differs from the entity's MinimapInVisible shows that the byte is the real flag. Until then no mesh is stopped.</item>
/// </list>
/// </summary>
public sealed class TriggerMeshFlags
{
    bool told, heard;

    /// <summary>The byte is the original's animation flag.</summary>
    public bool Animates => told || heard;

    /// <summary>The server the next records come from, by what its hello offered (ClientSession.Offered; empty on a stock server).
    /// What the records showed is kept: the servers of one login send the same thing.</summary>
    public void From(ExtensionSet offered) => told = offered.Has(ServerExtension.SeamlessChannel);

    /// <summary>One mesh record: true when it is the one that shows the byte to be the animation flag.</summary>
    /// <param name="mapValue">the entity's MinimapInVisible</param>
    public bool Heard(bool mapValue, byte flag)
    {
        if (Animates || (flag != 0) == mapValue) return false;
        return heard = true;
    }

    /// <summary>Another login: its server may be another kind.</summary>
    public void Clear() => told = heard = false;
}
