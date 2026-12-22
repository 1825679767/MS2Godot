using System;
using Maple2.PacketLib.Tools;

namespace Ms2.Net.Packets;

// The home info modes of ResponseCube (CSceneStateGame::OnResponseCube, client scenestategame.cpp) and the HomeBank /
// HomeDoctor answers. The caller has read the mode byte. The client never checks the end of these bodies, so trailing bytes
// stay unread.

/// <summary>ResponseCube 0x15 (scenestategame.cpp:10246-10270): u8 error; error 0: i64 owner, i32, i32, the name; the cube map
/// takes the name (FUN_1410c3220) and SetOwnerName(a, b, name) only when its owner (FUN_1410c3180) is that owner, then the home
/// info dialog's UpdateAddressText. An error: i32 character id; the build notice shows only for the own pc's object id.</summary>
public sealed record ResponseCubeHomeName(byte Error, long Owner, int A, int B, string Name, int CharacterId)
{
    public const byte Mode = 0x15;

    public static ResponseCubeHomeName Read(ByteReader r)
    {
        byte error = r.ReadByte();
        if (error != 0) return new ResponseCubeHomeName(error, 0, 0, 0, "", r.ReadInt());
        long owner = r.ReadLong();
        int a = r.ReadInt();
        int b = r.ReadInt();
        return new ResponseCubeHomeName(0, owner, a, b, r.ReadUnicodeString(), 0);
    }
}

/// <summary>ResponseCube 0x1d (scenestategame.cpp:10272-10287): u8 error; error 0: the home's notice (FUN_1410c32b0), then the
/// dialog's UpdateNoticeText. An error: i32 character id, the build notice for the own pc only.</summary>
public sealed record ResponseCubeHomeMessage(byte Error, string Message, int CharacterId)
{
    public const byte Mode = 0x1d;

    public static ResponseCubeHomeMessage Read(ByteReader r)
    {
        byte error = r.ReadByte();
        return error != 0 ? new ResponseCubeHomeMessage(error, "", r.ReadInt()) : new ResponseCubeHomeMessage(0, r.ReadUnicodeString(), 0);
    }
}

/// <summary>ResponseCube 0x19 (scenestategame.cpp:10320-10336): u8 error; error 0: i64 account id, i64 time; for the own
/// account the time is the last vote (DAT_143ab2920), then the dialog's FUN_1412c6070 and notice 0xb13 for everyone. An error
/// shows its build notice, nothing else is read.</summary>
public sealed record ResponseCubeHomeVote(byte Error, long AccountId, long Time)
{
    public const byte Mode = 0x19;
    /// <summary>FUN_141275260(0xb13, 1, 1) after a vote.</summary>
    public const int VotedNotice = 0xb13;

    public static ResponseCubeHomeVote Read(ByteReader r)
    {
        byte error = r.ReadByte();
        return error != 0 ? new ResponseCubeHomeVote(error, 0, 0) : new ResponseCubeHomeVote(0, r.ReadLong(), r.ReadLong());
    }
}

/// <summary>HomeCommand (0xB7) modes 0 and 2 (CSceneStateGame::OnHomeCommand, scenestategame.cpp:7999-8016): i64 account id,
/// i64 time; for the own account the time is the last home vote (DAT_143ab2920). Mode 1 is <see cref="HomeCommend"/>; null for it
/// and any other mode.</summary>
public sealed record HomeCommandVoteTime(byte Mode, long AccountId, long Time)
{
    public static HomeCommandVoteTime Read(ByteReader r)
    {
        byte mode = r.ReadByte();
        return mode is 0 or 2 ? new HomeCommandVoteTime(mode, r.ReadLong(), r.ReadLong()) : null;
    }
}

/// <summary>ResponseCube 0x22 (scenestategame.cpp:10395-10404): i32, the map the leave home box names (MyPC::FUN_14152a2d0, m_n1640;
/// read by UISystemMenuDialog::LeaveHome). Dropped while there is no local player.</summary>
public sealed record ResponseCubeReturnMap(int MapId)
{
    public const byte Mode = 0x22;
    public static ResponseCubeReturnMap Read(ByteReader r) => new(r.ReadInt());
}

/// <summary>ResponseCube 0x1c (scenestategame.cpp:10356-10365): i32 the architect score (FUN_1410c3410), i32 its maximum
/// (FUN_1410c3450), then the dialog's FUN_1412c6070.</summary>
public sealed record ResponseCubeHomeScore(int Score, int Max)
{
    public const byte Mode = 0x1c;
    public static ResponseCubeHomeScore Read(ByteReader r) => new(r.ReadInt(), r.ReadInt());
}

/// <summary>ResponseCube 0x38 (scenestategame.cpp:10791-10806): u8 error; error 0: i64 meso, i64 merat, the home's balance
/// (FUN_1410d5700 into f420, FUN_1410d5750 into f428), then the dialog's UpdateBalance. An error shows its build notice.</summary>
public sealed record ResponseCubeHomeBudget(byte Error, long Meso, long Merat)
{
    public const byte Mode = 0x38;

    public static ResponseCubeHomeBudget Read(ByteReader r)
    {
        byte error = r.ReadByte();
        return error != 0 ? new ResponseCubeHomeBudget(error, 0, 0) : new ResponseCubeHomeBudget(0, r.ReadLong(), r.ReadLong());
    }
}

/// <summary>ResponseCube 0x39 (scenestategame.cpp:10761-10774) and 0x3a (:10776-10789): u8 error; error 0: i64 character id
/// added to (FUN_1410d57a0) or taken from (FUN_1410d5830) the home's helper set (f430), then the dialog's list (FUN_1412c66c0).
/// An error shows its build notice.</summary>
public sealed record ResponseCubeHomeHelper(byte Mode, byte Error, long CharacterId)
{
    public const byte ModeAdd = 0x39, ModeRemove = 0x3a;

    public static ResponseCubeHomeHelper Read(ByteReader r, byte mode)
    {
        byte error = r.ReadByte();
        return new ResponseCubeHomeHelper(mode, error, error == 0 ? r.ReadLong() : 0);
    }
}

/// <summary>ResponseCube 0x3b (scenestategame.cpp:10808-10820): i32 n, n i64 character ids added to the helper set (the set is
/// not cleared first), then the dialog's list. The client's loop counter is unsigned, so a negative n is read as none here.</summary>
public sealed record ResponseCubeHomeHelpers(long[] CharacterIds)
{
    public const byte Mode = 0x3b;

    public static ResponseCubeHomeHelpers Read(ByteReader r)
    {
        int n = r.ReadInt();
        if (n > r.Available / 8) throw new PacketLayoutException($"ResponseCube 0x3b count {n}");
        var ids = new long[Math.Max(n, 0)];
        for (int i = 0; i < ids.Length; i++) ids[i] = r.ReadLong();
        return new ResponseCubeHomeHelpers(ids);
    }
}

/// <summary>HomeBank (CSceneStateGame::OnHomeBank @0x141738290, scenestategame.cpp:6547-6562) and HomeDoctor (OnHomeDoctor
/// @0x141738380, :6566-6576): i64 the time of the call, kept on the pc (FUN_141662850 / FUN_141662890) as the last bank or doctor
/// use.</summary>
public sealed record HomeServiceUsed(long Time)
{
    public static HomeServiceUsed Read(ByteReader r) => new(r.ReadLong());
}
