// Inbound 0x11E WorldChampion (GMS2 0x120): UIWorldChampionRewardDialog::OnPacket @0x140feb1b0 (uiworldchampionrewarddialog.cpp:243-250).
// Outbound 0xAF WorldChampion (GMS2 0xB1): SendWorldChampionMode8 @0x140feb5b0 and SendWorldChampionMode9 @0x140fec4c0.
using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

/// <summary>Inbound WorldChampion: u8 mode, then 8 the season and its rewards, 10 the next season's begin, 11 no season (no
/// body). Other modes are kept by their number only.</summary>
public abstract record WorldChampionMessage(byte Mode)
{
    public const byte SeasonMode = 8, NextSeasonMode = 10, NoSeasonMode = 11;

    public static WorldChampionMessage Read(ByteReader r)
    {
        byte mode = r.ReadByte();
        return mode switch
        {
            SeasonMode => WorldChampionSeason.ReadBody(r),
            NextSeasonMode => new WorldChampionNextSeason(r.ReadLong()),
            _ => new WorldChampionOther(mode),
        };
    }
}

/// <summary>Mode 8, OnSeasonRewardPacket @0x140feb2c0 (:253-267): u32 the season, i64 its start and end (unix seconds), u8 the
/// step count, u8 the current step, i32 the season's field, then the reward ids (i32 count, u32 each; the client asserts the
/// count is the step count).</summary>
public sealed record WorldChampionSeason(uint Season, long Start, long End, byte MaxStep, byte Step, int Field, uint[] Rewards)
    : WorldChampionMessage(SeasonMode)
{
    internal static WorldChampionSeason ReadBody(ByteReader r)
    {
        uint season = (uint)r.ReadInt();
        long start = r.ReadLong(), end = r.ReadLong();
        byte maxStep = r.ReadByte(), step = r.ReadByte();
        int field = r.ReadInt();
        var rewards = new uint[r.ReadCount(4, "WorldChampion reward")];
        for (int i = 0; i < rewards.Length; i++) rewards[i] = (uint)r.ReadInt();
        return new WorldChampionSeason(season, start, end, maxStep, step, field, rewards);
    }

    public bool Equals(WorldChampionSeason other) => other is not null && Season == other.Season && Start == other.Start
        && End == other.End && MaxStep == other.MaxStep && Step == other.Step && Field == other.Field
        && System.Linq.Enumerable.SequenceEqual(Rewards, other.Rewards);
    public override int GetHashCode() => System.HashCode.Combine(Season, Start, End, MaxStep, Step, Field, Rewards.Length);
}

/// <summary>Mode 10, OnNextSeasonPacket @0x140feb440 (:270-274): i64 the next season's begin.</summary>
public sealed record WorldChampionNextSeason(long Begin) : WorldChampionMessage(NextSeasonMode);

/// <summary>Mode 11 (no season) and the modes not read.</summary>
public sealed record WorldChampionOther(byte OtherMode) : WorldChampionMessage(OtherMode);

/// <summary>Outbound WorldChampion: u8 8 asks the season (the dialog's open), u8 9 the move to the season's field.</summary>
public sealed record WorldChampionRequest(byte Mode) : IOutPacket
{
    public const byte Open = 8, Move = 9;
    public Outbound Op => Outbound.WorldChampion;
    public void Write(ByteWriter w) => w.WriteByte(Mode);
}
