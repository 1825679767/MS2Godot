using Ms2.Avm2.Flash;
using Ms2.Avm2;
using Ms2.Formats.Pack;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;
using Maple2.PacketLib.Tools;

namespace Ms2.Ui.Tests;

/// <summary>The item edit dialog (uiitemeditdialog, UIItemEditDialog @0x1419bca20 and friends; needs MS2_DATA): the buttons, the save
/// and reset on slot 6, the close ask, the result box of mode 8, the listeners, the flow, the router and the talk open.</summary>
[DataFixture]
public class ItemEditDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static void Packs()
    {
        if (packs != null) return;
        var d = DataSets.Dir();
        packs = TestData.Packs(d);
        src = TestData.Movies(packs);
    }

    sealed class Cust : IBeautyCustomize
    {
        public int EditItemId { get; set; } = 11100000;
        public bool HasChanges { get; set; }
        public bool HasStyleChanges { get; set; }
        public bool IsEditItemAdded { get; set; }
        public bool IsEditItemColorChanged { get; set; }
        public bool IsDragging { get; set; }
        public List<string> Calls = new();
        public void UpdateEditItems() => Calls.Add("update");
        public bool CommitSlot(int s) { Calls.Add("commit" + s); return true; }
        public void RestoreSlot(int s) => Calls.Add("restore" + s);
        public void SelectSlot(int s) => Calls.Add("select" + s);
        public void StopDrag() => Stops++;
        public int Stops;
        public IItemDragListener DragListener { get; set; }
    }

    sealed class Rig
    {
        public ItemEditDialogController C = new();
        public Cust Cu = new();
        public List<MessageBoxData> Boxes = new();
        public int Left, Closed;
        public Rig(bool load = true)
        {
            Packs();
            var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
            C.Customize = Cu;
            C.ShowData = Boxes.Add;
            C.Left += () => Left++;
            C.Closed += () => Closed++;
            var (rt, p) = src.Open(C.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = 720;
            p.Translate = k => k.TrimStart('$');
            var host = new UiHost(p, C, model);
            if (load) { Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors)); for (int i = 0; i < 10; i++) p.Tick(); }
        }

        public bool SaveOn => C.IsSaveEnabled();
        public bool ResetOn => C.Host.Child("m_reset") is { } b && Rt.ToBoolean(C.Host.Get(b, "enabled"));
    }

    [GameData]
    [Test] public void TheButtonsStartOff() {
        var r = new Rig();
        Assert.That((r.SaveOn, r.ResetOn), Is.EqualTo((false, false)));
    }

    [GameData]
    [Test] public void AChangeOfTheEditItemSwitchesTheButtonsOn() {
        var r = new Rig();
        r.C.OnCustomizeChanged(5);
        Assert.That((r.SaveOn, r.ResetOn), Is.EqualTo((false, false)), "another item: nothing");
        r.C.OnCustomizeChanged(r.Cu.EditItemId);
        Assert.That((r.SaveOn, r.ResetOn), Is.EqualTo((true, true)));
    }

    [GameData]
    [Test] public void AWornItemChangeSwitchesTheButtonsOffAndPlaysTheEffect() {
        var r = new Rig();
        int fx = 0;
        r.C.PlayApplyEffect = () => fx++;
        r.C.OnCustomizeChanged(r.Cu.EditItemId);
        r.C.Saving = true;
        r.C.OnItemUpdated();
        Assert.That((r.SaveOn, r.ResetOn, r.C.Saving, fx), Is.EqualTo((false, false, false, 1)));
    }

    [GameData]
    [Test] public void SaveCommitsSlotSixAndWaitsForTheAnswer() {
        var r = new Rig();
        r.C.OnCustomizeChanged(r.Cu.EditItemId);
        Assert.That(r.C.OnCallback("OnSave", Array.Empty<object>()), Is.True);
        Assert.That(r.Cu.Calls, Is.EqualTo(new List<string> { "commit6" }));
        Assert.That((r.SaveOn, r.C.Saving), Is.EqualTo((false, true)));
    }

    [GameData]
    [Test] public void ResetRestoresSlotSix() {
        var r = new Rig();
        r.C.OnCustomizeChanged(r.Cu.EditItemId);
        Assert.That(r.C.OnCallback("OnReset", Array.Empty<object>()), Is.True);
        Assert.That(r.Cu.Calls, Is.EqualTo(new List<string> { "restore6" }));
        Assert.That(r.SaveOn, Is.False);
    }

    [GameData]
    [Test] public void TheCloseEndsAnOpenTalk() {
        // UIItemEditDialog::Close @0x1419bc8a0 (uiitemeditdialog.cpp:218-231): a talk still open is ended (UITalkManager::GetTalking, SendNpcTalkMode0)
        var r = new Rig();
        bool talking = true; int ends = 0;
        r.C.Talking = () => talking;
        r.C.EndTalk = () => { ends++; talking = false; };
        r.C.Close();
        Assert.That((ends, r.Closed), Is.EqualTo((1, 1)));
        var q = new Rig();
        int qEnds = 0;
        q.C.EndTalk = () => qEnds++;
        q.C.Close();
        Assert.That(qEnds, Is.EqualTo(0), "no talk: nothing to end");
    }

    [GameData]
    [Test] public void CloseWithTheSaveOffLeavesAtOnce() {
        var r = new Rig();
        Assert.That(r.C.OnCallback("OnClickClose", Array.Empty<object>()), Is.True);
        Assert.That((r.Boxes.Count, r.Left, r.Closed), Is.EqualTo((0, 1, 1)));
    }

    [GameData]
    [Test] public void CloseWithTheSaveOnAsksFirstAndYesLeavesRestoringTheEdit() {
        var r = new Rig();
        r.C.OnCustomizeChanged(r.Cu.EditItemId);
        r.Cu.HasChanges = true;
        r.C.RequestClose();
        Assert.That((r.Boxes.Count, r.Left), Is.EqualTo((1, 0)));
        Assert.That(r.Boxes[0].Msg, Is.EqualTo(r.C.Model.Tables.Common(0x271)));
        r.Boxes[0].InvokeCallback(0, null);
        Assert.That((r.Left, r.Closed, r.Cu.Calls), Is.EqualTo((1, 1, new List<string> { "restore6" })));
    }

    [GameData]
    [Test] public void EscAsksRequestCloseAndIsSpentOnceClosed() {
        var r = new Rig();
        Assert.That(r.C.EscapeKey(), Is.True);
        Assert.That(r.Closed, Is.EqualTo(1));
        Assert.That(r.C.EscapeKey(), Is.False);
    }

    [GameData]
    [Test] public void AResultOfZeroOnlyEndsTheSave() {
        var r = new Rig();
        r.C.Saving = true;
        r.C.OnPacket(new BeautyEditPacket(8) { Result = 0 });
        Assert.That((r.C.Saving, r.Boxes.Count, r.Cu.Calls), Is.EqualTo((false, 0, new List<string>())));
    }

    [GameData]
    [Test] public void ANonZeroResultShowsTheErrorBoxResetsAndYesLeaves() {
        var r = new Rig();
        r.C.OnCustomizeChanged(r.Cu.EditItemId);
        r.C.Saving = true;
        r.C.OnPacket(new BeautyEditPacket(8) { Result = 3 });
        Assert.That((r.C.Saving, r.Boxes.Count, r.SaveOn), Is.EqualTo((false, 1, false)));
        Assert.That(r.Cu.Calls, Is.EqualTo(new List<string> { "restore6" }), "OnReset runs after the box");
        r.Boxes[0].InvokeCallback(0, null);
        Assert.That(r.Left, Is.EqualTo(1));
    }

    [GameData]
    [Test] public void AnOtherModeEndsTheSaveWithoutABox() {
        var r = new Rig();
        r.C.Saving = true;
        r.C.OnPacket(new BeautyEditPacket(1));
        Assert.That((r.C.Saving, r.Boxes.Count), Is.EqualTo((false, 0)));
    }

    [GameData]
    [Test] public void TheTabChangeAsksWhenInactiveAndLeavesWhenActive() {
        var r = new Rig();
        r.C.OnCodiTabChanged(false);
        Assert.That((r.Boxes.Count, r.Left), Is.EqualTo((1, 0)));
        r.Boxes[0].InvokeCallback(0, null);
        Assert.That(r.Left, Is.EqualTo(1));
        var r2 = new Rig();
        r2.C.OnCodiTabChanged(true);
        Assert.That((r2.Boxes.Count, r2.Left), Is.EqualTo((0, 1)));
    }

    [GameData]
    [Test] public void TheFrameUpdatesTheEditItemsAndTheCameraFollowsTheDrag() {
        var r = new Rig();
        var cam = new List<bool>();
        r.C.CameraEnable = cam.Add;
        r.C.Tick();
        r.Cu.IsDragging = true;
        r.C.Tick();
        Assert.That(r.Cu.Calls, Is.EqualTo(new List<string> { "update", "update" }));
        Assert.That(cam, Is.EqualTo(new[] { true, false }));
    }

    /// <summary>UIItemEditDialog's listener (vfunc_1 to vfunc_3): a drag of the worn hat is a change of the edit item.</summary>
    [GameData]
    [Test] public void ADragOfTheHatSwitchesTheButtonsOnAndTheCloseEndsIt() {
        foreach (var tell in new Action<IItemDragListener>[] { l => l.OnPartDragStarted(11100000), l => l.OnPartSized(11100000, 1, 0), l => l.OnPartTurned(11100000, 5) })
        {
            var r = new Rig();
            r.C.OnCustomizeChanged(0);
            Assert.That(r.SaveOn, Is.False);
            tell(r.C);
            Assert.That((r.SaveOn, r.ResetOn), Is.EqualTo((true, true)));
        }
        var c = new Rig();
        ((IItemDragListener)c.C).OnPartDragStarted(5);
        Assert.That(c.SaveOn, Is.False, "another item's drag");
        c.C.OnSceneExit();
        Assert.That(c.Cu.Stops, Is.GreaterThan(0));
    }

    [Test] [GameData] public void TheFlowMakesTheWindowTheDragsListener() {
        Packs();
        var cu = new Cust();
        var flow = new ItemEditFlow { CreateCustomize = () => cu, CreateController = () => new ItemEditDialogController() };
        Assert.That(flow.Open(), Is.True);
        Assert.That(cu.DragListener, Is.SameAs(flow.Current));
    }

    [GameData]
    [Test] public void TheSceneExitIsARequestToClose() {
        var r = new Rig();
        r.C.OnSceneExit();
        Assert.That(r.Closed, Is.EqualTo(1));
    }

    [Test] [GameData] public void TheFlowStaysShutWithoutACustomize() {
        Packs();
        var flow = new ItemEditFlow { CreateController = () => new ItemEditDialogController() };
        Assert.That(flow.Open(), Is.False);
        Assert.That(flow.IsOpen, Is.False);
    }

    [Test] [GameData] public void TheFlowSelectsSlotSixAndShutdownRestoresAnUnsavedEdit() {
        Packs();
        var cu = new Cust { HasChanges = true };
        var flow = new ItemEditFlow { CreateCustomize = () => cu, CreateController = () => new ItemEditDialogController() };
        Assert.That(flow.Open(), Is.True);
        var (rt, p) = src.Open(flow.Current.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        Assert.That(new UiHost(p, flow.Current, new UiModel(GameTables.Shared(packs, "en"))).Load(), Is.True, string.Join("; ", rt.Errors));
        Assert.That(flow.Open(), Is.False, "already open");
        Assert.That(cu.Calls, Is.EqualTo(new List<string> { "select6" }));
        flow.Shutdown();
        Assert.That((flow.IsOpen, cu.Calls), Is.EqualTo((false, new List<string> { "select6", "restore6" })));
    }

    [Test] [GameData] public void TheRouterGivesTheBodyToTheOpenEditDialog() {
        Packs();
        ItemEditDialogController made = null;
        var flow = new ItemEditFlow { CreateCustomize = () => new Cust(), CreateController = () => made = new ItemEditDialogController() };
        flow.Open();
        made.Saving = true;
        var w = new ByteWriter(); w.WriteByte(8); w.WriteInt(0);
        BeautyPacketRouter.Route(w.Buffer[..w.Length], new BeautyShopFlow(), new BeautyStyleFlow(), _ => { }, null, null, flow);
        Assert.That(made.Saving, Is.False);
    }

    [Test] [GameData] public void TheTalkCommandOpensTheItemEditDialogForTheMirror() {
        Packs();
        var flow = new ItemEditFlow { CreateCustomize = () => new Cust(), CreateController = () => new ItemEditDialogController() };
        int ended = 0;
        var sent = new List<BeautyRequest>();
        var talk = new BeautyTalkCommand { Edit = flow, TalkNpcId = () => 5, EndTalk = () => ended++, Send = sent.Add };
        Assert.That(talk.Run(BeautyTalkCommand.ShopDialog, "mirror"), Is.True);
        Assert.That((flow.IsOpen, ended, sent), Is.EqualTo((true, 1, new[] { new BeautyEnterRequest(5, 3) })));
    }

    sealed class FakeAvatar : IBeautyAvatar
    {
        public readonly Dictionary<EquipSlot, EquipItem> WornMap = new();
        public int Color0 = 0x112233, Color1 = 0x445566;
        public IReadOnlyList<EquipItem> Worn => WornMap.Values.ToList();
        public EquipItem Clone(EquipItem item) => item.Clone();
        public void Equip(EquipItem item) => WornMap[item.Slot] = item;
        public void Unequip(EquipItem item) => WornMap.Remove(item.Slot);
        public bool IsRealItem(EquipItem item) => item.Uid > 0;
        public int GetSkinColor(int index) => index == 0 ? Color0 : Color1;
        public void SetSkinColor(int index, int color) { if (index == 0) Color0 = color; else Color1 = color; }
        public void SetSlotHidden(EquipSlot slot, bool hidden) { }
    }

    [Test] [GameData] public void OnSaveCommitsSlotSixAndSendsBeautyModifiedPacket() {
        Packs();
        var avatar = new FakeAvatar();
        var cap = new EquipItem
        {
            Id = 11300001, Uid = 0x123456789L, Slot = EquipSlot.CP,
            Color = new EquipColor(new Rgba(1, 2, 3, 4), new Rgba(5, 6, 7, 8), new Rgba(9, 10, 11, 12), 0x0d0e0f10, 7),
            Appearance = new float[] { 1f, 2f, 3f, 4f, 5f, 6f, 7f, 8f, 9f, 10f, 11f, 12f, 13f },
        };
        avatar.WornMap[EquipSlot.CP] = cap;
        var sent = new List<IOutPacket>();
        var camEvents = new List<bool>();
        var cust = new BeautyCustomize(avatar) { SlotOfId = _ => EquipSlot.CP };
        var flow = new ItemEditFlow
        {
            CreateCustomize = () => cust,
            CreateController = () => new ItemEditDialogController
            {
                Send = sent.Add,
                CameraEditOpen = camEvents.Add,
            },
        };
        Assert.That(flow.Open(), Is.True);
        var (rt, p) = src.Open(flow.Current.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        Assert.That(new UiHost(p, flow.Current, new UiModel(GameTables.Shared(packs, "en"))).Load(), Is.True, string.Join("; ", rt.Errors));
        Assert.That(camEvents, Is.EqualTo(new[] { true }), "OnLoadComplete opens camera edit 0x4ef2");

        // Modify the worn cap on slot 6 and commit via OnSave (UIItemEditDialog::OnSave @0x1419bd920)
        var edited = cap.Clone();
        edited.Appearance = new float[] { 10f, 20f, 30f, 4f, 5f, 6f, 7f, 8f, 9f, 10f, 11f, 12f, 13f };
        avatar.Equip(edited);
        flow.Current.OnSave();

        Assert.That(sent, Has.Count.EqualTo(1));
        Assert.That(sent[0], Is.InstanceOf<BeautyModifiedRequest>());
        var w = new ByteWriter();
        ((IProfileOutPacket)sent[0]).Write(w, ProtocolProfile.Kms2525);
        var r = new ByteReader(w.Buffer[..w.Length]);
        Assert.That(r.ReadByte(), Is.EqualTo((byte)5), "SendModified mode 5");
        Assert.That(r.ReadByte(), Is.EqualTo((byte)0), "UIItemEditDialog GetShopId = 0");
        Assert.That(r.ReadByte(), Is.EqualTo((byte)0), "UIItemEditDialog UseFreeTry = 0");
        Assert.That(r.ReadLong(), Is.EqualTo(0x123456789L), "edited item uid");
        // 20-byte EquipColor + 13 CP appearance floats (52 bytes) = 72 bytes
        Assert.That(r.Available, Is.EqualTo(20 + 13 * 4));
        r.ReadBytes(20);
        Assert.That(r.ReadFloat(), Is.EqualTo(10f));
        Assert.That(r.ReadFloat(), Is.EqualTo(20f));
        Assert.That(r.ReadFloat(), Is.EqualTo(30f));

        flow.Current.Close();
        Assert.That(camEvents, Is.EqualTo(new[] { true, false }), "Close shuts camera edit 0x4ef2");
    }
}
