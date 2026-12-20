using System.Globalization;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The pet training window, UIItemPetTrainingDialog (client/ms2/uiitempettrainingdialog.cpp, UI id 0x4f12, type name
/// "ItemPetTrainingDialog", movie uiitempettrainingdialog). Using a "PetTraining" item opens it (PetTraining @0x140d21f50:
/// SetOwner(the item's uid)). Its one slot ("ItemPetTrainingDialog.slot", an ItemScrollSlot) takes a battle pet from the
/// inventory and shows the level and exp the item's offsetExp would give; onClickConfirm uses the item with the pet's uid
/// (asking first in box 0x11 for a pet that binds on use). ResponsePet 0xD is the done (<see cref="OnTrainingComplete"/>).
/// </summary>
public sealed class ItemPetTrainingDialogController : UiController, IItemScrollSlotOwner
{
    public override string Movie => "uiitempettrainingdialog";
    protected override bool TweenEnabled => true;   // UIItemPetTrainingDialog ctor: SetTweenEnabled(1) (uiitempettrainingdialog.cpp:95)
    protected override string EntityMethod => "alignment";
    public override string TypeName => "ItemPetTrainingDialog";

    public const int UiId = 0x4f12;

    /// <summary>UIDialog m_164 = 1: registers in s_openDialogs.</summary>

    public override int ListedType => UiId;
    /// <summary>The ItemScrollSlot's ASSlot build flags and its tooltip flags (the item scroll slots' shape).</summary>
    public const int SlotFlags = 0x415, TipFlags = 0x20;
    /// <summary>s_strTrainingBindPet (s_143af3ce8, uimessagebox.cpp:92): the bind box's tag, answered by
    /// HandleTrainingBindPetButton.</summary>
    public const string BindPetTag = "trainingBindPet";
    public const string BindKey = "s_msg_transfer_bind_pet_training";

    /// <summary>FUN_140a63880: the item used with an argument (ItemUseRequest).</summary>
    public Action<long, string> UseItem = (_, _) => { };
    /// <summary>Unk_Inventory::FindItemByUid.</summary>
    public Func<long, Item> Find = _ => null;
    /// <summary>ShowSystemNotice(text, 1, 0).</summary>
    public Action<string> Notice = _ => { };
    /// <summary>FUN_140d73c60: the box shown.</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>A common string; the model's table when null.</summary>
    public Func<string, string> Text;
    public Func<bool> ShiftHeld = () => false;
    public event Action Closed;

    /// <summary>m_nOwner (SetOwner): the training item's uid.</summary>
    public long Owner { get; private set; }
    /// <summary>m_spBox: the training item, found at the load.</summary>
    public Item Box { get; private set; }
    /// <summary>m_spPet: the pet on the slot.</summary>
    public Item Pet { get; private set; }
    /// <summary>m_nOffsetExp: the box's offsetExp.</summary>
    public long OffsetExp { get; private set; }
    /// <summary>m_bDone: the server's 0xD came.</summary>
    public bool Done { get; private set; }
    /// <summary>The selectPet values shown last (level, current, need); null before a pet.</summary>
    public (int Level, long Cur, long Need)? Preview { get; private set; }

    string slot = "";
    bool closing;

    string T(string key) => Text != null ? Text(key) ?? key : Model?.Tables.Common(key) ?? key;
    static string Num(long n) => NumberText.Group(n.ToString(CultureInfo.InvariantCulture));

    /// <summary>SetOwner (@0x140e57c80).</summary>
    public void SetOwner(long uid) => Owner = uid;

    /// <summary>
    /// OnLoadComplete (@0x140e571a0): the slot "{type}.slot" registered (FUN_140d42540) with its remove and drop fns; the box
    /// found by the owner uid; its offsetExp read; with none nothing more. Else the input on (FUN_1412761e0(m_30, 1)) and setData
    /// {bindID, trainingItemName, trainingExpDesc (s_pet_training_dialog_exp_desc with the grouped offset), offsetExp}.
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        slot = TypeName + ".slot";
        Box = Find(Owner);
        if (Box?.Data == null) return;
        OffsetExp = (uint)Box.Data.FunctionXmlInt("offsetExp");                    // GetInt(L"offsetExp", 0), as unsigned
        if (OffsetExp == 0) return;
        if (Host?.Entity is not { } root) return;
        Host.Set(root, "mouseChildren", true);
        Host.Set(root, "mouseEnabled", true);
        Host.Invoke(root, "setData", Host.Obj(("bindID", slot), ("trainingItemName", ItemName(Box)),
            ("trainingExpDesc", ClientFormat.Format(T("s_pet_training_dialog_exp_desc"), Num(OffsetExp))), ("offsetExp", (double)OffsetExp)));
    }

    /// <summary>vfunc_67 (@0x140e57bd0): owner, slot (FUN_140d42630), pet, box, offset and done reset.</summary>
    public override void Close()
    {
        if (closing) return;
        closing = true;
        Owner = 0;
        slot = "";
        Pet = Box = null;
        OffsetExp = 0;
        Done = false;
        Preview = null;
        base.Close();
        Closed?.Invoke();
    }

    string ItemName(Item item) => new ItemTooltip(Model, 0).Name(item);
    string Colored(Item item) => $"<FONT color='#{Model.Tables.Items.TextColor(item.Rarity):x}'>{ItemName(item)}</FONT>";

    // ---- the movie's commands and the answer -------------------------------------------------------------------------

    /// <summary>vfunc_28 (@0x140e577c0): onClickConfirm, and the slot's notifyslotuse / notifyslotshiftclick (ItemScrollSlot).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onclickconfirm": return OnClickConfirm();
            case "notifyslotuse": return SlotUse(args);
            case "notifyslotshiftclick":
                if (args.Length < 1 || !IsDragSlot(args[0] as string)) return false;
                Host.Push((string)args[0]);
                return true;
        }
        return false;
    }

    /// <summary>
    /// onClickConfirm: without the local player 0. A pet that binds on use and is not bound asks in box 0x11
    /// (s_msg_transfer_bind_pet_training with the player's name, the pet as its item, buttons 0x477 / 0x478, tag
    /// <see cref="BindPetTag"/>); else SendTrainingRequest. 1.
    /// </summary>
    public bool OnClickConfirm()
    {
        if (Model == null || !Model.HasLocalPlayer) return false;
        if (Pet != null && InventoryController.NeedsBindConfirm(Pet))
        {
            ShowBox(InventoryEquip.BindBox(Model, Pet, BindKey, BindPetTag));
            return true;
        }
        SendTrainingRequest();
        return true;
    }

    /// <summary>SendTrainingRequest (@0x140e57d60): with the box and the pet, the box used with the pet's uid in unsigned
    /// decimal.</summary>
    public void SendTrainingRequest()
    {
        if (Host?.Entity == null || Box == null || Pet == null) return;
        UseItem(Box.Uid, ((ulong)Pet.Uid).ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>HandleTrainingBindPetButton (uimessagebox.cpp:1751) past the box's data and the local player: the yes needs
    /// the box's item in the inventory (else 0, the box kept) and sends on the open window; 1 otherwise.</summary>
    public static bool AnswerBindPet(ItemPetTrainingDialogController c, Func<long, Item> find, int button, long itemUid)
    {
        if (button != 0) return true;
        if (find(itemUid) == null) return false;
        if (c == null || c.IsClosed) return true;
        c.SendTrainingRequest();
        return true;
    }

    /// <summary>FUN_140e57cb0 (ResponsePet, mode 0xD): complete, done.</summary>
    public void OnTrainingComplete()
    {
        if (closing || Host?.Entity == null) return;
        Host.Invoke(Host.Entity, "complete");
        Done = true;
    }

    // ---- the slot (ItemScrollSlot) ------------------------------------------------------------------------------------

    /// <summary>
    /// FUN_140e57ed0: a pet item (else s_pet_training_dialog_invalid_item), not at the pet max level (else
    /// s_pet_training_dialog_max_level), with a pet row (else invalid) of type 1 (else invalid).
    /// </summary>
    public bool CheckPet(Item pet, bool message)
    {
        if (pet == null) return false;
        if (pet.Data is not { IsPetItem: true }) { if (message) Notice(T("s_pet_training_dialog_invalid_item")); return false; }
        if ((uint)(ushort)(pet.Record?.PetLevel ?? 1) == Model.Tables.PetMaxLevel)
        {
            if (message) Notice(T("s_pet_training_dialog_max_level"));
            return false;
        }
        if (Model.Tables.Pets.Find((uint)pet.Data.PetId) is not { } row || row.Type != 1)
        {
            if (message) Notice(T("s_pet_training_dialog_invalid_item"));
            return false;
        }
        return true;
    }

    /// <summary>
    /// The level and exp a pet would have after <paramref name="offset"/> (FUN_140e58300's loop): the need at the level
    /// (GetPetExp(level, rarity, the level limit)), the current exp plus the offset spent level by level while the need fits;
    /// at or past the pet max level the max level with the current and the need both GetPetExp(max - 1). STILL-OPEN: the
    /// client loops while the need fits; a level whose row is 0 never ends it there, so the port stops after 100 levels.
    /// </summary>
    public static (int Level, long Cur, long Need) Train(PetExpTable table, ushort level, int rarity, ushort limit, long exp, long offset, uint maxLevel)
    {
        long need = table.Need(level, rarity, limit);
        long cur = exp + offset;
        ushort up = 0;
        while (need <= cur && up < 100)
        {
            cur -= need;
            up++;
            need = table.Need((ushort)(level + up), rarity, limit);
        }
        level = (ushort)(level + up);
        need = table.Need(level, rarity, limit);
        if (level >= maxLevel)
        {
            level = (ushort)maxLevel;
            cur = need = table.Need((ushort)(level - 1), rarity, limit);
        }
        return (level, cur, need);
    }

    /// <summary>
    /// FUN_140e58300 (@0x140e58300): with the owner and not done, the inventory item passing <see cref="CheckPet"/> (with its
    /// notices) and the box with data: on the slot, the pet, <see cref="Train"/>, then selectPet {petName (CItem::FUN_140528160),
    /// petGUID (FUN_141b71910), petExp (s_pet_training_dialog_pet_exp: level, grouped current, grouped need), petCurrentExp,
    /// petMaxExp}.
    /// </summary>
    public void DropPet(long uid)
    {
        if (Host?.Entity == null || Owner == 0 || Done || Model == null) return;
        var pet = Find(uid);
        if (!CheckPet(pet, true)) return;
        var box = Find(Owner);
        if (box?.Data == null) return;
        Pet = pet;
        Host.Push(slot);
        var r = pet.Record;
        var t = Train(Model.Tables.PetExp, (ushort)(r?.PetLevel ?? 1), pet.Rarity, (ushort)pet.Data.LevelLimit, r?.PetExp ?? 0, OffsetExp, Model.Tables.PetMaxLevel);
        Preview = t;
        string exp = ClientFormat.Format(T("s_pet_training_dialog_pet_exp"), t.Level, Num(t.Cur), Num(t.Need));
        Host.Invoke(Host.Entity, "selectPet", Host.Obj(("petName", Colored(pet)), ("petGUID", MailTexts.IdText(pet.Uid)),
            ("petExp", exp), ("petCurrentExp", (double)t.Cur), ("petMaxExp", (double)t.Need)));
    }

    /// <summary>FUN_140e58280: the slot emptied; not done: selectPet with no argument.</summary>
    void OnPetRemoved()
    {
        Pet = null;
        Preview = null;
        if (Host?.Entity == null || Done) return;
        Host.Invoke(Host.Entity, "selectPet");
    }

    /// <summary>NotifyDragSlot::SlotUse: button 0 without Shift pushes the slot again; button 1 takes the pet off.</summary>
    bool SlotUse(object[] args)
    {
        if (args.Length < 1 || args[0] is not string name || !IsDragSlot(name)) return false;
        int button = args.Length > 1 ? InventoryController.ArgInt(args[1]) : 0;
        if (button == 0) { if (!ShiftHeld()) Host.Push(name); }
        else if (button == 1) RemovePet();
        return true;
    }

    public void RemovePet()
    {
        if (slot.Length == 0) return;
        OnPetRemoved();
        Host?.Push(slot);
    }

    public override IEnumerable<string> GetBagSlotBindings(string bag) => Array.Empty<string>();

    public override object GetBinding(string name)
    {
        if (!IsDragSlot(name)) return base.GetBinding(name);
        if (Pet == null || Model == null || !Model.HasLocalPlayer) return null;
        var s = new List<(string, object)>();
        return ItemSlot.Build(s, Pet, Model.HasLocalPlayer, SlotFlags, Model, Model.ItemSlotSources) ? Host.Obj(s.ToArray()) : null;
    }

    public override IDictionary<string, object> GetSlotTooltip(string name)
    {
        if (!IsDragSlot(name)) return base.GetSlotTooltip(name);
        if (Model == null || !Model.HasLocalPlayer || Pet == null) return new AsTooltip();
        var tip = new ItemTooltip(Model, TipFlags) { Localize = k => Host.Player.Translate?.Invoke(k) ?? k };
        return tip.Fill(Pet) ? tip.Data : new AsTooltip();
    }

    public bool IsDragSlot(string name) => slot.Length != 0 && name == slot;
    public void RefreshSlot(string name) { if (IsDragSlot(name)) Host?.Push(name); }
    public void SlotDragStarted(string name) { }
    public bool ScrollSlotDroppedOnBag(string source)
    {
        if (!IsDragSlot(source)) return false;
        RemovePet();
        return true;
    }

    public void SlotDropUnresolved(string name) => RefreshSlot(name);

    /// <summary>ItemScrollSlot::vfunc_18: the drop fn with the dragged inventory slot, then the source refreshed.</summary>
    public void SlotDroppedOn(string name, string source, IDragSlotOwner sourceOwner)
    {
        if (IsDragSlot(name) && sourceOwner is IInvenSlotOwner inv && inv.InvenSlotUid(source) is long uid) DropPet(uid);
        sourceOwner?.RefreshSlot(source);
    }
}
