using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;
using Maple2.PacketLib.Tools;

namespace Ms2.Ui.Tests;

/// <summary>The fitting doll window (uifittingdolldialog, vfunc_28 @0x1419339d0, SendFittingDoll @0x141933390, CanWearEquipment
/// @0x141934430, EnableTransformButton @0x141934340, FUN_141934070, OnConfirmTransform @0x141934c10; FUN_14121b840 notices;
/// needs MS2_DATA): the transform callback's results, the confirm box, the button waiting on the player state, the bag members
/// and the close. Texts are not compared.</summary>
[NonParallelizable]
[DataFixture]
public class FittingDollDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables Tables()
    {
        if (packs == null) { packs = TestData.Packs(DataSets.Dir()); src = TestData.Movies(packs); }
        return GameTables.Shared(packs, "en");
    }

    static byte[] Bytes(IOutPacket p) { var w = new ByteWriter(); p.Write(w); return w.Buffer.AsSpan(0, w.Length).ToArray(); }

    sealed class Rig
    {
        public readonly FittingDollDialogController C = new() { DollId = 77 };
        public readonly List<IOutPacket> Sent = new();
        public readonly List<MessageBoxData> Boxes = new();
        public readonly List<FittingDollNotice> Notices = new();
        public readonly List<string> Bags = new();
        public readonly List<string> Freed = new();
        public readonly GameTables T = Tables();
        public readonly UiHost Host;
        public Func<string> Errs;
        public int State;
        public (int, bool) Wear = (0, false);

        public Rig(bool player = true)
        {
            var model = new UiModel(T) { HasLocalPlayer = player };
            C.Send = Sent.Add;
            C.ShowBox = Boxes.Add;
            C.ShowNotice = Notices.Add;
            C.HasPlayer = () => player;
            C.OwnsPlot = _ => true;
            C.Doll = id => id == 77 ? new FittingDollView(11000001, false, 1) : null;
            C.CanWear = _ => Wear;
            C.PlayerState = () => State;
            C.CreateBag = (n, id, skin) => Bags.Add($"{n}/{id}/{skin}");
            C.FreeBag = Freed.Add;
            var (rt, p) = src.Open(C.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = 720;
            p.Translate = k => k.TrimStart('$');
            Errs = () => string.Join("; ", rt.Errors);
            Host = new UiHost(p, C, model);
            Assert.That(Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 10; i++) p.Tick();
        }

        public bool ButtonEnabled() => Rt.ToBoolean(Host.Get(Host.Child("m_transform"), "enabled"));
    }

    [Test]
    public void FittingDollSkinColorUnpacksCommaRgb()
    {
        // FUN_14028c0d0 (commonutil.cpp:314) + FUN_141b6dea0 (fittingdollslot_1.cpp:280-281): "r,g,b" -> Rgba(B, G, R, 0xff)
        var c = FittingDollStore.ParseSkinColor("255,220,190");
        Assert.That((c.R, c.G, c.B, c.A), Is.EqualTo(((byte)255, (byte)220, (byte)190, (byte)255)));
        Assert.That(FittingDollStore.ParseSkinColor("10,20"), Is.EqualTo(default(Rgba)));
        Assert.That(FittingDollStore.ParseSkinColor(""), Is.EqualTo(default(Rgba)));
    }

    [GameData]
    [Test]
    public void TheDollCanWearSendsTheTransformAndTheButtonWaits()
    {
        var r = new Rig();
        Assert.That(r.ButtonEnabled(), Is.True);
        Assert.That(r.C.OnCallback("OnTransform", new object[0]), Is.True);
        Assert.That(r.Sent, Has.Count.EqualTo(1));
        Assert.That(Bytes(r.Sent[0]), Is.EqualTo(new byte[] { 3, 77, 0, 0, 0, 0, 0, 0, 0 }));
        Assert.That(r.C.Transforming, Is.True);
        Assert.That(r.ButtonEnabled(), Is.False);
        Assert.That(r.Notices, Is.Empty);
    }

    [GameData]
    [Test]
    public void TheButtonComesBackOnceThePlayerLeftTheTransformState()
    {
        var r = new Rig();
        r.C.OnCallback("OnTransform", new object[0]);
        r.State = FittingDollDialogController.TransformState;
        r.C.Update();
        Assert.That(r.ButtonEnabled(), Is.False, "still transforming");
        r.State = 1;
        r.C.Update();
        Assert.That(r.ButtonEnabled(), Is.True);
        Assert.That(r.C.Transforming, Is.False);
    }

    [GameData]
    [TestCase(2, 0x85c, 0)]
    [TestCase(0xd, 0x86a, 0)]
    [TestCase(0x15, 0x86b, 0)]
    [TestCase(0x30, 0x85e, 0x30)]
    public void ARefusalShowsItsNoticeAndSendsNothing(int result, int id, int param)
    {
        var r = new Rig();
        r.Wear = (result, false);
        Assert.That(r.C.OnCallback("OnTransform", new object[0]), Is.True);
        Assert.That(r.Sent, Is.Empty);
        Assert.That(r.Boxes, Is.Empty);
        Assert.That(r.Notices, Is.EqualTo(new[] { new FittingDollNotice(id, null, param) }));
        Assert.That(r.ButtonEnabled(), Is.True);
    }

    [Test]
    public void TheKeyNoticesCarryNoStringId()
    {
        Assert.That(FittingDollNotice.For(0x13), Is.EqualTo(new FittingDollNotice(0, "s_item_err_binditem_by_gemstone", 0)));
        Assert.That(FittingDollNotice.For(0x14), Is.EqualTo(new FittingDollNotice(0, "s_fittingdoll_failswap", 0)));
        foreach (var (code, id) in new[] { (0xc, 0x863), (3, 0x85f), (4, 0x860), (1, 0x85d), (5, 0x864), (6, 0x865), (7, 0x866), (8, 0x867), (0x10, 0x868), (0x12, 0x869) })
            Assert.That(FittingDollNotice.For(code).StringId, Is.EqualTo(id), $"code {code}");
    }

    [GameData]
    [Test]
    public void ABoundItemAsksFirstAndOnlyTheYesAnswerSends()
    {
        var r = new Rig();
        r.Wear = (0, true);
        Assert.That(r.C.OnCallback("OnTransform", new object[0]), Is.True);
        Assert.That(r.Sent, Is.Empty, "nothing is sent before the answer");
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        Assert.That(r.Notices, Is.Empty);
        Assert.That(r.ButtonEnabled(), Is.True);
        r.C.OnConfirmTransform(1, r.Boxes[0]);
        Assert.That(r.Sent, Is.Empty);
        r.C.OnConfirmTransform(0, r.Boxes[0]);
        Assert.That(r.Sent, Has.Count.EqualTo(1));
        Assert.That(r.C.Transforming, Is.True);
    }

    [GameData]
    [Test]
    public void WithNoPlayerTheCallbackDoesNothing()
    {
        var r = new Rig(player: false);
        Assert.That(r.C.OnCallback("OnTransform", new object[0]), Is.False);
        Assert.That(r.Sent, Is.Empty);
        Assert.That(r.Bags, Is.Empty);
    }

    [GameData]
    [Test]
    public void TheBagIsCreatedForTheDollAndTheMembersAreSetWithoutErrors()
    {
        // bagID / owner have no getter in the movie, so the values are checked at the bag hook; the write must raise nothing
        var r = new Rig();
        Assert.That(r.Bags, Is.EqualTo(new[] { "FittingDollDialog/77/False" }));
        Assert.That(r.Errs(), Is.Empty);
    }

    [GameData]
    [Test]
    public void AnEquipmentChangeRebuildsTheBagOnce()
    {
        var r = new Rig();
        r.Bags.Clear();
        r.C.OnItemEvent(0x6200046);
        r.C.Update();
        r.C.Update();
        Assert.That(r.Bags, Has.Count.EqualTo(1));
        r.C.OnItemEvent(1);
        r.C.Update();
        Assert.That(r.Bags, Has.Count.EqualTo(1), "another event class changes nothing");
    }

    [GameData]
    [Test]
    public void ClosingClearsTheDollAndFreesTheBag()
    {
        var r = new Rig();
        r.C.Close();
        Assert.That(r.C.DollId, Is.Zero);
        Assert.That(r.Freed, Is.EqualTo(new[] { "FittingDollDialog" }));
    }

    /// <summary>FittingDollStore (CSceneStateGame::OnFittingDoll @0x14172b350, fittingdollslot_1.cpp:258-509) and
    /// FittingDollAction (actionkeyobject.cpp:2124-2193): spawn/equip/unequip/pose/remove lifecycle, nearest search,
    /// ActionKeyTarget.FittingDoll priority, and slot bag bindings.</summary>
    [Test]
    public void FittingDollStoreTracksLifecycleAndActionPriority()
    {
        var store = new FittingDollStore
        {
            ResolveDollItem = id => id == 50100001
                ? (1, true, new[] { 10200001 }, new SkinColor(new Rgba(0x33, 0x22, 0x11, 0), new Rgba(0x66, 0x55, 0x44, 0)), "FittingDoll_F_Default01")
                : null,
        };
        var events = new List<string>();
        store.Spawned += d => events.Add($"spawn:{d.ObjectId}:{d.InstanceId}:{d.Skin}:{d.Gender}");
        store.EquipmentChanged += d => events.Add($"equip:{d.InstanceId}:{d.Worn.Count}");
        store.Posed += (d, res) => events.Add($"pose:{d.InstanceId}:{res}");
        store.Removed += (obj, uid) => events.Add($"remove:{obj}:{uid}");

        var initItem = new EquipItem { Id = 11400001, Uid = 500, Rarity = 3 };
        store.Apply(new FittingDollMessage.Spawn(
            Kind: 42, InstanceId: 9001, Field28: 50100001,
            Position: new System.Numerics.Vector3(100, 200, 0),
            Rotation: new System.Numerics.Vector3(0, 0, 90),
            HasItems: true,
            Items: new[] { new FittingDollMessage.DollItem(500, (byte)EquipSlot.CL, initItem) }));

        var doll = store.Get(9001);
        Assert.That(doll, Is.Not.Null);
        Assert.That(doll.ToView(), Is.EqualTo(new FittingDollView(50100001, true, 1)));
        Assert.That(doll.Worn[(byte)EquipSlot.CL].Id, Is.EqualTo(11400001));
        Assert.That(store.FindNearest(new System.Numerics.Vector3(150, 200, 0)), Is.SameAs(doll));
        Assert.That(store.FindNearest(new System.Numerics.Vector3(900, 200, 0)), Is.Null);
        // the reach is FunctionCubeDistance (135 by default, 125 in the table): a doll one cell (150) away is out of reach, so a
        // portal the pc stands in stays the current action (the home OX stadium portal beside a doll)
        Assert.That(store.FindNearest(new System.Numerics.Vector3(100, 350, 0)), Is.Null);
        Assert.That(store.FindNearest(new System.Numerics.Vector3(100, 330, 0), 125f), Is.Null);
        Assert.That(store.FindNearest(new System.Numerics.Vector3(100, 330, 0)), Is.SameAs(doll));
        Assert.That(FittingDollStore.ActionCaption("Open", "Mannequin"), Is.EqualTo("Open - Mannequin"));

        // ActionKeyPoll priority: functionCube (1) > interact (4..0x12) > fittingDoll (0xe) > portal (0x13) > talk (0x14)
        Assert.That(ActionKeyPoll.Pick(false, true, true, false, false, fittingDoll: true), Is.EqualTo(ActionKeyTarget.FittingDoll));
        Assert.That(ActionKeyPoll.Pick(true, false, false, false, false, fittingDoll: true), Is.EqualTo(ActionKeyTarget.Interact));
        Assert.That(ActionKeyPoll.Pick(true, false, false, false, false, functionCube: true, fittingDoll: true), Is.EqualTo(ActionKeyTarget.FunctionCube));

        // OwnsPlot rejects unowned/offline plots (0 == 0 must be false)
        Assert.That(FittingDollStore.OwnsPlot(0, 0), Is.False);
        Assert.That(FittingDollStore.OwnsPlot(42, 42), Is.True);
        Assert.That(FittingDollStore.OwnsPlot(42, 99), Is.False);

        // Empty FindNearest fast-path allocates 0 bytes (3 rounds for Release tiered JIT)
        var emptyStore = new FittingDollStore();
        var pos = new System.Numerics.Vector3(10, 20, 0);
        for (int i = 0; i < 16; i++) Assert.That(emptyStore.FindNearest(pos), Is.Null);
        long least = long.MaxValue;
        for (int round = 0; round < 3; round++)
        {
            long b0 = System.GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) emptyStore.FindNearest(pos);
            least = System.Math.Min(least, System.GC.GetAllocatedBytesForCurrentThread() - b0);
        }
        Assert.That(least, Is.Zero);

        var equip = new[] { new EquipItem { Id = 11400002, Uid = 501 } };

        // Equip, Unequip, Pose (0x19 does not pose), Remove
        store.Apply(new FittingDollMessage.Equip(9001, new FittingDollMessage.DollItem(501, (byte)EquipSlot.SH, equip[0])));
        Assert.That(doll.Worn.ContainsKey((byte)EquipSlot.SH), Is.True);
        store.Apply(new FittingDollMessage.Unequip(9001, (byte)EquipSlot.CL));
        Assert.That(doll.Worn.ContainsKey((byte)EquipSlot.CL), Is.False);
        store.Apply(new FittingDollMessage.Pose(9001, 0x19));
        store.Apply(new FittingDollMessage.Pose(9001, 0x17));
        store.Apply(new FittingDollMessage.Remove(42));
        Assert.That((store.Count, store.Get(9001)), Is.EqualTo((0, (FittingDollEntity)null)));
        Assert.That(events, Is.EqualTo(new[]
        {
            "spawn:42:9001:True:1",
            "equip:9001:2",
            "equip:9001:1",
            "pose:9001:23",
            "remove:42:9001",
        }));
    }

    sealed class StubInvenOwner : IInvenSlotOwner
    {
        public readonly Dictionary<string, Items.Item> Items = new();
        public readonly List<string> Refreshed = new();
        public bool IsDragSlot(string name) => name != null && name.StartsWith("InventoryDialog.", StringComparison.Ordinal);
        public void RefreshSlot(string name) => Refreshed.Add(name);
        public void SlotDropUnresolved(string name) => Refreshed.Add(name);
        public long? InvenSlotUid(string name) => Items.TryGetValue(name, out var it) ? it.Uid : null;
        public Items.Item FindItem(long uid) => Items.Values.FirstOrDefault(i => i.Uid == uid);
        public bool CanEquipItem(Items.Item item, int slot, int layer) => true;
        public void RequestEquipItem(Items.Item item, int slot, int layer) { }
    }

    [GameData]
    [Test]
    public void ImplementsFittingDollDragOwnerAndExposesTwelveSlots()
    {
        // Runtime failing-before proof: on base 0c4f561c1 FittingDollDialogController does not implement
        // IDragSlotOwner / IFittingDollSlotOwner and GetBagSlotBindings returns empty when no items are worn.
        var r = new Rig();
        Assert.That(r.C, Is.InstanceOf<IDragSlotOwner>());
        Assert.That(r.C, Is.InstanceOf<IFittingDollSlotOwner>());
        var bindings = r.C.GetBagSlotBindings("FittingDollDialog").ToList();
        Assert.That(bindings, Has.Count.EqualTo(12));
        Assert.That(bindings, Does.Contain("FittingDollDialog.8"));
        Assert.That(r.C.IsDragSlot("FittingDollDialog.8"), Is.True);
        Assert.That(r.C.IsDragSlot("FittingDollDialog.99"), Is.False);
    }

    /// <summary>InvenSlot::FUN_14140d350 (invenslot.cpp:1938-1950) on the male non-skin doll: an equipment item whose skin kind
    /// and gender fit is taken; a skin item, a female only item, a non-equipment item and no item are not.</summary>
    [GameData]
    [Test]
    public void TheDollTakesAnItemOfItsSkinKindAndGenderOnly()
    {
        var r = new Rig();
        int fits = 0, skin = 0, female = 0, plain = 0;
        for (int id = 11400001; id <= 11400400; id++)
        {
            var d = r.T.Items.Get(id);
            if (d == null || d.Type != 1) continue;
            if (fits == 0 && !d.HasSkinType && d.IsGenderAllowed(1)) fits = id;
            if (skin == 0 && d.HasSkinType && d.IsGenderAllowed(1)) skin = id;
            if (female == 0 && !d.HasSkinType && !d.IsGenderAllowed(1)) female = id;
        }
        for (int id = 20000001; id <= 20000400 && plain == 0; id++)
            if (r.T.Items.Get(id) is { Type: not 1 }) plain = id;
        Assert.That(fits, Is.Not.EqualTo(0), "an item the doll takes in this data");
        Items.Item Make(int id) => Items.Item.Create(r.T.Items, id, 1);
        Assert.That(r.C.CanEquipFromInventory(Make(fits)), Is.True);
        Assert.That(r.C.CanEquipFromInventory(null), Is.False);
        if (plain != 0) Assert.That(r.C.CanEquipFromInventory(Make(plain)), Is.False, "not an equipment item");
        if (skin != 0) Assert.That(r.C.CanEquipFromInventory(Make(skin)), Is.False, "a skin item on a game doll");
        if (female != 0) Assert.That(r.C.CanEquipFromInventory(Make(female)), Is.False, "a female only item on a male doll");
        Assert.That(plain != 0 || skin != 0 || female != 0, Is.True, "at least one refused kind exists in this data");
    }

    [GameData]
    [Test]
    public void SingleSlotDragBagToDollAndDollToBagSendsMode2AndMode7()
    {
        var r = new Rig();
        // Find a real equippable non-skin coat item in the active data set (works on both KMS and GMS2)
        Items.ItemData pick = null;
        int pickSlot = 0;
        for (int id = 11400001; id <= 11400200; id++)
        {
            var d = r.T.Items.Get(id);
            if (d == null || d.Type != 1 || d.HasSkinType || !d.IsGenderAllowed(1) || d.EquipSubtype == 0x16) continue;
            var m = d.ItemPreset != 0 ? r.T.ItemModels.Get(d.ItemPreset) : null;
            if (m == null || m.FirstSlotType == 0) continue;
            if (Array.IndexOf(FittingDollDialogController.GameSlots, m.FirstSlotType) < 0) continue;
            if (Items.WornEquipment.IsTwoHanded(d, r.T.ItemModels)) continue;
            pick = d;
            pickSlot = m.FirstSlotType;
            break;
        }
        Assert.That(pick, Is.Not.Null, "found a non-skin equip item in data set");
        var item = Items.Item.Create(r.T.Items, pick.Id, 1);
        item.Uid = 4242;

        // Drag start / end invokes movie onDragStart / onDragEnd with 0 AS3 errors
        r.C.OnInventoryDragStart(item);
        r.C.OnInventoryDragEnd();
        Assert.That(r.Errs(), Is.Empty, "onDragStart / onDragEnd AS3 errors");

        // Bag -> Doll matching slot via NotifyDragSlot sends FittingDoll mode 2 (equip)
        var invOwner = new StubInvenOwner();
        invOwner.Items["InventoryDialog.0"] = item;
        var reg = new BindingRegistry();
        reg.Add(invOwner);
        reg.Add((object)r.C as IDragSlotOwner);

        NotifyDragSlot.SlotDragEnd(reg, new object[] { "InventoryDialog.0", r.C.SlotName(pickSlot) });
        Assert.That(r.Sent, Has.Count.EqualTo(1));
        Assert.That(r.Sent[0], Is.EqualTo(new FittingDollEquipRequest(77, 4242, (byte)pickSlot)));
        Assert.That(invOwner.Refreshed, Is.EqualTo(new[] { "InventoryDialog.0" }));

        // Bag -> Doll mismatched slot sends nothing and shows notice 0x10
        int wrongSlot = FittingDollDialogController.GameSlots.First(s => s != pickSlot && !(r.T.ItemModels.Get(pick.ItemPreset)?.HasSlotType(s) ?? false));
        r.Sent.Clear();
        r.Notices.Clear();
        NotifyDragSlot.SlotDragEnd(reg, new object[] { "InventoryDialog.0", r.C.SlotName(wrongSlot) });
        Assert.That(r.Sent, Is.Empty);
        Assert.That(r.Notices, Is.EqualTo(new[] { FittingDollNotice.For(0x10) }));

        // Doll -> Bag (IFittingDollSlotOwner) sends FittingDoll mode 7 (unequip)
        r.Host.Model.ItemSlots[r.C.SlotName(pickSlot)] = FittingDollDialogController.WornSlot(r.C.SlotName(pickSlot), item);
        r.C.FittingDollDroppedOnBag(r.C.SlotName(pickSlot));
        Assert.That(r.Sent, Has.Count.EqualTo(1));
        Assert.That(r.Sent[0], Is.EqualTo(new FittingDollUnequipRequest(77, (byte)pickSlot)));

        // Right-click on doll slot (notifySlotUse button 1) also unequips (FittingDollSlot::vfunc_14)
        r.Sent.Clear();
        Assert.That(r.C.OnCallback("notifySlotUse", new object[] { r.C.SlotName(pickSlot), 1 }), Is.True);
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { new FittingDollUnequipRequest(77, (byte)pickSlot) }));

        // Full bag refuses unequip with notice 1
        r.Sent.Clear();
        r.Notices.Clear();
        r.C.HasBagRoom = _ => false;
        r.C.FittingDollDroppedOnBag(r.C.SlotName(pickSlot));
        Assert.That(r.Sent, Is.Empty);
        Assert.That(r.Notices, Is.EqualTo(new[] { FittingDollNotice.For(1) }));
    }

    [GameData]
    [Test]
    public void OpensOrFocusesInventoryAndPlacesSideBySide()
    {
        int opened = 0, focused = 0;
        var posIds = new List<int>();
        var model = new UiModel(Tables()) { HasLocalPlayer = true };
        var c = new FittingDollDialogController
        {
            DollId = 77,
            HasPlayer = () => true,
            OwnsPlot = _ => true,
            Doll = id => id == 77 ? new FittingDollView(11000001, false, 1) : null,
            OpenInventory = () => null,
            OpenInventoryDialog = () => opened++,
            BringInventoryToFront = () => focused++,
        };
        c.InventoryWindowPos += posIds.Add;
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720; p.Translate = k => k.TrimStart('$');
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, string.Join("; ", rt.Errors));
        Assert.That((opened, focused), Is.EqualTo((1, 0)), "closed inventory is opened on load");

        c.PlaceBesideInventory();
        Assert.That(posIds, Is.EqualTo(new[] { FittingDollDialogController.UiId }), "closed inventory gets openWindowPos 0x4e77");
    }

    /// <summary>vfunc_66 (uifittingdolldialog.cpp:246-268) with the inventory closed sends "openWindowPos" once; the inventory's
    /// answer (uiinventorydialog.cpp:813-824, :1569-1579) never asks the doll again, so an inventory that does not open leaves the
    /// doll where it is.</summary>
    [GameData]
    [Test]
    public void TheInventoryAnswerThatDidNotOpenTheInventoryDoesNotAskAgain()
    {
        var model = new UiModel(Tables()) { HasLocalPlayer = true };
        var c = new FittingDollDialogController
        {
            DollId = 77,
            HasPlayer = () => true,
            OwnsPlot = _ => true,
            Doll = id => id == 77 ? new FittingDollView(11000001, false, 1) : null,
            OpenInventory = () => null,
        };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720; p.Translate = k => k.TrimStart('$');
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, string.Join("; ", rt.Errors));
        int asks = 0;
        c.InventoryWindowPos += _ => { asks++; if (asks < 3) c.PlaceBesideOpenedInventory(); };
        c.PlaceBesideInventory();
        Assert.That(asks, Is.EqualTo(1), "one openWindowPos, the refused inventory's answer does not ask again");
    }

    [GameData]
    [Test]
    public void BoundDollSlotsReceiveSlotTypeAndHighlightOnInventoryDrag()
    {
        var r = new Rig();
        var equip = r.Host.Child("m_equip") as AsContainer;
        Assert.That(equip, Is.Not.Null);
        Assert.That(equip.Children.Count, Is.EqualTo(12));

        var types = new HashSet<string>();
        foreach (var ch in equip.Children)
        {
            string st = Rt.ToString(r.Host.Get(ch, "m_strSlotType"));
            types.Add(st);
            Assert.That(st, Does.Not.StartWith("slot"), "OnBindData must replace default instance name with equip slot type");
            var slotType = r.Host.Get(ch, "m_slotType") as AsContainer;
            var bg = slotType != null ? r.Host.Get(slotType, "m_bg") as AsContainer : null;
            Assert.That(bg?.Children.Count, Is.EqualTo(1), $"slot {st} must populate m_slotType.m_bg silhouette");
        }
        Assert.That(types, Is.EquivalentTo(FittingDollDialogController.GameSlots.Select(Items.ItemModelTable.SlotName)));

        // Dragging an equippable cap ("CP") activates only the matching CP slot via onDragStart
        Items.ItemData capData = null;
        for (int id = 11300001; id <= 11300200; id++)
        {
            var d = r.T.Items.Get(id);
            if (d == null || d.Type != 1 || d.HasSkinType || !d.IsGenderAllowed(1)) continue;
            if (d.ItemPreset != 0 && r.T.ItemModels.Get(d.ItemPreset)?.FirstSlotType == 6) { capData = d; break; }
        }
        Assert.That(capData, Is.Not.Null, "found a cap item in data set");
        var cap = Items.Item.Create(r.T.Items, capData.Id, 1);
        r.C.OnInventoryDragStart(cap);
        var active = equip.Children
            .Where(ch => Rt.ToString(r.Host.Get(ch, "currentLabel")) == "active")
            .Select(ch => Rt.ToString(r.Host.Get(ch, "m_strSlotType")))
            .ToArray();
        Assert.That(active, Is.EqualTo(new[] { "CP" }), "onDragStart must activate the matching CP slot");

        r.C.OnInventoryDragEnd();
        Assert.That(equip.Children.Any(ch => Rt.ToString(r.Host.Get(ch, "currentLabel")) == "active"), Is.False, "onDragEnd clears highlight");
    }

    /// <summary>FittingDollSlot::vfunc_8 (fittingdollslot_2.cpp:244-253): SetEquipItem(.., 0x49) writes no level and no usable-state
    /// marks; the marks (here "disable") are set for the plot's owner only, never for a visitor.</summary>
    [GameData]
    [Test]
    public void TheUsableStateMarksOfAWornSlotAreForThePlotOwnerOnly()
    {
        var r = new Rig();
        Items.ItemData pick = null; int pickSlot = 0;
        for (int id = 11400001; id <= 11400200 && pick == null; id++)
        {
            var d = r.T.Items.Get(id);
            if (d == null || d.Type != 1 || d.HasSkinType) continue;
            var m = d.ItemPreset != 0 ? r.T.ItemModels.Get(d.ItemPreset) : null;
            if (m == null || Array.IndexOf(FittingDollDialogController.GameSlots, m.FirstSlotType) < 0) continue;
            pick = d; pickSlot = m.FirstSlotType;
        }
        Assert.That(pick, Is.Not.Null, "found an equip item in data set");
        var item = Items.Item.Create(r.T.Items, pick.Id, 1); item.Uid = 4242;
        string name = r.C.SlotName(pickSlot);
        r.Host.Model.ItemSlots[name] = FittingDollDialogController.WornSlot(name, item);
        r.Host.Model.ItemSlotSources = new() { UsableState = _ => 2 };

        r.C.OwnsPlot = _ => false;
        var visitor = r.C.GetBinding(name);
        Assert.That(visitor, Is.Not.Null);
        Assert.That(Rt.ToBoolean(r.Host.Get(visitor, "disable")), Is.False, "a visitor sees no usable-state mark");
        Assert.That(Rt.IsNullish(r.Host.Get(visitor, "level")), Is.True, "SetEquipItem(.., 0x49) writes no level");

        r.C.OwnsPlot = _ => true;
        var owner = r.C.GetBinding(name);
        Assert.That(Rt.ToBoolean(r.Host.Get(owner, "disable")), Is.True, "the plot owner gets the usable-state mark");
        Assert.That(Rt.IsNullish(r.Host.Get(owner, "level")), Is.True);
    }

    /// <summary>A bag slot as the drop target: InventoryController.SlotDroppedOn's fitting doll branch (a doll slot dropped on a
    /// bag slot: FittingDollDroppedOnBag, then the source pushed again), without the inventory movie.</summary>
    sealed class BagDropStub : IDragSlotOwner
    {
        public bool IsDragSlot(string name) => name != null && name.StartsWith("InventoryDialog.", StringComparison.Ordinal);
        public void RefreshSlot(string name) { }
        public void SlotDropUnresolved(string name) { }
        public void SlotDroppedOn(string name, string source, IDragSlotOwner sourceOwner)
        {
            if (sourceOwner is IFittingDollSlotOwner doll && doll.IsDragSlot(source))
            {
                doll.FittingDollDroppedOnBag(source);
                sourceOwner.RefreshSlot(source);
            }
        }
    }

    /// <summary>Runtime failing-before proof: with the worn slot built with 0x405 (DisableDrag, 0x400) BaseSlot.enableClick is
    /// false, DragSlot.handleMouseDown never arms the stage listeners and no DRAG_START reaches NotifyDragSlot.SlotDragStart.</summary>
    [GameData]
    [Test]
    public void ADragStartedOnAWornDollSlotReachesTheStageAndItsDropOnTheBagUnequips()
    {
        var r = new Rig();
        Items.ItemData pick = null; int pickSlot = 0;
        for (int id = 11400001; id <= 11400200; id++)
        {
            var d = r.T.Items.Get(id);
            if (d == null || d.Type != 1 || d.HasSkinType || !d.IsGenderAllowed(1) || d.EquipSubtype == 0x16) continue;
            var m = d.ItemPreset != 0 ? r.T.ItemModels.Get(d.ItemPreset) : null;
            if (m == null || m.FirstSlotType == 0) continue;
            if (Array.IndexOf(FittingDollDialogController.GameSlots, m.FirstSlotType) < 0) continue;
            if (Items.WornEquipment.IsTwoHanded(d, r.T.ItemModels)) continue;
            pick = d; pickSlot = m.FirstSlotType; break;
        }
        Assert.That(pick, Is.Not.Null, "found a non-skin equip item in data set");
        var item = Items.Item.Create(r.T.Items, pick.Id, 1); item.Uid = 4242;
        string name = r.C.SlotName(pickSlot);
        r.Host.Model.ItemSlots[name] = FittingDollDialogController.WornSlot(name, item);
        r.C.TellBag();                                   // the owner flag: the home owner may take the item off
        var p = r.Host.Player;
        for (int i = 0; i < 10; i++) p.Tick();
        var slot = (AsDisplayObject)((AsContainer)r.Host.Child("m_equip")).Children.Cast<AsObject>()
            .Single(ch => Rt.ToString(r.Host.Get(ch, "binding")) == name);
        var b = slot.GetBounds(null);
        double x = b.X + b.W / 2, y = b.Y + b.H / 2;

        var stage = new UiStage();
        stage.Add(r.Host, () => (x, y), () => 0);
        var sounds = new List<long>();
        r.C.ItemSound = it => sounds.Add(it.Uid);          // FittingDollSlot::vfunc_20 on drag start and vfunc_21 on drag end
        var bag = new BagDropStub();
        stage.DragSlots.Add(bag);

        // mouse down on the worn slot, then a move past the drag threshold: DragSlot.handleMouseMove dispatches DRAG_START
        p.MouseMove(x, y);
        p.MouseButton(true);
        p.MouseMove(x + 10, y + 10);
        p.MouseMove(x + 200, y + 40);
        Assert.That(r.Errs(), Is.Empty, "AS3 errors");
        Assert.That(sounds, Is.EqualTo(new long[] { 4242 }), "NotifyDragSlot.SlotDragStart reached the worn slot (its item sound)");

        // dropped on a bag slot (FittingDollSlot dropped on InvenSlot, invenslot.cpp:1233): the same unequip as the right-click
        p.MouseButton(false);
        Assert.That(r.Sent, Is.Empty, "a drop on nothing only refreshes the slot (SlotDropUnresolved)");
        NotifyDragSlot.SlotDragEnd(stage.DragSlots, new object[] { name, "InventoryDialog.3" });
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { new FittingDollUnequipRequest(77, (byte)pickSlot) }));
        r.Sent.Clear();
        Assert.That(r.C.OnCallback("notifySlotUse", new object[] { name, 1 }), Is.True);
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { new FittingDollUnequipRequest(77, (byte)pickSlot) }));
    }

    /// <summary>UIFittingDollDialog::CanWearEquipment (uifittingdolldialog.cpp:411-487) with FittingDollPC::FUN_14121c870 and
    /// FUN_14121c910 (fittingdollslot_1.cpp:472-500) on real items: the doll's items are asked for the player's use, equip
    /// and binding, the player's worn items only for the doll's gender and only when they are of the doll's kind.</summary>
    [Test, GameData]
    public void ATransformAsksTheDollsItemsThenTheWornOnesOfItsKind()
    {
        var t = Tables();
        var items = t.Items;
        var models = t.ItemModels;
        int Pick(System.Func<ItemData, bool> ok) =>
            items.Ids().OrderBy(i => i)
                .First(i => items.Get(i) is { Type: 1 } d && models.Get(d.ItemPreset)?.FirstSlotType == 8 && ok(d));
        int game = Pick(d => !d.HasSkinType && d.GenderLimit == 2);
        int skin = Pick(d => d.HasSkinType && d.GenderLimit == 2);
        int skinMale = Pick(d => d.HasSkinType && d.GenderLimit == 0);
        int skinFemale = Pick(d => d.HasSkinType && d.GenderLimit == 1);
        int hair = items.Ids().Where(i => i / 100000 == 102).First(i => items.Get(i) is { } d && WornEquipment.IsBodyKind(d, models));

        EquipItem At(int id, EquipSlot slot = EquipSlot.CL) => new() { Id = id, Uid = id, Rarity = 1, Slot = slot };
        FittingDollEntity Doll(bool skinDoll, int gender, params EquipItem[] on)
        {
            var d = new FittingDollEntity { ObjectId = 1, InstanceId = 2, ItemId = 3, Skin = skinDoll, Gender = gender };
            foreach (var e in on) d.Worn[(byte)e.Slot] = e;
            return d;
        }
        var asked = new List<(int Id, int Slot)>();
        (int, bool) Ask(FittingDollEntity doll, EquipItem[] worn = null, EquipItem[] outfit2 = null, bool dead = false, bool owns = true,
            int useError = 0, bool canEquip = true)
        {
            asked.Clear();
            return FittingDollStore.CanWearEquipment(doll, dead, owns,
                doll == null ? null : EquipmentSlots.Of(doll.VisualEquips(), null, items, models),
                EquipmentSlots.Of(worn ?? System.Array.Empty<EquipItem>(), outfit2, items, models), models,
                _ => useError, (item, slot) => { asked.Add((item.ItemId, slot)); return canEquip; });
        }
        EquipItem Binds(int id, bool bound) { var e = At(id); e.Transfer.Rule = 8 | 1; e.Transfer.HasBinding = bound; return e; }

        Assert.Multiple(() =>
        {
            // the doll and the plot first
            Assert.That(Ask(null, dead: true, owns: false), Is.EqualTo((FittingDollDialogController.NoDoll, false)));
            Assert.That(Ask(Doll(false, 0, At(game)), dead: true, owns: false), Is.EqualTo((2, false)), "the plot before the player's death");

            // the worn items: the other kind is skipped, the doll's kind has to allow its gender
            Assert.That(Ask(Doll(false, 1), new[] { At(skinMale) }), Is.EqualTo((0, false)), "a costume, game doll");
            Assert.That(Ask(Doll(true, 1), new[] { At(game) }), Is.EqualTo((0, false)), "game gear, skin doll");
            Assert.That(Ask(Doll(false, 1), new[] { At(game), At(skinMale) }), Is.EqualTo((0, false)), "gear under a male costume, female game doll");
            Assert.That(Ask(Doll(true, 1), new[] { At(game), At(skinMale) }), Is.EqualTo((8, false)), "a male costume, female skin doll");
            Assert.That(Ask(Doll(true, 0), new[] { At(game), At(skinFemale) }), Is.EqualTo((7, false)), "a female costume, male skin doll");
            Assert.That(Ask(Doll(true, 0), new[] { At(game), At(skinMale) }), Is.EqualTo((0, false)), "a male costume, male skin doll");
            Assert.That(Ask(Doll(true, 1), null, new[] { At(skinMale) }), Is.EqualTo((0, false)), "the variant-2 outfit is never asked");
            Assert.That(Ask(Doll(false, 0), new[] { Binds(game, true) }), Is.EqualTo((0, false)), "the player's bound item is no reason to ask");
            Assert.That(asked, Is.Empty, "the worn items are not asked for the player's use");

            // the doll's items: the player's use of them
            Assert.That(Ask(Doll(false, 0, At(game)), dead: true), Is.EqualTo((0xb, false)));
            Assert.That(Ask(Doll(false, 0), dead: true), Is.EqualTo((0, false)), "death is only asked at a doll item");
            Assert.That(Ask(Doll(false, 0, At(game)), useError: 3), Is.EqualTo((6, false)));
            Assert.That(asked, Is.Empty, "the use error comes before CanEquipItem");
            Assert.That(Ask(Doll(false, 0, At(game)), canEquip: false), Is.EqualTo((5, false)));
            Assert.That(asked, Is.EqualTo(new[] { (game, 8) }), "at the model's first group");
            Assert.That(Ask(Doll(false, 0, At(hair, EquipSlot.HR)), dead: true, useError: 3, canEquip: false), Is.EqualTo((0, false)), "hair is skipped");

            // the doll's items that become bound
            Assert.That(Ask(Doll(false, 0, Binds(game, false))), Is.EqualTo((0, true)), "becomes bound: asks first");
            Assert.That(Ask(Doll(false, 0, Binds(game, true))), Is.EqualTo((0, false)), "bound already");
            Assert.That(Ask(Doll(false, 0, At(game))), Is.EqualTo((0, false)), "no binding rule");
            Assert.That(Ask(Doll(true, 1, Binds(skin, false)), new[] { At(skinMale) }), Is.EqualTo((8, false)), "a refusal comes before the box");
        });
    }

    /// <summary>A dual-wield weapon (FUN_14053d510) goes back to the hand the doll holds it in (CItem::FUN_140527a20,
    /// item.cpp:1278), any other weapon to its model's first group.</summary>
    [Test, GameData]
    public void ADollsDualWieldWeaponIsAskedAtItsHand()
    {
        var t = Tables();
        int dagger = t.Items.Ids().OrderBy(i => i).First(i => t.Items.Get(i) is { HasSkinType: false } d && WornEquipment.IsDualWieldWeapon(d)
            && t.ItemModels.Get(d.ItemPreset)?.FirstSlotType == EquipmentSlots.OwnSlotGroup);
        var doll = new FittingDollEntity { ObjectId = 1, InstanceId = 2 };
        doll.Worn[(byte)EquipSlot.RH] = new EquipItem { Id = dagger, Uid = 1, Slot = EquipSlot.RH };
        doll.Worn[(byte)EquipSlot.LH] = new EquipItem { Id = dagger, Uid = 2, Slot = EquipSlot.LH };
        var slots = new List<int>();
        FittingDollStore.CanWearEquipment(doll, false, true, EquipmentSlots.Of(doll.VisualEquips(), null, t.Items, t.ItemModels), null,
            t.ItemModels, _ => 0, (_, slot) => { slots.Add(slot); return true; });
        Assert.That(slots, Is.EquivalentTo(new[] { (int)EquipSlot.RH, (int)EquipSlot.LH }));
    }

    /// <summary>Every fitting doll of the data: its default items (InitFromItem, fittingdollslot_1.cpp:276-286) are body
    /// kinds only, so a transform never asks for the player's use of them.</summary>
    [Test, GameData]
    public void EveryDollsDefaultItemsAreBodyKinds()
    {
        var t = Tables();
        int dolls = 0, body = 0;
        var other = new List<int>();
        foreach (int id in t.Items.Ids())
        {
            if (t.Items.Get(id) is not { InstallObjCode: not 0 } || FittingDollStore.ResolveFromTables(t, id) is not { } meta) continue;
            dolls++;
            foreach (int item in meta.DefaultItems)
                if (WornEquipment.IsBodyKind(t.Items.Get(item), t.ItemModels)) body++; else other.Add(item);
        }
        Assert.That(dolls, Is.GreaterThan(300));
        Assert.That(body, Is.GreaterThan(0));
        Assert.That(other, Is.Empty);
    }

    /// <summary>The same drag dropped on a slot of the bag drawn without a movie: the two windows share the stage.</summary>
    [GameData]
    [Test]
    public void AWornDollSlotDraggedOntoTheNativeBagUnequips()
    {
        var r = new Rig();
        const int Slot = 3;
        var pick = Enumerable.Range(11400001, 200).Select(r.T.Items.Get).First(d => d is { Type: 1, HasSkinType: false } && d.IsGenderAllowed(1));
        var item = Items.Item.Create(r.T.Items, pick.Id, 1); item.Uid = 4242;
        int gameSlot = r.T.ItemModels.Get(pick.ItemPreset).FirstSlotType;
        string name = r.C.SlotName(gameSlot);
        r.Host.Model.ItemSlots[name] = FittingDollDialogController.WornSlot(name, item);
        r.C.TellBag();
        var p = r.Host.Player;
        for (int i = 0; i < 10; i++) p.Tick();
        var slot = (AsDisplayObject)((AsContainer)r.Host.Child("m_equip")).Children.Cast<AsObject>()
            .Single(ch => Rt.ToString(r.Host.Get(ch, "binding")) == name);
        var b = slot.GetBounds(null);
        double x = b.X + b.W / 2, y = b.Y + b.H / 2;

        var bag = new InventoryController { View = new InventoryView(new ItemBook { TabOf = _ => 0, BaseSlots = _ => 48 }) };
        var native = new BagWindowHost(bag);
        native.Player.StageW = 1280; native.Player.StageH = 720;
        var bagHost = new UiHost(native.Player, bag, r.Host.Model);
        Assert.That(bagHost.Load(), Is.True);
        for (int i = 0; i < 60 && native.Running; i++) native.Advance(0.05);
        native.Player.Tick(); bag.Process();
        var stage = new UiStage();
        (double X, double Y) onBag = (-1, -1);
        stage.Add(r.Host, () => (x, y), () => 0);
        stage.Add(bagHost, () => onBag, () => 1);
        native.Join(stage);

        p.MouseMove(x, y);
        p.MouseButton(true);
        p.MouseMove(x + 10, y + 10);
        var (sx, sy) = native.Window.SlotPlace(Slot);
        onBag = native.Entity.LocalToGlobal(sx + 30, sy + 30);
        Assert.That(native.SlotBindingAt(onBag.X, onBag.Y), Is.EqualTo(InventoryController.SlotName(Slot)));
        p.MouseMove(x + 200, y + 40);
        p.MouseButton(false);
        Assert.That(r.Errs(), Is.Empty, "AS3 errors");
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { new FittingDollUnequipRequest(77, (byte)gameSlot) }));
    }
}
