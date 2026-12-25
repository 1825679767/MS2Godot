using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The message box of a notice on the way into a server (EntryNotice; CSceneStateMulti::OnNotice, scenestatemulti.cpp:689).</summary>
[DataFixture]
public class EntryNoticeBoxTests
{
    static GameTables Tables() => GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
    static NoticeMessage Plain(byte kind, ushort flags, string text) => new(kind, flags, new StringIdText(false, 0, 0, Array.Empty<string>(), text), 0, 0);
    static MessageBoxData Box(NoticeMessage n, string language = "en", bool gms2 = false) => EntryNotice.Build(n, gms2, Tables(), language, "Me");

    [Test, GameData]
    public void TheTextIsTheServers()
    {
        foreach (byte kind in new byte[] { 4, 5 })
        {
            var box = Box(Plain(kind, 0x40, "Try again later."));
            Assert.That((box.Msg, box.Extra), Is.EqualTo(("Try again later.", "")), $"kind {kind}");
        }
    }

    /// <summary>A text in several languages: a kind 4 shows the client's; a kind 5 text is shown as it is.</summary>
    [Test, GameData]
    public void AKindFourTextIsInTheClientsLanguage()
    {
        const string text = "<ms2><v KR=\"k\" EN=\"e\" DE=\"d\"/></ms2>";
        Assert.That(Box(Plain(4, 0x40, text), "en").Msg, Is.EqualTo("e"));
        Assert.That(Box(Plain(4, 0x40, text), "de").Msg, Is.EqualTo("d"));
        Assert.That(Box(Plain(5, 0x40, text), "en").Msg, Is.EqualTo(text));
    }

    /// <summary>An id is a common string of the server's own table: the two tables give the same key other numbers.</summary>
    [Test, GameData]
    public void AnIdIsReadInTheServersOwnTable()
    {
        const string key = "s_move_err_no_server";
        string want = Tables().Common(key);
        Assume.That(want, Is.Not.Null.And.Not.Empty);
        foreach (bool gms2 in new[] { false, true })
        {
            Func<int, string> keyOf = gms2 ? Ms2.Formats.Text.Gms2CommonStringIds.Key : Ms2.Formats.Text.CommonStringIds.Key;
            int id = Enumerable.Range(0, 5000).First(i => keyOf(i) == key);
            var n = new NoticeMessage(5, 0x40, new StringIdText(true, 1, id, Array.Empty<string>(), ""), 0, 0);
            Assert.That(Box(n, gms2: gms2).Msg, Is.EqualTo(want), gms2 ? "GMS2" : "KMS");
        }
    }

    [Test, GameData]
    public void OnlyTheMaintenanceNoticeHasTheExit()
    {
        Assert.That(Box(Plain(4, 0x80, "a")).Extra, Is.EqualTo(NoticeController.MaintenanceExitTag));
        Assert.That(Box(Plain(4, 0x80 | 0x40, "a")).Extra, Is.Empty);
        Assert.That(Box(Plain(5, 0x80 | 0x40, "a")).Extra, Is.Empty);
    }

    /// <summary>No text here: no empty box, the caller says what it says without a notice.</summary>
    [Test, GameData]
    public void NoTextIsNoBox()
    {
        Assert.That(Box(Plain(5, 0x40, "")), Is.Null);
        Assert.That(Box(new NoticeMessage(5, 0x40, new StringIdText(true, 1, 999999, Array.Empty<string>(), ""), 0, 0)), Is.Null);
    }
}
