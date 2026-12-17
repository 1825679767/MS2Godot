using System;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIWorldShareInfoEventListener::FUN_1413612c0 (@0x1413612c0, uiworldshareinfoeventlistener.cpp:225-245):
/// formats the meso gain / loss chat line (0x2c3 s_msg_take_meso, 0x2c4 s_msg_consume_meso), appending the PC cafe
/// bonus suffix (0x2c5 s_msg_take_pcbang) when delta &gt; 0, kind is 0x15 or 0xea61, and the local PC's PC bang bonus
/// flags (m_nFF9, AdditionalCliList::OnPCBangEffectAdded) match PCBangAdditionalEffectMeso.
/// </summary>
public static class MesoChatLine
{
    public const int GainStringId = 0x2c3;
    public const int LossStringId = 0x2c4;
    public const int PcBangSuffixStringId = 0x2c5;
    public const int PcBangKind1 = 0x15;
    public const int PcBangKind2 = 0xea61;
    public const uint DefaultPcBangEffectId = 100000006u;
    public const uint DefaultPcBangExpFlag = 1u;
    public const uint DefaultPcBangMesoFlag = 2u;

    public static string Format(long delta, int kind, byte pcBangFlags, uint pcBangMesoFlag, Func<int, string> common)
    {
        if (delta == 0 || common == null) return null;
        string num = AchieveTexts.Group(Math.Abs(delta));
        if (delta > 0)
        {
            string text = ClientFormat.Format(common(GainStringId) ?? "", num);
            if ((pcBangFlags & pcBangMesoFlag) != 0 && (kind == PcBangKind1 || kind == PcBangKind2))
                text += ClientFormat.Format(common(PcBangSuffixStringId) ?? "", num);
            return text;
        }
        return ClientFormat.Format(common(LossStringId) ?? "", num);
    }
}
