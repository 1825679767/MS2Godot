using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UIMessenger::FUN_141a12380 (uimessenger.cpp:4449-4500) and its OnSuperChatConfirm / OnWorldChatConfirm / OnChannelChatConfirm
/// (:1353-1415): a super / world / channel line is held in a yes / no box while the account's confirm switch of its type is on.
/// </summary>
public class ChatConfirmBoxTests
{
    sealed class Rig
    {
        public readonly List<UserChatRequest> Sent = new();
        public readonly List<MessageBoxData> Boxes = new();
        public readonly GameOption.AccountCommunity Community = new();
        public int Saved;
        public MessengerController Win;
        public MessengerBrowser Browser;
    }

    static Rig NewRig(bool superItem = false)
    {
        var r = new Rig();
        var b = new MessengerBrowser { SendPacket = r.Sent.Add };
        b.Model = new UiModel(GameTables.Empty) { HasLocalPlayer = true };
        b.Community = () => r.Community;
        b.SaveCommunity = () => r.Saved++;
        b.ShowBox = r.Boxes.Add;
        if (superItem)
        {
            var data = new ItemData { Id = 20300001 };
            b.SuperChatBagItem = () => { var i = Item.Create(data, 1); i.Uid = 77; return i; };
        }
        var win = new MessengerController(null, "w", true, b);
        _ = new UiHost(new Player(new Runtime(), new System.Text.Json.Nodes.JsonObject { ["movie"] = "test" }), win, b.Model);
        r.Win = win; r.Browser = b;
        return r;
    }

    /// <summary>GetWorldChatMeratCost / GetChannelChatMeratCost (@0x140477210 / @0x1404772a0): the constant cut by the SaleChat rate the
    /// session holds, the price the target rows and the confirm box show.</summary>
    [Test]
    public void TheChatPricesFollowTheSaleChatRates()
    {
        var r = NewRig();
        Assert.That((r.Win.WorldChatCost, r.Win.ChannelChatCost), Is.EqualTo((5u, 2u)), "no event: the constants");
        uint world = 0, channel = 0;
        r.Browser.WorldChatRate = () => world;
        r.Browser.ChannelChatRate = () => channel;
        world = 4000; channel = 10000;
        Assert.That((r.Win.WorldChatCost, r.Win.ChannelChatCost), Is.EqualTo((3u, 0u)), "5 * 0.6 = 3, 2 * 0 = 0");
    }

    /// <summary>The target list's world and channel rows and the confirm boxes' cost line carry the price the held SaleChat rates give
    /// (the row's originPrice stays the constant).</summary>
    [Test, NonParallelizable]
    public void TheTargetRowsAndConfirmBoxesShowTheSaleChatPrice()
    {
        var oldCommon = MessageBoxData.CommonByKey;
        MessageBoxData.CommonByKey = _ => "cost={0}";
        try
        {
            var r = NewRig();
            r.Browser.WorldChatRate = () => 4000;      // 5 * 0.6 = 3
            r.Browser.ChannelChatRate = () => 10000;   // 2 * 0 = 0
            object Cell(string frame, string key) =>
                r.Win.SubjectRows().Single(row => row.Any(c => c.Key == "frame" && (string)c.Value == frame)).Single(c => c.Key == key).Value;
            Assert.That((Cell("world", "price"), Cell("world", "originPrice")), Is.EqualTo((3u, 5u)));
            Assert.That((Cell("channel", "price"), Cell("channel", "originPrice")), Is.EqualTo((0u, 2u)));

            Assert.That(r.Win.AskBeforeSend(MessengerController.World, "hello"), Is.True);
            Assert.That(r.Boxes[^1].Msg, Is.EqualTo("cost=3"));
            Assert.That(r.Win.AskBeforeSend(MessengerController.Channel, "hello"), Is.True);
            Assert.That(r.Boxes[^1].Msg, Is.EqualTo("cost=0"));
        }
        finally { MessageBoxData.CommonByKey = oldCommon; }
    }

    /// <summary>What SendChat(type, text) alone puts on the wire (the line sent without a box).</summary>
    static (int Kind, string Message) Direct(int type, string text)
    {
        var r = NewRig();
        r.Win.SendChat(type, text, "", 0);
        return (r.Sent.Single().Kind, r.Sent.Single().Message);
    }

    [TestCase(MessengerController.World)]
    [TestCase(MessengerController.Channel)]
    public void AWorldOrChannelLineAsksFirstAndItsYesSendsIt(int type)
    {
        var r = NewRig();
        Assert.That(r.Win.AskBeforeSend(type, "hello"), Is.True, "the confirm switch is on by default");
        Assert.That(r.Sent, Is.Empty, "held back until the box is answered");
        var box = r.Boxes.Single();
        Assert.That((box.Type, box.ArgString(0, null), box.Check0Selected), Is.EqualTo((0x19, "hello", false)));

        Assert.That(box.Callback(1, box), Is.True, "no: the box closes");
        Assert.That(r.Sent, Is.Empty);
        Assert.That(box.Callback(0, box), Is.True);
        Assert.That(r.Sent.Select(s => (s.Kind, s.Message)), Is.EqualTo(new[] { Direct(type, "hello") }));
        Assert.That((r.Saved, r.Community.DisplayChatComfirmWorld, r.Community.DisplayChatComfirmChannel), Is.EqualTo((0, true, true)),
            "the check box was not ticked: the switch stays");
    }

    [Test]
    public void ATickedDoNotAskAgainTurnsOnlyThatTypeOffAndSaves()
    {
        var r = NewRig();
        r.Win.AskBeforeSend(MessengerController.World, "w1");
        var box = r.Boxes.Single();
        box.Check0Selected = true;
        box.Callback(0, box);
        Assert.That((r.Saved, r.Community.DisplayChatComfirmWorld, r.Community.DisplayChatComfirmChannel, r.Community.DisplayChatComfirmSuper),
            Is.EqualTo((1, false, true, true)));
        Assert.That(r.Win.AskBeforeSend(MessengerController.World, "w2"), Is.False, "switch off: no box, the line goes out at once");
        Assert.That(r.Win.AskBeforeSend(MessengerController.Channel, "c1"), Is.True);
    }

    [Test]
    public void AChatTypeWithoutAConfirmSwitchNeverAsks()
    {
        var r = NewRig();
        foreach (int t in new[] { MessengerController.Social, MessengerController.Party, MessengerController.Guild, MessengerController.GuildMegaphone })
            Assert.That(r.Win.AskBeforeSend(t, "x"), Is.False);
        Assert.That(r.Boxes, Is.Empty);
    }

    [Test]
    public void ASuperLineNeedsTheBagsItemThenAsksWithThatItem()
    {
        var none = NewRig();
        Assert.That(none.Win.AskBeforeSend(MessengerController.Super, "s"), Is.False, "FUN_140a5e2e0 finds no item: false");
        var r = NewRig(superItem: true);
        Assert.That(r.Win.AskBeforeSend(MessengerController.Super, "s"), Is.True);
        var box = r.Boxes.Single();
        Assert.That((box.Type, box.ItemUid, box.ItemEntry?.Item.ItemId), Is.EqualTo((0x1a, 77L, 20300001)));
        box.Callback(0, box);
        Assert.That(r.Sent.Select(s => (s.Kind, s.Message)), Is.EqualTo(new[] { Direct(MessengerController.Super, "s") }));
    }

    [Test]
    public void TheCheckBoxIsOffInTheJpRegionAndWithoutHooksNothingAsks()
    {
        var r = NewRig();
        r.Browser.RegionJp = () => true;
        r.Win.AskBeforeSend(MessengerController.World, "w");
        Assert.That(r.Boxes.Single().Check0Enabled, Is.False);
        r.Browser.ShowBox = null;
        Assert.That(r.Win.AskBeforeSend(MessengerController.World, "w"), Is.False);
    }
}
