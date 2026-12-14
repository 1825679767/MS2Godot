using Ms2.Quest;

namespace Ms2.Ui.Items;

public sealed partial class ItemTooltip
{
    /// <summary>
    /// ASTooltip::FUN_1409e25e0 (astooltip.cpp:323), the tooltip of a mail attachment or ad slot (MailItemSlot::vfunc_0,
    /// mailitemslot.cpp:84): <see cref="Fill"/>, then <see cref="SetMailUsePeriod"/> with the slot's value (minutes). False
    /// when the item has no tooltip.
    /// </summary>
    public bool FillMailSlot(Item item, uint minutes)
    {
        if (!Fill(item)) return false;
        SetMailUsePeriod(item, minutes);
        return true;
    }

    /// <summary>
    /// ASTooltip::FUN_1409cf010 (astooltip.cpp:1929): "itemUsePeriod" of a slot's value in minutes (above 0) as
    /// "{days}{ hours}{ minutes}" (s_item_word_d / _h / _m, 0xc5 / 0xc6 / 199), wrapped by the PC cafe text (0xc3), the maid text
    /// (0xc4) or the plain one (0xc2). Unlike <see cref="SetUsePeriodMinutes"/> these are the mail's own strings.
    /// </summary>
    public void SetMailUsePeriod(Item item, uint minutes)
    {
        var d = item?.Data;
        if (d == null || minutes == 0) return;
        long seconds = (uint)(minutes * 60u);                                           // __time64_t from an unsigned product
        long days = seconds / 86400, hours = seconds / 3600 % 24, mins = seconds / 60 % 60;   // ATL::CTimeSpan
        string dayText = "", hourText = "", minuteText = "";
        if (days > 0) dayText = ClientFormat.Format(Tables.Common(0xc5), days);
        if (hours > 0)
        {
            hourText = ClientFormat.Format(Tables.Common(0xc6), hours);
            if (days > 0) hourText = " " + hourText;
        }
        if (mins > 0)
        {
            minuteText = ClientFormat.Format(Tables.Common(199), mins);
            if (days > 0 || hours > 0) minuteText = " " + minuteText;
        }
        string period = dayText + hourText + minuteText;
        int wrap = d.PCBang ? 0xc3 : d.HasMaidId ? 0xc4 : 0xc2;
        Data["itemUsePeriod"] = ClientFormat.Format(Tables.Common(wrap), period);
    }
}
