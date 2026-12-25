using Godot;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2Godot.Ui;

/// <summary>
/// The Change Attributes window: UIItemRemakeOptionDialog (0x4eeb) as <see cref="ItemRemakeOptionDialogController"/>, fed by the
/// ChangeAttributes packets. The inventory's onClickItemRemakeOption (MyPC::FUN_141528970) and the NPC talk's open-dialog action
/// ("ItemRemakeOptionDialog") open it; the inventory's begins the talk script of npc 0xa7dabc kind 0x1e without the npc first
/// (BeginTalkWithoutNpc). Live only.
/// </summary>
public partial class HudScene
{
    ItemRemakeOptionDialogController itemRemake;   // from open until the close
    MovieDialog itemRemakeMovie;                   // the movie, from open until the unload

    bool ItemRemakeOpen => itemRemake != null && !itemRemake.IsClosed;

    /// <summary>The talk script MyPC::FUN_141528970 asks for (FUN_140856820(0xa7dabc, 0x1e), mypc.cpp:2706).</summary>
    const int ItemRemakeScriptId = 0x1e, ItemRemakeNpc = 0xa7dabc;

    /// <summary>MyPC::FUN_141528970 (mypc.cpp:2699-2716) past the battle notice: the talk script begins without the npc and the
    /// window opens through the talk route; with no script nothing opens.</summary>
    void InventoryItemRemake()
    {
        if (GivesItem(itemRemake, uid => itemRemake.Pick(uid))) return;
        long item = ChangeItem;
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live?.BeginScriptTalk?.Invoke(ItemRemakeNpc, ItemRemakeScriptId) == true) OpenChange(ItemRemakeOptionDialogController.Bag, "", item);
        else GD.Print("inventory: onclickitemremakeoption has no talk script");
    }

    void OpenItemRemake() => OpenItemRemakeWith(null, 0);

    /// <summary>Opens the window; <paramref name="paid"/> and <paramref name="chosen"/> are what the one before it leaves when it is
    /// opened once more in another look.</summary>
    void OpenItemRemakeWith(ItemRemakeOptionDialogController.Paid paid, long chosen)
    {
        if (ItemRemakeOpen) return;
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) { GD.Print("item remake: needs the live session"); return; }
        var table = hudModel.Tables.Items;
        var c = new ItemRemakeOptionDialogController
        {
            FirstItem = chosen != 0 ? chosen : TakeItemToChange(),
            TakeOver = paid,
            Send = live.SendChangeAttributes,
            Gms2 = live.GameProfile.IsGms2,
            FindItem = uid => ItemEnchantDialogController.FindHeld(uid, live.Items.Get, live.Me.Equips, table),   // FUN_1419be700
            BagItems = cat => BagItemsOf(live, cat, table),
            WornItems = () => ItemEnchantDialogController.WornLayerItems(live.Me.Equips, table, hudModel.Tables.ItemModels),   // CollectShownItemsInLayer(0)
            CountByTag = (tag, rarity) => (int)Ms2.Ui.Shop.ShopController.CountItemsByTag(live.Items.All, table, tag, itemUse.Error, rarity),
            Meso = () => hudModel.HasLocalPlayer ? hudModel.Player.Mesos : 0,
            AbilityRate = () => live.OwnAbilityRate(0xa9),                                                        // GetAbilityRate(0xa9)
            SaleRate = live.GameRuleSales.RemakeRateOf,                                                          // CGameRule::FUN_140478cd0
            Store = item => { if (StoreRemade(live, item)) RefreshOwnWorn(); },                                  // FUN_1411e7660 (:889)
            LowerCutGlobalY = () => World.NpcTalk.Current?.LowerCutGlobalY ?? -1,
            IllustGlobalX = () => World.NpcTalk.Current?.IllustGlobalX ?? -1,
            Leave = live.EndTalkMode0,
            ClosePetWindow = () => { if (PetSystemOpen) petSystem.Close(); },
        };
        c.NoticeText += SystemNoticeText;
        c.ChatLine += (text, kind) => ChatLog.AddSystemLine(text, kind);
        c.PlaySound += key => FieldAudio.Instance?.PlayUi(key);
        c.TalkModify += type => live.SendTalk(new NpcTalkModifyRequest((short)type));                       // vfunc_85
        // NotifyGameEventChanged while the window is open (vfunc_8 :244 registers, vfunc_9 :317 unregisters): a SaleRemake
        // change re-asks the picked item's cost (OnGameEventChanged :355-363)
        Action<int, string, int> gameEventChanged = (_, name, _) => { if (itemRemake == c) c.OnGameEventChanged(name); };
        live.EventStates.Changed += gameEventChanged;
        c.Unloaded += () => live.EventStates.Changed -= gameEventChanged;
        var stopBag = WatchBag(c.BagChanged);
        c.Unloaded += stopBag;
        ShowItemRemake(c, OpenItemRemakeWith);
    }

    void DropItemRemakeMovie()
    {
        var m = itemRemakeMovie;
        itemRemakeMovie = null;
        m?.Host.Unload();
        m?.QueueFree();
    }

    /// <summary>Shows the window of <paramref name="c"/>; <paramref name="again"/> opens it once more with what it leaves.</summary>
    void ShowItemRemake(ItemRemakeOptionDialogController c, Action<ItemRemakeOptionDialogController.Paid, long> again)
    {
        DropItemRemakeMovie();   // one that still plays its closing
        c.Unloaded += () => { if (itemRemake == c) DropItemRemakeMovie(); };
        itemRemake = c;
        BindBoxAnswers();
        itemRemakeMovie = NewRemakeView(c);
        reopenItemRemake = () =>
        {
            if (itemRemake != c || c.IsClosed || itemRemakeMovie == null) return;
            var paid = c.Unanswered;
            long chosen = c.FirstItem != 0 ? c.FirstItem : c.Cur?.Uid ?? 0;
            c.Close();
            DropItemRemakeMovie();
            again(paid, chosen);
        };
        GD.Print($"item remake: load={itemRemakeMovie.Loaded}");
        uiRoot.AddChild(itemRemakeMovie);
    }

    /// <summary>FUN_1412a1650: an inventory item goes back through ReplaceItem (the inventory redraws); a worn one takes the
    /// worn slot's place. True for a worn one: the change of a record in the same list raises nothing, so the attribute windows take
    /// the worn abilities again themselves.</summary>
    static bool StoreRemade(Ms2Godot.Net.LiveSession live, Item item)
    {
        if (item?.Record is not { } record) return false;
        if (live.Items.Get(item.Uid) != null) { live.Items.Apply(new ItemMessage.Update(item.Uid, record)); return false; }
        return Replace(live.Me.Equips as List<EquipItem>) || Replace(live.Me.Outfit2 as List<EquipItem>);
        bool Replace(List<EquipItem> list)
        {
            if (list == null) return false;
            int i = list.FindIndex(e => e != null && e.Uid == item.Uid);
            if (i < 0) return false;
            list[i] = record;
            return true;
        }
    }

    Action unwatchItemRemake;

    /// <summary>UIItemRemakeOptionDialog::vfunc_79 (@0x14129daa0), the dialog's opcode 200 entry: the answer goes to the open
    /// dialog, which reads the item bodies itself. STILL-OPEN: the router that hands the packet to the dialog; with none open
    /// nothing reads it here.</summary>
    void WatchItemRemake()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        void On(ChangeAttributesPacket p, Maple2.PacketLib.Tools.ByteReader r)
        {
            // TabContentsPetRemakeOption::vfunc_9 (@0x140b94fc0): the pet window's remake tab takes the kind 2 window's answers.
            // Each window reads the item body from the same start, so both open still read their own copy.
            int body = r.Position;
            if (PetSystemOpen && petSystem.Current is PetRemakeOptionPage remake)
                remake.OnPacket(p, held => ItemReader.ReadBodyCopy(new Maple2.PacketLib.Tools.ByteReader(r.Buffer, body), held, live.GameProfile));
            if (!ItemRemakeOpen) return;
            itemRemake.OnPacket(p, held => ItemReader.ReadBodyCopy(new Maple2.PacketLib.Tools.ByteReader(r.Buffer, body), held, live.GameProfile));
        }
        live.ChangeAttributesReceived += On;
        unwatchItemRemake = () => live.ChangeAttributesReceived -= On;
    }

    // ---- the scripted live run's hooks (LiveSession.CombatRun's remake steps) ----------------------------------------

    /// <summary>The window is open with its movie loaded.</summary>
    public bool ItemRemakeOpenScripted() => ItemRemakeOpen && itemRemakeMovie?.Loaded == true;

    /// <summary>The inventory's Change Attributes button (its movie's onClickItemRemakeOption, the bag opened first).</summary>
    public bool ItemRemakeButtonScripted()
    {
        if (!OpenInventoryScripted() || inventoryMovie?.Host is not { } h) return false;
        inventoryMovie.Player.External?.Invoke(h.Id, new object[] { "onClickItemRemakeOption" });
        return true;
    }

    /// <summary>One of the window movie's callbacks (onSelectItem with the uid, onClickRemake with the uid and the lock option,
    /// onClickApply with the pick) as the movie raises it; false while the window is shut.</summary>
    public bool ItemRemakeCallScripted(params object[] call)
    {
        if (!ItemRemakeOpenScripted()) return false;
        if (itemRemake.Native != null) itemRemake.OnCallback(call[0] as string, call[1..]);
        else itemRemakeMovie.Player.External?.Invoke(itemRemakeMovie.Host.Id, call);
        return true;
    }

    /// <summary>The window's state for the run's log: the state, the picked item and the new roll, the option count, the input lock.</summary>
    public (bool Open, int State, long Cur, long New, int Options, bool Locked) ItemRemakeStateScripted() =>
        ItemRemakeOpen ? (true, itemRemake.State, itemRemake.Cur?.Uid ?? 0, itemRemake.New?.Uid ?? 0, itemRemake.OptionCount, itemRemake.InputLocked) : default;

    /// <summary>The item a cost's tag names (CIngredientInfo::GetItemId), for the run's GM gifts.</summary>
    public int TagItemIdScripted(int tag) => hudModel.Tables.Items.TagItemId(tag);

    /// <summary>The window closed as its close button closes it.</summary>
    public void ItemRemakeCloseScripted() { if (ItemRemakeOpen) itemRemake.Close(); }
}
