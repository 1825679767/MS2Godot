using Ms2.Net.Packets;
using Ms2.Ui.Hud;

namespace Ms2.Ui;

/// <summary>
/// The running burning level-up events (GameEventBurningLevelup, commonfiles/gameevent.cpp:6042-6058, and its client side
/// GameEventBurningLevelupCli, client/ms2/gameeventcli.cpp:1141-1330) with what the client keys on them: the held contexts
/// (CGameEventValueBurningLevelup Add/Remove from OnStart and vfunc_6, GetAll in start order, Get by event id), the event the burning
/// widget holds (UIBurningEventWidgetDialog m_198, SetEvent from each OnStart and cleared by each vfunc_6) and the player's event
/// values (DAT_143ab2fc0, list 0): 2000 the character the event was picked for, 0x7d1 reached, 0x7d2 the reward taken, 0x7d3 the
/// jumping item notify flag, 0x7d4 the jumping item done.
/// </summary>
public sealed class BurningLevelupEvents
{
    public const int PickedCharacter = 2000, Reached = 0x7d1, RewardTaken = 0x7d2, JumpingNotify = 0x7d3, JumpingDone = 0x7d4;
    /// <summary>The message box type every burning box uses (CreateMessageBox(0x2a, ...)).</summary>
    public const int BoxType = 0x2a;

    public readonly HeldEventContexts<BurningLevelupEvent> Held = new(e => e.Id);

    /// <summary>UIBurningEventWidgetDialog::GetEvent (@0x140c5ab80): the event of the last OnStart (@0x140ce61d0, SetEvent(this)), null after
    /// any vfunc_6 (@0x140ce6360, SetEvent(0)), also one of another event. The widget object is registered with the UI service at setup
    /// (RegisterObject, uiservice.cpp:1768), so FindCliDialog(0x4f6a) finds it whether it is open or not.</summary>
    public BurningLevelupEvent WidgetEvent { get; private set; }

    public BurningLevelupEvents()
    {
        Held.Started += e => WidgetEvent = e;
        Held.Ended += _ => WidgetEvent = null;
    }

    public void Apply(GameEventMessage m) => Held.Apply(m);

    public void Clear()
    {
        Held.Clear();
        WidgetEvent = null;
    }

    /// <summary>CGameEventValueBurningLevelup::Get: the held context with the event id, null without one.</summary>
    public BurningLevelupEvent Get(int eventId)
    {
        foreach (var e in Held.All) if (e.EventId == eventId) return e;
        return null;
    }

    static long Value(GameEventUserValues v, int type, int eventId) => v?.GetInt64(0, type, eventId) ?? 0;

    /// <summary>The attend value 2000 (FUN_140c5af20, GetValue&lt;__int64&gt;) of the event equals the character id (PC::FUN_141656a80 on
    /// the widget's side, DAT_143ab2828 on the event's; both are the local character's id).</summary>
    public static bool PickedFor(BurningLevelupEvent e, GameEventUserValues v, long characterId) =>
        Value(v, PickedCharacter, e.EventId) == characterId;

    /// <summary>
    /// UIBurningEventWidgetDialog vfunc_84 (@0x140c5a220) and vfunc_85 (@0x140c5a420, uileveluppackagewidgetdialog.cpp): the first held
    /// context (GetAll order) with reward items, picked for the character and whose reward is not taken (0x7d2 is 0); null without one.
    /// vfunc_84 checks 0x7d2 before 2000 and vfunc_85 the other way round; both only read, so the found context is the same.
    /// </summary>
    public BurningLevelupEvent WidgetContext(GameEventUserValues v, long characterId)
    {
        foreach (var e in Held.All)
        {
            if (e.RewardItems.Count == 0) continue;
            if (!PickedFor(e, v, characterId)) continue;
            if (Value(v, RewardTaken, e.EventId) != 0) continue;
            return e;
        }
        return null;
    }

    /// <summary>UIBurningEventWidgetDialog vfunc_86 (@0x140c5a930), the reward button: the context of the widget's event id (m_190) has
    /// reward items, is picked for the character, is reached (0x7d1 not 0) and its reward is not taken (0x7d2 is 0); only then is
    /// EventReward 0x0f sent.</summary>
    public bool CanClaim(int eventId, GameEventUserValues v, long characterId)
    {
        var e = Get(eventId);
        if (e == null || e.RewardItems.Count == 0) return false;
        if (!PickedFor(e, v, characterId)) return false;
        if (Value(v, Reached, e.EventId) == 0) return false;
        return Value(v, RewardTaken, e.EventId) == 0;
    }

    /// <summary>MyPC::FUN_1415275b0 (@0x1415275b0, mypc.cpp:1918) -> GameEventBurningLevelupCli::FUN_140ce64e0 (@0x140ce64e0,
    /// gameeventcli.cpp:1167), the name tag symbol condition "burning" (nametagsymboltable CheckCondition): the widget holds an event, the
    /// event is picked for the character (DAT_143ab2828), not reached yet (0x7d1 is 0), and its symbol is the asked one (both as u16).</summary>
    public bool NametagMet(ushort symbolId, GameEventUserValues v, long characterId)
    {
        var e = WidgetEvent;
        if (e == null) return false;
        if (!PickedFor(e, v, characterId)) return false;
        if (Value(v, Reached, e.EventId) != 0) return false;
        return symbolId == (ushort)e.EquipNametagSymbolId;
    }

    /// <summary>BurningLevelupContext::HasTarget (@0x140405230, gameeventcontext.cpp:2085): no targets, or the job code among them.</summary>
    public static bool HasTarget(BurningLevelupEvent e, int jobCode) => e.Targets.Count == 0 || e.Targets.Contains(jobCode);

    /// <summary>
    /// UICharacterListDialog::ShowBurningLevelupPopup (@0x1418ef980, uicharacterlistdialog.cpp:2050-2072): the first held event (GetAll
    /// order) not reached (0x7d1 is 0), with a target level and a jumping item not jumping done (0x7d4 is 0), picked for no character
    /// (2000 is 0) and targeting the character's job code; null without one.
    /// </summary>
    public BurningLevelupEvent PickPopupEvent(int jobCode, GameEventUserValues v)
    {
        foreach (var e in Held.All)
        {
            if (Value(v, Reached, e.EventId) != 0) continue;
            if (e.TargetLevel > 0 && e.JumpingItem != null && Value(v, JumpingDone, e.EventId) != 0) continue;
            if (Value(v, PickedCharacter, e.EventId) != 0) continue;
            if (!HasTarget(e, jobCode)) continue;
            return e;
        }
        return null;
    }

    /// <summary>UICharacterListDialog::AttachBurningLevelupIcons (@0x1418ef700, uicharacterlistdialog.cpp:2014-2034): for each held event
    /// not reached (0x7d1 is 0), the character it was picked for (2000), when there is one; in GetAll order, repeats kept.</summary>
    public List<long> IconCharacters(GameEventUserValues v)
    {
        var ids = new List<long>();
        foreach (var e in Held.All)
        {
            if (Value(v, Reached, e.EventId) != 0) continue;
            long id = Value(v, PickedCharacter, e.EventId);
            if (id != 0) ids.Add(id);
        }
        return ids;
    }

    /// <summary>UICharacterListDialog::OnBurningLevelupRewardTaken (@0x1418ed6b0, uicharacterlistdialog.cpp:1991-2009): some held event
    /// was picked for the character (2000 is its id), reached or not.</summary>
    public bool HoldsPickFor(long characterId, GameEventUserValues v)
    {
        foreach (var e in Held.All)
            if (Value(v, PickedCharacter, e.EventId) == characterId) return true;
        return false;
    }

    /// <summary>OnClickBurningLevelupDescBtn (@0x1418f0140) and AttachBurningLevelupDescButton (@0x1418f0400): the first held event, null
    /// when none is held.</summary>
    public BurningLevelupEvent FirstHeld()
    {
        foreach (var e in Held.All) return e;
        return null;
    }

    /// <summary>The CMsgBoxDataItem of a burning item: a new CItem of its id and rarity (FUN_140523c40), the count clamped to the slot
    /// (SetCountClamped), the name coloured by rarity, the count and icon type 0x411; null when the item is unknown.</summary>
    public static MessageBoxItem BoxItem(GuildStorageItem it, GameTables tables)
    {
        if (Items.Item.CreatePlain(tables.Items, it.ItemId, it.Rank) is not { } item) return null;
        item.SetCountClamped(it.Count);
        var e = new MessageBoxItem { Item = item, Count = (int)item.Count, IconType = 0x411 };
        e.SetName(tables.ItemName(it.ItemId) ?? "", true, item.Rarity, tables.Items.TextColor);
        return e;
    }

    /// <summary>
    /// FUN_1418f4df0 (@0x1418f4df0, uicharacterlistdialog.cpp:2168-2204), the pick and desc boxes' items: with a jumping item it is the
    /// box's item (SetItem, flag 1), the second line is the jumping item desc text and the first reward item is the second item
    /// (SetSecondItem, flag 0x20); without one the first reward item is the box's item.
    /// </summary>
    public static void FillBox(MessageBoxData box, BurningLevelupEvent e, GameTables tables)
    {
        var first = e.JumpingItem is { } j ? BoxItem(j, tables) : null;
        var second = e.RewardItems.Count > 0 ? BoxItem(e.RewardItems[0], tables) : null;
        if (first != null)
        {
            box.SetItem(first);
            box.Msg2 = Ms2.Quest.ClientFormat.Format(tables.Common(e.JumpingItemDescPopupKey) ?? "");
            box.SetSecondItem(second);
            return;
        }
        box.SetItem(second);
    }

    /// <summary>One burning message box: the common string key of its text and the item it shows (none when the event has no such item).</summary>
    public readonly record struct Box(string TextKey, GuildStorageItem? Item);

    /// <summary>
    /// GameEventBurningLevelupCli::vfunc_10 (@0x140ce65f0, the NotifyChangeMyLevel listener each running event registers in OnStart), for
    /// every held event in start order: a level up only, with a target level (m_8c) and a jumping item, picked for the character. Below the
    /// target level with the notify flag (0x7d3) set: the jumping item notify box with the jumping item. Crossing the target level (old
    /// below, new at or above): the jumping complete box with the first reward item.
    /// </summary>
    public List<Box> LevelBoxes(int oldLevel, int newLevel, GameEventUserValues v, long characterId)
    {
        var boxes = new List<Box>();
        ushort was = (ushort)oldLevel, now = (ushort)newLevel;
        foreach (var e in Held.All)
        {
            if (!(now > was)) continue;
            if (e.TargetLevel == 0 || e.JumpingItem == null) continue;
            if (!PickedFor(e, v, characterId)) continue;
            if (now < e.TargetLevel)
            {
                if (Value(v, JumpingNotify, e.EventId) == 0) continue;
                boxes.Add(new Box(e.JumpingItemNotifyKey, e.JumpingItem));
            }
            else if (was < e.TargetLevel && now >= e.TargetLevel)
                boxes.Add(new Box(e.JumpingCompleteKey, e.RewardItems.Count > 0 ? e.RewardItems[0] : null));
        }
        return boxes;
    }

    /// <summary>GameEventBurningLevelupCli::FUN_140ce7250 (@0x140ce7250, the EventReward handler each running event registers), type 0x11
    /// with the event id: every held event with that id and a jumping item notify key shows the notify box with its jumping item.</summary>
    public List<Box> JumpingItemBoxes(int eventId)
    {
        var boxes = new List<Box>();
        foreach (var e in Held.All)
            if (e.EventId == eventId && !string.IsNullOrEmpty(e.JumpingItemNotifyKey))
                boxes.Add(new Box(e.JumpingItemNotifyKey, e.JumpingItem));
        return boxes;
    }
}
