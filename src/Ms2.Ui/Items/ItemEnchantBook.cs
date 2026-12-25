using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Ui.Items;

/// <summary>What the dialog does about a request: <see cref="Sent"/> went out; an Ask needs the player's box answer (then the
/// matching Confirm method); the rest are refusals that send nothing.</summary>
public enum EnchantStep { Sent, NoItem, AskRefund, Reset, AskOverEnchantedIngredient, AskEnchantedIngredient, AskBindingCharacter, AskProtector, AskPayback, NotReady, Waiting }

/// <summary>What the server has been asked and has not answered yet: an item to change, a catalyst or a charge, the enchant itself.</summary>
public enum EnchantWait { None, Select, Material, Enchant }

/// <summary>
/// UIItemEnchantDialog's model and the client's checks before each send (client ms2/uiitemenchantdialog.cpp; UI id 0x4e92).
/// The recv side is <see cref="ItemEnchantMessage"/> through <see cref="Apply"/>.
/// <para>STILL-OPEN: OriginOrItemId (origin id is not in item data).</para>
/// </summary>
public sealed class ItemEnchantBook
{
    public const int ExpOphelia = 1, ExpPeachy = 2;
    /// <summary>CItemEnchantInfo::Version (itemenchantinfo.h:57).</summary>
    public const int ChargeVersion = 1;
    /// <summary>The notice ids of mode 12 (OnItemEnchant): the code 1, 2, 3; any other is NoticeOther with the code.</summary>
    public const int Notice1 = 0x94d, Notice2 = 0x94f, Notice3 = 0x950, NoticeOther = 0x94c;
    public const string RefundOkKey = "s_itemenchant_enchant_exp_refund_ok";

    public byte ExpMode { get; set; } = ExpOphelia;
    /// <summary>m_mode: 3 (ophelia) or 4 (peachy), set with ExpMode by the talk script's argument.</summary>
    public int Mode { get; private set; } = 3;

    /// <summary>UIItemEnchantDialog::SetModeByName (uiitemenchantdialog.cpp:621, @0x1419c02e0): "expMode" is the peachy
    /// mode (expMode 2, mode 4); any other argument the ophelia (1, 3).</summary>
    public void SetModeByName(string name)
    {
        if (name == "expMode") { ExpMode = ExpPeachy; Mode = 4; }
        else { ExpMode = ExpOphelia; Mode = 3; }
    }
    /// <summary>CItemEnchantLimitTable::CanEnchant (@0x14058df90): <see cref="ItemOptionTables.CanEnchant"/> in the game; default none.</summary>
    public Func<Item, bool> CanEnchantItem { get; set; } = _ => false;
    /// <summary>CItem::FUN_140527030, <see cref="ItemOptionReader.IsDamaged(EquipItem, UiModel)"/> in the game; default none.</summary>
    public Func<Item, bool> IsDamaged { get; set; } = _ => false;
    /// <summary>The dialog is open (FUN_141924630, not closed): a result body is then kept in <see cref="Shown"/> and the
    /// inventory item stays until <see cref="Restore"/>.</summary>
    public bool IsOpen { get; set; }
    /// <summary>The clone the open dialog shows (UpdateItemFromPacket's m_item); null when none.</summary>
    public EquipItem Shown { get; private set; }
    /// <summary>PC::CanUseItem of FUN_1419c9260: the own player may use the ingredient; default true.</summary>
    public Func<Item, bool> CanUseItem { get; set; } = _ => true;
    /// <summary>GetOriginOrItemId of FUN_1419c9260; default the item id. STILL-OPEN: the origin id is not in the item data.</summary>
    public Func<Item, int> OriginOrItemId { get; set; } = i => i.ItemId;
    /// <summary>CItem::HasStringTag (@0x1405277E0) -> CItemData::HasStringTag (@0x14053c6b0, itemdata.cpp:535): the item data's
    /// stringTag attribute (&lt;basic stringTag&gt;, CItemData Load itemdata.cpp:338) read through CItemDataTable::GetTagByName
    /// (itemdatatable.cpp:578) equals the key. The keys FUN_1419c93a0 asks for, 0xcb..0xd0 (203..208), are the AddItemTag names
    /// EnchantJockerItemNormal..Epic (itemdatatable.cpp:1446-1451); see <see cref="ItemTags"/>.</summary>
    public Func<Item, int, bool> HasStringTag { get; set; } = (item, key) => item?.Data != null && ItemTags.ByName(item.Data.StringTag) == key;
    public Func<long, Item> Find { get; set; } = _ => null;
    /// <summary>g_143ab2a90.FindItemByUid: the inventory only (no worn equips); the protectors are looked up here. Unset, it is
    /// <see cref="Find"/>.</summary>
    public Func<long, Item> FindInInventory { get; set; }
    /// <summary>A protector uid found in the inventory now (<see cref="FindInInventory"/>), null for 0 or none.</summary>
    public Item FindProtector(long uid) => uid == 0 ? null : (FindInInventory ?? Find)(uid);
    public Action<IOutPacket> Send { get; set; }
    /// <summary>The talk the dialog opened from: (FUN_141b213c0, a talk without an npc; GetTalkNpcId), and the client constant m_69a0.
    /// A talk without an npc sends mode 6 with the npc, a field npc's talk (or none) mode 4.</summary>
    public Func<(bool WithoutNpc, int NpcId)> Talk { get; set; } = () => (false, 0);
    public int TalkConstant { get; set; }
    /// <summary>The peachy path's binding box test (feature 0x87 and the item not owned by my character); default none.</summary>
    public Func<Item, bool> NeedsBindingBox { get; set; } = _ => false;
    public Action<EquipItem> StoreItem { get; set; }

    // The model (members at +0x1a0..+0x318 of the dialog).
    public long SelectedUid { get; private set; }
    /// <summary>m_state: 0 idle, 1 success, 2 failure.</summary>
    public int State { get; private set; }
    public bool IsGms2 { get; set; }
    public IReadOnlyList<EnchantIngredient> Ingredients { get; private set; } = Array.Empty<EnchantIngredient>();
    public IReadOnlyDictionary<int, int> Options { get; private set; } = new Dictionary<int, int>();
    /// <summary>GMS2 only: each option's BasicOption.Rate from Info (mode 5) or Success (mode 10).</summary>
    public IReadOnlyDictionary<int, float> OptionRates { get; private set; } = new Dictionary<int, float>();
    public EnchantRates Rates { get; private set; }
    /// <summary>m_210 / m_220: the protector and super protector uids of the info packet (id0, id1), kept only when the
    /// inventory held them then (OnEnchantInfoPacket, uiitemenchantdialog.cpp:982-991); 0 otherwise.</summary>
    public long Protector0 { get; private set; }
    public long Protector1 { get; private set; }
    /// <summary>m_208 / m_218: those items' ids, 0 with no uid.</summary>
    public int ProtectorId0 { get; private set; }
    public int ProtectorId1 { get; private set; }
    public byte FailStackMode { get; private set; }
    public int FailStack { get; private set; }
    public int FailStackCount { get; private set; }
    public IReadOnlyList<long> FailStackUids { get; private set; } = Array.Empty<long>();
    public int ResultItemId { get; private set; }
    public short ResultRank { get; private set; }
    public int ResultCount { get; private set; }
    /// <summary>The failure type of the last mode 11 packet (FUN_1419c2e30 reads it for failDesc); 0 after a success.</summary>
    public int FailType { get; private set; }
    /// <summary>m_2b0 of the info packet.</summary>
    public int InfoFlags { get; private set; }
    bool infoRead;
    long refundUid, refundSent;

    /// <summary>The dialog must close (an info packet for another mode): FUN_..vfunc_67 and SendNpcTalkMode0.</summary>
    public event Action CloseRequested;
    /// <summary>A notice id (mode 12) with its argument; the refund notice is <see cref="RefundOkKey"/> (id 0, arg 0).</summary>
    public event Action<int, int> Notice;
    /// <summary>The same with no window up (the hud sets it): OnItemEnchant shows modes 9 and 12 itself, before and without
    /// asking for the window (scenestategame.cpp:6178-6204).</summary>
    public Action<int, int> NoticeWithoutWindow;
    void ShowNotice(int id, int arg) => (Notice ?? NoticeWithoutWindow)?.Invoke(id, arg);
    /// <summary>The slot reset (initEnchantSlot): the selected item cannot be enchanted.</summary>
    public event Action SlotReset;
    /// <summary>The model changed (UpdateEnchantInfo / UpdateEnchantIngredient / ingredient counts).</summary>
    public event Action Changed;
    /// <summary>setEnchantResult: success, uid, the level before and now (the movie plays its result animation).</summary>
    public event Action<bool, long, int, int> Result;
    /// <summary>The failure reward page (FUN_1419c90b0): item id, count, meso.</summary>
    public event Action<int, int, long> Reward;

    /// <summary>Every applied message, after the model changed: the dialog redraws the part that message feeds.</summary>
    public event Action<ItemEnchantMessage> Applied;
    /// <summary>The charge before the last <see cref="ItemEnchantMessage.ChargeChanged"/> (FUN_1419c3950's oldLevel).</summary>
    public int PrevCharge { get; private set; }

    void Out(IOutPacket p) => Send?.Invoke(p);

    // ---- the answer that is still out --------------------------------------------------------------------------------
    // The client's movie only locks its button for about 20 frames, so a second click on a slow line is a second enchant. Here
    // nothing that costs, and nothing that changes what an enchant would cost, is sent before the last request is answered.
    // A server may refuse a request without a word, so after a while it is asked something behind it. For a choice that is the time:
    // no money hangs on it. The server may answer that ahead of what still waits for its map, though, so behind a material or an
    // enchant the charge count goes out once more as it is: it waits in the same line, changes nothing, and is answered with the list
    // and the chance as the server has them.

    /// <summary>How long an answer may take before the server is asked whether it has passed the request, in ms.</summary>
    public const int AnswerMs = 1000;
    /// <summary>The time between the server's sign and the end of the wait: what came before the sign is still taken in, in ms.</summary>
    public const int SettleMs = 250;
    /// <summary>A sign that does not come (a lost line) is asked for again, in ms.</summary>
    public const int SignMs = 10000;
    /// <summary>A server that says nothing at all to a material or an enchant: only then the window is given back without a sign, in ms.</summary>
    public const int LostMs = 60000;

    /// <summary>The time in ms the waits are measured by.</summary>
    public Func<long> Clock { get; set; } = () => Environment.TickCount64;
    /// <summary>Asks the server for a sign of life behind everything sent so far; the result tells whether it has come. Null: a wait ends
    /// with an answer only.</summary>
    public Func<Func<bool>> AskSign { get; set; }

    EnchantWait waits;
    long waitUid, askedAt, signAt;
    int answersOut;      // of the materials and of the charge count asked behind them: each gets its own answer, in order
    bool counted;        // the charge count is asked behind what is out
    Func<bool> sign;

    /// <summary>What is out now.</summary>
    public EnchantWait Waits { get { CheckSign(); return waits; } }

    void Wait(EnchantWait what, long uid)
    {
        if (what == EnchantWait.Material) answersOut++;
        waits = what; waitUid = uid; askedAt = Clock(); sign = null; signAt = -1; counted = false;
    }
    void EndWait() { waits = EnchantWait.None; waitUid = 0; sign = null; signAt = -1; counted = false; }

    void CheckSign()
    {
        if (waits == EnchantWait.None || AskSign == null) return;
        long now = Clock();
        if (waits != EnchantWait.Select) { CheckCount(now); return; }
        if (sign == null)
        {
            if (now - askedAt < AnswerMs) return;
            sign = AskSign();
            askedAt = now;
        }
        else if (signAt >= 0) { if (now - signAt >= SettleMs) EndWait(); }
        else if (sign()) signAt = now;
        else if (now - askedAt >= SignMs) sign = null;
    }

    void CheckCount(long now)
    {
        if (!counted)
        {
            if (now - askedAt < AnswerMs) return;
            counted = true; askedAt = now; answersOut++;
            Out(new ItemEnchantFailStackRequest(FailStack));
        }
        // its answer is here and the enchant's, or one of the materials', is not
        else if (signAt >= 0 ? now - signAt >= SettleMs : now - askedAt >= LostMs) { EndWait(); answersOut = 0; }
    }

    /// <summary>An answer has come: the wait it ends.</summary>
    void Answered(ItemEnchantMessage m)
    {
        if (m is ItemEnchantMessage.Info) answersOut = 0;     // the item is staged anew: whatever was asked before is answered or refused
        if (m is ItemEnchantMessage.FailStackInfo or ItemEnchantMessage.FailStackList || m is ItemEnchantMessage.Error && waits == EnchantWait.Material)
        {
            if (answersOut > 0) answersOut--;
            if (counted) signAt = Clock();
            if (waits == EnchantWait.Material && answersOut == 0) EndWait();
            return;
        }
        switch (m)
        {
            // the item again in answer to an enchant: it is another level by now, and nothing was tried or paid
            case ItemEnchantMessage.Info x when waits == EnchantWait.Material || waits != EnchantWait.None && (waitUid == 0 || waitUid == x.Uid):
            case ItemEnchantMessage.Refunded when waits == EnchantWait.Select:
            case ItemEnchantMessage.Success or ItemEnchantMessage.Failure or ItemEnchantMessage.ChargeChanged when waits == EnchantWait.Enchant:
            case ItemEnchantMessage.Error:
                EndWait();
                break;
        }
    }

    /// <summary>vfunc_85(type) (@0x1419bfca0): the NpcTalk step report.</summary>
    public void Step(short type)
    {
        var (withoutNpc, npc) = Talk();
        Out(new ItemEnchantStepRequest(withoutNpc, npc, TalkConstant, type));
    }

    /// <summary>onRetry (@0x1419c11e0): the result is dropped (FUN_1419c77a0) and step 4 reported.</summary>
    public void Retry() => Step(4);

    /// <summary>onComplete (@0x1419c10e0): step 3, then RestoreItem. Returns the result <see cref="State"/> the caller plays the
    /// sound for, and clears it: the client keeps m_state until the next info packet (ResetState), so a second onComplete
    /// there would play the result again; here a repeat finds 0 and plays nothing.</summary>
    public int Complete()
    {
        int state = State;
        State = 0;
        Ended = true;
        Step(3);
        Restore();
        return state;
    }

    /// <summary>The result was seen to its end: what was paid is spent, and the item has to be chosen once more before the next enchant.</summary>
    public bool Ended { get; private set; }

    /// <summary>A request sent: step 2, and the last result's state cleared (the ophelia send's m_state = 0,
    /// uiitemenchantdialog.cpp:702, on every send path) so no result is played twice.</summary>
    void Sent(long uid)
    {
        Wait(EnchantWait.Enchant, uid);
        Step(2);
        State = 0;
    }

    /// <summary>FUN_141902660: a charge of an older version asks the refund first.</summary>
    static bool NeedsRefund(Item i) => i.Record != null && NeedsRefund(i.Record);

    /// <summary>FUN_141902660 (uicommon.cpp:2009) on an item record: its enchant info NeedsChargeVersionUpdate.</summary>
    public static bool NeedsRefund(Ms2.Net.Packets.EquipItem r) => r.Enchant is { } e && e.Version != ChargeVersion && e.Charge != 0;

    /// <summary>OnLoadComplete: mode 0.</summary>
    public void Load() { EndWait(); answersOut = 0; Out(new ItemEnchantLoadRequest()); }

    /// <summary>The item asked for whose info is not here yet, 0 for none.</summary>
    public long AskedFor => waits == EnchantWait.Select ? waitUid : 0;

    /// <summary>The chosen item is gone: nothing is chosen any more.</summary>
    public void Drop() => Reset();

    /// <summary>OnSelectItem (@0x1419c0d40).</summary>
    public EnchantStep Select(long uid)
    {
        if (Waits == EnchantWait.Enchant) return EnchantStep.Waiting;
        var item = Find(uid);
        if (item == null) return EnchantStep.NoItem;
        if (NeedsRefund(item)) { refundUid = uid; return EnchantStep.AskRefund; }
        if (item.Record?.Enchant == null) return EnchantStep.NoItem;
        EnchantStep r;
        if (CanEnchantItem(item) && !IsDamaged(item)) { Out(new ItemEnchantSelectRequest(ExpMode, item.Uid)); Wait(EnchantWait.Select, item.Uid); r = EnchantStep.Sent; }
        else { SlotReset?.Invoke(); r = EnchantStep.Reset; }
        var (withoutNpc, npc) = Talk();
        Out(new ItemEnchantTalkRequest(withoutNpc, npc, TalkConstant, item.Uid));
        return r;
    }

    /// <summary>The refund box's Yes (SendRequestItemEnchant, uicommon.cpp:1993).</summary>
    public void ConfirmRefund()
    {
        if (refundUid != 0 && Waits == EnchantWait.None) { Out(new ItemEnchantRefundRequest(refundUid)); Wait(EnchantWait.Select, 0); refundSent = refundUid; }
        refundUid = 0;
    }

    /// <summary>FUN_1419c1d60: the answer is for this mode and a result item is set.</summary>
    public bool Ready => infoRead && ResultItemId != 0;

    /// <summary>FUN_1419c9260 (@0x1419c9260): the player may use the item, it is not locked (CItem::FUN_140528e20; gems too, as
    /// CanUseItem's lock test), not the selected item, and either the result's id and rank or the tag material
    /// (FUN_1419c93a0: the base item's rank 1..6 picks the tag 0xcb..0xd0, a stack of exactly 1).</summary>
    public bool IsIngredientCandidate(Item item, long now) =>
        item != null && CanUseItem(item) && ItemTradeRules.NotLocked(item, now, out _) && item.Uid != SelectedUid
        && ((OriginOrItemId(item) == ResultItemId && item.Rarity == ResultRank) || IsTagMaterial(Find(SelectedUid), item));

    /// <summary>FUN_1419c93a0 (@0x1419c93a0).</summary>
    bool IsTagMaterial(Item baseItem, Item other)
    {
        if (baseItem == null) return false;
        int flag = baseItem.Rarity >= 1 && baseItem.Rarity <= 6 ? 0xcb + baseItem.Rarity - 1 : 0;   // the switch's default leaves flag 0, and HasStringTag(0) holds for an untagged item
        return HasStringTag(other, flag) && other.Count == 1;
    }

    /// <summary>
    /// CItem::FUN_140528f90 (@0x140528f90, item.cpp:2363) and CItemEnchantUtil (itemenchantutil.cpp:25-60): the peachy
    /// charge divisor for the item's next enchant level (level + 1, 1..15). Charge 0 uses table 3 (m_rates38); non-zero
    /// charge uses version 0 -> GetEnchantRate (m_rates20 for KR / m_rates8 otherwise), version 1 -> m_rates38.
    /// </summary>
    static readonly int[] RatesNonKr = { 0, 10000, 10000, 10000, 5000, 5000, 5000, 2500, 2500, 2500, 2000, 1000, 250, 250, 200, 100 };
    static readonly int[] RatesKr =    { 0, 10000, 10000, 10000, 5000, 5000, 5000, 2500, 2500, 2500, 2000, 2000, 1000, 500, 200, 100 };
    static readonly int[] RatesV1 =    { 0, 10000, 10000, 10000, 5000, 5000, 5000, 2500, 2500, 2500, 2000, 3334, 2000, 2000, 1250, 1250 };

    public static int ExpDivisor(Item item, bool isKms = true)
    {
        var e = item?.Record?.Enchant;
        if (e == null) return 0;
        int next = e.Level + 1;
        if (next < 1 || next > 15) return 0;
        if (e.Charge == 0) return RatesV1[next];
        return e.Version switch
        {
            0 => (isKms ? RatesKr : RatesNonKr)[next],
            1 => RatesV1[next],
            _ => 0,
        };
    }

    /// <summary>
    /// UIItemEnchantDialog::FUN_1419c89b0 (@0x1419c89b0, uiitemenchantdialog.cpp:1877) and IsItemOwnedByMyPC (:1900):
    /// Peachy binding confirm box predicate (feature 0x87, required level >= EnchantItemBindingRequireLevel, every ingredient
    /// held with at least one tag-99 ingredient, and item not owned by my character).
    /// </summary>
    public bool NeedsPeachyBindingBox(Item item, bool feature87, int requireLevel, Func<int, int> countByTag, long myCharId)
    {
        if (!feature87 || item?.Data == null) return false;
        if (item.Data.LevelLimit < requireLevel) return false;
        bool hasCurrency = false;
        foreach (var ing in Ingredients)
        {
            int tag = ItemTags.FromWire(ing.Tag, IsGms2);
            if (countByTag(tag) < ing.Count) return false;
            if (tag == 99) hasCurrency = true;
        }
        if (!hasCurrency) return false;
        var tr = item.Record?.Transfer;
        long owner = tr != null && tr.HasBinding ? tr.BindingId : 0;
        return owner == 0 || owner != myCharId;
    }

    /// <summary>FUN_1419c9630 (@0x1419c9630, uiitemenchantdialog.cpp:2026): an equip ingredient's slot weight (2 for a tag
    /// material on a 2H subtype 0x1f/0x22 per CItemData::FUN_14053d510, itemdata.cpp:925; else 1; 0 for null).</summary>
    public int IngredientWeight(Item baseItem, Item other)
    {
        if (other == null) return 0;
        if (baseItem?.Data == null || baseItem.Data.EquipSubtype is not (0x1f or 0x22)) return 1;
        return IsTagMaterial(baseItem, other) ? 2 : 1;
    }

    /// <summary>GetFailStackCount (@0x1419c9530, uiitemenchantdialog.cpp:2015): total weight of staged equip ingredients.</summary>
    public int CurrentIngredientWeight(Item baseItem)
    {
        if (baseItem?.Data == null) return 0;
        int total = 0;
        foreach (long uid in FailStackUids) total += IngredientWeight(baseItem, Find(uid));
        return total;
    }

    /// <summary>FUN_1419c9490 (@0x1419c9490, uiitemenchantdialog.cpp:2001): Peachy mode only; true when staging
    /// <paramref name="other"/> pushes the total ingredient weight strictly past <see cref="ResultCount"/>.</summary>
    public bool IsOverEnchantedIngredient(Item baseItem, Item other)
    {
        if (ExpMode != ExpPeachy || !Ready) return false;
        int have = CurrentIngredientWeight(baseItem);
        return have < ResultCount && have + IngredientWeight(baseItem, other) > ResultCount;
    }

    /// <summary>OnSelectEquipIngredient (@0x1419c1220, uiitemenchantdialog.cpp:787) and FUN_1419c16c0 (:835): checks
    /// over-enchanted ingredient (FUN_1419c9490) first, then an enchanted ingredient (EnchantLevel &gt; 0), else sends mode 2.</summary>
    public EnchantStep SelectIngredient(long uid, byte flag)
    {
        if (!Ready) return EnchantStep.NotReady;
        if (Waits is EnchantWait.Select or EnchantWait.Enchant || waits == EnchantWait.Material && waitUid == uid) return EnchantStep.Waiting;
        var held = Find(SelectedUid);
        var item = Find(uid);
        if (held == null || item == null) return EnchantStep.NoItem;
        if (flag != 0 && IsOverEnchantedIngredient(held, item))
        {
            pendingOverIngredient = uid;
            return EnchantStep.AskOverEnchantedIngredient;
        }
        return SelectIngredientAfterOverCheck(uid, flag);
    }

    EnchantStep SelectIngredientAfterOverCheck(long uid, byte flag)
    {
        var item = Find(uid);
        if (item == null) return EnchantStep.NoItem;
        if (flag != 0 && item.EnchantLevel > 0) { pendingIngredient = uid; return EnchantStep.AskEnchantedIngredient; }
        return SendIngredient(uid, flag);
    }

    EnchantStep SendIngredient(long uid, byte flag)
    {
        if (Waits is EnchantWait.Select or EnchantWait.Enchant) return EnchantStep.Waiting;
        Out(new ItemEnchantIngredientRequest(uid, flag));
        Wait(EnchantWait.Material, uid);
        return EnchantStep.Sent;
    }

    long pendingOverIngredient;
    long pendingIngredient;
    /// <summary>OnConfirmOverEnchantedItemMsgBox: Yes continues to FUN_1419c16c0(uid, 1).</summary>
    public EnchantStep ConfirmOverEnchantedIngredient()
    {
        long uid = pendingOverIngredient;
        pendingOverIngredient = 0;
        return uid != 0 ? SelectIngredientAfterOverCheck(uid, 1) : EnchantStep.NoItem;
    }
    /// <summary>The enchanted ingredient box's Yes: mode 2 with flag 1.</summary>
    public void ConfirmEnchantedIngredient() { if (pendingIngredient != 0) SendIngredient(pendingIngredient, 1); pendingIngredient = 0; }

    /// <summary>OnClickFailStackUp / Down (@0x1419c15c0, @0x1419c1630): mode 3 with the stack +- 1, sent unconditionally; the
    /// movie bounds its buttons (STILL-OPEN, see the class note).</summary>
    public void ChangeFailStack(int delta)
    {
        if (Waits != EnchantWait.None) return;
        Out(new ItemEnchantFailStackRequest(FailStack + delta));
        Wait(EnchantWait.Material, 0);
    }

    /// <summary>onEnchant (@0x1419c0440): the item must exist and need no refund; the peachy path sends mode 6 (after its binding
    /// box); the ophelia path with a protection rate asks which protector, without one sends mode 4 with none.</summary>
    public EnchantStep Enchant()
    {
        if (Waits != EnchantWait.None) return EnchantStep.Waiting;
        var item = Find(SelectedUid);
        if (item == null) return EnchantStep.NoItem;
        if (NeedsRefund(item)) { refundUid = item.Uid; return EnchantStep.AskRefund; }
        if (ExpMode == ExpPeachy)
        {
            if (NeedsBindingBox(item)) return EnchantStep.AskBindingCharacter;
            Out(new ItemEnchantExpRequest(item.Uid));
            Sent(item.Uid);
            return EnchantStep.Sent;
        }
        if (!(MathF.Abs(Rates.Protect) < 1e-6f)) return EnchantStep.AskProtector;   // !IsNearlyEqual(m_230, 0) (commonutil.cpp:668)
        return ConfirmProtector(0);
    }

    /// <summary><see cref="Enchant"/> would send at once, without any of its questions.</summary>
    internal bool SendsUnasked => Waits == EnchantWait.None && Find(SelectedUid) is { } item && !NeedsRefund(item)
        && (ExpMode == ExpPeachy ? !NeedsBindingBox(item) : MathF.Abs(Rates.Protect) < 1e-6f && !(item.Record?.Enchant?.Charge > 0));

    /// <summary>The binding box's Yes: mode 6 (SendRequestItemEnchantMode6 @0x1419c0c70 sends only for an existing item).</summary>
    public void ConfirmBinding() { if (Waits == EnchantWait.None && Find(SelectedUid) != null) { Out(new ItemEnchantExpRequest(SelectedUid)); Sent(SelectedUid); } }

    long paybackProtector;
    /// <summary>FUN_1419c7a30(uid, v) (@0x1419c7a30): no item, nothing; a charge above 0 asks the payback box first
    /// (<see cref="ConfirmPayback"/>), else mode 4 (v 1 uses the first protector, 2 the second, 0 none).</summary>
    public EnchantStep ConfirmProtector(int v)
    {
        if (Waits != EnchantWait.None) return EnchantStep.Waiting;
        var item = Find(SelectedUid);
        if (item == null) return EnchantStep.NoItem;
        paybackProtector = v == 1 ? Protector0 : v == 2 ? Protector1 : 0;
        if (item.Record?.Enchant?.Charge > 0) return EnchantStep.AskPayback;
        Out(new ItemEnchantRequest(item.Uid, paybackProtector));
        Sent(item.Uid);
        return EnchantStep.Sent;
    }

    /// <summary>The payback box's Yes (OnConfirmEnchantMode4MsgBox): SendRequestItemEnchantMode4 (@0x1419c7ce0).</summary>
    public void ConfirmPayback()
    {
        if (Waits == EnchantWait.None && Find(SelectedUid) is { } item) { Out(new ItemEnchantRequest(item.Uid, paybackProtector)); Sent(item.Uid); }
    }

    /// <summary>OnItemEnchant's modes (scenestategame.cpp:6101).</summary>
    public void Apply(ItemEnchantMessage m)
    {
        Answered(m);
        // the count asked behind an enchant that was only slow: the result is on show, and these are the next try's numbers
        if (m is ItemEnchantMessage.FailStackInfo && (State != 0 || Ended)) return;
        Dispatch(m);
        Applied?.Invoke(m);
    }

    void Dispatch(ItemEnchantMessage m)
    {
        switch (m)
        {
            case ItemEnchantMessage.Info x:
                Reset();
                if (x.ExpMode != ExpMode) { CloseRequested?.Invoke(); return; }
                SelectedUid = x.Uid; Ingredients = x.Ingredients; Options = x.Options; OptionRates = x.OptionRates ?? new Dictionary<int, float>(); Rates = x.Rates; InfoFlags = x.InfoFlags;
                if (FindProtector(x.Protector0) is { } p0) { ProtectorId0 = p0.ItemId; Protector0 = x.Protector0; }
                if (FindProtector(x.Protector1) is { } p1) { ProtectorId1 = p1.ItemId; Protector1 = x.Protector1; }
                FailStackMode = x.FailStackMode;
                ResultItemId = x.ResultItemId; ResultRank = x.ResultRank; ResultCount = x.ResultCount;
                infoRead = true; Changed?.Invoke();
                break;
            case ItemEnchantMessage.ChargeChanged x:
                if (Find(x.Uid)?.Record?.Enchant is not { } e) break;
                FailStackUids = Array.Empty<long>(); FailStackCount = 0;
                PrevCharge = e.Charge;
                e.Charge = x.Charge;
                Changed?.Invoke();
                break;
            case ItemEnchantMessage.FailStackInfo x:
                FailStack = x.FailStack; FailStackCount = x.FailStackCount; FailStackUids = x.Uids; Rates = x.Rates; Changed?.Invoke();
                break;
            case ItemEnchantMessage.FailStackList x:
                FailStackCount = x.FailStackCount; FailStackUids = x.Uids; Changed?.Invoke();
                break;
            case ItemEnchantMessage.Refunded:
                ShowNotice(0, 0);
                // the client asks for the item shown (m_selectedUid), which is another one, or none, when the refund was asked at a choice
                if (IsOpen && (refundSent != 0 ? refundSent : SelectedUid) is var back && back != 0) { Out(new ItemEnchantSelectRequest(ExpMode, back)); Wait(EnchantWait.Select, back); }
                refundSent = 0;
                break;
            case ItemEnchantMessage.Success x:
                if (x.Item == null) return;
                {
                    int prev = Find(x.Uid)?.EnchantLevel ?? 0;
                    Keep(x.Item);
                    Options = x.Options; OptionRates = x.OptionRates ?? new Dictionary<int, float>(); State = 1; FailType = 0;
                    Result?.Invoke(true, x.Uid, prev, x.Item.Enchant?.Level ?? prev);
                }
                break;
            case ItemEnchantMessage.Failure x:
                if (x.Item == null) return;
                {
                    int prev = Find(x.Uid)?.EnchantLevel ?? 0;
                    Keep(x.Item);
                    State = 2; FailType = x.FailType;
                    Result?.Invoke(false, x.Uid, prev, x.Item.Enchant?.Level ?? prev);
                    if (x.B > 0 || x.C != 0) Reward?.Invoke(x.A, x.B, x.C);
                }
                break;
            case ItemEnchantMessage.Error x:
                if (x.Code == 1) ShowNotice(Notice1, 0);
                else if (x.Code == 2) ShowNotice(Notice2, 0);
                else if (x.Code == 3) ShowNotice(Notice3, 0);
                else ShowNotice(NoticeOther, x.Code);
                break;
            case ItemEnchantMessage.ItemUpdate x:
                if (x.Item != null) Keep(x.Item);
                Changed?.Invoke();
                break;
            case ItemEnchantMessage.IngredientCounts:
                Changed?.Invoke();
                break;
        }
    }

    /// <summary>UpdateItemFromPacket (@0x1419c37f0): open, the body goes to the shown clone and the inventory item stays;
    /// closed, it replaces the inventory item.</summary>
    void Keep(EquipItem body)
    {
        if (IsOpen) Shown = body; else StoreItem?.Invoke(body);
    }

    /// <summary>RestoreItem (@0x1419c4050), on the dialog's completion or close: the clone replaces the inventory item.</summary>
    public void Restore()
    {
        if (Shown != null) StoreItem?.Invoke(Shown);
        Shown = null;
    }

    /// <summary>Clears cached enchant selection and state, the open dialog included, without sending a packet (the session's or the
    /// character's leave): an <see cref="IsOpen"/> left on would keep the next results from the inventory.</summary>
    public void Clear() { IsOpen = false; Shown = null; EndWait(); answersOut = 0; Reset(); }

    void Reset()
    {
        SelectedUid = 0; State = 0; Ended = false; infoRead = false; Ingredients = Array.Empty<EnchantIngredient>();
        Options = new Dictionary<int, int>(); OptionRates = new Dictionary<int, float>(); Rates = default; Protector0 = Protector1 = 0; ProtectorId0 = ProtectorId1 = 0; FailStack = 0; FailStackCount = 0;
        FailStackUids = Array.Empty<long>(); ResultItemId = 0; ResultRank = 0; ResultCount = 0;
    }
}

/// <summary>
/// Tracks active GameEventSaleEnchant (CGameRule::GetSaleEnchantRate @0x140478b60, gamerule.cpp:1180) and
/// GameEventEnchantRate (CGameRule::FUN_14047e370 @0x14047e370, gamerule.cpp:2544) events for UIItemEnchantDialog.
/// </summary>
public sealed class ItemEnchantEvents
{
    readonly Dictionary<int, int> sales = new();
    readonly Dictionary<int, (int Level, int Rate)> rates = new();

    public void Clear() { sales.Clear(); rates.Clear(); }

    public void Apply(GameEventMessage m)
    {
        if (m == null) return;
        if (m.Kind == 2)
        {
            foreach (int id in m.RemovedIds) { sales.Remove(id); rates.Remove(id); }
            return;
        }
        if (m.Kind == 0) Clear();
        foreach (var ctx in m.EventContexts)
        {
            if (ctx is SaleEnchantEvent se) sales[se.Id] = se.Rate;
            else if (ctx is EnchantRateEvent er) rates[er.Id] = (er.Level, er.Rate);
        }
    }

    /// <summary>CGameRule::GetSaleEnchantRate (@0x140478b60): max active SaleEnchant rate (0 when none).</summary>
    public uint SaleEnchantRate()
    {
        uint max = 0;
        foreach (int r in sales.Values) if (r > 0 && (uint)r > max) max = (uint)r;
        return max;
    }

    /// <summary>CGameRule::FUN_14047e370 (@0x14047e370, gamerule.cpp:2544): max active EnchantRate bonus for target enchant level.</summary>
    public uint EnchantRateForLevel(int level)
    {
        uint max = 0;
        foreach (var (lvl, rate) in rates.Values)
            if (lvl == level && rate > 0 && (uint)rate > max) max = (uint)rate;
        return max;
    }
}
