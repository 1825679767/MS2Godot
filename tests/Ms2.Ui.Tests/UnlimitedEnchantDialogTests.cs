using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;
using Maple2.PacketLib.Tools;

namespace Ms2.Ui.Tests;

/// <summary>The limit break window (uiunlimitedenchantdialog as UIUnlimitedEnchantDialog, UI 0x4f97): CheckItem (@0x140fb7870)
/// and the bag (FillItemBag @0x140fb6ed0), the sends (SendLimitBreakMode0 / Mode1), the LimitBreak answers (OnLimitBreak
/// @0x14173f1a0: the preview FUN_140fb6310, OnEnchantResult @0x140fb6b00, the error FUN_140fb6c30) and the close (vfunc_67).</summary>
[DataFixture]
public class UnlimitedEnchantDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static void Packs()
    {
        if (packs != null) return;
        packs = TestData.Packs(DataSets.Dir());
        src = TestData.Movies(packs);
    }

    static string Hex(IOutPacket p) { var w = new ByteWriter(); p.Write(w); return Convert.ToHexString(w.Buffer.AsSpan(0, w.Length).ToArray()); }

    // the KMS items with an unlimitedEnchantMaxGrade (the Maple2 server's item rows with a limit break max level)
    static readonly int[] LimitBreakIds = { 13100313, 13200308, 13300307, 13400306, 15000312, 15100304, 15200311, 15300307, 15400293, 15500225, 15600227 };

    sealed class Rig
    {
        public UnlimitedEnchantDialogController C = new();
        public List<IOutPacket> Sent = new();
        public List<string> Notices = new();
        public List<Item> Stored = new();
        public Dictionary<long, Item> Inv = new();
        public List<Item> Bag = new(), Worn = new();
        public Dictionary<int, int> ByTag = new();
        public int Refreshes, TalkEnds;
        public UiModel Model;
        public UiHost Host;
        public Player Player;
        public int Id, MaxGrade, LimitGrade;

        public Rig()
        {
            Packs();
            Model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
            foreach (int id in LimitBreakIds)
            {
                var d = Model.Tables.Items.Get(id);
                if (d?.UnlimitedEnchantMaxGrade > 0 && Model.Tables.ItemOptions.EnchantLimitOf(d) is { } l)
                { Id = id; MaxGrade = d.UnlimitedEnchantMaxGrade; LimitGrade = l.MaxGrade; break; }
            }
            if (Id == 0) Assert.Ignore("the data has none of the limit break items");
            C.Send = Sent.Add;
            C.FindItem = u => Inv.GetValueOrDefault(u);
            C.BagItems = _ => Bag;
            C.WornItems = () => Worn;
            C.CountByTag = t => ByTag.GetValueOrDefault(t);
            C.Store = Stored.Add;
            C.NoticeText += Notices.Add;
            C.InventoryRefresh += () => Refreshes++;
            C.TalkEnd += () => TalkEnds++;
        }

        public void Load()
        {
            var (rt, p) = src.Open(C.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = 720;
            p.Translate = k => k.TrimStart('$');
            Player = p;
            Host = new UiHost(p, C, Model);
            Assert.That(Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 10; i++) Player.Tick();
        }

        public void TickClosed() { for (int i = 0; i < 120 && !C.IsClosed; i++) Player.Tick(); }

        public string T(string key) => Model.Tables.Common(key) ?? "";
        public string F(string key, params object[] a) => ClientFormat.Format(T(key), a);

        public Item Add(long uid, int enchant, int plus, int id = 0, bool worn = false)
        {
            id = id == 0 ? Id : id;
            var it = Item.Create(Model.Tables.Items, id, 4);
            it.Uid = uid; it.EnchantLevel = enchant; it.UnlimitedEnchantLevel = plus;
            var e = new EquipItem { Id = id, Uid = uid };
            e.Enchant.Level = enchant;
            e.LimitBreak.Level = plus;
            it.Record = e;
            Inv[uid] = it;
            (worn ? Worn : Bag).Add(it);
            return it;
        }
    }

    [GameData]
    [Test]
    public void CheckItemTakesTheMaxGradeItemsBelowTheirLimitBreakMax()
    {
        var r = new Rig();
        r.Load();
        var c = r.C;
        Assert.That(c.CheckItem(r.Add(1, r.LimitGrade, 0)), Is.EqualTo(UnlimitedEnchantDialogController.Ok), "enchant at the slot's max grade");
        Assert.That(c.CheckItem(r.Add(2, r.LimitGrade - 1, 0)), Is.EqualTo(UnlimitedEnchantDialogController.InvalidItem), "below it");
        Assert.That(c.CheckItem(r.Add(3, 0, 1)), Is.EqualTo(UnlimitedEnchantDialogController.Ok), "a plus level needs no enchant check");
        Assert.That(c.CheckItem(r.Add(4, r.LimitGrade, r.MaxGrade)), Is.EqualTo(UnlimitedEnchantDialogController.MaxGrade));
        Assert.That(c.CheckItem(r.Add(5, r.LimitGrade, 0, 11300073)), Is.EqualTo(UnlimitedEnchantDialogController.InvalidItem), "no limit break grade");
        Assert.That(c.CheckItem(null), Is.EqualTo(UnlimitedEnchantDialogController.InvalidItem));
    }

    [GameData]
    [Test]
    public void TheBagHoldsTheCheckedBagAndWornItems()
    {
        var r = new Rig();
        r.Add(1, r.LimitGrade, 0);
        r.Add(2, 0, 0);
        r.Add(3, 0, 2, worn: true);
        r.Load();
        Assert.That(r.Host.Child("m_itemBag"), Is.Not.Null, "the bag list is the root's child");
        Assert.That(r.C.Items.Select(i => i.Uid), Is.EqualTo(new[] { 1L, 3L }));
        Assert.That(r.C.GetBagSlotBindings(UnlimitedEnchantDialogController.Bag),
            Is.EqualTo(new[] { "UnlimitedEnchantDialog.0", "UnlimitedEnchantDialog.1" }));
        Assert.That(r.Sent, Is.Empty);
    }

    /// <summary>An item given from outside is asked for as a click on it in the list asks.</summary>
    [GameData]
    [Test]
    public void AnItemItIsOpenedForIsPicked()
    {
        var r = new Rig();
        r.Add(0x0102, r.LimitGrade, 0);
        r.C.FirstItem = 0x0102;
        r.Load();
        Assert.That(r.Sent.Select(Hex), Is.EqualTo(new[] { "000201000000000000" }));
        r.C.Pick(0x0102);
        for (int i = 0; i < 10; i++) r.Player.Tick();
        Assert.That(r.Sent, Has.Count.EqualTo(2), "asked once for each pick");
    }

    [GameData]
    [Test]
    public void SelectRetryAndEnchantSendTheirModes()
    {
        var r = new Rig();
        r.Add(0x0102, r.LimitGrade, 0);
        r.Add(7, r.LimitGrade, r.MaxGrade);
        r.Load();
        Assert.That(r.C.OnCallback("OnSelect", new object[] { "258" }), Is.True);
        Assert.That(r.C.OnCallback("OnRetry", new object[] { "258" }), Is.True);
        Assert.That(r.C.OnCallback("OnEnchant", new object[] { "258" }), Is.True);
        Assert.That(r.Sent.Select(Hex), Is.EqualTo(new[] { "000201000000000000", "000201000000000000", "010201000000000000" }));
        Assert.That(r.Sent.All(p => p.Op == Ms2.Net.Outbound.LimitBreak), Is.True);
        r.Sent.Clear();
        r.C.OnCallback("OnSelect", new object[] { "7" });
        r.C.OnCallback("OnSelect", new object[] { "99" });
        Assert.That(r.Sent, Is.Empty, "a max grade item shows its notice, a missing one does nothing");
        Assert.That(r.Notices, Is.EqualTo(new[] { r.T("s_unlimited_enchant_err_max_unlimited_grade") }));
        Assert.That(r.C.OnCallback("OnSelect", Array.Empty<object>()), Is.False);
    }

    [GameData]
    [Test]
    public void ErrorsShowTheirNotices()
    {
        var r = new Rig();
        r.Load();
        foreach (short code in new short[] { 1, 2, 3, 5, 4, 9 })
        {
            var w = new ByteWriter(); w.WriteByte(2); w.WriteShort(code);
            var br = new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray());
            r.C.OnPacket(LimitBreakPacket.Read(br), br);
        }
        Assert.That(r.Notices, Is.EqualTo(new[] {
            r.T("s_unlimited_enchant_err_invalid_item"), r.T("s_unlimited_enchant_err_lack_ingredient"),
            r.T("s_unlimited_enchant_err_lack_meso"), r.T("s_unlimited_enchant_err_max_unlimited_grade"),
            r.F("s_unlimited_enchant_err_system", 4) }));
    }

    static ByteReader Body(byte mode, long uid, Action<ByteWriter> head, out LimitBreakPacket p, long? gms2Fee = null)
    {
        var w = new ByteWriter(); w.WriteByte(mode); w.WriteLong(uid); if (gms2Fee is { } fee) w.WriteLong(fee); head?.Invoke(w);
        w.WriteBytes(new byte[600]);   // an all-zero item body (ReadFromStream)
        var br = new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray());
        p = LimitBreakPacket.Read(br, gms2Fee != null ? Ms2.Net.ProtocolProfile.Gms2 : Ms2.Net.ProtocolProfile.Kms2525);
        return br;
    }

    [GameData]
    [Test]
    public void ThePreviewBindsBothItemsTheIngredientsAndTheMissingMesoFee()
    {
        var r = new Rig();
        var target = r.Add(11, r.LimitGrade, 0);
        r.ByTag[UnlimitedEnchantDialogController.MesoTag] = 1500;
        r.Load();
        var br = Body(0, 11, w => { w.WriteByte(1); w.WriteInt(0); w.WriteInt(UnlimitedEnchantDialogController.MesoTag); w.WriteInt(4000); }, out var p);
        r.C.OnPacket(p, br);
        Assert.That((r.C.Target, r.C.Preview?.ItemId, r.C.Fee), Is.EqualTo((target, (int?)r.Id, 2500L * 1000)), "(4000 - 1500) units at 1000");
        var bound = r.Model.ItemSlots.Keys.Where(k => k.StartsWith("UnlimitedEnchantDialog_", StringComparison.Ordinal)).Count();
        int tagged = r.Model.Tables.Items.TagItemId(UnlimitedEnchantDialogController.MesoTag) != 0 ? 1 : 0;
        Assert.That(bound, Is.EqualTo(2 + tagged), "the target, the result and the tag's item");
        var unknown = Body(0, 404, null, out var q);
        r.C.OnPacket(q, unknown);
        Assert.That(r.C.Target, Is.EqualTo(target), "an item not held changes nothing");
    }

    [GameData]
    [Test]
    public void TheResultReadsTheBodyIntoTheHeldItemAndRefreshes()
    {
        var r = new Rig();
        r.Add(21, r.LimitGrade, 3);
        r.Load();
        var br = Body(1, 21, null, out var p);
        r.C.OnPacket(p, br);
        Assert.That(r.Stored.Count, Is.EqualTo(1));
        Assert.That((r.Stored[0].Uid, r.Stored[0].UnlimitedEnchantLevel, r.Refreshes), Is.EqualTo((21L, 0, 1)), "the body's level 0 replaces 3");
        Assert.That(r.C.Items.Single().UnlimitedEnchantLevel, Is.Zero, "the bag row holds the new item");
        Assert.That(r.Sent, Is.Empty);
    }

    [GameData]
    [Test]
    public void CloseEndsTheTalkOnce()
    {
        var r = new Rig();
        r.Add(1, r.LimitGrade, 0);
        r.Load();
        r.C.Close();
        r.C.Close();
        r.TickClosed();
        Assert.That((r.C.IsClosed, r.TalkEnds, r.C.Items.Count), Is.EqualTo((true, 1, 0)));
        Assert.That(r.Model.ItemSlots.Keys.Any(k => k.StartsWith("UnlimitedEnchantDialog", StringComparison.Ordinal)), Is.False);
    }

    /// <summary>vfunc_43: above the talk window's lower cut at its illustration x - 0x50 (align 5); without the talk window,
    /// align 1 (top centre).</summary>
    [GameData]
    [Test]
    public void UnlimitedEnchantLayoutPlacesTheWindowAboveTheTalkLowerCut()
    {
        var r = new Rig();
        r.Load();
        var e = r.Host.Entity;
        int h = (int)Math.Ceiling(Rt.ToNumber(r.Host.Get(e, "height")));
        int w = (int)Rt.ToNumber(r.Host.Get(e, "width"));
        r.C.LowerCutGlobalY = () => 600;
        r.C.IllustGlobalX = () => 700;
        r.C.Layout(1280, 720);
        Assert.That(Rt.ToNumber(r.Host.Get(e, "x")), Is.EqualTo(700 - 0x50));
        Assert.That(Rt.ToNumber(r.Host.Get(e, "y")), Is.EqualTo(600 - h));
        r.C.IllustGlobalX = () => 0x4f; // the client tests illust x - 0x50 == -1
        r.C.Layout(1280, 720);
        Assert.That(Rt.ToNumber(r.Host.Get(e, "x")), Is.EqualTo((int)((1280 - w) * 0.5f)));
        Assert.That(Rt.ToNumber(r.Host.Get(e, "y")), Is.EqualTo(0));
    }

    /// <summary>
    /// GMS2 LimitBreak preview normalizes wire item tags via ItemTags.FromWire (101 -> Onix 97 / 40100023, 100 ->
    /// CrystalPiece 96 / 40100001) and shows the packet's price, not the KMS meso substitute fee.
    /// Companion KMS test: <see cref="ThePreviewBindsBothItemsTheIngredientsAndTheMissingMesoFee"/>.
    /// </summary>
    [GameData("gms2")]
    [Test]
    public void Gms2PreviewNormalizesWireItemTagsAndShowsThePacketsFee()
    {
        var r = new Rig();
        r.C.Profile = Ms2.Net.ProtocolProfile.Gms2;
        var askedTags = new List<int>();
        r.ByTag[ItemTags.ByName("Onix")] = 12;
        r.ByTag[ItemTags.ByName("CrystalPiece")] = 0;
        r.C.CountByTag = t => { askedTags.Add(t); return r.ByTag.GetValueOrDefault(t); };
        r.Add(11, r.LimitGrade, 0);
        r.Load();

        var br = Body(0, 11, w =>
        {
            w.WriteByte(2);
            w.WriteInt(0); w.WriteInt(101); w.WriteInt(5);
            w.WriteInt(0); w.WriteInt(100); w.WriteInt(3);
        }, out var p, 7_500_000);
        r.C.OnPacket(p, br);

        Assert.That(askedTags, Is.EqualTo(new[] { ItemTags.ByName("Onix"), ItemTags.ByName("CrystalPiece") }));
        var slotItemIds = r.Model.ItemSlots
            .Where(kv => kv.Key.StartsWith("UnlimitedEnchantDialog_", StringComparison.Ordinal))
            .Select(kv => kv.Value.Item.ItemId).ToList();
        Assert.That(slotItemIds, Does.Contain(40100023));
        Assert.That(slotItemIds, Does.Contain(40100001));
        Assert.That(r.C.Fee, Is.EqualTo(7_500_000), "the packet's own price");
    }

    /// <summary>The GMS2 window (@0x1408a0640) lists the inventory only.</summary>
    [GameData]
    [Test]
    public void TheGms2ListHasNoWornItems()
    {
        var r = new Rig();
        r.C.Profile = Ms2.Net.ProtocolProfile.Gms2;
        r.Add(1, r.LimitGrade, 0);
        r.Add(3, 0, 2, worn: true);
        r.Load();
        Assert.That(r.C.Items.Select(i => i.Uid), Is.EqualTo(new[] { 1L }));
    }
}
