using Godot;
using Ms2.Net.Packets;

namespace Ms2Godot.Net;

/// <summary>
/// The Attendance packet (RecvOp 0xA4, GMS2 0xA6) into the attend gift dialog's data (UIAttendGiftDialog::OnAttendancePacket
/// @0x14102EBB0, uiattendgiftdialog.cpp:345-354). The client registers the handler in the dialog's constructor (:201) and the
/// dialog is a DT dialog the game scene keeps (FindDTDialog&lt;UIAttendGiftDialog&gt;(0x4eb8), gameeventcli.cpp:406), so the packet is
/// handled whether the window is shown or not: kind 6 sets the character's times (CMyCharacter m_times); kinds 5, 7 and 9 act on
/// the dialog, so they are handed to it through <see cref="AttendanceReceived"/>. Early SelectEvent/Error and ResponseTimeSync
/// packets arriving before the HUD binds are buffered on <see cref="AttendDialog"/> and <see cref="pendingDtTimeSync"/> and
/// flushed once the HUD attaches (WatchAttend / WatchDtAttend).
/// </summary>
public partial class LiveSession
{
    /// <summary>Kinds 5, 7 and 9 of the Attendance packet for the open attend gift dialog.</summary>
    public event Action<AttendanceMessage> AttendanceReceived;

    /// <summary>
    /// The dialog's persistent part (<see cref="Ms2.Ui.AttendGiftState"/>): the events it holds, the request and the selection, made
    /// with the session as the client's DT dialog is made with the game scene. The window (a controller the HUD makes) hooks itself to it.
    /// </summary>
    public Ms2.Ui.AttendGiftState AttendDialog => attendDialog ??= new Ms2.Ui.AttendGiftState(Attend, UserValues, () => ServerTime, EventString);
    Ms2.Ui.AttendGiftState attendDialog;

    /// <summary>
    /// The attendance countdown popup's persistent part (<see cref="Ms2.Ui.DtAttendPopupState"/>, UIDTAttendPopup 0x4eba): made after
    /// <see cref="AttendDialog"/> as the client's popup is told of an event after the attend gift dialog (gameeventcli.cpp:402-425).
    /// Its time base is the last time sync command 3 (CMainSystem m_tA0).
    /// </summary>
    public Ms2.Ui.DtAttendPopupState DtAttendPopup => dtAttendPopup ??= new Ms2.Ui.DtAttendPopupState(Attend, AttendDialog, UserValues, () => ServerTime)
    {
        SyncTime = () => game?.Session.SetTime ?? 0,
        Send = Send,
    };
    Ms2.Ui.DtAttendPopupState dtAttendPopup;
    bool pendingDtTimeSync;
    /// <summary>The popup's state when something made it (the per frame tick does not make it).</summary>
    public Ms2.Ui.DtAttendPopupState DtAttendPopupIfMade => dtAttendPopup;
    /// <summary>Returns and clears whether a ResponseTimeSync command 3 arrived before the HUD constructed <see cref="DtAttendPopup"/>.</summary>
    public bool ConsumePendingDtTimeSync()
    {
        if (!pendingDtTimeSync) return false;
        pendingDtTimeSync = false;
        return true;
    }

    /// <summary>
    /// The cash attendance dialog's persistent part (<see cref="Ms2.Ui.CashAttendState"/>, UICashAttendDialog 0x4eb9): it takes the
    /// Attendance packet too (it registers the same handler, uicashattenddialog.cpp:117) and is told of the running cash events.
    /// </summary>
    public Ms2.Ui.CashAttendState CashAttendDialog => cashAttendDialog ??= new Ms2.Ui.CashAttendState(CashAttends, Attend, UserValues,
        () => CashTables().AttendGiftData, id => CashTables().ItemName(id));
    static Ms2.Ui.GameTables CashTables() => Ms2.Ui.GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage);
    Ms2.Ui.CashAttendState cashAttendDialog;

    /// <summary>The server's game event strings (stringgameevent.xml) by key: an event's name.</summary>
    public static Func<string, string> EventStringOf;
    string EventString(string key) => EventStringOf?.Invoke(key) ?? key;

    /// <summary>Unk_Inventory::FUN_140a5e2e0 (inventory.cpp:650): the uid of the bag's first usable item of an id, 0 for none (the pay box's coupon).</summary>
    public long FirstItemUid(int itemId)
    {
        if (ItemDataOf(0) == null && itemData == null) return 0;
        return Ms2.Ui.Items.InventoryCount.FirstUidById(Items.All, itemData, itemId, CharacterId, ServerTime, OwnItemUsePc());
    }

    /// <summary>Unk_Inventory::FUN_140a5e5c0(id, rarity) (@0x140a5e5c0, inventory.cpp:671): the bag's first usable item of the id and exactly the rarity; null for none.</summary>
    public EquipItem FirstItemByIdAndRarity(int itemId, int rarity)
    {
        if (ItemDataOf(0) == null && itemData == null) return null;
        return Ms2.Ui.Items.InventoryCount.FirstByIdAndRarity(Items, itemData, itemId, rarity, CharacterId, ServerTime, OwnItemUsePc());
    }

    /// <summary>Unk_Inventory::FUN_140a5f180(id, rarity) (@0x140a5f180, inventory.cpp:782): the bag count of the id the character can
    /// use (PC::CanUseItem); a rarity other than 0 counts only that rarity. The client's one bag, the inventory window open or not.</summary>
    public int ItemCount(int itemId, int rarity)
    {
        if (ItemDataOf(0) == null && itemData == null) return 0;
        return Ms2.Ui.Items.InventoryCount.ById(Items, itemData, itemId, rarity, CharacterId, ServerTime, OwnItemUsePc());
    }

    /// <summary>The live run's raw GameEvent add (kind 0) of one AttendGift event (gameeventcontext.cpp:424-443): the server's debug
    /// packet command sends it, as no test server's data holds a running attendance event. Its description is the detail button's page.</summary>
    internal string AttendEventBytes(int eventId, long begin, long end, int giftA, int giftB)
    {
        var w = new Maple2.PacketLib.Tools.ByteWriter();
        w.WriteShort((short)game.Profile.Number(Ms2.Net.Inbound.GameEvent));
        w.WriteByte(0); w.WriteInt(1);
        w.WriteUnicodeString("AttendGift");
        w.WriteInt(eventId); w.WriteLong(begin); w.WriteLong(end);
        w.WriteUnicodeString("Attend"); w.WriteString("http://127.0.0.1/attend");
        w.WriteBool(false); w.WriteBool(false);
        w.WriteInt(0);
        w.WriteByte(0); w.WriteInt(0);
        w.WriteByte(0);
        w.WriteInt(2);
        foreach (int item in new[] { giftA, giftB }) { w.WriteInt(item); w.WriteShort(1); w.WriteInt(1); w.WriteByte(0); w.WriteByte(0); w.WriteByte(0); w.WriteByte(0); }
        return string.Join(" ", w.ToArray().Select(b => b.ToString("X2")));
    }

    /// <summary>The live run's raw shop command 12 (ReadMeratItems, uishopdialog.cpp:1722) of one star item: no test server sends
    /// star items, so the debug packet command adds one (CDBPremiumProduct::ReadBrief layout, type 2, then the display order and
    /// two ints) to the open shop.</summary>
    internal string ShopStarItemBytes(int productId, int itemId, int rarity, int achieveId, int achieveGrade)
    {
        var w = new Maple2.PacketLib.Tools.ByteWriter();
        w.WriteShort((short)game.Profile.Number(Ms2.Net.Inbound.Shop));
        w.WriteByte(12); w.WriteByte(1);
        w.WriteInt(productId); w.WriteByte(0); w.WriteUnicodeString("Star"); w.WriteByte(2);
        w.WriteInt(0); w.WriteInt(0); w.WriteByte(1); w.WriteByte(0); w.WriteByte(2);
        w.WriteLong(100); w.WriteLong(100); w.WriteByte(0);
        w.WriteInt(0); w.WriteInt(0); w.WriteByte(0); w.WriteInt(0); w.WriteByte(0);
        w.WriteShort(0); w.WriteShort(0); w.WriteInt(-1); w.WriteInt(itemId); w.WriteByte((byte)Math.Max(rarity, 1));
        w.WriteInt(1); w.WriteInt(0); w.WriteInt(0); w.WriteInt(0);
        w.WriteInt(achieveId); w.WriteInt(achieveGrade); w.WriteByte(0); w.WriteBool(false); w.WriteInt(0);
        w.WriteByte(0); w.WriteInt(0); w.WriteInt(0);
        return string.Join(" ", w.ToArray().Select(b => b.ToString("X2")));
    }

    /// <summary>The live run's raw Attendance kind 7 (select event): the dialog opens on it.</summary>
    internal string AttendSelectBytes(int eventId)
    {
        var w = new Maple2.PacketLib.Tools.ByteWriter();
        w.WriteShort((short)game.Profile.Number(Ms2.Net.Inbound.Attendance));
        w.WriteByte(7); w.WriteInt(eventId);
        return string.Join(" ", w.ToArray().Select(b => b.ToString("X2")));
    }

    /// <summary>The window's requests (Attendance modes 2, 3, 4 and 8).</summary>
    public void SendAttendance(Ms2.Net.Wire.IOutPacket packet) => Send(packet);

    /// <summary>The Gamble answer (the open gamble dialog's) and the EventReward answer (the item event box's).</summary>
    public event Action<GambleMessage> GambleReceived;
    public event Action<EventRewardMessage> EventRewardReceived;
    /// <summary>The item-list EventReward modes (stamp 0/1, time run 3/4, 0x17): the reward notices and the dialog behind the mode.</summary>
    public event Action<EventRewardGrant> EventRewardGranted;
    /// <summary>The bingo window's modes 0x14 and 0x15 of the EventReward packet (UIBingoEventDialog vfunc_79 @0x140baf3a0).</summary>
    public event Action<BingoStateMessage> BingoStateReceived;
    /// <summary>The EventReward sends (the item event box's, the stamp board's) and the talk gamble's Gamble send.</summary>
    public void SendEventBox(Ms2.Net.Wire.IOutPacket packet) => Send(packet);

    void OnAttendance(AttendanceMessage m)
    {
        if (m is AttendanceMessage.StartedEvents s) Attend.SetTimes(s.Events);
        if (LiveCheck) GD.Print($"live: Attendance {m}");
        AttendDialog.OnAttendance(m);
        CashAttendDialog.OnAttendance(m);
        AttendanceReceived?.Invoke(m);
    }
}
