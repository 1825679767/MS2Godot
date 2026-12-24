using System.Globalization;
using System.IO.Compression;
using System.Text;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Quest;

namespace Ms2.Ui;

/// <summary>
/// CGameRankingParam::Key (client/ms2/gamerankingcli.h:348, gamerankingcli.cpp:1513-1556): the 12-byte board cache key
/// (ranking type, sub board id such as job/boss/arcade, and date/season id).
/// </summary>
public readonly record struct GameRankingKey(int Type, int Sub, int Date)
{
    /// <summary>
    /// FUN_140b3e210 (@0x140b3e210, gamerankingcli.cpp:2859): the dialog category of this key's type; for boss types
    /// (0x47, 0x48, 0x51, 0x5b) resolved from <paramref name="roomLookup"/> (groupType 2..5 or gearScore 0xe), defaulting to 7.
    /// </summary>
    public int Category(Func<int, (int GroupType, int GearScore)?> roomLookup = null) => Type switch
    {
        0x0b or 0x0c or 0x0d or 0x0e => 1,
        0x15 or 0x16 or 0x17 or 0x18 => 2,
        0x1f or 0x20 or 0x21 or 0x22 => 3,
        0x29 or 0x2a or 0x2b or 0x2c => 4,
        0x33 or 0x34 or 0x35 or 0x36 => 5,
        0x3d or 0x3e or 0x3f or 0x40 => 6,
        0x47 or 0x48 or 0x51 or 0x5b => BossCategory(Sub, roomLookup),
        0x65 or 0x66 or 0x67 or 0x68 => 10,
        0x6f or 0x70 or 0x79 or 0x83 or 0x84 => 0xb,
        0x8d or 0x8e or 0x97 or 0xa1 or 0xa2 => 0xc,
        0xab or 0xac or 0xad or 0xae or 0xbf or 0xc0 or 0xc1 or 0xc2 => 0xd,   // GMS Maple Survival
        0xb5 or 0xb6 or 0xb7 or 0xb8 => 0xe,
        0xc9 or 0xca or 0xcb or 0xcc => 0x10,
        _ => 0,
    };

    static int BossCategory(int roomId, Func<int, (int GroupType, int GearScore)?> roomLookup)
    {
        if (roomLookup?.Invoke(roomId) is not { } room) return 7;
        return room.GroupType switch
        {
            2 => 7,
            3 => 8,
            4 => 9,
            5 => 0xf,
            _ => room.GearScore == 0xe ? 0x11 : 7,
        };
    }

    /// <summary>FUN_140b3e700 (@0x140b3e700, gamerankingcli.cpp:2906): whether a ranking type is a personal (own rank) board.</summary>
    public static bool IsPersonalType(int type) => type is
        0x0b or 0x0c or 0x15 or 0x16 or 0x1f or 0x20 or
        0x29 or 0x2a or 0x33 or 0x34 or 0x3d or 0x3e or
        0x47 or 0x65 or 0x66 or 0x6f or 0x83 or 0x8d or
        0xa1 or 0xab or 0xac or 0xb5 or 0xb6 or 0xbf or 0xc0 or 0xc9 or 0xca;
}

/// <summary>
/// CGameRankingParam (gamerankingcli.h:344, gamerankingcli.cpp:2770-2788): a ranking request carrying the board key,
/// user identity (server id, account id, character id), searched owner id and optional name search text.
/// </summary>
public sealed class GameRankingParam
{
    public GameRankingKey Key;
    public int UserType;
    public long AccountId;
    public long CharacterId;
    public long TargetId;
    public string Search = "";

    public GameRankingParam Clone() => new()
    {
        Key = Key,
        UserType = UserType,
        AccountId = AccountId,
        CharacterId = CharacterId,
        TargetId = TargetId,
        Search = Search ?? "",
    };
}

/// <summary>GameRankingItem::BossKillPartyMember (gamerankingcli.h:146, gamerankingcli.cpp:1119-1133).</summary>
public sealed class GameRankingPartyMember
{
    public long CharacterId;
    public string Name = "";
    public string Image = "";
    public int Job;
    public int Level;
}

/// <summary>
/// CGameRankingData (gamerankingcli.h:516, gamerankingcli.cpp:89-278): the normalized dialog row converted from a
/// <see cref="IGameRankingItem"/>.
/// </summary>
public sealed class GameRankingRow
{
    public int Rank;
    public int Category;
    public long Point;
    public int RankPoint;
    public int PvpGrade;
    public long GuildId;
    public long AccountId;
    public long CharacterId;
    public string Name = "";
    public string PartyLeaderName = "";
    public string GuildName = "";
    public string GuildLeaderName = "";
    public string Date = "";
    public string AttackTime = "";
    public string PvpGradeName = "";
    public string Image = "";
    public string HomeName = "";
    /// <summary>Global m_18 and m_60 of a survival row: the wins and how long ago the last game was.</summary>
    public int Wins;
    public string LastPlayed = "";
    public readonly GameRankingPartyMember[] Members = new GameRankingPartyMember[10];
}

/// <summary>GameRankingItem::IRankItem (gamerankingcli.h:31): one decoded row of a ranking web response.</summary>
public interface IGameRankingItem
{
    int Rank { get; }
    string SearchName { get; }
}

/// <summary>GameRankingItem::GuildTrophy (gamerankingcli.cpp:956, @0x140b31cf0).</summary>
public sealed class GuildTrophyRankItem : IGameRankingItem
{
    public int Rank { get; set; }
    public long GuildId;
    public string Name = "";
    public string Image = "";
    public string LeaderName = "";
    public int Total;
    public readonly int[] Values = new int[3];
    public string SearchName => Name;
}

/// <summary>GameRankingItem::UserTrophy (gamerankingcli.cpp:982, @0x140b32030).</summary>
public sealed class UserTrophyRankItem : IGameRankingItem
{
    public int Rank { get; set; }
    public long CharacterId;
    public string Name = "";
    public string Image = "";
    public int Total;
    public readonly int[] Values = new int[3];
    public string SearchName => Name;
}

/// <summary>GameRankingItem::DarkStream (gamerankingcli.cpp:1008, @0x140b32310).</summary>
public sealed class DarkStreamRankItem : IGameRankingItem
{
    public int Rank { get; set; }
    public long CharacterId;
    public string Name = "";
    public string Image = "";
    public int JobCode;
    public int Level;
    public int Score;
    public long Time;
    public string SearchName => Name;
}

/// <summary>GameRankingItem::UserPvp (gamerankingcli.cpp:1033, @0x140b325a0).</summary>
public sealed class UserPvpRankItem : IGameRankingItem
{
    public int Rank { get; set; }
    public long CharacterId;
    public string Name = "";
    public string Image = "";
    public int Rating;
    public int BestRating;
    public string SearchName => Name;
}

/// <summary>GameRankingItem::GuildPvp (gamerankingcli.cpp:1057, @0x140b32810).</summary>
public sealed class GuildPvpRankItem : IGameRankingItem
{
    public int Rank { get; set; }
    public long GuildId;
    public string Name = "";
    public string Image = "";
    public string LeaderName = "";
    public int Score;
    public int Grade;
    public string SearchName => Name;
}

/// <summary>GameRankingItem::UgcMapCommendation (gamerankingcli.cpp:1082, @0x140b32ad0).</summary>
public sealed class UgcMapCommendationRankItem : IGameRankingItem
{
    public int Rank { get; set; }
    public long CharacterId;
    public string Name = "";
    public string Image = "";
    public int Commends;
    public int Extra;
    public long AccountId;
    public string HomeName = "";
    public string SearchName => Name;
}

/// <summary>GameRankingItem::BossKillCount / BossDamageCount / BossRumbleCount (gamerankingcli.cpp:1107, 1226, 1368).</summary>
public sealed class BossCountRankItem : IGameRankingItem
{
    public int Rank { get; set; }
    public long CharacterId;
    public string Name = "";
    public string Image = "";
    public int RankingId;
    public int Clears;
    public int Extra;
    public string SearchName => Name;
}

/// <summary>GameRankingItem::BossKillRecord (gamerankingcli.cpp:1149, @0x140b33130).</summary>
public sealed class BossKillRecordRankItem : IGameRankingItem
{
    public int Rank { get; set; }
    public long ClearId;
    public long LeaderId;
    public int RankingId;
    public int Seconds;
    public long Time;
    public readonly GameRankingPartyMember[] Members = new GameRankingPartyMember[10];
    public string SearchName => "";

    /// <summary>BossKillRecord::LeaderName (@0x140b33440, gamerankingcli.cpp:1171).</summary>
    public string LeaderName() => GameRankingCodec.LeaderNameOf(Members, LeaderId);
}

/// <summary>GameRankingItem::Arcade (gamerankingcli.cpp:1199, @0x140b33600).</summary>
public sealed class ArcadeRankItem : IGameRankingItem
{
    public int Rank { get; set; }
    public long CharacterId;
    public string Name = "";
    public string Image = "";
    public int ArcadeId;
    public int SeasonId;
    public int JobCode;
    public int Level;
    public int Score;
    public long Time;
    public string SearchName => Name;
}

/// <summary>GameRankingItem::BossDamageDate (gamerankingcli.cpp:1251, @0x140b33bb0).</summary>
public sealed class BossDamageDateRankItem : IGameRankingItem
{
    public int Rank { get; set; }
    public long ClearId;
    public long LeaderId;
    public int RankingId;
    public long Damage;
    public long Time;
    public readonly GameRankingPartyMember[] Members = new GameRankingPartyMember[10];
    public string SearchName => "";

    /// <summary>BossDamageDate::LeaderName (@0x140b33ec0, gamerankingcli.cpp:1273).</summary>
    public string LeaderName() => GameRankingCodec.LeaderNameOf(Members, LeaderId);
}

/// <summary>GameRankingItem::BossDamageAmount (gamerankingcli.cpp:1303, @0x140b340d0).</summary>
public sealed class BossDamageAmountRankItem : IGameRankingItem
{
    public int Rank { get; set; }
    public long ClearId;
    public long LeaderId;
    public int RankingId;
    public long Value38;
    public long Value40;
    public long Value48;
    public long Damage;
    public long Value58;
    public int RankPoint;
    public long Time;
    public readonly GameRankingPartyMember[] Members = new GameRankingPartyMember[10];
    public string SearchName => "";

    /// <summary>BossDamageAmount::LeaderName (@0x140b34500, gamerankingcli.cpp:1330).</summary>
    public string LeaderName() => GameRankingCodec.LeaderNameOf(Members, LeaderId);

    /// <summary>BossDamageAmount::LeaderImage (@0x140b345e0, gamerankingcli.cpp:1343).</summary>
    public string LeaderImage() => GameRankingCodec.LeaderImageOf(Members, LeaderId);
}

/// <summary>GameRankingItem::BossRumbleRecord (gamerankingcli.cpp:1395, @0x140b34a20).</summary>
public sealed class BossRumbleRecordRankItem : IGameRankingItem
{
    public int Rank { get; set; }
    public long ClearId;
    public long CharacterId;
    public string Name = "";
    public string Image = "";
    public int Level;
    public int Job;
    public int RankingId;
    public int Seconds;
    public long Time;
    public string SearchName => "";
}

/// <summary>GameRankingItem::Survival (gamerankingcli.cpp:1429, @0x140b34d70).</summary>
public sealed class SurvivalRankItem : IGameRankingItem
{
    public int Rank { get; set; }
    public long CharacterId;
    public string Name = "";
    public string Image = "";
    public int Grade;
    public long Value40;
    public int Rating;
    public int Value4c;
    public int Wins;
    public int Value54;
    public int Value58;
    public long Value60;
    public long Time;
    public string SearchName => Name;
}

/// <summary>GameRankingItem::WorldChampion (gamerankingcli.cpp:1462, @0x140b35140).</summary>
public sealed class WorldChampionRankItem : IGameRankingItem
{
    public int Rank { get; set; }
    public long CharacterId;
    public string Name = "";
    public string Image = "";
    public int Value38;
    public long Value40;
    public long Point;
    public long TimeStart;
    public long TimeEnd;
    public string SearchName => Name;
}

/// <summary>GameRankingItem::BossColosseum (gamerankingcli.cpp:1494, @0x140b35440).</summary>
public sealed class BossColosseumRankItem : IGameRankingItem
{
    public int Rank { get; set; }
    public long CharacterId;
    public string Name = "";
    public string Image = "";
    public int Value38;
    public int Value3c;
    public long Value40;
    public int Rounds;
    public int Seconds;
    public int Value50;
    public long TimeStart;
    public long TimeEnd;
    public string SearchName => Name;
}

/// <summary>GameRanking::Page (gamerankingcli.h:404, gamerankingcli.cpp:2721-2765): one 10-row page of a ranking board.</summary>
public sealed class GameRankingPage
{
    public int RankType { get; }
    public int PageNumber { get; }
    public int First { get; }
    public int Last { get; }
    public int Total { get; set; }
    readonly SortedDictionary<int, IGameRankingItem> items = new();

    public GameRankingPage(int type, int page)
    {
        RankType = type;
        PageNumber = page;
        First = (page - 1) * 10 + 1;
        Last = page * 10;
    }

    public void Add(int rank, IGameRankingItem item)
    {
        if (item != null) items[rank] = item;
    }

    public IGameRankingItem GetItem(int rank) => items.TryGetValue(rank, out var item) ? item : null;

    public IGameRankingItem GetFirstItem()
    {
        foreach (var kv in items) return kv.Value;
        return null;
    }
}

/// <summary>
/// GameRanking::IResponse (gamerankingcli.h:426, gamerankingcli.cpp:1561-2716): a parsed ranking web answer, either a
/// personal rank (<see cref="IsPersonal"/>) or a board of ranked items (searchable or record-only).
/// </summary>
public sealed class GameRankingResponse
{
    public int Type { get; }
    public int Result { get; internal set; } = 1;
    public long Time { get; internal set; }
    public bool IsPersonal { get; }
    public bool SupportsPercent { get; }
    public bool Searchable { get; }
    public int Kind { get; internal set; }
    public int Rank { get; internal set; }
    public bool IsPercent => SupportsPercent && Kind == 2;   // MyRankPercent::IsPercent (@0x140b4b6a0)

    /// <summary>Fixed cap on cached rank-0 negative search misses per board response (the client's ATL CAtlMap m_names is unbounded, gamerankingcli.cpp:1760-1775).</summary>
    public const int MaxNegativeSearches = 64;

    readonly SortedDictionary<int, IGameRankingItem> ranks = new();
    readonly Dictionary<string, IGameRankingItem> names = new(StringComparer.Ordinal);
    readonly Func<IGameRankingItem> emptyFactory;
    Queue<string> negativeSearches;

    public int Count => ranks.Count;

    internal GameRankingResponse(int type, bool isPersonal, bool supportsPercent, bool searchable, Func<IGameRankingItem> emptyFactory)
    {
        Type = type;
        IsPersonal = isPersonal;
        SupportsPercent = supportsPercent;
        Searchable = searchable;
        this.emptyFactory = emptyFactory;
    }

    internal void AddItem(IGameRankingItem item)
    {
        ranks[item.Rank] = item;
        if (Searchable) names[item.SearchName] = item;
    }

    /// <summary>GameRanking::IResponse::IsValid (@0x140b35970, gamerankingcli.cpp:1580).</summary>
    public bool IsValid(long now, int personalSeconds, int boardMinutes)
    {
        long elapsed = now - Time;
        if (IsShortLifetimeType(Type) || GameRankingKey.IsPersonalType(Type))
            return elapsed < personalSeconds;
        return elapsed < boardMinutes * 60L;
    }

    static bool IsShortLifetimeType(int type) => type is
        0x0d or 0x17 or 0x21 or 0x3f or 0x48 or 0x51 or
        0x5b or 0x67 or 0x70 or 0x79 or 0x84 or 0x8e or
        0x97 or 0xa2 or 0xad or 0xb7 or 0xc1 or 0xcb;

    /// <summary>GameRanking::*::GetPage (gamerankingcli.cpp:1733-2685): one 10-row slice with Total = rank map count.</summary>
    public GameRankingPage GetPage(int page)
    {
        if (IsPersonal) return null;
        var p = new GameRankingPage(Type, page) { Total = ranks.Count };
        for (int i = p.First; i <= p.Last; i++)
            if (ranks.TryGetValue(i, out var item)) p.Add(i, item);
        return p;
    }

    /// <summary>GameRanking::*::Search (gamerankingcli.cpp:1747-2698): exact name lookup returning a 1-row page, or null.</summary>
    public GameRankingPage Search(string name)
    {
        if (!Searchable || string.IsNullOrEmpty(name)) return null;
        if (!names.TryGetValue(name, out var item)) return null;
        var p = new GameRankingPage(Type, 1) { Total = 1 };
        p.Add(item.Rank, item);
        return p;
    }

    /// <summary>
    /// GameRanking::*::Merge (gamerankingcli.cpp:1760-2716): caches a search reply under <paramref name="name"/>; an empty
    /// search reply caches a default rank-0 sentinel so repeated misses hit the cache and trigger showSearchResult(0).
    /// </summary>
    public void Merge(string name, GameRankingResponse other)
    {
        if (!Searchable || string.IsNullOrEmpty(name) || other == null || names.ContainsKey(name)) return;
        if (other.ranks.Count == 0)
        {
            if (emptyFactory == null) return;
            negativeSearches ??= new Queue<string>();
            while (negativeSearches.Count >= MaxNegativeSearches)
            {
                string oldest = negativeSearches.Dequeue();
                if (names.TryGetValue(oldest, out var existing) && existing.Rank == 0)
                    names.Remove(oldest);
            }
            names[name] = emptyFactory();
            negativeSearches.Enqueue(name);
        }
        else
        {
            foreach (var kv in other.ranks)
                names[name] = kv.Value;
        }
    }
}

/// <summary>
/// Binary codec for POST /irrq.aspx requests (CSoapClient::RequestGameRanking, soapclient.cpp:176-241) and zlib-compressed
/// responses (gamerankingcli.cpp:940-3003).
/// </summary>
public static class GameRankingCodec
{
    /// <summary>Cap on inflated ranking response bytes so a corrupt or hostile zlib stream cannot exhaust memory.</summary>
    public const int MaxInflatedBytes = 16 << 20;

    /// <summary>
    /// CSoapClient::RequestGameRanking (@0x141770670, soapclient.cpp:189-199): little-endian i32 type, i32 userType,
    /// i64 accountId, i64 characterId, i64 targetId, i32 sub, i32 date, i32 utf16ByteLen, UTF-16LE bytes.
    /// </summary>
    public static byte[] WriteRequest(GameRankingParam param)
    {
        string search = param.Search ?? "";
        byte[] searchBytes = Encoding.Unicode.GetBytes(search);
        using var ms = new MemoryStream(44 + searchBytes.Length);
        using var w = new BinaryWriter(ms);
        w.Write(param.Key.Type);
        w.Write(param.UserType);
        w.Write(param.AccountId);
        w.Write(param.CharacterId);
        w.Write(param.TargetId);
        w.Write(param.Key.Sub);
        w.Write(param.Key.Date);
        w.Write(searchBytes.Length);
        w.Write(searchBytes);
        w.Flush();
        return ms.ToArray();
    }

    /// <summary>
    /// InflateBuffer (@0x141771b40, soapclient.cpp:226,437): inflates a zlib stream; returns null if empty, truncated,
    /// corrupt, or exceeding <see cref="MaxInflatedBytes"/>.
    /// </summary>
    public static byte[] Inflate(byte[] compressed)
    {
        if (compressed == null || compressed.Length < 2) return null;
        try
        {
            using var input = new MemoryStream(compressed, writable: false);
            using var zlib = new ZLibStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            var buf = new byte[16384];
            int total = 0;
            while (true)
            {
                int n = zlib.Read(buf, 0, buf.Length);
                if (n <= 0) break;
                total += n;
                if (total > MaxInflatedBytes) return null;
                output.Write(buf, 0, n);
            }
            return output.Length > 0 ? output.ToArray() : null;
        }
        catch (InvalidDataException) { return null; }
        catch (EndOfStreamException) { return null; }
    }

    /// <summary>Compresses raw bytes with zlib (helper matching server WebController.ZlibCompress for tests).</summary>
    public static byte[] Deflate(byte[] raw)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
            if (raw is { Length: > 0 }) zlib.Write(raw, 0, raw.Length);
        return output.ToArray();
    }

    /// <summary>
    /// FUN_140b35ad0 (@0x140b35ad0, gamerankingcli.cpp:1599) + IResponse::Read (:1569): parses uncompressed ranking bytes
    /// into a <see cref="GameRankingResponse"/>, returning null on unknown type, mismatched header type, or short buffer.
    /// </summary>
    public static GameRankingResponse ParseResponse(int expectedType, byte[] data, long zoneOffset)
    {
        if (data == null || data.Length < 12) return null;
        var resp = CreateResponse(expectedType);
        if (resp == null) return null;
        try
        {
            var r = new ByteSpanReader(data, zoneOffset);
            int type = r.ReadInt32();
            if (type != expectedType) return null;
            resp.Result = r.ReadInt32();
            resp.Time = r.ReadDate();
            if (resp.IsPersonal)
            {
                if (resp.SupportsPercent) resp.Kind = r.ReadInt32();
                resp.Rank = r.ReadInt32();
                return resp;
            }
            int count = r.ReadInt32();
            if (count < 0) return null;
            for (int i = 0; i < count; i++)
                resp.AddItem(ReadItem(expectedType, ref r));
            return resp;
        }
        catch (EndOfStreamException) { return null; }
        catch (InvalidDataException) { return null; }
    }

    /// <summary>FUN_140b35ad0 (@0x140b35ad0, gamerankingcli.cpp:1599): response shape for each ranking type.</summary>
    static GameRankingResponse CreateResponse(int type) => type switch
    {
        0x0b or 0x0c or 0x15 or 0x16 or 0x1f or 0x20 or
        0x29 or 0x2a or 0x33 or 0x34 or 0x3d or 0x3e or
        0x47 or 0x65 or 0x66 or 0x6f or 0x83 or 0x8d or
        0xa1 or 0xc9 or 0xca
            => new GameRankingResponse(type, isPersonal: true, supportsPercent: false, searchable: false, null),
        0xab or 0xac or 0xb5 or 0xb6 or 0xbf or 0xc0
            => new GameRankingResponse(type, isPersonal: true, supportsPercent: true, searchable: false, null),
        0x0d or 0x0e => new GameRankingResponse(type, false, false, true, () => new GuildTrophyRankItem()),
        0x17 or 0x18 => new GameRankingResponse(type, false, false, true, () => new UserTrophyRankItem()),
        0x21 or 0x22 => new GameRankingResponse(type, false, false, true, () => new DarkStreamRankItem()),
        0x2b or 0x2c => new GameRankingResponse(type, false, false, true, () => new UserPvpRankItem()),
        0x35 or 0x36 => new GameRankingResponse(type, false, false, true, () => new GuildPvpRankItem()),
        0x3f or 0x40 => new GameRankingResponse(type, false, false, true, () => new UgcMapCommendationRankItem()),
        0x48 or 0x70 or 0x8e => new GameRankingResponse(type, false, false, true, () => new BossCountRankItem()),
        0x51 or 0x5b => new GameRankingResponse(type, false, false, false, null),
        0x67 or 0x68 => new GameRankingResponse(type, false, false, true, () => new ArcadeRankItem()),
        0x79 => new GameRankingResponse(type, false, false, false, null),
        0x84 => new GameRankingResponse(type, false, false, false, null),
        0x97 or 0xa2 => new GameRankingResponse(type, false, false, false, null),
        0xad or 0xae or 0xc1 or 0xc2 => new GameRankingResponse(type, false, false, true, () => new SurvivalRankItem()),
        0xb7 or 0xb8 => new GameRankingResponse(type, false, false, true, () => new WorldChampionRankItem()),
        0xcb or 0xcc => new GameRankingResponse(type, false, false, true, () => new BossColosseumRankItem()),
        _ => null,
    };

    static IGameRankingItem ReadItem(int type, ref ByteSpanReader r) => type switch
    {
        0x0d or 0x0e => ReadGuildTrophy(ref r),
        0x17 or 0x18 => ReadUserTrophy(ref r),
        0x21 or 0x22 => ReadDarkStream(ref r),
        0x2b or 0x2c => ReadUserPvp(ref r),
        0x35 or 0x36 => ReadGuildPvp(ref r),
        0x3f or 0x40 => ReadUgcMapCommendation(ref r),
        0x48 or 0x70 or 0x8e => ReadBossCount(ref r),
        0x51 or 0x5b => ReadBossKillRecord(ref r),
        0x67 or 0x68 => ReadArcade(ref r),
        0x79 => ReadBossDamageDate(ref r),
        0x84 => ReadBossDamageAmount(ref r),
        0x97 or 0xa2 => ReadBossRumbleRecord(ref r),
        0xad or 0xae or 0xc1 or 0xc2 => ReadSurvival(ref r),
        0xb7 or 0xb8 => ReadWorldChampion(ref r),
        0xcb or 0xcc => ReadBossColosseum(ref r),
        _ => throw new InvalidDataException($"Unknown ranking item type {type}"),
    };

    // GameRankingItem::GuildTrophy::Read (@0x140b31cf0, gamerankingcli.cpp:956)
    static GuildTrophyRankItem ReadGuildTrophy(ref ByteSpanReader r)
    {
        var x = new GuildTrophyRankItem
        {
            Rank = r.ReadInt32(),
            GuildId = r.ReadInt64(),
            Name = r.ReadWideString(),
            Image = r.ReadWideString(),
            LeaderName = r.ReadWideString(),
            Total = r.ReadInt32(),
        };
        x.Values[1] = r.ReadInt32();
        x.Values[2] = r.ReadInt32();
        x.Values[0] = r.ReadInt32();
        return x;
    }

    // GameRankingItem::UserTrophy::Read (@0x140b32030, gamerankingcli.cpp:982)
    static UserTrophyRankItem ReadUserTrophy(ref ByteSpanReader r)
    {
        var x = new UserTrophyRankItem
        {
            Rank = r.ReadInt32(),
            CharacterId = r.ReadInt64(),
            Name = r.ReadWideString(),
            Image = r.ReadWideString(),
            Total = r.ReadInt32(),
        };
        x.Values[1] = r.ReadInt32();
        x.Values[2] = r.ReadInt32();
        x.Values[0] = r.ReadInt32();
        return x;
    }

    // GameRankingItem::DarkStream::Read (@0x140b32310, gamerankingcli.cpp:1008)
    static DarkStreamRankItem ReadDarkStream(ref ByteSpanReader r) => new()
    {
        Rank = r.ReadInt32(),
        CharacterId = r.ReadInt64(),
        Name = r.ReadWideString(),
        Image = r.ReadWideString(),
        JobCode = r.ReadInt32(),
        Level = r.ReadInt32(),
        Score = r.ReadInt32(),
        Time = r.ReadDate(),
    };

    // GameRankingItem::UserPvp::Read (@0x140b325a0, gamerankingcli.cpp:1033)
    static UserPvpRankItem ReadUserPvp(ref ByteSpanReader r) => new()
    {
        Rank = r.ReadInt32(),
        CharacterId = r.ReadInt64(),
        Name = r.ReadWideString(),
        Image = r.ReadWideString(),
        Rating = r.ReadInt32(),
        BestRating = r.ReadInt32(),
    };

    // GameRankingItem::GuildPvp::Read (@0x140b32810, gamerankingcli.cpp:1057)
    static GuildPvpRankItem ReadGuildPvp(ref ByteSpanReader r) => new()
    {
        Rank = r.ReadInt32(),
        GuildId = r.ReadInt64(),
        Name = r.ReadWideString(),
        Image = r.ReadWideString(),
        LeaderName = r.ReadWideString(),
        Score = r.ReadInt32(),
        Grade = r.ReadInt32(),
    };

    // GameRankingItem::UgcMapCommendation::Read (@0x140b32ad0, gamerankingcli.cpp:1082)
    static UgcMapCommendationRankItem ReadUgcMapCommendation(ref ByteSpanReader r) => new()
    {
        Rank = r.ReadInt32(),
        CharacterId = r.ReadInt64(),
        Name = r.ReadWideString(),
        Image = r.ReadWideString(),
        Commends = r.ReadInt32(),
        Extra = r.ReadInt32(),
        AccountId = r.ReadInt64(),
        HomeName = r.ReadWideString(),
    };

    // BossKillCount / BossDamageCount / BossRumbleCount::Read (gamerankingcli.cpp:1107, 1226, 1368)
    static BossCountRankItem ReadBossCount(ref ByteSpanReader r) => new()
    {
        Rank = r.ReadInt32(),
        CharacterId = r.ReadInt64(),
        Name = r.ReadWideString(),
        Image = r.ReadWideString(),
        RankingId = r.ReadInt32(),
        Clears = r.ReadInt32(),
        Extra = r.ReadInt32(),
    };

    // GameRankingItem::BossKillRecord::Read (@0x140b33130, gamerankingcli.cpp:1149)
    static BossKillRecordRankItem ReadBossKillRecord(ref ByteSpanReader r)
    {
        var x = new BossKillRecordRankItem
        {
            Rank = r.ReadInt32(),
            ClearId = r.ReadInt64(),
            LeaderId = r.ReadInt64(),
            RankingId = r.ReadInt32(),
            Seconds = r.ReadInt32(),
            Time = r.ReadDate(),
        };
        ReadPartyMembers(ref r, x.Members);
        return x;
    }

    // GameRankingItem::Arcade::Read (@0x140b33600, gamerankingcli.cpp:1199)
    static ArcadeRankItem ReadArcade(ref ByteSpanReader r) => new()
    {
        Rank = r.ReadInt32(),
        CharacterId = r.ReadInt64(),
        Name = r.ReadWideString(),
        Image = r.ReadWideString(),
        ArcadeId = r.ReadInt32(),
        SeasonId = r.ReadInt32(),
        JobCode = r.ReadInt32(),
        Level = r.ReadInt32(),
        Score = r.ReadInt32(),
        Time = r.ReadDate(),
    };

    // GameRankingItem::BossDamageDate::Read (@0x140b33bb0, gamerankingcli.cpp:1251)
    static BossDamageDateRankItem ReadBossDamageDate(ref ByteSpanReader r)
    {
        var x = new BossDamageDateRankItem
        {
            Rank = r.ReadInt32(),
            ClearId = r.ReadInt64(),
            LeaderId = r.ReadInt64(),
            RankingId = r.ReadInt32(),
            Damage = r.ReadInt64(),
            Time = r.ReadDate(),
        };
        ReadPartyMembers(ref r, x.Members);
        return x;
    }

    // GameRankingItem::BossDamageAmount::Read (@0x140b340d0, gamerankingcli.cpp:1303)
    static BossDamageAmountRankItem ReadBossDamageAmount(ref ByteSpanReader r)
    {
        var x = new BossDamageAmountRankItem
        {
            Rank = r.ReadInt32(),
            ClearId = r.ReadInt64(),
            LeaderId = r.ReadInt64(),
            Value38 = r.ReadInt64(),
            RankingId = r.ReadInt32(),
            Value40 = r.ReadInt64(),
            Value48 = r.ReadInt64(),
            Damage = r.ReadInt64(),
            Value58 = r.ReadInt64(),
            RankPoint = r.ReadInt32(),
            Time = r.ReadDate(),
        };
        ReadPartyMembers(ref r, x.Members);
        return x;
    }

    // GameRankingItem::BossRumbleRecord::Read (@0x140b34a20, gamerankingcli.cpp:1395)
    static BossRumbleRecordRankItem ReadBossRumbleRecord(ref ByteSpanReader r) => new()
    {
        Rank = r.ReadInt32(),
        ClearId = r.ReadInt64(),
        CharacterId = r.ReadInt64(),
        Name = r.ReadWideString(),
        Image = r.ReadWideString(),
        Level = r.ReadInt32(),
        Job = r.ReadInt32(),
        RankingId = r.ReadInt32(),
        Seconds = r.ReadInt32(),
        Time = r.ReadDate(),
    };

    // GameRankingItem::Survival::Read (@0x140b34d70, gamerankingcli.cpp:1429)
    static SurvivalRankItem ReadSurvival(ref ByteSpanReader r) => new()
    {
        Rank = r.ReadInt32(),
        CharacterId = r.ReadInt64(),
        Name = r.ReadWideString(),
        Image = r.ReadWideString(),
        Grade = r.ReadInt32(),
        Value40 = r.ReadInt64(),
        Rating = r.ReadInt32(),
        Value4c = r.ReadInt32(),
        Wins = r.ReadInt32(),
        Value54 = r.ReadInt32(),
        Value58 = r.ReadInt32(),
        Value60 = r.ReadInt64(),
        Time = r.ReadDate(),
    };

    // GameRankingItem::WorldChampion::Read (@0x140b35140, gamerankingcli.cpp:1462)
    static WorldChampionRankItem ReadWorldChampion(ref ByteSpanReader r) => new()
    {
        Rank = r.ReadInt32(),
        CharacterId = r.ReadInt64(),
        Name = r.ReadWideString(),
        Image = r.ReadWideString(),
        Value38 = r.ReadInt32(),
        Value40 = r.ReadInt64(),
        Point = r.ReadInt64(),
        TimeStart = r.ReadDate(),
        TimeEnd = r.ReadDate(),
    };

    // GameRankingItem::BossColosseum::Read (@0x140b35440, gamerankingcli.cpp:1494)
    static BossColosseumRankItem ReadBossColosseum(ref ByteSpanReader r) => new()
    {
        Rank = r.ReadInt32(),
        CharacterId = r.ReadInt64(),
        Name = r.ReadWideString(),
        Image = r.ReadWideString(),
        Value38 = r.ReadInt32(),
        Value3c = r.ReadInt32(),
        Value40 = r.ReadInt64(),
        Rounds = r.ReadInt32(),
        Seconds = r.ReadInt32(),
        Value50 = r.ReadInt32(),
        TimeStart = r.ReadDate(),
        TimeEnd = r.ReadDate(),
    };

    static void ReadPartyMembers(ref ByteSpanReader r, GameRankingPartyMember[] dst)
    {
        int count = r.ReadInt32();
        if (count < 0) throw new InvalidDataException("Negative party member count");
        for (int i = 0; i < count; i++)
        {
            var m = new GameRankingPartyMember
            {
                CharacterId = r.ReadInt64(),
                Name = r.ReadWideString(),
                Image = r.ReadWideString(),
                Level = r.ReadInt32(),
                Job = r.ReadInt32(),
            };
            if (i < dst.Length) dst[i] = m;
        }
    }

    internal static string LeaderNameOf(GameRankingPartyMember[] members, long leaderId)
    {
        string name = members[0]?.Name ?? "";
        for (int i = 0; i < members.Length; i++)
            if (members[i] != null && members[i].CharacterId == leaderId) return members[i].Name;
        return name;
    }

    internal static string LeaderImageOf(GameRankingPartyMember[] members, long leaderId)
    {
        string image = members[0]?.Image ?? "";
        for (int i = 0; i < members.Length; i++)
            if (members[i] != null && members[i].CharacterId == leaderId) return members[i].Image;
        return image;
    }

    /// <summary>
    /// FUN_140b3f610 (@0x140b3f610, gamerankingcli.cpp:2992): parses "yyyy-mm-dd hh:mm:ss" as local CMsTime seconds
    /// (UTC seconds of those calendar fields + <paramref name="zoneOffset"/>), matching SeasonDataTable.Time.
    /// </summary>
    public static long ParseDateString(string text, long zoneOffset)
    {
        if (string.IsNullOrEmpty(text) || text.Length < 19) return 0;
        int year = SliceInt(text, 0, 4);
        int month = SliceInt(text, 5, 2);
        int day = SliceInt(text, 8, 2);
        int hour = SliceInt(text, 11, 2);
        int minute = SliceInt(text, 14, 2);
        int second = SliceInt(text, 17, 2);
        if (year < 1900 || month is < 1 or > 12 || day is < 1 or > 31 || hour is < 0 or > 23 || minute is < 0 or > 59 || second is < 0 or > 59)
            return 0;
        var dt = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(day - 1).AddHours(hour).AddMinutes(minute).AddSeconds(second);
        return new DateTimeOffset(dt).ToUnixTimeSeconds() + zoneOffset;
    }

    static int SliceInt(string s, int start, int len) =>
        int.TryParse(s.AsSpan(start, len), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;

    /// <summary>
    /// CGameRankingData::Convert (@0x140b287b0, gamerankingcli.cpp:89-278): converts a decoded item to a dialog row,
    /// formatting dates/attack times/grade names and notifying image prefetch hooks.
    /// </summary>
    public static GameRankingRow Convert(
        int type,
        IGameRankingItem item,
        Func<long, string> formatTime = null,
        Func<int, int, string> formatAttackTime = null,
        Func<int, string> pvpGradeName = null,
        Action<long, string> prefetchProfile = null,
        Action<long, string> prefetchGuildMark = null,
        Func<long, string> formatLastPlayed = null)
    {
        var row = new GameRankingRow { Category = new GameRankingKey(type, 0, 0).Category() };
        if (item == null) return row;
        formatTime ??= unix => MailTexts.DateString(unix, 0);
        formatAttackTime ??= (m, s) => $"{m}:{s:00}";

        if (type is >= 0x0b and <= 0x0e && item is GuildTrophyRankItem gt)
        {
            row.GuildId = gt.GuildId;
            row.Rank = gt.Rank;
            row.Point = gt.Total;
            row.GuildName = gt.Name;
            row.GuildLeaderName = gt.LeaderName;
            row.Image = gt.Image;
            prefetchGuildMark?.Invoke(gt.GuildId, gt.Image);
        }
        else if (type is >= 0x15 and <= 0x18 && item is UserTrophyRankItem ut)
        {
            row.CharacterId = ut.CharacterId;
            row.Rank = ut.Rank;
            row.Point = ut.Total;
            row.Name = ut.Name;
            row.Image = ut.Image;
            prefetchProfile?.Invoke(ut.CharacterId, ut.Image);
        }
        else if (type is >= 0x1f and <= 0x22 && item is DarkStreamRankItem ds)
        {
            row.CharacterId = ds.CharacterId;
            row.Rank = ds.Rank;
            row.Point = ds.Score;
            row.Name = ds.Name;
            row.Date = formatTime(ds.Time);
            row.Image = ds.Image;
            prefetchProfile?.Invoke(ds.CharacterId, ds.Image);
        }
        else if (type is >= 0x29 and <= 0x2c && item is UserPvpRankItem up)
        {
            row.CharacterId = up.CharacterId;
            row.Rank = up.Rank;
            row.Point = up.Rating;
            row.Name = up.Name;
            row.Image = up.Image;
            prefetchProfile?.Invoke(up.CharacterId, up.Image);
        }
        else if (type is >= 0x33 and <= 0x36 && item is GuildPvpRankItem gp)
        {
            row.GuildId = gp.GuildId;
            row.Rank = gp.Rank;
            row.Point = gp.Score;
            row.GuildName = gp.Name;
            row.GuildLeaderName = gp.LeaderName;
            row.PvpGradeName = pvpGradeName?.Invoke(gp.Grade) ?? "";
            row.Image = gp.Image;
            prefetchGuildMark?.Invoke(gp.GuildId, gp.Image);
        }
        else if (type is >= 0x3d and <= 0x40 && item is UgcMapCommendationRankItem uc)
        {
            row.CharacterId = uc.CharacterId;
            row.Rank = uc.Rank;
            row.Point = uc.Commends;
            row.Name = uc.Name;
            row.HomeName = uc.HomeName;
            row.Image = uc.Image;
            row.AccountId = uc.AccountId;
            prefetchProfile?.Invoke(uc.CharacterId, uc.Image);
        }
        else if (type is (>= 0x47 and <= 0x48) or (>= 0x6f and <= 0x70) or (>= 0x8d and <= 0x8e) && item is BossCountRankItem bc)
        {
            row.CharacterId = bc.CharacterId;
            row.Rank = bc.Rank;
            row.Point = bc.Clears;
            row.Name = bc.Name;
            row.Image = bc.Image;
            prefetchProfile?.Invoke(bc.CharacterId, bc.Image);
        }
        else if (type is >= 0x51 and <= 0x5b && item is BossKillRecordRankItem bkr)
        {
            row.CharacterId = bkr.LeaderId;
            row.Rank = bkr.Rank;
            row.PartyLeaderName = bkr.LeaderName();
            row.Date = formatTime(bkr.Time);
            row.AttackTime = formatAttackTime(bkr.Seconds / 60, bkr.Seconds % 60);
            Array.Copy(bkr.Members, row.Members, 10);
        }
        else if (type is >= 0x65 and <= 0x68 && item is ArcadeRankItem ar)
        {
            row.CharacterId = ar.CharacterId;
            row.Rank = ar.Rank;
            row.Point = ar.Score;
            row.Name = ar.Name;
            row.Image = ar.Image;
            prefetchProfile?.Invoke(ar.CharacterId, ar.Image);
        }
        else if (type == 0x79 && item is BossDamageDateRankItem bdd)
        {
            row.CharacterId = bdd.LeaderId;
            row.Rank = bdd.Rank;
            row.PartyLeaderName = bdd.LeaderName();
            row.Date = formatTime(bdd.Time);
            row.Point = bdd.Damage;
            Array.Copy(bdd.Members, row.Members, 10);
        }
        else if (type is >= 0x83 and <= 0x84 && item is BossDamageAmountRankItem bda)
        {
            row.CharacterId = bda.LeaderId;
            row.Rank = bda.Rank;
            row.PartyLeaderName = bda.LeaderName();
            row.Date = formatTime(bda.Time);
            row.Point = bda.Damage;
            row.RankPoint = bda.RankPoint;
            row.Image = bda.LeaderImage();
            prefetchProfile?.Invoke(bda.LeaderId, row.Image);
            Array.Copy(bda.Members, row.Members, 10);
        }
        else if (type is >= 0x97 and <= 0xa2 && item is BossRumbleRecordRankItem brr)
        {
            row.CharacterId = brr.CharacterId;
            row.Rank = brr.Rank;
            row.PartyLeaderName = brr.Name;
            row.Date = formatTime(brr.Time);
            row.AttackTime = formatAttackTime(brr.Seconds / 60, brr.Seconds % 60);
            row.Image = brr.Image;
            prefetchProfile?.Invoke(brr.CharacterId, brr.Image);
            row.Members[0] = new GameRankingPartyMember { Name = brr.Name, Level = brr.Level, Job = brr.Job };
        }
        else if (type is (>= 0xab and <= 0xae) or (>= 0xbf and <= 0xc2) && item is SurvivalRankItem sv)
        {
            row.CharacterId = sv.CharacterId;
            row.Rank = sv.Rank;
            row.Point = sv.Rating;
            row.Name = sv.Name;
            row.Date = formatTime(sv.Time);
            row.PvpGradeName = pvpGradeName?.Invoke(sv.Grade) ?? "";
            row.Wins = sv.Wins;
            row.LastPlayed = formatLastPlayed?.Invoke(sv.Time) ?? "";
            row.Image = sv.Image;
            prefetchProfile?.Invoke(sv.CharacterId, sv.Image);
        }
        else if (type is >= 0xb5 and <= 0xb8 && item is WorldChampionRankItem wc)
        {
            row.CharacterId = wc.CharacterId;
            row.Rank = wc.Rank;
            row.Point = wc.Point;
            row.Name = wc.Name;
            row.Image = wc.Image;
            prefetchProfile?.Invoke(wc.CharacterId, wc.Image);
        }
        else if (type is >= 0xc9 and <= 0xcc && item is BossColosseumRankItem col)
        {
            row.CharacterId = col.CharacterId;
            row.Rank = col.Rank;
            row.Point = col.Rounds;
            row.AttackTime = formatAttackTime(col.Seconds / 60, col.Seconds % 60);
            row.Name = col.Name;
            row.Image = col.Image;
            prefetchProfile?.Invoke(col.CharacterId, col.Image);
        }
        return row;
    }

    struct ByteSpanReader
    {
        readonly byte[] buf;
        readonly long zoneOffset;
        int pos;

        public ByteSpanReader(byte[] buf, long zoneOffset)
        {
            this.buf = buf;
            this.zoneOffset = zoneOffset;
            pos = 0;
        }

        public int ReadInt32()
        {
            if (pos + 4 > buf.Length) throw new EndOfStreamException();
            int v = BitConverter.ToInt32(buf, pos);
            pos += 4;
            return v;
        }

        public long ReadInt64()
        {
            if (pos + 8 > buf.Length) throw new EndOfStreamException();
            long v = BitConverter.ToInt64(buf, pos);
            pos += 8;
            return v;
        }

        // FUN_140b3f4e0 (@0x140b3f4e0, gamerankingcli.cpp:2976): i32 byte length, then UTF-16LE bytes.
        public string ReadWideString()
        {
            int byteLen = ReadInt32();
            if (byteLen < 0 || pos + byteLen > buf.Length) throw new EndOfStreamException();
            if (byteLen == 0) return "";
            string s = Encoding.Unicode.GetString(buf, pos, byteLen);
            pos += byteLen;
            int nul = s.IndexOf('\0');
            return nul >= 0 ? s[..nul] : s;
        }

        public long ReadDate() => ParseDateString(ReadWideString(), zoneOffset);
    }
}

/// <summary>
/// CGameRankingCli (client/ms2/gamerankingcli.cpp, @0x140b2a790-0x140b2ce60): client cache, key builder, request
/// deduplication and delivery queue for POST /irrq.aspx ranking boards.
/// </summary>
public sealed class GameRankingClient
{
    /// <summary>CFeatureManager feature 0x3f (InGameRank, gamerankingcli.cpp:314,352,708).</summary>
    public const int Feature = 0x3f;
    /// <summary>CContentShutdown content 0x32 (gamerankingcli.cpp:706).</summary>
    public const int ShutdownContent = 0x32;
    /// <summary>Default answer lifetimes (DAT_1439f4d94 = 120 s, DAT_1439f4d98 = 60 min; InGameRank.cs:8).</summary>
    public const int DefaultPersonalSeconds = 120, DefaultBoardMinutes = 60;
    /// <summary>Fixed caps on cached board/personal responses with expired-first then oldest-first eviction (the client's ATL CAtlMap m_responses/m_personal are unbounded, gamerankingcli.cpp:766-776).</summary>
    public const int MaxCachedBoards = 128, MaxCachedPersonal = 128;

    readonly object gate = new();
    readonly Dictionary<GameRankingKey, GameRankingParam> inFlight = new();
    readonly Dictionary<GameRankingKey, GameRankingResponse> responses = new();
    readonly Dictionary<GameRankingKey, GameRankingResponse> personal = new();
    readonly List<GameRankingKey> pendingCached = new();
    GameRankingResponse pendingRows;
    GameRankingResponse pendingPersonal;
    GameRankingPage pendingSearch;
    int generation;
    int personalGeneration;

    /// <summary>DAT_1439f4d94 (seconds for personal/daily boards) and DAT_1439f4d98 (minutes for other boards).</summary>
    public int PersonalLifetimeSeconds { get; private set; } = DefaultPersonalSeconds;
    public int BoardLifetimeMinutes { get; private set; } = DefaultBoardMinutes;

    /// <summary>CFeatureManager::IsFeatureEnabled(0x3f).</summary>
    public Func<int, bool> FeatureEnabled = _ => true;
    /// <summary>CContentShutdown::Get(0x32).</summary>
    public Func<bool> ContentShutdown = () => false;
    /// <summary>GetServerTime() (unix seconds) and CMsTime::CalcZoneOffset.</summary>
    public Func<long> Now = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    public Func<long> ZoneOffset = () => MsTime.CalcZoneOffset;
    /// <summary>User identity: DAT_143ab2830 (server id), DAT_143ab2820 (account id), DAT_143ab2828 (character id).</summary>
    public Func<(int UserType, long AccountId, long CharacterId)> User = () => (0, 0, 0);
    /// <summary>CGuildManager::GetGuildId (0 when not in a guild).</summary>
    public Func<long> GuildId = () => 0;
    static string DefaultFormatTimeImpl(long unix) => MailTexts.DateString(unix, 0);
    static string DefaultFormatAttackTimeImpl(int m, int s) => $"{m}:{s:00}";
    static string DefaultPvpGradeNameImpl(int _) => "";
    static readonly Func<long, string> DefaultFormatTime = DefaultFormatTimeImpl;
    static readonly Func<int, int, string> DefaultFormatAttackTime = DefaultFormatAttackTimeImpl;
    static readonly Func<int, string> DefaultPvpGradeName = DefaultPvpGradeNameImpl;

    /// <summary>DungeonRoomTable::GetRoom(id) -> (groupType, gearScore) for Key::Category.</summary>
    public Func<int, (int GroupType, int GearScore)?> RoomLookup;
    /// <summary>CGameRankingData::Convert formatting and image prefetch hooks.</summary>
    public Func<long, string> FormatTime = DefaultFormatTime;
    public Func<int, int, string> FormatAttackTime = DefaultFormatAttackTime;
    public Func<int, string> PvpGradeName = DefaultPvpGradeName;
    /// <summary>A survival board player's last game as the time gone since it (unix time in), "" without a host.</summary>
    public Func<long, string> FormatLastPlayed;
    public Action<long, string> PrefetchProfile;
    public Action<long, string> PrefetchGuildMark;

    /// <summary>Resets scene-bound lookup and formatting delegates back to stateless defaults when a HUD leaves the tree.</summary>
    public void ResetHudBindings()
    {
        RoomLookup = null;
        FormatTime = DefaultFormatTime;
        FormatAttackTime = DefaultFormatAttackTime;
        PvpGradeName = DefaultPvpGradeName;
        FormatLastPlayed = null;
    }

    /// <summary>The time gone in its largest unit: common 0x3d2 with the days, 0x3d3 with the hours, 0x3d4 with the minutes, and
    /// 0x3d5 under a minute (s_guild_ui_offline_time_day, _hour, _min and _sec; the global client's own ids are 0x3e5 to 0x3e8).</summary>
    public static string LastPlayedText(long seconds, Func<int, string> common)
    {
        var gone = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return gone.Days > 0 ? Ms2.Quest.ClientFormat.Format(common(0x3d2) ?? "", gone.Days)
            : gone.Hours > 0 ? Ms2.Quest.ClientFormat.Format(common(0x3d3) ?? "", gone.Hours)
            : gone.Minutes > 0 ? Ms2.Quest.ClientFormat.Format(common(0x3d4) ?? "", gone.Minutes)
            : common(0x3d5) ?? "";
    }

    /// <summary>
    /// Off-thread HTTP POST to irrq.aspx (CSoapClient::RequestGameRanking, soapclient.cpp:176-241). Arguments:
    /// (requestBody, callback(resultCode, rawHttpReplyBytes)). Result 0 = HTTP 200 with compressed zlib bytes; non-zero = error.
    /// </summary>
    public Action<byte[], Action<int, byte[]>> PostWeb;

    /// <summary>DeliverRows (@0x140b2ca40): first page of an arrived board response.</summary>
    public event Action<GameRankingPage> RowsArrived;
    /// <summary>DeliverPersonal (@0x140b2cd50): a personal rank response arrived.</summary>
    public event Action PersonalArrived;
    /// <summary>DeliverSearch (@0x140b2cc10): a search page arrived.</summary>
    public event Action<GameRankingPage> SearchArrived;
    /// <summary>Raised in <see cref="Update"/> on the main thread when a board response is stored in cache (used by UIArcadeMainDialog's multi-board fetch).</summary>
    public event Action<GameRankingKey> BoardCached;

    /// <summary>Fast zero-allocation check for per-frame ticks (whether <see cref="Update"/> has pending deliveries).</summary>
    public bool HasPending
    {
        get
        {
            lock (gate) return pendingRows != null || pendingPersonal != null || pendingSearch != null || pendingCached.Count > 0;
        }
    }

    /// <summary>Current cached board and personal response counts (bounded by <see cref="MaxCachedBoards"/> / <see cref="MaxCachedPersonal"/>).</summary>
    public int CachedBoardCount { get { lock (gate) return responses.Count; } }
    public int CachedPersonalCount { get { lock (gate) return personal.Count; } }

    /// <summary>CGameRankingCli::OnPacket (@0x140b2ab70, gamerankingcli.cpp:350): updates answer lifetimes on mode 0x1f.</summary>
    public void OnPacket(InGameRankAnswer answer)
    {
        if (answer == null || !FeatureEnabled(Feature)) return;
        if (!answer.IsLifetimes) return;
        PersonalLifetimeSeconds = answer.PersonalSeconds;
        BoardLifetimeMinutes = answer.BoardMinutes;
    }

    /// <summary>CGameRankingCli::ClearPersonal (@0x140b2ab00, gamerankingcli.cpp:341; UISceneGame::vfunc_49, uiscenegame.cpp:215).</summary>
    public void ClearPersonal()
    {
        lock (gate)
        {
            personalGeneration++;
            personal.Clear();
            pendingPersonal = null;
            List<GameRankingKey> remove = null;
            foreach (var k in inFlight.Keys)
                if (GameRankingKey.IsPersonalType(k.Type)) (remove ??= new()).Add(k);
            if (remove != null)
                foreach (var k in remove) inFlight.Remove(k);
        }
    }

    /// <summary>CGameRankingCli::Clear (@0x140b2c7d0, gamerankingcli.cpp:798; UIServerListDialog, uiserverlistdialog.cpp:368).</summary>
    public void Clear()
    {
        lock (gate)
        {
            generation++;
            personalGeneration++;
            inFlight.Clear();
            responses.Clear();
            personal.Clear();
            pendingRows = null;
            pendingPersonal = null;
            pendingSearch = null;
            pendingCached.Clear();
        }
    }

    /// <summary>
    /// FUN_140b3e150 (@0x140b3e150, gamerankingcli.cpp:2846): the yyyymmdd ranking day (changes at 02:00 local time).
    /// </summary>
    public static int RankingDay(long unixNow, long zoneOffset)
    {
        var t = DateTimeOffset.FromUnixTimeSeconds(unixNow - zoneOffset).UtcDateTime;
        if (t.Hour < 2) t = t.AddDays(-1);
        return t.Year * 10000 + t.Month * 100 + t.Day;
    }

    /// <summary>
    /// FUN_140b3df90 (@0x140b3df90, gamerankingcli.cpp:2808): the yyyymm month <paramref name="months"/> before
    /// <paramref name="unixNow"/>.
    /// </summary>
    public static int YearMonthMinus(long unixNow, long zoneOffset, int months)
    {
        var t = DateTimeOffset.FromUnixTimeSeconds(unixNow - zoneOffset).UtcDateTime;
        int year = t.Year - months / 12;
        int month = t.Month - months % 12;
        if (month > 12) { year++; month -= 12; }
        else if (month < 1) { year--; month += 12; }
        return year * 100 + month;
    }

    /// <summary>CGameRankingCli::BuildKey (@0x140b2b870, gamerankingcli.cpp:481-590).</summary>
    public GameRankingKey BuildKey(int board, int sub, int mode, int date) => BuildKeyFor(Now(), ZoneOffset(), board, sub, mode, date);

    /// <summary>Stateless key builder matching CGameRankingCli::BuildKey (@0x140b2b870, gamerankingcli.cpp:481-590).</summary>
    public static GameRankingKey BuildKeyFor(long now, long zone, int board, int sub, int mode, int date) => board switch
    {
        1 => new GameRankingKey(0x0e, 0, RankingDay(now, zone)),
        2 => new GameRankingKey(0x18, 0, RankingDay(now, zone)),
        3 => mode == 0 ? new GameRankingKey(0x21, sub, 0) : new GameRankingKey(0x22, sub, date),
        4 => mode == 0 ? new GameRankingKey(0x2b, 0, 0) : new GameRankingKey(0x2c, 0, date),
        5 => mode == 0 ? new GameRankingKey(0x35, 0, 0) : new GameRankingKey(0x36, 0, date),
        6 => mode == 0 ? new GameRankingKey(0x3f, 0, 0) : new GameRankingKey(0x40, 0, YearMonthMinus(now, zone, mode)),
        7 or 8 or 9 or 0xf or 0x11 => new GameRankingKey(mode switch { 0 => 0x48, 1 => 0x51, 2 => 0x5b, _ => 0 }, sub, 0),
        10 => new GameRankingKey(mode == 0 ? 0x67 : 0x68, sub, date),
        0xb => new GameRankingKey(mode switch { 0 => 0x70, 1 => 0x79, 2 => 0x84, _ => 0 }, sub, 0),
        0xc => new GameRankingKey(mode switch { 0 => 0x8e, 1 => 0x97, 2 => 0xa2, _ => 0 }, sub, 0),
        0xd => sub == 4
            ? (mode == 0 ? new GameRankingKey(0xc1, sub, date) : new GameRankingKey(0xc2, sub, date))
            : (mode == 0 ? new GameRankingKey(0xad, sub, date) : new GameRankingKey(0xae, sub, date)),
        0xe => date == 0 ? new GameRankingKey(0xb7, 0, 0) : (mode == 0 ? new GameRankingKey(0xb7, sub, 0) : new GameRankingKey(0xb8, sub, date)),
        0x10 => mode == 0 ? new GameRankingKey(0xcb, sub, 0) : new GameRankingKey(0xcc, sub, date),
        _ => default,
    };

    /// <summary>CGameRankingCli::BuildMyRankKey (@0x140b2bbf0, gamerankingcli.cpp:595-700).</summary>
    public GameRankingKey BuildMyRankKey(int board, int sub, int mode, int date) => BuildMyRankKeyFor(Now(), ZoneOffset(), board, sub, mode, date);

    /// <summary>Stateless personal-key builder matching CGameRankingCli::BuildMyRankKey (@0x140b2bbf0, gamerankingcli.cpp:595-700).</summary>
    public static GameRankingKey BuildMyRankKeyFor(long now, long zone, int board, int sub, int mode, int date) => board switch
    {
        1 => new GameRankingKey(0x0c, 0, RankingDay(now, zone)),
        2 => new GameRankingKey(0x16, 0, RankingDay(now, zone)),
        3 => mode == 0 ? new GameRankingKey(0x1f, sub, 0) : new GameRankingKey(0x20, sub, date),
        4 => mode == 0 ? new GameRankingKey(0x29, 0, 0) : new GameRankingKey(0x2a, 0, date),
        5 => mode == 0 ? new GameRankingKey(0x33, 0, 0) : new GameRankingKey(0x34, 0, date),
        6 => mode == 0 ? new GameRankingKey(0x3d, 0, 0) : new GameRankingKey(0x3e, 0, YearMonthMinus(now, zone, mode)),
        7 or 8 or 9 or 0xf or 0x11 => new GameRankingKey(mode == 0 ? 0x47 : 0, sub, 0),
        10 => new GameRankingKey(mode == 0 ? 0x65 : 0x66, sub, date),
        0xb => new GameRankingKey(mode switch { 0 => 0x6f, 2 => 0x83, _ => 0 }, sub, 0),
        0xc => new GameRankingKey(mode switch { 0 => 0x8d, 2 => 0xa1, _ => 0 }, sub, 0),
        0xd => sub == 4
            ? (mode == 0 ? new GameRankingKey(0xbf, sub, date) : new GameRankingKey(0xc0, sub, date))
            : (mode == 0 ? new GameRankingKey(0xab, sub, date) : new GameRankingKey(0xac, sub, date)),
        0xe => date == 0 ? new GameRankingKey(0xb5, 0, 0) : (mode == 0 ? new GameRankingKey(0xb5, sub, 0) : new GameRankingKey(0xb6, sub, date)),
        0x10 => mode == 0 ? new GameRankingKey(0xc9, sub, 0) : new GameRankingKey(0xca, sub, date),
        _ => default,
    };

    /// <summary>The session is with a global server (<see cref="OwnerId"/>).</summary>
    public Func<bool> IsGms2 = () => false;

    /// <summary>CGameRankingCli::OwnerId (@0x140b2c6f0, gamerankingcli.cpp:780-794). The global client (GMS2 @0x1405d9f90) looks for the
    /// own row of board 0xd by the account too.</summary>
    public long OwnerId(int board)
    {
        if (board is 1 or 5) return GuildId();
        var (_, accountId, characterId) = User();
        if (board == 6 || board == 0xd && IsGms2()) return accountId;
        if (board is 2 or 3 or 4 or 7 or 8 or 9 or 0xf or 0x11 or 0xb or 0xc or 10 or 0xd or 0xe or 0x10)
            return characterId;
        return 0;
    }

    /// <summary>CGameRankingCli::QueryPrevious (@0x140b2ac30, gamerankingcli.cpp:363-385).</summary>
    public GameRankingResponse QueryPrevious(GameRankingKey key, bool checkValid)
    {
        bool isPersonal = GameRankingKey.IsPersonalType(key.Type);
        long now = Now();
        lock (gate)
        {
            var map = isPersonal ? personal : responses;
            if (!map.TryGetValue(key, out var resp)) return null;
            if (checkValid && !resp.IsValid(now, PersonalLifetimeSeconds, BoardLifetimeMinutes))
            {
                map.Remove(key);
                return null;
            }
            return resp;
        }
    }

    /// <summary>CGameRankingCli::Query (@0x140b2add0, gamerankingcli.cpp:389-402).</summary>
    public GameRankingPage Query(GameRankingKey key, int page, bool checkValid)
    {
        if (page <= 0) return null;
        lock (gate)
        {
            var resp = QueryPrevious(key, checkValid);
            return resp?.GetPage(page);
        }
    }

    /// <summary>CGameRankingCli::Search (@0x140b2af90, gamerankingcli.cpp:406-421).</summary>
    public GameRankingPage Search(GameRankingKey key, string name, bool checkValid)
    {
        if (string.IsNullOrEmpty(name)) return null;
        lock (gate)
        {
            var resp = QueryPrevious(key, checkValid);
            if (resp == null) return null;
            var page = resp.Search(name);
            if (page != null) pendingSearch = page;
            return page;
        }
    }

    /// <summary>CGameRankingCli::GetData (@0x140b2b1e0, gamerankingcli.cpp:425-443).</summary>
    public GameRankingRow GetData(GameRankingKey key, int rank, bool checkValid)
    {
        if (rank < 1 || rank > 200) return null;
        int pageNum = rank / 10 + (rank % 10 != 0 ? 1 : 0);
        var page = Query(key, pageNum, checkValid);
        var item = page?.GetItem(rank);
        return item == null ? null : ConvertItem(key.Type, item);
    }

    /// <summary>CGameRankingCli::Read (@0x140b2b440, gamerankingcli.cpp:447-477).</summary>
    public bool Read(GameRankingKey key, int pageNum, List<GameRankingRow> rows, string searchName, bool checkValid)
    {
        if (string.IsNullOrEmpty(searchName))
        {
            var page = Query(key, pageNum, checkValid);
            if (page == null) return false;
            for (int i = page.First; i <= page.Last; i++)
                if (page.GetItem(i) is { } item) rows.Add(ConvertItem(key.Type, item));
        }
        else
        {
            var page = Search(key, searchName, checkValid);
            if (page == null) return false;
            if (page.GetFirstItem() is { } item) rows.Add(ConvertItem(key.Type, item));
        }
        return true;
    }

    /// <summary>Converts an item using this client's formatting and image prefetch hooks (CGameRankingData::Convert).</summary>
    public GameRankingRow ConvertItem(int type, IGameRankingItem item) =>
        GameRankingCodec.Convert(type, item, FormatTime, FormatAttackTime, PvpGradeName, PrefetchProfile, PrefetchGuildMark, FormatLastPlayed);

    /// <summary>Creates a request parameter pre-filled with the current user's server/account/character ids (CGameRankingParam ctor).</summary>
    public GameRankingParam NewParam(GameRankingKey key, long targetId = 0, string search = "")
    {
        var (userType, accountId, characterId) = User();
        return new GameRankingParam
        {
            Key = key,
            UserType = userType,
            AccountId = accountId,
            CharacterId = characterId,
            TargetId = targetId,
            Search = search ?? "",
        };
    }

    /// <summary>
    /// CGameRankingCli::Request (@0x140b2bf30, gamerankingcli.cpp:704-713) + RequestWeb (:903-918): gates on content
    /// shutdown 0x32 and feature 0x3f, deduplicates in-flight requests by key, serializes the request body, and dispatches
    /// it via <see cref="PostWeb"/>.
    /// </summary>
    public bool Request(GameRankingParam param)
    {
        if (param == null || ContentShutdown() || !FeatureEnabled(Feature) || PostWeb == null) return false;
        GameRankingParam stored;
        int gen, pGen;
        lock (gate)
        {
            if (inFlight.ContainsKey(param.Key)) return false;
            stored = param.Clone();
            inFlight[param.Key] = stored;
            gen = generation;
            pGen = personalGeneration;
        }
        byte[] body = GameRankingCodec.WriteRequest(stored);
        PostWeb(body, (result, compressed) => ReceiveWeb(stored, result, compressed, gen, pGen));
        return true;
    }

    /// <summary>
    /// CGameRankingCli::ReceiveWeb (@0x140b2bff0, gamerankingcli.cpp:717-741) + CSoapClient::RequestGameRanking inflate
    /// (soapclient.cpp:223-239): removes the in-flight key, inflates and parses the reply, caches it and queues delivery.
    /// </summary>
    public void ReceiveWeb(GameRankingParam param, int result, byte[] compressedReply)
    {
        int gen, pGen;
        lock (gate)
        {
            gen = generation;
            pGen = personalGeneration;
        }
        ReceiveWeb(param, result, compressedReply, gen, pGen);
    }

    void ReceiveWeb(GameRankingParam param, int result, byte[] compressedReply, int gen, int pGen)
    {
        if (param == null) return;
        bool isPersonal = GameRankingKey.IsPersonalType(param.Key.Type);
        lock (gate)
        {
            if (gen != generation || (isPersonal && pGen != personalGeneration)) return;
            inFlight.Remove(param.Key);
        }
        if (result != 0) return;
        byte[] raw = GameRankingCodec.Inflate(compressedReply);
        if (raw == null) return;
        var response = GameRankingCodec.ParseResponse(param.Key.Type, raw, ZoneOffset());
        if (response == null) return;

        if (!string.IsNullOrEmpty(param.Search))
        {
            // ReceiveSearch (@0x140b2c340, gamerankingcli.cpp:745-762)
            lock (gate)
            {
                if (gen != generation) return;
                var prev = QueryPrevious(param.Key, false);
                if (prev != null)
                {
                    prev.Merge(param.Search, response);
                    pendingSearch = prev.Search(param.Search);
                }
                else
                {
                    pendingSearch = response.GetPage(1);
                }
            }
        }
        else
        {
            long now = Now();
            lock (gate)
            {
                if (gen != generation || (isPersonal && pGen != personalGeneration)) return;
                if (isPersonal)
                {
                    StoreResponse(personal, MaxCachedPersonal, param.Key, response, now);
                    pendingPersonal = response;
                }
                else
                {
                    StoreResponse(responses, MaxCachedBoards, param.Key, response, now);
                    pendingRows = response;
                    pendingCached.Add(param.Key);
                }
            }
        }
    }

    void StoreResponse(Dictionary<GameRankingKey, GameRankingResponse> map, int cap, GameRankingKey key, GameRankingResponse response, long now)
    {
        if (!map.ContainsKey(key) && map.Count >= cap)
        {
            List<GameRankingKey> expired = null;
            foreach (var kv in map)
                if (!kv.Value.IsValid(now, PersonalLifetimeSeconds, BoardLifetimeMinutes))
                    (expired ??= new()).Add(kv.Key);
            if (expired != null)
                foreach (var k in expired) map.Remove(k);
            while (map.Count >= cap)
            {
                bool found = false;
                GameRankingKey oldestKey = default;
                long oldestTime = long.MaxValue;
                foreach (var kv in map)
                {
                    if (!found || kv.Value.Time < oldestTime)
                    {
                        found = true;
                        oldestKey = kv.Key;
                        oldestTime = kv.Value.Time;
                    }
                }
                if (!found) break;
                map.Remove(oldestKey);
            }
        }
        map[key] = response;
    }

    /// <summary>
    /// CGameRankingCli::Update (@0x140b2a9b0, gamerankingcli.cpp:312-319): delivers pending rows, personal rank, search
    /// page, and cached-board notifications to listeners on the main thread when feature 0x3f is enabled.
    /// </summary>
    public void Update()
    {
        if (!FeatureEnabled(Feature)) return;
        GameRankingResponse rowsResp, personalResp;
        GameRankingPage searchPage;
        GameRankingKey[] cachedKeys = null;
        lock (gate)
        {
            rowsResp = pendingRows; pendingRows = null;
            personalResp = pendingPersonal; pendingPersonal = null;
            searchPage = pendingSearch; pendingSearch = null;
            if (pendingCached.Count > 0)
            {
                cachedKeys = pendingCached.ToArray();
                pendingCached.Clear();
            }
        }
        if (rowsResp != null)
        {
            var page = rowsResp.GetPage(1);
            if (page != null) RowsArrived?.Invoke(page);
        }
        if (personalResp != null) PersonalArrived?.Invoke();
        if (searchPage != null) SearchArrived?.Invoke(searchPage);
        if (cachedKeys != null && BoardCached is { } onCached)
        {
            for (int i = 0; i < cachedKeys.Length; i++)
                onCached(cachedKeys[i]);
        }
    }
}
