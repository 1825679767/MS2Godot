using Maple2.PacketLib.Tools;

namespace Ms2.Net.Packets;

/// <summary>
/// The tail of a state 71 (0x47) sync record: StateSyncObjectWeddingEmotion (commonfiles/statesyncobject.cpp:346-357) as
/// StateWeddingEmotionData::vfunc_2 (@0x140ac65d0, stateweddingemotiondata.cpp:81-98) reads it back: whether the
/// wedding-emotion table row plays (m_b18), whether it loops (m_b2c) and for how long (m_n30, the record's seconds * 1000),
/// the row's code (m_n28) and the held-item keep flag (m_b2d). Written by <see cref="StateSync.WeddingEmotionTail"/>.
/// </summary>
public readonly record struct WeddingEmotionSyncTail(bool UseTable, bool Loop, int DurationMs, int Code, bool KeepHeldItem)
{
    /// <summary>The fields of a state 71 tail; false (all zero, StateWeddingEmotionData's constructor) when the tail is too
    /// short.</summary>
    public static bool TryRead(byte[] tail, out WeddingEmotionSyncTail t)
    {
        t = default;
        if (tail == null || tail.Length < 2) return false;
        bool useTable = tail[0] != 0, loop = tail[1] != 0;
        int need = 2 + (loop ? 4 : 0) + (useTable ? 5 : 0);
        if (tail.Length < need) return false;
        var r = new ByteReader(tail);
        r.ReadBool();
        r.ReadBool();
        int durationMs = loop ? r.ReadInt() * 1000 : 0;
        int code = 0;
        bool keep = false;
        if (useTable) { code = r.ReadInt(); keep = r.ReadBool(); }
        t = new WeddingEmotionSyncTail(useTable, loop, durationMs, code, keep);
        return true;
    }
}
