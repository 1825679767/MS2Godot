using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIHighlightGameMenu (client/ms2/uihighlightgamemenu.cpp, "HighlightGameMenu", UI id 0x4f75, movie uihighlightgamemenu): the
/// row of notice buttons over the HP / SP bars. Each button names a kind; the client keeps them in a map of name to check
/// (the ctor, :396-414) and, once a second (vfunc_72, :513), gives the movie the names whose check holds (UpdateMenu, :596):
/// <list type="bullet">
/// <item>"characterinfo": stat points left (FUN_140c236f0, :700).</item>
/// <item>"skillbook": skill points left in a rank (FUN_140c234d0, :656).</item>
/// <item>"inven": a better item came into the bag (HasBetterEquipmentInBag, :629).</item>
/// <item>"mail": unread mail (FUN_140c235d0, :679).</item>
/// <item>"enchantscroll", NA region only: an enchant scroll with an item it can enchant (FUN_140c237a0, :709).</item>
/// <item>"gemstone": a gem for an empty socket of a worn item (HasUsableGemStone, :785).</item>
/// </list>
/// A click opens the kind's window (vfunc_28, :455); the check then clears on its own once the cause is gone. The game scene
/// opens it with the HUD when feature 0xdd is on (UISceneGame, uiservice.cpp:778).
/// STILL-OPEN: the gem check's socket bit is also set by the socket system pages (SetSocketBit, :846, from
/// unit_140f6c680_itemsocketsystempagesbase.cpp), which have no port; the bit here comes only from this dialog's checks and
/// the item events. The "gemstone" click selects tab 1 of the socket system dialog (UIItemSocketSystemDialog,
/// <see cref="SocketSystemSelectTab"/>).
/// </summary>
public sealed class HighlightGameMenuController : UiController
{
    public const int UiId = 0x4f75;
    /// <summary>The feature UISceneGame opens the dialog on (IsFeatureEnabled(0xdd), uiservice.cpp:778).</summary>
    public const int Feature = 0xdd;
    /// <summary>The client constant at +0xe558 (Common::Constants, HighlightMenuUsingLevel): the level the menu shows from.</summary>
    public const string UsingLevelConstant = "HighlightMenuUsingLevel";
    /// <summary>The item ids FUN_140c237a0 looks for, in order (:718-720).</summary>
    public static readonly int[] ScrollIds = { 0x1d90b9a, 0x1d90b9b, 0x1d90b9c };
    /// <summary>The kinds in the ctor's order (:405-414); "enchantscroll" only in the NA region (IsRegionNA, :412).</summary>
    public static readonly string[] Kinds = { "characterinfo", "skillbook", "inven", "mail", "enchantscroll", "gemstone" };
    const int CharacterInfo = 0, SkillBook = 1, Inven = 2, Mail = 3, EnchantScroll = 4, Gemstone = 5;

    public override string Movie => "uihighlightgamemenu";
    /// <summary>UIBuiltInDialog's ctor sets m_2c to 14 (the ctor @0x140c220d0 runs it, uibuiltindialog.cpp:21).</summary>
    public override int LoadLayer => CommonDepth.BuiltinDialog;
    protected override string EntityMethod => "alignment";             // Dialog's
    public override string TypeName => "HighlightGameMenu";            // GetTypeName (@0x140c22690)
    public override bool AlwaysOn => true;                               // SetFlag(0, 1) in the ctor
    /// <summary>FUN_141ad9e50 reopens it after a field move (0x4f75, feature 0xdd &amp;&amp; !bTab2, uiservice.cpp:778-779).</summary>
    public override bool ReopenedAtFieldEnter => true;
    public override bool IsReopenedAtFieldEnter(in FieldEnterReopenContext ctx) => ctx.HighlightGameMenuFeature && !ctx.Tab2;

    /// <summary>IsRegionNA (the ctor, :412): the "enchantscroll" kind is registered.</summary>
    public bool RegionNA;
    /// <summary><see cref="UsingLevelConstant"/>: UpdateMenu does nothing below it.</summary>
    public int UsingLevel = 1;

    /// <summary>The local player's level (vfunc_78), null without the player (WorldService::GetLocalPlayer == 0).</summary>
    public Func<int?> Level = () => null;
    /// <summary>CGameOption status byte +0x15 (DisplayHideHighlightMenu): set, no kind is checked and the row is emptied.</summary>
    public Func<bool> HideMenu = () => false;
    /// <summary>CStatPointManager::GetRemaining.</summary>
    public Func<int> StatPointsLeft = () => 0;
    /// <summary>JobTable::GetJobRank(PC::GetSubJob()).</summary>
    public Func<int> JobRank = () => 0;
    /// <summary>MyPC::GetRemainingSkillPoints(rank).</summary>
    public Func<int, int> SkillPointsLeft = _ => 0;
    /// <summary>JobSystem::GetUsedPoint(rank).</summary>
    public Func<int, int> UsedSkillPoints = _ => 0;
    /// <summary>g_143ab2ee0, the user mail (CUserMail).</summary>
    public Func<MailBook> MailBox = () => null;
    /// <summary>Unk_Inventory: GetItemsInCategory(category) (inventory.cpp:986) hands the checks the CItems the bag already holds,
    /// in slot order; here the checks walk the tab's cells and read each record in place (<see cref="BagRecord"/>), so the 1 s
    /// tick makes no item for an item it skips. Null without a bag.</summary>
    public Func<InventoryView> Bag = () => null;
    /// <summary>PC::GetEquipment: the own character's worn records (MyPC's equip list, the record's m_mapEquip0 / 1 by
    /// <see cref="WornEquipment.Layers"/>' rule; the variant-2 outfits, layer 2, are never read here). Null without them.</summary>
    public Func<IReadOnlyList<EquipItem>> WornGear = () => null;
    /// <summary>MyPC::FUN_14152e2f0 (mypc.cpp:3888): the worn item a bag item is compared with.</summary>
    public Func<Item, Item> WornForCompare = _ => null;
    /// <summary>Unk_Inventory::GetItemUseError (0 = usable).</summary>
    public Func<Item, int> ItemUseError = _ => 0;
    /// <summary>PC::GetJobGroupId.</summary>
    public Func<int> JobGroup = () => 0;
    /// <summary>GetServerTime: the server's clock, seconds.</summary>
    public Func<long> ServerNow = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    /// <summary>A millisecond clock for m_timer (Check(1000)).</summary>
    public Func<ulong> NowMs = () => (ulong)Environment.TickCount64;
    /// <summary>Unk_Inventory::FUN_140a5e2e0(id): the uid of the first bag item of the id, 0 when none.</summary>
    public Func<int, long> FirstBagItemUid = _ => 0;
    /// <summary>Unk_Inventory::FindItemByUid.</summary>
    public Func<long, Item> FindItemByUid = _ => null;
    /// <summary>The item level CItem::FUN_140529070 compares (<see cref="ItemLevels.Of"/>' total).</summary>
    public Func<Item, int> ItemLevel = item => ItemLevels.Of(item)?.Total ?? 0;

    /// <summary>CGameMenuTable::FindByName.</summary>
    public Func<string, GameMenuDef> FindMenu = _ => null;
    /// <summary>A menu entry's m_onClick (the HUD's handler of <see cref="GameMenuDef.Action"/>).</summary>
    public Action<GameMenuDef> MenuAction;
    /// <summary>CUIService::ToggleDialog(id).</summary>
    public Action<int> ToggleDialog;
    /// <summary>CUIService::IsDialogClosed(0x4e2d).</summary>
    public Func<bool> InventoryClosed = () => true;
    /// <summary>UIInventoryDialog::FUN_141999d40(tab): the tab bar's index, or m_194 before the movie loads.</summary>
    public Action<int> InventorySelectTab;
    /// <summary>UIInventoryDialog's open (FUN_141924680) when it is not open (FUN_141924630).</summary>
    public Action OpenInventory;
    /// <summary>The global UseItem(item, 0) (unit_140d1ae30_itemfunctiondispatch.cpp:489).</summary>
    public Func<Item, bool> UseItem;
    /// <summary>UIItemSocketSystemDialog::SelectTab (FUN_140c24650's dialog).</summary>
    public Action<int> SocketSystemSelectTab;
    /// <summary>GetStringCommonByKey(key).</summary>
    public Func<string, string> CommonByKey;

    /// <summary>m_bitsGem and m_bitsSocket: the client keeps the dialog for the whole game, so a HUD made per field shares
    /// one per character.</summary>
    public GemBits Bits = new();
    long scrollItem, targetItem; // m_nScrollItem, m_nTargetItem
    int count;                   // m_nCount
    bool active;                 // m_bActive
    bool tab2Hidden;             // CUIService::FUN_141ad9e50 bTab2 (PlotMode == 2, uiservice.cpp:778-779)
    ulong? lastTick;             // m_timer
    int shownMask = -1;          // the names last given to the movie (-1: none since the load)
    readonly object[][] namesByMask = new object[1 << 6][];

    /// <summary>The HUD's UIBottomCenterAlignManager, shared with the recall notices; null stacks nothing.</summary>
    public BottomCenterAlignManager AlignManager;

    public HighlightGameMenuController()
    {
        Unloaded += () => shownMask = -1;
    }

    /// <summary>IsActive (@0x140c22ce0): any kind shown at the last update and not hidden by bTab2 (PlotMode == 2).</summary>
    public bool IsActive => active && !tab2Hidden;
    public bool Tab2Hidden => tab2Hidden;

    /// <summary>Hides or restores the highlight menu for CUIService::FUN_141ad9e50 bTab2 (PlotMode == 2, uiservice.cpp:778-779).</summary>
    public void SetTab2Hidden(bool hidden)
    {
        tab2Hidden = hidden;
        if (Host?.Entity != null) Host.SetVisible(Host.Entity, !hidden);
        AlignManager?.Restack();
    }
    /// <summary>m_nCount: the kinds shown at the last update.</summary>
    public int Count => count;
    /// <summary>The kinds the last update gave the movie, as bits of <see cref="Kinds"/> (0 before any update).</summary>
    public int Mask => shownMask < 0 ? 0 : shownMask;
    public bool Shows(string kind) => Array.IndexOf(Kinds, kind) is var i && i >= 0 && (Mask & (1 << i)) != 0;
    public bool GemBit => Bits.Gem;
    public bool SocketBit => Bits.Socket;
    public long ScrollItem => scrollItem;
    public long TargetItem => targetItem;

    /// <summary>OnLoadComplete (@0x140c22700): UIDialog's, then the item event listener is registered and the menu updated.
    /// The listener here is the HUD's item events, which call the <c>On*</c> methods below only while the movie is loaded.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (tab2Hidden && Host?.Entity != null) Host.SetVisible(Host.Entity, false);
        shownMask = -1;
        UpdateMenu();
    }

    /// <summary>vfunc_43 (@0x140c22760, :447): UIDialog's, then the entity aligned bottom centre (2), 8 px right, 36 px over the
    /// bottom inset (m_nMargin is 0).</summary>
    public override void Layout(double stageW, double stageH)
    {
        base.Layout(stageW, stageH);
        if (Host?.Entity == null) return;
        Host.Align(Host.Entity, 2, 8, -(BottomInset + 0x24));
    }

    /// <summary>The bottom bar heights and margin FUN_1418dd0d0 sums (uibuiltindialog.cpp:53), as the recall notices keep them.</summary>
    public int BottomBarHeight = 21, AdventureBarHeight = 21, ScreenMargin = 193;

    /// <summary>FUN_1418dd0d0: (DAT_1439f8ccc - 2) + the adventure bar's height - 2 with feature 0xbd + DAT_1439f8cc8.</summary>
    public int BottomInset
        => BottomBarHeight - 2 + (Model.IsFeatureEnabled(MainPlayerInfoController.AdventureLevelFeature) ? AdventureBarHeight - 2 : 0) + ScreenMargin;

    bool Loaded => Host?.Entity != null;

    /// <summary>NotifyGameStart's FUN_140c24470: the gem bit set, the socket bit cleared (a new character checks its gems once).</summary>
    public void GameStart()
    {
        Bits.Gem = true;
        Bits.Socket = false;
    }

    /// <summary>vfunc_5 (@0x140c22d00): a new item with a count that is a gemstone (CItemData::FUN_14053d840) sets the gem bit.</summary>
    public void OnItemNotifiedNew(ItemData item, int itemCount)
    {
        if (Loaded && itemCount != 0 && item is { IsGemstone: true }) Bits.Gem = true;
    }

    /// <summary>vfunc_2 (@0x140c22d80): an item put into the bag that is a gemstone sets the gem bit.</summary>
    public void OnItemAdded(ItemData item)
    {
        if (Loaded && item is { IsGemstone: true }) Bits.Gem = true;
    }

    /// <summary>vfunc_21 (@0x140c22df0): with the socket bit clear, a put on item with an empty open socket sets the gem bit.</summary>
    public void OnOwnPutOn(ItemSocket socket)
    {
        if (Loaded && !Bits.Socket && socket != null && socket.HasEmptyOpenSlot()) Bits.Gem = true;
    }

    /// <summary>vfunc_22 (@0x140c22ea0): with the socket bit set, a put off item with an empty open socket sets the gem bit.</summary>
    public void OnOwnPutOff(ItemSocket socket)
    {
        if (Loaded && Bits.Socket && socket != null && socket.HasEmptyOpenSlot()) Bits.Gem = true;
    }

    /// <summary>vfunc_72 (@0x140c22ae0): once a second, <see cref="UpdateMenu"/>.</summary>
    public void Update()
    {
        if (!Loaded) return;
        ulong nowMs = NowMs();
        lastTick ??= nowMs;
        if (nowMs - lastTick.Value < 1000) return;
        lastTick = nowMs;
        UpdateMenu();
    }

    /// <summary>
    /// UpdateMenu (@0x140c22f50, :596): nothing without the movie, the player, or below <see cref="UsingLevel"/>. Unless the
    /// option hides the menu, every check runs (each, not only up to the first: the enchant and gem checks keep state) and
    /// the kinds that hold are the row. A change of the count sets the active state (on while any shows) and the align
    /// manager re-stacks. The client then gives the movie setMenu(names) each second; the movie only adds and removes buttons
    /// by name (HighlightGameMenu.setMenu), so here it is called on a change of the set and after a load, which shows the same.
    /// </summary>
    public void UpdateMenu()
    {
        if (!Loaded) return;
        if (Level() is not int level) return;
        if (level < UsingLevel) return;
        int mask = 0;
        if (!HideMenu())
        {
            if (HasStatPoints()) mask |= 1 << CharacterInfo;
            if (HasSkillPoints(level)) mask |= 1 << SkillBook;
            if (HasBetterEquipmentInBag()) mask |= 1 << Inven;
            if (HasUnreadMail()) mask |= 1 << Mail;
            if (RegionNA && HasEnchantTarget()) mask |= 1 << EnchantScroll;
            if (HasUsableGemStone()) mask |= 1 << Gemstone;
        }
        int n = System.Numerics.BitOperations.PopCount((uint)mask);
        if (count != n)
        {
            count = n;
            active = count != 0;
            AlignManager?.Restack();
        }
        if (mask == shownMask) return;
        shownMask = mask;
        Host.Invoke("setMenu", NamesOf(mask));
    }

    /// <summary>The setMenu arguments of a set: one array of the names (InvokeWithArray), made once per set.</summary>
    object[] NamesOf(int mask)
    {
        if (namesByMask[mask] is { } cached) return cached;
        var names = new List<string>(6);
        for (int i = 0; i < Kinds.Length; i++) if ((mask & (1 << i)) != 0) names.Add(Kinds[i]);
        return namesByMask[mask] = new object[] { names.ToArray() };
    }

    /// <summary>FUN_140c236f0 (:700): the stat point manager's GetRemaining over 0.</summary>
    bool HasStatPoints() => StatPointsLeft() > 0;

    /// <summary>
    /// FUN_140c234d0 (:656): for each rank up to the sub job's (GetJobRank), points left in it; rank 1's also need fewer used
    /// points than CLua::CalcAvailableSkillPoint(level) (<see cref="AvailableSkillPoint"/>).
    /// </summary>
    bool HasSkillPoints(int level)
    {
        int max = JobRank();
        for (int i = 1; i <= max; i++)
        {
            if (SkillPointsLeft(i) == 0) continue;           // (unsigned) <= 0
            if (i == 1 && (uint)UsedSkillPoints(i) >= (uint)AvailableSkillPoint(level)) continue;
            return true;
        }
        return false;
    }

    /// <summary>
    /// The script's calcAvailableSkillPoint(level) (CLua::CalcAvailableSkillPoint, luautil.cpp:1527): over the 15 skill rows,
    /// rows 1 and 2 give 1 + max(0, floor(level / 2) - 4), row i above them max(0, round((level - 3i) / 2)), each held to
    /// 0-10; the sum less 2. The script's floor and round add 1e-6 (round also 0.5) before flooring.
    /// </summary>
    public static int AvailableSkillPoint(int level)
    {
        int sum = 0;
        for (int i = 1; i <= 15; i++)
        {
            double v = i <= 2 ? 1 + Math.Max(0, Math.Floor(level / 2.0 + 1e-6) - 4)
                              : Math.Max(0, Math.Floor((level - 3.0 * i) / 2.0 + 0.5 + 1e-6));
            sum += (int)Math.Max(0, Math.Min(v, 10));
        }
        return sum - 2;
    }

    /// <summary>
    /// HasBetterEquipmentInBag (@0x140c231b0, :629): over bag tab 0, an item made in the last 10 minutes, usable, recommended
    /// for the player's job group, with no worn item to compare or a higher item level than it.
    /// </summary>
    bool HasBetterEquipmentInBag()
    {
        long limit = ServerNow() - 600;                       // AddMinutes(limit, -10)
        if (Bag() is not { } bag) return false;
        var cells = bag.Cells(0);
        for (int i = 0; i < cells.Count; i++)
        {
            if (BagRecord(bag, 0, i) is not { } e) continue;
            if (e.CreationTime < limit) continue;
            // only an item made in the last 10 minutes goes on to the checks that read a whole item
            if (ToItem(e) is not { } item) continue;
            if (ItemUseError(item) != 0) continue;
            if (item.Data == null) continue;
            if (!item.Data.IsJobRecommended(JobGroup())) continue;
            var worn = WornForCompare(item);
            if (worn == null) return true;
            if (ItemLevel(item) > ItemLevel(worn)) return true;
        }
        return false;
    }

    /// <summary>FUN_140c235d0 (:679): the unread alarm count over 0, or, with the current character's list, an unread mail of
    /// kind 100-112.</summary>
    bool HasUnreadMail()
    {
        if (MailBox() is not { } mail) return false;
        if (mail.UnreadAlarm > 0) return true;
        if (!mail.IsCurrentCharacters) return false;
        foreach (var m in mail.Mails)
            if (m.Kind >= 100 && m.Kind < 0x71 && !m.IsRead) return true;
        return false;
    }

    /// <summary>
    /// FUN_140c237a0 (:709): the scroll and target are reset; the scroll is the first bag item of <see cref="ScrollIds"/>
    /// (in order), an EnchantScroll item whose scroll row (the function's first argument) exists. The targets are bag tab
    /// 0, then the worn items of layer 0: required level 50 or more, rarity 3, an equip subtype the scroll lists, enchantable
    /// (CItemEnchantLimitTable::CanEnchant) and an enchant level under the scroll's grade, and not damaged
    /// (FUN_140527030). The first keeps the scroll and target uids.
    /// </summary>
    bool HasEnchantTarget()
    {
        scrollItem = 0;
        targetItem = 0;
        long scrollUid = 0;
        foreach (int id in ScrollIds)
            if ((scrollUid = FirstBagItemUid(id)) != 0) break;
        if (scrollUid == 0) return false;
        var bag = Bag();
        var data = DataOf(bag?.FindByUid(scrollUid));
        if (data == null) return false;
        if (data.FunctionName != "EnchantScroll") return false;
        var ench = Model?.Tables.EnchantScrolls.Find(data.FunctionArgInt(0, 0));
        if (ench == null) return false;
        var cells = bag.Cells(0);
        for (int i = 0; i < cells.Count; i++)
            if (BagRecord(bag, 0, i) is { } e && IsEnchantTarget(e, ench)) return KeepTarget(scrollUid, e);
        if (WornGear() is { } worn)
            for (int i = 0; i < worn.Count; i++)
                if (WornLayer(worn, i) == 0 && IsEnchantTarget(worn[i], ench)) return KeepTarget(scrollUid, worn[i]);
        return false;
    }

    /// <summary>The target test over the item's record and data: each part reads only the item, so their order does not change
    /// the answer; CanEnchant's are read from the record as <see cref="InventoryController.ToItem"/> copies them.</summary>
    bool IsEnchantTarget(EquipItem e, EnchantScroll ench)
    {
        var d = DataOf(e);
        if (d == null) return false;
        if ((ushort)d.LevelLimit < 0x32) return false;        // GetRequiredLevel
        if (e.Rarity != 3) return false;                      // ToItem keeps the record's rarity
        if (!Lists(ench.Slots, (uint)d.EquipSubtype)) return false;
        if (Model?.Tables.ItemOptions.CanEnchant(d, e.ExpiryTime, e.LimitBreak.Level, e.Enchant.Level) != true) return false;
        return e.Enchant.Level < ench.Grade && !ItemOptionReader.IsDamaged(e, Model);
    }

    static bool Lists(IReadOnlyList<uint> slots, uint slot)
    {
        for (int i = 0; i < slots.Count; i++) if (slots[i] == slot) return true;
        return false;
    }

    bool KeepTarget(long scrollUid, EquipItem target)
    {
        scrollItem = scrollUid;
        targetItem = target.Uid;
        return true;
    }

    /// <summary>
    /// HasUsableGemStone (@0x140c23f10, :785): only with the gem or socket bit set. The gem bit is cleared; the worn items of
    /// layers 0 and 1 with an empty open socket give a part mask (8 for a skin item, else 7, stopping at 0xf); a gem in bag
    /// tab 6 whose gem row's mask meets it sets the socket bit and holds. Otherwise the socket bit is cleared.
    /// </summary>
    bool HasUsableGemStone()
    {
        if (!Bits.Gem && !Bits.Socket) return false;
        Bits.Gem = false;
        if (WornGear() is { } worn)
        {
            // layer 0 then layer 1 in the client; the mask is an OR held at 0xf, so one pass over both gives the same mask
            uint mask = 0;
            for (int i = 0; i < worn.Count && mask < 0xf; i++)
            {
                if (WornLayer(worn, i) is not (0 or 1)) continue;
                if (worn[i].Socket is not { } socket || !socket.HasEmptyOpenSlot()) continue;
                mask |= DataOf(worn[i]).HasSkinType ? 8u : 7u;
            }
            if (mask != 0 && Bag() is { } bag)
            {
                var gems = Model?.Tables.GemstoneUpgrades;
                var cells = bag.Cells(6);
                for (int i = 0; i < cells.Count; i++)
                {
                    if (BagRecord(bag, 6, i) is not { } g) continue;
                    if (DataOf(g) is not { IsGemstone: true }) continue;
                    if (gems?.Find(g.Id) is not { } row) continue;
                    if ((row.Mask & mask) > 0)
                    {
                        Bits.Socket = true;
                        return true;
                    }
                }
            }
        }
        Bits.Socket = false;
        return false;
    }

    /// <summary>The bag tab's record at a cell, the items GetItemsInCategory hands over: null for an empty cell or an item
    /// without data (InventoryController.ToItem makes no CItem for it).</summary>
    EquipItem BagRecord(InventoryView bag, int tab, int cell)
    {
        var e = bag.ItemAt(tab, cell);
        return DataOf(e) != null ? e : null;
    }

    /// <summary>The item data of a record (FUN_14053f870), null without the record or the data.</summary>
    ItemData DataOf(EquipItem e) => e == null ? null : Model?.Tables.Items.Get(e.Id);

    /// <summary>The whole item of a record, made only for a candidate (InventoryController.ToItem).</summary>
    Item ToItem(EquipItem e) => Model is { } m ? InventoryController.ToItem(e, m.Tables.Items) : null;

    /// <summary>
    /// The worn record's layer as <see cref="WornEquipment.Layers"/> keeps it: -1 for an item without data or at slot 0 (left
    /// out), and for a record a later one of the same slot and layer replaces (the layer map keeps the last); else 1 with a
    /// skin type, else 0. STILL-OPEN: the layer map lists a replaced slot at its first record's place, this walk at the last's;
    /// they differ only for two worn records on one slot, which the server does not send.
    /// </summary>
    int WornLayer(IReadOnlyList<EquipItem> worn, int i)
    {
        var e = worn[i];
        if ((int)e.Slot == 0 || DataOf(e) is not { } d) return -1;
        int layer = d.HasSkinType ? 1 : 0;
        for (int j = i + 1; j < worn.Count; j++)
            if (worn[j].Slot == e.Slot && (int)worn[j].Slot != 0 && DataOf(worn[j]) is { } dj && (dj.HasSkinType ? 1 : 0) == layer) return -1;
        return layer;
    }

    /// <summary>
    /// vfunc_28 (@0x140c22800, :455): UIDialog's calls first. "enchantscroll": the kept scroll, when the bag still has it, is
    /// used (UseItem(item, 0)) and the inventory set to tab 0 and opened. "gemstone": the socket system dialog's tab 1.
    /// Else the menu entry of the name: for the inventory (0x4e2d) while it is closed, tab 0 first; then its m_onClick,
    /// or without one ToggleDialog of its UI id. A name with no entry is not taken.
    /// STILL-OPEN: here the item use is the inventory window's, which exists only while it is open, so the "enchantscroll"
    /// click opens the inventory before the use, not after it.
    /// </summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (string.Equals(name, "enchantscroll", StringComparison.OrdinalIgnoreCase))
        {
            if (FindItemByUid(scrollItem) is { } item)
            {
                InventorySelectTab?.Invoke(0);
                if (InventoryClosed()) OpenInventory?.Invoke();
                UseItem?.Invoke(item);
            }
            return true;
        }
        if (string.Equals(name, "gemstone", StringComparison.OrdinalIgnoreCase))
        {
            SocketSystemSelectTab?.Invoke(1);
            return true;
        }
        var def = FindMenu(name);
        if (def == null) return false;
        if (def.UiId == 0x4e2d && InventoryClosed()) InventorySelectTab?.Invoke(0);
        if (def.Action != null) MenuAction?.Invoke(def);
        else if (def.UiId != 0) ToggleDialog?.Invoke(def.UiId);
        return true;
    }

    /// <summary>The click of a kind's button (the movie's ExternalInterface.call of its name), for checks.</summary>
    public bool Click(string kind) => OnCallback(kind, Array.Empty<object>());

    /// <summary>vfunc_49 (@0x140c22b30, :520): the text of common key s_highlightgamemenu_{kind}, aligned 1, shown and hidden
    /// at once (delays 0); nothing for an empty text.</summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        string kind = args is { Length: > 0 } ? Convert.ToString(args[0], System.Globalization.CultureInfo.InvariantCulture) ?? "" : "";
        var tip = new AsTooltip();
        if (!tip.ApplyTextTooltip(CommonByKey?.Invoke(TooltipKey(kind)))) return null;
        tip.SetTooltipAlign(1);
        tip["onDelay"] = 0;
        tip["offDelay"] = 0;
        return tip;
    }

    public static string TooltipKey(string kind) => "s_highlightgamemenu_" + kind;
}

/// <summary>UIHighlightGameMenu's m_bitsGem and m_bitsSocket (bit 0 each): a gem may have come in or a socket opened, and the
/// last gem check found a usable gem.</summary>
public sealed class GemBits
{
    public bool Gem, Socket;
}

/// <summary>The dialog's <see cref="GemBits"/> of the current game start. The dialog lives for the game session and runs
/// NotifyGameStart (:415) once per game start; the port reopens it on each field scene, so the bits are kept by game start:
/// a new start (a re-login of the same character too) gets new bits and runs <see cref="HighlightGameMenuController.GameStart"/>.</summary>
public sealed class GemBitsByGameStart
{
    GemBits bits;
    int start;

    /// <summary>The bits of game start <paramref name="gameStart"/>; <paramref name="fresh"/> is true when they were just made.</summary>
    public GemBits For(int gameStart, out bool fresh)
    {
        fresh = bits == null || start != gameStart;
        if (fresh) { bits = new GemBits(); start = gameStart; }
        return bits;
    }
}
