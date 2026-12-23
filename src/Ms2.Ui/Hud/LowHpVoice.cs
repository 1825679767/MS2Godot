using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>
/// The own character's spoken warning at 30 % health: the sound part of CSceneStateGame::OnStat (@0x1417176b0,
/// scenestategame.cpp:9424-9489). It runs for the own Stat packet only, so the health a login, a map change or a revival on another
/// map brings with the new character (FieldAddUser) plays nothing. The sound is a voice by gender and job in table/systemsound.xml.
/// </summary>
public static class LowHpVoice
{
    /// <summary>The sound on the way down through 30 % (DAT_143ae7968, :1213).</summary>
    public const string DangerSound = "system_notice_warningDanger";
    /// <summary>The sound of every other health change at or under 30 % (DAT_143ae7970, :1199). Neither data set has a row of
    /// this name, so the client asks for it and nothing plays.</summary>
    public const string StaysLowSound = "notice_battle_hp_10percent";

    /// <summary>The three values of the health stat (GetStat(0..2, 4)): the maximum, the base and the current health.</summary>
    public readonly record struct Health(long Max, long Base, long Now)
    {
        /// <summary>The health <paramref name="me"/> has now.</summary>
        public static Health Of(MyCharacter me) =>
            new(me.Stats0[PlayerStat.Health], me.Stats1[PlayerStat.Health], me.Stats2[PlayerStat.Health]);
    }

    /// <summary>
    /// The sound one own Stat packet plays, null for none (:9465-9476): one of the three values changed and the character lives;
    /// then <see cref="DangerSound"/> when the health was at or over 30 % of the new maximum and is now at or under it, else
    /// <see cref="StaysLowSound"/> at or under it. The product is a float, as the client's.
    /// </summary>
    public static string SoundFor(Health before, Health now)
    {
        if (before == now || now.Now <= 0) return null;
        float threshold = now.Max * 0.3f;
        if (threshold <= before.Now && threshold >= now.Now) return DangerSound;
        return now.Now <= threshold ? StaysLowSound : null;
    }
}
