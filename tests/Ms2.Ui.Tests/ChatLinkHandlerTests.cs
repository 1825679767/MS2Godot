using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The chat link kinds the messenger's getUserData answers (UIMessenger::vfunc_45 @0x141a0a900, uimessenger.cpp:4623-4830):
/// each kind parses its movie arguments the client's way and hands them to the browser's hook.
/// </summary>
[TestFixture]
public class ChatLinkHandlerTests
{
    static MessengerController Chat(MessengerBrowser b, bool localPlayer = true)
    {
        b.Model = new UiModel(GameTables.Empty) { HasLocalPlayer = localPlayer };
        var win = new MessengerController(null, "w", true, b);
        _ = new UiHost(new Player(new Runtime(), new System.Text.Json.Nodes.JsonObject { ["movie"] = "test" }), win, b.Model);
        return win;
    }

    [Test]
    public void MoveToHomeParsesNameAccountAndCharacter()
    {
        var b = new MessengerBrowser();
        var got = new List<(string, long, long)>();
        b.MoveToHome = (n, a, c) => got.Add((n, a, c));
        var win = Chat(b);

        win.GetUserData("moveToHome", new object[] { "Neighbour", "9007199254740993", "4611686018427387905" });
        win.GetUserData("moveToHome", new object[] { "NoIds", "", "" });          // an empty text is 0 (:4703-4709)

        Assert.That(got, Is.EqualTo(new[] { ("Neighbour", 9007199254740993L, 4611686018427387905L), ("NoIds", 0L, 0L) }));
    }

    [Test]
    public void BillDialogForwardsTheProductId()
    {
        var b = new MessengerBrowser();
        var got = new List<int>();
        b.OpenCashBill = got.Add;
        var win = Chat(b);

        win.GetUserData("billDialog", new object[] { "20000123", "5", "1", "2" });

        Assert.That(got, Is.EqualTo(new[] { 20000123 }));
    }

    [Test]
    public void SearchFromMeratmarketForwardsKeyExactTextAndValue()
    {
        var b = new MessengerBrowser();
        var got = new List<(string, bool, string, int)>();
        b.SearchMeratMarket = (k, e, t, v) => got.Add((k, e, t, v));
        var win = Chat(b);

        win.GetUserData("searchFromMeratmarket", new object[] { "30004567", "1", "", "40600" });
        win.GetUserData("searchFromMeratmarket", new object[] { "88", "0", "text", "7" });
        // FUN_140718390 (packetlogger.cpp:180) is true when the text holds any of 1 o O t T, not for any non-zero number
        foreach (var t in new[] { "true", "t", "T", "on", "O", "-1" }) win.GetUserData("searchFromMeratmarket", new object[] { "5", t, "", "1" });
        foreach (var f in new[] { "2", "-2", "", "false" }) win.GetUserData("searchFromMeratmarket", new object[] { "6", f, "", "1" });

        Assert.That(got.Take(2), Is.EqualTo(new[] { ("30004567", true, "", 40600), ("88", false, "text", 7) }));
        Assert.That(got.Skip(2).Take(6).Select(g => g.Item2), Is.All.True);
        Assert.That(got.Skip(8).Select(g => g.Item2), Is.All.False);
    }

    [Test]
    public void ItemSelectHongBaoSendsTheEnvelopeRequest()
    {
        var b = new MessengerBrowser();
        var sent = new List<ItemBillboardRequest>();
        b.SendEnvelopeOpen = sent.Add;
        var win = Chat(b);

        win.GetUserData("itemSelect", new object[] { "itemSelect,HongBao,258" });
        win.GetUserData("itemSelect", new object[] { "itemSelect,,HongBao,259" });    // empty tokens are skipped (FUN_14025a680)
        win.GetUserData("itemSelect", new object[] { "itemSelect,HongBao" });       // no id (:4738)
        win.GetUserData("itemSelect", new object[] { "itemSelect,Other,5" });        // another kind (:4742)
        win.GetUserData("itemSelect", new object[] { "itemSelect" });                 // one part (:4735)

        Assert.That(sent, Is.EqualTo(new[] { ItemBillboardRequest.Envelope(258), ItemBillboardRequest.Envelope(259) }));
    }

    [Test]
    public void NoLocalPlayerAnswersNothing()
    {
        var b = new MessengerBrowser();
        int calls = 0;
        b.MoveToHome = (_, _, _) => calls++;
        b.OpenCashBill = _ => calls++;
        var win = Chat(b, localPlayer: false);

        win.GetUserData("moveToHome", new object[] { "a", "1", "2" });
        win.GetUserData("billDialog", new object[] { "1" });

        Assert.That(calls, Is.EqualTo(0));
    }

    [Test]
    public void ClearingTheBrowserForgetsTheFocusedWindowNames()
    {
        // FUN_141a23c20 ends with GetState()->Clear() = Unk_MdNames::Clear: no current name and no focus names
        var b = new MessengerBrowser();
        b.MakeCurrent("one");
        b.MakeCurrent("two");

        b.Clear();

        Assert.That(b.GetCurrentName(), Is.EqualTo(""));      // nothing left to take, and no window to fall back on
    }
}
