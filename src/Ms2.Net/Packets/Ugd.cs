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
    public const short Publish = 0x27;
    public const short Browse = 0x28;
    public const short Play = 0x29;
    public const short Rate = 0x2A;
    public const short Report = 0x2B;
    public const short Withdraw = 0x2C;
    public const short Hide = 0x2D;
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

/// <summary>
/// Outbound Ugd 0x27: i64 the own project id to publish, the description as a unicode string (empty: none). The server takes 0-200
/// characters on one line and one publish per account every 10 minutes.
/// </summary>
public sealed record UgdPublishRequest(long ProjectId, string Description) : IOutPacket
{
    public Outbound Op => Outbound.Ugd;
    public void Write(ByteWriter w) { w.WriteShort(UgdSub.Publish); w.WriteLong(ProjectId); w.WriteUnicodeString(Description ?? ""); }
}

/// <summary>The sort byte of a browse request; the server lists an unknown one as Newest.</summary>
public enum UgdBrowseSort : byte
{
    Newest = 0,
    TopRated = 1,
    Friends = 2,
    Mine = 3,
}

/// <summary>Outbound Ugd 0x28: u8 the sort, i32 the page from 0, the name search as a unicode string (empty: all, at most 30).</summary>
public sealed record UgdBrowseRequest(UgdBrowseSort Sort, int Page, string Search) : IOutPacket
{
    public Outbound Op => Outbound.Ugd;
    public void Write(ByteWriter w) { w.WriteShort(UgdSub.Browse); w.WriteByte((byte)Sort); w.WriteInt(Page); w.WriteUnicodeString(Search ?? ""); }
}

/// <summary>Outbound Ugd 0x29: i64 the published entry to load into the room and play.</summary>
public sealed record UgdPlayRequest(long Id) : IOutPacket
{
    public Outbound Op => Outbound.Ugd;
    public void Write(ByteWriter w) { w.WriteShort(UgdSub.Play); w.WriteLong(Id); }
}

/// <summary>Outbound Ugd 0x2A: i64 the published entry, u8 the score 1-5.</summary>
public sealed record UgdRateRequest(long Id, byte Score) : IOutPacket
{
    public Outbound Op => Outbound.Ugd;
    public void Write(ByteWriter w) { w.WriteShort(UgdSub.Rate); w.WriteLong(Id); w.WriteByte(Score); }
}

/// <summary>The reason byte of a report.</summary>
public enum UgdReportReason : byte
{
    Offensive = 1,
    Copied = 2,
    Broken = 3,
    Spam = 4,
    Other = 5,
}

/// <summary>Outbound Ugd 0x2B: i64 the published entry, u8 the reason 1-5.</summary>
public sealed record UgdReportRequest(long Id, UgdReportReason Reason) : IOutPacket
{
    public Outbound Op => Outbound.Ugd;
    public void Write(ByteWriter w) { w.WriteShort(UgdSub.Report); w.WriteLong(Id); w.WriteByte((byte)Reason); }
}

/// <summary>Outbound Ugd 0x2C: i64 the own published entry to take down.</summary>
public sealed record UgdWithdrawRequest(long Id) : IOutPacket
{
    public Outbound Op => Outbound.Ugd;
    public void Write(ByteWriter w) { w.WriteShort(UgdSub.Withdraw); w.WriteLong(Id); }
}

/// <summary>Outbound Ugd 0x2D, a GM's: i64 the published entry, bool hide (false: unhide).</summary>
public sealed record UgdHideRequest(long Id, bool Hide) : IOutPacket
{
    public Outbound Op => Outbound.Ugd;
    public void Write(ByteWriter w) { w.WriteShort(UgdSub.Hide); w.WriteLong(Id); w.WriteBool(Hide); }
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
    /// <summary>Another publish of the account came less than 10 minutes ago.</summary>
    TooOften = 11,
    /// <summary>The description is over 200 characters or not one line.</summary>
    Description = 12,
    /// <summary>A rating before this character cleared this version.</summary>
    NotCleared = 13,
    AlreadyRated = 14,
    /// <summary>A score outside 1-5.</summary>
    Score = 15,
    /// <summary>A rating or report of the own entry.</summary>
    OwnEntry = 16,
    AlreadyReported = 17,
    /// <summary>A report reason outside 1-5.</summary>
    Reason = 18,
    /// <summary>The entry is hidden (by reports or a GM): it can't be played or withdrawn.</summary>
    Hidden = 19,
    NotGm = 20,
    /// <summary>A save while the room holds another account's published project (it is played, not copied).</summary>
    PublishedHeld = 21,
    /// <summary>A browse search over 30 characters.</summary>
    Search = 22,
}

/// <summary>One published entry of a browse answer. Average100 is the rating average x100 (0: no rating); Published is unix seconds.</summary>
public sealed record UgdPublishedEntry(long Id, int Version, string Name, string Description, string Author, int Cubes, int ScriptBytes,
    int RatingCount, short Average100, int Clears, long Published, bool Hidden, bool ClearedByMe, byte MyScore);

/// <summary>One project of the list answer.</summary>
public sealed record UgdProjectInfo(long Id, string Name, int Cubes, int ScriptBytes, int Version, long LastModified);

/// <summary>
/// Inbound Ugd (RecvOp 0x11D; GMS2 0x11F), our Design Lab answer: i16 the request's sub, u8 the result code, and the rest only on Ok.
/// List: i32 count, each (i64 id, unicode name, i32 cubes, i32 script bytes, i32 version, i64 saved as unix seconds), i64 the held
/// project id (0: none), bool the script runs. Save and Load: i64 id, i32 version. Start and Stop: bool the script runs. Rename and
/// Delete: i64 id. A sub of another number is read as no body.
/// The published subs: Publish and Play: i64 id, i32 version. Browse: u8 the sort listed, i32 the page (clamped), i32 the total, i32 the
/// count, each entry as UgdPublishedEntry in its field order. Rate: i64 id, i32 rating count, i16 average x100. Report and Withdraw:
/// i64 id. Hide: i64 id, bool hidden. Their bodies are read with a length check: a short body, a body after a refusal or bytes left
/// over set Malformed (the answer then carries only its sub and code) and never throw, so a broken answer leaves the dialog as it was.
/// </summary>
public sealed record UgdReply(short Sub, byte Code, IReadOnlyList<UgdProjectInfo> Projects, long HeldId, bool Running, long Id, int Version)
{
    /// <summary>The most projects an answer lists: the server holds five, so a larger count is a broken packet.</summary>
    public const int MaxProjects = 64;

    /// <summary>The most entries a browse answer lists: the server pages by 10.</summary>
    public const int MaxEntries = 64;

    public bool Ok => Code == (byte)UgdCode.Ok;
    public IReadOnlyList<UgdPublishedEntry> Entries { get; init; } = Array.Empty<UgdPublishedEntry>();
    public UgdBrowseSort Sort { get; init; }
    public int Page { get; init; }
    public int Total { get; init; }
    public int RatingCount { get; init; }
    public short Average100 { get; init; }
    public bool Hidden { get; init; }
    /// <summary>A published sub's body was short, unexpected or left bytes over; only Sub and Code are kept.</summary>
    public bool Malformed { get; init; }

    static bool IsPublishedSub(short sub) => sub >= UgdSub.Publish && sub <= UgdSub.Hide;

    public static UgdReply Read(ByteReader r)
    {
        short sub = r.ReadShort();
        byte code = r.ReadByte();
        var none = Array.Empty<UgdProjectInfo>();
        var m = new UgdReply(sub, code, none, 0, false, 0, 0);
        if (IsPublishedSub(sub))
            return ReadPublished(r, m) ?? m with { Malformed = true };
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

    /// <summary>A published sub's answer, or null when its body does not fit (see the summary).</summary>
    static UgdReply ReadPublished(ByteReader r, UgdReply m)
    {
        if (!m.Ok) return r.Available == 0 ? m : null;
        switch (m.Sub)
        {
            case UgdSub.Publish:
            case UgdSub.Play:
                if (r.Available != 12) return null;
                return m with { Id = r.ReadLong(), Version = r.ReadInt() };
            case UgdSub.Rate:
                if (r.Available != 14) return null;
                return m with { Id = r.ReadLong(), RatingCount = r.ReadInt(), Average100 = r.ReadShort() };
            case UgdSub.Report:
            case UgdSub.Withdraw:
                if (r.Available != 8) return null;
                return m with { Id = r.ReadLong() };
            case UgdSub.Hide:
                if (r.Available != 9) return null;
                return m with { Id = r.ReadLong(), Hidden = r.ReadBool() };
            case UgdSub.Browse:
            {
                if (r.Available < 13) return null;
                byte sort = r.ReadByte();
                int page = r.ReadInt(), total = r.ReadInt(), n = r.ReadInt();
                if (n < 0 || n > MaxEntries) return null;
                var list = new UgdPublishedEntry[n];
                for (int i = 0; i < n; i++)
                {
                    if (r.Available < 12) return null;
                    long id = r.ReadLong();
                    int version = r.ReadInt();
                    if (!TryUnicode(r, out string name) || !TryUnicode(r, out string description) || !TryUnicode(r, out string author)) return null;
                    if (r.Available < 4 + 4 + 4 + 2 + 4 + 8 + 1 + 1 + 1) return null;
                    list[i] = new UgdPublishedEntry(id, version, name, description, author, r.ReadInt(), r.ReadInt(), r.ReadInt(), r.ReadShort(),
                        r.ReadInt(), r.ReadLong(), r.ReadBool(), r.ReadBool(), r.ReadByte());
                }
                if (r.Available != 0) return null;
                return m with { Sort = (UgdBrowseSort)sort, Page = page, Total = total, Entries = list };
            }
            default:
                return null;
        }
    }

    /// <summary>A unicode string (i16 character count, UTF-16) when the reader holds all of it.</summary>
    static bool TryUnicode(ByteReader r, out string s)
    {
        s = "";
        if (r.Available < 2) return false;
        short n = r.ReadShort();
        if (n < 0 || r.Available < n * 2) return false;
        s = System.Text.Encoding.Unicode.GetString(r.ReadBytes(n * 2));
        return true;
    }

    public override string ToString() => $"Ugd sub 0x{Sub:x2} code {Code} id {Id} held {HeldId} running {Running} projects {Projects.Count} entries {Entries.Count}";
}
