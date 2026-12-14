using Ms2.Formats.Model;

namespace Ms2.Ui;

/// <summary>
/// PCBase::vfunc_68's ride (pcbase.cpp:1797-1817), which every PC runs, the remote ones too: when the hit report's entity is a
/// field marker's (WorldService::FindMarkerByEntity) and the same one as last frame, its Position property's change since
/// then carries the body. A change that is not upward joins the frame's move; an upward one puts the body there at once
/// (vfunc_19, no sweep). Any change sets bPushed. A different entity, or none, starts over (m_unk_ae0 / m_posAE8).
/// </summary>
public sealed class PlatformCarry
{
    string id;      // PCBase m_unk_ae0: the marker the last frame stood by
    Vec3 last;      // PCBase m_posAE8: that marker's position then (field units)

    /// <summary>One frame: <paramref name="change"/> is the marker's move since the last frame (field units, zero when none);
    /// true when it moved (bPushed).</summary>
    public bool Step(BreakableObjects markers, string hitMarker, out Vec3 change)
    {
        var marker = hitMarker != null ? markers?.Find(hitMarker) : null;
        change = default;
        bool pushed = false;
        if (marker != null && hitMarker == id)
        {
            change = marker.Position - last;
            pushed = change.X != 0 || change.Y != 0 || change.Z != 0;
        }
        if (marker != null) last = marker.Position;
        id = marker != null ? hitMarker : null;
        return pushed;
    }

    /// <summary>
    /// PCBase::FUN_14166ebf0 (@0x14166ebf0, pcbase.cpp:3656-3669), which StateHold::vfunc_3 runs for the own pc on a ridee's
    /// seat (stateholddata.cpp:228-229): the ridee's marker becomes this body's, with the marker's position now (its Position
    /// property), so the first frame off the seat carries only the marker's move from then on. A ridee on no marker, or on
    /// one no longer found, leaves this carry as it is.
    /// Deviation: the client's FindEntity looks up this pc's own m_unk_ae0 (:3664), not the ridee's, and reads that entity's
    /// Position: with no own marker it copies nothing, and with another marker the first frame off the seat moves by the
    /// gap between the two markers. Both are the same marker in the usual case; here the ridee's own marker is read.
    /// </summary>
    public void CopyFrom(PlatformCarry other, BreakableObjects markers)
    {
        if (other?.id == null) return;
        var marker = markers?.Find(other.id);
        if (marker == null) return;
        id = other.id;
        last = marker.Position;
    }

    /// <summary>
    /// PCBase::vfunc_121's anchor copy (pcbase.cpp:3373-3374): FUN_141678240 reads the ridee's m_unk_ae0 / m_posAE8 as they
    /// are, FUN_141678290 writes them to the rider, so the rider's first frame carries only the marker's move since the
    /// ridee's last one.
    /// </summary>
    public void Take(PlatformCarry other)
    {
        id = other.id;
        last = other.last;
    }

    /// <summary>m_unk_ae0: the marker the body stands by, null for none.</summary>
    public string Id => id;

    /// <summary>
    /// PCBase::FUN_141678290 (@0x141678290, pcbase.cpp:3453-3457), which a record's marker runs on a remote pc
    /// (CStateManager::FUN_1417dc4c0, statemanager.cpp:610-620): the marker becomes the body's, at
    /// <paramref name="position"/>, so the next frame carries only its move from then on.
    /// </summary>
    public void Anchor(string name, Vec3 position)
    {
        id = name;
        last = position;
    }

    /// <summary>
    /// The sender's side of the record's marker (MyPC::FUN_141524a80, mypc.cpp:2336-2351; Ridee, ridee.cpp:952-965): with a
    /// marker of its own that the field still finds (FindMarkerByName of the lowercased name), the record carries that name
    /// (m_str88) and the body's position less the marker's (m_pos78 = vfunc_18() - Position). False with none.
    /// </summary>
    public bool RecordMarker(BreakableObjects markers, Vec3 feet, out string name, out Vec3 offset)
    {
        var marker = id != null ? markers?.Find(id) : null;
        name = marker?.Name;
        offset = marker != null ? feet - marker.Position : default;
        return marker != null;
    }

    /// <summary>:1806: an upward change (z &gt; 0) is set at once; any other joins the controller's move.</summary>
    public static bool SetsAtOnce(Vec3 change) => change.Z > 0;
}
