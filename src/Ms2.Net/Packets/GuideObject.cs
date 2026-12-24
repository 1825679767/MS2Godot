using System.Numerics;
using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

/// <summary>The skill magic guide's tags (CSceneStateGame::OnGuideObject type 2, scenestategame.cpp:12288-12313): i64 tag id,
/// i32 skill, i16 level, u8 source level, u8 source index, then u8 count of (i64 sub tag, u8). Each tag is a
/// SkillTargetRecord::Init (skillrecord.cpp:68) whose motion is the source level, attack the source index and hit index (the
/// path row pick) the tag's byte.</summary>
public sealed record GuideMagic(long TagId, int SkillId, short Level, byte SrcLevel, byte SrcIndex, IReadOnlyList<(long Tag, byte Value)> Tags);

/// <summary>
/// Inbound GuideObject (RecvOp 0x6E, GMS2 0x70; CSceneStateGame::OnGuideObject @0x14172C170, scenestategame.cpp:12256-12358):
/// u8 mode, then
/// <list type="bullet">
/// <item>0, create (:12259-12315): u16 type, i32 guide id, i64 owner, vec3 position, vec3 direction; type 0 (the construction
/// guide) i64 (cast to int, the item), type 1 (fishing) nothing, type 2 (skill magic) <see cref="GuideMagic"/>;</item>
/// <item>1, remove (:12317-12334): i32 guide id, i64 owner;</item>
/// <item>2, sync (:12335-12345, CGuideObject::vfunc_129 @0x1410a1830): i32 guide id, u8 count, count x state record (its
/// first byte the state);</item>
/// <item>3, release the skill magic guide (:12346-12357): i32 guide id, i64 owner.</item>
/// </list>
/// The GMS2 client (@0x140c1ef70) reads an i32 start tick after the source index of type 2, and has no mode 3.
/// Null for a mode the client does not handle (the switch has no default). The records are read in the profile's layout, as
/// the UserSync records are.
/// </summary>
public abstract record GuideObjectMessage
{
    public sealed record Create(ushort Type, int GuideId, long OwnerUid, Vector3 Position, Vector3 Direction, int ItemId, GuideMagic Magic) : GuideObjectMessage;
    public sealed record Remove(int GuideId, long OwnerUid) : GuideObjectMessage;
    public sealed record Sync(int GuideId, IReadOnlyList<StateSync> Records) : GuideObjectMessage;
    public sealed record Release(int GuideId, long OwnerUid) : GuideObjectMessage;

    public const ushort TypeConstruction = 0, TypeFishing = 1, TypeSkillMagic = 2;

    public static GuideObjectMessage Read(ByteReader r, ProtocolProfile profile)
    {
        switch (r.ReadByte())
        {
            case 0:
            {
                ushort type = (ushort)r.ReadShort();
                int id = r.ReadInt();
                long owner = r.ReadLong();
                var pos = r.ReadVec3();
                var dir = r.ReadVec3();
                int item = 0;
                GuideMagic magic = null;
                if (type == TypeConstruction) item = (int)r.ReadLong();
                else if (type == TypeSkillMagic)
                {
                    long tag = r.ReadLong();
                    int skill = r.ReadInt();
                    short level = r.ReadShort();
                    byte srcLevel = r.ReadByte(), srcIndex = r.ReadByte();
                    if (profile.IsGms2) r.ReadInt();   // the start tick
                    int n = r.ReadByte();
                    var tags = new (long, byte)[n];
                    for (int i = 0; i < n; i++) tags[i] = (r.ReadLong(), r.ReadByte());
                    magic = new GuideMagic(tag, skill, level, srcLevel, srcIndex, tags);
                }
                r.ExpectEnd("GuideObject create");
                return new Create(type, id, owner, pos, dir, item, magic);
            }
            case 1:
            {
                var m = new Remove(r.ReadInt(), r.ReadLong());
                r.ExpectEnd("GuideObject remove");
                return m;
            }
            case 2:
            {
                int id = r.ReadInt();
                int n = r.ReadByte();
                var records = new List<StateSync>(n);
                for (int i = 0; i < n; i++) records.Add(profile.IsGms2 ? StateSync.ReadGms2(r) : StateSync.Read(r));
                r.ExpectEnd("GuideObject sync");
                return new Sync(id, records);
            }
            case 3:
            {
                var m = new Release(r.ReadInt(), r.ReadLong());
                r.ExpectEnd("GuideObject release");
                return m;
            }
            default:
                return null;
        }
    }
}

/// <summary>
/// Outbound GuideObjectSync (SendOp 0x35, same on GMS2; StatePcGuideObjectController::vfunc_0 @0x1417b7a00,
/// state.cpp:517-531): i16 kind (the guide's type), u8 count, per record the UserSync record and its client tick (the record's
/// own write, FUN_1408356c0), as <see cref="UserSyncOut"/> writes each (GMS2: its record layout, the client tick and the server
/// tick); FUN_140710590 then sends the packet.
/// </summary>
public sealed class GuideObjectSyncOut : IProfileOutPacket
{
    public short Kind;
    public List<(StateSync Record, int Tick)> Records = new();
    public Outbound Op => Outbound.GuideObjectSync;
    public void Write(ByteWriter w) => Write(w, ProtocolProfile.Kms2525);
    public void Write(ByteWriter w, ProtocolProfile profile)
    {
        w.WriteShort(Kind);
        w.WriteByte((byte)Records.Count);
        foreach (var (rec, tick) in Records)
        {
            if (profile.IsGms2) { rec.WriteGms2(w); w.WriteInt(tick); w.WriteInt(rec.Gms2ServerTick ?? tick); }
            else { rec.Write(w); w.WriteInt(tick); }
        }
    }

    public static GuideObjectSyncOut Read(ByteReader r, ProtocolProfile profile)
    {
        var p = new GuideObjectSyncOut { Kind = r.ReadShort() };
        int n = r.ReadByte();
        for (int i = 0; i < n; i++)
        {
            if (!profile.IsGms2) { p.Records.Add((StateSync.Read(r), r.ReadInt())); continue; }
            var rec = StateSync.ReadGms2(r);
            int tick = r.ReadInt();
            rec.Gms2ServerTick = r.ReadInt();
            p.Records.Add((rec, tick));
        }
        r.ExpectEnd("GuideObjectSync");
        return p;
    }
}

/// <summary>Outbound RequestMoveField (KMS2 0x6C, GMS2 0x6D) modes 3, 4 and 5: MyPC::SendRequestMoveFieldMode3 (@0x14152a040),
/// Mode4 (@0x141529d90, the decor planner) and Mode5 (@0x141529e90, the blueprint designer), mypc.cpp:3098-3140: Encode1(mode)
/// and nothing else, after the client's own refusals (<see cref="Ms2.Ui.HomeMenuHost"/> checks them).</summary>
public sealed record RequestMoveFieldMode(byte Mode) : IOutPacket
{
    public const byte Return = 3, DecorPlanner = 4, BlueprintDesigner = 5;
    public Outbound Op => Outbound.RequestMoveField;
    public void Write(ByteWriter w) => w.WriteByte(Mode);
}

/// <summary>
/// Inbound ResponseCube modes 0 and 1, CSceneStateGame::OnResponseCube (scenestategame.cpp:9885-9915): mode 0 i32 pc id, i32
/// the craft mode (Unk_PCCubeCraft::SetMode, cubecraft_2.cpp:693: the pc's cube craft takes it and rebuilds its guides); mode 1
/// i32 pc id, CubeItemInfo (Unk_PCCubeCraft::SetCurrentItem, :708). Both act only on a pc in cube mode with a craft. Null for any
/// other mode.
/// </summary>
public sealed record ResponseCubeCraft(byte Mode, int PcId, int CraftMode, CubeItemInfo Item)
{
    public const byte ModeSetMode = 0, ModeSetItem = 1;

    public static ResponseCubeCraft Read(ByteReader r)
    {
        byte mode = r.ReadByte();
        if (mode == ModeSetMode) return new ResponseCubeCraft(mode, r.ReadInt(), r.ReadInt(), null);
        if (mode == ModeSetItem) return new ResponseCubeCraft(mode, r.ReadInt(), 0, CubeItemInfo.Read(r));
        return null;
    }
}
