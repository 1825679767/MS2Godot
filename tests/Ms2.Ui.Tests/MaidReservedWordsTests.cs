using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>CReservedWordTable::FUN_1416fb400 (reservedwordtable.cpp:283): a maid npc's reserved words.</summary>
public class MaidReservedWordsTests
{
    static string Common(int id) => id switch { 0x787 => "the owner", 0x798 => "{0}-{1}-{2} {3}:{4}", _ => null };

    static MaidRecord Maid(long expire, MaidProfile profile) =>
        new(0, 0, 9, 0, 0, 0, 0, 3, 0, 50, 1, 0, expire, Array.Empty<int>(), profile);

    [Test]
    public void TheOwnerComesFromTheProfileThenTheDescThenTheCommonString()
    {
        const string t = "From $OwnerName$ to $MaidName$.";
        Assert.That(MaidReservedWords.Replace(t, Maid(0, new MaidProfile(OwnerName: "Mia")), "Cleo", Common, id => "desc"), Is.EqualTo("From Mia to Cleo."));
        Assert.That(MaidReservedWords.Replace(t, Maid(0, MaidProfile.Empty), "Cleo", Common, id => id == 3 ? "desc" : null), Is.EqualTo("From desc to Cleo."));
        Assert.That(MaidReservedWords.Replace(t, Maid(0, MaidProfile.Empty), "Cleo", Common, id => null), Is.EqualTo("From the owner to Cleo."));
        Assert.That(MaidReservedWords.Replace(t, null, "Cleo", Common, id => "desc"), Is.EqualTo("From the owner to Cleo."), "no GetMaid record");
    }

    [Test]
    public void TheEndDateIsTheExpiryOrEmptyWithoutAMaid()
    {
        var expire = new DateTimeOffset(2026, 12, 13, 8, 30, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        var end = MsTimeEnd(expire);
        Assert.That(MaidReservedWords.Replace("until $MaidEndDate$", Maid(expire, MaidProfile.Empty), "x", Common, null), Is.EqualTo("until " + end));
        Assert.That(MaidReservedWords.Replace("until $MaidEndDate$", null, "x", Common, null), Is.EqualTo("until "));
        Assert.That(MaidReservedWords.Replace("no words", null, "x", Common, null), Is.EqualTo("no words"));
    }

    static string MsTimeEnd(long expire)
    {
        var t = Ms2.Net.MsTime.LocalTm(expire);
        return $"{t.Year}-{t.Month}-{t.Day} {t.Hour}:{t.Minute}";
    }
}
