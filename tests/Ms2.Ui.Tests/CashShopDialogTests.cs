using Maple2.PacketLib.Tools;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UICashShopDialog (uicashshopdialog, 0x4ebc, uicashshopdialog.cpp), Cash packet (KMS 0xAD/0x6A, GMS2 0xAF/0x6B),
/// and GameMenu entry 16 ("cashshop"). External charge stays a no-op with the client's message.
/// </summary>
[DataFixture]
public class CashShopDialogTests
{
    // Runtime failing-before proofs: compile on old code (NotPortedListed / TryInbound false), pass after port.
    [Test]
    public void GameMenuCashShopEntryAndOpcodesResolve()
    {
        var entry = GameMenuTable.Defs.Single(d => d.Id == 16);
        Assert.That(entry.Name, Is.EqualTo("cashshop"));
        Assert.That(GameMenuBindings.StateOf(entry), Is.EqualTo(GameMenuBindings.State.Bound));
        Assert.That(GameMenuBindings.DialogOf(entry, _ => true), Is.EqualTo(0x4ebc));

        Assert.That(ProtocolProfile.Kms2525.TryInbound(0xAD, out var kmsIn), Is.True);
        Assert.That(kmsIn.ToString(), Is.EqualTo("Cash"));
        Assert.That(ProtocolProfile.Gms2.TryInbound(0xAF, out var gmsIn), Is.True);
        Assert.That(gmsIn.ToString(), Is.EqualTo("Cash"));
        Assert.That(ProtocolProfile.Kms2525.Number(Outbound.Cash), Is.EqualTo((ushort)0x6A));
        Assert.That(ProtocolProfile.Gms2.Number(Outbound.Cash), Is.EqualTo((ushort)0x6B));
    }

    [Test]
    public void CashPacketReadsKmsServerRepliesAndWritesOpenRequests()
    {
        var prod = CashPacket.Read(new ByteReader(new byte[] { 0, 0, 0, 0, 0 }));
        Assert.That(prod.Kind, Is.EqualTo(CashPacketKind.SaleList));
        Assert.That(prod.SaleProducts, Is.Empty);

        var bal = CashPacket.Read(new ByteReader(new byte[] { 1, 1, 0, 0, 0, 0xE8, 0x03, 0, 0 }));
        Assert.That(bal.Kind, Is.EqualTo(CashPacketKind.Balance));
        Assert.That(bal.ResultCode, Is.EqualTo(1));
        Assert.That(bal.CashBalance, Is.EqualTo(1000));

        var inv = CashPacket.Read(new ByteReader(new byte[] { 5, 1, 0, 0, 0, 2, 0, 0, 0, 0, 0, 0, 0 }));
        Assert.That(inv.Kind, Is.EqualTo(CashPacketKind.InventoryPage));
        Assert.That(inv.Page, Is.EqualTo(2));
        Assert.That(inv.InventoryProducts, Is.Empty);

        var enabledOff = CashPacket.Read(new ByteReader(new byte[] { 9, 0 }));
        Assert.That(enabledOff.Kind, Is.EqualTo(CashPacketKind.Enabled));
        Assert.That(enabledOff.EnabledFlag, Is.False);

        static byte[] OutBytes(IOutPacket p)
        {
            var w = new ByteWriter();
            p.Write(w);
            return w.Buffer.AsSpan(0, w.Length).ToArray();
        }
        Assert.That(OutBytes(CashRequest.SaleProducts()), Is.EqualTo(new byte[] { 0 }));
        Assert.That(OutBytes(CashRequest.Balance()), Is.EqualTo(new byte[] { 1 }));
        Assert.That(OutBytes(CashRequest.InventoryPage(1)), Is.EqualTo(new byte[] { 5, 1, 0, 0, 0 }));
    }

    [Test, GameData]
    public void CashShopOpensSendsMode1Mode0Mode5PagesAndKeepsChargeAsNoOp()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var src = TestData.Movies(packs);
        var tables = GameTables.Shared(packs, "en");
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var state = new CashMarketState();
        var sent = new List<IOutPacket>();
        var boxes = new List<int>();

        var c = new CashShopDialogController(state)
        {
            Send = p => sent.Add(p),
            ShowBoxId = id => boxes.Add(id),
        };
        var (rt, player) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        player.StageW = 1280; player.StageH = 720;
        var host = new UiHost(player, c, model);
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        try
        {
            for (int i = 0; i < 10; i++) player.Tick();
            // UICashShopDialog::OnLoadComplete (uicashshopdialog.cpp:424-426): 1, 0, 5(1).
            Assert.That(sent, Is.EqualTo(new IOutPacket[]
            {
                CashRequest.Balance(),
                CashRequest.SaleProducts(),
                CashRequest.InventoryPage(1),
            }));

            state.Apply(CashPacket.Read(new ByteReader(new byte[] { 1, 1, 0, 0, 0, 0xFA, 0x00, 0, 0 })));
            Assert.That(c.Cash, Is.EqualTo(250));

            state.Apply(CashPacket.Read(new ByteReader(new byte[] { 0, 0, 0, 0, 0 })));
            state.Apply(CashPacket.Read(new ByteReader(new byte[] { 5, 1, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0 })));

            sent.Clear();
            Assert.That(c.OnCallback("onPrevPage", Array.Empty<object>()), Is.True);
            Assert.That(sent, Is.Empty, "page 1 cannot go to previous page");

            Assert.That(c.OnCallback("onNextPage", Array.Empty<object>()), Is.True);
            Assert.That(sent, Is.EqualTo(new IOutPacket[] { CashRequest.InventoryPage(2) }));

            // External charge button stays a no-op with client message (no real-money flow).
            sent.Clear();
            Assert.That(c.OnCallback("onChargeCash", Array.Empty<object>()), Is.True);
            Assert.That(sent, Is.Empty);
            Assert.That(boxes, Is.EqualTo(new[] { CashShopDialogController.ClosedBoxStringId }));
        }
        finally
        {
            host.Unload();
        }
    }

    /// <summary>UICashShopDialog::CanReceiveItem (@0x141037cd0, uicashshopdialog.cpp:1003-1024): checks maxed ExpandInven
    /// tabs (0xa5b) and maxed ExpendCharacterSlot accounts (0xa5c), and parses real game data items on both data sets.</summary>
    [Test, GameData]
    public void CanReceiveItemBlocksMaxedExpandInvenAndCharacterSlotItems()
    {
        var expandEquip = new Ms2.Ui.Items.ItemData { FunctionName = "ExpandInven" };
        expandEquip.FunctionArgs.Add("6");
        expandEquip.FunctionArgs.Add("equip");
        Assert.That(CashShopDialogController.CanReceiveItem(expandEquip, tab => tab == 0, 3, 10),
            Is.EqualTo((CashShopDialogController.ReceiveExpandInvenMaxStringId, 0)));
        Assert.That(CashShopDialogController.CanReceiveItem(expandEquip, _ => false, 3, 10),
            Is.EqualTo((0, -1)));

        var expandChar = new Ms2.Ui.Items.ItemData { FunctionName = "ExpendCharacterSlot" };
        Assert.That(CashShopDialogController.CanReceiveItem(expandChar, _ => false, 10, 10),
            Is.EqualTo((CashShopDialogController.ReceiveExpandCharSlotMaxStringId, -1)));
        Assert.That(CashShopDialogController.CanReceiveItem(expandChar, _ => false, 9, 10),
            Is.EqualTo((0, -1)));
        Assert.That(CashShopDialogController.CanReceiveItem(expandChar, _ => false, 0, 0),
            Is.EqualTo((0, -1)), "offline / before CharMaxCount does not falsely block");

        Assert.That(CashShopDialogController.InventoryTabByName("\uc7a5\ube44"), Is.EqualTo(0), "CItemTabNameTable equip alias");
        Assert.That(CashShopDialogController.InventoryTabByName("\uc2a4\ud0a8"), Is.EqualTo(1), "CItemTabNameTable skin alias");
        Assert.That(CashShopDialogController.InventoryTabByName("\uc18c\ud658"), Is.EqualTo(2), "CItemTabNameTable summon alias");
        Assert.That(CashShopDialogController.InventoryTabByName("\uc7ac\ub8cc"), Is.EqualTo(3), "CItemTabNameTable material alias");
        Assert.That(CashShopDialogController.InventoryTabByName("\uc0dd\ud65c"), Is.EqualTo(4), "CItemTabNameTable life alias");
        Assert.That(CashShopDialogController.InventoryTabByName("\ud018\uc2a4\ud2b8"), Is.EqualTo(5), "CItemTabNameTable quest alias");
        Assert.That(CashShopDialogController.InventoryTabByName("\uc82c\uc2a4\ud1a4"), Is.EqualTo(6), "CItemTabNameTable gemstone alias");
        Assert.That(CashShopDialogController.InventoryTabByName("\uae30\ud0c0"), Is.EqualTo(7), "CItemTabNameTable misc alias");
        Assert.That(CashShopDialogController.InventoryTabByName("\uc0dd\ud65c\uae30\uc220"), Is.EqualTo(8), "CItemTabNameTable mastery alias");
        Assert.That(CashShopDialogController.InventoryTabByName("\ud3ab"), Is.EqualTo(9), "CItemTabNameTable pet alias");
        Assert.That(CashShopDialogController.InventoryTabByName("\uc18c\ube44"), Is.EqualTo(10), "CItemTabNameTable activeskill alias");
        Assert.That(CashShopDialogController.InventoryTabByName("\ud654\ud3d0"), Is.EqualTo(11), "CItemTabNameTable coin alias");
        Assert.That(CashShopDialogController.InventoryTabByName("\ubc30\uc9c0"), Is.EqualTo(12), "CItemTabNameTable badge alias");
        Assert.That(CashShopDialogController.InventoryTabByName("\ub77c\ud39c\uc0e4\ub4dc"), Is.EqualTo(13), "CItemTabNameTable lapenshard alias");
        Assert.That(CashShopDialogController.InventoryTabByName("\uc870\uac01"), Is.EqualTo(14), "CItemTabNameTable piece alias");

        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        int expandInvenCount = 0, expandCharCount = 0;
        for (int id = 20300000; id < 20400000; id++)
        {
            var d = tables.Items.Get(id);
            if (d == null) continue;
            if (d.FunctionName == "ExpandInven" && d.FunctionArgs.Count > 1)
            {
                int tab = CashShopDialogController.InventoryTabByName(d.FunctionArgs[1]);
                Assert.That(tab, Is.GreaterThanOrEqualTo(0), $"unmapped ExpandInven tab '{d.FunctionArgs[1]}' on item {d.Id}");
                expandInvenCount++;
                Assert.That(CashShopDialogController.CanReceiveItem(d, t => t == tab, 0, 0),
                    Is.EqualTo((CashShopDialogController.ReceiveExpandInvenMaxStringId, tab)), $"item {d.Id} ({d.FunctionArgs[1]})");
            }
            else if (d.FunctionName == "ExpendCharacterSlot")
            {
                expandCharCount++;
                Assert.That(CashShopDialogController.CanReceiveItem(d, _ => false, 11, 11),
                    Is.EqualTo((CashShopDialogController.ReceiveExpandCharSlotMaxStringId, -1)), $"item {d.Id}");
            }
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {expandInvenCount} ExpandInven(tab) items, {expandCharCount} ExpendCharacterSlot items");
        Assert.That(expandInvenCount + expandCharCount, Is.GreaterThan(0));
    }
}
