using System.Globalization;
using System.Text.RegularExpressions;
using Ms2.Net.Packets;
using Ms2.Net;
using Ms2.Quest;

namespace Ms2.Ui;

/// <summary>
/// CReservedWordTable::FUN_1416fb400 (reservedwordtable.cpp:283-331): the six maid words of a maid npc's text. The talk window runs it
/// over the page's text when the talk npc has a maid uid (cinematiccomponent.cpp:310-315) and over every answer
/// (CDistractorCinematicComponent::vfunc_6, :511-525); the monologue balloons and the craft window's lines run it too.
/// <list type="bullet">
/// <item>$OwnerName$: the maid's profile owner name, else its desc's, else common string 0x787 (also without a maid record).</item>
/// <item>$MaidName$: the npc's name (CNpc::GetName, <see cref="NpcName"/>).</item>
/// <item>$MaidSalary$: common string 0x7a6 (salary type 0, mesos) or 0x7a7 (merets) of the grouped amount.</item>
/// <item>$MaidEndDate$: the 0x798 format of the expiry; $MaidExtendDate$: the 0x799 format of the later of the expiry and the server
/// time, plus PeriodOfMaidEmployment days. Both empty without a record.</item>
/// <item>$MaidPassedDay$: the 0x7a5 format of CMaid::GetOverDays, its own singular / plural word picked by the count.</item>
/// </list>
/// The client leaves $MaidSalary$ as it is for a maid without a record or a property row, and the singular / plural word for a maid
/// that has not run out (GetOverDays -1). Here those are the empty text and the plural, so no raw word is shown.
/// The owner's name and the maid's are texts a player wrote, put into html (<see cref="Written"/>). The client replaces word after
/// word, so a name with "$MaidSalary$" in it shows the maid's salary; here the text is gone through once and a name stays as written.
/// </summary>
public static class MaidReservedWords
{
    /// <summary>What the words read from the tables.</summary>
    /// <param name="Common">GetStringCommon.</param>
    /// <param name="DescOwner">CMaidDescTable::Find(maid id)'s owner name, null for no row.</param>
    /// <param name="Info">CMaidInfoTable::Find(maid id)'s salary type and salary, null for no row.</param>
    /// <param name="EmploymentDays">Client::Constants PeriodOfMaidEmployment (+0x50d0, constantsblocks.cpp:965).</param>
    public sealed record Source(Func<int, string> Common, Func<int, string> DescOwner, Func<int, (int SalaryType, int Salary)?> Info, int EmploymentDays = 30)
    {
        public static Source Of(GameTables tables) =>
            new(tables.Common, id => tables.MaidDesc(id)?.OwnerName, tables.MaidInfo, tables.PeriodOfMaidEmployment);
    }

    /// <summary>CNpc::GetName (@0x141093310): the maid's own name when its profile has one, else the npc's (<paramref name="tableName"/>).</summary>
    public static string NpcName(MaidRecord maid, string tableName) =>
        !string.IsNullOrEmpty(maid?.Profile?.Name) ? maid.Profile.Name : tableName ?? "";

    /// <summary>CMaid::GetOverDays (@0x14067db20): the whole days since the expiry, at least 1; -1 while the maid is employed.</summary>
    public static int OverDays(MaidRecord maid, long now) =>
        now > maid.ExpireTime ? (int)Math.Max(1, (now - maid.ExpireTime) / 86400) : -1;

    /// <param name="text">The text.</param>
    /// <param name="maid">The npc's CNpc::GetMaid record, null for none.</param>
    /// <param name="npcName">The npc's name (<see cref="NpcName"/>).</param>
    /// <param name="source">The tables.</param>
    /// <param name="now">GetServerTime, unix seconds.</param>
    public static string Replace(string text, MaidRecord maid, string npcName, Source source, long now)
    {
        if (string.IsNullOrEmpty(text) || text.IndexOf('$') < 0) return text;
        return Words.Replace(text, m => m.ValueSpan switch
        {
            "$OwnerName$" => !string.IsNullOrEmpty(maid?.Profile?.OwnerName) ? Written(maid.Profile.OwnerName)
                : maid != null && source.DescOwner(maid.MaidId) is { } d ? d : source.Common(0x787) ?? "",
            "$MaidSalary$" => maid != null && source.Info(maid.MaidId) is { } info
                ? ClientFormat.Format(source.Common(info.SalaryType == 0 ? 0x7a6 : 0x7a7) ?? "", NumberText.Group(info.Salary.ToString(CultureInfo.InvariantCulture)))
                : "",
            "$MaidName$" => Written(npcName),
            "$MaidEndDate$" => maid == null ? "" : Date(source, 0x798, maid.ExpireTime),
            "$MaidExtendDate$" => maid == null ? "" : Date(source, 0x799, Math.Max(maid.ExpireTime, now) + source.EmploymentDays * 86400L),
            _ => PassedDays(source, maid == null ? 0 : OverDays(maid, now)),
        });
    }

    static readonly Regex Words = new(@"\$(?:OwnerName|MaidSalary|MaidName|MaidEndDate|MaidExtendDate|MaidPassedDay)\$", RegexOptions.CultureInvariant);

    /// <summary>A name a player wrote, as html that shows it letter for letter ("&amp;lt;" too).</summary>
    static string Written(string name) => PlayerText.Escape((name ?? "").Replace("&", "&amp;"));

    static string PassedDays(Source source, int days) => CountWord(ClientFormat.Format(source.Common(0x7a5) ?? "", days), days);

    static string Date(Source source, int id, long time)
    {
        var t = MsTime.LocalTm(time);
        return ClientFormat.Format(source.Common(id) ?? "", t.Year, t.Month, t.Day, t.Hour, t.Minute);
    }

    /// <summary>FUN_1416fc710 (reservedwordtable.cpp:483-513): the first "$singular:a,plural:b$" of a text becomes a for the count 1
    /// and b for a larger one. The client leaves it for 0 and below; here that is b.</summary>
    internal static string CountWord(string text, int count)
    {
        int first = text.IndexOf('$');
        int second = first < 0 ? -1 : text.IndexOf('$', first + 1);
        if (second < 0) return text;
        string token = text[first..(second + 1)], pick = "";
        foreach (string item in token.Trim('$').Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = item.Split(':', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && parts[0].Equals(count == 1 ? "singular" : "plural", StringComparison.OrdinalIgnoreCase)) pick = parts[1];
        }
        return pick.Length == 0 ? text : text.Replace(token, pick);
    }
}
