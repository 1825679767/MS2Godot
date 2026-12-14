using Ms2.Net.Packets;
using Ms2.Quest;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// A type 0xf chat line: UIMessengerBrowser::vfunc_84 hands the text to FUN_140d2ab10 (unit_140d2a7e0_chatlinkhelpers.cpp:227) and
/// drops the line when it gives false; FUN_140d2b190 (:285) makes each kind's text. Needs the game data (item and common tables).
/// </summary>
[DataFixture]
public class ChatAnnouncementTests
{
    const long Uid = 77;
    const int ItemId = 11300001;

    static ChatMessage Msg(string text) => new(11, 22, "name", false, 0, text, 0xf, false, 0, "win", 0, 0, 0);

    static (Ms2.Ui.Hud.MessengerBrowser b, UiModel m) Browser()
    {
        var (c, _, m, _, _) = HudTests.ChatWindow();
        c.Browser.OnItemLinks(new ChatItemLinks(new[] { new EquipItem { Uid = Uid, Id = ItemId, Rarity = 1 } }));
        return (c.Browser, m);
    }

    static string Link(UiModel m, Ms2.Ui.Hud.MessengerBrowser b)
    {
        var item = b.LinkedItem(Uid);
        return Ms2.Ui.Hud.MessengerBrowser.LinkMarkup(
            "'event:itemTooltip," + Uid + ",3," + Uid + "," + ItemId + ",1'",
            "#" + m.Tables.Items.TextColor(1).ToString("x"), new Ms2.Ui.Items.ItemTooltip(m, 0).Name(item));
    }

    [Test, GameData]
    public void ALinkedItemsAnnouncementReplacesTheLineAndAnUnusableOneIsDropped()
    {
        var (b, m) = Browser();
        int before = b.Logs.Count;
        b.OnUserChat(Msg("3,77,1,Al"));
        Assert.That(b.Logs.Count, Is.EqualTo(before + 1), "source 3 with a linked item: shown");
        Assert.That(b.Logs.Last().Msg, Does.Contain("event:itemTooltip,77,3,77," + ItemId + ",1"), "the item link of FUN_140d2e6f0");
        Assert.That(b.Logs.Last().Msg, Does.Contain("Al"));

        foreach (var bad in new[] { "hi", "3,77,1", "3,99,1,Al", "1,77,1,Al", "4,77,1,Al" })
            b.OnUserChat(Msg(bad));
        Assert.That(b.Logs.Count, Is.EqualTo(before + 1), "fewer than 4 fields, an item that was never linked, a source other than 2 / 3: dropped");
    }

    [Test, GameData]
    public void EachKindMakesItsOwnText()
    {
        var (b, m) = Browser();
        var t = m.Tables;
        var item = b.LinkedItem(Uid);
        string link = Link(m, b);
        Assert.That(b.Announce("3,77,1,Al"), Is.EqualTo(ClientFormat.Format(t.Common(0x960), "Al", link)));
        Assert.That(b.Announce("2,77,4,Al"), Is.EqualTo(ClientFormat.Format(t.Common(0xc42), "Al", link)), "source 2 with an item that is no currency");
        Assert.That(b.Announce("3,77,3,Al:" + ItemId),
            Is.EqualTo(ClientFormat.Format(t.Common("s_msg_item_open_item_announce_to_world"), "Al", t.ItemDisplayName(ItemId), link)));
        Assert.That(b.Announce("3,77,6,Al:" + ItemId),
            Is.EqualTo(ClientFormat.Format(t.Common("s_msg_item_identified_item_announce_to_world"), "Al", t.ItemDisplayName(ItemId), link)));
        Assert.That(b.Announce("3,77,3,Al"), Is.EqualTo(""), "kind 3 needs two fields");
        Assert.That(b.Announce("3,77,6,Al:1:2"), Is.EqualTo(""), "kind 6 needs two fields");
        Assert.That(b.Announce("3,77,9,Al"), Is.EqualTo(""), "another kind");
        Assert.That(b.Announce("3,77,2,Al:0_1"),
            Is.EqualTo(ClientFormat.Format(t.Common(0x962), "Al", link, new Ms2.Ui.Items.ItemTooltip(m, 0).MaxStatLines(item, "0_1"))));
        Assert.That(b.Announce("3,77,5,Al"),
            Is.EqualTo(ClientFormat.Format(t.Common("s_item_merge_chat_maxoption"), "Al", link, new Ms2.Ui.Items.ItemTooltip(m, 0).MergeOptionFirstLine(item))));
    }

    [Test, GameData]
    public void ACurrencySourceTwoLineIsTheOpenBoxAnnouncementInMesoOrMerat()
    {
        var (b, m) = Browser();
        var t = m.Tables;
        string name = t.ItemDisplayName(ItemId);
        Assert.That(b.Announce("2,90000001,3,Al:" + ItemId + ":1234567"),
            Is.EqualTo(ClientFormat.Format(t.Common("s_msg_item_open_item_announce_to_world_meso"), "Al", name, "1,234,567")), "0x55d4a81");
        Assert.That(b.Announce("2,90000004,3,Al:" + ItemId + ":50"),
            Is.EqualTo(ClientFormat.Format(t.Common("s_msg_item_open_item_announce_to_world_merat"), "Al", name, "50")), "0x55d4a84");
        Assert.That(b.Announce("2,90000001,3,Al:" + ItemId), Is.EqualTo("2,90000001,3,Al:" + ItemId), "not 3 fields: the line as it was");
        Assert.That(b.Announce("2,90000001,1,Al"), Is.EqualTo("2,90000001,1,Al"), "a currency with another kind: the line as it was");
    }

    [Test, GameData]
    public void TheMaxStatTextWrapsTheMatchingRowsAndAFilterThatNamesNothingWrapsNothing()
    {
        var (b, m) = Browser();
        var tip = new Ms2.Ui.Items.ItemTooltip(m, 0);
        var item = b.LinkedItem(Uid);
        Assert.That(tip.MaxStatLines(item, ""), Is.EqualTo(ClientFormat.Format(m.Tables.Common("s_word_stat_max_color"), "")));
        Assert.That(tip.MaxStatLines(null, "0_1"), Is.EqualTo(ClientFormat.Format(m.Tables.Common("s_word_stat_max_color"), "")));
    }
}
