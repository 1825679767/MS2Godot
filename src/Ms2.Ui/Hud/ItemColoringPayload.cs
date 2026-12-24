using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The AS3 colour payloads for <see cref="ItemColoringDialogController"/> (buildCurrentItem / buildResetItem):
/// FUN_140f32290, FUN_140f328a0, GetItemColors, FUN_140f33950, FUN_140f33d80 and FUN_140f33400
/// (unnamed/unit_140f32290_charactercustomizepayloadwriters.cpp:99-509), plus achievement-locked colour checks
/// FUN_140f026f0 / FUN_140f02790 / IsPaletteColorLocked (client/ms2/uibeautyshopstyledialog.cpp:685-754).
/// </summary>
public static class ItemColoringPayload
{
    /// <summary>Pack an EquipColor channel Rgba(B, G, R, A) back into the ARGB uint word used by ColorPaletteTable and AS3.</summary>
    static uint Word(Rgba c) => (uint)(c.B | (c.G << 8) | (c.R << 16) | (c.A << 24));

    /// <summary>
    /// FUN_140f02790 (@0x140f02790, client/ms2/uibeautyshopstyledialog.cpp:694-706): returns (Found, Locked).
    /// When achieveId == 0, returns (true, false). When achieveId &gt; 0 and Find(achieveId) is null, returns (false, false)
    /// (colour hidden from the list). Otherwise Locked is !IsBeforeStartGrade(achieveId, grade).
    /// </summary>
    public static Func<int, int, (bool Found, bool Locked)> AchieveLock(AchieveBook achieves) =>
        (achieveId, grade) =>
        {
            if (achieveId <= 0) return (true, false);
            if (achieves?.Find(achieveId) == null) return (false, false);
            // CAchieveManager::IsBeforeStartGrade (achievemanager.cpp:447): StartGrade > grade means unlocked
            return (true, !achieves.IsBeforeStartGrade(achieveId, grade));
        };

    /// <summary>IsPaletteColorLocked (@0x140f02a80, client/ms2/uibeautyshopstyledialog.cpp:748-754).</summary>
    public static bool IsPaletteColorLocked(ColorPaletteTable palettes, uint palette, uint colorSN,
        Func<int, int, (bool Found, bool Locked)> achieveLock = null)
    {
        if (palettes == null || palette == 0) return false;
        var row = palettes.BySN((int)palette, (int)colorSN);
        if (row == null || row.AchieveId <= 0 || achieveLock == null) return false;
        var (found, locked) = achieveLock(row.AchieveId, row.AchieveGrade);
        return found && locked;
    }

    /// <summary>
    /// UIItemColoringDialog::PreviewItem (@0x1419b02c0, client/ms2/uiitemcoloringdialog.cpp:986-990):
    /// FUN_140f32290(obj, spData, m_268, nFlags=3, n=0xf, bColor=false).
    /// </summary>
    public static IDictionary<string, object> BuildCurrentItem(ItemColoringOwnCustomize cust, GameTables tables,
        Func<int, bool> featureEnabled = null, Func<int, int, (bool Found, bool Locked)> achieveLock = null)
    {
        if (cust == null || tables == null) return null;
        int itemId = cust.EditItemId;
        if (itemId == 0) return null;
        bool isAvatarColor = itemId == WornEquipment.AvatarColorItemId;
        var worn = isAvatarColor ? null : cust.EditItem;
        if (!isAvatarColor && worn == null) return null;
        var data = tables.Items.Get(itemId);
        if (data == null) return null;
        var model = tables.ItemModels.ForItem(data);
        var obj = new Dictionary<string, object>();
        // nFlags & 1 (unit_140f32290_charactercustomizepayloadwriters.cpp:101-113)
        if (isAvatarColor)
        {
            // FUN_140f327a0 -> FUN_140f33570: avatar colour item reads skin colours directly without a worn EquipItem
            uint c1 = unchecked((uint)cust.GetSkinColor(0));
            uint c2 = unchecked((uint)cust.GetSkinColor(1));
            WriteColorPayload(obj, c1, c2, itemId, model, model?.Palette ?? 0, tables.ColorPalettes, 0xf, featureEnabled, achieveLock);
        }
        else if (model is { ColorEnabled: true })
        {
            WriteEditItemColors(obj, worn, cust, model, tables.ColorPalettes, 0xf, featureEnabled, achieveLock);
        }
        // nFlags & 2 (unit_140f32290_charactercustomizepayloadwriters.cpp:114-121): dye workshop has no morph options
        obj["option"] = new Dictionary<string, object>();
        obj["optionflag"] = 0;
        return obj;
    }

    /// <summary>
    /// UIBeautyShopDialog::ShowItem (@0x1418c7180, client/ms2/uibeautyshopdialog.cpp:1247-1263):
    /// FUN_140f32290(item, spData, m_1b8, modeFlags, colorFlags, 0) (unit_140f32290_charactercustomizepayloadwriters.cpp:99-123).
    /// The option pickers are <see cref="WriteOption"/> (FUN_140f32a70).
    /// </summary>
    public static IDictionary<string, object> BuildBeautyItem(BeautyCustomize cust, int itemId, int modeFlags, int colorFlags,
        GameTables tables, Func<int, bool> featureEnabled = null, Func<int, int, (bool Found, bool Locked)> achieveLock = null,
        int paletteOverride = 0)
    {
        if (cust == null || tables == null || itemId == 0) return null;
        var data = tables.Items.Get(itemId);
        if (data == null) return null;
        var model = tables.ItemModels.ForItem(data);
        var obj = new Dictionary<string, object>();
        if ((modeFlags & 1) != 0)
        {
            if (itemId == WornEquipment.AvatarColorItemId || cust.IsAvatarColorId(itemId))
            {
                int pal = paletteOverride > 0 ? paletteOverride : model?.Palette ?? 0;
                uint c1 = unchecked((uint)cust.GetSkinColor(0));
                uint c2 = unchecked((uint)cust.GetSkinColor(1));
                WriteColorPayload(obj, c1, c2, itemId, model, pal, tables.ColorPalettes, colorFlags, featureEnabled, achieveLock, avatarColor: true);
            }
            else if (model is { ColorEnabled: true } && cust.WornEditItem() is { } worn)
            {
                var wornData = worn.Id == itemId ? data : tables.Items.Get(worn.Id);
                var wornModel = wornData != null ? tables.ItemModels.ForItem(wornData) : model;
                if (wornModel != null)
                {
                    int pal = paletteOverride > 0 ? paletteOverride : wornModel.Palette;
                    uint c1 = worn.Id == WornEquipment.AvatarColorItemId ? unchecked((uint)cust.GetSkinColor(0)) : Word(worn.Color.Primary);
                    uint c2 = worn.Id == WornEquipment.AvatarColorItemId ? unchecked((uint)cust.GetSkinColor(1)) : Word(worn.Color.Tertiary);
                    WriteColorPayload(obj, c1, c2, worn.Id, wornModel, pal, tables.ColorPalettes, colorFlags, featureEnabled, achieveLock);
                }
            }
        }
        if ((modeFlags & 2) != 0)
        {
            var option = new Dictionary<string, object>();
            obj["option"] = option;
            obj["optionflag"] = WriteOption(option, data, cust, tables);
        }
        return obj;
    }

    /// <summary>
    /// FUN_140f32a70 (unit_140f32290_charactercustomizepayloadwriters.cpp:181): the pickers of the edit item's controller
    /// (Customize::FUN_140cd1a30, <see cref="ItemCustomizeModel"/>), and the flags (Customize::GetEditFlags) it returns; 0 and
    /// nothing written without an edit item worn, a controller or a flag. Sizes go from the last slider to the first, a reversed
    /// range shown flipped; the position list is the shown item's (a decal's &lt;decal&gt; customs, else group 0's part 1).
    /// The client source sets the degree's "cur" on the option object and adds an empty "degreedata"; the movie's
    /// buildDegreeSlider reads degreedata.cur, so "cur" is written on degreedata here (that source function is not byte-matched).
    /// </summary>
    static int WriteOption(Dictionary<string, object> option, ItemData data, BeautyCustomize cust, GameTables tables)
    {
        var worn = cust.WornEditItem();
        if (worn == null) return 0;
        var part = tables.ItemModels.CustomizeFor(tables.Items.Get(worn.Id));
        if (!part.HasController) return 0;
        int flags = part.EditFlags;
        if (flags <= 0) return flags;
        var app = worn.Appearance;
        if ((flags & 3) != 0 && part.SliderCount > 0)
        {
            var sizes = new List<object>();
            for (int i = part.SliderCount - 1; i >= 0; i--)
            {
                var r = part.RangeAt(i);
                float cur = part.GetSize(app, i);
                if (r.Reverse) cur = r.Max - cur + r.Min;
                sizes.Add(new Dictionary<string, object> { ["id"] = i, ["cur"] = (double)cur, ["min"] = (double)r.Min, ["max"] = (double)r.Max });
            }
            option["sizedata"] = sizes;
        }
        if ((flags & 4) != 0)
        {
            float deg = part.Degree(app);
            if (deg < 0) deg += 360f;
            option["degreedata"] = new Dictionary<string, object> { ["cur"] = (double)deg };
        }
        if ((flags & 8) != 0)
        {
            var list = (data.Id == worn.Id ? part : tables.ItemModels.CustomizeFor(data)).Positions;
            int selected = part.Selected(app);
            var pos = new List<object>();
            for (int k = 0; k < list.Count; k++)
            {
                var e = new Dictionary<string, object> { ["id"] = k, ["iconpath"] = list[k].Icon };
                if (k == selected) e["selected"] = 1;
                pos.Add(e);
            }
            option["posdata"] = pos;
        }
        return flags;
    }

    /// <summary>
    /// WriteItemInfo (@0x140f324f0, unnamed/unit_140f32290_charactercustomizepayloadwriters.cpp:128-146) shared by
    /// BeautyShopDialog and BeautyStyleDialog: itemname, itemid, iconpath, editable (ItemModelHead::FUN_1405471d0 /
    /// CapEditable), isSkinBg (group 2 or 3), isHideSlot (avatar colour item) and itemmovie.
    /// </summary>
    public static IReadOnlyList<(string Name, object Value)> BuildBeautyItemInfo(GameTables tables, int id)
    {
        if (tables == null || id == 0) return null;
        var d = tables.Items.Get(id);
        if (d == null) return null;
        var m = tables.ItemModels.ForItem(d);
        int group = m?.FirstSlotType ?? 0;
        return new (string, object)[]
        {
            ("itemname", tables.ItemName(id)), ("itemid", id.ToString()), ("iconpath", d.CustomIconPath),
            ("editable", m?.CapEditable ?? false), ("isSkinBg", group is 2 or 3), ("isHideSlot", id == WornEquipment.AvatarColorItemId), ("itemmovie", ""),
        };
    }

    /// <summary>
    /// UIBeautyShopDialog::vfunc_86 (@0x1418c5ec0, client/ms2/uibeautyshopdialog.cpp:1054-1079):
    /// FUN_140f327a0(spData, GetPaletteId(itemId), item, 1), then { skincolor, skinSelectedIndex }.
    /// </summary>
    /// <param name="shopPalette"><see cref="BeautyShopDialogController.ShopPalette"/>: replaces the item's own palette when over 0.</param>
    public static IDictionary<string, object> BuildBeautySkinColor(BeautyCustomize cust, int itemId, GameTables tables,
        Func<int, bool> featureEnabled = null, Func<int, int, (bool Found, bool Locked)> achieveLock = null,
        int shopPalette = 0)
    {
        if (cust == null || tables == null || itemId == 0) return null;
        var data = tables.Items.Get(itemId);
        if (data == null) return null;
        var model = tables.ItemModels.ForItem(data);
        if (model == null) return null;
        int pal = shopPalette > 0 ? shopPalette : model.Palette;
        var item = new Dictionary<string, object>();
        uint c1 = unchecked((uint)cust.GetSkinColor(0));
        uint c2 = unchecked((uint)cust.GetSkinColor(1));
        WriteColorPayload(item, c1, c2, itemId, model, pal, tables.ColorPalettes, 1, featureEnabled, achieveLock, avatarColor: true);
        var result = new Dictionary<string, object>();
        if (item.TryGetValue("color", out var col)) result["skincolor"] = col;
        if (item.TryGetValue("colorSelectedIndex", out var sel)) result["skinSelectedIndex"] = sel;
        return result;
    }

    /// <summary>
    /// UIItemColoringDialog::OnClickReset (@0x1419acfb0, client/ms2/uiitemcoloringdialog.cpp:508-509):
    /// FUN_140f328a0(m_268, obj, n=6).
    /// </summary>
    public static IDictionary<string, object> BuildResetItem(ItemColoringOwnCustomize cust, GameTables tables,
        Func<int, bool> featureEnabled = null, Func<int, int, (bool Found, bool Locked)> achieveLock = null)
    {
        if (cust == null || tables == null) return null;
        int itemId = cust.EditItemId;
        if (itemId == 0) return null;
        bool isAvatarColor = itemId == WornEquipment.AvatarColorItemId;
        var worn = isAvatarColor ? null : cust.EditItem;
        if (!isAvatarColor && worn == null) return null;
        var data = tables.Items.Get(itemId);
        if (data == null) return null;
        var model = tables.ItemModels.ForItem(data);
        if (model == null) return null;
        var obj = new Dictionary<string, object>();
        if (isAvatarColor)
        {
            uint c1 = unchecked((uint)cust.GetSkinColor(0));
            uint c2 = unchecked((uint)cust.GetSkinColor(1));
            WriteColorPayload(obj, c1, c2, itemId, model, model.Palette, tables.ColorPalettes, 6, featureEnabled, achieveLock);
        }
        else
        {
            WriteEditItemColors(obj, worn, cust, model, tables.ColorPalettes, 6, featureEnabled, achieveLock);
        }
        return obj;
    }

    /// <summary>FUN_140f328a0 (@0x140f328a0) + GetItemColors (@0x140f337a0, :161-176, :351-372).</summary>
    static void WriteEditItemColors(IDictionary<string, object> obj, EquipItem worn, ItemColoringOwnCustomize cust,
        ItemModelTable.Model model, ColorPaletteTable palettes, int nFlags,
        Func<int, bool> featureEnabled, Func<int, int, (bool Found, bool Locked)> achieveLock)
    {
        uint c1, c2;
        if (worn.Id == WornEquipment.AvatarColorItemId)
        {
            c1 = unchecked((uint)cust.GetSkinColor(0));
            c2 = unchecked((uint)cust.GetSkinColor(1));
        }
        else
        {
            c1 = Word(worn.Color.Primary);
            c2 = Word(worn.Color.Tertiary);
        }
        WriteColorPayload(obj, c1, c2, worn.Id, model, model.Palette, palettes, nFlags, featureEnabled, achieveLock);
    }

    /// <summary>FUN_140f33d80 (@0x140f33d80, unit_140f32290_charactercustomizepayloadwriters.cpp:445-509). <paramref name="avatarColor"/>:
    /// the item is the skin's, whose second colour is the palette's channel 1; the global client knows it by its missing slot
    /// (GMS2 @0x14034f570, asked at 0x140842748), the Korean one by the id.</summary>
    internal static void WriteColorPayload(IDictionary<string, object> obj, uint color1, uint color2, int itemId,
        ItemModelTable.Model model, int paletteId, ColorPaletteTable palettes, int nFlags,
        Func<int, bool> featureEnabled, Func<int, int, (bool Found, bool Locked)> achieveLock, bool avatarColor = false)
    {
        if (model == null) return;
        avatarColor |= itemId == WornEquipment.AvatarColorItemId;
        int bDetail = model.ColorEnabled ? 1 : 0;              // FUN_14053ec70()->FUN_140547190()
        int bColor2 = model.FirstSlotType != 3 ? 1 : 0;        // GetFirstGroupType() != 3
        var colors = new List<Dictionary<string, object>>();
        int selected = -1;
        bool build = (nFlags & 1) != 0;
        bool lockFeature = featureEnabled?.Invoke(0xb7) == true;

        var paletteRows = palettes?.Rows(paletteId) ?? Array.Empty<ColorPaletteTable.Color>();
        if (paletteRows.Count > 0)
            AppendPalette(colors, ref selected, color1, color2, avatarColor, model, paletteId, paletteRows, build, lockFeature, achieveLock);

        bool buildHair = (nFlags & 8) != 0;
        if (lockFeature)
        {
            int selected2 = -1;
            int hairPalette = ItemColoringOwnCustomize.HairPalette;   // FUN_140f02bc0() = 100000000
            var hairRows = palettes?.Rows(hairPalette) ?? Array.Empty<ColorPaletteTable.Color>();
            if (hairRows.Count > 0)
                AppendPalette(colors, ref selected2, color1, color2, avatarColor, model, hairPalette, hairRows, buildHair, lockFeature, achieveLock);
            if (selected == -1 && selected2 >= 0)
                selected = selected2 + paletteRows.Count;
        }

        if ((nFlags & 2) != 0)
        {
            int detail = bDetail != 0 && selected == -1 ? 1 : 0;
            obj["color0"] = color1;
            obj["color2"] = color2;
            obj["colorDetail"] = detail;
            obj["colorSelectedIndex"] = selected;
        }
        if ((nFlags & 4) != 0)
        {
            obj["colorDetailEnable"] = bDetail;
            obj["color2enable"] = bColor2;
        }
        if ((nFlags & 1) != 0)
        {
            obj["colorSelectedIndex"] = selected;
            obj["color"] = colors;
            if (model.MultiColor)
            {
                var multi = new List<Dictionary<string, object>>(model.DefaultColors.Count);
                for (int i = 0; i < model.DefaultColors.Count; i++)
                    multi.Add(new Dictionary<string, object> { ["label"] = i, ["idx"] = model.DefaultColors[i] });
                obj["multiColorCount"] = model.DefaultColors.Count;
                obj["multiColorList"] = multi;
            }
        }
    }

    /// <summary>FUN_140f33950 (@0x140f33950) + FUN_140f33400 (@0x140f33400, :300-318, :376-441).</summary>
    static void AppendPalette(List<Dictionary<string, object>> arr, ref int selected, uint color1, uint color2,
        bool avatarColor, ItemModelTable.Model model, int paletteId, IReadOnlyList<ColorPaletteTable.Color> rows,
        bool build, bool lockFeature, Func<int, int, (bool Found, bool Locked)> achieveLock)
    {
        bool eyeItem = model.FirstSlotType == 2;                     // CItemData::FUN_14053d020()
        bool alt = paletteId == ItemColoringOwnCustomize.HairPalette && eyeItem;
        int index1 = avatarColor ? 1 : 2;
        int match = 0;

        for (int i = 0; i < rows.Count; i++)
        {
            var c = rows[i];
            if (c == null) continue;
            uint a = alt ? c.Eye0 : c.Ch0;
            uint b = alt ? c.Eye2 : (index1 == 1 ? c.Ch1 : c.Ch2);
            bool add = true;
            if (build)
            {
                var row = new Dictionary<string, object>
                {
                    ["realColor"] = a,
                    ["visibleColor"] = c.Show2Color ? a : c.Visible,
                    ["ch2Color"] = b,
                    ["colorSN"] = c.ColorSN,
                    ["paletteID"] = (uint)c.PaletteId,
                };
                if (c.Show2Color)
                {
                    row["realColor2"] = b;
                    row["visibleColor2"] = b;
                }
                if (lockFeature && c.AchieveId > 0)
                {
                    add = false;
                    if (achieveLock != null)
                    {
                        var (found, locked) = achieveLock(c.AchieveId, c.AchieveGrade);
                        if (found)
                        {
                            add = true;
                            row["colorLock"] = locked;
                        }
                    }
                }
                if (add) arr.Add(row);
            }
            if (add)
            {
                if (a == color1 && b == color2)
                {
                    selected = match;
                    if (!build) break;
                }
                match++;
            }
        }
    }

    /// <summary>
    /// FUN_140f01800 (@0x140f01800, client/ms2/uibeautyshopstyledialog.cpp:551-599), called by FUN_140f01670
    /// (@0x140f01670, :538-548) for getTooltipColor: builds the text tooltip (tooltipAlign = 1) with colour name/desc
    /// (string tables 0x48/0x49 when StringKey != 0), RGB when feature 0xb7 is off, and RequireAchieveText when
    /// achievement-locked. Returns null when the formatted text is empty.
    /// </summary>
    public static AsTooltip BuildColorTooltip(GameTables tables, ColorPaletteTable palettes,
        uint r, uint g, uint b, int paletteId, int colorSN,
        Func<int, bool> isFeatureEnabled = null,
        Func<int, int, bool> isAchieveLocked = null,
        Func<uint, uint, bool> isPaletteColorLocked = null,
        Func<int, int, string> requireAchieveText = null)
    {
        if (tables == null) return null;
        bool showRgb = !(isFeatureEnabled?.Invoke(0xb7) ?? false);
        string strOut = "";
        if (paletteId > 0 && palettes?.BySN(paletteId, colorSN) is { } row)
        {
            string strRgb = showRgb ? ClientFormat.Format(tables.Common("s_beauty_tooltip_color") ?? "", r, g, b) : "";
            string strName = "";
            if (row.StringKey != 0)
            {
                string colorName = tables.StringTableText(0x48, row.StringKey);
                if (!string.IsNullOrEmpty(colorName))
                {
                    strName = ClientFormat.Format(tables.Common("s_beauty_tooltip_color_desc") ?? "",
                        colorName, tables.StringTableText(0x49, row.StringKey));
                    if (showRgb) strName = strName + "\n" + strRgb;
                }
            }
            if (string.IsNullOrEmpty(strName) && showRgb)
                strName = strRgb;
            string strAchieve = "";
            if (row.AchieveId != 0)
            {
                bool locked = isAchieveLocked != null
                    ? isAchieveLocked(row.AchieveId, row.AchieveGrade)
                    : isPaletteColorLocked != null && isPaletteColorLocked((uint)paletteId, (uint)colorSN);
                if (locked) strAchieve = requireAchieveText?.Invoke(row.AchieveId, row.AchieveGrade) ?? "";
            }
            if (!string.IsNullOrEmpty(strAchieve))
                strOut = string.IsNullOrEmpty(strName)
                    ? strAchieve
                    : ClientFormat.Format(tables.Common("s_beauty_tooltip_color_with_achieve") ?? "", strName, strAchieve);
            else
                strOut = strName;
        }
        if (string.IsNullOrEmpty(strOut) && showRgb)
            strOut = ClientFormat.Format(tables.Common("s_beauty_tooltip_color") ?? "", r, g, b);
        if (string.IsNullOrEmpty(strOut)) return null;
        var tip = new AsTooltip();
        if (!tip.ApplyTextTooltip(strOut)) return null;
        tip.SetTooltipAlign(1);
        return tip;
    }
}
