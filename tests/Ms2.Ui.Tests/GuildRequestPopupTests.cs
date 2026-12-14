using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>UIGuildDialog::OnAcceptGuildMemeberPopupMenu (uiguilddialog.cpp:1379): the join request list's right click opens the
/// 0x4e39 menu by name through FUN_141a7f090 (flags 0x3f3fe, type 0, no info string); the menu itself is in
/// HudTests.GuildRequest.</summary>
public class GuildRequestPopupTests
{
    [Test]
    public void TheCallbackPassesThePositionTheParsedIdAndTheName()
    {
        var c = new GuildDialogController(GuildDialogTests.InGuild());
        var got = new List<(float, float, long, string)>();
        c.RequestPopupRequested += (x, y, id, name) => got.Add((x, y, id, name));
        Assert.That(c.OnCallback("OnAcceptGuildMemeberPopupMenu", new object[] { 10.0, 20.0, "77", "Asker" }), Is.True);
        Assert.That(c.OnCallback("onAcceptGuildMemeberPopupMenu", Array.Empty<object>()), Is.True, "no arguments: nothing, return 1");
        Assert.That(got, Is.EqualTo(new[] { (10f, 20f, 77L, "Asker") }));
    }

    /// <summary>OnSearchGuildMasterPopupMenu (uiguilddialog.cpp:1313): the position, the name, and the master's id from the search
    /// result of that master name (FindSearchResultByName, case-sensitive); no result still opens the menu, with id 0.</summary>
    [Test]
    public void TheMasterCallbackLooksTheMasterUpInTheSearchResults()
    {
        var b = new Ms2.Ui.GuildBook();
        b.Apply(new GuildMessage(0x57)
        {
            Results = new[] { new GuildSearchEntry { GuildId = 9, MasterId = 555, MasterAccountId = 44, MasterName = "Boss" } },
            SearchCount = 1,
        });
        var c = new GuildDialogController(b);
        var got = new List<(float, float, long, string)>();
        c.PopupRequested += (x, y, id, name) => got.Add((x, y, id, name));
        Assert.That(c.OnCallback("OnSearchGuildMasterPopupMenu", new object[] { 10.0, 20.0, "Boss" }), Is.True);
        Assert.That(c.OnCallback("OnSearchGuildMasterPopupMenu", new object[] { 11.0, 21.0, "boss" }), Is.True);
        Assert.That(c.OnCallback("OnSearchGuildMasterPopupMenu", Array.Empty<object>()), Is.True, "no arguments: nothing, return 1");
        Assert.That(got, Is.EqualTo(new[] { (10f, 20f, 555L, "Boss"), (11f, 21f, 0L, "boss") }));
    }
}
