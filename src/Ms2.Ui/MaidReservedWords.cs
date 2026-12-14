using Ms2.Net.Packets;
using Ms2.Net;
using Ms2.Quest;

namespace Ms2.Ui;

/// <summary>
/// CReservedWordTable::FUN_1416fb400 (reservedwordtable.cpp:283): the maid words of a maid npc's text. $OwnerName$ is the
/// maid's profile owner name, else its desc's, else common string 0x787 (also without a maid record); $MaidName$ the npc's
/// name (CNpc::GetName); $MaidEndDate$ the 0x798 format of the maid's expiry, empty without a record.
/// STILL-OPEN: $MaidSalary$, $MaidExtendDate$ and $MaidPassedDay$ (the salary table, the extend-days constant and
/// CMaid::GetOverDays) stay as written.
/// </summary>
public static class MaidReservedWords
{
    /// <param name="text">The text.</param>
    /// <param name="maid">The npc's CNpc::GetMaid record, null for none.</param>
    /// <param name="npcName">The npc's name.</param>
    /// <param name="common">The common strings.</param>
    /// <param name="descOwner">MaidDescTable::Find(maid id)'s owner name, null for no desc.</param>
    public static string Replace(string text, MaidRecord maid, string npcName, Func<int, string> common, Func<int, string> descOwner)
    {
        if (string.IsNullOrEmpty(text) || text.IndexOf('$') < 0) return text;
        string owner = !string.IsNullOrEmpty(maid?.Profile?.OwnerName) ? maid.Profile.OwnerName
            : maid != null && descOwner?.Invoke(maid.MaidId) is { } d ? d : common(0x787) ?? "";
        text = text.Replace("$OwnerName$", owner);
        text = text.Replace("$MaidName$", npcName ?? "");
        string end = "";
        if (maid != null && text.Contains("$MaidEndDate$"))
        {
            var t = MsTime.LocalTm(maid.ExpireTime);
            end = ClientFormat.Format(common(0x798) ?? "", t.Year, t.Month, t.Day, t.Hour, t.Minute);
        }
        return text.Replace("$MaidEndDate$", end);
    }
}
