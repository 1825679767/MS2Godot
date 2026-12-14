using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

/// <summary>
/// Outbound Ugd (SendOp 0xAE; GMS2 0xB0) from the game maker console, UIGameMakerMainDialog OnPlay/OnExecute: i16 0x1e, then the
/// Lua text as the narrow string the client writes (COutPacket::WriteString, packet.h:68, @0x14020b090): a u16 BYTE length and the
/// bytes. The client reads a file's raw bytes (UTF-8 text stays UTF-8) and sends them unchanged. The Maple2 string writer is not
/// used: it writes a character count and one byte per character, which breaks every non-ASCII script (the Maple2 reader takes
/// a byte length and decodes UTF-8). A script longer than 65535 bytes does not fit the length: the console refuses it before.
/// </summary>
public sealed record UgdScriptRequest(byte[] Script) : IOutPacket
{
    public const short ScriptCommand = 0x1e;

    /// <summary>A typed line: its UTF-8 bytes.</summary>
    public UgdScriptRequest(string text) : this(System.Text.Encoding.UTF8.GetBytes(text ?? "")) { }

    public Outbound Op => Outbound.Ugd;

    public void Write(ByteWriter w)
    {
        var script = Script ?? Array.Empty<byte>();
        if (script.Length > ushort.MaxValue) throw new InvalidOperationException("an Ugd script is at most 65535 bytes");
        w.WriteShort(ScriptCommand);
        w.WriteShort((short)(ushort)script.Length);
        w.WriteBytes(script);
    }
}

/// <summary>
/// Outbound HomeAction sub command 0xE, UIUgcPvpControlDialog::OnStart (uiugcpvpcontroldialog.cpp:109): u8 0xe, u8 1, six u8
/// the dialog's flags (in the order the movie's setData got them), sent before the dialog closes.
/// </summary>
public sealed record HomeActionPvpControlRequest(byte Flag0, byte Flag1, byte Flag2, byte Flag3, byte Flag4, byte Flag5) : IOutPacket
{
    public const byte Mode = 0xe;
    public Outbound Op => Outbound.HomeAction;
    public void Write(ByteWriter w)
    {
        w.WriteByte(Mode); w.WriteByte(1);
        w.WriteByte(Flag0); w.WriteByte(Flag1); w.WriteByte(Flag2); w.WriteByte(Flag3); w.WriteByte(Flag4); w.WriteByte(Flag5);
    }
}

/// <summary>
/// The sub commands of Ugd (SendOp 0xAE; GMS2 0xB0) after the script's 0x1e. Our Design Lab design, not retail: the stock client sends
/// none of them. The server answers each with an inbound Ugd (0x11D) that starts with the same sub.
/// </summary>
public static class UgdSub
{
    public const short List = 0x20;
    public const short Save = 0x21;
    public const short Load = 0x22;
    public const short Start = 0x23;
    public const short Stop = 0x24;
    public const short Rename = 0x25;
    public const short Delete = 0x26;
}

/// <summary>Outbound Ugd 0x20: the account's projects (no body).</summary>
public sealed record UgdListRequest : IOutPacket
{
    public Outbound Op => Outbound.Ugd;
    public void Write(ByteWriter w) => w.WriteShort(UgdSub.List);
}

/// <summary>
/// Outbound Ugd 0x21: i64 the project id (0: a new project), the name as a unicode string (empty: keep the name), a bool for a script,
/// then the script as the 0x1e request carries it (u16 byte length + UTF-8) when there is one. No script: the room's own is saved.
/// </summary>
public sealed record UgdSaveRequest(long Id, string Name, byte[] Script = null) : IOutPacket
{
    public Outbound Op => Outbound.Ugd;

    public void Write(ByteWriter w)
    {
        if (Script != null && Script.Length > ushort.MaxValue) throw new InvalidOperationException("an Ugd script is at most 65535 bytes");
        w.WriteShort(UgdSub.Save);
        w.WriteLong(Id);
        w.WriteUnicodeString(Name ?? "");
        w.WriteBool(Script != null);
        if (Script == null) return;
        w.WriteShort((short)(ushort)Script.Length);
        w.WriteBytes(Script);
    }
}

/// <summary>Outbound Ugd 0x22: i64 the project id to put in the room.</summary>
public sealed record UgdLoadRequest(long Id) : IOutPacket
{
    public Outbound Op => Outbound.Ugd;
    public void Write(ByteWriter w) { w.WriteShort(UgdSub.Load); w.WriteLong(Id); }
}

/// <summary>Outbound Ugd 0x23: run the held project's script (no body).</summary>
public sealed record UgdStartRequest : IOutPacket
{
    public Outbound Op => Outbound.Ugd;
    public void Write(ByteWriter w) => w.WriteShort(UgdSub.Start);
}

/// <summary>Outbound Ugd 0x24: end the running script (no body).</summary>
public sealed record UgdStopRequest : IOutPacket
{
    public Outbound Op => Outbound.Ugd;
    public void Write(ByteWriter w) => w.WriteShort(UgdSub.Stop);
}

/// <summary>Outbound Ugd 0x25: i64 the project id, the new name as a unicode string.</summary>
public sealed record UgdRenameRequest(long Id, string Name) : IOutPacket
{
    public Outbound Op => Outbound.Ugd;
    public void Write(ByteWriter w) { w.WriteShort(UgdSub.Rename); w.WriteLong(Id); w.WriteUnicodeString(Name ?? ""); }
}

/// <summary>Outbound Ugd 0x26: i64 the project id to delete.</summary>
public sealed record UgdDeleteRequest(long Id) : IOutPacket
{
    public Outbound Op => Outbound.Ugd;
    public void Write(ByteWriter w) { w.WriteShort(UgdSub.Delete); w.WriteLong(Id); }
}

/// <summary>The result byte of an inbound Ugd project answer (the server's DesignLabProjects.Code).</summary>
public enum UgdCode : byte
{
    Ok = 0,
    Name = 1,
    Script = 2,
    Cubes = 3,
    Full = 4,
    NotFound = 5,
    Failed = 6,
    NotYourLab = 7,
    NoProject = 8,
    ScriptError = 9,
    TooSoon = 10,
}

/// <summary>One project of the list answer.</summary>
public sealed record UgdProjectInfo(long Id, string Name, int Cubes, int ScriptBytes, int Version, long LastModified);

/// <summary>
/// Inbound Ugd (RecvOp 0x11D; GMS2 0x11F), our Design Lab answer: i16 the request's sub, u8 the result code, and the rest only on Ok.
/// List: i32 count, each (i64 id, unicode name, i32 cubes, i32 script bytes, i32 version, i64 saved as unix seconds), i64 the held
/// project id (0: none), bool the script runs. Save and Load: i64 id, i32 version. Start and Stop: bool the script runs. Rename and
/// Delete: i64 id. A sub of another number is read as no body.
/// </summary>
public sealed record UgdReply(short Sub, byte Code, IReadOnlyList<UgdProjectInfo> Projects, long HeldId, bool Running, long Id, int Version)
{
    /// <summary>The most projects an answer lists: the server holds five, so a larger count is a broken packet.</summary>
    public const int MaxProjects = 64;

    public bool Ok => Code == (byte)UgdCode.Ok;

    public static UgdReply Read(ByteReader r)
    {
        short sub = r.ReadShort();
        byte code = r.ReadByte();
        var none = Array.Empty<UgdProjectInfo>();
        var m = new UgdReply(sub, code, none, 0, false, 0, 0);
        if (code == (byte)UgdCode.Ok)
        {
            switch (sub)
            {
                case UgdSub.List:
                {
                    int n = r.ReadInt();
                    if (n < 0 || n > MaxProjects) throw new PacketLayoutException($"Ugd list of {n} projects");
                    var list = new UgdProjectInfo[n];
                    for (int i = 0; i < n; i++)
                        list[i] = new UgdProjectInfo(r.ReadLong(), r.ReadUnicodeString(), r.ReadInt(), r.ReadInt(), r.ReadInt(), r.ReadLong());
                    m = m with { Projects = list, HeldId = r.ReadLong(), Running = r.ReadBool() };
                    break;
                }
                case UgdSub.Save:
                case UgdSub.Load:
                    m = m with { Id = r.ReadLong(), Version = r.ReadInt() };
                    break;
                case UgdSub.Start:
                case UgdSub.Stop:
                    m = m with { Running = r.ReadBool() };
                    break;
                case UgdSub.Rename:
                case UgdSub.Delete:
                    m = m with { Id = r.ReadLong() };
                    break;
                default:
                    return m;
            }
        }
        r.ExpectEnd($"Ugd sub {sub}");
        return m;
    }

    public override string ToString() => $"Ugd sub 0x{Sub:x2} code {Code} id {Id} held {HeldId} running {Running} projects {Projects.Count}";
}
