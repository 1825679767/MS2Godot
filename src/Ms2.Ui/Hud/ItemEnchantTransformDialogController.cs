using System.Globalization;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The enchant transform window, UIItemEnchantTransformDialog (uiitemenchanttransformdialog.cpp, type name
/// "ItemEnchantTransformDialog", movie uiitemenchanttransformdialog). The target list holds the gear-tab items that
/// <see cref="ItemEnchantTransformTable.CanTransform"/> accepts; a pick ("OnSelectTargetItem" index) shows the item, the row's
/// fee and its output items, "OnSubmitTransform" sends TransferEnchant with the item's uid once the fee is held, and the
/// server's empty TransferEnchant (0x104) turns the submit into the retry ("OnSubmitRetry"), which starts over. Content 0x54
/// shut down (<see cref="Shutdown"/>, the session's CContentShutdown) shows the notice 0x2f7 instead.
/// </summary>
public sealed class ItemEnchantTransformDialogController : UiController
{
    public override string Movie => "uiitemenchanttransformdialog";
    /// <summary>The ctor's m_2c = 0xc.</summary>
    public override int LoadLayer => CommonDepth.Scene;
    /// <summary>Unused: the movie's document class (uiitemenchanttransformdialog) adds no public method of its own; the board
    /// (m_board) carries selectItem / onTransformResult / onRetry. See <see cref="FindEntity"/>.</summary>
    protected override string EntityMethod => "";
    /// <summary>The ctor (@0x140c3cc10, uiitemenchanttransformdialog.cpp:97) has no SetTweenEnabled: no startOpen / startClose
    /// (the movie has no startOpen), the close unloads at once.</summary>
    protected override bool TweenEnabled => false;
    const string EntityClass = "uiitemenchanttransformdialog";

    /// <summary>The movie's entity is found by its document class.</summary>
    public override AsObject FindEntity()
    {
        static bool Is(AsClass k) { for (; k != null; k = k.Super) if (k.Name == EntityClass) return true; return false; }
        static Ms2.Avm2.Flash.AsDisplayObject Walk(Ms2.Avm2.Flash.AsDisplayObject o)
        {
            if (Is(o.Class)) return o;
            if (o is Ms2.Avm2.Flash.AsContainer c) foreach (var k in c.Children) if (Walk(k) is { } r) return r;
            return null;
        }
        return Host.Player.Root == null ? null : Walk(Host.Player.Root);
    }
    public override string TypeName => Name;

    /// <summary>GetTypeName (@0x140c3cfa0).</summary>
    public const string Name = "ItemEnchantTransformDialog";
    /// <summary>vfunc_48 (@0x140c3f0e0).</summary>
    public const int UiId = 0x4e6e;
    /// <summary>The ctor's bag names: "{type}.Target", "{type}.Select", "{type}.Output".</summary>
    public const string TargetBag = Name + ".Target", SelectSlot = Name + ".Select", OutputBag = Name + ".Output";
    /// <summary>The slots' icon type and flags (CreateItemSlotBag / CreateItemInfoSlot 0x415, 8; the outputs 0x415, 0x800).</summary>
    public const int IconType = 0x415, Flags = 8, OutputFlags = 0x800;
    /// <summary>The system messages of OnSubmitTransform: the content shut down, and too few mesos.</summary>
    public const int ShutdownNotice = 0x2f7, LackMesoNotice = 0x34;
    /// <summary>CContentShutdown content id that OnSubmitTransform asks.</summary>
    public const int ShutdownContent = 0x54;

    /// <summary>FindTalkCinematic(0x4e40)->GetLowerCutGlobalY and GetIllustGlobalX (vfunc_43): -1 without the talk window.</summary>
    public Func<int> LowerCutGlobalY = () => -1, IllustGlobalX = () => -1;
    public Action<IOutPacket> Send = _ => { };
    /// <summary>GetItemUidsInCategory(0) with FindItemByUid: the gear tab's items.</summary>
    public Func<IEnumerable<Item>> GearItems = () => Array.Empty<Item>();
    /// <summary>GetServerTime: the unlock time test of CanTransform (server seconds).</summary>
    public Func<long> Now = () => 0;
    /// <summary>DAT_143ab2898: the held meso.</summary>
    public Func<long> Money = () => 0;
    /// <summary>CContentShutdown::Get(0x54).</summary>
    public Func<bool> Shutdown = () => false;
    public Action<MessageBoxData> ShowData = d => MessageBoxQueue.Show(d);
    /// <summary>FUN_141275260(id, 1, 1): the system notice of the common string.</summary>
    public event Action<string> NoticeText;

    readonly List<Item> targets = new();                // m_targets
    readonly List<Item> outputs = new();                // m_outputs
    readonly List<string> targetSlots = new();
    readonly List<string> outputNames = new();          // m_outputNames
    bool closing;

    /// <summary>m_state: 0 nothing picked, 1 an item picked, 2 the result shown.</summary>
    public int State { get; private set; }
    /// <summary>m_selected.</summary>
    public Item Selected { get; private set; }
    /// <summary>The list's items (m_targets) and the picked row's made outputs (m_outputs).</summary>
    public IReadOnlyList<Item> Targets => targets;
    public IReadOnlyList<Item> Outputs => outputs;
    /// <summary>m_board.m_submit's label and enabled state.</summary>
    public string SubmitLabel { get; private set; }
    public bool SubmitEnabled { get; private set; }
    /// <summary>The last selectItem object's fee text.</summary>
    public string FeeText { get; private set; }

    string T(string key) => Model?.Tables.Common(key) ?? "";
    ItemEnchantTransformTable Table => Model.Tables.EnchantTransform;
    object Board => Host?.Entity == null ? null : Host.Child("m_board");
    ItemTooltip Tip => new(Model, 0);

    // ---- load / close -----------------------------------------------------------------------------------------------

    /// <summary>OnLoadComplete (@0x140c3d150): UIDialog's, state 0, then FUN_140c3d420.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        State = 0;
        Refresh();
        PickFirst();
    }

    /// <summary>The item the window is opened for from the phone bag: it is picked as soon as the window can take one, as a click on it
    /// in the window's own list would. 0 for none.</summary>
    public long FirstItem;

    /// <summary>Picks an item from outside the window, now or when it is ready for one.</summary>
    public void Pick(long uid) { FirstItem = uid; PickFirst(); }

    void PickFirst()
    {
        if (FirstItem == 0 || Board == null || closing) return;
        long uid = FirstItem;
        FirstItem = 0;
        OnSelectTargetItem(targets.FindIndex(i => i.Uid == uid));
    }

    /// <summary>vfunc_67 (@0x140c3d190): the target bag, the select slot and the output slots destroyed, the lists cleared, then
    /// UIDialog's close. The talk the button began is not ended here.</summary>
    public override void Close()
    {
        if (closing) return;
        closing = true;
        DestroyTargets();
        if (Model != null) Model.UnregisterItemSlot(SelectSlot);
        DestroyOutputs();
        Selected = null;
        outputs.Clear();
        targets.Clear();
        base.Close();
    }

    // ---- the list ---------------------------------------------------------------------------------------------------

    /// <summary>FUN_140c3d420 (@0x140c3d420): the targets again (FUN_140c3d5a0), then m_board.m_submit labelled
    /// s_item_enchant_transform_submit and disabled.</summary>
    void Refresh()
    {
        FillTargets();
        if (Board == null) return;
        SetSubmit(T("s_item_enchant_transform_submit"), false);
    }

    /// <summary>FUN_140c3d5a0 (@0x140c3d5a0): the gear tab's items that CanTransform passes as the target bag (0x415, 8); the
    /// m_targetItems.m_itemBag list unselected, cleaned up, given the bag id and redrawn, then m_targetItems redrawn.</summary>
    public void FillTargets()
    {
        if (Model == null || closing) return;
        targets.Clear();
        long now = Now();
        foreach (var i in GearItems()) if (i != null && Table.CanTransform(i, now)) targets.Add(i);
        DestroyTargets();
        for (int i = 0; i < targets.Count; i++)
        {
            string name = TargetBag + "." + i.ToString(CultureInfo.InvariantCulture);
            Model.ItemSlots[name] = new ItemInfoSlot(name, targets[i], i, IconType, Flags);
            targetSlots.Add(name);
        }
        if (Host?.Entity == null || Host.Child("m_targetItems") is not { } list) return;
        if (Host.Child("m_itemBag", list) is { } bag)
        {
            Host.Set(bag, "selectedIndex", -1);
            if (Host.Get(bag, "dataProvider") is { } dp && !Rt.IsNullish(dp)) Host.Invoke(dp, "cleanUp");   // FUN_1422dd1d0
            Host.Set(bag, "bagId", TargetBag);
            Host.Invoke(bag, "invalidate");                                                                  // vfunc_24(true)
            Host.Invoke(bag, "validateNow");
        }
        Host.Invoke(list, "invalidate");
        Host.Invoke(list, "validateNow");
    }

    void DestroyTargets()
    {
        if (Model != null) foreach (var n in targetSlots) Model.UnregisterItemSlot(n);
        targetSlots.Clear();
    }

    void DestroyOutputs()
    {
        if (Model != null) foreach (var n in outputNames) Model.UnregisterItemSlot(n);
        outputNames.Clear();
    }

    public override IEnumerable<string> GetBagSlotBindings(string bag) =>
        bag == TargetBag ? new List<string>(targetSlots) : Array.Empty<string>();

    public override IDictionary<string, object> GetSlotTooltip(string name)
    {
        if (name != null && Model.ItemSlots.TryGetValue(name, out var slot) && slot.Item != null
            && (targetSlots.Contains(name) || name == SelectSlot || outputNames.Contains(name)))
        {
            var tip = new ItemTooltip(Model, 0x20) { Localize = k => Host.Player.Translate?.Invoke(k) ?? k };
            return tip.Fill(slot.Item) ? tip.Data : new AsTooltip();
        }
        return base.GetSlotTooltip(name);
    }

    // ---- the callbacks ----------------------------------------------------------------------------------------------

    /// <summary>vfunc_28 (@0x140c3d290): UIDialog's first, then "OnSelectTargetItem" (its int argument, when there is one),
    /// "OnSubmitTransform" and "OnSubmitRetry"; each answered.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onselecttargetitem":
                if (args is { Length: > 0 }) OnSelectTargetItem((int)Rt.ToNumber(args[0]));
                return true;
            case "onsubmittransform": OnSubmitTransform(); return true;
            case "onsubmitretry": OnSubmitRetry(); return true;
        }
        return false;
    }

    /// <summary>
    /// OnSelectTargetItem (@0x140c3d960): state 0 or 1, an index in the list and an item CanTransform passes; an item of rarity
    /// 5 or more with a high roll (FUN_1409e4950) asks first in box 0x11 (its high-roll rows, a line break and
    /// s_item_enchant_transform_ask_high_sa_option_item, the item, buttons 0x475 / 0x476, the index appended), whose yes picks
    /// the index (FUN_140c3eda0) and whose no is the retry; else the index is picked at once.
    /// </summary>
    public void OnSelectTargetItem(int index)
    {
        if (State is not (0 or 1) || closing) return;
        if (index < 0 || index >= targets.Count) return;
        var item = targets[index];
        if (!Table.CanTransform(item, Now())) return;
        string highSa = Tip.RemakeHighRollText(item, out bool best);
        if (item.Rarity >= 5 && best)
        {
            var box = MessageBoxQueue.Create(0x11, highSa + "\n" + T("s_item_enchant_transform_ask_high_sa_option_item"), null, "");
            box.Callback = (b, d) =>
            {
                if (b == 0) SelectTargetItem(d.ArgInt(0, 0));
                else OnSubmitRetry();
                return true;
            };
            box.ItemUid = item.Uid;
            box.SetItemEntry(item, Tip.Name(item), 1, 0, -1, -1, 1, Model.Tables.Items.TextColor);
            box.SetButtonLabelIds(0x475, 0x476, 0);
            box.Append(index);
            ShowData(box);
            return;
        }
        SelectTargetItem(index);
    }

    /// <summary>
    /// SelectTargetItem (@0x140c3de50): the checks again and the item's row (none: nothing) and m_board; the item picked (state
    /// 1) on the select slot (0x415, 8); the object of its coloured name, the slot's binding and s_item_enchant_transform_fee of
    /// the row's needMeso; each output made at its id and rank with its count (one that is not an item is left out of
    /// m_outputs but still gets its slot "{type}.Output.{i}" (0x415, 0x800) and entry {binding, itemName}) as "outputItems";
    /// the submit enabled, then m_board's selectItem with the object.
    /// </summary>
    public void SelectTargetItem(int index)
    {
        if (State is not (0 or 1) || closing || Model == null) return;
        if (index < 0 || index >= targets.Count) return;
        var item = targets[index];
        if (!Table.CanTransform(item, Now())) return;
        if (Table.FindByItem(item) is not { } row) return;
        if (Board is not { } board) return;
        Selected = item;
        State = 1;
        Model.ItemSlots[SelectSlot] = new ItemInfoSlot(SelectSlot, Selected, 0, IconType, Flags);
        FeeText = ClientFormat.Format(T("s_item_enchant_transform_fee"), row.NeedMeso.ToString("N0", CultureInfo.InvariantCulture));   // FUN_1409404f0
        outputs.Clear();
        DestroyOutputs();
        var list = new List<object>();
        var table = Model.Tables.Items;
        for (int i = 0; i < row.Outputs.Count; i++)
        {
            var o = row.Outputs[i];
            var made = Item.Create(table, o.Id, o.Rank);                    // FUN_14052b130(id, rank, 0)
            if (made != null)
            {
                made.Count = (uint)o.Count;                                 // SetCount
                outputs.Add(made);
            }
            string name = OutputBag + "." + i.ToString(CultureInfo.InvariantCulture);
            Model.ItemSlots[name] = new ItemInfoSlot(name, made, 0, IconType, OutputFlags);
            outputNames.Add(name);
            list.Add(Host.Obj(("binding", name), ("itemName", made != null ? ColoredName(made) : "")));
        }
        var obj = Host.Obj(
            ("itemName", ColoredName(Selected)),
            ("binding", SelectSlot),
            ("transformFee", FeeText),
            ("outputItems", list));
        SetSubmit(null, true);
        Host.Invoke(board, "selectItem", obj);
    }

    /// <summary>
    /// OnSubmitTransform (@0x140c3e820): content 0x54 shut down shows notice 0x2f7 (and goes on); state 1 with a picked item and
    /// its row; fewer mesos than the row's needMeso shows notice 0x34; else TransferEnchant with the item's uid and the submit
    /// disabled.
    /// </summary>
    public void OnSubmitTransform()
    {
        if (closing || Model == null) return;
        if (Shutdown()) NoticeText?.Invoke(Model.Tables.Common(ShutdownNotice) ?? "");
        if (State != 1 || Selected == null) return;
        if (Table.FindByItem(Selected) is not { } row) return;
        if (Money() < row.NeedMeso) { NoticeText?.Invoke(Model.Tables.Common(LackMesoNotice) ?? ""); return; }
        Send(new TransferEnchantRequest(Selected.Uid));
        if (Board == null) return;
        SetSubmit(null, false);
    }

    /// <summary>OnSubmitRetry (@0x140c3ecb0): state 0, nothing picked, the outputs cleared, FUN_140c3d420, then m_board's
    /// onRetry.</summary>
    public void OnSubmitRetry()
    {
        if (closing) return;
        State = 0;
        Selected = null;
        outputs.Clear();
        Refresh();
        if (Board is not { } board) return;
        Host.Invoke(board, "onRetry");
    }

    // ---- the answer -------------------------------------------------------------------------------------------------

    /// <summary>OnTransformResult (@0x140c3ead0, vfunc_79 on 0x104): only in state 1 with m_board; the submit labelled
    /// s_item_enchant_transform_retry and enabled, the targets again, m_board's onTransformResult, then state 2.</summary>
    public void OnTransformResult()
    {
        if (State != 1 || closing) return;
        if (Board is not { } board) return;
        SetSubmit(T("s_item_enchant_transform_retry"), true);
        FillTargets();
        Host.Invoke(board, "onTransformResult");
        State = 2;
    }

    /// <summary>m_board.m_submit: the label (FUN_1422cdfb0, null keeps it) and SetEnabled.</summary>
    void SetSubmit(string label, bool enabled)
    {
        if (label != null) SubmitLabel = label;
        SubmitEnabled = enabled;
        if (Board is not { } board || Host.Child("m_submit", board) is not { } submit) return;
        if (label != null) Host.Set(submit, "label", label);
        Host.Set(submit, "enabled", enabled);
    }

    /// <summary>CItem::FUN_140528160: the item's name in its rarity's colour.</summary>
    string ColoredName(Item item) => $"<FONT color='#{Model.Tables.Items.TextColor(item.Rarity):x}'>{Tip.Name(item)}</FONT>";

    /// <summary>vfunc_43 (uiitemenchanttransformdialog.cpp:127-144): placed above the talk window's lower cut, beside its illustration
    /// (<see cref="TalkCinematicController.PlaceBesideTalk"/>).</summary>
    public override void Layout(double stageW, double stageH) =>
        TalkCinematicController.PlaceBesideTalk(Host, LowerCutGlobalY(), IllustGlobalX());
}
