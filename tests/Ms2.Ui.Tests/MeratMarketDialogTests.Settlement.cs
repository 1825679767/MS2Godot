using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>"Calculate sales" with the market closed: the run is CMeratMarketMan's (meratmarketman.cpp:538-552, 984-998, 2334-2360,
/// 2749-2757), and OnDialogClosed(0x4ec1) (:1600) leaves it on.</summary>
public partial class MeratMarketDialogTests
{
    const long SettleNow = 2_000_000_000L;

    sealed class SettleRig
    {
        public readonly MeratHeldProducts Held = new();
        public readonly List<IOutPacket> Sent = new();
        public readonly List<MessageBoxData> Boxes = new();
        public readonly List<string> Sounds = new();
        public readonly UiModel Model;
        public MeratMarketDialogController C;
        Action unhook;

        public SettleRig()
        {
            Model = Tables().Item2;
            Held.Apply(new MeretMarketBrowse { Mode = 0x6b, Settings = new[] { 0, 0, 0, 10 } });
            Open();
            Sellers(1, 2, 3);
        }

        /// <summary>The market on my shop, its handlers guarded and dropped with it as the HUD does.</summary>
        public void Open()
        {
            var c = C = new MeratMarketDialogController
            {
                OpenTab = 4,
                Held = Held,
                Categories = ShopCategoryTable.Of(packs),
                Send = Sent.Add,
                ShowData = Boxes.Add,
                PlaySystemSound = Sounds.Add,
                Buyer = new MeratBuyer { HasPlayer = () => true, ServerTime = () => SettleNow },
            };
            Action<long, int, long> settled = (id, res, amt) => { if (!c.IsClosed) c.OnSellerSettled(id, res, amt); };
            Action<MeratMarketError> error = e => { if (!c.IsClosed) c.OnMarketError(e); };
            Held.SellerSettled += settled;
            Held.ErrorReceived += error;
            Held.SettleDaysChanged += Days;
            unhook = () => { Held.SellerSettled -= settled; Held.ErrorReceived -= error; Held.SettleDaysChanged -= Days; };
            void Days() { if (!c.IsClosed) c.OnSettleDaysChanged(); }
            Load(c, Model).Item3();
        }

        public void Close() { C.CloseAtOnce(); unhook(); }

        /// <summary>The server's list: sellers of 100, 200... that can be settled, and one that cannot yet.</summary>
        public void Sellers(params int[] ids)
        {
            var list = ids.Select(i => new MeratSeller(i, 0, "Item" + i, 0, null, 1, i * 100, SettleNow - 11 * 86400L, i * 110)).ToList();
            list.Add(new MeratSeller(99, 0, "Pending", 0, null, 1, 900, SettleNow - 2 * 86400L, 990));
            Held.Apply(new MeretMarketBrowse { Mode = 0x0c, Sellers = list });
        }

        public void Calculate() => C.OnCallback("onClickCalculate", new object[] { true });
        public void Settled(int id) => Held.Apply(new MeretMarketBrowse { Mode = 0x14, Id = id, Result = 0x3fa, Amount = id * 100 });
        public void Refused() => Held.Apply(new MeretMarketBrowse { Mode = 0x00, Error = new MeratMarketError(0x14, 0xbc, default, 0, 0) });
        public long[] Asked => Sent.OfType<MeretMarketIdRequest>().Where(r => r.Mode == 0x14).Select(r => r.Id).ToArray();
        public string[] BoxTexts => Boxes.Select(b => b.Msg).ToArray();
        public string Total(string sum) => Ms2.Quest.ClientFormat.Format(Model.Tables.Common(0xa36) ?? "", sum);
        public string Failed => Model.Tables.Common(0xa04) ?? "";
    }

    [Test, GameData]
    public void AClosedMarketSettlesTheRestOfTheSellers()
    {
        var r = new SettleRig();
        r.Calculate();
        r.Close();
        r.Settled(1);
        Assert.That(r.Asked, Is.EqualTo(new[] { 1L, 2L }), "the next seller is asked for with the market closed");
        r.Settled(2);
        r.Settled(3);
        Assert.That(r.Asked, Is.EqualTo(new[] { 1L, 2L, 3L }), "each once, the one still in its period never");
        Assert.That(r.BoxTexts, Is.EqualTo(new[] { r.Total("600") }));
        Assert.That(r.Boxes[0].Sound, Is.EqualTo("Market_Caculate"), "ShowSettlementResult's SetSound (meratmarketman.cpp:990)");
        Assert.That(r.Sounds, Is.EqualTo(new[] { "PC_ugc_endsale" }), "one sale sound with the sum's box");
        Assert.That((r.Held.SellerState, r.Held.SettledTotal), Is.EqualTo((0, 0L)));

        r.Open();
        r.Sellers(4);
        r.Calculate();
        Assert.That(r.Asked, Is.EqualTo(new[] { 1L, 2L, 3L, 4L }), "the button works after the market opened again");
        r.Settled(4);
        Assert.That(r.BoxTexts, Is.EqualTo(new[] { r.Total("600"), r.Total("400") }));
    }

    [Test, GameData]
    public void ARefusalWithTheMarketClosedEndsTheRunAndShowsBothBoxes()
    {
        var r = new SettleRig();
        r.Calculate();
        r.Close();
        r.Settled(1);
        r.Refused();
        Assert.That(r.Asked, Is.EqualTo(new[] { 1L, 2L }), "a refusal asks for nothing more");
        Assert.That(r.BoxTexts, Is.EqualTo(new[] { r.Total("100"), r.Failed }));
        Assert.That(r.Sounds, Is.EqualTo(new[] { "PC_ugc_endsale" }), "the refusal has no sound of its own");
        Assert.That((r.Held.SellerState, r.Held.SettledTotal), Is.EqualTo((0, 0L)));
        Assert.That(r.Held.Sellers.Select(s => s.Id), Is.EqualTo(new[] { 2L, 3L, 99L }), "the refused seller stays");
    }

    /// <summary>OnSellerList's RecalcSalesSums (@0x140d56190, meratmarketman.cpp:865) ends a run: my shop opened again in the middle of
    /// one shows the button free, and the late answer asks for nothing.</summary>
    [Test, GameData]
    public void ANewSellerListEndsTheRunAndFreesTheButton()
    {
        var r = new SettleRig();
        r.Calculate();
        r.Close();
        r.Open();
        r.Sellers(1, 2, 3);
        Assert.That(r.Held.SellerState, Is.EqualTo(0));
        r.Settled(1);
        Assert.That(r.Asked, Is.EqualTo(new[] { 1L }));
        Assert.That(r.Boxes, Is.Empty);
        r.Calculate();
        Assert.That(r.Asked, Is.EqualTo(new[] { 1L, 2L }));
    }

    /// <summary>The button's stop: the answer still out takes its seller away and asks for no other.</summary>
    [Test, GameData]
    public void AStoppedRunAsksForNoOtherSeller()
    {
        var r = new SettleRig();
        r.Calculate();
        r.C.OnCallback("onClickCalculate", new object[] { false });
        r.Settled(1);
        Assert.That(r.Asked, Is.EqualTo(new[] { 1L }));
        Assert.That(r.Boxes, Is.Empty);
        Assert.That(r.Held.Sellers.Select(s => s.Id), Is.EqualTo(new[] { 2L, 3L, 99L }));
    }

    /// <summary>OnSettleSettings (meratmarketman.cpp:2476-2494): another number of days ends the run and shows my shop again; the same
    /// number changes nothing.</summary>
    [Test, GameData]
    public void ChangedSettlementDaysEndTheRunAndRefreshMyShop()
    {
        var r = new SettleRig();
        int changed = 0;
        r.Held.SettleDaysChanged += () => changed++;
        r.Calculate();
        Assert.That(r.Held.SellerState, Is.Not.Zero);
        r.Held.Apply(new MeretMarketBrowse { Mode = 0x6b, Settings = new[] { 1, 2, 3, 10 } });
        Assert.That((changed, r.Held.SellerState), Is.EqualTo((0, 1)));
        Assert.That(r.Held.SettleSettings, Is.EqualTo(new[] { 1, 2, 3, 10 }));
        r.Held.Apply(new MeretMarketBrowse { Mode = 0x6b, Settings = new[] { 1, 2, 3, 30 } });
        Assert.That((changed, r.Held.SellerState), Is.EqualTo((1, 0)));
        Assert.That(r.Held.SettleableAmount(SettleNow), Is.Zero, "nothing is thirty days old");
    }

    /// <summary>The session's end (the manager emptied) drops the run: a late answer sends nothing.</summary>
    [Test, GameData]
    public void TheSessionsEndDropsTheRun()
    {
        var r = new SettleRig();
        r.Calculate();
        r.Held.Clear();
        r.Sellers(1, 2);
        r.Settled(1);
        r.Refused();
        Assert.That(r.Asked, Is.EqualTo(new[] { 1L }));
        Assert.That(r.Boxes, Is.Empty);
    }
}
