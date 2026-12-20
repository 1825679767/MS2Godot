using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UISelectSuperWorldChatDialog (client/ms2/uisidepopuptalk_2.cpp, uisidepopuptalk.h:191, UI id 0x4f58, type name
/// "SelectSuperWorldChatDialog", movie uiselectsuperworldchatdialog): the pick of the super world chat item. The chat window opens it
/// when its super target is chosen (UIMessenger::eventPressSubjectTab, uimessenger.cpp:3984, and the typed target command, :4386).
/// It lists the bag's SuperWorldChat items, then its WeddingChat items (category 7, slot order), the selected one (MyPC
/// FUN_1416639e0) marked; OK sends the picked item (SuperWorldChat u8 0, i32 item) or, with nothing picked, the clear (u8 1), then
/// closes; the close button sends the same before its close.
/// </summary>
public sealed class SelectSuperWorldChatController : UiController
{
    public const int UiId = 0x4f58;
    /// <summary>The binder's icon type (the constructor, @0x140e8bcb0: SetIconType(0x411)).</summary>
    public const int IconType = 0x411;
    /// <summary>The rows the list always shows (OnLoadComplete: nMinSlots 0x12); the rest are empty entries.</summary>
    public const int MinRows = 0x12;
    const string EntityClass = "scaleform.ms2.controls.dialog.SelectSuperWorldChatDialog";

    public override string Movie => "uiselectsuperworldchatdialog";
    protected override bool TweenEnabled => true;   // UISelectSuperWorldChatDialog ctor: SetTweenEnabled(1) (uisidepopuptalk_2.cpp:50)
    protected override string EntityMethod => "";
    public override AsObject FindEntity() => FindByClass(EntityClass);
    /// <summary>GetTypeName (@0x140e8be80).</summary>
    public override string TypeName => "SelectSuperWorldChatDialog";

    /// <summary>Unk_Inventory::GetItemsInCategory(7) (the bag's items of category 7 in slot order).</summary>
    public Func<IEnumerable<Item>> CategoryItems = () => Array.Empty<Item>();
    /// <summary>Unk_Inventory::FUN_140a5f180(id, rarity): the bag count of the id (of that rarity when it is not 0).</summary>
    public Func<int, int, int> HaveCount = (_, _) => 0;
    /// <summary>MyPC FUN_1416639e0: the selected super chat item id.</summary>
    public Func<int> SelectedItemId = () => 0;
    /// <summary>FUN_140710590: the SuperWorldChat send.</summary>
    public Action<SuperWorldChatRequest> Send = _ => { };
    /// <summary>The picked rows; the movie's getSelectedList unless set.</summary>
    public Func<List<uint>> SelectedOverride;

    /// <summary>The dialog ran its close (vfunc_67); the host hides the movie when its tween ends.</summary>
    public event Action Closing;

    /// <summary>m_slotItems: the list row to its item id (only rows that bound an item).</summary>
    public readonly Dictionary<uint, int> SlotItems = new();
    /// <summary>The rows pushed by the last OnLoadComplete: the item id and whether it is marked selected (0 = an empty row).</summary>
    public readonly List<(int ItemId, bool Select)> Rows = new();

    ItemSlotBinder binder;
    object list;
    // the handlers are held: the host keeps no strong reference to a delegate it was given
    Func<object[], object> okHandler, closeHandler;

    /// <summary>GetSuperWorldChatItems (@0x140e8ca10) then GetWeddingChatItems (@0x140e8cb80): the category 7 items whose data's
    /// function is SuperWorldChat, then those whose function is WeddingChat, each in slot order.</summary>
    public static List<Item> ChatItems(IEnumerable<Item> category7)
    {
        var all = category7.Where(i => i?.Data != null).ToList();
        var r = all.Where(i => i.Data.FunctionName == "SuperWorldChat").ToList();
        r.AddRange(all.Where(i => i.Data.FunctionName == "WeddingChat"));
        return r;
    }

    /// <summary>vfunc_26 (@0x140e8bed0): the binds released, the members dropped.</summary>
    public override void Close()
    {
        binder?.Clear();
        list = null;
        base.Close();
        Closing?.Invoke();
    }

    /// <summary>OnLoadComplete (@0x140e8bf40, uisidepopuptalk_2.cpp:78).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (!Model.HasLocalPlayer) return;
        // BindCloseButton("m_close") and the close button's own click (FUN_140e8c8e0): one handler, the send first, then the close
        if (Host.Child("m_close") is { } close)
        {
            closeHandler = _ => { OnCloseButton(); return null; };
            Host.Invoke(close, "addEventListener", "buttonClick", closeHandler, false, 0, false);
        }
        else Host.RT.NoteMissing("select super world chat dialog: m_close");
        list = Host.Child("m_selectItemList");
        if (Host.Child("m_okButton") is { } ok)
        {
            okHandler = _ => { OnOk(); return null; };
            Host.Invoke(ok, "addEventListener", "buttonClick", okHandler, false, 0, false);
        }
        SlotItems.Clear();
        Rows.Clear();
        binder ??= new ItemSlotBinder(Model, TypeName) { IconType = IconType };
        binder.Clear();
        var items = ChatItems(CategoryItems());
        int rows = Math.Max(items.Count, MinRows);
        int selectedId = SelectedItemId();
        var dp = Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());
        for (int i = 0; i < rows; i++)
        {
            if (i >= items.Count) { Host.Invoke(dp, "push", Host.Obj()); Rows.Add((0, false)); continue; }
            var item = items[i];
            int id = item.ItemId;
            string bind = binder.BindNewItem(id, item.Rarity, HaveCount(id, item.Rarity));
            if (bind.Length == 0) continue;
            bool select = id == selectedId;
            Host.Invoke(dp, "push", select ? Host.Obj(("bindID", bind), ("select", true)) : Host.Obj(("bindID", bind)));
            Rows.Add((id, select));
            SlotItems[(uint)i] = id;
        }
        if (list == null) return;
        Host.Invoke(list, "resetRenderer");
        Host.Set(list, "dataProvider", dp);              // vfunc_25
        Host.Invoke(list, "invalidate");                 // vfunc_24(true): invalidate, then validateNow
        Host.Invoke(list, "validateNow");
    }

    /// <summary>ASMultiSelectTileCacheList::FUN_1422cfa30 (astilelist.cpp:196): getSelectedList(array) fills the array it is given.</summary>
    List<uint> Selected()
    {
        if (SelectedOverride != null) return SelectedOverride();
        var r = new List<uint>();
        if (list == null) return r;
        var arr = new AsArray(Host.RT);
        Host.Invoke(list, "getSelectedList", arr);
        foreach (var v in arr.Items) r.Add(Rt.ToUint32(v));
        return r;
    }

    /// <summary>The send of OK and the close button: the first picked row's item (nothing when that row has no item), or the clear
    /// when nothing is picked.</summary>
    public SuperWorldChatRequest Request()
    {
        var picked = Selected();
        if (picked.Count == 0) return SuperWorldChatRequest.Clear();
        return SlotItems.TryGetValue(picked[0], out int id) ? SuperWorldChatRequest.Select(id) : null;
    }

    /// <summary>FUN_140e8c790 (@0x140e8c790, :139): the send, then vfunc_67.</summary>
    public void OnOk()
    {
        if (Request() is { } r) Send(r);
        Close();
    }

    /// <summary>FUN_140e8c8e0 (@0x140e8c8e0, :165) with BindCloseButton's close.</summary>
    public void OnCloseButton()
    {
        if (Request() is { } r) Send(r);
        Close();
    }
}
