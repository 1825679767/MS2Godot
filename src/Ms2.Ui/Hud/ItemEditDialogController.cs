using Maple2.PacketLib.Tools;
using Ms2.Quest;
using Ms2.Avm2;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Ui.Hud;

/// <summary>
/// The item edit dialog, UIItemEditDialog (client/ms2/uiitemeditdialog.cpp, UI id 0x4e24, type name "ItemEditDialog", movie
/// uiitemeditdialog): the mirror. It edits the worn costume on the own avatar through the Customize (slot 6) and saves
/// (<c>CommitSlot(6)</c>, @0x1419bd920) or resets (<c>RestoreSlot(6)</c>, @0x1419bd990) it; the state of the edit is the Customize's.
/// <para>The answer is inbound 0x31 (<see cref="BeautyEditPacket"/>, vfunc_79 @0x1419bcfd0): mode 8 with a non-zero result shows
/// common string 0x272 (tag "errorEdit") and resets; the box's yes leaves. The part-changed listeners (vfunc_1/2/3 @0x1419bd330 /
/// @0x1419bd3c0 / @0x1419bd460) switch the buttons on when the edit item is the one changed; a worn-item change (vfunc_24
/// @0x1419bd210) switches them off.</para>
/// <para>STILL-OPEN: the Customize's send packets (the host leaves them unset: their bodies need the free-try byte, the sale context
/// and CItem::WriteItemBody, none recovered), so a save sends nothing; the camera edit dialog 0x4ef2 (<see cref="CameraEnable"/>
/// reports the drag state, the host decides), the scene's setItemEditMode (UISceneGameBeautyShop vfunc_50 @0x141ac8290), the player
/// state 0xe and FUN_14166cc40(0x4c) of a worn-item change, the hair-apply effect (<see cref="PlayApplyEffect"/>), the item event
/// listener's registration (the host calls <see cref="OnItemUpdated"/>), the NotifyChangeActiveMyCodiTab post (the host calls
/// <see cref="OnCodiTabChanged"/>) and the guide text constant (Constants m_cc50, <see cref="GuideText"/>).</para>
/// </summary>
public sealed class ItemEditDialogController : UiController, IItemDragListener
{
    public override string Movie => "uiitemeditdialog";
    /// <summary>UIItemEditDialog's ctor sets m_2c to 0xc (the scene layer).</summary>
    public override int LoadLayer => CommonDepth.Scene;
    protected override string EntityMethod => "initData";
    public override string TypeName => "ItemEditDialog";
    /// <summary>No SetTweenEnabled in the ctor: the close unloads at once.</summary>
    protected override bool TweenEnabled => false;
    /// <summary>The ctor's SetFlag(0, 1): always on, so the field Esc and CloseAllDialogs pass it by.</summary>
    public override bool AlwaysOn => true;

    public const int UiId = 0x4e24, EditSlot = 6;

    /// <summary>vfunc_13 @0x1419bcd40: the Esc key asks RequestClose.</summary>
    public override bool EscapeKey()
    {
        if (IsClosed) return false;
        RequestClose();
        return true;
    }

    // ---- host-set parts -----------------------------------------------------------------------------------------------
    /// <summary>m_198: the own-avatar Customize with slot 6 selected (OnLoadComplete @0x1419bca20).</summary>
    public IBeautyCustomize Customize;
    /// <summary>SendOp::Beauty for Customize commit sends (SendColors/SendAdded/SendModified/SendRemoved, customize.cpp:1421-1495).</summary>
    public Action<IOutPacket> Send;
    public Action<MessageBoxData> ShowData = d => MessageBoxQueue.Show(d);
    /// <summary>The guide text <c>initData</c> receives (Constants m_cc50, not recovered).</summary>
    public Func<string> GuideText = () => "";
    /// <summary>What a worn-item change plays on the player (vfunc_24 @0x1419bd210, uiitemeditdialog.cpp:350-371): the cap sub-state
    /// 0x4c of the waiting select state and the customizing finish effect.</summary>
    public Action PlayApplyEffect;
    /// <summary>The camera edit dialog 0x4ef2 (m_1a8): opened at load and closed on close (uiitemeditdialog.cpp:252, 229).</summary>
    public Action<bool> CameraEditOpen;
    /// <summary>The camera edit dialog 0x4ef2 (m_1a8): SetEnableFlagIfHidden(!IsDragging) every frame.</summary>
    public Action<bool> CameraEnable;
    /// <summary>The scene was left (the field camera, the sub scene 0x620001d): the host's end of <see cref="Leave"/>.</summary>
    public event Action Left;
    /// <summary>UITalkManager::GetTalking: an npc talk is open.</summary>
    public Func<bool> Talking = () => false;
    /// <summary>UITalkManager::SendNpcTalkMode0: ends the open talk (NpcTalk 0).</summary>
    public Action EndTalk = () => { };
    public event Action Closed;

    // ---- state ----------------------------------------------------------------------------------------------------------
    /// <summary>m_1b0: a save is sent and the answer is not in.</summary>
    public bool Saving;
    public bool Closing;

    /// <summary>
    /// CItem::WriteItemBody (@0x140525590, item.cpp:799 -> CItemExtraData::vfunc_5 @0x1405991e0, itemextradata.cpp:193):
    /// writes EquipColorInfo (20 bytes) followed by the slot's appearance floats (HR 14, FD 4, CP 13, others 0).
    /// </summary>
    internal static void WriteItemBody(ByteWriter w, EquipItem item)
    {
        if (item == null) return;
        w.WriteEquipColor(item.Color);
        int n = CreateItem.AppearanceLength(item.Slot);
        var app = item.Appearance;
        for (int i = 0; i < n; i++) w.WriteFloat(app != null && i < app.Length ? app[i] : 0f);
    }

    /// <summary>
    /// Connects Customize::Equipment's commit sends (SendColors @0x140cd0b30, SendAdded @0x140cd0ca0, SendModified @0x140cd0ea0,
    /// SendRemoved @0x140cd0fd0; customize.cpp:1421-1495) for UIItemEditDialog (IItemCustomizeEventListener defaults:
    /// GetShopId = 0, UseFreeTry = 0, IsSendEnabled = 1, BeautyShopContext = 0; uiitemeditdialog.cpp:241, uibeautyshopstyledialog.h:34).
    /// </summary>
    public static void WireCustomizeSends(BeautyCustomize customize, Action<IOutPacket> send)
    {
        if (customize == null || send == null) return;
        customize.SendColors = (c0, c1) => send(new BeautyColorsRequest(0, c0, c1, 0));
        customize.SendAdded = item =>
        {
            if (item == null) return;
            var snap = item.Clone();
            send(new BeautyAddedRequest(0, 0, snap.Id, 0, w => WriteItemBody(w, snap)));
        };
        customize.SendModified = item =>
        {
            if (item == null) return;
            var snap = item.Clone();
            send(new BeautyModifiedRequest(0, 0, snap.Uid, w => WriteItemBody(w, snap)));
        };
        customize.SendRemoved = item =>
        {
            if (item != null) send(new BeautyRemovedRequest(item.Uid));
        };
    }

    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        Closing = false;
        SetButtonsEnabled(false);
        CameraEditOpen?.Invoke(true);   // m_1a8 = FindCameraEditDialog(0x4ef2) (uiitemeditdialog.cpp:252)
        if (Host?.Entity != null) Host.Invoke(Host.Entity, "initData", GuideText?.Invoke() ?? "");
    }

    /// <summary>vfunc_67 (@0x1419bc8a0, uiitemeditdialog.cpp:218-231): UIDialog's close, then an open talk is ended (SendNpcTalkMode0) and
    /// the save state cleared (m_1b0). The item listener's removal and the codi tab notice's unregistration are the host's (see the class doc).</summary>
    public override void Close()
    {
        if (Closing) return;
        Closing = true;
        Customize?.StopDrag();
        base.Close();
        if (Talking()) EndTalk();
        Saving = false;
        CameraEditOpen?.Invoke(false);
        Closed?.Invoke();
    }

    /// <summary>vfunc_15 @0x1419bcd90: Customize::UpdateEditItems, and the camera dialog enabled while no drag is on.</summary>
    public void Tick()
    {
        if (Closing || Customize == null) return;
        Customize.UpdateEditItems();
        CameraEnable?.Invoke(!Customize.IsDragging);
    }

    // ---- buttons (SetButtonsEnabled @0x1419bdb10) --------------------------------------------------------------------------
    public void SetButtonsEnabled(bool enable)
    {
        if (Host?.Entity == null) return;
        if (Host.Child("m_save") is { } s) Host.Set(s, "enabled", enable);
        if (Host.Child("m_reset") is { } r) Host.Set(r, "enabled", enable);
    }

    /// <summary>IsSaveButtonEnabled @0x1419bdb90.</summary>
    public bool IsSaveEnabled() => Host?.Entity != null && Host.Child("m_save") is { } b && Rt.ToBoolean(Host.Get(b, "enabled"));

    // ---- inbound 0x31 (vfunc_79 @0x1419bcfd0) -------------------------------------------------------------------------------
    public void OnPacket(BeautyEditPacket p)
    {
        Saving = false;
        if (p.Mode != 8 || p.Result == 0) return;
        ShowData(MessageBoxQueue.CreateWithCallback(ClientFormat.Format(Model.Tables.Common(0x272), p.Result), 0,
            (button, _) => { if (button == 0) Leave(); return true; }));
        OnReset();
    }

    // ---- listeners ------------------------------------------------------------------------------------------------------------
    /// <summary>vfunc_1 / vfunc_2 / vfunc_3 (@0x1419bd330, @0x1419bd3c0, @0x1419bd460): the edit item changed on the Customize; the buttons go on when it is the edit item.</summary>
    public void OnCustomizeChanged(int equipItemId)
    {
        if (Customize != null && Customize.EditItemId == equipItemId) SetButtonsEnabled(true);
    }

    void IItemDragListener.OnPartDragStarted(int itemId) => OnCustomizeChanged(itemId);
    void IItemDragListener.OnPartSized(int itemId, float value, int index) => OnCustomizeChanged(itemId);
    void IItemDragListener.OnPartTurned(int itemId, float degrees) => OnCustomizeChanged(itemId);

    /// <summary>vfunc_24 @0x1419bd210: a worn item changed; the apply effect plays and the buttons go off.</summary>
    public void OnItemUpdated()
    {
        PlayApplyEffect?.Invoke();
        SetButtonsEnabled(false);
        Saving = false;
    }

    /// <summary>The NotifyChangeActiveMyCodiTab handler @0x1419bd530: with the Customize set, an inactive tab asks to leave
    /// (common string s_beauty_msg_exit_by_expired_codi, yes leaves); an active one leaves at once (the client's own shape).</summary>
    public void OnCodiTabChanged(bool active)
    {
        if (Customize == null || Host?.Entity == null) return;
        if (!active)
            ShowData(MessageBoxQueue.CreateWithCallback(Model.Tables.Common("s_beauty_msg_exit_by_expired_codi"), 0,
                (button, _) => { if (button == 0) Leave(); return true; }));
        else Leave();
    }

    /// <summary>OnMessage @0x1419bce50: the scene's "OnExit".</summary>
    public void OnSceneExit() => RequestClose();

    // ---- save / reset / close -------------------------------------------------------------------------------------------------
    /// <summary>OnSave @0x1419bd920: CommitSlot(6), the buttons go off, a save is pending.</summary>
    public void OnSave()
    {
        Customize?.CommitSlot(EditSlot);
        SetButtonsEnabled(false);
        Saving = true;
    }

    /// <summary>OnReset @0x1419bd990: RestoreSlot(6), the buttons go off.</summary>
    public void OnReset()
    {
        Customize?.RestoreSlot(EditSlot);
        SetButtonsEnabled(false);
    }

    /// <summary>Leave @0x1419bd860: the unsaved edit is put back, the scene is left, the dialog closes.</summary>
    public void Leave()
    {
        if (Customize is { HasChanges: true }) Customize.RestoreSlot(EditSlot);
        Left?.Invoke();
        Close();
    }

    /// <summary>RequestClose @0x1419bd9f0: with the save button on, ask (common string 0x271); else leave.</summary>
    public void RequestClose()
    {
        if (IsSaveEnabled())
            ShowData(MessageBoxQueue.CreateWithCallback(Model.Tables.Common(0x271), 1, (button, _) => { if (button == 0) Leave(); return true; }));
        else Leave();
    }

    // ---- movie callbacks (vfunc_28 @0x1419bd150) -----------------------------------------------------------------------------
    public override bool OnCallback(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onsave": OnSave(); return true;
            case "onreset": OnReset(); return true;
            case "onclickclose": RequestClose(); return true;
        }
        return false;
    }
}
