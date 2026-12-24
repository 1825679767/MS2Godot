// Outbound FunctionCube (SendOp 0x2E, commonfiles/opcodes.h:351).
using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

/// <summary>
/// CFunctionCubeObject::vfunc_8 (@0x1412265d0, functioncubeobject.cpp:608-621), a kind 3 or 9 cube taken into use by the
/// action key: FunctionCube u8 5, i32 1, then the one use record FUN_1401fc610 (@0x1401fc610,
/// packetpayloadserializers.cpp:825-829) writes: unicode id, u8 (the record's count, 1).
/// <para>GMS2: the use is mode 4 (the GMS2 server's numbers are one lower from the use on, as in
/// <see cref="FunctionCubeReply.KindOf"/>) with no count: unicode id, u8, as the upstream Maple2 server's FunctionCubeHandler
/// reads it; all 595 recorded GMS2 requests have that shape.</para>
/// </summary>
public sealed record FunctionCubeUseRequest(string CubeId) : IProfileOutPacket
{
    public Outbound Op => Outbound.FunctionCube;

    public void Write(ByteWriter w) => Write(w, ProtocolProfile.Kms2525);

    public void Write(ByteWriter w, ProtocolProfile profile)
    {
        if (profile.IsGms2)
        {
            w.WriteByte(4);
        }
        else
        {
            w.WriteByte(5);
            w.WriteInt(1);
        }
        w.WriteUnicodeString(CubeId ?? "");
        w.WriteByte(1);
    }
}

/// <summary>
/// UIObjectStoreDialog::vfunc_67 (@0x141a72860, uiobjectstoredialog.cpp:122-136), the object store window closed:
/// FunctionCube u8 7, then the store key (the cube id) as a unicode string (WriteUnicodeStringA).
/// <para>GMS2: the same close is mode 6 (GMS2 UIObjectStoreDialog close @0x140e00380 writes 0x2E, then u8 6 at
/// 0x140e003d0, then the key at +0x188), one lower as the use is. Neither server reads it.</para>
/// </summary>
public sealed record FunctionCubeStoreCloseRequest(string Key) : IProfileOutPacket
{
    public Outbound Op => Outbound.FunctionCube;

    public void Write(ByteWriter w) => Write(w, ProtocolProfile.Kms2525);

    public void Write(ByteWriter w, ProtocolProfile profile)
    {
        w.WriteByte((byte)(profile.IsGms2 ? 6 : 7));
        w.WriteUnicodeString(Key ?? "");
    }
}

/// <summary>
/// StateHomemade (actor state 0x37, statehomemade.cpp) for the own pc: KMS start sends SendFunctionCubeMode4
/// (@0x140ca53b0, :350-362), u8 4, i32 count and one use record (unicode id, u8 count 1, FUN_1401fc610) per homemade
/// cube in reach; KMS end sends SendFunctionCubeMode5 (@0x140ca54f0, :367-386) with the same records for cubes still
/// usable (FUN_141229000(0)).
/// <para>GMS2 StateHomemade::vfunc_4 (0x1406b89e0-0x1406b8cc3) sends zero packets on enter; StateHomemade::vfunc_3
/// (0x1406b8e00-0x1406b915e, 0x1406b9061-0x1406b90ab) sends one single-cube mode 4 packet per cube at cast completion:
/// u8 4 and one record (0x1401fcb70: unicode id, u8 1), no count (<see cref="SendBegin"/> / <see cref="SendEnd"/>).
/// StateNurturing (0x14059af10, 0x14059b490) does the same for the nests.</para>
/// </summary>
public sealed record FunctionCubeHomemadeRequest(byte Mode, IReadOnlyList<string> CubeIds) : IOutPacket
{
    public const byte Begin = 4, End = 5;

    public Outbound Op => Outbound.FunctionCube;

    /// <summary>Sends StateHomemade's begin request for <paramref name="cubeIds"/> in the profile's wire shape:
    /// one batched mode 4 packet on KMS; nothing on GMS2 (GMS2 StateHomemade::vfunc_4 sends zero packets).</summary>
    public static void SendBegin(IReadOnlyList<string> cubeIds, ProtocolProfile profile, Action<IOutPacket> send)
    {
        if (send == null || profile.IsGms2 || cubeIds == null || cubeIds.Count == 0) return;
        send(new FunctionCubeHomemadeRequest(Begin, new List<string>(cubeIds)));
    }

    /// <summary>Sends StateHomemade's end request for <paramref name="cubeIds"/> in the profile's wire shape:
    /// one batched mode 5 packet on KMS; one single-cube mode 4 packet per cube on GMS2 (0x1406b9061-0x1406b90ab).</summary>
    public static void SendEnd(IReadOnlyList<string> cubeIds, ProtocolProfile profile, Action<IOutPacket> send)
    {
        if (send == null || cubeIds == null) return;
        if (profile.IsGms2)
        {
            for (int i = 0; i < cubeIds.Count; i++)
                send(new FunctionCubeUseRequest(cubeIds[i]));
            return;
        }
        send(new FunctionCubeHomemadeRequest(End, new List<string>(cubeIds)));
    }

    public void Write(ByteWriter w)
    {
        w.WriteByte(Mode);
        w.WriteInt(CubeIds?.Count ?? 0);
        if (CubeIds == null) return;
        foreach (string id in CubeIds)
        {
            w.WriteUnicodeString(id ?? "");
            w.WriteByte(1);
        }
    }

    public bool Equals(FunctionCubeHomemadeRequest other) =>
        other != null && Mode == other.Mode && (CubeIds ?? []).SequenceEqual(other.CubeIds ?? []);

    public override int GetHashCode() => HashCode.Combine(Mode, CubeIds?.Count ?? 0);
}

/// <summary>
/// UITriggerEditorDialog::vfunc_67 (@0x141b2a0f0, uitriggereditordialog.cpp:191-199), the trigger editor closed: FunctionCube
/// u8 7, then the edited cube's id as a unicode string (WriteUnicodeStringA). The KMS server reads it as the cube's release.
/// <para>GMS2: mode 6, one lower as the use and the object store's close are; inferred from that shift, not verified on
/// GMS2.</para>
/// </summary>
public sealed record FunctionCubeTriggerEditorCloseRequest(string CubeId) : IProfileOutPacket
{
    public Outbound Op => Outbound.FunctionCube;

    public void Write(ByteWriter w) => Write(w, ProtocolProfile.Kms2525);

    public void Write(ByteWriter w, ProtocolProfile profile)
    {
        w.WriteByte((byte)(profile.IsGms2 ? 6 : 7));
        w.WriteUnicodeString(CubeId ?? "");
    }
}
