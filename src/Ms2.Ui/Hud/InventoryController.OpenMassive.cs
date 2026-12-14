using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>The massive event portal item (RegisterItemUseFuncs OpenMassive, unit_140d1ae30_itemfunctiondispatch.cpp:1782).</summary>
public sealed partial class InventoryController
{
    /// <summary>s_strOpenMassive: the box's tag; its yes is UIMessageBox::HandleOpenMassiveButton.</summary>
    public const string OpenMassiveTag = "openMassive";
    /// <summary>CContentShutdown content 0x3b: the massive event portal is shut down (notice 0x2f7).</summary>
    public const int OpenMassiveShutdownContent = 0x3b;

    /// <summary>The world of the OpenMassive checks. Null: the item has no host and takes the plain notice.</summary>
    public Func<OpenMassiveFacts> OpenMassiveWorld;
    /// <summary>The map's name (string table 3).</summary>
    public Func<int, string> FieldName = id => "";

    /// <summary>
    /// OpenMassive @0x140d20710: the checks of <see cref="OpenMassiveCheck.ForItem"/> (notice, 0), then a type 5 box (input 5, empty,
    /// 6 characters; tag "openMassive", the item's uid) with s_msg_item_open_massive_open (_wedding for weddingParty) of the map of
    /// fieldID, maxCount and the portal's duration (portalDurationTick, 60000 ms, as a time span); 1.
    /// </summary>
    bool? OpenMassive(Item item)
    {
        if (OpenMassiveWorld == null || !item.Data.HasFunction) return null;
        string flag = item.Data.FunctionXmlString("weddingParty");
        bool wedding = flag == "1" || flag.Equals("true", StringComparison.OrdinalIgnoreCase);   // CXmlData::GetBool
        var facts = OpenMassiveWorld();
        var notice = OpenMassiveCheck.ForItem(facts, wedding, out _);
        if (notice != OpenMassiveCheck.Notice.None || !facts.HasFieldData) { ShowOpenMassiveNotice(notice); return false; }
        int fieldId = item.Data.FunctionXmlInt("fieldID");
        uint ms = (uint)(item.Data.HasFunctionXmlKey("portalDurationTick") ? item.Data.FunctionXmlInt("portalDurationTick") : 60000);
        int max = item.Data.HasFunctionXmlKey("maxCount") ? item.Data.FunctionXmlInt("maxCount") : 1;
        // unit_140d1ae30_itemfunctiondispatch.cpp:1849 (with retail deviation in OpenMassiveCheck.OpenBoxFormat when the wedding key is empty).
        string text = ClientFormat.Format(OpenMassiveCheck.OpenBoxFormat(wedding, Model.Tables.Common),
                                          FieldName(fieldId) ?? "", max, CharacterListController.TimeSpanText(ms / 1000, false));
        var box = MessageBoxQueue.Create(5, text, null, OpenMassiveTag);
        box.ItemUid = item.Uid;
        box.SetInput(5, "", 6, 0, 0);
        ShowBox(box);
        return true;
    }

    void ShowOpenMassiveNotice(OpenMassiveCheck.Notice n)
    {
        if (n == OpenMassiveCheck.Notice.Shutdown) NoticeText?.Invoke(Model.Tables.Common(0x2f7) ?? "");
        else if (OpenMassiveCheck.KeyOf(n) is { } key) NoticeText?.Invoke(Model.Tables.Common(key) ?? "");
    }

    /// <summary>
    /// UIMessageBox::HandleOpenMassiveButton's use (uimessagebox.cpp:2193): the shutdown notice first, then the item and the player, then the other checks of <see cref="OpenMassiveCheck.ForConfirm"/>
    /// again (a notice, the box stays), then the item of the uid used with the typed text. No item, no player: the box stays.
    /// </summary>
    public bool ConfirmOpenMassive(long uid, string text)
    {
        if (Model == null || OpenMassiveWorld == null) return false;
        var facts = OpenMassiveWorld();
        if (facts.Shutdown) { ShowOpenMassiveNotice(OpenMassiveCheck.Notice.Shutdown); return false; }   // before the item lookup (uimessagebox.cpp:2199)
        if (View?.FindByUid(uid) is not { } e || ToItem(e, Model.Tables.Items) is not { } item) return false;
        if (!facts.HasPlayer) return false;
        var notice = OpenMassiveCheck.ForConfirm(facts);
        if (notice != OpenMassiveCheck.Notice.None) { ShowOpenMassiveNotice(notice); return false; }
        FunctionUse(item, text);
        return true;
    }
}
