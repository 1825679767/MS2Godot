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

    /// <summary>The special ability type the exp helper asks for (HasSA((SAType)1)). The meso bonus (SAType 2) is handled
    /// by <see cref="AdditionalBuffList.PcBangBonusFlags"/> and <see cref="MesoChatLine.Format"/>.</summary>
    public const int ExpSpecialAbility = 1;

    /// <summary>FUN_141658fa0() &amp; PCBangAdditionalEffectExp != 0 for the own effect list (null: no effects, no flag).</summary>
    public static bool HasExpBonus(AdditionalBuffList own) =>
        own != null && (own.PcBangBonusFlags(EffectId, 1, 2) & 1) != 0;
}
