using System.Globalization;
using Ms2.Formats.World;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIInteriorPreviewDialog (UI 0x4ee3, uiinteriorpreviewdialog, client/ms2/uiinteriorpreviewdialog.cpp, AS class
/// scaleform.ms2.controls.dialog.InteriorPreviewDialog): a UGCMapPackage item's picture and the cubes its package holds. The
/// shop's onClickPreview (uishopdialog.cpp:1147-1168) opens it beside the shop through <see cref="PreviewAt"/>, the merat
/// market's (uimeratmarketdialog.cpp:4030-4040) where it last was through <see cref="Preview"/>. The movie's only own call is
/// OnCloseDialog (UIDialog's close); its drag bar and top-most calls are UIDialog's. vfunc_45 answers getTooltipFromItemID
/// (@0x140f4d010), which the movie never asks; the package rows' tooltips are the bound item slots'.
/// </summary>
public sealed class InteriorPreviewDialogController : UiController
{
    public const int UiId = 0x4ee3;
    /// <summary>GetTypeName (@0x140f4cd40); the slot keys are "&lt;type name&gt;.&lt;n&gt;".</summary>
    public const string Name = "InteriorPreviewDialog";
    /// <summary>The slots' icon type and flags (CreateItemInfoSlot(key, item, n, 0x415, 0x800)).</summary>
    public const int IconType = 0x415, Flags = 0x800;
    /// <summary>GetStringCommon(0x56c): the size line's label.</summary>
    public const int SizeLabel = 0x56c;

    public override string Movie => "uiinteriorpreviewdialog";
    protected override string EntityMethod => "setData";
    public override string TypeName => Name;

    /// <summary>GetUGCMapPackageData(name).</summary>
    public Func<string, UgcMapPackages.Package> Package = _ => null;
    public Func<int, string> Common = MessageBoxData.Common;
    /// <summary>The tables, for the item checks before the movie is loaded; null: the model's.</summary>
    public GameTables Tables;

    GameTables T => Tables ?? Host?.Model?.Tables;

    /// <summary>m_178: the previewed item.</summary>
    public int ItemId { get; private set; }
    /// <summary>m_17c, m_180, m_184: a place for the next load.</summary>
    public bool HasPlace { get; private set; }
    public float X { get; private set; }
    public float Y { get; private set; }
    /// <summary>The previewed item changed while the dialog was closed: the host opens it (OpenDialog(0x4ee3)).</summary>
    public event Action OpenAsked;

    /// <summary>m_188: the slot keys SetData bound.</summary>
    readonly List<string> binds = new();
    public IReadOnlyList<string> Binds => binds;

    bool Loaded => Host?.Entity != null && !IsClosed;

    /// <summary>
    /// FUN_140f4cd90 (@0x140f4cd90): an item without data is ignored. Closed (vfunc_55), a new item is kept and the dialog asked
    /// open; open, a new item refreshes the dialog (SetData) and it goes to the top either way.
    /// </summary>
    public void Preview(int itemId)
    {
        if (T?.Items.Get(itemId) is null) return;
        if (!Loaded)
        {
            if (ItemId != itemId)
            {
                ItemId = itemId;
                OpenAsked?.Invoke();
            }
            return;
        }
        if (ItemId != itemId)
        {
            ItemId = itemId;
            SetData();
        }
        BringToFront();
    }

    /// <summary>FUN_140f4ce70 (@0x140f4ce70): closed, the place is kept for the load; then <see cref="Preview"/>.</summary>
    public void PreviewAt(int itemId, float x, float y)
    {
        if (!Loaded)
        {
            HasPlace = true;
            X = x;
            Y = y;
        }
        Preview(itemId);
    }

    /// <summary>OnLoadComplete (@0x140f4cf60): UIDialog's, a kept place set once (SetPositionFloat), then SetData.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (HasPlace)
        {
            if (Host.Entity is { } e)
            {
                Host.Set(e, "x", (double)X);
                Host.Set(e, "y", (double)Y);
            }
            HasPlace = false;
        }
        SetData();
    }

    /// <summary>
    /// SetData (@0x140f4d110): needs the item's data, the movie and the package its function's first word names. Each package
    /// cube row's item, once per id and only when its data and item are made (FUN_14052b130(id, 0, 0)), counted by the rows of
    /// the id (FUN_1408b9ab0, clamped), bound as "InteriorPreviewDialog.&lt;n&gt;" from 1 and listed as {itemName, binding};
    /// m_itemName the item's name, m_cubeSize "{0x56c} {indoorSizeType}"; then the movie's setData({itemPackageList,
    /// itemMovie}). The bound keys are released only at the close.
    /// </summary>
    void SetData()
    {
        if (T is not { } t || t.Items.Get(ItemId) is not { } data) return;
        if (Host?.Entity is not { } e) return;
        string name = data.FunctionArgs.Count > 0 ? data.FunctionArgs[0] ?? "" : "";
        if (Package(name) is not { } package) return;
        var rows = new List<object>();
        var seen = new HashSet<int>();
        int n = 0;
        foreach (int id in package.CubeItemIds)
        {
            if (seen.Contains(id)) continue;
            if (Item.Create(t.Items, id, 0) is not { } item) continue;
            item.SetCountClamped(package.CountOf(id));
            n++;
            string key = string.Create(CultureInfo.InvariantCulture, $"{Name}.{n}");
            rows.Add(Host.Obj(("itemName", t.ItemName(id) ?? ""), ("binding", key)));
            Host.Model.ItemSlots[key] = new ItemInfoSlot(key, item, n, IconType, Flags);
            binds.Add(key);
            seen.Add(id);
        }
        if (Host.Child("m_itemName") is { } itemName) Host.Set(itemName, "text", t.ItemName(ItemId) ?? "");
        if (Host.Child("m_cubeSize") is { } size) Host.Set(size, "text", (Common(SizeLabel) ?? "") + " " + package.IndoorSizeType);
        Host.Invoke(e, "setData", Host.Obj(("itemPackageList", rows), ("itemMovie", data.Movie ?? "")));
    }

    /// <summary>vfunc_67 (@0x140f4cef0): UIDialog's close, the item and the place cleared, the bound slots released
    /// (FUN_140f4dac0).</summary>
    public override void Close()
    {
        base.Close();
        ItemId = 0;
        HasPlace = false;
        X = Y = 0;
        foreach (var k in binds) Host?.Model?.UnregisterItemSlot(k);
        binds.Clear();
    }
}
