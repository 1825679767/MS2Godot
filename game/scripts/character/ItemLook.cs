using System.Globalization;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Formats.Text;

namespace Ms2Godot.Look;

/// <summary>
/// The client's colour palettes (Ms2.Ui.Items.ColorPaletteTable: table/colorpalette.xml, with the GMS2 table/na/colorpalette_achieve.xml
/// read over it): &lt;colorPalette id&gt; holds &lt;color ch0 ch1 ch2&gt; rows (ARGB hex), looked up by row index. Item dyes use
/// ch0..ch2 as the three override colours; skin colours use ch0 and ch2.
/// </summary>
public sealed class ColorPalettes
{
    public const int SkinPalette = 10000;      // the palette the client lists skin colours from

    readonly Ms2.Ui.Items.ColorPaletteTable table;
    internal Ms2.Ui.Items.ColorPaletteTable Table => table;
    readonly System.Collections.Concurrent.ConcurrentDictionary<int, IReadOnlyList<(Rgba c0, Rgba c1, Rgba c2)>> converted = new();

    /// <summary>The pack set's palettes, read once as the client does (CItemDataTable::Load, LoadColorPalette at
    /// itemdatatable.cpp:465, once at start): a look built per window open (the equipment window's avatar) parsed the file
    /// again each time.</summary>
    public static ColorPalettes Of(PackSet packs) => shared.GetValue(packs, static p => new ColorPalettes(p));

    static readonly PackCache<ColorPalettes> shared = new();

    public ColorPalettes(PackSet packs) => table = new Ms2.Ui.Items.ColorPaletteTable(packs);

    static Rgba FromArgb(uint v) => new((byte)v, (byte)(v >> 8), (byte)(v >> 16), (byte)(v >> 24));

    static (Rgba c0, Rgba c1, Rgba c2) Triple(Ms2.Ui.Items.ColorPaletteTable.Color c) => (FromArgb(c.Ch0), FromArgb(c.Ch1), FromArgb(c.Ch2));

    static (Rgba c0, Rgba c1, Rgba c2)? GetOf(IReadOnlyList<Ms2.Ui.Items.ColorPaletteTable.Color> list, int index) =>
        list.Count == 0 ? null : Triple(list[index >= 0 && index < list.Count ? index : 0]);

    static Rgba VisibleOf(IReadOnlyList<Ms2.Ui.Items.ColorPaletteTable.Color> list, int index) =>
        index >= 0 && index < list.Count ? FromArgb(list[index].Visible) : default;

    // the colour as the equip colour: its index is the row's colorSN (ItemColorEx m_nColor, the id the client sends and looks the
    // colour up by, GetPaletteColorBySN), the row index for a row without one
    static EquipColor? EquipOf(IReadOnlyList<Ms2.Ui.Items.ColorPaletteTable.Color> list, int palette, int index)
    {
        if (list.Count == 0) return null;
        int i = index >= 0 && index < list.Count ? index : 0;
        var c = list[i];
        return new EquipColor(FromArgb(c.Ch0), FromArgb(c.Ch1), FromArgb(c.Ch2), c.ColorSN != -1 ? c.ColorSN : i, palette);
    }

    public (Rgba c0, Rgba c1, Rgba c2)? Get(int palette, int index) => GetOf(table.Rows(palette), index);

    /// <summary>The rows of a palette (empty when unknown).</summary>
    public IReadOnlyList<(Rgba c0, Rgba c1, Rgba c2)> Rows(int palette) =>
        converted.GetOrAdd(palette, p => table.Rows(p).Select(Triple).ToList());

    /// <summary>The colour a palette row shows in the UI (ItemColorEx m_n38, the visibleColor of buildColors).</summary>
    public Rgba Visible(int palette, int index) => VisibleOf(table.Rows(palette), index);

    /// <summary>The colour of a palette row as the equip colour.</summary>
    public EquipColor? Equip(int palette, int index) => EquipOf(table.Rows(palette), palette, index);

    /// <summary>The skin colour pair at a row of the skin palette (ch0 lit, ch2 shade).</summary>
    public SkinColor? Skin(int index) => Get(SkinPalette, index) is { } c ? new SkinColor(c.c0, c.c2) : null;
}

/// <summary>
/// A new character's look from the player's own Xml pack, as character creation offers it: table/defaultitems.xml lists,
/// per job code (0 = every job), the items of each slot; an item fits a gender by its itemdata limit genderLimit
/// (0 male, 1 female, 2 both). The first fitting face, hair and ears of job 0 and the first fitting job outfit
/// (CL, PA, SH; job 0 when the job lists none) are picked, plus the job's start weapons (table/job.xml startItems). Colours: each item's itemmodel customize defaultColorIndex
/// in its colorPalette (row 0 without one) unless colorRows names a row for the slot; skin: skinRow of the skin palette.
/// The item and model rows come through <see cref="Ms2.Ui.Items.ItemFiles"/>, which reads either data layout: KMS's
/// itemdata/&lt;id / 100000&gt;.xml rows or GMS2's one file per item. Before, only the KMS files were read, so on GMS2 data every
/// item had no genderLimit, counted as both genders' and the female look took the first face and hair of the list, the
/// male base face 10300001 and hair 10200001.
/// </summary>
public static class StarterLook
{
    static readonly string[] Slots = { "HR", "FA", "ER", "CL", "PA", "SH" };

    public static (List<EquipItem> items, SkinColor? skin) Build(PackSet packs, int gender, int jobCode,
        IReadOnlyDictionary<string, int> colorRows = null, int skinRow = 0)
    {
        var palettes = ColorPalettes.Of(packs);     // the pack set's own, so a look cached per pack set has its colours
        if (DefaultItems(packs) is not { } doc) return (new List<EquipItem>(), palettes.Skin(0));
        string key = LookKey(gender, jobCode, colorRows, skinRow);
        var built = looks.GetValue(packs, static _ => new Dictionary<string, ((int id, EquipSlot slot, EquipColor color)[] items, SkinColor? skin)>());
        lock (built)
            if (built.TryGetValue(key, out var hit))
                return (hit.items.Select(static i => new EquipItem { Id = i.id, Slot = i.slot, Color = i.color }).ToList(), hit.skin);
        var files = FilesOf(packs);
        (List<EquipItem> items, SkinColor? skin) look;
        lock (files) look = Build(packs, files, doc, palettes, gender, jobCode, colorRows, skinRow);
        lock (built)
        {
            if (built.Count >= MaxLooks) built.Clear();
            built[key] = (look.items.Select(static i => (i.Id, i.Slot, i.Color)).ToArray(), look.skin);
        }
        return look;
    }

    /// <summary>The looks built so far per pack set, by their inputs (some ten items each), so a look built again (an offline
    /// character's body at every avatar window open: PlayerLook.Build has no server look to dress it in) does not read the
    /// item files again after a collection has freed the weakly held reader (FilesOf). A starter item is only its id, slot and
    /// colour (Build below); callers get new items, as they set uids on them.</summary>
    static readonly PackCache<Dictionary<string, ((int id, EquipSlot slot, EquipColor color)[] items, SkinColor? skin)>> looks = new();
    const int MaxLooks = 64;

    static string LookKey(int gender, int jobCode, IReadOnlyDictionary<string, int> colorRows, int skinRow)
    {
        var sb = new System.Text.StringBuilder().Append(gender).Append('/').Append(jobCode).Append('/').Append(skinRow);
        if (colorRows != null)
            foreach (var (slot, row) in colorRows.OrderBy(p => p.Key, StringComparer.Ordinal)) sb.Append('/').Append(slot).Append('=').Append(row);
        return sb.ToString();
    }

    static (List<EquipItem> items, SkinColor? skin) Build(PackSet packs, Ms2.Ui.Items.ItemFiles files, XDocument doc, ColorPalettes palettes,
        int gender, int jobCode, IReadOnlyDictionary<string, int> colorRows, int skinRow)
    {
        var items = new List<EquipItem>();
        int GenderOf(int id)
        {
            var e = files.Item(id);
            var limit = e?.Element("environment")?.Element("limit") ?? e?.Descendants("limit").FirstOrDefault();
            return int.TryParse((string)limit?.Attribute("genderLimit"), out int g) ? g : 2;
        }

        // CItemData::FUN_14053d2b0: the equip subtype 0x16, the kind of the item ids 122xxxxx in both data sets
        bool gms2 = Ms2.Ui.LobbyFeatures.LocaleOf(packs) == "NA";
        bool IsOverall(int id) => Ms2.Ui.Items.ItemData.Gms2EquipSubtype(id, 1, 0) == 0x16;

        EquipColor ColorOf(int id, string slot) => DefaultColor(files, palettes, id, slot, colorRows);

        foreach (var slot in Slots)
        {
            // an overall in CL is in the PA list too (TDefaultItems::AddSlotItem) and is worn alone (CItemDefaultData::GetCreateItems, itemdefaultdata.cpp).
            // STILL-OPEN: the KMS client does the same (@0x1405859f0, @0x140584ff0); on KMS data the trousers still come with it here.
            if (gms2 && slot == "PA" && items.Exists(i => i.Slot == EquipSlot.CL && IsOverall(i.Id))) continue;
            IEnumerable<XElement> Candidates(int job) => doc.Root.Elements("key")
                .Where(k => (string)k.Attribute("jobCode") == job.ToString())
                .SelectMany(k => k.Elements("slot")).Where(s => (string)s.Attribute("name") == slot)
                .SelectMany(s => s.Elements("item")).Where(i => (string)i.Attribute("visible") != "0");
            var list = slot is "CL" or "PA" or "SH" ? Candidates(jobCode).Concat(Candidates(0)) : Candidates(0);
            if (slot == "ER")    // ears are a base item (visible="0") shared by both genders
                list = doc.Root.Elements("key").Where(k => (string)k.Attribute("jobCode") == "0")
                    .SelectMany(k => k.Elements("slot")).Where(s => (string)s.Attribute("name") == slot).SelectMany(s => s.Elements("item"));
            foreach (var it in list)
            {
                if (!int.TryParse((string)it.Attribute("id"), out int id)) continue;
                int g = GenderOf(id);
                if (g != 2 && g != gender) continue;
                items.Add(new EquipItem { Id = id, Slot = Enum.Parse<EquipSlot>(slot), Color = ColorOf(id, slot) });
                break;
            }
        }
        // the job's starting weapons: table/job.xml startItems (WeaponStance.StartItemIds, which also reads the GMS2 code shape), placed by category as TCreateCharInfo::FUN_14107b720
        // (@0x14107b720, unit_14107ac30_tcreatecharinfo.cpp:365-431) and CEquipment::FUN_1411e6140 (@0x1411e6140,
        // equipment.cpp:964-1035) assign them: RH and two-handed BH go to RH, LH to LH, and dual-wield OH (Thief
        // daggers, Assassin stars) fills RH first and then LH
        foreach (int id in Ms2.Ui.Items.WeaponStance.StartItemIds(packs, jobCode))
        {
            var category = (string)files.Item(id)?.Descendants("property").FirstOrDefault()?.Attribute("category");
            EquipSlot slot;
            if (category is "RH" or "BH") slot = EquipSlot.RH;
            else if (category == "LH") slot = EquipSlot.LH;
            else if (category == "OH") slot = items.All(i => i.Slot != EquipSlot.RH) ? EquipSlot.RH : EquipSlot.LH;
            else if (!Enum.TryParse(category, out slot)) continue;
            if (items.Any(i => i.Slot == slot)) continue;
            items.Add(new EquipItem { Id = id, Slot = slot, Color = ColorOf(id, slot.ToString()) });
        }
        return (items, palettes.Skin(skinRow));
    }

    /// <summary>An item's colour: its palette's default index (the slot's row of <paramref name="colorRows"/> when given), none
    /// for an item with no palette.</summary>
    static EquipColor DefaultColor(Ms2.Ui.Items.ItemFiles files, ColorPalettes palettes, int id, string slot, IReadOnlyDictionary<string, int> colorRows)
    {
        var data = files.Item(id);
        int modelId = int.TryParse((string)data?.Descendants("tool").FirstOrDefault()?.Attribute("itemPreset"), out int pre) && pre != 0 ? pre : id;
        var cust = Ms2.Ui.Items.ItemFiles.ColourHead(files.Model(modelId), () => data);   // GMS2: the item's own when the preset has no palette
        if (cust == null || (string)cust.Attribute("color") != "1" || !int.TryParse((string)cust.Attribute("colorPalette"), out int pal)) return default;
        int.TryParse((string)cust.Attribute("defaultColorIndex"), out int idx);
        if (colorRows != null && colorRows.TryGetValue(slot, out int row)) idx = row;
        return palettes.Equip(pal, idx) ?? default;
    }

    /// <summary>
    /// CreatePreviewAvatar's body (avatarpc.cpp:404-460): exactly <paramref name="ids"/> (the AvatarDefaultItemMale / Female
    /// constant's list), each on its model's first slot (GetFirstGroupType) in its palette's default colour; an id with no model
    /// slot is skipped. The ears join from table/defaultitems.xml's base item of the gender when the list has none (a base item
    /// is the default of its slot, CItemDefaultData), no outfit and no weapon. Skin: palette 10000 row <paramref name="skinRow"/>
    /// (the preset's values [0] and [2]).
    /// </summary>
    public static (List<EquipItem> items, SkinColor? skin) FromIds(PackSet packs, IEnumerable<int> ids, int gender, int skinRow = 0)
    {
        var palettes = ColorPalettes.Of(packs);
        var items = new List<EquipItem>();
        var files = FilesOf(packs);
        lock (files)
        {
            foreach (int id in ids ?? Array.Empty<int>())
            {
                var data = files.Item(id);
                if (data == null) continue;
                int modelId = int.TryParse((string)data.Descendants("tool").FirstOrDefault()?.Attribute("itemPreset"), out int pre) && pre != 0 ? pre : id;
                var slots = files.Model(modelId)?.Element("slots") ?? data.Descendants("slots").FirstOrDefault();   // GMS2: the item file names it
                if (!Enum.TryParse<EquipSlot>((string)slots?.Element("slot")?.Attribute("name"), out var slot)
                    || slot == EquipSlot.Unknown || items.Any(i => i.Slot == slot)) continue;
                items.Add(new EquipItem { Id = id, Slot = slot, Color = DefaultColor(files, palettes, id, slot.ToString(), null) });
            }
            if (items.All(i => i.Slot != EquipSlot.ER) && DefaultItems(packs) is { } doc)
                foreach (var it in doc.Root.Elements("key").Where(k => (string)k.Attribute("jobCode") == "0")
                    .SelectMany(k => k.Elements("slot")).Where(s => (string)s.Attribute("name") == "ER").SelectMany(s => s.Elements("item")))
                {
                    if (!int.TryParse((string)it.Attribute("id"), out int id) || files.Item(id) is not { } e) continue;
                    var limit = e.Element("environment")?.Element("limit") ?? e.Descendants("limit").FirstOrDefault();
                    int g = int.TryParse((string)limit?.Attribute("genderLimit"), out int gl) ? gl : 2;
                    if (g != 2 && g != gender) continue;
                    items.Add(new EquipItem { Id = id, Slot = EquipSlot.ER, Color = DefaultColor(files, palettes, id, "ER", null) });
                    break;
                }
        }
        return (items, palettes.Skin(skinRow));
    }

    static readonly PackCache<WeakReference<Ms2.Ui.Items.ItemFiles>> shared = new();

    /// <summary>table/defaultitems.xml, parsed once per pack set (14 KB, only read after) as the client loads it once
    /// (CItemDefaultData::Load, itemdefaultdata.cpp:82):
    /// an offline look built per window open read it again each time. Null when the data has none.</summary>
    static XDocument DefaultItems(PackSet packs) => defaultItems.GetValue(packs, static p => new StrongBox<XDocument>(
        p.Exists("Xml", "table/defaultitems.xml") ? PackXml.Parse(p.Read("Xml", "table/defaultitems.xml")) : null)).Value;

    static readonly PackCache<StrongBox<XDocument>> defaultItems = new();

    /// <summary>The pack set's item and model reader, shared by the calls while one holds it (a pack entry never changes; the
    /// reader caches the parsed files and is used under its own lock) and held weakly after: it keeps the whole itemdata and
    /// itemmodel files of the items it was asked for (on KMS data some 20 MB), and a look is built at a character list's open
    /// or an offline field's load, not in play (a live field dresses the player in the server's items), so the next build
    /// after a collection reads them again.</summary>
    static Ms2.Ui.Items.ItemFiles FilesOf(PackSet packs)
    {
        var held = shared.GetValue(packs, _ => new WeakReference<Ms2.Ui.Items.ItemFiles>(null));
        lock (held)
        {
            if (!held.TryGetTarget(out var files)) held.SetTarget(files = new Ms2.Ui.Items.ItemFiles(packs));
            return files;
        }
    }

    /// <summary>The item model row (&lt;ItemModel id&gt;) of a model id, as the look reads it (either data layout); null when the data has none.</summary>
    internal static XElement Model(PackSet packs, int id)
    {
        var files = FilesOf(packs);
        lock (files) return files.Model(id);
    }
}
