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

/// <summary>The enchant transform window (uiitemenchanttransformdialog as UIItemEnchantTransformDialog, UI 0x4e6e) and the rows
/// it reads (CItemEnchantTransformTable: MakeKey @0x140592090, CanTransform @0x140592110, FindByItem @0x1405924d0): the list
/// (FUN_140c3d5a0), the pick (OnSelectTargetItem / SelectTargetItem), the send (OnSubmitTransform), the 0x104 answer
/// (OnTransformResult), the retry and the close.</summary>
[DataFixture]
public class ItemEnchantTransformDialogTests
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

    sealed class Rig
    {
        public ItemEnchantTransformDialogController C = new();
        public List<IOutPacket> Sent = new();
        public List<string> Notices = new();
        public List<MessageBoxData> Boxes = new();
        public List<Item> Gear = new();
        public long Money, Now = 1_000_000;
        public UiModel Model;
        public UiHost Host;
        public Player Player;
        // the first row: its input item, rank, enchant level and the row
        public int Id, Rank, Enchant;
        public ItemEnchantTransformTable.Row Row;

        public Rig()
        {
            Packs();
            Model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
            var table = Model.Tables.EnchantTransform;
            foreach (int id in table.ItemIds.OrderBy(i => i))
            {
                var d = Model.Tables.Items.Get(id);
                if (d == null) continue;
                for (int rank = 1; rank <= 6 && Row == null; rank++)
                    for (int e = 0; e <= 20 && Row == null; e++)
                        if (table.Find(id, rank, d.LevelLimit, e, d.EquipSubtype) is { } row) { Id = id; Rank = rank; Enchant = e; Row = row; }
                if (Row != null) break;
            }
            if (Row == null) Assert.Ignore("the data has no enchant transform row for a known item");
            C.Send = Sent.Add;
            C.GearItems = () => Gear;
            C.Now = () => Now;
            C.Money = () => Money;
            C.ShowData = Boxes.Add;
            C.NoticeText += Notices.Add;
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

        public string T(string key) => Model.Tables.Common(key) ?? "";

        public Item Add(long uid, int enchant = -1, int lockState = 0, long unlock = 0, int rank = 0)
        {
            var it = Item.Create(Model.Tables.Items, Id, Rank);
            it.Rarity = rank == 0 ? Rank : rank;
            it.Uid = uid;
            it.EnchantLevel = enchant < 0 ? Enchant : enchant;
            it.LockState = lockState;
            it.UnlockTime = unlock;
            Gear.Add(it);
            return it;
        }
    }

    /// <summary>An item given from outside is picked as a click on it in the list picks it.</summary>
    [GameData]
    [Test]
    public void AnItemItIsOpenedForIsPicked()
    {
        var r = new Rig();
        r.Add(1); var second = r.Add(2);
        r.C.FirstItem = 2;
        r.Load();
        Assert.That(r.C.Selected, Is.SameAs(second));
        r.C.Pick(1);
        Assert.That(r.C.Selected?.Uid, Is.EqualTo(1));
    }

    [GameData]
    [Test]
    public void RowsLoadAndTheKeyLeavesTheLimitLevelOut()
    {
        var r = new Rig();
        var t = r.Model.Tables.EnchantTransform;
        Assert.That(t.RowCount, Is.GreaterThan(0));
        Assert.That(ItemEnchantTransformTable.MakeKey(1, 2, 3, 4, 5), Is.EqualTo("1-5-4-2-(4)"), "id, slot, enchant, rank, then the literal (4)");
        var d = r.Model.Tables.Items.Get(r.Id);
        Assert.That(t.Find(r.Id, r.Rank, d.LevelLimit + 37, r.Enchant, d.EquipSubtype), Is.SameAs(r.Row), "any required level finds the row");
        Assert.That(t.Find(r.Id, r.Rank, d.LevelLimit, r.Enchant, d.EquipSubtype + 1000), Is.Null, "another slot does not");
        Assert.That(r.Row.Outputs, Is.Not.Empty);
        Assert.That(r.Row.Outputs.All(o => o.Id != 0 && o.Rank != 0 && o.Count != 0), Is.True);
    }

    [GameData]
    [Test]
    public void CanTransformNeedsTheRowAndNoLock()
    {
        var r = new Rig();
        var t = r.Model.Tables.EnchantTransform;
        Assert.That(t.CanTransform(r.Add(1), r.Now), Is.True);
        Assert.That(t.CanTransform(r.Add(2, enchant: r.Enchant + 50), r.Now), Is.False, "no row at that enchant level");
        Assert.That(t.CanTransform(r.Add(3, lockState: 1), r.Now), Is.False, "locked");
        Assert.That(t.CanTransform(r.Add(4, unlock: r.Now + 10), r.Now), Is.False, "still unlocking");
        Assert.That(t.CanTransform(r.Add(5, unlock: r.Now - 10), r.Now), Is.True, "unlocked");
        Assert.That(t.CanTransform(null, r.Now), Is.False);
    }

    [GameData]
    [Test]
    public void TheListHoldsTheItemsThatCanTransformAndTheSubmitStartsOff()
    {
        var r = new Rig();
        r.Add(1);
        r.Add(2, lockState: 1);
        r.Add(3);
        r.Load();
        var c = r.C;
        Assert.That(c.State, Is.EqualTo(0));
        Assert.That(c.Targets.Select(i => i.Uid), Is.EqualTo(new[] { 1L, 3L }));
        Assert.That(c.GetBagSlotBindings(ItemEnchantTransformDialogController.TargetBag),
            Is.EqualTo(new[] { "ItemEnchantTransformDialog.Target.0", "ItemEnchantTransformDialog.Target.1" }));
        Assert.That(c.SubmitLabel, Is.EqualTo(r.T("s_item_enchant_transform_submit")));
        Assert.That(c.SubmitEnabled, Is.False);
        Assert.That(r.Host.Child("m_board"), Is.Not.Null, "the board is the root's child");
        Assert.That(r.Host.Child("m_targetItems"), Is.Not.Null);
    }

    [GameData]
    [Test]
    public void APickShowsTheFeeAndOutputsAndEnablesTheSubmit()
    {
        var r = new Rig();
        r.Add(1);
        r.Load();
        var c = r.C;
        Assert.That(c.OnCallback("OnSelectTargetItem", new object[] { 5.0 }), Is.True, "answered");
        Assert.That(c.State, Is.EqualTo(0), "an index past the list does nothing");
        c.OnCallback("OnSelectTargetItem", new object[] { 0.0 });
        Assert.That(r.Boxes, Is.Empty, "no high roll: no box");
        Assert.That(c.State, Is.EqualTo(1));
        Assert.That(c.Selected?.Uid, Is.EqualTo(1));
        Assert.That(c.SubmitEnabled, Is.True);
        Assert.That(c.FeeText, Is.EqualTo(ClientFormat.Format(r.T("s_item_enchant_transform_fee"), r.Row.NeedMeso.ToString("N0", System.Globalization.CultureInfo.InvariantCulture))));
        Assert.That(c.Outputs.Select(o => o.Data.Id), Is.EqualTo(r.Row.Outputs.Where(o => r.Model.Tables.Items.Get(o.Id) != null).Select(o => o.Id)));
        Assert.That(c.Outputs.Select(o => (int)o.Count), Is.EqualTo(r.Row.Outputs.Where(o => r.Model.Tables.Items.Get(o.Id) != null).Select(o => o.Count)));
        Assert.That(r.Model.ItemSlots.ContainsKey(ItemEnchantTransformDialogController.SelectSlot), Is.True);
        Assert.That(r.Model.ItemSlots.ContainsKey(ItemEnchantTransformDialogController.OutputBag + ".0"), Is.True);
        Assert.That(r.Sent, Is.Empty);
    }

    [GameData]
    [Test]
    public void TheSubmitNeedsTheFeeThenSendsTheUid()
    {
        var r = new Rig();
        r.Add(0x1122334455667788);
        r.Load();
        var c = r.C;
        c.OnCallback("OnSubmitTransform", Array.Empty<object>());
        Assert.That(r.Sent, Is.Empty, "nothing picked");
        c.OnSelectTargetItem(0);
        r.Money = r.Row.NeedMeso - 1;
        if (r.Row.NeedMeso > 0)
        {
            c.OnSubmitTransform();
            Assert.That(r.Sent, Is.Empty, "too few mesos");
            Assert.That(r.Notices, Is.EqualTo(new[] { r.Model.Tables.Common(ItemEnchantTransformDialogController.LackMesoNotice) ?? "" }));
        }
        r.Money = r.Row.NeedMeso;
        c.OnSubmitTransform();
        Assert.That(r.Sent, Has.Count.EqualTo(1));
        Assert.That(r.Sent[0], Is.InstanceOf<TransferEnchantRequest>());
        Assert.That(r.Sent[0].Op, Is.EqualTo(Ms2.Net.Outbound.TransferEnchant));
        Assert.That(Hex(r.Sent[0]), Is.EqualTo("8877665544332211"));
        Assert.That(c.SubmitEnabled, Is.False, "the submit waits for the answer");
    }

    [GameData]
    [Test]
    public void TheAnswerOffersTheRetryWhichStartsOver()
    {
        var r = new Rig();
        r.Add(1);
        r.Load();
        var c = r.C;
        c.OnTransformResult();
        Assert.That(c.State, Is.EqualTo(0), "only after a pick");
        c.OnSelectTargetItem(0);
        r.Money = r.Row.NeedMeso;
        c.OnSubmitTransform();
        r.Gear.Clear();                                     // the server took the item
        c.OnTransformResult();
        Assert.That(c.State, Is.EqualTo(2));
        Assert.That(c.SubmitLabel, Is.EqualTo(r.T("s_item_enchant_transform_retry")));
        Assert.That(c.SubmitEnabled, Is.True);
        Assert.That(c.Targets, Is.Empty, "the list is filled again");
        c.OnSelectTargetItem(0);
        Assert.That(c.State, Is.EqualTo(2), "no pick in state 2");
        c.OnCallback("OnSubmitRetry", Array.Empty<object>());
        Assert.That(c.State, Is.EqualTo(0));
        Assert.That(c.Selected, Is.Null);
        Assert.That(c.Outputs, Is.Empty);
        Assert.That(c.SubmitLabel, Is.EqualTo(r.T("s_item_enchant_transform_submit")));
        Assert.That(c.SubmitEnabled, Is.False);
    }

    [GameData]
    [Test]
    public void TheCloseDropsTheSlots()
    {
        var r = new Rig();
        r.Add(1);
        r.Load();
        r.C.OnSelectTargetItem(0);
        r.C.Close();
        Assert.That(r.Model.ItemSlots.Keys.Any(k => k.StartsWith(ItemEnchantTransformDialogController.Name + ".", StringComparison.Ordinal)), Is.False);
        Assert.That(r.C.Targets, Is.Empty);
        Assert.That(r.C.Selected, Is.Null);
    }

    /// <summary>vfunc_43: above the talk window's lower cut at its illustration x - 0x50 (align 5); without the talk window,
    /// align 1 (top centre).</summary>
    [GameData]
    [Test]
    public void EnchantTransformLayoutPlacesTheWindowAboveTheTalkLowerCut()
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
}
