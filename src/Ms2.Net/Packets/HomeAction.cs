// Inbound 0xEA HomeAction (GMS2 0xEC): CSceneStateGame::OnHomeAction @0x141738b40 (scenestategame.cpp:8321-8404).
using Maple2.PacketLib.Tools;

namespace Ms2.Net.Packets;

/// <summary>Inbound HomeAction: u8 kind. Kind 5 is the survey (<see cref="SurveyMessage"/>); of kind 10, the UGC OX quiz event (FUN_140dff600,
/// unit_140dfef30_ugcoxevent.cpp:244), the u8 sub types read are the entry fees (0), the promote counters (1), the create confirmation (2),
/// the created event (4), the move to an event (5), the stage (0xd, 0xe, 0xf) and the host state (0xc); the other kinds and sub types keep their numbers.</summary>
public abstract record HomeActionMessage(byte Kind)
{
    public const byte UgcOxKind = 10;
    /// <summary>Kind 14: u8 sub type; sub 0 is the UGC PvP control panel (OnHomeAction, scenestategame.cpp:8398).</summary>
    public const byte UgcPvpKind = 14;
    public const byte SurveyKind = 5;

    public static HomeActionMessage Read(ByteReader r)
    {
        byte kind = r.ReadByte();
        if (kind == UgcPvpKind)
        {
            byte pvpSub = r.ReadByte();
            return pvpSub == 0 ? UgcPvpControl.ReadBody(r) : new HomeActionOther(kind, pvpSub);
        }
        if (kind == SurveyKind) return SurveyMessage.Read(r);
        return kind != UgcOxKind ? new HomeActionOther(kind, 0) : ReadUgcOx(r);
    }

    /// <summary>Kind 10's body after the kind byte (FUN_140dff600): the u8 sub type, then that sub type's body; a known sub type's
    /// body is the whole packet (ExpectEnd), an unknown one is left unread as the client reads nothing for it.</summary>
    public static HomeActionMessage ReadUgcOx(ByteReader r)
    {
        const byte kind = UgcOxKind;
        byte sub = r.ReadByte();
        HomeActionMessage m = sub switch
        {
            UgcOxFees.Sub => UgcOxFees.ReadBody(r),
            UgcOxCreated.Sub => UgcOxCreated.ReadBody(r),
            UgcOxPromote.Sub => UgcOxPromote.ReadBody(r),
            UgcOxCreateConfirm.Sub => UgcOxCreateConfirm.ReadBody(r),
            UgcOxMove.Sub => UgcOxMove.ReadBody(r),
            UgcOxHostState.Sub => UgcOxHostState.ReadBody(r),
            >= UgcOxStage.First and <= UgcOxStage.Last => UgcOxStage.ReadBody(sub, r),
            _ => new HomeActionOther(kind, sub),
        };
        if (m is not HomeActionOther) r.ExpectEnd($"HomeAction 10 sub {sub}");
        return m;
    }
}

/// <summary>Sub types 0xd-0xf, FUN_140e00b40 (unit_140dfef30_ugcoxevent.cpp:533): i64 the host's account, u8 the step, u8 the
/// round, i64 the two prize amounts.</summary>
public sealed record UgcOxStage(byte Sub, long HostAccount, byte Step, byte Round, long Prize1, long Prize2) : HomeActionMessage(UgcOxKind)
{
    public const byte First = 0xd, Last = 0xf;

    internal static UgcOxStage ReadBody(byte sub, ByteReader r)
    {
        long host = r.ReadLong();
        byte step = r.ReadByte(), round = r.ReadByte();
        long p1 = r.ReadLong(), p2 = r.ReadLong();
        return new UgcOxStage(sub, host, step, round, p1, p2);
    }
}

/// <summary>Sub 0, FUN_140e00250 (unit_140dfef30_ugcoxevent.cpp:453): u8 count, then the entry fees offered to the create dialog, i32 each.</summary>
public sealed record UgcOxFees(int[] Fees) : HomeActionMessage(UgcOxKind)
{
    public const byte Sub = 0;
    internal static UgcOxFees ReadBody(ByteReader r)
    {
        int count = r.ReadByte();
        var fees = new int[count];
        for (int i = 0; i < count; i++) fees[i] = r.ReadInt();
        return new UgcOxFees(fees);
    }
    public bool Equals(UgcOxFees o) => o != null && System.Linq.Enumerable.SequenceEqual(Fees, o.Fees);
    public override int GetHashCode() => Fees.Length;
}

/// <summary>The promote counters that follow sub 1 and sub 4 (UpdatePromoteState @0x140e01480): i32 the promotions used, i32 the
/// cooldown left (ms), i32 the promotions allowed, i32 the cooldown (ms).</summary>
public readonly record struct UgcOxPromoteState(int Promoted, int Cooltime, int Total, int FullCooltime)
{
    internal static UgcOxPromoteState Read(ByteReader r)
    {
        int promoted = r.ReadInt(), cooltime = r.ReadInt(), total = r.ReadInt();
        return new UgcOxPromoteState(promoted, cooltime, total, r.ReadInt());
    }
}

/// <summary>Sub 4, FUN_140e003b0 (:469): the event was created. i64 the entry fee paid, then the promote counters.</summary>
public sealed record UgcOxCreated(long Fee, UgcOxPromoteState State) : HomeActionMessage(UgcOxKind)
{
    public const byte Sub = 4;
    internal static UgcOxCreated ReadBody(ByteReader r)
    {
        long fee = r.ReadLong();
        return new UgcOxCreated(fee, UgcOxPromoteState.Read(r));
    }
}

/// <summary>Sub 1, FUN_140e005a0 (:487): u8 (unread by the client), then the promote counters.</summary>
public sealed record UgcOxPromote(byte Unused, UgcOxPromoteState State) : HomeActionMessage(UgcOxKind)
{
    public const byte Sub = 1;
    internal static UgcOxPromote ReadBody(ByteReader r)
    {
        byte unused = r.ReadByte();
        return new UgcOxPromote(unused, UgcOxPromoteState.Read(r));
    }
}

/// <summary>The rule text's values (FUN_140e011c0 @0x140e011c0): the event's name, the entry fee, the entrants allowed and the share rate.</summary>
public readonly record struct UgcOxRules(string Name, long Fee, int Max, int ShareRate);

/// <summary>Sub 2, FUN_140dfef30 (:176): the host's create confirmation: string name, i64 fee, i32 max, i32 share rate.</summary>
public sealed record UgcOxCreateConfirm(UgcOxRules Rules) : HomeActionMessage(UgcOxKind)
{
    public const byte Sub = 2;
    internal static UgcOxCreateConfirm ReadBody(ByteReader r)
    {
        string name = r.ReadUnicodeString();
        long fee = r.ReadLong();
        int max = r.ReadInt();
        return new UgcOxCreateConfirm(new UgcOxRules(name, fee, max, r.ReadInt()));
    }
}

/// <summary>Sub 5, FUN_140e00690 (:499): somebody's event: i32 map, i32 portal, i64 the host's account, then the rules (string name,
/// i64 fee, i32 max, i32 share rate).</summary>
public sealed record UgcOxMove(int MapId, int PortalId, long HostAccount, UgcOxRules Rules) : HomeActionMessage(UgcOxKind)
{
    public const byte Sub = 5;
    internal static UgcOxMove ReadBody(ByteReader r)
    {
        int map = r.ReadInt(), portal = r.ReadInt();
        long host = r.ReadLong();
        string name = r.ReadUnicodeString();
        long fee = r.ReadLong();
        int max = r.ReadInt();
        return new UgcOxMove(map, portal, host, new UgcOxRules(name, fee, max, r.ReadInt()));
    }
}

/// <summary>Sub 0xc, FUN_140e010c0 (:808): u8 mode, u8 count.</summary>
public sealed record UgcOxHostState(byte Mode, byte Count) : HomeActionMessage(UgcOxKind)
{
    public const byte Sub = 0xc;
    internal static UgcOxHostState ReadBody(ByteReader r) => new(r.ReadByte(), r.ReadByte());
}

/// <summary>The kinds and UGC OX sub types not read here.</summary>
public sealed record HomeActionOther(byte OtherKind, byte Sub) : HomeActionMessage(OtherKind);

/// <summary>
/// Kind 14, sub 0 (CSceneStateGame::OnHomeAction, scenestategame.cpp:8396): with the UGC PvP control dialog 0x4f64 at hand,
/// ReadPvpControl (@0x140fb5650, uiugcpvpcontroldialog.cpp:84) opens it and reads six u8, the dialog's option flags.
/// </summary>
public sealed record UgcPvpControl(byte Flag0, byte Flag1, byte Flag2, byte Flag3, byte Flag4, byte Flag5) : HomeActionMessage(UgcPvpKind)
{
    internal static UgcPvpControl ReadBody(ByteReader r) =>
        new(r.ReadByte(), r.ReadByte(), r.ReadByte(), r.ReadByte(), r.ReadByte(), r.ReadByte());
}
