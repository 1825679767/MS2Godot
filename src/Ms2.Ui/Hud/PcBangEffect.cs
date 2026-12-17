using Ms2.Ui.Skills;

namespace Ms2.Ui.Hud;

/// <summary>
/// The local PC's PC cafe bonus flags (PC::FUN_141658fa0, +0xff9): AdditionalCliList::OnPCBangEffectAdded (@0x140973f40,
/// additionalcli_2.cpp:1294-1305) clears them and, for the additional effect of the client constant PCBangAdditionalEffectID,
/// sets the exp bit (the constant PCBangAdditionalEffectExp, 1) when the effect's level data holds special ability type 1 and the
/// meso bit (PCBangAdditionalEffectMeso, 2) for type 2; OnPCBangEffectRemoved (@0x140974090) clears them. Read from the own effect
/// list, the flags hold while that effect does.
/// </summary>
public static class PcBangEffect
{
    /// <summary>ClientConstants PCBangAdditionalEffectID (Define default 100000006, unit_1402ab440_constantsblocks.cpp:988).</summary>
    public const uint EffectId = 100000006;

    /// <summary>The special ability types the effect's level data is asked for (HasSA((SAType)1) exp, HasSA((SAType)2) meso).</summary>
    public const int ExpSpecialAbility = 1, MesoSpecialAbility = 2;

    /// <summary>FUN_141658fa0() &amp; PCBangAdditionalEffectExp != 0 for the own effect list (null: no effects, no flag).</summary>
    public static bool HasExpBonus(AdditionalBuffList own) => HasBonus(own, ExpSpecialAbility);

    /// <summary>FUN_141658fa0() &amp; PCBangAdditionalEffectMeso != 0 for the own effect list (null: no effects, no flag).</summary>
    public static bool HasMesoBonus(AdditionalBuffList own) => HasBonus(own, MesoSpecialAbility);

    static bool HasBonus(AdditionalBuffList own, int specialAbility)
    {
        if (own == null) return false;
        foreach (var b in own.Buffs)
            if (b.Id == EffectId && b.LevelData?.SpecialAbilities is { } sa && sa.ContainsKey(specialAbility)) return true;
        return false;
    }

    /// <summary>FUN_1413612c0 (uiworldshareinfoeventlistener.cpp:225-247): formats a meso change chat line (0x2c3 gain, 0x2c4
    /// loss) and appends s_msg_take_pcbang (0x2c5) to a gain of kind 0x15 or 0xea61 when <paramref name="pcBangMeso"/> holds.</summary>
    public static string FormatMesoLine(long delta, int kind, bool pcBangMeso, Func<int, string> common)
    {
        if (delta == 0) return null;
        string num = AchieveTexts.Group(Math.Abs(delta));
        if (delta > 0)
        {
            string text = Ms2.Quest.ClientFormat.Format(common(0x2c3), num);
            if (pcBangMeso && (kind == 0x15 || kind == 0xea61))
                text += Ms2.Quest.ClientFormat.Format(common(0x2c5), num);
            return text;
        }
        return Ms2.Quest.ClientFormat.Format(common(0x2c4), num);
    }
}
