namespace Ms2.Ui.Items;

public sealed partial class ItemTooltip
{
    /// <summary>
    /// ASTooltip::SetMaidInfo (astooltip.cpp:822): an item with a maid id that has a description (CMaidDescTable) and a
    /// property row (CMaidInfoTable) replaces "statDescription" with a { type 0, text } row of common string 0x7a2 over the
    /// specialty, the salary with thousands separators (FUN_140763e10) and the salary icon (export_common_icon_meso for
    /// salary type 0, else export_common_icon_merat).
    /// The own maid of the item (CUserMaidManager::GetMaid by the item uid) then gives the item's name the maid's own, else the
    /// table's (FUN_1409dbbc0), and what she makes (CManufactureManager by the item uid) as "itemManufacture": 0x7a4 while
    /// she works, else 0x7a3, with the product and the lead time, or 0x7b8 without one.
    /// </summary>
    void SetMaidInfo(Item item)
    {
        int maidId = item.Data.MaidId;
        if (maidId <= 0) return;
        if (Tables.MaidSpecialty(maidId) is not { } specialty) return;
        if (Tables.MaidInfo(maidId) is not { } info) return;
        string icon = info.SalaryType == 0 ? "export_common_icon_meso" : "export_common_icon_merat";
        string text = Format(Tables.Common(0x7a2), specialty, NumberText.Group(info.Salary.ToString(System.Globalization.CultureInfo.InvariantCulture)), icon);
        Data["statDescription"] = new Dictionary<string, object> { ["type"] = 0, ["text"] = text };
        if (model.Maids?.Invoke() is not { } maids || maids.FindUser(item.Uid) is not { } maid) return;
        Data["itemName"] = string.IsNullOrEmpty(maid.Profile?.Name) ? Tables.ItemName(item.Data.Id) : PlayerText.Escape(maid.Profile.Name);
        if (!maids.TryGetCraft(item.Uid, out var craft)) return;
        string product = Tables.MaidRecipe(craft.RecipeId) is { } recipe ? Tables.ItemName(recipe.ProductItemId) ?? "" : "";
        string remain = craft.Duration > 0 ? Hud.ManufactureDialogController.TimeText(Tables, craft.Duration, true, true) : Tables.Common(0x7b8) ?? "";
        Data["itemManufacture"] = Format(Tables.Common(maid.Value4C == 1 ? 0x7a4 : 0x7a3), product, remain);
    }
}
