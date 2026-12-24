using System.Threading.Tasks;
using System.Xml.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Formats.Text;

namespace Ms2Godot.Net;

/// <summary>
/// Puts worn items on a body built by ModelBuilder. The mapping comes from the player's own Xml pack:
/// itemmodel/{id / 100000}.xml, ItemModel id -> slots -> asset (a NIF in the Item pack, one per gender for clothes). Rules, from the data:
/// an asset with replace="1" takes the place of the body meshes named its targetnode plus a client mesh suffix (WornEquips.Replaces: CL takes
/// CL, CL_Skin and CL_Bra, FA takes FA and FA_Skin, FA_EA the ears, HR the body's hair mesh); a cutting/mesh entry hides meshes by name; skinned meshes (clothes, shoes, gloves, face) are bound to the
/// body skeleton by bone name; rigid meshes (hair, caps, weapons, ears) hang from the body bone of the target node, placed by their own
/// transform in item space. A later item in a slot replaces an earlier one (the outfit list follows the gear list in the packet).
/// Colours: an item's dye (its EquipColor, or the item model's default palette row when the record carries none) goes to the
/// dye colours of its meshes; the skin colour pair goes to every mesh drawn with the skin material, the body's and the items'
/// (the client walks the whole character for that material).
/// A worn makeup item (slot FD) is a decal on the face skin mesh (<see cref="ApplySkinDecal"/>).
/// Item animations: a rigid item mesh a nif controller moves plays it on a carrier node (<see cref="MotionKeys"/>); a worn kfm
/// item model plays its own sequences (<c>KfmFollow</c>) and follows the wearer; a nif asset with ani unset whose skin is on its
/// own bones keeps its own skeleton and plays its controllers on it (<see cref="OwnSkeleton"/>, <see cref="AttachOwn"/>). Cape,
/// pony tail and tail chains swing
/// (<see cref="Look.ChainSwing"/>).
/// </summary>
public sealed partial class EquipApplier
{
    public const string ItemArchive = "Resource/Model/Item";

    readonly PackSet packs;
    readonly ModelBuilder mb;
    readonly Dictionary<string, ModelData> nifs = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<ModelMesh, ArrayMesh> meshes = new();
    readonly Dictionary<(ModelMesh, float), (ModelMesh Mesh, ArrayMesh Drawn)> morphMeshes = new();
    public int Resolved, NoModelEntry, NoAsset, Loaded, Failed, MissingItemIds, NotAttached;
    public readonly HashSet<int> MissingIds = new();

    public EquipApplier(PackSet packs, ModelBuilder mb)
    {
        this.packs = packs; this.mb = mb;
        shared = tables.GetValue(packs, _ => new ItemTables());
        if (!mb.TextureArchives.Contains(ItemArchive)) mb.TextureArchives = mb.TextureArchives.Prepend(ItemArchive).ToArray();
    }

    /// <summary>
    /// The item tables read from the pack set, kept for the process (main thread): every character build (the field's
    /// players, the HUD portrait, each open of a dialog's avatar) makes its own EquipApplier, and reading itemdata and
    /// itemmodel per applier parsed the same files again per build.
    /// </summary>
    sealed class ItemTables
    {
        public readonly Dictionary<int, Dictionary<int, XElement>> Models = new();     // itemmodel/{prefix}.xml: ItemModel by id
        public readonly Dictionary<int, Dictionary<int, int>> Presets = new();         // itemdata/{prefix}.xml: item -> tool itemPreset
        public readonly Dictionary<int, int> Subtypes = new();                         // item -> limit type==1 subtype (weapon kind)
        public readonly Dictionary<int, ItemEffectNames> IdleNames = new();            // item -> its <effect> idle names
        public readonly Dictionary<int, int> EnchantShapes = new();                    // item -> its <effect enchantShape> when not 1
        public readonly HashSet<int> Glows = new();                                    // items that can carry the enchant glow
        public readonly HashSet<int> Skins = new();                                    // items with a skinType (outfit layer)
        public Ms2.Formats.World.EnchantEffectTable Enchants;                          // table/itemdata.xml enchant rows
        public Ms2.Ui.Skills.WeaponActionTable WeaponActions;                          // table/weaponaction.xml
        public readonly HashSet<int> RowsRead = new();                                 // GMS2: items whose per-item file was read
        public readonly Dictionary<int, string> UccMeshes = new();                     // item -> its <ucc mesh> (cubeTextureName)
        Ms2.Ui.Items.ItemFiles files;
        readonly object filesLock = new();
        /// <summary>The item's row (<see cref="Ms2.Ui.Items.ItemFiles.Item"/>); a worker of a gear prep asks too, so one at a time.</summary>
        public XElement Item(PackSet packs, int id)
        {
            lock (filesLock) return (files ??= new Ms2.Ui.Items.ItemFiles(packs)).Item(id);
        }
        /// <summary>The reads a gear prep gave to the workers and nobody took yet, by the file they read (main thread): the
        /// table's first lookup takes the result, waiting for it when it must, and does not read the file again.</summary>
        public readonly Dictionary<(TableKind Kind, int Id), Task> Reads = new();
    }
    static readonly PackCache<ItemTables> tables = new();
    readonly ItemTables shared;
    Dictionary<int, Dictionary<int, XElement>> docs => shared.Models;
    Dictionary<int, Dictionary<int, int>> presets => shared.Presets;
    Dictionary<int, ItemEffectNames> idleNames => shared.IdleNames;

    /// <summary>An item's idle effect names (ItemEffect::Load @0x140549740, itemdatastruct.cpp:1609-1625): idle / battleIdle
    /// for the model's slot 0, characterIdle / characterBattleIdle for slot 1, and whether a slot keeps its effect across the
    /// stance (the two names the same and not empty, CompareNoCase).</summary>
    sealed record ItemEffectNames(string Idle, string BattleIdle, string CharacterIdle, string CharacterBattleIdle)
    {
        public bool SameBattleIdle => Idle.Length > 0 && Idle.Equals(BattleIdle, StringComparison.OrdinalIgnoreCase);
        public bool SameCharacterBattleIdle =>
            CharacterIdle.Length > 0 && CharacterIdle.Equals(CharacterBattleIdle, StringComparison.OrdinalIgnoreCase);
        /// <summary>Slot 1's effect in the stance (FUN_141202bd0, equipmodel.cpp:1123-1129).</summary>
        public string Character(bool inBattle) => inBattle ? CharacterBattleIdle : CharacterIdle;
        /// <summary>Slot 0's effect in the stance (FUN_141202bd0, equipmodel.cpp:1123-1127).</summary>
        public string Slot0(bool inBattle) => inBattle ? BattleIdle : Idle;
    }
    /// <summary>The data set's effect table: an effect file is parsed once, not once per applier.</summary>
    Ms2.Formats.World.EffectTable Effects => effects ??= Ms2.Formats.World.EffectTable.For(packs);
    volatile Ms2.Formats.World.EffectTable effects;
    readonly List<Ms2.Formats.World.EffectPart> idleParts = new();
    public int IdleEffects, IdleEffectsOpen;
    /// <summary>Swoosh and chaoslight parts of item idle effects made since start (<see cref="StripOrLight"/>).</summary>
    public int IdleSwooshes, IdleChaosLights;
    /// <summary>The object kind of the characters this applier builds, which their item effects carry (FUN_141203660,
    /// equipmodel.cpp:1271: the owner's vfunc_58, MyPC 1 at mypc.cpp:1247, PCBase 3 at pcbase.cpp:1092); a swoosh reads
    /// it for the frame-rate step drop (<see cref="SwooshEffect.Make"/>).</summary>
    public int OwnerKind = Ms2.Audio.SoundMusicEffectState.CasterMyPc;
    // the effect nif scenes a swoosh part's nifPath names, from the process's model cache
    readonly Dictionary<string, EffectScene> fxScenes = new(StringComparer.Ordinal);

    /// <summary>
    /// The item model of an item: itemdata/{id / 100000}.xml can name another item's model (tool itemPreset, as the
    /// female copies of the starter outfits do); CItemData loads that model instead.
    /// </summary>
    XElement FindItem(int id)
    {
        int prefix = id / 100000;
        var byItem = RowsOf(prefix);
        if (!packs.Exists("Xml", $"itemdata/{prefix}.xml")) OwnRow(id, byItem);
        return FindModel(byItem.TryGetValue(id, out int preset) ? preset : id);
    }

    /// <summary>The itemPreset redirects of an id prefix, its rows in the tables.</summary>
    Dictionary<int, int> RowsOf(int prefix)
    {
        if (presets.TryGetValue(prefix, out var byItem)) return byItem;
        // GMS2 has no such file: its items' rows join one by one (OwnRow)
        var rows = packs.Exists("Xml", $"itemdata/{prefix}.xml") ? TakeRead(TableKind.Items, prefix, () => ReadItems(packs, prefix)) : null;
        presets[prefix] = byItem = new Dictionary<int, int>();
        if (rows != null) AddRows(rows, byItem);
        return byItem;
    }

    /// <summary>GMS2 keeps one file per item (item/{a}/{bb}/{id}.xml), no itemdata/{prefix}.xml: the row of this item is read once.</summary>
    void OwnRow(int id, Dictionary<int, int> byItem)
    {
        if (shared.RowsRead.Add(id)) AddRows(TakeRead(TableKind.Item, id, () => ReadItem(packs, shared, id)), byItem);
    }

    /// <summary>The files the item tables are read from: an id prefix's items (KMS), one item (GMS2), an id prefix's models;
    /// and the item data table's file of an item (read into that table, <see cref="LiveSession.ItemDataOf"/>);
    /// and the lists of the model archives the gear is looked up in.</summary>
    internal enum TableKind { Items, Item, Models, Data, Archives }

    /// <summary>What the tables keep of item rows, read without touching them (a gear prep's worker, or the lookup itself).</summary>
    sealed class ItemRows
    {
        public readonly List<(int Id, int Preset)> Presets = new();
        public readonly Dictionary<int, int> Subtypes = new();
        public readonly List<(int Id, int Shape)> EnchantShapes = new();
        public readonly List<(int Id, ItemEffectNames Names)> IdleNames = new();
        public readonly List<int> Glows = new(), Skins = new();
        public readonly List<(int Id, string Mesh)> UccMeshes = new();
    }

    /// <summary>The attributes the tables read of one item row: each from the row's first element of that name.</summary>
    struct ItemRow
    {
        public bool Tool, Property, Effect, Ucc;
        public string Preset, Type, Subtype, SkinType, Skin, Idle, BattleIdle, CharacterIdle, CharacterBattleIdle, EnchantShape, UccMesh;

        /// <summary>Takes an element of the row, by its name and attributes.</summary>
        public void Take(string element, Func<string, string> of)
        {
            switch (element)
            {
                case "tool" when !Tool: Tool = true; Preset = of("itemPreset"); break;
                case "property" when !Property:
                    Property = true; Type = of("type"); Subtype = of("subtype"); SkinType = of("skinType"); Skin = of("skin"); break;
                case "effect" when !Effect:
                    Effect = true; Idle = of("idle"); BattleIdle = of("battleIdle"); CharacterIdle = of("characterIdle");
                    CharacterBattleIdle = of("characterBattleIdle"); EnchantShape = of("enchantShape"); break;
                case "ucc" when !Ucc: Ucc = true; UccMesh = of("mesh"); break;
            }
        }
    }

    /// <summary>The rows of itemdata/{prefix}.xml, none when the pack has no such file (GMS2). Read forward only: these are
    /// large files and the tables keep a dozen attributes of a row. Any thread.</summary>
    static ItemRows ReadItems(PackSet packs, int prefix)
    {
        string entry = $"itemdata/{prefix}.xml";
        if (!packs.Exists("Xml", entry)) return new ItemRows();
        var data = packs.Read("Xml", entry);
        try
        {
            var rows = new ItemRows();
            using var r = XmlRows.Open(data);
            Func<string, string> of = r.GetAttribute;
            var row = new ItemRow();
            int id = 0;
            bool inItem = false;
            while (r.Read())
            {
                if (r.NodeType != System.Xml.XmlNodeType.Element) continue;
                if (r.Depth == 1)
                {
                    if (inItem) AddRow(id, row, rows);
                    row = new ItemRow();
                    inItem = r.Name == "item" && int.TryParse(r.GetAttribute("id"), out id);
                }
                else if (inItem) row.Take(r.Name, of);
            }
            if (inItem) AddRow(id, row, rows);
            return rows;
        }
        catch (System.Xml.XmlException) { return ReadItemElements(data); }   // a file only the client's own reader takes
    }

    static ItemRows ReadItemElements(byte[] data)
    {
        var rows = new ItemRows();
        foreach (var e in PackXml.Parse(data).Root.Elements("item"))
            if (int.TryParse((string)e.Attribute("id"), out int i)) AddRow(i, RowOf(e), rows);
        return rows;
    }

    static ItemRow RowOf(XElement item)
    {
        var row = new ItemRow();
        foreach (var e in item.Descendants()) row.Take(e.Name.LocalName, name => (string)e.Attribute(name));
        return row;
    }

    /// <summary>For the checks: whether the forward read of a prefix's rows keeps what the document's rows give, and how many
    /// rows it kept something of.</summary>
    internal static (bool Same, int Kept) RowsAsDocument(PackSet packs, int prefix)
    {
        string entry = $"itemdata/{prefix}.xml";
        if (!packs.Exists("Xml", entry)) return (true, 0);
        var a = ReadItems(packs, prefix); var b = ReadItemElements(packs.Read("Xml", entry));
        bool same = a.Presets.SequenceEqual(b.Presets) && a.Subtypes.SequenceEqual(b.Subtypes) && a.EnchantShapes.SequenceEqual(b.EnchantShapes)
            && a.IdleNames.SequenceEqual(b.IdleNames) && a.Glows.SequenceEqual(b.Glows) && a.Skins.SequenceEqual(b.Skins) && a.UccMeshes.SequenceEqual(b.UccMeshes);
        return (same, a.Presets.Count + a.Subtypes.Count + a.EnchantShapes.Count + a.IdleNames.Count + a.Glows.Count + a.Skins.Count + a.UccMeshes.Count);
    }

    /// <summary>The row of one item's own file (GMS2). Any thread.</summary>
    static ItemRows ReadItem(PackSet packs, ItemTables shared, int id)
    {
        var rows = new ItemRows();
        if (shared.Item(packs, id) is { } row) AddRow(id, RowOf(row), rows, true);
        return rows;
    }

    /// <summary>A read's result: the workers' when a gear prep started it (one that failed is read again here, which throws
    /// as it always did), else read now.</summary>
    T TakeRead<T>(TableKind kind, int id, Func<T> read) where T : class
    {
        if (shared.Reads.Remove((kind, id), out var t))
            try { return ((Task<T>)t).GetAwaiter().GetResult(); } catch (Exception) { }
        TableMainReads++;
        return read();
    }

    /// <summary>Item table files read on the main thread, and by the workers of the gear preps (logs and checks).</summary>
    public static int TableMainReads, TableReadsOff;
    /// <summary>Worn items a finished gear prep left to the main thread's read of the item data table (logs and checks).</summary>
    public static int ItemDataMainReads;

    /// <summary>The rows join the tables (main thread).</summary>
    void AddRows(ItemRows rows, Dictionary<int, int> byItem)
    {
        foreach (var (i, p) in rows.Presets) byItem[i] = p;
        foreach (var (i, st) in rows.Subtypes) shared.Subtypes[i] = st;
        foreach (var i in rows.Glows) shared.Glows.Add(i);
        foreach (var i in rows.Skins) shared.Skins.Add(i);
        foreach (var (i, names) in rows.IdleNames) idleNames[i] = names;
        foreach (var (i, shape) in rows.EnchantShapes) shared.EnchantShapes[i] = shape;
        foreach (var (i, mesh) in rows.UccMeshes) shared.UccMeshes[i] = mesh;
    }

    /// <summary>The tool itemPreset redirect, the weapon subtype and the idle effect names of one item row.</summary>
    static void AddRow(int i, in ItemRow e, ItemRows rows, bool perItemFile = false)
    {
        if (int.TryParse(e.Preset, out int p) && p != 0) rows.Presets.Add((i, p));
        if (e.Type == "1" && int.TryParse(e.Subtype, out int st))
            rows.Subtypes[i] = perItemFile ? Ms2.Ui.Items.ItemData.Gms2EquipSubtype(i, 1, st) : st;   // the GMS2 file's subtype is not the kind
        // CItemData::FUN_14053d2f0 (itemdata.cpp:853-921) on the property type and the weapon kind; type 23's model group test
        // is not read here (no worn type 23 item draws a weapon Point01)
        int.TryParse(e.Type, out int type);
        if (Ms2.Formats.World.EnchantEffectTable.CanGlow(type, rows.Subtypes.GetValueOrDefault(i))) rows.Glows.Add(i);
        // HasSkinType (itemdata.cpp:756): skinType set; the GMS2 outfits write property@skin="1" instead (ItemData.HasSkinType)
        if (int.TryParse(e.SkinType, out int skin) && skin != 0 || int.TryParse(e.Skin, out skin) && skin != 0) rows.Skins.Add(i);
        // ItemEffect::Load (itemdatastruct.cpp:1609-1625): the <effect> idle names and enchantShape (default 1) of the item itself
        var names = new ItemEffectNames(e.Idle ?? "", e.BattleIdle ?? "", e.CharacterIdle ?? "", e.CharacterBattleIdle ?? "");
        if (names.Idle.Length + names.BattleIdle.Length + names.CharacterIdle.Length + names.CharacterBattleIdle.Length > 0)
            rows.IdleNames.Add((i, names));
        if (int.TryParse(e.EnchantShape, out int shape) && shape != 1) rows.EnchantShapes.Add((i, shape));
        // CItemData +0x208 (HasCubeTextureMesh): the <ucc mesh> of a designable item (ItemData.UccMesh)
        if (e.UccMesh is { Length: > 0 }) rows.UccMeshes.Add((i, e.UccMesh));
    }

    /// <summary>The item's cubeTextureName (its &lt;ucc mesh&gt;, CItemData +0x208), "" for an item that is not designable.</summary>
    public string UccMeshOf(int id)
    {
        if (shared.UccMeshes.TryGetValue(id, out var m)) return m;
#if MS2_TESTHOOKS
        UccRowReads++;
#endif
        FindItem(id);
        // the miss is kept too: an item that is not designable reads its row once, not once per dress
        if (!shared.UccMeshes.TryGetValue(id, out m)) shared.UccMeshes[id] = m = "";
        return m;
    }

    /// <summary>The weapon kind of an item (its subtype; on GMS2 the id-group kind, not the file's 0 or 16).</summary>
    public int WeaponSubtype(int id)
    {
        if (!shared.Subtypes.TryGetValue(id, out int st)) { FindItem(id); shared.Subtypes.TryGetValue(id, out st); }
        return st;
    }

    Ms2.Ui.Skills.WeaponActionTable WeaponActions => shared.WeaponActions ??= Ms2.Ui.Skills.WeaponActionTable.Load(packs);

    /// <summary>The ItemModel an item wears (its row's tool itemPreset redirect followed), null when it has none.</summary>
    public XElement WornModel(int itemId) => FindItem(itemId);

    /// <summary>The model name a slot's first model was built from on the look (a cap's hair variant or the folded ear and face,
    /// <see cref="VariantName"/>), null when the slot has no part.</summary>
    public string WornModelName(Node3D visual, EquipSlot slot) =>
        looks.TryGetValue(visual, out var l) && l.Parts.TryGetValue(slot, out var p) ? p.WornName : null;

    XElement FindModel(int id)
    {
        return ModelsOf(id / 100000).GetValueOrDefault(id);
    }

    Dictionary<int, XElement> ModelsOf(int prefix) =>
        docs.TryGetValue(prefix, out var byId) ? byId : docs[prefix] = TakeRead(TableKind.Models, prefix, () => ReadModels(packs, prefix));

    /// <summary>The ItemModel rows of an id prefix: itemmodel/{prefix}.xml, or GMS2's itempreset/ files. Any thread.</summary>
    static Dictionary<int, XElement> ReadModels(PackSet packs, int prefix)
    {
        var byId = new Dictionary<int, XElement>();
        string entry = $"itemmodel/{prefix}.xml";
        var x = packs.Exists("Xml", entry) ? PackXml.Parse(packs.Read("Xml", entry)) : Ms2.Formats.World.PerFileTable.ItemModels(packs, prefix);
        if (x != null)
            foreach (var e in x.Descendants("ItemModel"))
                if (int.TryParse((string)e.Attribute("id"), out int i)) byId[i] = e;
        return byId;
    }

    /// <summary>An asset's nif by its path (ModelPart::Load, itemdatastruct.cpp:287-303, loads the name as written): the Model
    /// pack of the folder after Data/Resource/Model/, the item one for a bare name. The lift items of the 180 and 181 groups
    /// (18000002's hammer, 18100005's train) name models of the Map pack.</summary>
    ModelData Nif(string xmlPath)
    {
        var (archive, entry, key) = NifKey(xmlPath);
        if (nifs.TryGetValue(key, out var md)) return md;
        // the model's textures sit in its own pack too (the lift train's ca_liftup_train_A01_M.dds in the Map pack): it is searched
        // after the item and texture packs, which keep their textures first
        if (Array.IndexOf(mb.TextureArchives, archive) < 0 && packs.Exists(archive, entry)) mb.TextureArchives = [.. mb.TextureArchives, archive];
        if (packs.Exists(archive, entry)) { md = mb.LoadModel(archive, entry); GearMainReads++; }
        return nifs[key] = md;
    }

    /// <summary>
    /// CEquipItem::FUN_1411dcda0 (@0x1411dcda0, equipitem.cpp:394) for an item not yet worn through this applier: some model of the
    /// item answers CNifModel / CKfmModel::vfunc_15 (<see cref="ModelData.HasShaderTexture(NifFile)"/>). The models are the item's
    /// ItemModel assets for the wearer's gender (as Apply picks them); a model that does not load answers false.
    /// </summary>
    readonly ModelTextureCache assetTexture = new();   // an asset name's answer: the nif is parsed once, scanned and dropped

    /// <summary>The parsed NIF of an item asset (a .nif, or the model a kfm names), for the shader texture test; null when it is not packed.</summary>
    NifFile TextureNif(string name)
    {
        string entry;
        if (name.EndsWith(".nif", StringComparison.Ordinal))
        {
            const string prefix = "Data/Resource/Model/Item/";
            entry = (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? name[prefix.Length..] : name).ToLowerInvariant();
        }
        else
        {
            var (kfmArchive, kfmEntry) = KfmOf(name);
            if (kfmEntry == null) return null;
            var kfm = KfmFile.LoadEntry(packs, kfmArchive, kfmEntry);
            entry = kfmEntry[..(kfmEntry.LastIndexOf('/') + 1)] + System.IO.Path.GetFileName(kfm.Nif.Replace('\\', '/')).ToLowerInvariant();
            if (kfmArchive != ItemArchive)
                return packs.Exists(kfmArchive, entry) ? NifFile.Load(mb.Spec, packs.Read(kfmArchive, entry)) : null;
        }
        return packs.Exists(ItemArchive, entry) ? NifFile.Load(mb.Spec, packs.Read(ItemArchive, entry)) : null;
    }

    public bool HasModelTexture(int itemId, int gender)
    {
        var im = FindItem(itemId);
        foreach (var slot in im?.Element("slots")?.Elements("slot") ?? Enumerable.Empty<XElement>())
        {
            var asset = slot.Elements("asset").FirstOrDefault(a => ForGender(a, gender));
            if (asset == null) continue;
            string name = ((string)asset.Attribute("name") ?? "").Trim();
            try
            {
                if (assetTexture.Has(name, () => TextureNif(name))) return true;
            }
            catch (Exception ex) { GD.PushWarning($"item {itemId}: {ex.Message}"); }
        }
        return false;
    }

    ArrayMesh Mesh(ModelMesh m) => meshes.TryGetValue(m, out var am) ? am : meshes[m] = mb.SharedMesh(m);

    /// <summary>A cap "Editable Mesh" or a hair "HR" mesh drawn with its morph <paramref name="morph"/> at weight <paramref name="w"/>
    /// (CapPlacementMath.MorphedPositions), one mesh per weight. A beauty shop slider makes a new weight per step: past
    /// <see cref="MorphMeshesKept"/> the table starts over (the meshes drawn stay on their nodes).</summary>
    (ModelMesh Mesh, ArrayMesh Drawn) MorphMesh(ModelMesh m, MorphAnim morph, float w)
    {
        if (morphMeshes.TryGetValue((m, w), out var made)) return made;
        if (morphMeshes.Count >= MorphMeshesKept) morphMeshes.Clear();
        var copy = m.WithPositions(CapPlacementMath.MorphedPositions(morph, w));
        return morphMeshes[(m, w)] = (copy, mb.SharedMesh(copy));
    }

    const int MorphMeshesKept = 256;

    /// <summary>The morph meshes made and kept (for the checks).</summary>
    public int MorphMeshCount => morphMeshes.Count;

    static bool ForGender(XElement asset, int gender) => AssetGender.Matches((string)asset.Attribute("gender"), gender);

    /// <summary>The server time (seconds) a worn item's expiry is checked against (CItem::IsExpired); 0 checks none.</summary>
    public Func<long> ServerNow = () => LiveSession.Instance?.ServerTime ?? 0;

    /// <summary>An item's data layer (ItemDataTable.WornLayer) for <see cref="WornEquips.Layer"/>; null when the data is missing.</summary>
    public Func<int, int?> WornLayerOf = LiveSession.WornLayer;

    /// <summary>The items a look draws (WornEquips.Drawn, the client's Lower / Expired tags and FUN_1411e2e40's per-slot pick):
    /// an item counts in the slot of every group of its model (CL+PA overalls, RH+LH weapons, OH = its own hand), the held item
    /// too: its LH group covers the worn left hand item (FUN_1411e46b0 over every group, WornEquips.WithHeld). An expired item
    /// is not usable (CanUseItem). A later item of the same layer takes the slots it shares with an earlier one (FUN_1411ec190).
    /// The tests are the wearer's (<see cref="BuiltLook.Rule"/>: the own player and the other players) when the look was applied
    /// with one: an item draws without a tag of its own and covers the items under it when PC::CanUseItem (pc.cpp:4683) passes it,
    /// so an item bound to another character still draws. Else the expiry alone (a body with no PC state behind it).
    /// <paramref name="coversOnly"/>: the item FUN_1411e1860 (equipment.cpp:816) finds, the top one CanUseItem passes.</summary>
    List<EquipItem> Drawn(IEnumerable<EquipItem> items, BuiltLook look, bool coversOnly = false)
    {
        var layer = WornLayerOf;
        var list = items as IReadOnlyList<EquipItem> ?? items.ToList();
        if (look?.Rule is { } rule)
            return WornEquips.Drawn(list, it => GroupSlots(it.Id), rule.Covers, it => WornEquips.Layer(it, layer), coversOnly ? null : rule.Shown);
        long now = ServerNow?.Invoke() ?? 0;
        return WornEquips.Drawn(list, it => GroupSlots(it.Id), it => !WornEquips.Expired(it, now), it => WornEquips.Layer(it, layer));
    }

    readonly Dictionary<int, EquipSlot[]> groupSlots = new();

    /// <summary>The slots of an item model's groups (CItem::GetEquipSlot: each group's type), read once per item.</summary>
    EquipSlot[] GroupSlots(int id)
    {
        if (groupSlots.TryGetValue(id, out var g)) return g;
        // an array and a count, not a List of the slot (a value type's List is compiled at the first item read)
        var l = new EquipSlot[4];
        int n = 0;
        foreach (var slot in FindItem(id)?.Element("slots")?.Elements("slot") ?? Enumerable.Empty<XElement>())
        {
            if (!Enum.TryParse<EquipSlot>((string)slot.Attribute("name"), true, out var s)) continue;
            bool seen = false;
            for (int i = 0; i < n; i++) seen |= l[i] == s;
            if (seen) continue;
            if (n == l.Length) { var grown = new EquipSlot[n * 2]; System.Array.Copy(l, grown, n); l = grown; }
            l[n++] = s;
        }
        var r = new EquipSlot[n];
        System.Array.Copy(l, r, n);
        return groupSlots[id] = r;
    }

    public Look.ColorPalettes Palettes;   // optional: default dye of items whose record has no colour

    /// <summary>One worn item's part of a character: the nodes it hung on the skeleton, what it hides on the body.</summary>
    sealed class Part
    {
        public EquipItem Item;
        public readonly List<MeshInstance3D> Meshes = new();
        public readonly List<(MeshInstance3D Mesh, MeshInstance3D Glow)> SiblingGlows = new();   // its built models' glow twins, which do not hide with their mesh by themselves
        public readonly List<string> Replaces = new();     // part names (sheathed targetnode) of its replace="1" assets
        public readonly List<string> Cuts = new();         // meshes it hides by name (itemmodel cutting)
        public readonly List<string> NodeNames = new();
        public readonly List<WeaponBinding> Bindings = new();   // its weapon hooks (a weapon's rig)
        public int Subtype;                                 // the weapon subtype of an RH / LH item
        public bool LinksLh;                                // an RH item whose model also has an LH group (bows, cannons, knuckles)    // node names of its models (a parent node of an idle effect can be one of these)
        public readonly List<SelfRoot> Roots = new();       // the nodes its self nodes place (GetRoots, equipmodel.cpp:906)
        public readonly List<(MeshInstance3D Node, ModelMesh Mesh)> Picks = new();   // its meshes with their file triangles (the cap pick)
        public readonly List<int> PickModel = new();        // which of its models (SelfRoot.ModelIndex) each of Picks belongs to
        public Look.WindGate Wind;                          // the look's wind gate (a cape swing's crawl skip)
        public float? CapScale;                             // the first model part's capscale (ModelPart +0x40, itemdatastruct.cpp:311)
        public List<PonyModel> PonyModels;                  // a hair's pony parts, in their order; null without one
        public Vec3 CapDeltaPos, CapDeltaRot;               // last FUN_1411ef2e0 pos/rot applied to capModels[0] (m_pos60 / m_pos6c)
        public float AppliedCapScale = 1f;                  // last vfunc_22 hair capscale applied to KFM roots
        public float CapMorphWeight = float.NaN;            // last SetMorphWeight m_f58 drawn on its "Editable Mesh" (NaN: the file's)
        public float HairWeight0 = float.NaN, HairWeight1 = float.NaN;   // last part scales drawn on its "HR" morph meshes (NaN: the file's)
        public Dictionary<MeshInstance3D, ModelMesh> Morphed;   // the positions its "HR" morph meshes draw (the cap pick's triangles)
        public Ms2.Ui.Items.ItemColorCycle Cycle;           // CItemExtraData multi-slot colour cycle (null for single-colour items)
        public List<ModelData> Models;                      // the files of its attached models (CEquipItem::GetModels), for the UGC meshes; null when not designable
        public List<MeshInstance3D> UgcMeshes;              // CItemUgcMeshContainer m_meshes: the meshes the UGC look goes on; null until one is found
        public string UgcKey;                               // the look key last put on UgcMeshes (null: the template's own texture)
        public string OwnName, WornName;                    // the first model's asset name, and the variant of it worn (VariantName)
        public readonly List<MeshInstance3D> CycleMeshes = new();      // meshes whose live override material is tinted on cycle ticks
        // the model's attach node (CreateAttachNode @0x141202ea0, equipmodel.cpp:1165-1210, m_spNode), which slot 0's idle
        // effect binds (FUN_141203570, equipmodel.cpp:1241): the node it is on and its place there (FxAttach), made when an
        // effect needs it (SlotHost); the first model's file, self node and own skeleton (null for a rigid nif), so the
        // effect's parentNode is looked up in the self nodes' subtree (SlotNode). FxBone: the body bone the attach node is on
        // when no mesh placed it (a mesh-less nif, Empty.nif), the attach node then made on that bone (SlotHost). FxOwnerGraph:
        // a replace="1" asset, which has no attach node (CNifModel::vfunc_13 never calls CreateAttachNode), so slot 0 binds
        // the owner's scene graph (SlotOrOwnerEffectOf)
        public Node3D FxParent; public Transform3D FxAttach;
        public ModelData FxModel; public string FxSelf; public Skeleton3D FxBones; public string FxBone; public bool FxOwnerGraph;
        public KfmBuilt LastKfm;                            // the kfm model AttachKfm built last
        public readonly List<PonyPart> Ponies = new();      // a hair's pony parts (HidePony)
        public readonly List<CapFile> CapFiles = new();     // a cap's models, which HidePony tests the pony parts against
    }

    /// <summary>
    /// A node a worn model's self node (a root of the model, GetRoots @equipmodel.cpp:906) places: the node's transform on its
    /// attach node is <c>Prefix * Local * Rel</c>, where Prefix is the target node's offset and the dummy (the attach node),
    /// Local the root's own local transform and Rel the node relative to the root. Nodes of one root share its Key.
    /// A kfm model's self node is a bone of the model's own skeleton (<see cref="Bones"/>, <see cref="Bone"/> &gt;= 0, parentless
    /// there, AttachKfm): its "transform" is the bone's rest and pose, in the space of that skeleton, which stands at the
    /// attach node (CKfmModel::vfunc_12 hangs the self node under the attach node, kfmmodel.cpp:518-544, and GetRoots returns
    /// it, equipmodel.cpp:906). A kfm model's skinned self mesh moves the built model's root node, which holds its skeleton
    /// (Rel = Skeleton Transform with the Model node's turn undone, AttachKfm); <see cref="Mesh"/> is then that mesh and
    /// <see cref="Drawn"/> its built node.
    /// </summary>
    sealed class SelfRoot
    {
        public string Key; public Node3D Node; public Transform3D Prefix, Local, Rel;
        public Skeleton3D Bones; public int Bone = -1;
        public ModelMesh Mesh; public MeshInstance3D Drawn;
        public int ModelIndex; public bool IsKfm;
    }

    /// <summary>A hair's pony part: its asset, the roots the hair data places (<see cref="HairPlacement.Of"/>) and its swing,
    /// which takes <c>RestScale</c> (the self node's own scale; 0 when the chain does not hang under it) into its scale.</summary>
    sealed class PonyModel
    {
        public XElement Asset; public int Index;
        public readonly List<SelfRoot> Roots = new();
        public Look.ChainSwing Swing; public double RestScale;
        public HairPlacement.Pose At;
    }

    /// <summary>A root's transform on its attach node: the node's local transform, or the self bone's pose.</summary>
    static Transform3D LocalOf(SelfRoot r) => r.Bone >= 0 ? r.Bones.GetBonePose(r.Bone) : r.Node.Transform;

    /// <summary>Sets a root's transform on its attach node (a self bone's rest and pose together, as AttachKfm sets them).</summary>
    static void SetLocal(SelfRoot r, Transform3D t)
    {
        if (r.Bone < 0) { r.Node.Transform = t; return; }
        r.Bones.SetBoneRest(r.Bone, t);
        r.Bones.SetBonePosePosition(r.Bone, t.Origin);
        r.Bones.SetBonePoseRotation(r.Bone, t.Basis.GetRotationQuaternion());
        r.Bones.SetBonePoseScale(r.Bone, t.Basis.Scale);
    }

    /// <summary>The space a root's transform is in (its parent node's, or its skeleton's), in <paramref name="skel"/>'s space.</summary>
    static Transform3D ParentInSkeleton(SelfRoot r, Skeleton3D skel) => InSkeleton(r.Bone >= 0 ? r.Bones : r.Node.GetParent(), skel);

    /// <summary>What the last cap placement of a look did, for the cap census: the cap's root groups, how many the pick moved
    /// onto the hair and how many fell back to the capTransform, whether the hair had no mesh to pick and a capTransform.
    /// <see cref="SkinnedSelf"/>: each placed skinned self mesh of a kfm cap with the self node's world as the client sets it
    /// (attach node * Prefix * the placed local, in the character skeleton's space), its mesh and its built node.</summary>
    public sealed class CapPlacement
    {
        public int Roots, Hits, Fallbacks;
        public bool HairEmpty, HairTransform;
        public readonly List<(Transform3D SelfWorld, ModelMesh Mesh, MeshInstance3D Drawn)> SkinnedSelf = new();
    }

    /// <summary>The last cap placement of an applied character; null when its cap was not placed (no capAttach cap, no hair).</summary>
    public CapPlacement CapOf(Node3D visual) => looks.TryGetValue(visual, out var l) ? l.Cap : null;

    /// <summary>The drawn meshes of a slot's worn item with their file meshes (the worn glow census); empty for a bare slot.</summary>
    public IReadOnlyList<(MeshInstance3D Node, ModelMesh Mesh)> MeshesOf(Node3D visual, EquipSlot slot) =>
        looks.TryGetValue(visual, out var l) && l.Parts.TryGetValue(slot, out var p) ? p.Picks : Array.Empty<(MeshInstance3D, ModelMesh)>();

    /// <summary>What a built character keeps so one slot can change without rebuilding the body.</summary>
    sealed class BuiltLook
    {
        public Skeleton3D Skel; public ModelData Body; public int Gender;
        public Rgba? Skin, Shade;
        public List<MeshInstance3D> BodyNodes; public Dictionary<MeshInstance3D, bool> BodyShown;
        public readonly Dictionary<EquipSlot, Part> Parts = new();
        public Dictionary<EquipSlot, WornEquips.SlotKey> Keys = new();
        public CapPlacement Cap;
        /// <summary>The visible item per slot the parts are built from (the worn cap picks the hair, ear and face variants).</summary>
        public List<EquipItem> Shown = new();
        /// <summary>The wearer's tests the tags of CEquipment::FUN_1411e46b0 (equipment.cpp:1283-1325) ask: the item's own Expired /
        /// PCBang / VIP tags and PC::CanUseItem (pc.cpp:4683) for the Lower tag under it; null for a body with no PC state (the expiry alone).</summary>
        public Ms2.Ui.Hud.PcItemUse.WornRule Rule;
        /// <summary>The cap the ear fold reads while a Customize tag hides it (Customize::Equipment::HideSlot, customize.cpp:1387-1399):
        /// the tag hides the cap's models, but FUN_1411e1860(6, 6, 0) (equipment.cpp:816-831) asks only PC::CanUseItem (pc.cpp:4683,
        /// no tag test), so FUN_1411eacf0 (equipment.cpp:2309-2350) still folds the ears by it. Null while no worn cap is hidden.</summary>
        public EquipItem FoldCap;
        /// <summary>The cap FUN_1411eb3c0 (equipment.cpp:2355-2365) picks the hair's variant by: FUN_1411e1860(6, 6, 0) (the top cap
        /// PC::CanUseItem passes, whatever draws above it), and only when it carries no tag (FUN_1411dc670). Null without one.</summary>
        public EquipItem HairCap;
        /// <summary>The held item worn on layer 5 (HeldItem.WornEquip), null without one, and the worn right and left hand
        /// types under it (PC::FUN_141655ee0), which PC::FUN_141658150 still reads for the left hand.</summary>
        public EquipItem Held; public int WornRhSubtype, WornLhSubtype;
        /// <summary>Every worn item of both layers (the outfit's layer 0 item under a skin, for the enchant glow).</summary>
        public List<EquipItem> Worn = new();
        /// <summary>The enchant glow nodes hung on the weapons' Point01 nodes (<see cref="PlayEnchantGlows"/>).</summary>
        public readonly List<Node3D> GlowNodes = new();
        /// <summary>The glow file each slot's glow was made from by the last <see cref="PlayEnchantGlows"/> (none while off).</summary>
        public readonly Dictionary<EquipSlot, string> GlowNifs = new();
        /// <summary>The wearer's wind gate the look's cape swings read (<see cref="SetWindStill"/>), kept across applies.</summary>
        public Look.WindGate Wind;
        /// <summary>The pc's models are tagged hidden (<see cref="SetItemEffectsShown"/>), kept across applies: CEquipModel::
        /// FUN_141203660 (equipmodel.cpp:1267-1270) makes no effect while a hide tag is on (vfunc_20 0: it only marks m_b111),
        /// so no idle, stance or glow effect starts until the show plays them.</summary>
        public bool EffectsHidden;
    }
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<Node3D, BuiltLook> looks = new();

    /// <summary>EquipModelWindApplier::OnTick (equipmodelforceapplier.cpp:171) gives no gust while the wearer's state is
    /// StateCrawl (GetCurStateId 3): <paramref name="still"/> tells the look's cape swings so (the PC's state).
    /// Call after <see cref="Apply"/>; later applies of the same visual keep it.</summary>
    public void SetWindStill(Node3D visual, Func<bool> still)
    {
        if (looks.TryGetValue(visual, out var l)) l.Wind.Still = still;
    }

    /// <summary>Models hung on a character (and their idle effects) that the last Apply / Reapply left: for the leak checks.</summary>
    public int HungNodes(Node3D visual) => looks.TryGetValue(visual, out var l) ? l.Parts.Values.Sum(p => p.Meshes.Count) : 0;

    /// <summary>The worn face item (slot FA) when its model hung parts on the look (PC::vfunc_69's test, pc.cpp:3096-3101),
    /// else 0.</summary>
    public int FaceItem(Node3D visual) =>
        looks.TryGetValue(visual, out var l) && l.Parts.TryGetValue(EquipSlot.FA, out var p) && p.Meshes.Count > 0 ? p.Item.Id : 0;

#if MS2_TESTHOOKS
    /// <summary>The wearer's tests an applied character keeps (<see cref="BuiltLook.Rule"/>), null for a body with no PC state or not applied here.</summary>
    public Ms2.Ui.Hud.PcItemUse.WornRule RuleOf(Node3D visual) => looks.TryGetValue(visual, out var l) ? l.Rule : null;

    /// <summary>The item whose model is built in a slot of an applied character (meshes on the look), else 0.</summary>
    public int BuiltItem(Node3D visual, EquipSlot slot) =>
        looks.TryGetValue(visual, out var l) && l.Parts.TryGetValue(slot, out var p) && p.Meshes.Count > 0 ? p.Item.Id : 0;
#endif

    /// <summary>Dresses a body. <paramref name="tagged"/>: the worn items a Customize tag hides (Customize::Equipment::HideSlot), left
    /// out of <paramref name="items"/>; they draw nothing, but the ear fold still reads a hidden cap (<see cref="BuiltLook.FoldCap"/>).</summary>
    public void Apply(Node3D visual, ModelData body, int gender, IEnumerable<EquipItem> items, Rgba? skinColor = null, Rgba? skinShade = null,
        EquipItem held = null, IReadOnlyList<EquipItem> tagged = null, Ms2.Ui.Hud.PcItemUse.WornRule rule = null)
    {
        var skel = visual.GetNode<Skeleton3D>("Model/" + ModelBuilder.SkeletonName);
        // dressed before: the last look's models and glows come off first (as Reapply frees a changed slot's), and the body
        // meshes are the ones it kept, read as they were before it hid them; else each Apply leaves its parts beside the new ones
        bool again = looks.TryGetValue(visual, out var before) && before.Skel == skel;
        if (again) Undress(before);
        var bodyNodes = again ? before.BodyNodes.Where(GodotObject.IsInstanceValid).ToList()
            : skel.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>().ToList();
        var look = new BuiltLook { Skel = skel, Body = body, Gender = gender, Skin = skinColor, Shade = skinShade, BodyNodes = bodyNodes,
            BodyShown = bodyNodes.ToDictionary(n => n, n => again && before.BodyShown.TryGetValue(n, out var shown) ? shown : n.Visible),
            Rule = rule };
        look.Wind = before?.Wind ?? new Look.WindGate();
        look.EffectsHidden = before?.EffectsHidden == true;
        if (rule == null && before != null) look.Rule = before.Rule;   // dressed again: the same wearer
        looks.AddOrUpdate(visual, look);
        stances.GetOrCreateValue(visual).Owner = this;    // the stance swaps this look's effects (SetBattleStance)
        items = WithHeld(look, items, held);
        Skin(look, bodyNodes);       // the body takes the skin colour pair too (every mesh drawn with the skin material)
        var list = Drawn(items, look);
        look.Shown = list;
        (look.FoldCap, look.HairCap) = FoldCapOf(items, tagged, look);
        foreach (var item in list) AddPart(look, item);
        Hide(look);
        WeightHair(look);   // before the cap pick: the hair model morphed when it loaded (CNifModel::vfunc_6)
        PlaceCap(look);
        HidePony(look);     // behind the cap placement, as FUN_1411e6ab0 runs it (equipment.cpp:1725)
        look.Keys = WornEquips.Shown(list);
        look.Worn = items as List<EquipItem> ?? items.ToList();
        SaveRig(visual, look);
        ApplySkinDecal(look, list);
        ApplyUgcLooks(look);
        SpawnCost.Enter(SpawnCost.Part.ItemEffects);
        PlayIdleEffects(visual, look, items);
        PlayEnchantGlows(visual, look, EnchantEffectShown());
        SpawnCost.Leave();
        Ms2Godot.FieldShadows.Recast(visual);   // a body dressed again after its casters were cleared
        BoostMaterials.Swapped(visual);         // a colour boost running on the body gathers the meshes put on
    }

    /// <summary>
    /// The per-slot path for a put-on / put-off of an applied character: only the slots whose item changed are rebuilt
    /// (CEquipment::FUN_1411e36e0 resets and re-stores the slot's items, FUN_1411e3bd0 clears them, then RefreshModel
    /// rebuilds the merged model; here the other slots keep their nodes). The old nodes are freed (QueueFree), the body
    /// is not rebuilt, and the hidden body and item meshes are worked out again from the parts that remain.
    /// <see cref="SlotsRebuilt"/> holds the number of slots rebuilt; false when the character was not applied by this applier.
    /// <paramref name="reshaped"/>: a worn item was only moved, turned or sized by its controller, which places the cap again and
    /// nothing else (CCapRotationController::vfunc_33 @0x140b01870, caprotationcontroller.cpp:387-396: FUN_1411e5c10 without
    /// FUN_1411ed270), so a pony part stays hidden or drawn as it is until the item's update comes (equipitem.cpp:483-495).
    /// </summary>
    public bool Reapply(Node3D visual, IEnumerable<EquipItem> items, EquipSlot? force = null, EquipItem held = null,
        IReadOnlyList<EquipItem> tagged = null, bool reshaped = false)
    {
        if (!looks.TryGetValue(visual, out var look) || !GodotObject.IsInstanceValid(visual)) return false;
        items = WithHeld(look, items, held);
        var list = Drawn(items, look);
        var now = WornEquips.Shown(list);
        var slots = WornEquips.Changed(look.Keys, now);
        if (force is { } f && WornEquips.DrawsModel(f) && !slots.Contains(f)) slots.Add(f);
        look.Shown = list;
        (look.FoldCap, look.HairCap) = FoldCapOf(items, tagged, look);
        // a cap or hair put on or off changes the model the hair, the ears and the face wear (FUN_1411e6ab0 runs FUN_1411eacf0 and
        // FUN_1411eb3c0 again): a kept part whose variant changed is rebuilt with the slots that changed
        foreach (var dep in VariantSlots)
            if (!slots.Contains(dep) && look.Parts.TryGetValue(dep, out var kept) && kept.OwnName != null
                && VariantName(look, kept.Item, kept.OwnName) != kept.WornName) slots.Add(dep);
        SlotsRebuilt = slots.Count;
        if (slots.Count == 0)
        {
            // No model changed (an enchant result, an item under a skin taken off or put on): the worn items still change,
            // and with them the glow, as CEquipItem::FUN_1411dd280 (equipitem.cpp:499-518) refreshes it on the kept models.
            look.Worn = items as List<EquipItem> ?? items.ToList();
            foreach (var item in list)
                if (look.Parts.TryGetValue(item.Slot, out var part)) part.Item = item;
            WeightHair(look);   // a hair size edit keeps the model: CNifModel::vfunc_16 runs vfunc_10 again on it
            PlacePonies(look);  // and its pony parts: the hair data's place, turn and size again (CKfmModel::FUN_141440bc0)
            // and a cap's: CEquipItem::FUN_1411dd1c0 (equipitem.cpp:483-495, from OnItemUpdate) runs FUN_1411dd090
            // (equipitem.cpp:455-460), the cap placement CEquipment::FUN_1411e5c10 again, so an m_f58 or pos/rot edit
            // redraws the "Editable Mesh" morph (equipment.cpp:2829-2834) and moves the cap
            PlaceCap(look);
            if (!reshaped) HidePony(look);
            SyncEnchantGlows(visual, look, EnchantEffectShown());
            ApplySkinDecal(look, list);     // a makeup item draws no model: its change lands here
            ApplyUgcLooks(look);            // the kept item's look may have come or changed (ApplyUgcImage on OnItemUpdate)
            BoostMaterials.Swapped(visual);
            return true;
        }
        var model = visual.GetNodeOrNull<Node3D>("Model");
        var namesBefore = NodeNamesOf(look);
        foreach (var slot in slots)
        {
            if (look.Parts.Remove(slot, out var old)) FreeNodes(look, old);
            // the effects go by the id the slot was built from: an item with no model entry has no Part but may have an idle effect
            if (model != null && look.Keys.TryGetValue(slot, out var was)) FreeEffects(model, was.Id);
            var item = list.FirstOrDefault(i => i.Slot == slot);
            if (item != null) AddPart(look, item);
        }
        Hide(look);
        WeightHair(look);   // before the cap pick: the hair model morphed when it loaded (CNifModel::vfunc_6)
        PlaceCap(look);
        HidePony(look);
        // the effects after every changed slot is built, against this character's nodes only (as a fresh Apply)
        if (model != null)
        {
            var names = NodeNamesOf(look);
            if (!names.SetEquals(namesBefore)) PlayIdleEffects(visual, look, list);     // an unchanged item's parentNode may have come or gone
            else foreach (var slot in slots)
                if (list.FirstOrDefault(i => i.Slot == slot) is { } it) IdleEffectsOf(model, look, it, names, InBattleStance(visual));
        }
        SaveRig(visual, look);
        ApplySkinDecal(look, list);
        ApplyUgcLooks(look);
        look.Keys = now;
        look.Worn = items as List<EquipItem> ?? items.ToList();
        PlayEnchantGlows(visual, look, EnchantEffectShown());
        Ms2Godot.FieldShadows.Recast(visual);   // the rebuilt parts out of the sun's shadow too, where the model's casters are off
        BoostMaterials.Swapped(visual);         // a colour boost running on the body gathers the meshes put on and lets the freed ones go
        return true;
    }

    /// <summary>
    /// CKfmModel::FUN_141440bc0 (@0x141440bc0, kfmmodel.cpp:942-967) on the worn hair's pony parts: each part's self nodes take
    /// the hair data's place, turn and size, as at the build (<see cref="AttachKfm"/>). Only a part whose values changed is set.
    /// </summary>
    void PlacePonies(BuiltLook look)
    {
        if (!look.Parts.TryGetValue(EquipSlot.HR, out var hair) || hair.PonyModels == null || hair.Item is not { } item) return;
        var customize = FindItem(item.Id)?.Element("customize");
        var pick = HairPlacement.Pick.ForItem(item.Uid, item.Id);
        foreach (var p in hair.PonyModels)
        {
            var at = HairPlacement.Of(p.Asset, customize, item.Appearance, p.Index, pick);
            if (at == p.At) continue;
            if (at.Scale != p.At.Scale && p.RestScale > 0) p.Swing?.SetPartScale((float)(at.Scale / p.RestScale));
            p.At = at;
            var xf = PonyLocal(at);
            foreach (var r in p.Roots)
                if (GodotObject.IsInstanceValid(r.Node)) SetLocal(r, r.Prefix * xf * r.Rel);
        }
    }

    // efd::Matrix3::FromEulerAnglesXYZ = MakeXRotation(x) * MakeYRotation(y) * MakeZRotation(z), and Gamebryo's
    // Make*Rotation turn clockwise (MakeXRotation puts +sin at [1][2]: Foundation/efd/Win32/Matrix3_Win32.cpp:76-107,
    // 1146-1154), so each angle is the negated counter-clockwise turn
    static Transform3D PonyLocal(HairPlacement.Pose at) =>
        ModelBuilder.ToGodot(new Xform(at.Position, DummyWorld.EulerXyz(at.RotationDeg.X, at.RotationDeg.Y, at.RotationDeg.Z), at.Scale));

    /// <summary>
    /// CNifModel::vfunc_10 (@0x141565ae0, nifmodel.cpp:195-207; CKfmModel::vfunc_10, kfmmodel.cpp:454-473) on the worn hair:
    /// its meshes named "HR:0" and "HR0:0" take part scale 0 and "HR1:1" part scale 1 as their morph weight
    /// (HairMorphMath.PartScale, the item's CHairExtraData m_fScale). The client runs it when the model loads (vfunc_6) and when
    /// a part scale changes (vfunc_16): here on a build and on each Reapply, drawing again only when a scale changed.
    /// </summary>
    void WeightHair(BuiltLook look)
    {
        if (!look.Parts.TryGetValue(EquipSlot.HR, out var hair) || hair.Item == null) return;
        XElement row = null;
        float w0 = 0, w1 = 0;
        bool read = false;
        foreach (var (mi, m) in hair.Picks)
        {
            if (m.HairMorph == null || !GodotObject.IsInstanceValid(mi)) continue;
            if (!read)
            {
                row = FindItem(hair.Item.Id);
                var pick = HairPlacement.Pick.ForItem(hair.Item.Uid, hair.Item.Id);
                var slot = row?.Element("slots")?.Element("slot");
                w0 = HairMorphMath.PartScale(slot, row?.Element("customize"), hair.Item.Appearance, 0, pick);
                w1 = HairMorphMath.PartScale(slot, row?.Element("customize"), hair.Item.Appearance, 1, pick);
                if (w0.Equals(hair.HairWeight0) && w1.Equals(hair.HairWeight1)) return;
                read = true;
            }
            var (copy, drawn) = MorphMesh(m, m.HairMorph, HairMorphMath.PartOf(m.FileName) == 1 ? w1 : w0);
            ModelBuilder.SetDrawnMesh(mi, drawn);   // its glow and shadow twins draw the morph too
            (hair.Morphed ??= new())[mi] = copy;
        }
        if (read) (hair.HairWeight0, hair.HairWeight1) = (w0, w1);
    }

    /// <summary>
    /// CEquipment::FUN_1411e5c10 (@0x1411e5c10, equipment.cpp:2794-2917), which FUN_1411e6ab0 (equipment.cpp:1716-1726) runs
    /// each time the character's models are on:
    /// - A cap without capAttach (equipment.cpp:2824-2836, FUN_1411ef2e0 @0x1411ef2e0, :2450) multiplies its first model's
    ///   roots on the right by kDelta from CCapExtraData m_kCapPos[0] / m_kCapRot[0] (Appearance[6..11]) relative to the
    ///   previously applied pos/rot, and applies hair capscale (vfunc_22) on KFM roots only (CKfmModel::vfunc_22 sets the
    ///   entity scale property 0x2d7cad2d, kfmmodel.cpp:696-701; CEquipModel::vfunc_22 on NIF models only stores m_fScale44,
    ///   equipmodel.cpp:468-471). SetMorphWeight(spRoot, "Editable Mesh", pRecord->m_f58) on every root of every cap model
    ///   (equipment.cpp:2829-2834) draws the "Editable Mesh" morph at weight m_f58 (CapPlacementMath.MorphedPositions).
    /// - A cap with capAttach sits on the worn hair (slot HR) using capTransform and a ray pick against the hair meshes.
    /// </summary>
    void PlaceCap(BuiltLook look)
    {
        look.Cap = null;
        if (!look.Parts.TryGetValue(EquipSlot.CP, out var cap) || cap.CapScale == null) return;
        if (!look.Parts.TryGetValue(EquipSlot.HR, out var hair) || hair.CapScale is not { } fScale) return;
        var roots = cap.Roots.Where(r => GodotObject.IsInstanceValid(r.Node)).GroupBy(r => r.Key).ToList();
        if (!CapAttach(FindItem(cap.Item.Id)?.Element("customize")))
        {
            // CEquipment::FUN_1411ef2e0 (@0x1411ef2e0, equipment.cpp:2450, :2824-2836): capModels[0] only, idempotent across Reapply.
            var pos = cap.Item.Appearance is { Length: >= 12 } a ? new Vec3(a[6], a[7], a[8]) : default;
            var rot = cap.Item.Appearance is { Length: >= 12 } b ? new Vec3(b[9], b[10], b[11]) : default;
            if (pos != cap.CapDeltaPos || rot != cap.CapDeltaRot)
            {
                var delta = ModelBuilder.ToGodot(CapPlacementMath.LocalDelta(cap.Item.Appearance, cap.CapDeltaPos, cap.CapDeltaRot));
                foreach (var g in roots)
                    foreach (var r in g)
                    {
                        if (r.ModelIndex != 0) continue;
                        var cur = r.Prefix.AffineInverse() * LocalOf(r) * r.Rel.AffineInverse();
                        SetLocal(r, r.Prefix * (cur * delta) * r.Rel);
                    }
                cap.CapDeltaPos = pos;
                cap.CapDeltaRot = rot;
            }
            // CKfmModel::vfunc_22 (kfmmodel.cpp:696-701): scale KFM roots idempotently by fScale / cap.AppliedCapScale.
            if (fScale > 0f && MathF.Abs(fScale - cap.AppliedCapScale) > 1e-5f)
            {
                float ratio = fScale / cap.AppliedCapScale;
                var scaleXform = new Transform3D(Basis.Identity.Scaled(new Vector3(ratio, ratio, ratio)), Vector3.Zero);
                foreach (var g in roots)
                    foreach (var r in g)
                    {
                        if (!r.IsKfm) continue;
                        var cur = r.Prefix.AffineInverse() * LocalOf(r) * r.Rel.AffineInverse();
                        SetLocal(r, r.Prefix * (cur * scaleXform) * r.Rel);
                    }
                cap.AppliedCapScale = fScale;
            }
            // SetMorphWeight (equipment.cpp:2833): every cap mesh named "Editable Mesh" with a fixed-weight morph (ModelMesh.CapMorph)
            float w = CapPlacementMath.MorphWeight(cap.Item.Appearance);
            if (!w.Equals(cap.CapMorphWeight))
            {
                foreach (var (mi, m) in cap.Picks)
                    if (m.CapMorph != null && GodotObject.IsInstanceValid(mi)) ModelBuilder.SetDrawnMesh(mi, MorphMesh(m, m.CapMorph, w).Drawn);
                cap.CapMorphWeight = w;
            }
            look.Cap = new CapPlacement { Roots = roots.Count };
            return;
        }
        var capTransform = CapTransformOf(FindItem(hair.Item.Id)?.Element("customize"));
        var done = look.Cap = new CapPlacement { Roots = roots.Count, HairTransform = capTransform != null };
        if (capTransform is { } ct)
        {
            var k = CapLocal(fScale, ct.Rot, ct.Pos);
            var a = cap.Item.Appearance;
            if (a is { Length: >= 12 })
            {
                if (a[9] != 0 || a[10] != 0 || a[11] != 0)
                    k.Basis = ModelBuilder.ToGodot(new Xform(new Vec3(0, 0, 0), DummyWorld.EulerXyz(a[9], a[10], a[11]), fScale)).Basis;
                if (a[6] != 0 || a[7] != 0 || a[8] != 0) k.Origin = new Vector3(a[6], a[7], a[8]);
            }
            foreach (var g in roots) foreach (var r in g) SetLocal(r, r.Prefix * k * r.Rel);
        }
        foreach (var g in roots)
        {
            var first = g.First();
            var onAttach = ParentInSkeleton(first, look.Skel) * first.Prefix;
            var world = onAttach * first.Prefix.AffineInverse() * LocalOf(first) * first.Rel.AffineInverse();
            var dir = world.Basis.Orthonormalized() * new Vector3(0, 0, -1);
            var origin = world.Origin - dir * 400f;
            Transform3D? local = null;
            if (PickMeshes(hair, look.Skel, origin, dir, out var hit, out bool empty))
            {
                local = onAttach.AffineInverse() * new Transform3D(world.Basis, hit);
                done.Hits++;
            }
            else if (!empty)
            {
                local = capTransform is { } ct2 ? CapLocal(fScale, ct2.Rot, ct2.Pos) : new Transform3D(Basis.Identity.Scaled(new Vector3(fScale, fScale, fScale)), Vector3.Zero);
                done.Fallbacks++;
            }
            done.HairEmpty |= empty;
            if (local is { } l)
                foreach (var r in g)
                {
                    SetLocal(r, r.Prefix * l * r.Rel);
                    if (r.Mesh != null) done.SkinnedSelf.Add((onAttach * l, r.Mesh, r.Drawn));
                }
        }
    }

    /// <summary>{fScale, FromEulerAnglesXYZ(rotation in radians), position}: the root transform of a cap on a hair.</summary>
    static Transform3D CapLocal(float scale, double[] rot, double[] pos)
    {
        const double toDeg = 180.0 / 3.1415927f;     // EulerXyz turns degrees back with the client's float pi
        return ModelBuilder.ToGodot(new Xform(new Vec3(pos[0], pos[1], pos[2]), DummyWorld.EulerXyz(rot[0] * toDeg, rot[1] * toDeg, rot[2] * toDeg), scale));
    }

    /// <summary>ItemModelHead capAttach (customize@capAttach; GMS2 customize/CP@attach).</summary>
    static bool CapAttach(XElement customize) =>
        (string)customize?.Attribute("capAttach") == "1" || (string)customize?.Element("CP")?.Attribute("attach") == "1";

    /// <summary>The customize capTransform (MsTransform::LoadXml @0x1405468d0: position, rotation; GMS2 customize/CP/transform), null when absent.</summary>
    static (double[] Pos, double[] Rot)? CapTransformOf(XElement customize)
    {
        var t = customize?.Element("capTransform") ?? customize?.Element("CP")?.Element("transform");
        return t == null ? null : (Floats((string)t.Attribute("position")), Floats((string)t.Attribute("rotation")));
    }

    /// <summary>ModelPart's capscale (itemdatastruct.cpp:311), 1 when the asset has none.</summary>
    static float CapScaleOf(XElement asset) =>
        float.TryParse((string)asset.Attribute("capscale"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float f) ? f : 1f;

    /// <summary>A node's transform in the space of <paramref name="skel"/>, a bone attachment standing at its bone's pose.</summary>
    static Transform3D InSkeleton(Node n, Skeleton3D skel)
    {
        var t = Transform3D.Identity;
        while (n != null && n != skel)
        {
            if (n is BoneAttachment3D ba && ba.GetParent() is Skeleton3D s)
            {
                int b = s.FindBone(ba.BoneName);
                BakedPlayer.Pose(s);   // a baked body's skeleton holds the bake's pose only once posed
                if (b >= 0) t = s.GetBoneGlobalPose(b) * t;
                n = s;
                continue;
            }
            if (n is Node3D n3) t = n3.Transform * t;
            n = n.GetParent();
        }
        return t;
    }

    /// <summary>
    /// FUN_141424d00's pick over a part's meshes in the skeleton's space: the front-facing triangle hits of the ray, the nearest
    /// to the origin in <paramref name="nearest"/> (the first of equals, as equipment.cpp:2878-2884 keeps it).
    /// <paramref name="empty"/> is false when the part has any mesh to test.
    /// </summary>
    static bool PickMeshes(Part part, Skeleton3D skel, Vector3 origin, Vector3 dir, out Vector3 nearest, out bool empty)
    {
        empty = true; nearest = default;
        bool any = false; float best = 0;
        foreach (var (mi, file) in part.Picks)
        {
            if (!GodotObject.IsInstanceValid(mi) || mi.IsQueuedForDeletion()) continue;
            empty = false;
            var m = part.Morphed != null && part.Morphed.TryGetValue(mi, out var drawn) ? drawn : file;   // a hair morph: what it draws
            if (m.Positions == null || m.Indices == null) continue;
            var p = SkeletonPositions(mi, m, skel);
            for (int i = 0; i + 2 < m.Indices.Length; i += 3)
            {
                if (!IntersectFront(origin, dir, p[m.Indices[i]], p[m.Indices[i + 1]], p[m.Indices[i + 2]], out var hit)) continue;
                float d = (hit - origin).Length();
                if (!any || best > d) { nearest = hit; best = d; }
                any = true;
            }
        }
        return any;
    }

    /// <summary>The skeleton a skinned mesh is drawn by; null for a rigid one.</summary>
    static Skeleton3D SkinOf(MeshInstance3D mi, ModelMesh m) =>
        m.Skinned && mi.Skin != null && m.Joints != null && m.Weights != null ? mi.GetNodeOrNull<Skeleton3D>(mi.Skeleton) : null;

    /// <summary>What a skin's bind <paramref name="j"/> does to a vertex, in its skeleton's space.</summary>
    static Transform3D BindPose(Skin skin, Skeleton3D s, int j)
    {
        int b = skin.GetBindBone(j);
        return (b >= 0 && b < s.GetBoneCount() ? s.GetBoneGlobalPose(b) : Transform3D.Identity) * skin.GetBindPose(j);
    }

    /// <summary>A mesh's vertices in the skeleton's space as drawn (a skinned one through its skeleton's pose and binds).</summary>
    static Vector3[] SkeletonPositions(MeshInstance3D mi, ModelMesh m, Skeleton3D skel)
    {
        var o = new Vector3[m.Positions.Length / 3];
        SkeletonPositions(mi, m, skel, o);
        return o;
    }

    /// <summary>The same into an array of the caller's, which may be longer than the mesh.</summary>
    static void SkeletonPositions(MeshInstance3D mi, ModelMesh m, Skeleton3D skel, Vector3[] o)
    {
        int nv = m.Positions.Length / 3;
        if (SkinOf(mi, m) is { } s)
        {
            var skin = mi.Skin;
            var toSkel = InSkeleton(s, skel);
            var mats = new Transform3D[skin.GetBindCount()];
            BakedPlayer.Pose(s);   // a baked body's skeleton holds the bake's pose only once posed
            for (int j = 0; j < mats.Length; j++) mats[j] = toSkel * BindPose(skin, s, j);
            var joints = ModelBuilder.JointMap(m)?.Compact ?? m.Joints;   // the skin's bind indices (ModelBuilder.BuildMesh)
            for (int v = 0; v < nv; v++)
            {
                var pos = new Vector3(m.Positions[v * 3], m.Positions[v * 3 + 1], m.Positions[v * 3 + 2]);
                var acc = Vector3.Zero;
                for (int k = 0; k < 4; k++)
                {
                    float w = m.Weights[v * 4 + k];
                    int j = joints[v * 4 + k];
                    if (w != 0 && j >= 0 && j < mats.Length) acc += mats[j] * pos * w;
                }
                o[v] = acc;
            }
            return;
        }
        var t = InSkeleton(mi, skel);
        for (int v = 0; v < nv; v++) o[v] = t * new Vector3(m.Positions[v * 3], m.Positions[v * 3 + 1], m.Positions[v * 3 + 2]);
    }

    /// <summary>NiCollisionUtils::IntersectTriangle (NiCollisionUtils.inl:73) with culling: a front face (det at least the
    /// tolerance) hit at r >= 0 along the ray.</summary>
    static bool IntersectFront(Vector3 origin, Vector3 dir, Vector3 v1, Vector3 v2, Vector3 v3, out Vector3 hit)
    {
        const float tolerance = 1e-05f, epsilon = 1e-10f;
        hit = default;
        var e1 = v2 - v1; var e2 = v3 - v1;
        var pt = dir.Cross(e2);
        float det = e1.Dot(pt);
        if (det < tolerance) return false;
        var sv = origin - v1;
        float s = sv.Dot(pt);
        if (s < -epsilon || s > det) return false;
        var q = sv.Cross(e1);
        float t = dir.Dot(q);
        if (t < -epsilon || s + t > det) return false;
        float r = e2.Dot(q);
        if (r < -epsilon) return false;
        hit = origin + (r * (1.0f / det)) * dir;
        return true;
    }

    /// <summary>The worn items with the held item on layer 5 on top (WornEquips.WithHeld, PC::vfunc_127): its RH entry is
    /// the one drawn (with every group of its model), and its LH group hides the worn left hand item (Drawn). Keeps the held item and the worn hand
    /// types: PC::FUN_141655ee0 (pc.cpp) takes the hand's item of layer 0, else 1, else 2, the first listed here (the gear
    /// is listed by layer, the outfits after it); an empty left hand holds the right hand item whose model has an LH
    /// group (CEquipment::FUN_1411ec190 stores it in every slot of its groups).</summary>
    /// <summary>The cap FUN_1411e1860(6, 6, 0) finds among the worn items with the Customize-tagged ones back in: the top cap
    /// PC::CanUseItem passes (<see cref="Drawn"/>'s rule: no cap model groups CP with another slot), which is not the drawn one when a
    /// cap above it fails the test (bound to another character, a wedding limit outside a wedding: it draws, it covers nothing).
    /// <c>FoldCap</c> is that cap for the ear and face fold (FUN_1411eacf0, no tag test); <c>HairCap</c> the same cap unless a tag
    /// hides it (FUN_1411eb3c0 asks FUN_1411dc670). Both null without a usable cap.</summary>
    (EquipItem FoldCap, EquipItem HairCap) FoldCapOf(IEnumerable<EquipItem> items, IReadOnlyList<EquipItem> tagged, BuiltLook look)
    {
        bool hidden = tagged is { Count: > 0 };
        if (look.Rule == null && !hidden)
        {
            foreach (var it in look.Shown) if (it.Slot == EquipSlot.CP) return (it, it);
            return (null, null);
        }
        EquipItem cap = null;
        foreach (var it in Drawn(hidden ? items.Concat(tagged) : items, look, coversOnly: true)) if (it.Slot == EquipSlot.CP) { cap = it; break; }
        return (cap, cap != null && (!hidden || !tagged.Contains(cap)) ? cap : null);
    }

    IEnumerable<EquipItem> WithHeld(BuiltLook look, IEnumerable<EquipItem> items, EquipItem held)
    {
        // a preset without an item model (GMS2 18100073) has no group, so FUN_1411ec190 puts it in no slot: the worn look stays;
        // nor has an item whose one slot has no name (the GMS2 tool items' <slot name=""/>)
        look.Held = held != null && FindItem(held.Id)?.Element("slots")?.Elements("slot")
            .Any(e => !string.IsNullOrEmpty((string)e.Attribute("name"))) == true ? held : null;
        look.WornRhSubtype = look.WornLhSubtype = 0;
        if (look.Held == null) return items;
        var rh = items.FirstOrDefault(i => i.Slot == EquipSlot.RH);
        var lh = items.FirstOrDefault(i => i.Slot == EquipSlot.LH);
        look.WornRhSubtype = rh != null ? WeaponSubtype(rh.Id) : 0;
        look.WornLhSubtype = lh != null ? WeaponSubtype(lh.Id) : rh != null && ModelHasLh(rh.Id) ? look.WornRhSubtype : 0;
        return WornEquips.WithHeld(items, held);
    }

    bool ModelHasLh(int id) => FindItem(id)?.Element("slots")?.Elements("slot")
        .Any(s => string.Equals((string)s.Attribute("name"), "LH", StringComparison.OrdinalIgnoreCase)) == true;

    /// <summary>The weapon rig of the parts that are worn: the RH / LH subtypes, the LH link of a two-handed RH model (FUN_1411ec190), every part's hooks.</summary>
    void SaveRig(Node3D visual, BuiltLook look)
    {
        look.Parts.TryGetValue(EquipSlot.RH, out var rh);
        look.Parts.TryGetValue(EquipSlot.LH, out var lh);
        int rhSubtype = rh?.Subtype ?? 0, lhSubtype = lh?.Subtype ?? 0;
        bool linkedLh = false;
        if (lhSubtype == 0 && rh != null && rh.LinksLh) { lhSubtype = rhSubtype; linkedLh = true; }
        // the held item: FUN_14165f1f0's CItem sits in both hands at layer 5 (FUN_1411ec190 stores every group of its model, RH
        // and the empty LH, at the item's layer), so PC::UpdateWeaponAction (pc.cpp:2838-2874) finds spRight == spLeft and
        // counts the left 0: FindAction(80..83, 0), the ObjectWeapon_TypeA..D_ row. PC::FUN_141658150 (pc.cpp:3962-4033) takes
        // nRightType and nLeftType from FUN_141655ee0, the worn hand items, for the left hand's IsAllowed.
        bool held = look.Held != null && rh != null && ReferenceEquals(rh.Item, look.Held);
        if (held) linkedLh = true;
        var bindings = new List<WeaponBinding>();
        foreach (var part in look.Parts.Values) bindings.AddRange(part.Bindings);
        SaveWeaponRig(visual, bindings, rhSubtype, lhSubtype, linkedLh, held ? (look.WornRhSubtype, look.WornLhSubtype) : null);
        SaveDyeCycleRig(visual, look);
    }

    /// <summary>The nodes under the skeleton a part's meshes belong to (a skinned mesh itself, a rigid one's attach node, a kfm's).
    /// A kfm model under a freed node leaves the body's kfm follows and its slot's kfm weapon now, not when the node is gone: in the
    /// same frame the queued model is still valid and in the tree, so the glows, effect points and fishing line built next would
    /// hang on it and go with it.</summary>
    static void FreeNodes(BuiltLook look, Part part)
    {
        kfmFollows.TryGetValue(look.Skel.GetParent(), out var follows);
        Dictionary<EquipSlot, Skeleton3D> weapons = null;
        if (part.Item != null) kfmWeapons.TryGetValue(look.Skel, out weapons);
        foreach (var mi in part.Meshes)
        {
            if (!GodotObject.IsInstanceValid(mi)) continue;
            Node top = mi;
            while (top.GetParent() is { } p && p != look.Skel) top = p;
            if (top.IsQueuedForDeletion()) continue;
            top.Name = "old_" + top.Name;        // a rebuilt model of the same item keeps its name
            top.QueueFree();
            if (follows != null)
                for (int i = follows.Count - 1; i >= 0; i--)
                    if (!GodotObject.IsInstanceValid(follows[i].Player) || top.IsAncestorOf(follows[i].Player)) follows.RemoveAt(i);
            if (weapons != null && weapons.TryGetValue(part.Item.Slot, out var w) && (!GodotObject.IsInstanceValid(w) || top.IsAncestorOf(w)))
                weapons.Remove(part.Item.Slot);
        }
    }

    /// <summary>Frees every model and enchant glow a look hung on the body (its parts' nodes under the skeleton), for an Apply
    /// over it; the idle effects go with PlayIdleEffects, which frees every item effect node first.</summary>
    static void Undress(BuiltLook look)
    {
        foreach (var part in look.Parts.Values) FreeNodes(look, part);
        look.Parts.Clear();
        foreach (var g in look.GlowNodes)
            if (GodotObject.IsInstanceValid(g) && !g.IsQueuedForDeletion()) { g.Name = "old_" + g.Name; g.QueueFree(); }
        look.GlowNodes.Clear();
    }

    static void FreeEffects(Node3D model, int itemId)
    {
        foreach (var fx in model.FindChildren($"itemfx_{itemId}_*", "", true, false)) { fx.Name = "old_" + fx.Name; fx.QueueFree(); }
    }

    /// <summary>The slots whose first model a worn cap or hair picks a variant of (<see cref="VariantName"/>).</summary>
    static readonly EquipSlot[] VariantSlots = { EquipSlot.HR, EquipSlot.ER, EquipSlot.FA };

    /// <summary>
    /// The model name an item's first model (<paramref name="name"/>) wears on the look (<see cref="CapModelVariant"/>):
    /// - The hair (FUN_1411eb3c0 / FUN_1411eb550, equipment.cpp:2355-2420): the variant letter of the cap
    ///   <see cref="BuiltLook.HairCap"/> names swapped into its name, when that model is packed.
    /// - The ear item and the face (FUN_1411eacf0, :2300-2350): the "_D" model when the ears fold, when packed. The client
    ///   folds the face only with an ear item worn and swaps neither while the fold has not changed from 0 (its m_00).
    /// The hair and ear are the drawn ones (<see cref="Drawn"/>), as no item model groups HR or ER with another slot
    /// (ItemSlotPickSweepTests). The cap is not always the drawn one: FUN_1411e1860(6, 6, 0) (equipment.cpp:816) takes the top layer
    /// cap that passes CanUseItem, so a cap bound to another character over a usable one still draws but the one under it picks
    /// the variants (<see cref="FoldCapOf"/>); the hair asks FUN_1411dc670 (no hide tag) of it too.
    /// A cap a Customize tag hides (Customize::Equipment::HideSlot) is left out of the look (<see cref="WornEquips.Look"/>) and
    /// draws nothing, and the hair takes its own model (FUN_1411eb3c0 asks FUN_1411dc670), but the ear fold has no FUN_1411dc670
    /// check and still folds by it (<see cref="BuiltLook.FoldCap"/>).
    /// </summary>
    string VariantName(BuiltLook look, EquipItem item, string name)
    {
        if (item.Slot != EquipSlot.HR && item.Slot != EquipSlot.ER && item.Slot != EquipSlot.FA) return name;
        EquipItem hair = null, ear = null;
        foreach (var it in look.Shown)
            if (it.Slot == EquipSlot.HR) hair = it;
            else if (it.Slot == EquipSlot.ER) ear = it;
        Func<XElement, bool> forGender = a => ForGender(a, look.Gender);
        if (item.Slot == EquipSlot.HR)
            return Ms2.Ui.Items.CapModelVariant.HairOn(FindItem(item.Id), look.HairCap != null ? FindItem(look.HairCap.Id) : null, forGender, ModelExists) ?? name;
        if (ear == null) return name;
        var cap = look.FoldCap;
        var capIm = cap != null ? FindItem(cap.Id) : null;
        bool folded = Ms2.Ui.Items.CapModelVariant.EarsFold(hair != null ? FindItem(hair.Id) : null, capIm, cap != null, forGender);
        return Ms2.Ui.Items.CapModelVariant.FoldedOn(name, folded, ModelExists);
    }

    bool ModelExists(string name) => Ms2.Ui.Items.CapModelVariant.Exists(packs, name);

    /// <summary>Builds one worn item's models and records what it hides; false when the item draws nothing.</summary>
    void AddPart(BuiltLook look, EquipItem item)
    {
        var skel = look.Skel; var body = look.Body; int gender = look.Gender;
        if (item.Slot == EquipSlot.SK || item.Slot == EquipSlot.FD) return;     // skin (the body) and face decals
        var im = FindItem(item.Id);
        var part = new Part { Item = item, Subtype = WeaponSubtype(item.Id), Wind = look.Wind };
        string ucc = UccMeshOf(item.Id);
        if (ucc.Length > 0) part.Models = new();   // only a designable item keeps its model files (no lists for the rest)
        look.Parts[item.Slot] = part;
        if (im == null) { NoModelEntry++; MissingIds.Add(item.Id); return; }
        part.Cycle = BuildCycle(item, im);
        EquipColor? singleDye = part.Cycle == null ? DyeOf(item, im) : null;
        int subtype = part.Subtype;
        int modelIndex = 0;
        bool firstModel = true;
        foreach (var slot in im.Element("slots")?.Elements("slot") ?? Enumerable.Empty<XElement>())
        {
            var asset = slot.Elements("asset").FirstOrDefault(a => ForGender(a, gender));
            if (asset == null) { NoAsset++; continue; }
            var ownAsset = asset;
            if (firstModel)
            {
                // the item's first model (models[0]) wears the variant the worn cap picks (CapModelVariant)
                firstModel = false;
                part.OwnName = (string)asset.Attribute("name") ?? "";
                part.WornName = VariantName(look, item, part.OwnName);
                if (part.WornName != part.OwnName) { asset = new XElement(asset); asset.SetAttributeValue("name", part.WornName); }
            }
            // ModelPart::Load (itemdatastruct.cpp:287-303): a name not ending in ".nif" is a kfm asset, a CKfmModel
            bool isNif = ((string)asset.Attribute("name") ?? "").TrimEnd().EndsWith(".nif", StringComparison.Ordinal);
            ModelData md = null;
            if (isNif)
            {
                try { md = Nif((string)asset.Attribute("name")); }
                catch (Exception ex) { Failed++; GD.PushWarning($"item {item.Id}: {ex.Message}"); continue; }
                if (md == null) { NoAsset++; MissingIds.Add(item.Id); continue; }
                Loaded++;
            }
            string slotName = (string)slot.Attribute("name");
            // CEquipment::FUN_1411ec190 (@0x1411ec190, equipment.cpp:2181-2201): an RH item whose ItemModel also
            // defines a <slot name="LH"> group (bows, cannons, knuckles) links into LH too when LH is empty
            if (item.Slot == EquipSlot.RH && string.Equals(slotName, "LH", StringComparison.OrdinalIgnoreCase)) part.LinksLh = true;
            // the replace detach is keyed on the part name, the sheathed targetnode (FUN_1411e99a0's strName, kfmmodel.cpp:548-584)
            if ((string)asset.Attribute("replace") == "1") part.Replaces.Add(SheathedTarget(asset, item.Slot, subtype) ?? slotName);
            foreach (var c in im.Element("cutting")?.Elements("mesh") ?? Enumerable.Empty<XElement>())
            {
                var g = (string)c.Attribute("gender");
                if (AssetGender.Matches(g, gender)) part.Cuts.Add((string)c.Attribute("name"));
            }
            // FUN_141200ca0 (equipmodel.cpp:714-720) hangs a replace="1" part through vfunc_13 and every other part through
            // vfunc_12, which returns before CreateAttachNode when the part name is empty (CNifModel, nifmodel.cpp:232-238;
            // CKfmModel, kfmmodel.cpp:518-524). The part name is the asset's targetnode (CEquipModel::GetPartName,
            // equipmodel.cpp:1084-1101, ModelPart +0x10). Such a model loads, but nothing of it is hung on the character.
            // The 10 CP assets with no targetnode and no selfnode (11301083 penguin, 11300895 Angel Pinkbean, ...) show
            // their creature through the item's characterIdle effect instead (itemdata <effect characterIdle>).
            if (string.IsNullOrEmpty((string)asset.Attribute("targetnode")) && (string)asset.Attribute("replace") != "1")
            {
                NotAttached++;
                if (item.Slot == EquipSlot.CP) part.CapFiles.Add(new CapFile(null, !isNif, -1));
            }
            else
            {
                List<WeaponHook> hooks = null;
                int rootsBefore = part.Roots.Count;
                var own = isNif ? OwnSkeleton(md, skel, asset) : Own.No;
                var made = own == Own.Missing ? new List<MeshInstance3D>()
                    : own == Own.Root ? AttachOwn(part, skel, body, md, asset, item, gender, subtype, out hooks)
                    : isNif ? Attach(part, skel, body, md, asset, item, gender, subtype, out hooks) : AttachKfm(part, skel, body, asset, item, gender, -1, out hooks);
                if (own == Own.Missing) NotAttached++;
                if (made == null) { MissingIds.Add(item.Id); continue; }
                while (part.PickModel.Count < part.Picks.Count) part.PickModel.Add(modelIndex);
                for (int ri = rootsBefore; ri < part.Roots.Count; ri++)
                {
                    part.Roots[ri].ModelIndex = modelIndex;
                    part.Roots[ri].IsKfm = !isNif;
                }
                if (item.Slot == EquipSlot.CP) part.CapFiles.Add(new CapFile(isNif ? md : part.LastKfm?.Model, !isNif, modelIndex));
                modelIndex++;
                part.CapScale ??= CapScaleOf(asset);
                if (hooks != null) AddWeaponBindings(part.Bindings, skel, body, asset, slotName, item, gender, subtype, hooks);
                if (md != null) NoteNodes(part, md);
                if (part.Cycle is { } cyc)
                {
                    var s0 = cyc.Current;
                    foreach (var n in made)
                        if (SetColors(n, false, s0.Primary, s0.Secondary, s0.Tertiary) != null && !part.CycleMeshes.Contains(n))
                            part.CycleMeshes.Add(n);
                }
                else if (singleDye is { } dye)
                    foreach (var n in made) SetColors(n, false, dye.Primary, dye.Secondary, dye.Tertiary);
                Skin(look, made);
                part.Meshes.AddRange(made);
            }
            int ponyIndex = 0;
            foreach (var pony in slot.Elements("asset").Where(a => a != ownAsset && (string)a.Attribute("pony") == "1"
                         && ForGender(a, gender)))
            {
                var p = AttachKfm(part, skel, body, pony, item, gender, ponyIndex++, out _);
                if (p == null) continue;
                if (part.PonyModels is { Count: > 0 } made && made[^1].Asset == pony)
                    foreach (var r in made[^1].Roots) { r.ModelIndex = modelIndex; r.IsKfm = true; }
                while (part.PickModel.Count < part.Picks.Count) part.PickModel.Add(modelIndex);
                modelIndex++;
                part.CapScale ??= CapScaleOf(pony);
                if (part.Cycle is { } pcyc)
                {
                    var s0 = pcyc.Current;
                    foreach (var n in p)
                        if (SetColors(n, false, s0.Primary, s0.Secondary, s0.Tertiary) != null && !part.CycleMeshes.Contains(n))
                            part.CycleMeshes.Add(n);
                }
                else if (singleDye is { } pd)
                    foreach (var n in p) SetColors(n, false, pd.Primary, pd.Secondary, pd.Tertiary);
                Skin(look, p);
                part.Meshes.AddRange(p);
                if (part.LastKfm is { } tail && item.Slot == EquipSlot.HR)
                    part.Ponies.Add(new PonyPart { Asset = (string)pony.Attribute("name"), Built = tail, Meshes = p });
            }
        }
        CollectUgcMeshes(part, ucc);
    }

    /// <summary>The skin colour pair goes to every mesh drawn with the skin material (the client walks the whole character for it).</summary>
    static void Skin(BuiltLook look, IEnumerable<MeshInstance3D> nodes)
    {
        if (look.Skin is not { } sc) return;
        foreach (var n in nodes) SetColors(n, true, sc, null, look.Shade ?? sc);
    }

    /// <summary>
    /// PC::FUN_1416591e0 / FUN_141656780 (@0x1416591e0 / @0x141656780, pc.cpp:1836-1905) and CSceneStateGame::OnUserSkinColor
    /// (@0x141717340, scenestategame.cpp:3239-3258): stores the new skin colour pair on the applied character and re-tints every
    /// body and worn mesh drawn with MS2CharacterSkinMaterial without rebuilding the skeleton.
    /// </summary>
    public bool SetSkinColor(Node3D visual, Rgba primary, Rgba secondary)
    {
        if (visual == null || !GodotObject.IsInstanceValid(visual) || !looks.TryGetValue(visual, out var look)) return false;
        look.Skin = primary;
        look.Shade = secondary;
        Skin(look, look.BodyNodes);
        foreach (var part in look.Parts.Values) Skin(look, part.Meshes);
        return true;
    }

    /// <summary>The face skin mesh the makeup decal goes on (ApplySkinDecal's GetObjectByName("FA_Skin")).</summary>
    public const string SkinDecalMesh = "FA_Skin";

    /// <summary>
    /// CEquipment::ApplySkinDecal (@0x1411e6b50, equipment.cpp:1730-1753), which MergeMeshes (:2445) and the appearance re-apply
    /// (PC::FUN_141656780, pc.cpp:4710-4738) run after the character's models change: the face skin mesh (the first shown mesh
    /// named FA_Skin, the body's or a face item's) gets its own textures back (RestoreOriginalTextures), then the shown slot 3 item
    /// whose model's first slot is FD (<see cref="Ms2.Ui.Items.CharacterDecal"/>) puts its decal on when its record's scale is not 0
    /// (FUN_14116e3f0 @0x14116e3f0, unit_14116e3f0_customizedmeshdecaltextures.cpp:68-92): the decal file, the DecalMapTransform
    /// (x, y, angle, scale), and on an item whose model head has its colour on (FUN_140547190, flag10) the tint with the record's
    /// three colours (GetCurrentRgbComponent 0..2 of the record as it is: a record without a dye draws black, the palette default is only
    /// put on an item the client creates itself, CItemExtraData::vfunc_4, never on a record the server sent). The parameters go
    /// on the mesh's own material copy (as the dye's, <see cref="SetColors"/>); FaceTexture carries them across an emotion frame.
    /// A decal file the data lacks draws nothing (GetTexture's miss is not in the decomp).
    /// The merged mesh ApplySkinDecal takes in place of FA_Skin (m_meshes68[0]) is never made in play, so FA_Skin is always the
    /// one: CEquipment::MergeMeshes (equipment.cpp:2420-2446) returns unless m_bOptimize, which only SetMeshOptimize sets
    /// (:1618), called only by CMakeupController::SetPreviewApply on the local player (makeupcontroller.cpp:473); its one caller
    /// (:3072) also needs DAT_143ae2b50 (MeshMergeSkin), which COptimizer::LoadOptimization sets to 0 unless an Optimization.xml
    /// in the user's option folder names it (optimizer.cpp:373-425, no install ships one) or the debug command "optimize
    /// skin_merge 1" turns it on (usercommandcli.cpp:1421). FUN_141049240 then writes each merged mesh to
    /// "D:\MergedMesh_N.nif" (charactermeshmerger.cpp:846-884): a developer tool. Nothing here merges.
    /// </summary>
    void ApplySkinDecal(BuiltLook look, List<EquipItem> shown)
    {
        var mesh = FindShownMesh(look, SkinDecalMesh);
        if (mesh == null) return;
        var item = shown.FirstOrDefault(i => i.Slot == EquipSlot.FD);
        var im = item == null ? null : FindItem(item.Id);
        var decal = Ms2.Ui.Items.CharacterDecal.Of(im);
        var t = decal == null ? null : Ms2.Ui.Items.CharacterDecal.Transform(item.Appearance);
        var tex = t == null ? null : mb.TextureEntry(Ms2.Ui.Items.CharacterDecal.Archive, Ms2.Ui.Items.CharacterDecal.Entry(decal.Texture));
        var over = mesh.GetSurfaceOverrideMaterial(0) as ShaderMaterial;
        if (tex == null)
        {
            // RestoreOriginalTextures: only a copy of the mesh's own can hold a decal
            if (over != null && ModelBuilder.IsCharacterShader(over.Shader))
            {
                over.SetShaderParameter(ShaderParam.HasDecal, false);
                NodeFade.Resync(mesh);
            }
            return;
        }
        var sm = over ?? NodeFade.Unfaded(mesh, 0) as ShaderMaterial;
        if (sm == null || !ModelBuilder.IsCharacterShader(sm.Shader)) return;
        var copy = over ?? MaterialCopy.Of(sm);
        var cust = CustomizeOverride?.Invoke(item.Id)
            ?? Ms2.Ui.Items.ItemFiles.ColourHead(im, () => packs.Exists("Xml", $"itemdata/{item.Id / 100000}.xml") ? null : shared.Item(packs, item.Id));
        bool tint = cust != null && Ms2.Ui.Items.ItemModelTable.HeadOf(cust, Array.Empty<int>()).ColorEnabled;
        var (x, y, angle, scale) = t.Value;
        copy.SetShaderParameter(ShaderParam.HasDecal, true);
        using (var v = Variant.From(tex)) copy.SetShaderParameter(ShaderParam.DecalTex, v);
        copy.SetShaderParameter(ShaderParam.DecalTransform, new Vector4(x, y, angle, scale));
        copy.SetShaderParameter(ShaderParam.DecalTint, tint);
        if (tint)
        {
            // a record the server sent draws its own colours as they are (CEquipment::ApplySkinDecal -> GetCurrentRgbComponent: an undyed one is black);
            // an item the client made itself (no uid: the shop, package or link preview) holds CItemExtraData::InitColorsFromPalette's colours
            // (uishopdialog.cpp:2600-2602, itemextradata.cpp:165-172), the item model's palette default
            var c = item.Uid == 0 ? DyeOf(item, im) ?? item.Color : item.Color;
            copy.SetShaderParameter(ShaderParam.DecalColor[0], V(c.Primary));
            copy.SetShaderParameter(ShaderParam.DecalColor[1], V(c.Secondary));
            copy.SetShaderParameter(ShaderParam.DecalColor[2], V(c.Tertiary));
        }
        if (over == null) { mesh.SetSurfaceOverrideMaterial(0, copy); BoostMaterials.Swapped(mesh); }   // a colour boost gathers the copy
        // a fade running on the mesh draws its blended copy of the surface's material: the decal goes on it too
        NodeFade.Resync(mesh);
    }

    /// <summary>
    /// CItemUgcMeshContainer::FUN_141426170 (@0x141426170, itemugcmesh.cpp:1140-1180), made by FUN_1411de030 when the item
    /// HasCubeTextureMesh: for each part name (GetPartNames @0x141426750, :1201-1208: the &lt;ucc mesh&gt; split at ",", and
    /// "SH_Ankle" added when the list is "SH", DAT_142f1106c) and each of the item's models (GetModels), the model's mesh of
    /// the name (FUN_141426af0 -> FUN_141423120 -> FindMeshByName @0x141423480, :540-556, <see cref="Ms2.Ui.CubeLooks.MeshOf"/>).
    /// Only a mesh with a texturing property is kept (FUN_141423120, :496-514): here a mesh drawn with a material of ours.
    /// </summary>
    static void CollectUgcMeshes(Part part, string ucc)
    {
        part.UgcMeshes?.Clear();
        part.UgcKey = null;
        if (string.IsNullOrEmpty(ucc) || part.Models is not { Count: > 0 }) return;
        foreach (var name in UgcPartNames(ucc))
            foreach (var md in part.Models)
            {
                var mesh = Ms2.Ui.CubeLooks.MeshOf(md, name);
                if (mesh == null) continue;
                foreach (var (node, m) in part.Picks)
                    if (ReferenceEquals(m, mesh) && part.UgcMeshes?.Contains(node) != true) (part.UgcMeshes ??= new()).Add(node);
            }
    }

    /// <summary>GetPartNames (@0x141426750, itemugcmesh.cpp:1201-1208): the cubeTextureName list split at "," (DAT_142f11044),
    /// with "SH_Ankle" after it when the whole list is "SH" (DAT_142f1106c: shoes put the look on the ankle mesh too).</summary>
    public static List<string> UgcPartNames(string ucc)
    {
        var names = new List<string>();
        if (string.IsNullOrEmpty(ucc)) return names;
        foreach (var n in ucc.Split(',')) if (n.Length > 0) names.Add(n);
        if (ucc == "SH") names.Add("SH_Ankle");
        return names;
    }

    /// <summary>The look key of a worn item: its UGC look's url when the item HasUgcId (CItem::HasUgcId @0x140525f60,
    /// item.cpp:1350-1357, the look's id &gt; 0) and the url is not empty (FUN_141884300's m_strUrl); else null.</summary>
    public static string UgcKeyOf(EquipItem item) =>
        item is { HasUgc: true, Ugc: { Uid: > 0 } u } && !string.IsNullOrEmpty(u.Url) ? u.Url : null;

    /// <summary>The decoded look of a key, null while it is not loaded (the kind-1 file of the item download folder,
    /// FUN_141027d30(1) = ".\Custom\Download\Item", shared with the cube and mount looks).</summary>
    public Func<string, Texture2D> UgcTexture { get; set; } =
        key => ProfileImageService.LookTexture(Ms2.Ui.CubeLooks.FileName(key));

    /// <summary>CUgcManager::FUN_141884300 (kind 1, the equip download, ugcmanager_4.cpp:1650-1679) for the key and the item uid.</summary>
    public Action<string, long> UgcDownload { get; set; } = (key, uid) =>
    {
        HookUgcReady();
        ProfileImageService.Looks.Download(key, uid);
    };

    // the keys this applier waits for (CEquipItem m_bUgcPending), and the appliers listening for finished loads; weak, so a
    // fitting doll's applier is not kept alive by the session's look service
    readonly HashSet<string> ugcWaiting = new(StringComparer.Ordinal);
    static readonly List<WeakReference<EquipApplier>> ugcListeners = new();
    static bool ugcHooked;

    static void HookUgcReady()
    {
        if (ugcHooked) return;
        ugcHooked = true;
        ProfileImageService.Looks.Ready += (key, _) => UgcReadyAll(key);
    }

    // CUgcDownloadEquip::ProcessResult (@0x14186fc80, ugcmanager_2.cpp:473-493): every wearer of the key's item applies it
    static void UgcReadyAll(string key)
    {
        for (int i = ugcListeners.Count - 1; i >= 0; i--)
        {
            if (!ugcListeners[i].TryGetTarget(out var a)) { ugcListeners.RemoveAt(i); continue; }
            a.UgcLookReady(key);
        }
    }

    /// <summary>A look file is in: every applied character of this applier wearing an item of the key gets it
    /// (CEquipItem::Update @0x1411dd400 then ApplyUgcImage @0x1411ddae0, equipitem.cpp:520-545, :648-660).</summary>
    public void UgcLookReady(string key)
    {
        if (key == null || !ugcWaiting.Remove(key)) return;
        foreach (var (visual, look) in looks)
        {
            if (!GodotObject.IsInstanceValid(visual)) continue;
            bool left = false;
            foreach (var part in look.Parts.Values)
            {
                if (part.UgcMeshes is not { Count: > 0 } || UgcKeyOf(part.Item) != key) continue;
                // another player on the baked pose route goes back to the skeleton before its materials change, as the
                // effects that write them do (TextureOverrideEffect, ChaosLightEffect): Unbake would put back the materials
                // saved at the swap, without the look, and the next swap would copy those
                if (!left) { RemoteBakes.Leave(visual); left = true; }
                ApplyUgcLook(part);
            }
        }
    }

    /// <summary>
    /// CEquipItem::RequestUgcDownload (@0x1411dd9a0, equipitem.cpp:632-643) and ApplyUgcImage (:648-660) for each part of a
    /// look: a designed item's texture as decal map 0 of its UGC meshes (CUgcManager::ApplyImageToPlayerItem @0x141886980,
    /// ugcmanager_4.cpp:2098-2205: SetTextureOnMeshes -> FUN_1414232f0, itemugcmesh.cpp:518-536); a look not loaded yet
    /// starts its download and lands when it is in (<see cref="UgcLookReady"/>); no look keeps the template's own texture.
    /// </summary>
    void ApplyUgcLooks(BuiltLook look)
    {
        foreach (var part in look.Parts.Values) ApplyUgcLook(part);
    }

    void ApplyUgcLook(Part part)
    {
        if (part.UgcMeshes is not { Count: > 0 }) return;
        string key = UgcKeyOf(part.Item);
        var tex = key == null ? null : UgcTexture?.Invoke(key);
        if (key != null && tex == null)
        {
            // not in yet: what is drawn stays until the file is (CEquipItem::Update applies only once FUN_1411ddcb0 says so)
            if (ugcWaiting.Add(key)) ListenUgc();
            UgcDownload?.Invoke(key, part.Item.Uid);
            return;
        }
        if (tex == null && part.UgcKey == null) return;   // no look and none drawn: the template's own texture
        foreach (var n in part.UgcMeshes)
            if (GodotObject.IsInstanceValid(n)) SetUgcDecal(n, tex);
        part.UgcKey = tex == null ? null : key;
    }

    void ListenUgc()
    {
        foreach (var w in ugcListeners) if (w.TryGetTarget(out var a) && a == this) return;
        ugcListeners.Add(new WeakReference<EquipApplier>(this));
    }

    /// <summary>FUN_1414232f0 on one mesh: each surface's material (its override when one is set: the dye's copy) takes the
    /// texture as decal map 0, uv set 0 with no transform and no tint; null puts back the file's own decal stage
    /// (CItemUgcMeshContainer::FUN_141426980, the kept m_spTexture).</summary>
    static void SetUgcDecal(MeshInstance3D n, Texture2D tex)
    {
        if (n.Mesh == null) return;
        int surfs = n.Mesh.GetSurfaceCount();
        for (int s = 0; s < surfs; s++)
        {
            var own = n.Mesh.SurfaceGetMaterial(s) as ShaderMaterial;
            var over = n.GetSurfaceOverrideMaterial(s) as ShaderMaterial;
            var sm = over ?? own;
            if (sm == null || !ModelBuilder.IsCharacterShader(sm.Shader)) continue;
            if (tex == null)
            {
                if (over == null || own == null) continue;
                WriteDecal(over, null, own);
                continue;
            }
            var copy = over ?? MaterialCopy.Of(sm);
            WriteDecal(copy, tex, null);
            if (over == null) { n.SetSurfaceOverrideMaterial(s, copy); BoostMaterials.Swapped(n); }
        }
        // a fade running on an opaque mesh draws its blended copy of the surface's material over every surface
        // (NodeFade.SwapOverride): the look goes on that copy too, so it shows at once. The client's fade (SetNodeAlpha
        // @0x14098b3e0, alphaanimation.cpp:478-545) only scales each NiMaterialProperty's alpha and leaves the texturing
        // property, where ApplyUgcImage's decal map is, as it is
        NodeFade.Resync(n);
    }

    /// <summary>The look as decal map 0 (FUN_1414232f0, itemugcmesh.cpp:518-536: map 0, uv 0) on <paramref name="m"/>, or with
    /// no look <paramref name="own"/>'s decal stage put back.</summary>
    static void WriteDecal(ShaderMaterial m, Texture2D tex, ShaderMaterial own)
    {
        if (tex == null)
        {
            m.SetShaderParameter(ShaderParam.HasDecal, own.GetShaderParameter(ShaderParam.HasDecal));
            m.SetShaderParameter(ShaderParam.DecalTex, own.GetShaderParameter(ShaderParam.DecalTex));
            m.SetShaderParameter(ShaderParam.DecalTransform, own.GetShaderParameter(ShaderParam.DecalTransform));
            m.SetShaderParameter(ShaderParam.DecalTint, own.GetShaderParameter(ShaderParam.DecalTint));
            return;
        }
        m.SetShaderParameter(ShaderParam.HasDecal, true);
        using (var v = Variant.From(tex)) m.SetShaderParameter(ShaderParam.DecalTex, v);
        m.SetShaderParameter(ShaderParam.DecalTransform, new Vector4(0f, 0f, 0f, 1f));
        m.SetShaderParameter(ShaderParam.DecalTint, false);
    }

#if MS2_TESTHOOKS
    /// <summary>The meshes an applied character's slot puts its UGC look on (<see cref="CollectUgcMeshes"/>); for the checks.</summary>
    public IReadOnlyList<MeshInstance3D> UgcMeshesOf(Node3D visual, EquipSlot slot) =>
        looks.TryGetValue(visual, out var l) && l.Parts.TryGetValue(slot, out var p) && p.UgcMeshes != null ? p.UgcMeshes : Array.Empty<MeshInstance3D>();

    /// <summary>Whether a slot of an applied character holds its model-file and UGC-mesh lists (both null for an item that
    /// is not designable); for the checks.</summary>
    public (bool Models, bool UgcMeshes) PartListsOf(Node3D visual, EquipSlot slot) =>
        looks.TryGetValue(visual, out var l) && l.Parts.TryGetValue(slot, out var p) ? (p.Models != null, p.UgcMeshes != null) : (false, false);

    /// <summary>The item row reads <see cref="UccMeshOf"/> asked for (an id not in the kept table yet); for the checks.</summary>
    public int UccRowReads;

    /// <summary>The mesh count a slot of an applied character hung (0 when the item drew nothing); for the checks.</summary>
    public int PartMeshCount(Node3D visual, EquipSlot slot) =>
        looks.TryGetValue(visual, out var l) && l.Parts.TryGetValue(slot, out var p) ? p.Meshes.Count : 0;
#endif

    /// <summary>The face skin mesh's material (its override, else its own) of an applied character, the one
    /// <see cref="ApplySkinDecal"/> puts the decal on; null when the look shows no such mesh. For the checks.</summary>
    public ShaderMaterial SkinDecalMaterial(Node3D visual) =>
        looks.TryGetValue(visual, out var l) && FindShownMesh(l, SkinDecalMesh) is { } n
            ? (n.GetSurfaceOverrideMaterial(0) ?? n.GetActiveMaterial(0)) as ShaderMaterial : null;

    /// <summary>The first shown mesh named <paramref name="name"/> on the look: the body's, then the worn items' (an item mesh by
    /// its NIF name, the "mesh" meta).</summary>
    static MeshInstance3D FindShownMesh(BuiltLook look, string name)
    {
        foreach (var n in look.BodyNodes)
            if (GodotObject.IsInstanceValid(n) && n.Visible && NameOf(n) == name) return n;
        foreach (var part in look.Parts.Values)
            foreach (var n in part.Meshes)
                if (GodotObject.IsInstanceValid(n) && n.Visible && NameOf(n) == name) return n;
        return null;
    }

    /// <summary>The meshes a built item model draws in the colour pass: not the build's glow pass twins (the glow layer) nor
    /// its shadow caster twins (shadows only), which follow their mesh (<see cref="Hide"/>) and take no dye or skin colour.</summary>
    static List<MeshInstance3D> DrawnMeshes(Node root)
    {
        var list = new List<MeshInstance3D>();
        foreach (var n in root.FindChildren("*", "MeshInstance3D", true, false))
            if (n is MeshInstance3D mi && mi.Layers != GlowPass.Bit && mi.CastShadow != GeometryInstance3D.ShadowCastingSetting.ShadowsOnly)
                list.Add(mi);
        return list;
    }

    /// <summary>Notes the glow twins of a built model's meshes (<see cref="Part.SiblingGlows"/>).</summary>
    static void NoteGlows(Part part, List<MeshInstance3D> made)
    {
        foreach (var mi in made)
            if (ModelBuilder.GlowTwinOf(mi) is { } glow) part.SiblingGlows.Add((mi, glow));
    }

    static string NameOf(MeshInstance3D n) => n.HasMeta(MeshMeta) ? (string)n.GetMeta(MeshMeta) : n.Name.ToString();
    static readonly StringName MeshMeta = "mesh";

    /// <summary>Which body and item meshes show, from the parts that are on: the body as built, minus what a replace asset
    /// takes the place of and what an item cuts by name.</summary>
    static void Hide(BuiltLook look)
    {
        var cut = CutNames(look);
        foreach (var n in look.BodyNodes)
        {
            bool shown = look.BodyShown[n];
            string name = n.Name.ToString();
            if (shown)
                foreach (var part in look.Parts.Values)
                    foreach (var r in part.Replaces)
                        if (WornEquips.Replaces(r, name)) { shown = false; break; }
            if (shown && cut.Contains(BaseName(n.Name))) shown = false;
            n.Visible = shown;
        }
        foreach (var part in look.Parts.Values)
            foreach (var n in part.Meshes)
                if (GodotObject.IsInstanceValid(n))
                    n.Visible = !cut.Contains((string)n.GetMeta(MeshMeta));
        // a built model's glow twin is the mesh's sibling (ModelBuilder.Build) and shows as it does (the client's glow click
        // draws the visible set only); a worn mesh's is its child (Attach) and hides with it
        foreach (var part in look.Parts.Values)
            foreach (var (n, glow) in part.SiblingGlows)
                if (GodotObject.IsInstanceValid(n) && GodotObject.IsInstanceValid(glow)) glow.Visible = n.Visible;
        Look.FaceTexture.MeshSetsChanged();   // Apply and Reapply end their mesh changes here
    }

    static void NoteNodes(Part part, ModelData md)
    {
        part.Models?.Add(md);
        foreach (var b in md.Bones) part.NodeNames.Add(b.FileName ?? b.Name);
        foreach (var m in md.Meshes) part.NodeNames.Add(m.FileName ?? m.Name);
    }

    static HashSet<string> NodeNamesOf(BuiltLook look)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var part in look.Parts.Values) foreach (var n in part.NodeNames) set.Add(n);
        return set;
    }

    /// <summary>
    /// The items' character idle effects. FUN_141202bd0 (equipmodel.cpp:1113-1131) gives each equip model two effect slots:
    /// - slot 0: the item's idle effect on the model (battleIdle in battle stance);
    /// - slot 1: the item's characterIdle effect (characterBattleIdle in battle stance, <see cref="SetBattleStance"/>).
    /// It runs after the model loads (FUN_141200ca0, equipmodel.cpp:730). Slot 1 is started with no node
    /// (FUN_141203570 / FUN_141203660, equipmodel.cpp:1241-1280), so NoticeMessage::Bind hangs it on the owner's own scene
    /// graph (effectservice.cpp:288). A nif part with attachToNode="true" (attach type 1) goes to AttachToModelNode
    /// (nifeffectparam.cpp:1079-1112): GetObjectByName(parentNode) over that graph, the graph root when there is none.
    /// FUN_14154c580 (1158-1164) wraps it in a SeparateNode when its update bits are not all set.
    /// Slot 0 is started with the model's attach node (bWorld 0: FUN_141203570, equipmodel.cpp:1241, NODE(self) = m_spNode,
    /// equipmodel.cpp:253), so its parentNode is looked up in the attach node's subtree, the item's self nodes and what
    /// hangs under them, and the effect sits on the attach node when there is no such node (<see cref="SlotEffectOf"/>).
    /// A loop effect stays; another one goes after its duration (CEffect::vfunc_9).
    /// A part with attachType "Mesh" (attach type 2) sits at a worn item's node of its parentNode (<see cref="HangOnMesh"/>):
    /// the effect's NoticeMessage keeps m_n38 0 and m_nMode48 6 (NoticeMessage(), noticemessageaccessors.cpp:21-26), so
    /// FUN_14154d410 (nifeffectparam.cpp:1280-1316) walks the bound node's graph for a node of that name of any worn item, and
    /// with none the part hangs on the bound node (FUN_14154c260, :1130-1134).
    /// The item data has no nif part of attach type 0 or with applyNodeTransform="false" in either slot, and no sound part
    /// (a census of every item's four idle names, both data sets); such a part is counted open (IdleEffectsOpen).
    /// The swoosh parts (the seahorse and rudolph hats, the moon rabbit and valentine capes, the khanjar daggers) and the
    /// chaoslight parts (four guide weapons' battle stance) are made as for any target (<see cref="StripOrLight"/>).
    /// </summary>
    void PlayIdleEffects(Node3D visual, BuiltLook look, IEnumerable<EquipItem> items)
    {
        var model = visual.GetNodeOrNull<Node3D>("Model");
        if (model == null) return;
        foreach (var old in model.FindChildren("itemfx_*", "", true, false)) { old.Name = "old_" + old.Name; old.QueueFree(); }
        var names = NodeNamesOf(look);
        bool inBattle = InBattleStance(visual);
        foreach (var item in Drawn(items, look)) IdleEffectsOf(model, look, item, names, inBattle);
    }

    /// <summary>An item's idle effect names, its row read on first use; false when it has none.</summary>
    bool IdleNamesOf(int id, out ItemEffectNames names) =>
        idleNames.TryGetValue(id, out names) || FindItem(id) != null && idleNames.TryGetValue(id, out names);

    /// <summary>The node name prefix of an item's slot 1 effect (characterIdle / characterBattleIdle).</summary>
    static string CharacterPrefix(int itemId) => $"itemfx_{itemId}_c_";

    /// <summary>The node name prefix of an item's slot 0 effect (idle / battleIdle).</summary>
    static string SlotPrefix(int itemId) => $"itemfx_{itemId}_i_";

    /// <summary>One item's idle effects (PlayIdleEffects), for the stance: slot 0, then slot 1 (FUN_141202bd0).</summary>
    void IdleEffectsOf(Node3D model, BuiltLook look, EquipItem item, HashSet<string> itemNodes, bool inBattle)
    {
        if (look.EffectsHidden || !IdleNamesOf(item.Id, out var names)) return;     // hidden: none made (FUN_141203660 :1267-1270)
        SlotOrOwnerEffectOf(model, look, item, names.Slot0(inBattle), itemNodes);
        CharacterEffectOf(model, look, item, names.Character(inBattle), itemNodes);
    }

    /// <summary>
    /// One item's slot 0 effect: on its model's attach node (<see cref="SlotEffectOf"/>), or, for a replace="1" asset, on the
    /// owner's scene graph. FUN_141200ca0 (equipmodel.cpp:714-720) loads a replace asset with CNifModel::vfunc_13
    /// (nifmodel.cpp:260-290), which never calls CreateAttachNode, so m_spNode stays null; FUN_141203570
    /// (equipmodel.cpp:1241-1253) passes the null node to FUN_141203660 and NoticeMessage::Bind
    /// (noticemessageaccessors.cpp:191-197) binds the owner's scene graph instead: the parentNode is looked up as a slot 1
    /// effect's is (a body bone, an item's self node, else the graph root; the valentine gloves' Weapon_Hand_L_Point).
    /// </summary>
    void SlotOrOwnerEffectOf(Node3D model, BuiltLook look, EquipItem item, string xml, HashSet<string> itemNodes)
    {
        if (look.Parts.TryGetValue(item.Slot, out var p) && p.Item.Id == item.Id && p.FxOwnerGraph)
            CharacterEffectOf(model, look, item, xml, itemNodes, SlotPrefix(item.Id));
        else SlotEffectOf(model, look, item, xml);
    }

    /// <summary>
    /// One item's slot 0 effect <paramref name="xml"/> (idle / battleIdle) on its model (none when empty). FUN_141203660
    /// (equipmodel.cpp:1252-1280) binds it to the model's attach node (NoticeMessage m_spNode = pNode); AttachToModelNode
    /// (nifeffectparam.cpp:1079-1112) looks the part's parentNode up under that node with GetObjectByName, so only the item's
    /// self nodes and their subtree can match (the frozen hat's "Bip01 Head", a body bone, does not), and with no match the
    /// part hangs on the attach node itself.
    /// </summary>
    void SlotEffectOf(Node3D model, BuiltLook look, EquipItem item, string xml)
    {
        if (string.IsNullOrEmpty(xml)) return;
        string prefix = SlotPrefix(item.Id);
        var owner = look.Parts.TryGetValue(item.Slot, out var p) && p.Item.Id == item.Id ? p : null;
        var all = Effects.Get(xml);
        foreach (var part in Ms2.Formats.World.EffectRandom.PlayList(all, 0, Ms2.Formats.World.EffectRandom.Tick, idleParts))
        {
            if (part.TypeId is Ms2.Formats.World.EffectSkipTable.TypeSwoosh or Ms2.Formats.World.EffectSkipTable.TypeChaosLight)
            {
                // no attach node: no target (the client defers the slot until the model loads)
                if (owner?.FxParent == null || !GodotObject.IsInstanceValid(owner.FxParent)) { IdleEffectsOpen++; continue; }
                var host = SlotHost(owner, prefix);
                Node3D[] within = owner.FxBones != null && GodotObject.IsInstanceValid(owner.FxBones)
                    ? new Node3D[] { owner.FxBones, owner.FxBone == null ? owner.FxParent : host }
                    : new Node3D[] { owner.FxBone == null ? owner.FxParent : host };
                StripOrLight(all, part, model, host, within, prefix);
                continue;
            }
            if (part.Type != "nif" || string.IsNullOrEmpty(part.FilePath)) continue;
            bool mesh = part.AttachKind == 2;
            if (!mesh && (!part.AttachToNode || !part.ApplyNodeTransform) || mesh && !part.ApplyNodeTransform) { IdleEffectsOpen++; continue; }
            // no attach node: a model that did not load or hang (the client defers the slot until it loads, m_b111)
            if (owner?.FxParent == null || !GodotObject.IsInstanceValid(owner.FxParent)) { IdleEffectsOpen++; continue; }
            var found = SlotNode(owner, part.ParentNode ?? "", prefix);
            var fx = mesh && found != null ? HangOnMesh(found, part.ParentNode, part, prefix, $"item {item.Id} idle effect")
                : HangPart(found ?? SlotHost(owner, prefix), part, prefix, $"item {item.Id} idle effect");
            if (fx != null) IdleEffects++;
        }
    }

    /// <summary>The attach node of a part's model, an empty node at its place made on first use and named with the effect's
    /// prefix (freed with the effect).</summary>
    static Node3D SlotHost(Part p, string prefix)
    {
        string name = prefix + "host";
        Node3D on = p.FxParent;
        if (p.FxBone != null && p.FxParent is Skeleton3D sk)
        {
            // a mesh-less nif: the attach node on the target bone, made with the effect (so freed with it)
            string bone = prefix + "bone";
            if (sk.FindChild(bone, false, false) is Node3D ba) on = ba;
            else { var att = new BoneAttachment3D { Name = bone, BoneName = p.FxBone }; sk.AddChild(att); on = att; }
        }
        if (on.FindChild(name, false, false) is Node3D made) return made;
        var n = new Node3D { Name = name, Transform = p.FxAttach };
        on.AddChild(n);
        return n;
    }

    /// <summary>
    /// The node named <paramref name="name"/> in the subtree of a part's self nodes (GetObjectByName under the attach node):
    /// a rigid mesh of the model; a bone of its own skeleton (a kfm's wing, a model kept whole); a node of a rigid nif, as an
    /// empty node at its place on the attach node (the self node's own transform there and the node relative to it, as the
    /// meshes are placed, SelfRootOf). Null when the self nodes hold no such node.
    /// The empty node stays at its rest place; the client's node moves with the nif's controllers, but no item effect names a
    /// node in a self subtree of a nif with controllers, both data sets (SelfNodeSweepTests: restore 34 such names, GMS2 32).
    /// </summary>
    static Node3D SlotNode(Part p, string name, string prefix)
    {
        var md = p.FxModel;
        if (md == null || name.Length == 0 || p.FxParent == null) return null;
        string self = p.FxSelf;
        bool whole = self != null && self == md.RootName;
        bool Self(int b) => self != null && md.Bones[b].Name != null && md.Bones[b].Name.StartsWith(self, StringComparison.Ordinal);
        int Top(int b) { int t = -1; for (int u = b; u >= 0; u = md.Bones[u].Parent) if (Self(u)) t = u; return t; }
        foreach (var mi in p.Meshes)
        {
            if (mi.Skin != null || !GodotObject.IsInstanceValid(mi) || !mi.HasMeta(MeshMeta) || (string)mi.GetMeta(MeshMeta) != name) continue;
            var m = md.Meshes.FirstOrDefault(x => (x.FileName ?? x.Name) == name);
            if (m != null && (whole || self != null && m.FileName != null && m.FileName.StartsWith(self, StringComparison.Ordinal)
                    || m.ParentBone >= 0 && Top(m.ParentBone) >= 0)) return mi;
        }
        int bone = md.Bones.FindIndex(x => (x.FileName ?? x.Name) == name);
        int top = bone >= 0 ? Top(bone) : -1;
        string key = (prefix + "node_" + name).ValidateNodeName();
        if (bone >= 0 && (whole || top >= 0))
        {
            if (p.FxBones != null)
            {
                if (!GodotObject.IsInstanceValid(p.FxBones)) return null;
                int sb = ModelBuilder.FindBone(p.FxBones, md.Bones[bone].FileName ?? md.Bones[bone].Name);
                if (sb < 0) return null;
                if (p.FxBones.FindChild(key, false, false) is Node3D on) return on;
                var ba = new BoneAttachment3D { Name = key, BoneName = p.FxBones.GetBoneName(sb) };
                p.FxBones.AddChild(ba);
                return ba;
            }
            var world = ModelBuilder.ToGodot(md.Bones[bone].World);
            return Marker(p, prefix, key, whole ? ModelBuilder.ToGodot(md.RootLocal) * world
                : ModelBuilder.ToGodot(md.Bones[top].Rest) * ModelBuilder.ToGodot(md.Bones[top].World).AffineInverse() * world);
        }
        if (whole && name == md.RootName) return Marker(p, prefix, key, ModelBuilder.ToGodot(md.RootLocal));
        return null;
    }

    /// <summary>An empty node at <paramref name="onAttach"/> on a part's attach node, made on first use.</summary>
    static Node3D Marker(Part p, string prefix, string key, Transform3D onAttach)
    {
        var host = SlotHost(p, prefix);
        if (host.FindChild(key, false, false) is Node3D made) return made;
        var n = new Node3D { Name = key, Transform = onAttach };
        host.AddChild(n);
        return n;
    }

    /// <summary>One item's slot 1 effect <paramref name="xml"/> hung on the character (none when empty). The owner's graph
    /// holds the items' self nodes too: a parentNode that is no body bone is looked up in each item's self nodes
    /// (<see cref="SlotNode"/>; the dark fantasy mantle's wing bones), the graph root when none has it.</summary>
    void CharacterEffectOf(Node3D model, BuiltLook look, EquipItem item, string xml, HashSet<string> itemNodes, string prefix = null)
    {
        var skel = look.Skel;
        if (string.IsNullOrEmpty(xml)) return;
        prefix ??= CharacterPrefix(item.Id);
        var all = Effects.Get(xml);
        // a random part makes one child (CRandomEffect::vfunc_3, randomeffectparam.cpp:143-178)
        foreach (var part in Ms2.Formats.World.EffectRandom.PlayList(all, 0, Ms2.Formats.World.EffectRandom.Tick, idleParts))
        {
            if (part.TypeId is Ms2.Formats.World.EffectSkipTable.TypeSwoosh or Ms2.Formats.World.EffectSkipTable.TypeChaosLight)
            {
                // bound to the owner's graph: the trail nodes are looked up in all of it
                StripOrLight(all, part, model, model, null, prefix);
                continue;
            }
            if (part.Type != "nif" || string.IsNullOrEmpty(part.FilePath)) continue;
            string name = part.ParentNode ?? "";
            if (part.AttachKind == 2 && part.ApplyNodeTransform)
            {
                // attach type 2 (FUN_14154c260): a worn item's node of that name (FUN_14154d410), else the graph root
                var found = name.Length > 0 && itemNodes.Contains(name) ? ItemNode(look, name, prefix) : null;
                var mfx = found != null ? HangOnMesh(found, name, part, prefix, $"item {item.Id} idle effect")
                    : HangPart(model, part, prefix, $"item {item.Id} idle effect");
                if (mfx != null) IdleEffects++;
                continue;
            }
            if (!part.AttachToNode || !part.ApplyNodeTransform) { IdleEffectsOpen++; continue; }
            Node3D parent;
            int bone = ModelBuilder.FindBone(skel, name);
            if (bone >= 0)
            {
                var att = new BoneAttachment3D { Name = prefix + "attach", BoneName = skel.GetBoneName(bone) };
                skel.AddChild(att);
                parent = att;
            }
            else if (itemNodes.Contains(name) && ItemNode(look, name, prefix) is { } on) parent = on;
            else parent = model;    // no node of that name anywhere: the graph root
            if (HangPart(parent, part, prefix, $"item {item.Id} idle effect") != null) IdleEffects++;
        }
    }

    /// <summary>
    /// An attach type 2 ("Mesh") part hung at a worn item's node <paramref name="node"/>, named <paramref name="name"/> (a mesh, a bone of the item's own
    /// skeleton, or a rigid nif node's marker, <see cref="SlotNode"/>). CNifEffect::FUN_14154c260 (nifeffectparam.cpp:1118-1140)
    /// takes the node's parent as the target and, after FUN_14154c580, sets the effect root's local transform to the node's
    /// local transform: the part sits where the node is, without its own transform. With a SeparateNode the root is that
    /// node, whose world ignores its local (separatenode.cpp:56-70), so the part keeps its own transform on the parent, as
    /// <see cref="EffectAttach.Hang"/> does for skill effects. A bone's local is read once, as the client sets it once.
    /// </summary>
    internal Node3D HangOnMesh(Node3D node, string name, Ms2.Formats.World.EffectPart part, string prefix, string what)
    {
        // a part the effect quality skips builds nothing, not even the nodes it would hang on (HangPart's own skip)
        if (Ms2.Formats.World.EffectLod.PartSkipped(part.LodSkipLevel, Ms2.Formats.World.EffectLod.Step)) return null;
        Node3D target;
        Transform3D local;
        if (node is BoneAttachment3D ba && ba.GetParent() is Skeleton3D sk && sk.FindBone(ba.BoneName) is int b and >= 0)
        {
            int up = sk.GetBoneParent(b);
            local = sk.GetBonePose(b);
            if (up < 0) target = sk;
            else
            {
                string key = (prefix + "up_" + sk.GetBoneName(up)).ValidateNodeName();
                if (sk.FindChild(key, false, false) is Node3D on) target = on;
                else { var att = new BoneAttachment3D { Name = key, BoneName = sk.GetBoneName(up) }; sk.AddChild(att); target = att; }
            }
        }
        else
        {
            target = node.GetParentOrNull<Node3D>();
            local = node.Transform;
        }
        if (target == null) return null;
        bool separate = !(part.UpdateTranslate && part.UpdateRotation && part.UpdateScale);
        if (separate) return HangPart(target, part, prefix, what);
        var at = new Node3D { Name = (prefix + "mesh_" + name).ValidateNodeName(), Transform = local };
        target.AddChild(at);
        var fx = HangPart(at, part, prefix, what);
        if (fx == null) { at.QueueFree(); return null; }
        fx.Transform = Ui.EffectNif.ZUp.AffineInverse();    // the node's local in place of the part's own
        return fx;
    }

    /// <summary>A node of that name in a worn item's self nodes (<see cref="SlotNode"/>), the first item's; null when none.</summary>
    static Node3D ItemNode(BuiltLook look, string name, string prefix)
    {
        foreach (var q in look.Parts.Values)
            if (q.FxParent != null && GodotObject.IsInstanceValid(q.FxParent) && SlotNode(q, name, prefix) is { } n) return n;
        return null;
    }

    /// <summary>A character's battle stance as its equip models read it (PC vfunc_65, PCBase m_unk_160, pcbase.cpp:1284) and
    /// the applier that built its look last; kept per character node, so a look built again (or not yet) keeps it.</summary>
    sealed class Stance { public bool InBattle; public EquipApplier Owner; }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Node3D, Stance> stances = new();

    /// <summary>Whether a character is in battle stance for its equip models (<see cref="SetBattleStance"/>).</summary>
    public static bool InBattleStance(Node3D visual) => visual != null && stances.TryGetValue(visual, out var s) && s.InBattle;

    /// <summary>
    /// A character's battle stance put on its equip models: the stance change (PCBase::SetEmotion, pcbase.cpp:1264-1279; PC
    /// pc.cpp:1251) runs CEquipment::FUN_1411e89d0 (equipment.cpp:1814-1828) to CEquipModel::vfunc_32 (equipmodel.cpp:847), which
    /// runs FUN_141202bd0 again (equipmodel.cpp:1113-1131): each item's slot 0 effect goes to battleIdle in the stance and back
    /// to idle out of it, its slot 1 effect to characterBattleIdle and back to characterIdle. FUN_141202d20 keeps the running
    /// effect when the slot's two names are the same (sameBattleIdle, sameCharacterBattleIdle) and the slot holds one; otherwise FUN_141203660 (equipmodel.cpp:1252-1280) releases the slot
    /// and starts the new name, none when it is empty. The stance is kept for a look built later.
    /// </summary>
    public static void SetBattleStance(Node3D visual, bool inBattle)
    {
        if (visual == null) return;
        var st = stances.GetOrCreateValue(visual);
        if (st.InBattle == inBattle) return;
        st.InBattle = inBattle;
        st.Owner?.StanceChanged(visual, inBattle);
    }

    void StanceChanged(Node3D visual, bool inBattle)
    {
        if (!GodotObject.IsInstanceValid(visual) || !looks.TryGetValue(visual, out var look)) return;
        if (look.EffectsHidden) return;     // the stance is kept; the show plays its effects (FUN_141203660 :1267-1270)
        var model = visual.GetNodeOrNull<Node3D>("Model");
        if (model == null) return;
        HashSet<string> itemNodes = null;
        foreach (var item in look.Shown)
        {
            if (!IdleNamesOf(item.Id, out var names)) continue;
            // slot 0 the same way (keep flag sameBattleIdle, FUN_141202bd0 equipmodel.cpp:1124, :1127)
            var running0 = model.FindChildren(SlotPrefix(item.Id) + "*", "", true, false);
            if (!(names.SameBattleIdle && running0.Count > 0))
            {
                foreach (var fx in running0) { fx.Name = "old_" + fx.Name; fx.QueueFree(); }
                itemNodes ??= NodeNamesOf(look);
                SlotOrOwnerEffectOf(model, look, item, names.Slot0(inBattle), itemNodes);
            }
            string prefix = CharacterPrefix(item.Id);
            var running = model.FindChildren(prefix + "*", "", true, false);
            if (names.SameCharacterBattleIdle && running.Count > 0) continue;
            foreach (var fx in running) { fx.Name = "old_" + fx.Name; fx.QueueFree(); }
            itemNodes ??= NodeNamesOf(look);
            CharacterEffectOf(model, look, item, names.Character(inBattle), itemNodes);
        }
    }

    /// <summary>
    /// A swoosh or chaoslight part of an item idle effect, made as the effect service makes it for any target (CreateEffect,
    /// effectservice.cpp:288-345: CSwooshEffect::vfunc_3, swoosheffectparam.cpp:284-345; ChaosLightEffect::vfunc_3,
    /// uichaoslightdialog.cpp:349) with the owner's kind (<see cref="OwnerKind"/>). The swoosh's two trail nodes are looked up
    /// by name under the bound node (GetObjectByName): <paramref name="within"/> for slot 0 (the item's attach node: its own
    /// skeleton and what hangs on its self nodes), the character's whole graph for slot 1. The chaoslight lights the owner's
    /// character meshes whatever the bound node is (its vfunc_3 takes the owner's nodes). The node is put under
    /// <paramref name="under"/> named with the effect's prefix, so the slot's release frees it with the nif parts.
    /// CreateEffect's view test at the made part's place (effectservice.cpp:335-343) is left out on purpose, for these and the
    /// nif parts: the item effect target (FUN_141203660, equipmodel.cpp:1271-1276) carries the owner's kind, myPC's distance is
    /// 0 in every effectOption quality (never out of view), and another PC's is 1500-3000. The test runs once at creation and
    /// nothing remakes a refused part when the PC comes near (FUN_141202bd0 runs again only on a stance change, a tag change
    /// or a re-dress: equipmodel.cpp:438, :730, :847; CEquipItem::FUN_1411dd280, equipitem.cpp:499), so on the client a PC
    /// that appears farther away keeps its item effects off until then. That is a visible defect, not a look to keep.
    /// A chaoslight has no place (CEffect::vfunc_8 returns 0, effectservice.cpp:399), so it is never tested.
    /// </summary>
    void StripOrLight(IReadOnlyList<Ms2.Formats.World.EffectPart> all, Ms2.Formats.World.EffectPart part, Node3D model, Node3D under, IReadOnlyList<Node3D> within, string prefix)
    {
        Node3D made;
        if (part.TypeId == Ms2.Formats.World.EffectSkipTable.TypeSwoosh)
        {
            made = SwooshEffect.Make(all, part, model, OwnerKind, mb, Scene, within);
            if (made != null) IdleSwooshes++;
        }
        else
        {
            made = ChaosLightEffect.Make(part, model.GetParentOrNull<Node3D>() ?? model);
            if (made != null) IdleChaosLights++;
        }
        if (made == null) return;
        made.Name = (prefix + made.Name + under.GetChildCount()).ValidateNodeName();
        under.AddChild(made);
    }

    /// <summary>The radius (world units, about 4 m) around an item effect part inside which it counts as in view (off view it
    /// is hidden and its particles stop): wide enough for every item idle effect's meshes and particles. Of the 158 item idle
    /// nif parts (KMS itemdata idle / battleIdle / characterIdle / characterBattleIdle) the farthest reach from the effect's
    /// origin over 300 frames is 361 (the dimsum hat's particles; three fishing rods 313-354), so 400 leaves a margin and no
    /// part is cut at the screen edge.</summary>
    public const float IdleViewRadius = 400f;

    /// <summary>An effect nif's scene (a swoosh's nifPath), shared through the process's model cache.</summary>
    EffectScene Scene(string nifPath)
    {
        string entry = nifPath.Replace('\\', '/').ToLowerInvariant();
        if (fxScenes.TryGetValue(entry, out var sc)) return sc;
        return fxScenes[entry] = CombatLayer.SharedScene(packs, mb, entry, NifCache.CacheClass.DependTime, null, "item idle effect scene");
    }

    /// <summary>One nif part of an item effect built and hung under <paramref name="parent"/> (in a SeparateNode when its
    /// update bits are not all set, FUN_14154c580), its nodes named with <paramref name="prefix"/>; a start delay shows it
    /// later and a part that does not loop goes after its duration (CEffect::vfunc_9). Null when the nif cannot be built, or
    /// when the effect quality's part skip leaves the part out (lodSkipLevel above the step, CNifEffect::vfunc_3,
    /// nifeffectparam.cpp:768-771, as CombatLayer's parts). The client also refuses a part out of view when it is made
    /// (:763-767, unless offSkip); here the part is made and its particle systems skip their simulation while out of view
    /// (<see cref="EffectInstance.OffViewRadius"/>), so a wearer who walks into view shows it.</summary>
    internal Node3D HangPart(Node3D parent, Ms2.Formats.World.EffectPart part, string prefix, string what)
    {
        if (Ms2.Formats.World.EffectLod.PartSkipped(part.LodSkipLevel, Ms2.Formats.World.EffectLod.Step)) return null;
        Node3D fx;
        try { fx = Ui.EffectNif.Build(mb, packs, part, part.StartDelay, part.OffSkip ? 0f : IdleViewRadius); }
        catch (Exception ex) { GD.PushWarning($"{what} {part.FilePath}: {ex.Message}"); return null; }
        Node3D holder = parent;
        if (!(part.UpdateTranslate && part.UpdateRotation && part.UpdateScale))
        {
            holder = new Ui.SeparateNode3D(part.UpdateTranslate, part.UpdateRotation, part.UpdateScale);
            parent.AddChild(holder);
        }
        fx.Name = prefix + fx.Name;
        if (holder is Ui.SeparateNode3D) holder.Name = prefix + "separate";
        fx.Visible = part.StartDelay <= 0;
        holder.AddChild(fx);
        var tree = (Engine.GetMainLoop() as SceneTree);
        if (part.StartDelay > 0 && tree != null)
            TreeTimers.After(tree, part.StartDelay, () => { if (GodotObject.IsInstanceValid(fx)) fx.Visible = true; });
        if (!part.Loop && part.Duration > 0 && tree != null)
            TreeTimers.After(tree, part.StartDelay + part.Duration, () => { if (GodotObject.IsInstanceValid(fx)) fx.QueueFree(); });
        return fx;
    }

    /// <summary>Whether this applier's characters show the enchant glow (the field's players; a dialog's avatar does not).</summary>
    public bool EnchantGlow;
    /// <summary>The slots the last <see cref="Reapply"/> rebuilt (0: no model changed, only the worn items and glows).</summary>
    public int SlotsRebuilt { get; private set; }
    /// <summary>The graphic option "show enchant effect" (GameOption m_bEnchantEffect, gameoption.cpp:1442-1448); tests set it.</summary>
    public static Func<bool> EnchantEffectShown = () => GameOptions.Current?.GraphicOption?.ShowEnchantEffect ?? true;
    /// <summary>The optimizer option "show physx" on other PCs (GameOption.Optimizer.ShowPhysx, CEquipModel::FUN_141201780 @0x141201780, equipmodel.cpp:866; default false); tests set it.</summary>
    public static Func<bool> OtherPcPhysxShown = () => GameOptions.Current?.OptimizerOption?.ShowPhysx ?? false;
    /// <summary>Enchant glow effects hung since start, and the glow parts left out (not attached to their node).</summary>
    public int EnchantGlows, EnchantGlowsOpen;
    readonly List<(MeshInstance3D Mesh, Transform3D Point)> glowPoints = new();

    /// <summary>The enchant glow nodes on a character this applier built (for the checks); 0 when none.</summary>
    public int GlowNodes(Node3D visual)
    {
        if (!looks.TryGetValue(visual, out var l)) return 0;
        int n = 0;
        foreach (var g in l.GlowNodes) if (GodotObject.IsInstanceValid(g) && !g.IsQueuedForDeletion()) n++;
        return n;
    }

    /// <summary>
    /// The option toggle (WorldService FUN_141bd41d0 / FUN_141bd4260, worldservice_1.cpp:7271-7292, run from the graphic
    /// option's apply, gameoption.cpp:1442-1448): every character's CEquipment refreshes its glow (FUN_1411e6e70,
    /// equipment.cpp:1972) or takes effect slot 2 off each model (FUN_1411ea320, equipment.cpp:1758). False when this
    /// applier did not build <paramref name="visual"/>.
    /// </summary>
    public bool RefreshEnchantGlow(Node3D visual, bool on)
    {
        if (visual == null || !GodotObject.IsInstanceValid(visual) || !looks.TryGetValue(visual, out var look)) return false;
        PlayEnchantGlows(visual, look, on);
        return true;
    }

    /// <summary>
    /// CEquipItem::FUN_1411dd280 (equipitem.cpp:499-518): an item that can glow (CItemData::FUN_14053d2f0) puts the glow on
    /// each of its models while the option is on; CEquipModel::FUN_141200230 (equipmodel.cpp:546-559) hangs the effect
    /// FUN_141203830 names in effect slot 2 on the model's Point01 node (none: no glow), and FUN_141203660 (:1241-1280) takes
    /// the slot's old effect off first and makes nothing for an empty name. Here the old glow nodes go, then each worn item's
    /// glow hangs on its weapon's Point01 (one per hand model; a kfm weapon's own Point01 bone).
    /// </summary>
    void PlayEnchantGlows(Node3D visual, BuiltLook look, bool shown)
    {
        foreach (var g in look.GlowNodes)
            if (GodotObject.IsInstanceValid(g) && !g.IsQueuedForDeletion()) { g.Name = "old_" + g.Name; g.QueueFree(); }
        look.GlowNodes.Clear();
        look.GlowNifs.Clear();
        if (!EnchantGlow || !shown || look.EffectsHidden) return;     // hidden: no glow until the show (FUN_141203660 :1267-1270)
        var rig = RigOf(visual);
        foreach (var (slot, part) in look.Parts)
        {
            string xml = EnchantNif(look, part.Item);
            if (xml.Length == 0) continue;
            look.GlowNifs[slot] = xml;
            var parts = Ms2.Formats.World.EffectRandom.PlayList(Effects.Get(xml), 0, Ms2.Formats.World.EffectRandom.Tick, idleParts);
            if (parts.Count == 0) continue;
            glowPoints.Clear();
            rig?.WeaponPoints(slot, glowPoints);
            foreach (var (mesh, point) in glowPoints)
                HangGlow(look, mesh, new Node3D { Transform = point }, slot, parts);
            if (glowPoints.Count == 0 && kfmWeapons.TryGetValue(look.Skel, out var bySlot) && bySlot.TryGetValue(slot, out var w)
                && GodotObject.IsInstanceValid(w) && w.FindBone(Ms2.Formats.World.EffectAttachRule.WeaponPointNode) is int bone and >= 0)
                HangGlow(look, w, new BoneAttachment3D { BoneName = w.GetBoneName(bone) }, slot, parts);
        }
    }

    void HangGlow(BuiltLook look, Node3D owner, Node3D point, EquipSlot slot, List<Ms2.Formats.World.EffectPart> parts)
    {
        point.Name = $"itemenchant_{slot}";
        owner.AddChild(point);
        int hung = 0;
        foreach (var part in parts)
        {
            if (part.Type != "nif" || string.IsNullOrEmpty(part.FilePath)) continue;
            // the glow files hang one looping nif on the node they are given (attachToNode, applyNodeTransform, no parentNode)
            if (!part.AttachToNode || !part.ApplyNodeTransform) { EnchantGlowsOpen++; continue; }
            if (HangPart(point, part, $"itemenchant_{slot}_", "enchant glow") != null) { EnchantGlows++; hung++; }
        }
        // a glow none of whose parts hung leaves no node behind
        if (hung > 0) look.GlowNodes.Add(point);
        else { owner.RemoveChild(point); point.Free(); }
    }

    /// <summary>
    /// The glow after a change that rebuilt no model: CEquipModel::FUN_141203660 (equipmodel.cpp:1241-1280) swaps effect slot 2
    /// only when the name FUN_141203830 gives differs. Here the glows are hung again only when some slot's glow file changed
    /// (a grade step, an item taken off or put on under a skin, the option); the same file keeps its nodes.
    /// </summary>
    void SyncEnchantGlows(Node3D visual, BuiltLook look, bool shown)
    {
        int n = 0;
        if (EnchantGlow && shown && !look.EffectsHidden)
            foreach (var (slot, part) in look.Parts)
            {
                string xml = EnchantNif(look, part.Item);
                if (xml.Length == 0) continue;
                n++;
                if (!look.GlowNifs.TryGetValue(slot, out var had) || had != xml) { PlayEnchantGlows(visual, look, shown); return; }
            }
        if (n != look.GlowNifs.Count) PlayEnchantGlows(visual, look, shown);
    }

    /// <summary>
    /// CEquipModel::FUN_141203830 (equipmodel.cpp:1284-1320): "" for an item that cannot glow; a skin (outfit layer) item takes
    /// the glow of the item worn under it in its slot (none, or one that cannot glow: ""), in the skin's own shape when the
    /// skin's enchantShape is 100 or more (GetEnchantNif with the skin's kind and the worn item's levels); else the item's own
    /// CItem::GetEnchantNif (item.cpp:2113-2115).
    /// </summary>
    string EnchantNif(BuiltLook look, EquipItem item)
    {
        if (!CanGlow(item.Id)) return "";
        var enchants = shared.Enchants ??= new Ms2.Formats.World.EnchantEffectTable(packs);
        if (!shared.Skins.Contains(item.Id)) return OwnNif(enchants, item);
        EquipItem under = null;
        foreach (var w in look.Worn)
            if (w.Slot == item.Slot && !ReferenceEquals(w, item) && !shared.Skins.Contains(w.Id)) { under = w; break; }
        if (under == null || !CanGlow(under.Id)) return "";
        int shape = shared.EnchantShapes.GetValueOrDefault(item.Id, 1);
        return shape >= 100
            ? enchants.Nif(WeaponSubtype(item.Id), under.Enchant?.Level ?? 0, under.LimitBreak?.Level ?? 0, shape)
            : OwnNif(enchants, under);
    }

    string OwnNif(Ms2.Formats.World.EnchantEffectTable enchants, EquipItem item) =>
        enchants.Nif(WeaponSubtype(item.Id), item.Enchant?.Level ?? 0, item.LimitBreak?.Level ?? 0, shared.EnchantShapes.GetValueOrDefault(item.Id, 1));

    /// <summary>Whether an item is a skin (an outfit layer item that takes the glow of the item worn under it).</summary>
    public bool IsSkin(int id)
    {
        if (!shared.Skins.Contains(id)) FindItem(id);
        return shared.Skins.Contains(id);
    }

    bool CanGlow(int id)
    {
        if (!shared.Glows.Contains(id)) FindItem(id);    // the row is read with the item's model
        return shared.Glows.Contains(id);
    }

    /// <summary>Optional clock override (ms) for <see cref="Ms2.Ui.Items.ItemColorCycle"/> creation; defaults to <see cref="Time.GetTicksMsec"/>.</summary>
    public Func<ulong> ClockMs;
    /// <summary>Optional &lt;customize&gt; override for tests on data sets whose items do not carry multi-slot heads.</summary>
    internal Func<int, XElement> CustomizeOverride;

    /// <summary>CItemExtraData::vfunc_4 + InitColorsFromPalette (itemextradata.cpp:165-174, 299-309) for a multi-slot item.</summary>
    Ms2.Ui.Items.ItemColorCycle BuildCycle(EquipItem item, XElement im)
    {
        if (Palettes == null) return null;
        var cust = CustomizeOverride?.Invoke(item.Id)
            ?? Ms2.Ui.Items.ItemFiles.ColourHead(im, () => packs.Exists("Xml", $"itemdata/{item.Id / 100000}.xml") ? null : shared.Item(packs, item.Id));
        if (cust == null) return null;
        var head = Ms2.Ui.Items.ItemModelTable.HeadOf(cust, Array.Empty<int>());
        if (!head.MultiColor || head.Palette == 0) return null;
        ulong now = ClockMs != null ? ClockMs() : Time.GetTicksMsec();
        return Ms2.Ui.Items.ItemColorCycle.Build(head, Palettes.Table, item.Color, now);
    }

    /// <summary>The record's dye, else the item model's default (customize colorPalette / defaultColorIndex).</summary>
    EquipColor? DyeOf(EquipItem item, XElement im)
    {
        var c = item.Color;
        if (c.IsDyed) return c;                // a colour set by hand has alpha 0 (EquipColor.IsDyed)
        // a preset that names no palette: the item's own customize (GMS2's item files; ItemModelTable.ForItem)
        // (only the per-item layout has such rows: the KMS itemdata files are not parsed again here)
        var cust = Ms2.Ui.Items.ItemFiles.ColourHead(im, () => packs.Exists("Xml", $"itemdata/{item.Id / 100000}.xml") ? null : shared.Item(packs, item.Id));
        if (Palettes == null || cust == null || (string)cust.Attribute("color") != "1") return null;
        if (!int.TryParse((string)cust.Attribute("colorPalette"), out int pal)) return null;
        int.TryParse((string)cust.Attribute("defaultColorIndex"), out int idx);
        return Palettes.Equip(pal, idx);
    }

    /// <summary>The palette default <see cref="DyeOf"/> would give an item whose record carries no dye (null when it has none). For the checks:
    /// the decal no longer takes it, so this counts the decals whose colour changed.</summary>
    internal EquipColor? DefaultDyeOf(EquipItem item) => DyeOf(item, FindItem(item.Id));

    static Vector3 V(Rgba c) => new(c.R / 255f, c.G / 255f, c.B / 255f);

    /// <summary>Sets the dye colours of a mesh drawn with the character shader: skin=true for the skin material only, false for the rest.
    /// Returns the tinted override ShaderMaterial, or null when the mesh is not tinted. Under a running texture override the
    /// colours go to the material it puts back (<see cref="TextureOverrideEffect.DyeUnder"/>): they sit below its layer.</summary>
    internal static ShaderMaterial SetColors(MeshInstance3D n, bool skin, Rgba? c0, Rgba? c1, Rgba? c2)
    {
        var over = n.GetSurfaceOverrideMaterial(0) as ShaderMaterial;
        var sm = over ?? NodeFade.Unfaded(n, 0) as ShaderMaterial;
        if (sm == null || sm.GetShaderParameter(ShaderParam.Skin).AsBool() != skin) return null;
        if (over != null && TextureOverrideEffect.DyeUnder(n, 0) is { } under) over = under;
        var copy = over ?? MaterialCopy.Of(sm);
        if (c0 is { } a) copy.SetShaderParameter(ShaderParam.Color0, V(a));
        if (c1 is { } b) copy.SetShaderParameter(ShaderParam.Color1, V(b));
        if (c2 is { } c) copy.SetShaderParameter(ShaderParam.Color2, V(c));
        if (over == null) { n.SetSurfaceOverrideMaterial(0, copy); BoostMaterials.Swapped(n); }
        // a fade running on the mesh draws its blended copy of the surface's material (NodeFade.SwapOverride): the colours
        // the surface shows go on it too (SetNodeAlpha leaves the dye as it is); those under a texture override do not show
        NodeFade.Resync(n);
        return copy;
    }

    static string BaseName(StringName n) => n.ToString();

    /// <summary>
    /// CEquipModel::GetPartName (@0x1412029d0, equipmodel.cpp:1084-1102): the sheathed target node of an asset. When a
    /// dual-wield OH item (CItemData::FUN_14053d510 @0x14053d510, itemdata.cpp:925-934: subtype 31 dagger or 34 star) is
    /// worn in LH (slot 4), "_L_"/" L " and "_R_"/" R " in targetnode are swapped so the left-hand weapon sheathes on the
    /// opposite side (Weapon_Side_R_Point).
    /// </summary>
    static string SheathedTarget(XElement asset, EquipSlot equippedSlot, int subtype)
    {
        string target = (string)asset.Attribute("targetnode");
        if (string.IsNullOrEmpty(target) || equippedSlot != EquipSlot.LH || subtype is not (31 or 34)) return target;
        if (target.Contains("_L_", StringComparison.Ordinal)) return target.Replace("_L_", "_R_", StringComparison.Ordinal);
        if (target.Contains("_R_", StringComparison.Ordinal)) return target.Replace("_R_", "_L_", StringComparison.Ordinal);
        if (target.Contains(" L ", StringComparison.Ordinal)) return target.Replace(" L ", " R ", StringComparison.Ordinal);
        if (target.Contains(" R ", StringComparison.Ordinal)) return target.Replace(" R ", " L ", StringComparison.Ordinal);
        return target;
    }

    /// <summary>
    /// The asset's dummy offset for a gender (gender 2 = both) on <paramref name="targetNode"/>: ModelPart::Load
    /// (@0x140543ca0, itemdatastruct.cpp:393-394) defaults an omitted dummy targetnode to the asset's sheathed targetnode,
    /// and FUN_141200390 (@0x141200390, equipmodel.cpp:563-604) resets the attach node to identity before applying the
    /// first dummy whose sequence is empty and whose targetnode matches the current parent node.
    /// </summary>
    static Transform3D DummyOf(XElement asset, int gender, string targetNode = null)
    {
        // The one copy of the client's rule: ItemModelTable.Asset.DummyFor (last matching entry wins, sequence entries need the
        // character's sequence, which a static attach never has). degrees to radians, then efd::Matrix3::FromEulerAnglesXYZ
        // (equipmodel.cpp:589-591): Gamebryo's rotations turn clockwise about each axis
        var parsed = Ms2.Ui.Items.ItemModelTable.ParseAsset(0, "", asset);
        var (t, r) = parsed.DummyFor(gender, targetNode ?? parsed.TargetNode, "");
        return ModelBuilder.ToGodot(new Xform(new Vec3(t.X, t.Y, t.Z), DummyWorld.EulerXyz(r.X, r.Y, r.Z), 1));
    }

    static double[] Floats(string s)
    {
        var v = new double[3];
        var parts = (s ?? "").Split(',');
        for (int i = 0; i < 3 && i < parts.Length; i++)
            double.TryParse(parts[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v[i]);
        return v;
    }

    List<MeshInstance3D> Attach(Part part, Skeleton3D skel, ModelData body, ModelData md, XElement asset, EquipItem item, int gender,
        int subtype, out List<WeaponHook> weaponHooks)
    {
        var made = new List<MeshInstance3D>();
        weaponHooks = item.Slot is EquipSlot.RH or EquipSlot.LH ? new() : null;
        // Rigid items, as the client attaches them: the item's self nodes are every node whose name starts with the
        // asset's selfnode, the outermost on each path (CP, CPA; HR0 and HR1 for "HR"; a node named exactly selfnode
        // too): FUN_141422110, itemugcmesh.cpp:295-320 (GetObjectByName, then a breadth-first walk that stops at the
        // first prefix match). Each one hangs under an attach node on the target node ("Equip_Attach_Transform" + part
        // name, CreateAttachNode, equipmodel.cpp:1165) and keeps its own local transform (CNifModel::vfunc_12,
        // nifmodel.cpp:232-249), so a node that carries the head-relative offset (CP, HR0) keeps it. The attach node is
        // turned and moved by the asset's dummy for the gender (Euler XYZ degrees, then a translation); dummies tied to an
        // animation sequence are left out (observed, not cited).
        // A replace item whose target is not a body node (hair on "HR") hangs on Bip01 Head instead. Observed rule, not
        // the client's: CNifModel::vfunc_13 (nifmodel.cpp:260-283) attaches the self nodes of any replace="1" asset to
        // Bip01 Head (to the NIF root when the asset's ani is set) when CEquipment::FUN_1411e99a0 allows it; it does not
        // test whether the target is a body node. FUN_1411e99a0 (equipment.cpp:2492-2533) returns 0 only when the wearer
        // has no actor manager or NIF root, so the replace attribute is the whole gate.
        string selfName = (string)asset.Attribute("selfnode");
        bool replace = (string)asset.Attribute("replace") == "1";
        Transform3D? selfInv = null;
        if (selfName != null)
        {
            int sb = md.Bones.FindIndex(b => b.Name == selfName);
            var sm = md.Meshes.FirstOrDefault(x => x.FileName == selfName && !x.Skinned);
            if (sb >= 0) selfInv = ModelBuilder.ToGodot(md.Bones[sb].World).AffineInverse();
            else if (sm != null)
                selfInv = ((sm.ParentBone >= 0 ? ModelBuilder.ToGodot(md.Bones[sm.ParentBone].World) : Transform3D.Identity) * ModelBuilder.ToGodot(sm.Local)).AffineInverse();
        }
        string sheathedTarget = SheathedTarget(asset, item.Slot, subtype);
        var dummy = DummyOf(asset, gender, sheathedTarget);
        // the item's Point01 node (CEquipItem::FindPoint01Node, equipitem.cpp:604-613), where attach type 3 / 4 effect parts hang
        int pointBone = md.Bones.FindIndex(b => (b.FileName ?? b.Name) == Ms2.Formats.World.EffectAttachRule.WeaponPointNode);
        bool selfNodesMade = false;
        // the nif's own transform controllers move its nodes (the propeller's CP01, saturn's CP_Titan, the rain cloud's CP): the
        // self nodes are attached into the owner's scene graph (CNifModel::vfunc_12, nifmodel.cpp:232-257), and that graph's
        // update runs their controllers (NiNode::UpdateDownwardPass calls UpdateObjectControllers, NiNode.cpp:194-203), so a
        // self node keeps playing its controllers under the attach node. A rigid self mesh a controller moves gets a carrier node at its placement and draws at the
        // carrier times its motion (MotionKeys), sampled into one clip per item. No worn rigid weapon has a controller (the census).
        // The empty nodes SelfNodes makes for effect parts keep their rest place: no item effect names a self node of a nif with
        // controllers (SelfNodeSweepTests.NoItemEffectNodeOfARigidItemIsMovedByAController).
        var controllers = weaponHooks == null ? ModelBuilder.ControllersOf(md) : null;
        Animation motionClip = null;
        Node motionHost = null;
        // only the objects FUN_141422110 collects are attached (CNifModel::vfunc_12 / vfunc_13, nifmodel.cpp:232-290); the
        // nif's root is in no scene, so the rest never draws (ModelData.SelfCollected): the PA meshes in a CL asset's file
        // (the PA asset of the same item draws them), the Biped Object helpers of gloves and shoes, the skinned MT mesh beside
        // a tail's Point01
        var collected = md.SelfCollected(selfName);
        // STILL-OPEN: an asset whose self node collects no mesh at all draws nothing on the client (the halloween tail 11800371,
        // MT_Point01 empty with its skins on the root; the GMS2 tiger tails and fairies, Point01 empty or missing), but no client
        // capture shows it and the GMS2 files were remade with the skin on the root, so such an asset keeps drawing its whole
        // file as before (SelfNodeSweepTests lists them per data set)
        if (collected != null && Array.IndexOf(collected, true) < 0) collected = null;
        for (int mk = 0; mk < md.Meshes.Count; mk++)
        {
            if (collected != null && !collected[mk]) continue;
            var m = md.Meshes[mk];
            string meshName = $"eq{item.Id}_{m.Name}";
            if (skel.GetNodeOrNull(meshName) != null || skel.GetNodeOrNull(meshName + "_attach") != null)
                meshName = $"eq{item.Id}_{item.Slot}_{m.Name}";
            var mi = new MeshInstance3D { Name = meshName, Mesh = Mesh(m) };
            // SetShadowCaster @0x141567330 (unit_141567000.cpp; for a merged mesh the call is CEquipment::MergeMeshes, equipment.cpp:2436) skips a "NoShadow"-tagged subtree (ModelMesh.NoShadow)
            if (m.NoShadow) mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            mi.SetMeta("mesh", m.FileName ?? m.Name);
            Skin skin = null;
            if (m.Skinned)
            {
                // FUN_141421f30 (itemugcmesh.cpp:271-290) swaps the skin's root parent and bones for the body's nodes of the
                // same names and keeps the skin's bone transforms, so each mesh binds through its own skin bone transforms
                // (as ModelBuilder.SkinOf), not through the item file's node pose; by the file's name: an item holding a
                // second copy of the skeleton (11400479_f_strikerredtop has three Bip01 trees) binds every copy to the
                // body's bone of that name; binds only for the bones the mesh is weighted to (ModelBuilder.SkinOf)
                SpawnCost.Enter(SpawnCost.Part.Skin);
                skin = new Skin();
                int binds = ModelBuilder.SkinBindCount(md, m);
                for (int k = 0; k < binds; k++)
                {
                    int i = ModelBuilder.SkinBindBone(md, m, k);
                    int bi = ModelBuilder.FindBone(skel, md.Bones[i].FileName ?? md.Bones[i].Name);
                    skin.AddBind(bi >= 0 ? bi : 0, ModelBuilder.BindOf(md, m, i));
                }
                SpawnCost.Leave();
                skel.AddChild(mi);
                mi.Skin = skin; mi.Skeleton = "..";
            }
            else
            {
                // rigid: the item's self node sits on the body's target node (a bone, or a rigid body mesh under a bone)
                var root = SelfRootOf(md, m, selfName);
                Transform3D? rel = root is { } sr ? sr.Local * sr.Rel : null;
                // targetLocal: the target node relative to its bone
                if (TargetNode(skel, body, sheathedTarget ?? "Bip01 Head", replace && rel != null, item.Id) is not (var bone, var targetLocal))
                {
                    mi.Free();      // no attach node: the mesh is hung nowhere (TargetMissed)
                    continue;
                }
                var att = NewAttach(skel, mi.Name + "_attach", bone);
                var parentWorld = m.ParentBone >= 0 ? ModelBuilder.ToGodot(md.Bones[m.ParentBone].World) : Transform3D.Identity;
                // a drawn mesh with no self root (no selfnode, or a root whose name only starts with the selfnode): on the
                // self node's frame, or on its own parent node; no selfnode keeps identity
                var selfFallback = selfName != null ? parentWorld.AffineInverse() : Transform3D.Identity;
                var baseLocal = rel is { } r ? r : (selfInv ?? selfFallback) * parentWorld * ModelBuilder.ToGodot(m.Local);
                Node3D placed = mi;
                if (root is { } rm && controllers != null && MotionKeys(controllers, md, m, rm.Key) is { } keys)
                {
                    placed = new Node3D { Name = mi.Name + "_motion" };
                    att.AddChild(placed);
                    placed.AddChild(mi);
                    motionClip ??= ModelBuilder.NewClip(controllers);
                    motionHost ??= att;
                    AddMotionTracks(motionClip, new NodePath($"{att.Name}/{placed.Name}/{mi.Name}"), keys, controllers.Duration);
                }
                else att.AddChild(mi);
                placed.Transform = targetLocal * dummy * baseLocal;
                // the attach node: on the target node for a worn item; a weapon's moves with the stance (the rig moves the
                // weapon's mesh, WeaponHook), so it is the mesh's frame with the mesh's place on the attach node undone
                if (part.FxParent == null)
                {
                    part.FxParent = weaponHooks != null ? mi : att;
                    part.FxAttach = weaponHooks != null ? baseLocal.AffineInverse() : targetLocal * dummy;
                    part.FxModel = md; part.FxSelf = selfName;
                }
                // the carrier, when there is one, is what the cap placement moves (the motion rides on it)
                if (root is { } ro) part.Roots.Add(new SelfRoot { Key = ro.Key, Node = placed, Prefix = targetLocal * dummy, Local = ro.Local, Rel = ro.Rel });
                if (!selfNodesMade && rel != null)
                {
                    selfNodesMade = true;
                    SelfNodes(part, att, md, selfName, targetLocal * dummy);
                }
                Transform3D? point = pointBone >= 0
                    ? (parentWorld * ModelBuilder.ToGodot(m.Local)).AffineInverse() * ModelBuilder.ToGodot(md.Bones[pointBone].World) : null;
                weaponHooks?.Add(new WeaponHook(att, mi, bone, targetLocal, baseLocal, point));
            }
            // the glow pass: the client's glow click draws every object of the main view whose material passes
            // MS2MaterialSwapProcessor's test (PostProcessingService::CreateGlowClick @0x1416a92e0, postprocessingservice.cpp:2810-2840;
            // FUN_1414cffc0, ms2materialswapprocessor.cpp:158-170: no 0x400 flag, a glow map while the field's render flag is set,
            // a SRCALPHA/INVSRCALPHA blend or none), with no exception for a character's: a worn item's mesh with a glow map glows
            // as a field object's (FieldProps, ModelBuilder.Build). The item hangs on the wearer's scene graph, so it is culled,
            // hidden and freed with the mesh and draws in the visible set only (a child twin, AddGlowTwin), and fades with the
            // wearer (its NiMaterialProperty alpha, NodeFade.LinkGlow in Attached). A model view's roots are unlightable
            // (SetUnlightable), which the processor skips (FUN_1414cfce0 :96-117): no glow there (AvatarView.ModelViewMask).
            var glow = mb.AddGlowTwin(mi, m, skin, child: true);
            ModelBuilder.Attached(mi, m, skel, b => ModelBuilder.FindBone(skel, md.Bones[b].FileName ?? md.Bones[b].Name), mb, glow);
            made.Add(mi);
            part.Picks.Add((mi, m));
        }
        if (replace && (part.FxModel == null || part.FxModel == md))
        {
            // no attach node (CNifModel::vfunc_13, nifmodel.cpp:260-290, never calls CreateAttachNode): slot 0 binds the
            // owner's graph (SlotOrOwnerEffectOf)
            part.FxOwnerGraph = true;
            part.FxModel ??= md; part.FxSelf ??= selfName;
        }
        else if (!replace && part.FxParent == null)
        {
            // no rigid mesh placed the attach node (Empty.nif has no mesh; a skinned item): CNifModel::vfunc_12
            // (nifmodel.cpp:232-242) makes it on the target node before it walks the self nodes, so it is there all the same
            if (TargetNode(skel, body, sheathedTarget ?? "Bip01 Head", false, item.Id) is (var bone, var targetLocal))
            {
                part.FxParent = skel; part.FxBone = bone; part.FxAttach = targetLocal * dummy;
                part.FxModel = md; part.FxSelf = selfName;
            }
        }
        if (motionClip != null)
        {
            // one player per worn item, under an attach node (freed with it), its tracks rooted at the body skeleton
            var lib = new AnimationLibrary();
            lib.AddAnimation(MotionClip, motionClip);
            var player = new AnimationPlayer { Name = "motion", RootNode = "../..", Autoplay = MotionClip };
            player.AddAnimationLibrary(DefaultLibrary, lib);
            motionHost.AddChild(player);
        }
        return made;
    }

    /// <summary>The body bone a nif's target node is on and the target relative to it: the bone of that name; Bip01 Head for a
    /// replace item whose self node is found (<paramref name="replaceHead"/>, the Attach rule); else the body's root (bone
    /// null, <see cref="IsBodyRoot"/>); else a rigid body mesh of that name, at its place under its bone; else null, no
    /// attach node (<see cref="TargetMissed"/>), or Bip01 Head for "none".</summary>
    static (string Bone, Transform3D Local)? TargetNode(Skeleton3D skel, ModelData body, string target, bool replaceHead, int itemId)
    {
        int b = ModelBuilder.FindBone(skel, target);
        if (b >= 0) return (skel.GetBoneName(b), Transform3D.Identity);
        if (!replaceHead)
        {
            if (IsBodyRoot(body, target)) return (null, Transform3D.Identity);
            var bodyMesh = body.Meshes.FirstOrDefault(x => x.FileName == target && x.ParentBone >= 0);
            if (bodyMesh != null) return (body.Bones[bodyMesh.ParentBone].SkeletonName, ModelBuilder.ToGodot(bodyMesh.Local));
            if (TargetMissed(target, itemId)) return null;
        }
        return ("Bip01 Head", Transform3D.Identity);
    }

    static readonly HashSet<string> missedTargets = new(StringComparer.Ordinal);

    /// <summary>
    /// A non-replace asset whose target node names no node of the body (no bone, not its root, no rigid body mesh), called
    /// once the lookups missed: CEquipModel::CreateAttachNode (@0x141202ea0, equipmodel.cpp:1165-1213) makes no attach node
    /// when GetObjectByName finds nothing, so nothing of the asset hangs there (the port hung it on Bip01 Head before).
    /// "none" keeps the port's Bip01 Head for an effect node. The data's misses (ItemTargetNodeCensusTests): 8 GMS2 GL/SH/CL/PA
    /// assets aimed at their slot's name, all skinned, drawn on the body's bones; no asset with a rigid mesh misses. Logged
    /// once per target name.
    /// </summary>
    internal static bool TargetMissed(string target, int itemId)
    {
        if (string.IsNullOrEmpty(target) || target == "none") return false;
        bool first;
        lock (missedTargets) first = missedTargets.Add(target);
        if (first) GD.PushWarning($"item {itemId}: target node {target} is no node of the body; not attached");
        return true;
    }

    /// <summary>
    /// Whether a target node names the body's root node (<see cref="ModelData.RootName"/>, "Scene Root" on both bodies of both
    /// data sets). CEquipModel::CreateAttachNode (@0x141202ea0, equipmodel.cpp:1165-1213) finds the node it hangs the attach
    /// node on with GetObjectByName on the actor's root, and NiAVObject::GetObjectByName matches the object's own name before
    /// its children's, so such an asset hangs on the root itself, not on a bone. The body skeleton is built under the root's
    /// local (ModelBuilder.Build), so the root's frame is the skeleton's own: the attach node is a plain node on the skeleton
    /// (<see cref="NewAttach"/>). The orbs (156: target and hand node both), the kfm mantles (118) and a kfm cap (113) of
    /// both data sets target it; before, the name found no bone and they hung on Bip01 Head.
    /// </summary>
    internal static bool IsBodyRoot(ModelData body, string target) => !string.IsNullOrEmpty(target) && target == body.RootName;

    /// <summary>An attach node <paramref name="name"/> on the body skeleton: a bone attachment on <paramref name="bone"/>, or a
    /// plain node at the skeleton's own frame, the body's root, when the bone is null (<see cref="IsBodyRoot"/>).</summary>
    static Node3D NewAttach(Skeleton3D skel, string name, string bone)
    {
        Node3D att = bone != null ? new BoneAttachment3D { Name = name, BoneName = bone } : new Node3D { Name = name };
        skel.AddChild(att);
        return att;
    }

    enum Own { No, Root, Missing }

    /// <summary>
    /// Whether a nif asset keeps its own skeleton: the client swaps an item skin's root and bones for the wearer's nodes of
    /// the same names only when the asset's ani is set (CNifModel::vfunc_12 @0x141565eb0, nifmodel.cpp:254-255, calls
    /// FUN_141566b60, nifmodel.cpp:392-410, when ModelPart+0x34 is set; FUN_141421f30, itemugcmesh.cpp:271-290, keeps a bone
    /// the owner lacks). With ani unset the skin stays on the item's own nodes, which move with the self nodes. Only an asset
    /// with ani unset whose skin is weighted to a bone the body lacks differs from the body-bone path (a skin on body bones
    /// binds the same either way, as the 8 GMS2 clothes with ani unset do). <see cref="Own.Root"/>: the self node is the
    /// nif's root (the hats, MT wings and clouds, the halloween spellbook). <see cref="Own.Missing"/>: no node is named like
    /// the self node (cphalloween04's CP), so FUN_141422110 (itemugcmesh.cpp:293-318) collects nothing and vfunc_12 hangs
    /// nothing. A self node below the root (the MT tails and fairies' Point01) keeps the body-bone path: Attach draws only the
    /// collected objects (<see cref="ModelData.SelfCollected"/>), so the skinned MT mesh beside such a Point01, not under it,
    /// is not drawn, as in the client (vfunc_12 attaches the collected nodes only; the nif's root is in no scene, its kfm
    /// counterpart is: CKfmModel is its own entity, kfmmodel.cpp:356-418, so a kfm asset draws its whole file).
    /// </summary>
    static Own OwnSkeleton(ModelData md, Skeleton3D skel, XElement asset)
    {
        if ((string)asset.Attribute("ani") == "1") return Own.No;
        bool own = false;
        foreach (var m in md.Meshes)
        {
            if (!m.Skinned) continue;
            int binds = ModelBuilder.SkinBindCount(md, m);
            for (int k = 0; k < binds && !own; k++)
            {
                int i = ModelBuilder.SkinBindBone(md, m, k);
                own = ModelBuilder.FindBone(skel, md.Bones[i].FileName ?? md.Bones[i].Name) < 0;
            }
            if (own) break;
        }
        if (!own) return Own.No;
        string selfName = (string)asset.Attribute("selfnode");
        if (string.IsNullOrEmpty(selfName)) return Own.No;
        if (md.RootName == selfName) return Own.Root;
        bool Named(string n) => n != null && n.StartsWith(selfName, StringComparison.Ordinal);
        foreach (var b in md.Bones) if (Named(b.Name) || Named(b.FileName)) return Own.No;
        foreach (var m in md.Meshes) if (Named(m.Name) || Named(m.FileName)) return Own.No;
        return Own.Missing;
    }

    /// <summary>
    /// A nif asset that keeps its own skeleton and whose self node is the nif's root (<see cref="OwnSkeleton"/>): the whole
    /// model hangs under the attach node on the target node and keeps its root's local transform (CNifModel::vfunc_12,
    /// nifmodel.cpp:232-257, AttachChild of each self node; FUN_141422110's GetObjectByName finds the root itself), the
    /// attach node turned and moved by the asset's dummy. Its skins draw on its own bones, and the nif's controllers play on
    /// them with the scene graph (NiNode::UpdateDownwardPass, NiNode.cpp:194-203): the rabbit ears flap, the snake sways.
    /// The model is one root of the part, as a rigid self node is, so the cap placement moves it. A weapon worn this way (the
    /// halloween spellbook 14000107, LH, the one such weapon of both data sets) hangs on a carrier the weapon rig moves
    /// (<see cref="StanceCarrier"/>).
    /// </summary>
    List<MeshInstance3D> AttachOwn(Part part, Skeleton3D skel, ModelData body, ModelData md, XElement asset, EquipItem item, int gender,
        int subtype, out List<WeaponHook> hooks)
    {
        string target = SheathedTarget(asset, item.Slot, subtype) ?? "Bip01 Head";
        string bone = target;
        var targetLocal = Transform3D.Identity;     // the target node relative to its bone
        if (ModelBuilder.FindBone(skel, bone) is int targetBone and >= 0)
            bone = skel.GetBoneName(targetBone);
        else if (IsBodyRoot(body, target))
            bone = null;
        else
        {
            var bodyMesh = body.Meshes.FirstOrDefault(x => x.FileName == target && x.ParentBone >= 0);
            if (bodyMesh == null && TargetMissed(target, item.Id)) { hooks = null; NotAttached++; return new List<MeshInstance3D>(); }
            bone = bodyMesh != null ? body.Bones[bodyMesh.ParentBone].SkeletonName : "Bip01 Head";
            if (bodyMesh != null) targetLocal = ModelBuilder.ToGodot(bodyMesh.Local);
        }
        var dummy = DummyOf(asset, gender, target);
        var att = NewAttach(skel, $"eq{item.Id}_{item.Slot}_own_attach", bone);
        var (host, place) = StanceCarrier(att, item, target, bone, targetLocal * dummy, out hooks);
        var root = mb.Build(md, $"eq{item.Id}_{item.Slot}_own");
        host.AddChild(root);
        // the built root draws its Model node at the file's Z-up turn times the root's local; on the body skeleton (file
        // space) the root is to sit at the attach node times the dummy times the root's local, so the turn is undone
        var model = root.GetNode<Node3D>(ModelPath);
        var sr = new SelfRoot { Key = "root", Node = root, Prefix = place, Local = ModelBuilder.ToGodot(md.RootLocal), Rel = model.Transform.AffineInverse() };
        SetLocal(sr, sr.Prefix * sr.Local * sr.Rel);
        part.Roots.Add(sr);
        if (hooks != null) kfmWeapons.GetOrCreateValue(skel)[item.Slot] = root.GetNode<Skeleton3D>(ModelSkeletonPath);
        if (part.FxParent == null)
        {
            part.FxParent = host; part.FxAttach = place;
            part.FxModel = md; part.FxSelf = md.RootName; part.FxBones = root.GetNode<Skeleton3D>(ModelSkeletonPath);
        }
        if (ModelBuilder.ControllersOf(md) is { } kf)
        {
            try
            {
                var player = root.GetNode<AnimationPlayer>(ModelPlayerPath);
                player.GetAnimationLibrary(DefaultLibrary).AddAnimation(MotionClip, ClipCache.Build(kf, md));
                player.Play(MotionClip);
            }
            catch (Exception ex) { GD.PushWarning($"item {item.Id} controllers: {ex.Message}"); }
        }
        var made = DrawnMeshes(root);
        NoteGlows(part, made);
        foreach (var mi in made)
        {
            int k = mi.HasMeta(ModelBuilder.MeshIndexMeta) ? (int)mi.GetMeta(ModelBuilder.MeshIndexMeta) : -1;
            mi.SetMeta(MeshMeta, k >= 0 && k < md.Meshes.Count ? md.Meshes[k].FileName ?? md.Meshes[k].Name : mi.Name.ToString());
            if (k >= 0 && k < md.Meshes.Count) part.Picks.Add((mi, md.Meshes[k]));
        }
        return made;
    }

    static readonly StringName MotionClip = "controllers";

    /// <summary>
    /// Where a model that is no rigid mesh (a kfm asset, a nif that keeps its own skeleton) hangs under its attach node
    /// <paramref name="att"/>. A worn item's hangs on the attach node itself, at <paramref name="onAttach"/> (the target node
    /// times the dummy) put into its own placement. A weapon's (RH / LH) hangs on a carrier at <paramref name="onAttach"/>, its
    /// own placement then relative to the carrier: the client moves a weapon to its hand node by re-parenting the attach node
    /// and setting the dummy for the new node (FUN_141201d50, equipmodel.cpp:931-965; FUN_141200390, :563-604), whatever model
    /// hangs under it, and the weapon rig does that with the carrier (a <see cref="WeaponHook"/> with no base local: the held
    /// place is the hand target times the hand dummy).
    /// </summary>
    static (Node3D Host, Transform3D Place) StanceCarrier(Node3D att, EquipItem item, string target, string bone, Transform3D onAttach,
        out List<WeaponHook> hooks)
    {
        hooks = null;
        if (item.Slot is not (EquipSlot.RH or EquipSlot.LH)) return (att, onAttach);
        var carrier = new Node3D { Name = att.Name + "_stance", Transform = onAttach };
        att.AddChild(carrier);
        hooks = new List<WeaponHook> { new WeaponHook(att, carrier, bone, Transform3D.Identity, Transform3D.Identity, null, target ?? "") };
        return (carrier, Transform3D.Identity);
    }

    /// <summary>
    /// The motion a nif's controllers <paramref name="kf"/> give the rigid mesh <paramref name="m"/> relative to its placement
    /// on the attach node, at each of <see cref="ModelBuilder.FrameCount"/> frames: the mesh's transform in its self root
    /// <paramref name="rootKey"/> (<see cref="SelfRootOf"/>: every node from the root down to the mesh, the mesh included, each
    /// at its controller's value or at rest) relative to that transform at rest. Null when no controller moves the mesh. A
    /// frame whose value is not finite draws the mesh at zero scale (as <see cref="ModelBuilder.SampleChannel"/>).
    /// </summary>
    static (Vector3[] Pos, Quaternion[] Rot, Vector3[] Scale)? MotionKeys(KfAnimation kf, ModelData md, ModelMesh m, string rootKey)
    {
        var chain = new List<int>();        // the nodes from the self root down to the mesh's parent
        if (rootKey == "root" || rootKey.StartsWith("bone:", StringComparison.Ordinal))
            for (int b = m.ParentBone; b >= 0; b = md.Bones[b].Parent)
            {
                chain.Insert(0, b);
                if (rootKey.Length > 5 && md.Bones[b].Name == rootKey[5..]) break;
            }
        var chs = new KfChannel[chain.Count];
        bool any = false;
        for (int i = 0; i < chain.Count; i++) any |= (chs[i] = kf.Channels.GetValueOrDefault(md.Bones[chain[i]].Name)) != null;
        var meshCh = kf.MeshTargets.Contains(m.Name) ? kf.Channels.GetValueOrDefault(m.Name) : null;
        if (!any && meshCh == null) return null;
        Transform3D At(double t)
        {
            var x = Transform3D.Identity;
            for (int i = 0; i < chain.Count; i++) x *= NodeAt(chs[i], md.Bones[chain[i]].Rest, t);
            return x * NodeAt(meshCh, m.Local, t);
        }
        var inv = At(double.NaN).AffineInverse();     // NaN: every node at rest
        int nfr = ModelBuilder.FrameCount(kf);
        var pos = new Vector3[nfr]; var rot = new Quaternion[nfr]; var scale = new Vector3[nfr];
        bool moves = false;
        for (int f = 0; f < nfr; f++)
        {
            var d = inv * At(kf.Duration * f / (nfr - 1));
            var o = d.Origin; var bs = d.Basis;
            if (!float.IsFinite(o.X + o.Y + o.Z + bs.X.X + bs.X.Y + bs.X.Z + bs.Y.X + bs.Y.Y + bs.Y.Z + bs.Z.X + bs.Z.Y + bs.Z.Z))
            { pos[f] = Vector3.Zero; rot[f] = Quaternion.Identity; scale[f] = Vector3.Zero; }
            else
            {
                scale[f] = bs.Scale;
                var q = bs.Orthonormalized().GetRotationQuaternion();
                if (f > 0 && rot[f - 1].Dot(q) < 0) q = -q;
                pos[f] = o; rot[f] = q;
            }
            moves |= !pos[f].IsEqualApprox(pos[0]) || !rot[f].IsEqualApprox(rot[0]) || !scale[f].IsEqualApprox(scale[0]);
        }
        return moves || !pos[0].IsZeroApprox() || !rot[0].IsEqualApprox(Quaternion.Identity) || !scale[0].IsEqualApprox(Vector3.One)
            ? (pos, rot, scale) : null;
    }

    /// <summary>A node's local transform at time <paramref name="t"/>: its controller's translation, rotation and scale, each at
    /// <paramref name="rest"/> where the controller has none (or at NaN, or with no controller).</summary>
    static Transform3D NodeAt(KfChannel ch, Xform rest, double t)
    {
        var r = ModelBuilder.ToGodot(rest);
        if (ch == null || double.IsNaN(t)) return r;
        var p = r.Origin;
        if (ch.T != null) { var v = ch.T(t); p = new Vector3((float)v.X, (float)v.Y, (float)v.Z); }
        var q = r.Basis.Orthonormalized().GetRotationQuaternion();
        if (ch.R != null) { var u = ch.R(t); q = new Quaternion((float)u.X, (float)u.Y, (float)u.Z, (float)u.W).Normalized(); }
        float s = ch.S != null ? (float)ch.S(t) : (float)rest.S;
        return new Transform3D(new Basis(q).Scaled(new Vector3(s, s, s)), p);
    }

    /// <summary>The <see cref="MotionKeys"/> of one mesh as position, rotation and scale tracks on <paramref name="path"/>
    /// (one key for a part that does not change).</summary>
    static void AddMotionTracks(Animation anim, NodePath path, (Vector3[] Pos, Quaternion[] Rot, Vector3[] Scale) k, double duration)
    {
        int nfr = k.Pos.Length;
        double T(int f) => duration * f / (nfr - 1);
        int tr = anim.AddTrack(Animation.TrackType.Position3D);
        anim.TrackSetPath(tr, path);
        for (int f = 0, n = Array.TrueForAll(k.Pos, x => x == k.Pos[0]) ? 1 : nfr; f < n; f++) anim.PositionTrackInsertKey(tr, T(f), k.Pos[f]);
        tr = anim.AddTrack(Animation.TrackType.Rotation3D);
        anim.TrackSetPath(tr, path);
        for (int f = 0, n = Array.TrueForAll(k.Rot, x => x == k.Rot[0]) ? 1 : nfr; f < n; f++) anim.RotationTrackInsertKey(tr, T(f), k.Rot[f]);
        tr = anim.AddTrack(Animation.TrackType.Scale3D);
        anim.TrackSetPath(tr, path);
        for (int f = 0, n = Array.TrueForAll(k.Scale, x => x == k.Scale[0]) ? 1 : nfr; f < n; f++) anim.ScaleTrackInsertKey(tr, T(f), k.Scale[f]);
    }

    /// <summary>The kfm models worn on a body, by the body's Model node (the parent of its skeleton and AnimationPlayer).</summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Node, List<KfmFollow>> kfmFollows = new();

    /// <summary>
    /// The body under <paramref name="bodyModel"/> played <paramref name="name"/> (the asked, unprefixed name) at
    /// <paramref name="speed"/>: CAnimationManager::PlayAnimation then calls PC::vfunc_136(vfunc_60(), kName, fScale)
    /// (animationmanager.cpp:283-288, pc.cpp:2561), which hands it to every item shown in every equipment slot
    /// (CEquipment::FUN_1411e8b60, equipment.cpp:1831-1844; an item not shown is not attached here) and every kfm model of
    /// the item (CEquipItem::PlayAnimation, equipitem.cpp:561-570): each plays <see cref="Ms2.Ui.SequenceResolve.Follow"/>
    /// of its own sequences. <paramref name="weaponSequence"/> is PC::FUN_141658d20 (the skill motion's weaponSequenceName in
    /// the skill state, else ""); <paramref name="prefix"/> is PC::vfunc_60.
    /// </summary>
    public static void FollowKfms(Node bodyModel, string weaponSequence, string prefix, string name, float speed)
    {
        if (bodyModel == null || !kfmFollows.TryGetValue(bodyModel, out var list)) return;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            if (!GodotObject.IsInstanceValid(list[i].Player)) { list.RemoveAt(i); continue; }
            list[i].Follow(weaponSequence, prefix, name, speed);
        }
    }

    /// <summary>The sequence a kfm model worn on <paramref name="bodyModel"/> plays, per model; for checks.</summary>
    public static IEnumerable<(AnimationPlayer Player, string Playing)> KfmPlaying(Node bodyModel)
    {
        if (bodyModel == null || !kfmFollows.TryGetValue(bodyModel, out var list)) yield break;
        foreach (var f in list)
            if (GodotObject.IsInstanceValid(f.Player)) yield return (f.Player, f.Playing);
    }

    /// <summary>The kfm file and the sequence id each kfm model worn on <paramref name="bodyModel"/> plays; for checks.</summary>
    internal static IEnumerable<(AnimationPlayer Player, KfmFile Kfm, int PlayingId)> KfmStates(Node bodyModel)
    {
        if (bodyModel == null || !kfmFollows.TryGetValue(bodyModel, out var list)) yield break;
        foreach (var f in list)
            if (GodotObject.IsInstanceValid(f.Player)) yield return (f.Player, f.Kfm, f.PlayingId);
    }

    /// <summary>
    /// A worn kfm model (CKfmModel) and its sequences by the name its actor manager gives them: NiSequenceData::GetName of
    /// each sequence it loaded (AnimationService::CacheSequenceNames, AnimationService.cpp:1785-1820). A kfm row with a
    /// name loads the kf's sequence of that name, a row without one the kf's first (NiActorManager::AddSequence,
    /// NiActorManager.cpp:290-322; NiKFMTool::Sequence's m_iAnimIndex is 0, NiKFMTool.inl:54), so that row takes the kf's
    /// own name. The names are made on the first body sequence after the model loads; each clip on its first play, with
    /// its kf's cycle.
    /// </summary>
    sealed class KfmFollow
    {
        public readonly AnimationPlayer Player;
        public string Playing;
        public int PlayingId = -1;
        readonly KfmFile kfm;
        public KfmFile Kfm => kfm;
        readonly ModelData md;
        readonly Func<KfmFile.Sequence, KfAnimation> load;
        readonly string what;
        readonly Func<string, bool> has;
        Dictionary<string, (KfmFile.Sequence Seq, KfAnimation Kf)> names;

        public KfmFollow(AnimationPlayer player, KfmFile kfm, ModelData md, Func<KfmFile.Sequence, KfAnimation> load, string what)
        {
            Player = player; this.kfm = kfm; this.md = md; this.load = load; this.what = what;
            has = n => names.ContainsKey(n);
            endHold = Callable.From(EndHold);
        }

        public void Follow(string weaponSequence, string prefix, string name, float speed)
        {
            names ??= Names();
            string seq = Ms2.Ui.SequenceResolve.Follow(weaponSequence, prefix, name, has);
            // the same target again is not restarted (CEquipItem::PlayAnimation passes bForce false)
            if (seq == null || seq == Playing) return;
            var (s, kf) = names[seq];
            var lib = Player.GetAnimationLibrary(DefaultLibrary);
            if (!lib.HasAnimation(seq))
            {
                try { kf ??= load(s); }
                catch (Exception ex) { GD.PushWarning($"{what} {seq}: {ex.Message}"); kf = null; }
                // a named row loads the kf's sequence of that name (NiActorManager.cpp:290-322): a kf without it adds none
                if (kf == null || kf.Name != seq) { names.Remove(seq); return; }
                var anim = ClipCache.Build(kf, md);
                lib.AddAnimation(seq, anim);
                names[seq] = (s, null);
            }
            // the kfm's transition from the sequence it plays (NiKFMTool::GetTransition, NiActorManager.cpp:624). A BLEND
            // starts the destination as TRANSDEST on its first frame while the source eases out (NiControllerSequence::
            // StartBlend, NiControllerSequence.cpp:1096-1117); it plays from that frame when the blend ends
            // (NiControllerSequence.cpp:389-406), as the body's PlaySequence holds it. A CROSSFADE plays both.
            var tr = PlayingId < 0 ? null : kfm.GetTransition(PlayingId, s.Id);
            float blend = tr?.Duration ?? 0;
            // a new play drops the hold of the one before: each BLEND ends at its own start plus its own duration
            // (StartBlend activates the destination with fDuration, NiControllerSequence.cpp:1096-1117; its first update sets
            // the end time to that update's time plus the duration, :366-370)
            CancelHold();
            holding = tr?.Type == KfmFile.TransitionType.Blend && blend > 0 && Player.IsInsideTree();
            Player.Play(seq, blend, holding ? 0 : speed);
            Playing = seq; PlayingId = s.Id;
            if (!holding) return;
            holdSpeed = speed;
            holdTimer = Player.GetTree().CreateTimer(blend);
            holdTimer.Connect(SceneTreeTimer.SignalName.Timeout, endHold, (uint)GodotObject.ConnectFlags.OneShot);
        }

        // a BLEND's held destination: whether the last play holds, the speed it then plays at, and the timer of that hold
        // (the only one connected: a later play disconnects and releases it)
        bool holding;
        float holdSpeed;
        SceneTreeTimer holdTimer;
        readonly Callable endHold;

        void CancelHold()
        {
            holding = false;
            if (holdTimer == null) return;
            if (GodotObject.IsInstanceValid(holdTimer) && holdTimer.IsConnected(SceneTreeTimer.SignalName.Timeout, endHold))
                holdTimer.Disconnect(SceneTreeTimer.SignalName.Timeout, endHold);
            holdTimer.Dispose();
            holdTimer = null;
        }

        /// <summary>The end of a BLEND: the held destination starts from its first frame at its rate.</summary>
        void EndHold()
        {
            holdTimer?.Dispose();
            holdTimer = null;
            if (!holding || !GodotObject.IsInstanceValid(Player)) return;
            holding = false;
            Player.Play(Playing, 0, holdSpeed);
            Player.Seek(0, true);
        }

        Dictionary<string, (KfmFile.Sequence, KfAnimation)> Names()
        {
            var d = new Dictionary<string, (KfmFile.Sequence, KfAnimation)>(StringComparer.Ordinal);
            foreach (var s in kfm.Sequences)
            {
                if (!string.IsNullOrEmpty(s.Name)) { d.TryAdd(s.Name, (s, null)); continue; }
                KfAnimation kf = null;
                try { kf = load(s); }
                catch (Exception ex) { GD.PushWarning($"{what} kf {s.KfPath}: {ex.Message}"); }
                if (!string.IsNullOrEmpty(kf?.Name)) d.TryAdd(kf.Name, (s, kf));
            }
            return d;
        }
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Node3D, WeaponRig> rigs = new();
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Node3D, DyeCycleRig> dyeCycles = new();
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Skeleton3D, Dictionary<EquipSlot, Skeleton3D>> kfmWeapons = new();

    /// <summary>The multi-slot dye cycle rig built for a character visual during <see cref="Apply"/> / <see cref="Reapply"/>; null when no worn item cycles.</summary>
    public static DyeCycleRig DyeCyclesOf(Node3D visual) => visual != null && dyeCycles.TryGetValue(visual, out var r) ? r : null;

    static void SaveDyeCycleRig(Node3D visual, BuiltLook look)
    {
        dyeCycles.Remove(visual);
        List<DyeCycleRig.Entry> list = null;
        foreach (var part in look.Parts.Values)
        {
            if (part.Cycle == null || part.CycleMeshes.Count == 0) continue;
            list ??= new List<DyeCycleRig.Entry>();
            var colors = new DyeCycleRig.VecColors[part.Cycle.Count];
            for (int i = 0; i < colors.Length; i++)
            {
                var s = part.Cycle.SlotAt(i);
                colors[i] = new DyeCycleRig.VecColors(V(s.Primary), V(s.Secondary), V(s.Tertiary));
            }
            list.Add(new DyeCycleRig.Entry(part.Item.Slot, part.Cycle, colors, part.CycleMeshes.ToArray()));
        }
        if (list != null) dyeCycles.Add(visual, new DyeCycleRig(list.ToArray()));
    }

    /// <summary>
    /// Per-character multi-slot dye colour cycles (CEquipModel::FUN_1411ffee0 @0x1411ffee0, equipmodel.cpp:444-453;
    /// CItemExtraData::AdvanceCycle @0x14059a350, itemextradata.cpp:418-431; CNifModel/CKfmModel::vfunc_11,
    /// nifmodel.cpp:210, kfmmodel.cpp:485). Plain C# state reusing each mesh's override ShaderMaterial and
    /// precomputed Vector3 colours so per-frame ticks allocate 0 bytes and never rebuild materials.
    /// </summary>
    public sealed class DyeCycleRig
    {
        internal readonly record struct VecColors(Vector3 C0, Vector3 C1, Vector3 C2);

        internal sealed class Entry
        {
            public readonly EquipSlot Slot;
            public readonly Ms2.Ui.Items.ItemColorCycle Cycle;
            public readonly VecColors[] Colors;
            public readonly MeshInstance3D[] Meshes;

            public Entry(EquipSlot slot, Ms2.Ui.Items.ItemColorCycle cycle, VecColors[] colors, MeshInstance3D[] meshes)
            {
                Slot = slot; Cycle = cycle; Colors = colors; Meshes = meshes;
            }
        }

        readonly Entry[] entries;

        internal DyeCycleRig(Entry[] entries) => this.entries = entries;

        public int Count => entries.Length;

        /// <summary>Current cycle index of entry <paramref name="i"/> (for checks).</summary>
        public int IndexOf(int i) => entries[i].Cycle.Index;

        /// <summary>Advances every worn multi-slot item's cycle and updates only the shader parameters of live mesh materials whose slot changed.</summary>
        public int Tick(ulong nowMs)
        {
            int updated = 0;
            for (int i = 0; i < entries.Length; i++)
            {
                var e = entries[i];
                if (!e.Cycle.Advance(nowMs)) continue;
                var c = e.Colors[e.Cycle.Index];
                var meshes = e.Meshes;
                for (int j = 0; j < meshes.Length; j++)
                {
                    var mi = meshes[j];
                    if (!GodotObject.IsInstanceValid(mi) || mi.IsQueuedForDeletion()) continue;
                    var m = mi.GetSurfaceOverrideMaterial(0) as ShaderMaterial;
                    // under a running texture override: the material it puts back (TextureOverrideEffect.DyeUnder)
                    if (m != null && TextureOverrideEffect.DyeUnder(mi, 0) is { } under) m = under;
                    if (m != null)
                    {
                        m.SetShaderParameter(ShaderParam.Color0, c.C0);
                        m.SetShaderParameter(ShaderParam.Color1, c.C1);
                        m.SetShaderParameter(ShaderParam.Color2, c.C2);
                    }
                    var ov = mi.MaterialOverride as ShaderMaterial;
                    // a fade's blended copy follows the surface by the one rule (NodeFade.Resync), not by its own dye write: under
                    // a texture override on surface 0 the copy shows the override, as the surface does outside the fade
                    if (ov != null && NodeFade.SwapOverride(mi) == ov) { NodeFade.Resync(mi); continue; }
                    if (ov != null && TextureOverrideEffect.DyeUnder(mi, TextureOverrideEffect.Whole) is { } underWhole) ov = underWhole;
                    if (ov != null && ov != m && !ov.GetShaderParameter(ShaderParam.Skin).AsBool())
                    {
                        ov.SetShaderParameter(ShaderParam.Color0, c.C0);
                        ov.SetShaderParameter(ShaderParam.Color1, c.C1);
                        ov.SetShaderParameter(ShaderParam.Color2, c.C2);
                    }
                }
                updated++;
            }
            return updated;
        }
    }

    /// <summary>
    /// The Point01 node of a kfm weapon or one that keeps its own skeleton (an orb, the halloween spellbook: on the
    /// <see cref="WeaponRig"/> by a carrier with no Point01 of its own) worn in
    /// <paramref name="slot"/> on the body skeleton <paramref name="body"/>: a bone of the weapon model's own skeleton
    /// (CEquipItem::FindPoint01Node, equipitem.cpp:604-613, asks every model of the item). False when none is worn there.
    /// </summary>
    public static bool KfmWeaponPoint(Skeleton3D body, EquipSlot slot, out Skeleton3D weapon, out int bone)
    {
        weapon = null; bone = -1;
        if (body == null || !kfmWeapons.TryGetValue(body, out var bySlot) || !bySlot.TryGetValue(slot, out var w)) return false;
        if (!GodotObject.IsInstanceValid(w) || !w.IsInsideTree()) { bySlot.Remove(slot); return false; }
        bone = w.FindBone(Ms2.Formats.World.EffectAttachRule.WeaponPointNode);
        weapon = bone >= 0 ? w : null;
        return bone >= 0;
    }

    static readonly NodePath BodySkeletonPath = "Model/" + ModelBuilder.SkeletonName;

    /// <summary>Finds a named bone (e.g. "End_Point01" on a fishing rod) on the kfm item currently worn in
    /// <paramref name="slot"/> on <paramref name="visual"/>. Returns false when no kfm item or bone is present.</summary>
    public static bool KfmWeaponBone(Node3D visual, EquipSlot slot, StringName boneName, out Skeleton3D weapon, out int bone)
    {
        weapon = null; bone = -1;
        if (visual == null || !GodotObject.IsInstanceValid(visual)) return false;
        var body = visual.GetNodeOrNull<Skeleton3D>(BodySkeletonPath);
        if (body == null || !kfmWeapons.TryGetValue(body, out var bySlot) || !bySlot.TryGetValue(slot, out var w)) return false;
        if (!GodotObject.IsInstanceValid(w) || !w.IsInsideTree()) { bySlot.Remove(slot); return false; }
        bone = w.FindBone(boneName);
        weapon = bone >= 0 ? w : null;
        return bone >= 0;
    }
    /// <summary>The weapon stance rig built for a character visual during <see cref="Apply"/>; null when it wears no weapon.</summary>
    public static WeaponRig RigOf(Node3D visual) => visual != null && rigs.TryGetValue(visual, out var r) ? r : null;

    /// <summary>One rigid weapon mesh attached during Attach, or the carrier of a weapon model that is no rigid mesh
    /// (<see cref="StanceCarrier"/>); a class so the list shares the canonical generic code.</summary>
    sealed class WeaponHook
    {
        /// <summary>The attach node: a bone attachment, or a plain node for the body's root (<see cref="IsBodyRoot"/>), which the
        /// rig cannot move to a bone (no weapon of either data set hangs on the root on one side only).</summary>
        public readonly Node3D Att;
        public readonly Node3D Mesh;
        /// <summary>The bone the attach node is on; null for the body's root.</summary>
        public readonly string SheathedBone;
        public readonly Transform3D SheathedTargetLocal, BaseLocal;
        /// <summary>The item's Point01 node relative to this mesh; null when the item has none.</summary>
        public readonly Transform3D? Point01;
        /// <summary>A carrier's sheathed target node name: the client does not move the attach node when the hand node has
        /// that name (FUN_141201d50, equipmodel.cpp:943-944); null for a rigid mesh.</summary>
        public readonly string SheathedTarget;

        public WeaponHook(Node3D att, Node3D mesh, string sheathedBone, Transform3D sheathedTargetLocal, Transform3D baseLocal, Transform3D? point01,
            string sheathedTarget = null)
        {
            Att = att; Mesh = mesh; SheathedBone = sheathedBone; SheathedTargetLocal = sheathedTargetLocal; BaseLocal = baseLocal; Point01 = point01;
            SheathedTarget = sheathedTarget;
        }
    }

    internal sealed record WeaponBinding(
        BoneAttachment3D Attach,
        Node3D Mesh,
        EquipSlot EffectiveSlot,
        bool HasWorldDummy,
        int Subtype,
        string SheathedBone,
        string HeldBone,
        Transform3D SheathedTransform,
        Transform3D HeldTransform,
        EquipSlot ItemSlot,
        Transform3D? Point01);

    /// <summary>
    /// Precomputes the sheathed and held bone attachments and transforms of a rigid weapon asset:
    /// <list type="bullet">
    /// <item>effective slot (CEquipModel::FUN_141202940 @0x141202940, equipmodel.cpp:1071-1080): for a dual-wield OH item
    /// (subtype 31/34), the equipped slot (RH or LH); otherwise the &lt;slot&gt; group in the ItemModel (RH or LH, so
    /// two-handed bows and cannons in &lt;slot name="LH"&gt; take LH and knuckles with both groups take RH and LH);</item>
    /// <item>held target (PC::FUN_141658150 @0x141658150, pc.cpp:3962-4033): asset attachnode when non-empty, else
    /// Weapon_Hand_R_Point for RH and Weapon_Hand_L_Point for LH;</item>
    /// <item>dummy transform (FUN_141200390 @0x141200390, equipmodel.cpp:563-604): matched against the held target node
    /// (identity when the asset's dummy is for the sheathed targetnode).</item>
    /// </list>
    /// </summary>
    static void AddWeaponBindings(
        List<WeaponBinding> list,
        Skeleton3D skel,
        ModelData body,
        XElement asset,
        string slotName,
        EquipItem item,
        int gender,
        int subtype,
        List<WeaponHook> hooks)
    {
        if (hooks.Count == 0) return;
        EquipSlot effectiveSlot = subtype is 31 or 34
            ? item.Slot
            : string.Equals(slotName, "LH", StringComparison.OrdinalIgnoreCase) ? EquipSlot.LH : EquipSlot.RH;
        string attachAttr = (string)asset.Attribute("attachnode");
        string heldTarget = !string.IsNullOrEmpty(attachAttr)
            ? attachAttr
            : effectiveSlot == EquipSlot.LH ? "Weapon_Hand_L_Point" : "Weapon_Hand_R_Point";
        string heldBone = heldTarget;
        var heldTargetLocal = Transform3D.Identity;
        if (ModelBuilder.FindBone(skel, heldBone) is int heldIndex and >= 0)
            heldBone = skel.GetBoneName(heldIndex);
        else if (IsBodyRoot(body, heldTarget))
            heldBone = null;
        else
        {
            var bodyMesh = body.Meshes.FirstOrDefault(x => x.FileName == heldTarget && x.ParentBone >= 0);
            heldBone = bodyMesh != null ? body.Bones[bodyMesh.ParentBone].SkeletonName : "Bip01 Head";
            if (bodyMesh != null) heldTargetLocal = ModelBuilder.ToGodot(bodyMesh.Local);
        }
        var heldDummy = DummyOf(asset, gender, heldTarget);
        bool hasWorldDummy = Ms2.Ui.Items.ItemModelTable.ParseAsset(0, "", asset).HasWorldDummy(gender);
        foreach (var h in hooks)
        {
            if (h.SheathedTarget == heldTarget) continue;     // the hand node is the node it hangs on (the 99 Scene Root kfm weapons)
            // an attach node on the body's root stays there: no weapon of either data set has the root on one side only (the
            // GMS2 rigid orb nif has it on both; FUN_141201d50 does not move it, equipmodel.cpp:943-944)
            // (the same as a binding with a null attach would be: the rig's pass skips a binding whose attach is not valid)
            if (h.Att is not BoneAttachment3D att || heldBone == null) continue;
            list.Add(new WeaponBinding(
                att,
                h.Mesh,
                effectiveSlot,
                hasWorldDummy,
                subtype,
                h.SheathedBone,
                heldBone,
                h.Mesh.Transform,
                heldTargetLocal * heldDummy * h.BaseLocal,
                item.Slot,
                h.Point01));
        }
    }

    void SaveWeaponRig(Node3D visual, List<WeaponBinding> bindings, int rhSubtype, int lhSubtype, bool linkedLh, (int Rh, int Lh)? worn)
    {
        rigs.Remove(visual);
        if (bindings.Count == 0) return;
        // PC::UpdateWeaponAction (@0x141653f00, pc.cpp:2838-2874): left hand counts 0 when it is the right hand's linked
        // item or when IsAllowed rejects the pair; then FindAction(right, left)
        int left = linkedLh || !WeaponActions.IsAllowed(rhSubtype, lhSubtype) ? 0 : lhSubtype;
        var wa = WeaponActions.FindAction(rhSubtype, left) ?? WeaponActions.FindAction(0, 0);
        rigs.Add(visual, new WeaponRig(bindings.ToArray(), WeaponActions, wa, rhSubtype, lhSubtype, worn));
    }

    /// <summary>
    /// Moves a character's equipped weapons between their sheathed nodes and hand nodes on battle stance and movement
    /// state transitions (PC::FUN_141659000 @0x141659000, pc.cpp:2491-2511; PC::FUN_141657c80 @0x141657c80, :2473-2488;
    /// PC::FUN_141658150 @0x141658150, :3962-4033; FUN_141201d50 @0x141201d50, equipmodel.cpp:931-965). Plain C# state
    /// (not a Godot Node) so the scene tree node and object counts are unchanged.
    /// </summary>
    public sealed class WeaponRig
    {
        readonly WeaponBinding[] bindings;
        readonly string[] boneNow;     // the bone Apply last set on each binding's attach (null: not set yet)
        readonly Ms2.Ui.Skills.WeaponActionTable table;
        readonly int rhSubtype, lhSubtype;
        // the worn hand types while an item is held (PC::FUN_141658150 with the held item in both hands), else null
        readonly (int Rh, int Lh)? worn;
        public readonly string Prefix;
        public readonly int RightHand;
        /// <summary>Whether the worn weapons have a weapon action (PC m_spWeaponActionD70 is set).</summary>
        public readonly bool HasAction;
        // fields, not properties: the game assembly runs under the JIT (it is not precompiled), and each accessor is a
        // method compiled on the first walk. Only SetState writes them.
        public bool InBattle, WeaponsHeld, StateAllowsWeapons = true;

        internal WeaponRig(WeaponBinding[] bindings, Ms2.Ui.Skills.WeaponActionTable table, Ms2.Ui.Skills.WeaponAction action, int rhSubtype, int lhSubtype,
            (int Rh, int Lh)? worn)
        {
            this.bindings = bindings;
            boneNow = new string[bindings.Length];
            this.table = table;
            this.rhSubtype = rhSubtype;
            this.lhSubtype = lhSubtype;
            this.worn = worn;
            Prefix = action?.Prefix ?? "";
            RightHand = action?.RightHand ?? 0;
            HasAction = action != null;
        }

        /// <summary>
        /// PC::vfunc_60 (@0x141658a30, pc.cpp:1737-1749): the weapon animation prefix while weapons are held. When they are not
        /// held (or there is no weapon action) the client returns the worn equipment's set name (CEquipment::GetSetName), else "";
        /// the set name comes from <see cref="Ms2.Ui.Items.SetNameWatch"/> (the own player's in Player.WeaponPrefix, another
        /// player's in <see cref="PrefixOr"/>). This one is the weapon's prefix alone.
        /// </summary>
        public string ActivePrefix => WeaponsHeld ? Prefix : "";

        /// <summary>PC::vfunc_60 (pc.cpp:1737-1749) in full: the weapon prefix when the weapons are held and the weapon has an
        /// action (m_nD80 and m_spWeaponActionD70), else the set name (CEquipment::GetSetName, equipment.cpp:2074).</summary>
        public string PrefixOr(string setName) => Ms2.Ui.SequenceResolve.PcPrefix(WeaponsHeld, HasAction, Prefix, setName);

        /// <summary>The Point01 node of the weapon worn in <paramref name="slot"/> (FUN_1411e1860 then FindPoint01Node,
        /// nifeffectparam.cpp:1146-1150): the first of its meshes whose item has one, and the node relative to that mesh.</summary>
        /// <summary>The Point01 nodes of the weapon worn in <paramref name="slot"/>, one per hand model (CEquipItem::FUN_1411dd280
        /// asks each of the item's models, equipitem.cpp:499-518): the first mesh of each hand group whose item has one.</summary>
        internal void WeaponPoints(EquipSlot slot, List<(MeshInstance3D Mesh, Transform3D Point)> into)
        {
            EquipSlot seen = default; bool any = false;
            foreach (var b in bindings)
            {
                if (b.ItemSlot != slot || b.Point01 is not { } p || b.Mesh is not MeshInstance3D mi || !GodotObject.IsInstanceValid(mi)) continue;
                if (any && (b.EffectiveSlot == seen || into.Count >= 2)) continue;
                into.Add((mi, p)); seen = b.EffectiveSlot; any = true;
            }
        }

        public bool WeaponPoint(EquipSlot slot, out MeshInstance3D mesh, out Transform3D point)
        {
            foreach (var b in bindings)
                if (b.ItemSlot == slot && b.Point01 is { } p && b.Mesh is MeshInstance3D mi && GodotObject.IsInstanceValid(mi)) { mesh = mi; point = p; return true; }
            mesh = null; point = default;
            return false;
        }

        /// <summary>
        /// PC::FUN_141659000 (@0x141659000, pc.cpp:2491-2511): recomputes m_nD80 = vfunc_65() &amp;&amp; GetState()-&gt;vfunc_15()
        /// (cleared when m_spWeaponActionD70-&gt;m_nRightHand == 0) and runs FUN_141657c80(bActive) on a change.
        /// <paramref name="inCubeMode"/> is IsInCubeMode, which keeps the hands empty unless the state forces them.
        /// </summary>
        public bool SetState(bool inBattle, bool stateAllowsWeapons, bool force = false, bool stateForces = false, bool inCubeMode = false)
        {
            InBattle = inBattle;
            StateAllowsWeapons = stateAllowsWeapons;
            bool held = Ms2.Ui.Items.WeaponStance.HoldsWeapons(inBattle, stateAllowsWeapons, RightHand, inCubeMode, stateForces);
            if (!force && held == WeaponsHeld) return false;
            WeaponsHeld = held;
            Apply(held);
            return true;
        }

        void Apply(bool primary)
        {
            // PC::FUN_141658150 (@0x141658150, pc.cpp:3996): without a right-hand weapon, bPrimary is forced to 0. Its hands
            // are FUN_1411e1860(5 / 4, 6, 1), the top layer's item whatever it shows: a held item is both, so the worn left hand
            // item is not moved, and the held item's LH group models take IsAllowed of the worn types (FUN_141655ee0)
            if (rhSubtype == 0) primary = false;
            for (int i = 0; i < bindings.Length; i++)
            {
                var b = bindings[i];
                if (worn != null && b.ItemSlot == EquipSlot.LH) continue;
                if (!GodotObject.IsInstanceValid(b.Attach) || !GodotObject.IsInstanceValid(b.Mesh)) continue;
                bool toHand = Ms2.Ui.Items.WeaponStance.UsesHandNode(primary, b.EffectiveSlot == EquipSlot.LH, b.HasWorldDummy,
                    b.EffectiveSlot != EquipSlot.LH || (worn is { } w ? table.IsAllowed(w.Rh, w.Lh) : table.IsAllowed(rhSubtype, b.Subtype)));
                string bone = toHand ? b.HeldBone : b.SheathedBone;
                // the bone each attach was last given, compared by value (reading BoneName back makes a new string each time)
                if (!string.Equals(boneNow[i], bone, StringComparison.Ordinal)) { b.Attach.BoneName = bone; boneNow[i] = bone; ActorPick.AttachmentsChanged++; }
                b.Mesh.Transform = toHand ? b.HeldTransform : b.SheathedTransform;
            }
        }
    }

    /// <summary>The Model packs a kfm asset's name is looked up in, in order.</summary>
    static readonly string[] KfmArchives = { ItemArchive, "Resource/Model/Effect" };

    /// <summary>
    /// The kfm entry of a kfm asset's name: ModelPart::Load (@0x140543ca0, itemdatastruct.cpp:294-300) makes a name that is not a
    /// .nif the URN "urn:gamebryo-animation:" + name, which the asset web finds by the asset's name among its
    /// gamebryo-animation assets in any Model pack (asset-web-metadata name.nt / relpath.nt). Item kfms sit in the Item pack.
    /// The two trombone presets (19100016, 19100072) name "urn:Eff_perform_trombone_A01" / "_B01", whose only kfm sits in the
    /// Effect pack (/Model/Effect/BG/Perform/Music_Tronbone/). A leading "urn:" is dropped, as before.
    /// The engine's URN term parse is not in the decompiled source; the name after it is read as the asset's name, as for the
    /// Item kfms.
    /// </summary>
    (string Archive, string Entry) KfmOf(string name)
    {
        string file = name.Replace("urn:gamebryo-animation:", "").Replace("urn:", "").ToLowerInvariant() + ".kfm";
        foreach (string archive in KfmArchives)
            if (packs.FindByFileName(archive, file) is { } entry) return (archive, entry);
        return (null, null);
    }

    /// <summary>
    /// A kfm asset (CKfmModel), a model of its own hung on the asset's target node: capes, many caps and helmets, and a
    /// hair's pony part (asset pony="1", index = its pony index; -1 for the other kfm assets):
    /// <list type="bullet">
    /// <item>its name is not a .nif, so it is the kfm asset "urn:gamebryo-animation:" + name (ModelPart::Load @0x140543ca0,
    /// itemdatastruct.cpp:287-303): the kfm of that name in the Item pack, whose nif sits beside it;</item>
    /// <item>the self nodes (the outermost nodes named like its selfnode, FUN_141422110) hang under the attach node on the
    /// target node and keep their local transform (CKfmModel::vfunc_12, kfmmodel.cpp:518-544), turned and moved by the
    /// asset's dummy as a nif asset's are; the model's skinned meshes follow its own bones, so a cape skinned to MT_R and
    /// MT_L under MT_Point01 hangs from the spine;</item>
    /// <item>once loaded the model plays its Idle_A sequence (CKfmModel::vfunc_6, kfmmodel.cpp:403-408), looping, and then
    /// follows each sequence its wearer's body plays (<see cref="FollowKfms"/>): a cannon's Cannon_Attack_01_A, a weapon's
    /// Attack_Idle_A in battle stance, a rod's Fishing_ sequences;</item>
    /// <item>a pony part's self nodes take the hair data of its pony index instead (CKfmModel::FUN_141440bc0,
    /// kfmmodel.cpp:943): translation m_aPt1[i], rotation Euler XYZ degrees m_aPt2[i], uniform scale m_fScale[0]. The
    /// item's &lt;custom&gt; place and an entry of its slot's &lt;scale value&gt; come first, picked at random once per item
    /// (<see cref="HairPlacement.Pick"/>); the packet replaces them only where the item's customize allows
    /// (<see cref="HairPlacement.Of"/>).</item>
    /// </list>
    /// The nif's NiPhysX chain swings on the model's skeleton (<see cref="Look.ChainSwing"/>).
    /// The replace path (CKfmModel::vfunc_13, kfmmodel.cpp:548-584) is gated by the asset's replace attribute, which is what
    /// is read here: its allow check CEquipment::FUN_1411e99a0 (equipment.cpp:2492-2533) returns 1 whenever the wearer has an
    /// actor manager and a NIF root. On the way it detaches the body meshes named the part name plus a client mesh suffix
    /// (<see cref="WornEquips.Replaces"/>) into the slot's replaced list (the only place that list is filled; FUN_1411e9fa0
    /// puts them back when the model goes, FUN_1411e6e70 hides or shows the CL / PA ones by whether slots 8 / 9 hold a
    /// usable item, equipment.cpp:1779-1802). Read alone, its early return (FUN_1411e1860 with layer 6 finds a usable item
    /// in the part's own slot) would skip the detach for every worn item but hair; the retail frame says otherwise: a
    /// worn face draws one FA_Skin (310/486) and one FA (171/306), the body SH (222/302) is not drawn under shoes, and one
    /// FA_EA (62/70) draws, while no face asset holds an ear mesh (BodyReplaceSweepTests). So the hide here follows the
    /// detach's names for every replace asset (<see cref="Hide"/>).
    /// </summary>
    List<MeshInstance3D> AttachKfm(Part part, Skeleton3D skel, ModelData body, XElement asset, EquipItem item, int gender, int index,
        out List<WeaponHook> hooks)
    {
        hooks = null;
        part.LastKfm = null;
        var (kfmArchive, kfmEntry) = KfmOf((string)asset.Attribute("name") ?? "");
        if (kfmEntry == null) { NoAsset++; return null; }
        ModelData md;
        KfmFile kfmSeqs;
        string nifEntry, nifPath;
        try
        {
            // the worker prep reads item-archive kfms only; other archives load here
            var kfm = kfmSeqs = (kfmArchive == ItemArchive ? preppedKfms.GetValueOrDefault(kfmEntry) : null) ?? KfmFile.Load(packs, kfmArchive, kfmEntry);
            string nif = System.IO.Path.GetFileName(kfm.Nif.Replace('\\', '/')).ToLowerInvariant();
            nifEntry = kfmEntry[..(kfmEntry.LastIndexOf('/') + 1)] + nif;
            md = Nif(nifPath = kfmArchive == ItemArchive ? nifEntry : "Data/" + kfmArchive + "/" + nifEntry);
        }
        catch (Exception ex) { Failed++; GD.PushWarning($"item {item.Id} kfm: {ex.Message}"); return null; }
        if (md == null) { NoAsset++; return null; }
        Loaded++;
        NoteNodes(part, md);
        bool pony = index >= 0;
        var hair = pony ? HairPlacement.Of(asset, FindItem(item.Id)?.Element("customize"), item.Appearance, index,
            HairPlacement.Pick.ForItem(item.Uid, item.Id)) : default;
        double scale = pony ? hair.Scale : 1;
        string target = (string)asset.Attribute("targetnode") ?? "Bip01 Head";
        string bone = target;
        var targetLocal = Transform3D.Identity;     // the target node relative to its bone
        bool replaceKfm = (string)asset.Attribute("replace") == "1";
        if (ModelBuilder.FindBone(skel, bone) is int targetBone and >= 0)
            bone = skel.GetBoneName(targetBone);
        else if (!replaceKfm && IsBodyRoot(body, target))
            bone = null;        // the orbs, the kfm mantles: on the body's root (CKfmModel::vfunc_12 makes the attach node there)
        else   // a replace asset hangs on Bip01 Head only when its target is not a bone of the body (as before)
        {
            // a replace asset hangs on Bip01 Head with its self node's local moved by kXf, the body mesh's local
            // (ModelData.FindBodyAttach: CKfmModel::vfunc_13 @0x14143e900, kfmmodel.cpp:548-585); for the female
            // body's HR that is the offset from the head bone back to the model root the hair is authored in
            var (kb, kl) = body.FindBodyAttach(target, replaceKfm);
            if (!replaceKfm && kl == null && TargetMissed(target, item.Id)) { NotAttached++; return new List<MeshInstance3D>(); }
            bone = kb;
            if (kl != null) targetLocal = ModelBuilder.ToGodot(kl.Value);
        }
        string tag = pony ? $"pony{index}" : "kfm";
        var att = NewAttach(skel, $"eq{item.Id}_{tag}_attach", bone);
        var dummy = pony ? Transform3D.Identity : DummyOf(asset, gender);
        // a weapon hangs on a carrier the weapon rig moves (StanceCarrier); its self nodes are then placed relative to it
        Node3D host = att;
        var place = targetLocal * dummy;
        if (!pony) (host, place) = StanceCarrier(att, item, target, bone, place, out hooks);
        var root = mb.Build(md, $"eq{item.Id}_{tag}");
        // the body skeleton is in file space (Z-up), so the built model's own Z-up turn is undone
        root.Transform = new Transform3D(new Basis(Vector3.Right, -Mathf.Pi / 2), Vector3.Zero).AffineInverse();
        host.AddChild(root);
        var ps = root.GetNode<Skeleton3D>(ModelSkeletonPath);
        if (!pony && item.Slot is EquipSlot.RH or EquipSlot.LH)
            kfmWeapons.GetOrCreateValue(skel)[item.Slot] = ps;
        string selfName = (string)asset.Attribute("selfnode");
        if (!pony && part.FxParent == null)
        {
            part.FxParent = host; part.FxAttach = place;
            part.FxModel = md; part.FxSelf = selfName; part.FxBones = ps;
        }
        Transform3D? xf = pony ? PonyLocal(hair) : null;
        var ponyModel = pony ? new PonyModel { Asset = asset, Index = index, At = hair } : null;
        if (pony) (part.PonyModels ??= new()).Add(ponyModel);
        // the self nodes: the outermost nodes whose name starts with selfnode (Point01, not its child "Point01 NonAccum")
        bool Self(int b) => selfName != null && md.Bones[b].Name != null && md.Bones[b].Name.StartsWith(selfName, StringComparison.Ordinal);
        bool Under(int b) { for (int u = md.Bones[b].Parent; u >= 0; u = md.Bones[u].Parent) if (Self(u)) return true; return false; }
        int selfBones = 0;
        SelfRoot first = null;
        for (int b = 0; b < md.Bones.Count; b++)
        {
            if (!Self(b) || Under(b)) continue;
            selfBones++;
            // the self node hangs under the attach node (CKfmModel::vfunc_12, kfmmodel.cpp:518-544) keeping its local
            // transform, or takes the hair data's (pony, FUN_141440bc0)
            var x = place * (xf ?? ModelBuilder.ToGodot(md.Bones[b].Rest));
            ps.SetBoneParent(b, -1);
            var sr = new SelfRoot { Key = "bone:" + md.Bones[b].Name, Node = ps, Bones = ps, Bone = b, Prefix = place, Local = ModelBuilder.ToGodot(md.Bones[b].Rest), Rel = Transform3D.Identity };
            SetLocal(sr, x);
            if (pony) ponyModel.Roots.Add(sr);
            // the self node is one of the model's roots (GetRoots, equipmodel.cpp:906), which the cap placement moves
            // (FUN_1411e5c10, equipment.cpp:2794-2917); a pony part's node takes the hair data's transform instead
            if (!pony) part.Roots.Add(sr);
            first ??= sr;
        }
        // a self node that is a skinned mesh (CP of most kfm caps: FUN_141422110 collects any node named like selfnode,
        // itemugcmesh.cpp:295-320, meshes included) hangs under the attach node keeping its local transform as well
        // (vfunc_12, kfmmodel.cpp:533-537), while its bones stay under the model's own scene root. Hardware skinning draws
        // it at the mesh's world times the skin's Skeleton Transform times each bone's pose relative to that scene root
        // (NiSkinningMeshModifier.cpp:891-908, NiCalculateBoneMatricesKernel.cpp:43-50), so the mesh's local carries the
        // whole skin. A skinned mesh in Godot draws where its skeleton is, so the built model's root node takes that place:
        // attach node * mesh local * Skeleton Transform, undoing the Model node's own turn and root local.
        // STILL-OPEN: a model with self bones as well as a skinned self mesh, or with two skinned self meshes whose local and
        // Skeleton Transform differ, would need a skeleton per mesh; none of the capAttach caps has either (the census).
        var selfMesh = selfName != null && selfBones == 0
            ? md.Meshes.FirstOrDefault(m => m.Skinned && m.FileName != null && m.FileName.StartsWith(selfName, StringComparison.Ordinal))
            : null;
        if (selfMesh != null)
        {
            var model = root.GetNode<Node3D>(ModelPath);
            var sr = new SelfRoot
            {
                Key = "mesh:" + selfMesh.Name, Node = root, Prefix = place, Local = ModelBuilder.ToGodot(selfMesh.SkinMeshLocal),
                Rel = ModelBuilder.ToGodot(selfMesh.SkinTransform) * model.Transform.AffineInverse(), Mesh = selfMesh,
                Drawn = root.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>()
                    .FirstOrDefault(mi => mi.HasMeta(ModelBuilder.MeshIndexMeta) && (int)mi.GetMeta(ModelBuilder.MeshIndexMeta) == md.Meshes.IndexOf(selfMesh)),
            };
            SetLocal(sr, sr.Prefix * (xf ?? sr.Local) * sr.Rel);
            if (pony) ponyModel.Roots.Add(sr);
            // one of the model's roots (GetRoots, equipmodel.cpp:906), as a self bone is; a pony part's takes the hair data's
            if (!pony) part.Roots.Add(sr);
            first = sr;
        }
        part.LastKfm = new KfmBuilt(md, nifPath, first);
        // the nif's NiPhysX chain swings on the model's skeleton (CKfmModel::vfunc_33, kfmmodel.cpp:430, adds the prop to the
        // field's PhysX scene); other PCs use MS2EquipItemNoPhysX (no PhysXProp) unless OptimizerOption.ShowPhysx is on
        // (CEquipModel::FUN_141201780 @0x141201780, equipmodel.cpp:852-872; attach-time check per FUN_14125ef90,
        // gameoptionstruct.cpp:2361-2381); a cape (ModelGroup type 7) takes the wind (CreateForceApplier @0x141209640)
        bool allowPhysx = PhysXChainSim.AllowChain(OwnerKind == Ms2.Audio.SoundMusicEffectState.CasterOtherPc, OtherPcPhysxShown());
        if (allowPhysx && ModelBuilder.ChainOf(md) is { } chain)
        {
            float partScale = 1;
            if (pony)
            {
                // a hair's pony part (the item's first ModelGroup of type 1, CItemData::FUN_14053cfd0; HR here, as MT stands
                // for the cape group) takes the hair's joint rows (CKfmModel::vfunc_31 @0x14143fe10, kfmmodel.cpp:777-788,
                // CPonyTailPhysXHelper::UpdateModelPhysXValues @0x1416962d0, ponytailphysxhelper.cpp:1069-1180)
                if (item.Slot == EquipSlot.HR) chain = chain.WithPonyJoints(PonyJoint.Read(asset));
                // and the self node's hair data scale, which the client applies to the joint anchors as the model scale
                // (vfunc_21, ponytailphysxhelper.cpp:1131-1146): the chain's bones under the self node draw at it
                int self = -1;
                for (int b = 0; b < md.Bones.Count && self < 0; b++) if (Self(b) && !Under(b)) self = b;
                bool allUnder = self >= 0;
                foreach (var cb in chain.Bodies) allUnder &= Self(cb.Bone) || Under(cb.Bone);
                double restScale = self >= 0 ? md.Bones[self].Rest.S : 1;
                if (allUnder && restScale > 0) { partScale = (float)(scale / restScale); ponyModel.RestScale = restScale; }
            }
            var swing = new Look.ChainSwing(chain, md, ps, item.Slot == EquipSlot.MT ? skel : null, partScale, part.Wind);
            ps.AddChild(swing);
            if (pony) ponyModel.Swing = swing;
        }
        // CKfmModel::vfunc_6 (kfmmodel.cpp:403-408) plays the model's Idle_A once it has loaded. No filter: its controllers stay
        // bound to the self nodes moved under the attach node, so a key on one is that node's local there, which the clip's
        // track writes as the self bone's pose while the placement is the identity. ItemKfmSelfBoneIdleSweepTests: Idle_A keys
        // 250 self nodes in the restore data (224 GMS2); the 113 (112) on weapons hang on the stance carrier, which takes the
        // dummy, and no other has a dummy or a body-mesh target, so every one plays at its client place (kfm_self_idle.tscn).
        string kfDir = kfmEntry[..(kfmEntry.LastIndexOf('/') + 1)];
        KfAnimation LoadKf(KfmFile.Sequence s)
        {
            string kfEntry = kfDir + System.IO.Path.GetFileName(s.KfPath.Replace('\\', '/')).ToLowerInvariant();
            return packs.Exists(kfmArchive, kfEntry) ? KfAnimation.Read(mb.Spec, packs.Read(kfmArchive, kfEntry), s.Name).On(md, kfmSeqs.Root) : null;
        }
        var player = root.GetNode<AnimationPlayer>(ModelPlayerPath);
        var follow = new KfmFollow(player, kfmSeqs, md, LoadKf, $"item {item.Id}");
        FreeControllers.PlayOn(root, packs, mb.Spec, kfmArchive, kfDir.TrimEnd('/'), nifEntry, kfmSeqs, md);   // the christmas tail's bones
        if (kfmSeqs.ByName(Ms2.Ui.SequenceResolve.IdleSequence) is { } idle)
        {
            try
            {
                if (LoadKf(idle) is { } kf)
                {
                    var anim = ClipCache.Build(kf, md);
                    player.GetAnimationLibrary(DefaultLibrary).AddAnimation(Ms2.Ui.SequenceResolve.IdleSequence, anim);
                    player.Play(Ms2.Ui.SequenceResolve.IdleSequence);
                    follow.Playing = Ms2.Ui.SequenceResolve.IdleSequence; follow.PlayingId = idle.Id;
                }
            }
            catch (Exception ex) { GD.PushWarning($"item {item.Id} Idle_A: {ex.Message}"); }
        }
        // the model then follows the wearer's body sequences (CEquipment::FUN_1411e8b60, equipment.cpp:1831-1844)
        // FreeNodes takes a put-off's or a re-dress's models out of the list; one gone another way (its visual freed) leaves it here
        var follows = kfmFollows.GetOrCreateValue(skel.GetParent());
        follows.RemoveAll(f => !GodotObject.IsInstanceValid(f.Player));
        follows.Add(follow);
        var made = DrawnMeshes(root);
        NoteGlows(part, made);
        foreach (var mi in made) mi.SetMeta("mesh", mi.Name.ToString());
        // ModelBuilder.Build marks each mesh node with its ModelMesh's index (names repeat, and Godot rewrites some)
        foreach (var mi in made)
            if (mi.HasMeta(ModelBuilder.MeshIndexMeta) && (int)mi.GetMeta(ModelBuilder.MeshIndexMeta) is int k && k >= 0 && k < md.Meshes.Count)
                part.Picks.Add((mi, md.Meshes[k]));
        return made;
    }

    /// <summary>The marker a worn item's self node carries: the node's name in the item file (<see cref="SelfNodes"/>).</summary>
    public static readonly StringName ItemNodeMeta = "item_node";
    /// <summary>The AnimationPlayer's default library; made once (a string argument makes a StringName per call).</summary>
    static readonly StringName DefaultLibrary = "";
    static readonly NodePath ModelPlayerPath = "Model/AnimationPlayer";
    static readonly NodePath ModelPath = "Model", ModelSkeletonPath = "Model/" + ModelBuilder.SkeletonName;

    /// <summary>
    /// The item's self nodes that are not meshes (CP of a cap whose meshes hang under it), each an empty node under the attach
    /// node at its local transform there (<paramref name="onAttach"/> times the node's own, as its meshes are placed),
    /// named in <see cref="ItemNodeMeta"/>: an attach type 2 effect part names such a node (FUN_14154d410 walks the
    /// owner's nodes for the name) and hangs on its parent at it. Freed with the attach node.
    /// </summary>
    static void SelfNodes(Part part, Node3D att, ModelData md, string selfName, Transform3D onAttach)
    {
        bool Self(int b) => md.Bones[b].Name != null && md.Bones[b].Name.StartsWith(selfName, StringComparison.Ordinal);
        bool Under(int b) { for (int u = md.Bones[b].Parent; u >= 0; u = md.Bones[u].Parent) if (Self(u)) return true; return false; }
        for (int b = 0; b < md.Bones.Count; b++)
        {
            if (!Self(b) || Under(b)) continue;
            string name = md.Bones[b].FileName ?? md.Bones[b].Name;
            var n = new Node3D { Name = $"{att.Name}_node_{name}".ValidateNodeName(), Transform = onAttach * ModelBuilder.ToGodot(md.Bones[b].Rest) };
            n.SetMeta(ItemNodeMeta, name);
            att.AddChild(n);
            part.Roots.Add(new SelfRoot { Key = "bone:" + md.Bones[b].Name, Node = n, Prefix = onAttach, Local = ModelBuilder.ToGodot(md.Bones[b].Rest), Rel = Transform3D.Identity });
        }
    }

    /// <summary>
    /// A rigid mesh relative to its self node's attach point (the client's self-node collection): the outermost node on
    /// the mesh's path, the mesh included, whose name starts with selfName keeps its local transform and carries the
    /// rest: the root (Key), its local transform and the mesh relative to it (the placement is Local * Rel). Null when no
    /// node on the path matches.
    /// </summary>
    static (string Key, Transform3D Local, Transform3D Rel)? SelfRootOf(ModelData md, ModelMesh m, string selfName)
    {
        if (string.IsNullOrEmpty(selfName)) return null;
        var local = ModelBuilder.ToGodot(m.Local);
        var parentWorld = m.ParentBone >= 0 ? ModelBuilder.ToGodot(md.Bones[m.ParentBone].World) : Transform3D.Identity;
        if (md.RootName == selfName) return ("root", ModelBuilder.ToGodot(md.RootLocal), parentWorld * local);
        int top = -1;
        for (int b = m.ParentBone; b >= 0; b = md.Bones[b].Parent)
            if (md.Bones[b].Name != null && md.Bones[b].Name.StartsWith(selfName, StringComparison.Ordinal)) top = b;
        if (top >= 0)
            return ("bone:" + md.Bones[top].Name, ModelBuilder.ToGodot(md.Bones[top].Rest),
                ModelBuilder.ToGodot(md.Bones[top].World).AffineInverse() * parentWorld * local);
        if (m.FileName != null && m.FileName.StartsWith(selfName, StringComparison.Ordinal)) return ("mesh:" + m.Name, local, Transform3D.Identity);
        return null;
    }
}
