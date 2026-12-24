// Inbound 0x12B HideAndSeek (GMS2 0x12D): CSceneStateGame::OnHideAndSeek @0x14173e5b0 (scenestategame.cpp:5208).
using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

/// <summary>Inbound HideAndSeek: u8 mode, then a mode's body (modes 0-8, scenestategame.cpp:5210-5368). The global client (0x140c2c350)
/// has no hidden props: its modes 1-7 are our 2-8 with the same bodies, except that the watch dialog has no fold flag. The
/// messages keep our numbers.</summary>
public abstract record HideAndSeekMessage(byte Mode)
{
    public const byte InfoMode = 0, HidePropsMode = 1, LifeBarMode = 2, EndMode = 3, LifeMode = 4,
        AddSkillSetMode = 5, RemoveSkillSetMode = 6, WatchMode = 7, ResultMode = 8;

    public static HideAndSeekMessage Read(ByteReader r, ProtocolProfile profile)
    {
        bool gms2 = profile?.IsGms2 == true;
        byte mode = r.ReadByte();
        if (gms2 && mode is >= 1 and < byte.MaxValue) mode++;
        return mode switch
        {
            InfoMode => HideAndSeekInfo.ReadBody(r),
            HidePropsMode => HideAndSeekHideProps.ReadBody(r),
            LifeBarMode => new HideAndSeekLifeBar(r.ReadInt(), r.ReadUShort(), r.ReadInt(), r.ReadInt(), r.ReadInt()),
            EndMode => new HideAndSeekEnd(r.ReadInt()),
            LifeMode => new HideAndSeekLife(r.ReadInt(), r.ReadInt(), r.ReadInt()),
            AddSkillSetMode => new HideAndSeekSkillSet(AddSkillSetMode, r.ReadInt(), r.ReadInt(), true),
            RemoveSkillSetMode => new HideAndSeekSkillSet(RemoveSkillSetMode, r.ReadInt(), r.ReadInt(), false),
            WatchMode => new HideAndSeekWatch(r.ReadInt(), r.ReadInt(), r.ReadBool(), !gms2 && r.ReadBool()),
            ResultMode => new HideAndSeekResult(r.ReadInt(), r.ReadInt(), r.ReadInt(), r.ReadInt(), r.ReadInt()),
            _ => new HideAndSeekOther(mode),
        };
    }
}

/// <summary>Mode 0: i32 the player's id (WorldService::FindPCById), then HideAndSeek::Info::FUN_14050a320
/// (commonfiles/hideandseek.cpp:120-131): bool m_18 (in the game), bool m_19 (caught), bool m_1a, i64 m_20 (the exp),
/// i32 m_28 (the kills), u8 m_2c (the team), and an i32 m_30 when the team is 1.</summary>
public sealed record HideAndSeekInfo(int ObjectId, bool InGame, bool Caught, bool Flag3, long Exp, int Kills, byte Team, int HiderValue)
    : HideAndSeekMessage(InfoMode)
{
    internal static HideAndSeekInfo ReadBody(ByteReader r)
    {
        int id = r.ReadInt();
        bool inGame = r.ReadBool(), caught = r.ReadBool(), flag3 = r.ReadBool();
        long exp = r.ReadLong();
        int kills = r.ReadInt();
        byte team = r.ReadByte();
        // the client keeps the PC's previous m_30 when the team is not 1 (hideandseek.cpp:129-130); a record holds 0 there and
        // nothing reads HiderValue yet
        int hider = team == 1 ? r.ReadInt() : 0;
        return new HideAndSeekInfo(id, inGame, caught, flag3, exp, kills, team, hider);
    }
}

/// <summary>Mode 1 (scenestategame.cpp:5226-5235): u8 count, count x u8 ObjectSearchIndex prop ids passed to
/// WorldService::HideEntities (@0x141bda290, worldservice_1.cpp:8713).</summary>
public sealed record HideAndSeekHideProps(byte[] PropIds) : HideAndSeekMessage(HidePropsMode)
{
    internal static HideAndSeekHideProps ReadBody(ByteReader r)
    {
        int count = r.ReadByte();
        var ids = count == 0 ? System.Array.Empty<byte>() : new byte[count];
        for (int i = 0; i < count; i++) ids[i] = r.ReadByte();
        return new HideAndSeekHideProps(ids);
    }
}

/// <summary>Mode 2 (scenestategame.cpp:5237-5272): i32 player object id, u16 type (2 seeker, else hider), i32 init, i32 life,
/// i32 max. For the own PC only: configures UIMainPlayerInfo (slot mode 1 for type 2, hide reason 2 otherwise), positions and
/// opens UIArcadeLifeBar (0x4efc), and unloads/hides UIUpperHpBar (0x4e3d).</summary>
public sealed record HideAndSeekLifeBar(int ObjectId, ushort Type, int Init, int Life, int Max) : HideAndSeekMessage(LifeBarMode);

/// <summary>Mode 3 (scenestategame.cpp:5274-5287): i32 the player's id. For the own PC only: the main player info leaves its hide and
/// seek slot mode (SetHideAndSeekSlotMode(false), SetHideReason(2, true)) and the life bar 0x4efc closes. The arcade games end with it
/// too.</summary>
public sealed record HideAndSeekEnd(int ObjectId) : HideAndSeekMessage(EndMode);

/// <summary>Mode 4 (scenestategame.cpp:5289-5300): i32 player object id, i32 life, i32 max. For the own PC only:
/// UIArcadeLifeBar::SetLife.</summary>
public sealed record HideAndSeekLife(int ObjectId, int Life, int Max) : HideAndSeekMessage(LifeMode);

/// <summary>Modes 5 and 6 (scenestategame.cpp:5302-5323): i32 player object id, i32 skillSetId. For the own PC only:
/// AddSkillSet (mode 5) or RemoveSkillSet (mode 6) followed by ApplySkillSet.</summary>
public sealed record HideAndSeekSkillSet(byte OpMode, int ObjectId, int SkillSetId, bool Add) : HideAndSeekMessage(OpMode);

/// <summary>Mode 7 (scenestategame.cpp:5318-5340): i32 the player's id, i32 the value, bool show, bool the fold flag. For the
/// own PC only: show sets the watch dialog's value, character and flag and opens it (0x4f91), else closes it.</summary>
public sealed record HideAndSeekWatch(int ObjectId, int Value, bool Show, bool Flag) : HideAndSeekMessage(WatchMode);

/// <summary>Mode 8 (scenestategame.cpp:5349-5365): i32 the player's id, i32 the round, i32 the winner reward item, i32 a value the
/// dialog keeps and never reads, i32 the reward count. For the own PC only: UIHideAndSeekResultDialog::SetResult, then OpenDialog 0x4f92.</summary>
public sealed record HideAndSeekResult(int ObjectId, int Round, int ItemId, int Unused, int Count) : HideAndSeekMessage(ResultMode);

/// <summary>Unknown HideAndSeek mode.</summary>
public sealed record HideAndSeekOther(byte OtherMode) : HideAndSeekMessage(OtherMode);
