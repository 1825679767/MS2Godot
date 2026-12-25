using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;

namespace Ms2.Ui.Items;

/// <summary>
/// CItemData (ms2/commonfiles/itemdata.cpp), the parts an item slot shows: CItemData::Load (:331) reads them from the
/// selected environment of an &lt;item&gt; in itemdata/&lt;id / 100000&gt;.xml.
/// </summary>
public sealed class ItemData
{
    public int Id;
    // <property> (:340): plain int attributes (FUN_1405402a0 and its kind, XmlQuery -> QueryIntAttribute)
    public int Type, Subtype, IconCode, ItemGroup, SkinType, Rank, Param1, Param2;
    /// <summary>GMS2 data only: a gem's &lt;gem system property&gt; (see <see cref="GemSubtype"/> and <see cref="GemParam"/>).</summary>
    public int GemSystem, GemProperty;
    // ItemProperty::Load (itemdatastruct.cpp:1122)
    /// <summary>ItemProperty doNotPreview: non-zero keeps the item out of the preview (IsPreviewable).</summary>
    public int DoNotPreview;
    /// <summary>ItemProperty blackMarketCategory (itemdatastruct.cpp:1130 read, :1171 written, :1233 compared): the market
    /// category text ("150_equip", "6", "110_skin"; the GMS2 files carry only the id group). PARSE-ONLY: the client's one
    /// reader is the table exporter (tableexporter.cpp:543, FUN_1401bd070 at blackmarketitemoption.cpp:299, which writes the
    /// ms2_market SQL rows); the black market page filters by GetBlackMarketSearchable names, not by this text.</summary>
    public string BlackMarketCategory = "";
    public uint SlotMax = 1;                                   // ctor default 1 (:1115), capped at 99999
    public string SlotIcon = "", SlotIconCustom = "", Category = "";
    /// <summary>ItemProperty movie (itemdatastruct.cpp:1132): the tooltip's preview movie.</summary>
    public string Movie = "";
    /// <summary>ItemProperty moveDisable (itemdatastruct.cpp:1158) and socketDataId.</summary>
    public bool MoveDisable;
    /// <summary>property remakeDisable (ItemProperty::Load, itemdatastruct.cpp:1133).</summary>
    public bool RemakeDisable;
    /// <summary>ItemProperty rePackingLimitCount and rePackingItemConsumeCount (itemdatastruct.cpp:1140).</summary>
    public int RePackingLimitCount, RePackingItemConsumeCount;
    /// <summary>ItemProperty rePackingScrollID (itemdatastruct.cpp:1146): the repack scroll ids split at ','; with feature 0x84
    /// (GlobalTransferType) globalRePackingScrollID is split in after them (XmlSplit appends). Empty: any scroll.</summary>
    public int[] RePackingScrollIds = Array.Empty<int>();
    public int SocketDataId;
    /// <summary>ItemProperty gearScore and unlimitedEnchantMaxGrade (itemdatastruct.cpp:1137-1139): the item level inputs
    /// (<see cref="ItemLevels"/>).</summary>
    public int GearScore, UnlimitedEnchantMaxGrade;
    /// <summary>ItemUccMesh::LoadXml (itemdatastruct.cpp:1583): &lt;ucc mesh&gt;.</summary>
    public string UccMesh = "";
    // <PCBang PCBang> (:371)
    public bool PCBang;
    /// <summary>ItemFusion::LoadXml (itemdatastruct.cpp:1563): &lt;fusion fusionable&gt;, the item can be a merge base or material.</summary>
    public int Fusionable;
    // ItemPeriod::Load (itemdatastruct.cpp:796), <life>
    /// <summary>"usePeriod": the use period in minutes.</summary>
    public int UsePeriod;
    /// <summary>"expirationPeriod" (y-m-d-h-m-s) as CMsTime's 6-field constructor (mstime.cpp:43) keeps it: _mkgmtime of
    /// the fields, 0 when a field is out of range or the list is not 6 numbers; a server zone time.</summary>
    public long ExpirationFields;
    /// <summary>"expirationType" (1 weekly, 2 monthly as the tooltip reads it), "numberOfWeeksMonths", "termTag".</summary>
    public int ExpirationType;
    public uint NumberOfWeeksMonths;
    public string TermTag = "";
    // ItemLimit::Load (itemdatastruct.cpp:567)
    /// <summary>ItemLimit levelLimit (itemdatastruct.cpp:573; the constructor's 1, :560).</summary>
    public int LevelLimit = 1;
    public bool Vip, Wedding;                                  // "vip" -> flag6a, "wedding"
    /// <summary>ItemLimit vipLevel (itemdatastruct.cpp:584, 0 in the ctor :562): GetVipLevel, the cube palette's lock and
    /// sort (ugccubepalette.cpp UGCCube::IsLocked, FUN_140deff30).</summary>
    public int VipLevel;
    /// <summary>ItemLimit transferType (:574; "globalTransferType" instead with feature 0x84 GlobalTransferType, :576),
    /// shopSell (:578) and enableBreak (:579); the ctor's 0 / false / 0 (:560).</summary>
    public int TransferType, EnableBreak;
    /// <summary>ItemLimit enableRegisterMeratMarket (itemdatastruct.cpp:580; ctor false, :561): CItemData::IsMeratMarketRegisterable.</summary>
    public bool EnableRegisterMeratMarket;
    public bool ShopSell;
    public readonly SortedSet<int> RecommendJobs = new();      // XmlTokenList (",") into std::set
    /// <summary>ItemLimit genderLimit (:572; the ctor's 2, any gender).</summary>
    public int GenderLimit = 2;
    /// <summary>ItemLimit jobLimit / disableJobLimit (:585-586, XmlTokenList ",").</summary>
    public readonly List<int> JobLimit = new(), DisableJobLimit = new();
    // ItemSkill::LoadXml (itemdatastruct.cpp:871)
    public int SkillId;
    /// <summary>ItemSkill skillLevel (:877), GetSkillLevel (itemdata.cpp:1128); 1 when the row has no skillLevel (the ItemSkill
    /// ctor, itemdatastruct.cpp:866: the KMS itemdata files leave it out of the potions' &lt;skill&gt; rows).</summary>
    public int SkillLevel = 1;
    /// <summary>CItemData::FUN_14053dc90 @0x14053dc90 (itemdata.cpp:1142-1150): an object weapon's skill, param1 of a type 1
    /// item whose subtype is 0x50..0x53 (the weapon cubes' items, groups 180..183), else 0. The held item's skill
    /// (CKeyTable::GetSkillIdByKey, PC::GetNormalAttackSkillId, the main type 4 use checks).</summary>
    public int ObjectWeaponSkillId => Type == 1 && Subtype is >= 0x50 and <= 0x53 ? Param1 : 0;
    /// <summary>CItemData::GetGlideItemId (itemdata.cpp:1189): a type 5 item's param1, its Table/glideData.xml row id; else 0.</summary>
    public int GlideItemId => Type == 5 ? Param1 : 0;
    /// <summary>&lt;basic stringTag&gt;: the tag name, which CItemData::Load maps through CItemDataTable::GetTagByName (itemdatatable.cpp:578,
    /// a case-insensitive name match of the AddItemTag list) to stringTag.</summary>
    public string StringTag = "";
    /// <summary>&lt;basic attributeTag&gt;, tag names split at ",". Only the GMS2 client reads it, beside stringTag, as flags of their own
    /// (its item reader, 0x14034f0bc); the KMS client and its files have none.</summary>
    public string AttributeTag = "";
    // ItemFunction::Load (itemdatastruct.cpp:1755)
    public string FunctionName = "", FunctionParameter = "";
    public int FunctionParam1, FunctionParam2, FunctionParam3;
    /// <summary>ItemFunctionArgs words: the parameter split at ',' (FUN_1408d1e00 -> FUN_14025a680, CStringW::Tokenize, empty
    /// tokens dropped); not split when the parameter is "&lt;...&gt;" (parsed as xml values).</summary>
    public readonly List<string> FunctionArgs = new();
    /// <summary>function.xml (the parameter as "&lt;v .../&gt;" xml values) GetString(L"notifyDlg") (CSceneStateGame::OnItemUse, scenestategame.cpp:8626): the
    /// dialog the use notice opens; "" when the parameter is no xml or has no such attribute.</summary>
    public string NotifyDlg => FunctionXmlString("notifyDlg");
    /// <summary>function.xml FUN_14042cad0(L"notifyMsg", L"") (scenestategame.cpp:8627): the common string key of the use notice's message.</summary>
    public string NotifyMsg => FunctionXmlString("notifyMsg");

    /// <summary>ItemFunction::HasXmlValues (itemdatastruct.cpp:1815): the parameter is "&lt;...&gt;" xml values.</summary>
    public bool HasFunctionXml => FunctionParameter.Length >= 2 && FunctionParameter[0] == '<' && FunctionParameter[^1] == '>';
    /// <summary>The function's xml values GetInt(name, 0), the attribute read with atoi.</summary>
    public int FunctionXmlInt(string name) => Atoi(FunctionXmlString(name));

    /// <summary>The function's xml values HasKey(name): the parameter is xml values with that attribute.</summary>
    public bool HasFunctionXmlKey(string name) => FunctionXml?.Attribute(name) != null;

    /// <summary>The parsed function xml, kept for the parameter string it was parsed from (keyed on the reference: the field is
    /// public and tests set it). Null: the parameter is no xml. One parse per item however often it is read (use, tooltip hover).</summary>
    internal System.Xml.Linq.XElement FunctionXml
    {
        get
        {
            string s = FunctionParameter;
            var c = functionXmlCache;
            if (c == null || !ReferenceEquals(c.Source, s))
                functionXmlCache = c = new XmlCache(s, HasFunctionXml ? FunctionXmlRoot(s) : null);
            return c.Root;
        }
    }
    sealed record XmlCache(string Source, System.Xml.Linq.XElement Root);
    XmlCache functionXmlCache;

    /// <summary>The function's xml values as an element. The data writes some of them with a space after the '&lt;'
    /// ("&lt; v fieldID=...") which the client's parser reads; XElement needs the tag glued to the bracket. Null: no xml.</summary>
    static System.Xml.Linq.XElement FunctionXmlRoot(string s)
    {
        try { return System.Xml.Linq.XElement.Parse(s); }
        catch (System.Xml.XmlException) { }
        int i = 1;
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        if (i == 1) return null;
        try { return System.Xml.Linq.XElement.Parse("<" + s.Substring(i)); }
        catch (System.Xml.XmlException) { return null; }
    }

    /// <summary>The function's xml values GetIntArray (CXmlData::GetIntArray, astooltip.cpp:5740): the attribute split at ',' with
    /// each token read with atoi, empty tokens dropped; empty when the parameter has no such attribute.</summary>
    public List<int> FunctionXmlInts(string name) => HasFunctionXmlKey(name)
        ? FunctionXmlString(name).Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Atoi).ToList() : new List<int>();

    /// <summary>The function's xml values GetString(name, ""): "" when the parameter is no xml or has no such attribute.</summary>
    public string FunctionXmlString(string name) => (string)FunctionXml?.Attribute(name) ?? "";
    /// <summary>CItemData::Load (itemdata.cpp:364): &lt;tool itemPreset&gt;, the item model id.</summary>
    public int ItemPreset;
    /// <summary>ItemProperty "sell price" (itemdatastruct.cpp:1136): the &lt;property&gt;&lt;sell price&gt; list, each token
    /// read with atoi (XmlConvert, xmlattr.h).</summary>
    public List<long> SellPrices = new();
    /// <summary>ItemInstallData::Load (itemdatastruct.cpp:1289): &lt;install objCode&gt; and space (bit 1 outdoors, bits 2 / 4
    /// indoors too, as the tooltip's FUN_1409de630 reads them).</summary>
    public int InstallObjCode, InstallSpace;
    /// <summary>ItemInstallData attachable (itemdatastruct.cpp:1299, read as an int): ConfirmPlacement takes the attach
    /// path for a lifted cube when it is nonzero (cubecraft_2.cpp:971).</summary>
    public int InstallAttachable;
    /// <summary>ItemInstallData placeable, unchangeable, cannotStackAttach, stackable and wall (itemdatastruct.cpp:1295-1300,
    /// ints): the cube kinds the item stands on (masks of FUN_1408a0190), whether it may be replaced, whether nothing
    /// attachable may stand on it, the kinds that may stand on it (GetStackable @0x140548cb0) and whether it is a wall
    /// (FUN_1408a0480 copies them to the placed Cube, ugcmapdata_1.cpp:131-136).</summary>
    public int InstallPlaceable, InstallUnchangeable, InstallCannotStackAttach, InstallStackable, InstallWall;
    /// <summary>The GMS2 install stackableD (ItemInstallData, itemdatastruct.cpp:3468): the kinds that stack on the item in a field
    /// of indoor type 2 (indoor mask 4), see <see cref="InstallStackableIn"/>. The KMS data has none.</summary>
    public int InstallStackableD;
    /// <summary>The kinds that stack on the item in a field of the indoor mask: ItemInstallData::GetStackable, on a GMS2 item
    /// ItemInstallData::FUN_140352990 (@0x140352990, itemdatastruct.cpp:3493), stackableD for mask 4, else stackable.</summary>
    public int InstallStackableIn(int indoorMask) => IsGms2File && indoorMask == 4 ? InstallStackableD : InstallStackable;
    /// <summary>The GMS2 ItemInstallData bankType (GMS2 install reader @0x140352750 stores it at install +0x68, 0x1403528ac;
    /// the install block is item data +0x270, 0x14034557c): the GMS2 client's bank id. The KMS data has no such attribute.</summary>
    public int InstallBankType;
    /// <summary>ItemInstallData asset and preset (&lt;install asset preset&gt;): the install model's NIF path
    /// ("Data/Resource/Model/..."), and a KFM preset used instead of it when set (Unk_PCCubeCraft::FUN_1410a9630,
    /// cubecraft_2.cpp:480-499).</summary>
    public string InstallAsset, InstallPreset;
    /// <summary>ItemInstallData staticAngle (itemdatastruct.cpp:1306, QueryFloatAttribute): added to the construction
    /// guide's yaw in cube mode 1 (cubecraft_2.cpp:984, 1014).</summary>
    public float InstallStaticAngle;
    /// <summary>ItemInstallData generatePhysX, cubeProp and propCollisionGroup (itemdatastruct.cpp:1301-1310, ints), copied to
    /// the placed cube by FUN_1408a0480 (ugcmapdata_1.cpp:126-147): generatePhysX makes FUN_1410d0e30 build the cube's box
    /// actor (GeneratePhysX with physXdimension when it is not zero, else the model's size), and propCollisionGroup 0 means
    /// group 9.</summary>
    public int InstallGeneratePhysX, InstallCubeProp, InstallPropCollisionGroup;
    /// <summary>ItemInstallData animatable (itemdatastruct.cpp:1310, int): handed to the placed cube's entity as its object property
    /// (CreateCube, cubemapinformationservice_3.cpp:2618, :2639-2666) and kept as the cube's fieldB0 (ugcmapdata_1.cpp:141), which
    /// plays the model's "On" animation when the cube's entity is made (:5680). PARSE-ONLY here: the placed cube's entity and its
    /// animation are not made by the Godot side.</summary>
    public int InstallAnimatable;
    /// <summary>The &lt;install indoor&gt; attribute the data files carry: KMS ItemInstallData::Load (itemdatastruct.cpp:1290-1317)
    /// does not read it and no other client code names it for items (the "indoor" of fielddata.cpp:743 and tableexporter.cpp:977 is
    /// the map's own). DATA-ONLY: kept so a data check sees it; nothing uses it (the GMS2 exe is packed, unread).</summary>
    public int InstallIndoor;
    /// <summary>ItemInstallData physXdimension ("x,y,z", FUN_14028f060): the box GeneratePhysX builds; zero when absent.</summary>
    public System.Numerics.Vector3 InstallPhysXDimension;
    /// <summary>ItemInstallData mapAttribute (itemdatastruct.cpp:1309), the cube's map attribute text.</summary>
    public string InstallMapAttribute;
    /// <summary>ItemLimit exceptEnchant (itemdatastruct.cpp:581): the item takes no enchant (CItemEnchantLimitTable::CanEnchant).</summary>
    public bool ExceptEnchant;
    /// <summary>CItemData::Load (itemdata.cpp:366): &lt;option constantID randomID&gt;, the option table ids.</summary>
    public int ConstantId, RandomId;
    /// <summary>&lt;basic originID&gt; (CItemData::Load, itemdata.cpp:335).</summary>
    public int OriginId;
    /// <summary>CItemData::GetOriginOrItemId (itemdata.cpp:477): originID, else the item id.</summary>
    public int OriginOrItemId => OriginId != 0 ? OriginId : Id;
    /// <summary>ItemAdditionalEffect::Load (itemdatastruct.cpp:1687): the &lt;AdditionalEffect id&gt; list (XmlSplit ",").</summary>
    public readonly List<string> AdditionalEffectIds = new();
    /// <summary>ItemAdditionalEffect::Load (itemdatastruct.cpp:1694-1695): the &lt;AdditionalEffect level&gt; list (XmlSplit ",", each
    /// token atoi into an unsigned short, XmlConvert @0x140177cf0), one per id (the client indexes it by the id's index).</summary>
    public readonly List<ushort> AdditionalEffectLevels = new();
    /// <summary>CItemData::HasAdditionalEffect (itemdata.cpp:1424): the id list is not empty.</summary>
    public bool HasAdditionalEffect => AdditionalEffectIds.Count > 0;
    /// <summary>
    /// GMS2 item files only: &lt;option randomMakeType optionLevelFactor&gt; (-1 and 0 where the file has none, as every KMS file),
    /// and, where it has a randomMakeType, the variation table of the item's slots (<see cref="VariationTableOf"/>; else empty). Read for the random option's range
    /// (<see cref="ItemOptionTables.RandomOptionRange"/>).
    /// </summary>
    public int RandomMakeType = -1, OptionLevel = 1, OptionLevelFactor;
    /// <summary>
    /// GMS2 item files only: &lt;option optionID&gt;, the optionPickID of table/itemoptionpick.xml (0 where the file has none), and
    /// &lt;option constantMakeType&gt; (2 = the constant options come from the pick table, 0 = from the constant rows). The GMS2 client
    /// reads both in its item option reader (0x140353f10: constantMakeType at 0x140353fc6, optionID at 0x140354063); KMS has neither.
    /// </summary>
    public int OptionId, ConstantMakeType;
    /// <summary>CItemData::GetOptionLevelFactor (@0x14053f0a0, commonfiles/itemdata.cpp:1663): optionLevelFactor when non-zero, else optionLevel.</summary>
    public int EffectiveOptionLevelFactor => OptionLevelFactor == 0 ? OptionLevel : OptionLevelFactor;
    public string VariationTable = "";
    /// <summary>GMS2 item files only: &lt;option static&gt;, the code of the static group's rows (itemoption/option/static/), 0 for none.</summary>
    public int StaticId;
    /// <summary>GMS2 item files only: &lt;option staticMakeType optionRandom&gt;, where the static group's rolls come from
    /// (<see cref="ItemOptionTables.Gms2StaticRange"/>) and the percentage of the most such an item always gets, 0 for a roll.</summary>
    public int StaticMakeType, OptionRandom;
    /// <summary>The name of the first &lt;slots&gt;/&lt;slot&gt; of the item itself (GMS2 data names the model slot in the item file): HR, FD, CP, or empty.</summary>
    public string FirstSlot = "";
    /// <summary>The score's &lt;MusicScore isCustomNote&gt;: the item's table/musicscore.xml row, else the item file's own (<see cref="LoadMusicScore"/>).</summary>
    public bool CustomNote;
    /// <summary>The score's &lt;MusicScore&gt; (ItemMusicScore::LoadElement, itemdatastruct.cpp:1883; <see cref="LoadMusicScore"/>): the play time in milliseconds
    /// (GetMusicDuration of a table score), the recommended instrument category and the score file's name.</summary>
    public int MusicPlayTime, MusicRecommendCategory;
    /// <summary>ItemMusicScore noteLengthMax, playCount and masteryValueMax (itemdatastruct.cpp:1885-1890): max score text length,
    /// max uses, and max mastery value (0 = none).</summary>
    public int MusicNoteLengthMax, MusicPlayCount, MusicMasteryValueMax;
    public string MusicFileName = "";
    /// <summary>ItemMaterial::Load @0x1405473c0 (itemdatastruct.cpp:1086): &lt;material attack&gt;, the CItemData +0x10c a worn
    /// weapon gives a hit sound whose attack has no attackMaterial (CMagic::PlayHitEffects, magicdata.cpp:1709).</summary>
    public int AttackMaterial;
    /// <summary>&lt;material ui&gt; (ItemMaterial::Load, itemdatastruct.cpp:1092; CItemData +0x108): the row of
    /// table/uiMaterialSound.xml whose sound GetMaterialSoundName gives (<see cref="ItemDataTable.UiMaterialSound"/>).</summary>
    public int UiMaterial;

    /// <summary>The item's own &lt;customize&gt; with a palette, as a colour head (GMS2 item files; the KMS rows have none):
    /// <see cref="ItemModelTable.ForItem"/>.</summary>
    public ItemModelTable.Model OwnColourHead;

    /// <summary>ItemMusicScore::LoadElement (@0x14054a8c0, itemdatastruct.cpp:1883): a &lt;MusicScore&gt; row, the item's own (GMS2 item
    /// files) or its table/musicscore.xml row (KMS, CItemDataTable::LoadMusicScore).</summary>
    internal void LoadMusicScore(TableXml.Node ms)
    {
        CustomNote = ms["isCustomNote"]?.ToLowerInvariant() is "true" or "1";
        Int(ms, "playCount", ref MusicPlayCount);
        Int(ms, "playTime", ref MusicPlayTime);
        Int(ms, "recommendCategoryId", ref MusicRecommendCategory);
        Int(ms, "noteLengthMax", ref MusicNoteLengthMax);
        Int(ms, "masteryValueMax", ref MusicMasteryValueMax);
        MusicFileName = ms["fileName"] ?? "";
    }

    /// <summary>Ours: the server named this item and the player's files have no row for it (<see cref="ItemDataTable.NoteFromServer"/>);
    /// only the id is real.</summary>
    public bool StandIn { get; private init; }

    /// <summary>The slotMax cap: a stand-in's amount is shown as the server sent it.</summary>
    public const uint StandInSlotMax = 99999;

    /// <summary>The icon of a stand-in without an icon file of its own: the plain white hexagon all sets of files hold.</summary>
    public const string StandInIcon = "default_market";

    /// <summary>What the windows show for an item without data: its icon file when the pack holds one, else a neutral one; every other
    /// field is empty, and the server alone says no to a sale. A gem's id tells its type (<see cref="Ms2.Net.Packets.ItemReader.UnlistedExtra"/>).</summary>
    internal static ItemData StandInFor(int id, bool hasIcon) => new()
    {
        Id = id, StandIn = true, SlotMax = StandInSlotMax, ShopSell = true, SlotIcon = hasIcon ? "" : StandInIcon,
        Type = Ms2.Net.Packets.ItemReader.UnlistedExtra(id) == Ms2.Net.Packets.ItemExtra.Gem ? 7 : 0,
    };

    public static ItemData Load(int id, TableXml.Node env, bool globalTransferType = false)
    {
        var d = new ItemData { Id = id };
        if (env.Element("customize") is { Exists: true } own && Atoi(own["colorPalette"] ?? "0") != 0)
            d.OwnColourHead = ItemModelTable.HeadOf(own, Array.Empty<int>());
        if (env.Element("basic") is { Exists: true } b)
        {
            Int(b, "originID", ref d.OriginId);
            d.StringTag = b["stringTag"] ?? "";
            d.AttributeTag = b["attributeTag"] ?? "";
        }
        if (env.Element("slots").Element("slot") is { Exists: true } slot) d.FirstSlot = slot["name"] ?? "";
        if (env.Element("MusicScore") is { Exists: true } ms) d.LoadMusicScore(ms);
        if (env.Element("ucc") is { Exists: true } ucc) d.UccMesh = ucc["mesh"] ?? "";
        if (env.Element("maid") is { Exists: true } maid) Int(maid, "maidID", ref d.MaidElementId);
        if (env.Element("Shop") is { Exists: true } shop) Int(shop, "systemShopID", ref d.SystemShopId);   // GMS2 data only
        if (env.Element("gem") is { Exists: true } gem) { Int(gem, "system", ref d.GemSystem); Int(gem, "property", ref d.GemProperty); }   // GMS2 data only
        if (env.Element("property") is { Exists: true } p)
        {
            Int(p, "type", ref d.Type);
            if (p.Element("sell") is { Exists: true } sell)
                d.SellPrices = SellList(sell["price"], sell["priceCustom"]);
            Int(p, "subtype", ref d.Subtype);
            Int(p, "iconCode", ref d.IconCode);
            Int(p, "itemGroup", ref d.ItemGroup);
            Int(p, "skinType", ref d.SkinType);
            Int(p, "rank", ref d.Rank);                         // Unk_ReadRank (achievedata.cpp:552)
            Int(p, "param1", ref d.Param1);
            Int(p, "param2", ref d.Param2);
            Int(p, "doNotPreview", ref d.DoNotPreview);         // ItemProperty::Load (itemdatastruct.cpp:1127)
            d.BlackMarketCategory = p["blackMarketCategory"] ?? "";
            Int(p, "survival", ref d.Survival);                 // GMS2 only (Gms2InventoryTabOf)
            Int(p, "skin", ref d.Skin);                         // GMS2 only (Gms2InventoryTabOf)
            d.PieceTag = (p["functionTags"] ?? "").Split(',').Contains("piece");
            if (Unsigned(p, "slotMax", out uint slotMax)) d.SlotMax = slotMax;
            d.SlotMax = Math.Min(d.SlotMax, 99999u);
            d.Category = p["category"] ?? d.Category;
            d.SlotIcon = p["slotIcon"] ?? d.SlotIcon;
            d.SlotIconCustom = p["slotIconCustom"] ?? d.SlotIconCustom; // GMS2 ItemProperty::Load (@0x140351960, @0x140351b55)
            d.Movie = p["movie"] ?? d.Movie;
            Bool(p, "moveDisable", ref d.MoveDisable);
            Bool(p, "remakeDisable", ref d.RemakeDisable);
            Int(p, "rePackingLimitCount", ref d.RePackingLimitCount);
            Int(p, "rePackingItemConsumeCount", ref d.RePackingItemConsumeCount);
            if (globalTransferType && p.Has("globalRePackingLimitCount")) Int(p, "globalRePackingLimitCount", ref d.RePackingLimitCount);
            if (globalTransferType && p.Has("globalRePackingItemConsumeCount"))
                Int(p, "globalRePackingItemConsumeCount", ref d.RePackingItemConsumeCount);
            if (p["rePackingScrollID"] is { Length: > 0 } scrolls) d.RePackingScrollIds = SplitIds(scrolls);
            if (globalTransferType && p["globalRePackingScrollID"] is { Length: > 0 } globalScrolls)
                d.RePackingScrollIds = [.. d.RePackingScrollIds, .. SplitIds(globalScrolls)];
            Int(p, "socketDataId", ref d.SocketDataId);
            Int(p, "gearScore", ref d.GearScore);
            Int(p, "unlimitedEnchantMaxGrade", ref d.UnlimitedEnchantMaxGrade);
            // INFERRED: no GMS2 item file writes param1 on <property>; a ride item (type 9) names its mount in <ride rideMonster>
            // and a pet (type 11) its pet in <pet petID>. All 331 GMS2 ride items name an existing riding row, and of the items
            // KMS also has, 316 of 325 rides and all 203 pets carry KMS's param1 there. STILL-OPEN: the GMS2 client's reader is not
            // in the restored source.
            if (!p.Has("param1"))
            {
                if (d.Type == 9 && env.Element("ride") is { Exists: true } ride) Int(ride, "rideMonster", ref d.Param1);
                else if (d.Type == 0xb && env.Element("pet") is { Exists: true } pet) Int(pet, "petID", ref d.Param1);
                // INFERRED: the same for an object weapon (type 1, groups 180..183): the GMS2 file names its skill in
                // <objectWeaponSkill skillID>, and of the 101 items KMS also has, all 101 carry KMS's param1 there
                // (ObjectWeaponSkillId; ObjectWeaponItemTests walks them)
                else if (d.Type == 1 && env.Element("objectWeaponSkill") is { Exists: true } ow) Int(ow, "skillID", ref d.Param1);
                // INFERRED: the same for a glide item (type 5): the GMS2 file names its glide skill in <skill skillID>;
                // all 148 GMS2 type-5 items name a gosGlide skill whose <glideProperty> carries KMS's Table/glideData.xml
                // row under the same id. STILL-OPEN: the GMS2 client's reader is not in the restored source.
                else if (d.Type == 5 && env.Element("skill") is { Exists: true } glideSkill) Int(glideSkill, "skillID", ref d.Param1);
            }
        }
        if (env.Element("limit") is { Exists: true } l)
        {
            Int(l, "levelLimit", ref d.LevelLimit);
            Bool(l, "vip", ref d.Vip);
            Int(l, "vipLevel", ref d.VipLevel);
            Bool(l, "wedding", ref d.Wedding);
            Int(l, "transferType", ref d.TransferType);
            if (globalTransferType && l.Has("globalTransferType")) Int(l, "globalTransferType", ref d.TransferType);
            Bool(l, "shopSell", ref d.ShopSell);
            Int(l, "enableBreak", ref d.EnableBreak);
            Bool(l, "enableRegisterMeratMarket", ref d.EnableRegisterMeratMarket);
            Bool(l, "exceptEnchant", ref d.ExceptEnchant);
            Int(l, "genderLimit", ref d.GenderLimit);
            if (l["jobLimit"] is { } jl)
                foreach (var t in jl.Split(',', StringSplitOptions.RemoveEmptyEntries)) d.JobLimit.Add(Atoi(t));
            if (l["disableJobLimit"] is { } dj)
                foreach (var t in dj.Split(',', StringSplitOptions.RemoveEmptyEntries)) d.DisableJobLimit.Add(Atoi(t));
            if (l["recommendJobs"] is { } jobs)
                foreach (var t in jobs.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    // INFERRED: the GMS2 files write recommendJobs="0" on 22,977 items where the KMS files leave it empty, and mean any job
                    // (a job id 0 does not exist); STILL-OPEN: the GMS2 client's reader is not in the restored source
                    if (Atoi(t) != 0) d.RecommendJobs.Add(Atoi(t));
        }
        if (env.Element("material") is { Exists: true } mat) { Int(mat, "attack", ref d.AttackMaterial); Int(mat, "ui", ref d.UiMaterial); }
        if (env.Element("option") is { Exists: true } opt)
        {
            Int(opt, "constantID", ref d.ConstantId);
            Int(opt, "randomID", ref d.RandomId);
            // the GMS2 item files name them "constant" and "random" (<option static random constant ...>; no KMS row has either):
            // the codes of itemoption/constant/ and itemoption/option/random/ (ItemOptionTables). STILL-OPEN: the GMS2 client's
            // reader is not in the restored source.
            if (!opt.Has("constantID")) Int(opt, "constant", ref d.ConstantId);
            if (!opt.Has("randomID")) Int(opt, "random", ref d.RandomId);
            if (opt.Has("randomMakeType"))
            {
                d.RandomMakeType = Atoi(opt["randomMakeType"]);
                d.VariationTable = VariationTableOf(env.Element("slots"));
            }
            Int(opt, "optionLevel", ref d.OptionLevel);
            Int(opt, "optionLevelFactor", ref d.OptionLevelFactor);
            Int(opt, "optionID", ref d.OptionId);
            Int(opt, "constantMakeType", ref d.ConstantMakeType);
            Int(opt, "static", ref d.StaticId);
            Int(opt, "staticMakeType", ref d.StaticMakeType);
            Int(opt, "optionRandom", ref d.OptionRandom);
            // ItemOptionData::Load (GMS2_64 @0x140353f10): it replaces the level factor while a HiddenStatAdd feature is on, as in
            // every locale these files are for; no KMS file has it
            Int(opt, "globalOptionLevelFactor", ref d.OptionLevelFactor);
        }
        if (env.Element("AdditionalEffect") is { Exists: true } ae)
        {
            d.AdditionalEffectIds.AddRange((ae["id"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries));
            foreach (var lv in (ae["level"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
                d.AdditionalEffectLevels.Add((ushort)Atoi(lv));
        }
        if (env.Element("skill") is { Exists: true } sk) { Int(sk, "skillID", ref d.SkillId); Int(sk, "skillLevel", ref d.SkillLevel); }
        if (env.Element("function") is { Exists: true } f)
        {
            d.FunctionName = f["name"] ?? "";
            d.FunctionParameter = f["parameter"] ?? "";
            Int(f, "param1", ref d.FunctionParam1);
            Int(f, "param2", ref d.FunctionParam2);
            Int(f, "param3", ref d.FunctionParam3);
            string s = d.FunctionParameter;
            bool xml = s.Length > 1 && s[0] == '<' && s[^1] == '>';
            if (!xml) d.FunctionArgs.AddRange(s.Split(',', StringSplitOptions.RemoveEmptyEntries));
        }
        if (env.Element("tool") is { Exists: true } tool) Int(tool, "itemPreset", ref d.ItemPreset);
        if (env.Element("install") is { Exists: true } inst)
        {
            Int(inst, "objCode", ref d.InstallObjCode);
            Int(inst, "space", ref d.InstallSpace);
            Int(inst, "placeable", ref d.InstallPlaceable);
            Int(inst, "unchangeable", ref d.InstallUnchangeable);
            Int(inst, "cannotStackAttach", ref d.InstallCannotStackAttach);
            Int(inst, "stackable", ref d.InstallStackable);
            Int(inst, "stackableD", ref d.InstallStackableD);
            Int(inst, "attachable", ref d.InstallAttachable);
            Int(inst, "wall", ref d.InstallWall);
            Int(inst, "bankType", ref d.InstallBankType);
            d.InstallAsset = inst["asset"];
            d.InstallPreset = inst["preset"];
            if (inst["staticAngle"] is { } angle && Guide.GuideXml.ScanFloat(angle, out float staticAngle)) d.InstallStaticAngle = staticAngle;
            Int(inst, "generatePhysX", ref d.InstallGeneratePhysX);
            Int(inst, "cubeProp", ref d.InstallCubeProp);
            Int(inst, "animatable", ref d.InstallAnimatable);
            Int(inst, "indoor", ref d.InstallIndoor);
            Int(inst, "propCollisionGroup", ref d.InstallPropCollisionGroup);
            d.InstallMapAttribute = inst["mapAttribute"];
            d.InstallPhysXDimension = Skills.MagicPathTable.Point3(inst["physXdimension"]);
        }
        if (env.Element("fusion") is { Exists: true } fu) Int(fu, "fusionable", ref d.Fusionable);
        if (env.Element("PCBang") is { Exists: true } pc) Bool(pc, "PCBang", ref d.PCBang);
        if (env.Element("life") is { Exists: true } life)
        {
            Int(life, "usePeriod", ref d.UsePeriod);
            var fields = (life["expirationPeriod"] ?? "").Split('-', StringSplitOptions.RemoveEmptyEntries).Select(Atoi).ToArray();
            if (fields.Length == 6) d.ExpirationFields = MsTimeFields(fields[0], fields[1], fields[2], fields[3], fields[4], fields[5]);
            Int(life, "expirationType", ref d.ExpirationType);
            int weeks = 0; Int(life, "numberOfWeeksMonths", ref weeks); d.NumberOfWeeksMonths = (uint)weeks;
            d.TermTag = life["termTag"] ?? "";
        }
        return d;
    }

    /// <summary>
    /// GMS2 item files do not carry the KMS equip subtype: a type 1 file writes subtype="0" or "16" (and three "13"), whatever its
    /// kind (15000041, a 150 weapon, and 11400413, a 114 top, both say 16; 11150032, a 111 skin, says 16 where KMS says 0).
    /// No other field of the GMS2 item file, itemdefine or itemdata names the kind (blackMarketCategory carries only the id group).
    /// The GMS2 tables key on the KMS numbers: weaponaction.xml on 30..34, 40, 41, 50..56 and 80..83, and enchantlimittable.xml,
    /// slotname.xml and the item level factors on 12..22.
    /// INFERRED from KMS2_DEV itemdata: all 5006 type 1 items of the groups 130..134, 140, 141, 150..156
    /// and 180..183 and all 13118 of 112..122 have subtype == id / 100000 % 100, 0 mismatches; 101..105, 110 and 111 have 0.
    /// So in those groups the kind is the id group whatever the file says, and in every other type 1 group the file's 16 is read as 0.
    /// With a wrong kind the held weapon reads the bare-hand row (PC::GetNormalAttackSkillId, pc.cpp:2877, skill 1), and the
    /// armor reads the gloves item level factor, no enchant row and an empty slot name.
    /// A GMS2 client exe dump exists but is not decompiled, so its own reader of the kind is unread. STILL-OPEN.
    /// </summary>
    public void FillEquipSubtype() => Subtype = Gms2EquipSubtype(Id, Type, Subtype);

    /// <summary>The kind FillEquipSubtype gives an item of the GMS2 per-item path (the rule above, one copy for every reader).</summary>
    public static int Gms2EquipSubtype(int id, int type, int fileSubtype)
    {
        if (type != 1) return fileSubtype;
        int group = id / 100000;
        if (group is (>= 130 and <= 134) or 140 or 141 or (>= 150 and <= 156) or (>= 180 and <= 183) or (>= 112 and <= 122)) return group % 100;
        return fileSubtype == 16 ? 0 : fileSubtype;
    }

    /// <summary>
    /// GMS2 item files write the box kinds as type 10 with a subtype: subtype 17 where the KMS data has type 25 (0x19) and
    /// 18 where it has type 26 (0x1a), both with subtype 0. INFERRED from the data, over the 31428 ids both data sets have:
    /// 2290 of the 2302 GMS2 type 10 / subtype 17 items are KMS type 25 and 410 of the 418 subtype 18 ones type 26 (the
    /// rest are the GMS2 data's own kinds); no KMS item is type 10 with a subtype other than 0, and every type 25 or 26
    /// item has subtype 0. The other KMS kinds GMS2 folds into type 10 (23, 27, 8) do not follow its subtype one to one,
    /// so they stay type 10. STILL-OPEN: the GMS2 client's reader is packed, so unread.
    /// </summary>
    public void FillBoxType()
    {
        if (Type != 10) return;
        if (Subtype == 17) (Type, Subtype) = (0x19, 0);
        else if (Subtype == 18) (Type, Subtype) = (0x1a, 0);
    }

    /// <summary>
    /// ItemFunction::GetBoxId (@0x14054a460, itemdatastruct.cpp:1821) for OpenItemBox: arg0, the KMS param1. The GMS2 files
    /// have no param1 and write the box as parameter="globalDropLevel,globalDropRank,globalDropBoxId,individualDropBoxId[,n]"
    /// or as &lt;v ... individualDropBoxId="..."/&gt;; the individual box is the KMS param1 (INFERRED from the data: 2097 of
    /// the 2136 OpenItemBox items both data sets have; the rest name a global box or the GMS2 data's own box).
    /// </summary>
    public int OpenItemBoxId => FunctionParam1 != 0 || FunctionParameter.Length == 0 ? FunctionParam1
        : HasFunctionXml ? FunctionXmlInt("individualDropBoxId") : FunctionArgInt(3, 0);

    /// <summary>
    /// UISelectItemBoxDialog::OnLoadComplete (uiselectitemboxdialog.cpp:146-153): the picks and the individual drop box of a
    /// SelectItemBox item. With xml values (ItemFunction m_props not empty) they are its selectCount and individualDropBoxId,
    /// else the arguments 0 and 1; 0 when missing.
    /// </summary>
    public int SelectItemBoxCount => HasFunctionXml ? FunctionXmlInt("selectCount") : FunctionArgInt(0, 0);
    /// <inheritdoc cref="SelectItemBoxCount"/>
    public int SelectItemBoxDropBoxId => HasFunctionXml ? FunctionXmlInt("individualDropBoxId") : FunctionArgInt(1, 0);

    public int EquipSubtype => Type == 1 ? Subtype : 0;        // GetEquipSubtype @0x14053c620 (commonfiles/itemdata.cpp:509)

    /// <summary>ItemFunctionArgs::FUN_1408d1f60 (unit_1408d1ec0_commandargumentaccessors.cpp:61): the word at the index as _wtoi, the default past the list.</summary>
    public int FunctionArgInt(int index, int fallback) => index < FunctionArgs.Count ? Atoi(FunctionArgs[index]) : fallback;

    /// <summary>CItemData::FUN_14053e410 (commonfiles/itemdata.cpp:1348): the merge revert kind, 2 for equip subtype 0x16 and for
    /// a two-handed item (FUN_14053d460, itemdata.cpp:893: type 1 subtypes 0x32-0x38 and 0x50-0x53, or type 0x17 whose model
    /// has both group types 5 and 4), else 1. <paramref name="modelOf"/> is the item model of a preset (null: none).</summary>
    public int MergeRevertKind(Func<int, ItemModelTable.Model> modelOf)
    {
        if (EquipSubtype == 0x16) return 2;
        if (Type == 1) return EquipSubtype is (>= 0x32 and <= 0x38) or (>= 0x50 and <= 0x53) ? 2 : 1;
        return Type == 0x17 && modelOf?.Invoke(ItemPreset) is { } m && m.HasSlotType(5) && m.HasSlotType(4) ? 2 : 1;
    }

    /// <summary>CMsTime(y, m, d, h, min, s) (mstime.cpp:43): _mkgmtime64 of the fields when each is in range, else 0.</summary>
    static long MsTimeFields(int y, int mo, int d, int h, int mi, int s)
    {
        if (!(y >= 1900 && mo >= 1 && mo <= 12 && d >= 1 && d <= 31 && h >= 0 && h <= 23 && mi >= 0 && mi <= 59 && s >= 0 && s <= 59)) return 0;
        // _mkgmtime64 normalizes a day past the month's end into the next month; -1 outside 1970 .. 3000-12-31 23:59:59
        var t = new DateTime(y, mo, 1, h, mi, s, DateTimeKind.Utc).AddDays(d - 1);
        if (t.Year < 1970 || t.Year > 3000) return -1;
        return new DateTimeOffset(t).ToUnixTimeSeconds();
    }

    /// <summary>The expiration's CMsTime::GetTime (mstime.h): 0 when unset, else the fields' time plus the zone offset.</summary>
    public long ExpirationTime => ExpirationFields == 0 ? 0 : ExpirationFields + Ms2.Net.MsTime.CalcZoneOffset;

    /// <summary>ItemProperty::GetSellPrice (itemdatastruct.cpp:1263): none 0, one the price, six the rarity's, else 0.</summary>
    public long PropertySellPrice(int rarity) =>
        SellPrices.Count == 0 ? 0 : SellPrices.Count == 1 ? SellPrices[0]
        : SellPrices.Count == 6 && rarity >= 1 && rarity <= 6 ? SellPrices[rarity - 1] : 0;

    /// <summary>CItemData::HasMaidId (itemdata.cpp:713): <see cref="MaidId"/> is above 0.</summary>
    public bool HasMaidId => MaidId > 0;
    /// <summary>CItemData::HasPeriod (itemdata.cpp:981).</summary>
    public bool HasPeriod => UsePeriod > 0 || ExpirationTime > 0 || ExpirationType != 0 || TermTag.Length != 0;

    /// <summary>
    /// An emotion item: FUN_14053ce40 (itemdata.cpp:725), type 0x18. The GMS2 files write these as type 2 with subtype 14,
    /// and the GMS2 client tests the subtype: its item data keeps the file's type at +0x358 and subtype at +0x35c (the
    /// &lt;property&gt; reader @0x140351960 stores "type" at +0x70 and "subtype" at +0x74 of the block its caller passes as
    /// data+0x2e8, @0x14034559a), and its emotion test is subtype == 14: the predicate @0x140343af0, the double click's
    /// by-id copy @0x140346cd0 (InvenSlot::vfunc_13 @0x140ab7d80, before the learn box, string 0x87a, tag "learn_emotion")
    /// and SendEmotion's copy @0x1403333d0 (notices 0x877/0x878). The GMS2 exe compares type 0x18 nowhere. Read from the
    /// GMS2 x64 dump's disassembly (not decompiled). Set by <see cref="FillGms2File"/> on the GMS2 per-item path.
    /// </summary>
    public bool IsEmotionItem => gms2File is { } f ? f.Subtype == Gms2EmotionSubtype : Type == EmotionItemType;
    /// <summary>CItemData's emotion item type on the KMS data (FUN_14053ce40).</summary>
    public const int EmotionItemType = 0x18;
    /// <summary>The GMS2 client's emotion item subtype (@0x140343af0).</summary>
    public const int Gms2EmotionSubtype = 14;

    /// <summary>
    /// The GMS2 client's skill book item: the file subtype is 8 (the predicate @0x140343fa0 reads +0x35c, the file's
    /// subtype; GMS2 InvenSlot::vfunc_13 @0x140ab83f2 and the job system's check @0x14057d8b0 test it). The KMS client has
    /// no such test, so this is false on the KMS data. Read from the GMS2 x64 dump's disassembly (not decompiled).
    /// </summary>
    public bool IsGms2SkillBook => gms2File is { Subtype: Gms2SkillBookSubtype };
    /// <summary>The GMS2 client's skill book item subtype (@0x140343fa0).</summary>
    public const int Gms2SkillBookSubtype = 8;

    /// <summary>
    /// The GMS2 client's job rule @0x140350640 (on the item's limit block), the skill book check's job test: job 0 never; a
    /// disabled job no; then a jobLimit entry of 0, 1 (unsigned &lt;= 1) or the job yes; else only an empty jobLimit. Unlike
    /// <see cref="IsJobAllowed"/> (ItemLimit::IsJobAllowed) job 1 is not counted as 10.
    /// </summary>
    public bool IsGms2JobAllowed(int job)
    {
        if (job == 0) return false;
        if (DisableJobLimit.Contains(job)) return false;
        foreach (var l in JobLimit)
            if ((uint)l <= 1 || l == job) return true;
        return JobLimit.Count == 0;
    }

    /// <summary>The type and subtype the GMS2 item file writes, as its client keeps them (+0x358, +0x35c); null on the KMS data.
    /// <see cref="FillEquipSubtype"/> and <see cref="FillBoxType"/> rewrite <see cref="Type"/> and <see cref="Subtype"/> to the
    /// KMS numbers afterwards, and the GMS2 client's own tests read these.</summary>
    (int Type, int Subtype)? gms2File;

    /// <summary>Keeps the GMS2 file's type and subtype (<see cref="IsEmotionItem"/>, <see cref="Gms2WireTab"/>); run first on the
    /// GMS2 per-item path, before the fills that rewrite them.</summary>
    public void FillGms2File() => gms2File = (Type, Subtype);
    /// <summary>The item was read from a GMS2 per-item file (<see cref="FillGms2File"/>): the GMS2 client's rules hold for it.</summary>
    public bool IsGms2File => gms2File != null;

    /// <summary>The trade and main stat rules of a GMS2 item file; null on the KMS data (<see cref="LoadGms2Rules"/>).</summary>
    public Gms2ItemRules Gms2;

    /// <summary>Reads <see cref="Gms2"/> from the item's environment, with the transfer type's NA form
    /// (<see cref="Gms2ItemRules.Load"/>); only on the GMS2 per-item path.</summary>
    internal void LoadGms2Rules(TableXml.Node env, bool globalTransferType, bool globalTransferTypeNA) =>
        Gms2 = Gms2ItemRules.Load(env, globalTransferType, globalTransferTypeNA, ref TransferType);

    /// <summary>property@survival (the GMS2 &lt;property&gt; reader @0x140351a8d keeps it at +0x38 of the block, data+0x320).</summary>
    public int Survival;
    /// <summary>property@skin (the GMS2 reader @0x1403519a9 keeps it at +0x18 of the block, data+0x300; skinType is the next field,
    /// +0x1c). Both are read as "%d" (@0x1404996a0).</summary>
    public int Skin;
    /// <summary>property@functionTags holds the word "piece": the GMS2 reader @0x140352210 splits the list on "," and keeps
    /// "piece" as tag 1 (data+0x2e8+0x1c8, a map the tab rule asks for key 1, @0x140352440). INFERRED: the compare is an mfc140
    /// import by ordinal, unread for case; every GMS2 item file writes the attribute as exactly "piece" (618 files) or not at all.</summary>
    public bool PieceTag;

    /// <summary>The GMS2 feature the piece tab hangs on: id 0x104 in the GMS2 feature table (the ids its init sets, @0x140298e39
    /// region), "InventoryPieceTab".</summary>
    public const string Gms2PieceTabFeature = "InventoryPieceTab";

    /// <summary>The GMS2 client's inventory tab of this item in the GMS2 wire numbers (<see cref="Gms2InventoryTabOf"/>); null on the
    /// KMS data, where CItemData::FUN_14053e530's type rule holds.</summary>
    public int? Gms2WireTab(bool pieceTabOn, bool extendedTabs = false) =>
        gms2File is not { } f ? null
        : extendedTabs ? Gms2ExtendedTab(Gms2InventoryTabOf(f.Type, f.Subtype, Skin, Survival, PieceTag, pieceTabOn), f.Type, f.Subtype, Category)
        : Gms2InventoryTabOf(f.Type, f.Subtype, Skin, Survival, PieceTag, pieceTabOn);

    /// <summary>
    /// The extended server dialect's tab rule: its client hooks the stock rule's result (<see cref="Gms2InventoryTabOf"/>, the
    /// hook @0x180017e90 of its client DLL) and, unless the stock tab is survival (14) or piece (16), refiles by the file's type:
    /// 6 -> misc 7; 10 with subtype 20 and property@category "instrument" -> instrument 17; 12 (music scores) -> score 18; 16 with
    /// category "fish" -> 4, the life tab its strings name the fishing tab. Every other item keeps the stock tab. The category
    /// compares are exact (a length check, then a byte compare). The wire numbers are the GMS2 ones (17 and 18 are new).
    /// </summary>
    public static int Gms2ExtendedTab(int stockTab, int type, int subtype, string category)
    {
        if (stockTab is 14 or 16) return stockTab;
        return type switch
        {
            6 => 7,
            10 when subtype == 20 && category == "instrument" => 17,
            12 => 18,
            16 when category == "fish" => 4,
            _ => stockTab,
        };
    }

    /// <summary>
    /// The GMS2 client's item tab, @0x140344be0 (the GMS2 x64 dump, not decompiled; it pairs with CItemData::FUN_14053e530,
    /// itemdata.cpp:1381, by its returns and its callers' place). It numbers the tabs as the GMS2 wire does (0-16, see
    /// Gms2InventoryTab): survival (data+0x320) is 14; the piece tag with IsFeatureEnabled(0x104) is 16 (@0x140344c09, the feature
    /// check @0x14029a1b0); then the file's type through a jump table @0x140344d08 over 1-21: 1 skin != 0 ? 1 : 0 (data+0x300),
    /// 3 -> 5, 5 and 9 -> 2, 6 and 12 -> 4, 7 -> 13, 11 -> 10, 13 and 14 -> 6, 15 and 19 -> 3, 16 -> 9, 17 -> 8, 18 -> 11,
    /// 20 -> 12, 21 -> 15; every other type (2, 4, 8, 10, 0, 22 and up) goes by the subtype: 20 -> 4, 2 -> 11, else 7. So an
    /// emotion item (type 2, subtype 14) sits in tab 7, where the KMS type rule puts a type 2 item in tab 10.
    /// </summary>
    public static int Gms2InventoryTabOf(int type, int subtype, int skin, int survival, bool pieceTag, bool pieceTabOn)
    {
        if (survival != 0) return 14;
        if (pieceTag && pieceTabOn) return 16;
        switch (type)
        {
            case 1: return skin != 0 ? 1 : 0;
            case 3: return 5;
            case 5: case 9: return 2;
            case 6: case 12: return 4;
            case 7: return 13;
            case 11: return 10;
            case 13: case 14: return 6;
            case 15: case 19: return 3;
            case 16: return 9;
            case 17: return 8;
            case 18: return 11;
            case 20: return 12;
            case 21: return 15;
        }
        return subtype switch { 20 => 4, 2 => 11, _ => 7 };
    }

    public bool IsGemItem => Type == 7;                        // :669
    public bool IsPetItem => Type == 0xb;                      // :675
    public bool IsScoreItem => Type == 0xc;                    // :695
    public bool IsInstallItem => Type == 6;                    // :657

    /// <summary>A model path of the data ("Data/Resource/Model/Npc/11/x.nif", either slash, or relative to the client folder as
    /// "./Data/..." like CommonResource centerMark) as its pack and entry ("Resource/Model/Npc", "11/x.nif"); null when it is
    /// not under Resource/Model/&lt;pack&gt;/.</summary>
    public static (string Pack, string Entry)? ModelPackEntry(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        var parts = path.Replace('\\', '/').Trim('/').Split('/');
        int at = parts.Length > 0 && parts[0] == "." ? 1 : 0;
        if (parts.Length > at && parts[at].Equals("Data", StringComparison.OrdinalIgnoreCase)) at++;
        if (parts.Length - at < 4 || !parts[at].Equals("Resource", StringComparison.OrdinalIgnoreCase)
            || !parts[at + 1].Equals("Model", StringComparison.OrdinalIgnoreCase)) return null;
        return ($"Resource/Model/{parts[at + 2]}", string.Join('/', parts, at + 3, parts.Length - at - 3));
    }
    /// <summary>FUN_14053cbc0 (:663): an equipment item.</summary>
    public bool IsEquipItem => Type == 1;
    /// <summary>GetShopId (commonfiles/itemdata.cpp:1181): param1 of a type 0x14 item (KMS), else the GMS2 data's
    /// <see cref="SystemShopId"/>, else 0. The fallback applies to an item of any type: the GMS2 files give &lt;Shop systemShopID&gt;
    /// on type 20 items only (item/2/03/20301082.xml), but no client code that reads the element is known (the GMS2 exe is
    /// packed), so whether it is type-gated there is STILL-OPEN.</summary>
    public int ShopId => Type == 0x14 && Param1 > 0 ? Param1 : SystemShopId;

    /// <summary>The GMS2 item files' &lt;Shop systemShopID&gt; (item/2/03/20301082.xml: type 20, no param1, systemShopID 196); the KMS
    /// files carry the shop id in param1 instead. STILL-OPEN: the GMS2 exe's GetShopId (its image is packed, so unread); the
    /// server side (SystemShop type 10 answers from this element) and the data both name it.</summary>
    public int SystemShopId;
    /// <summary>GetPetId (itemdata.cpp:1134): param1 of a pet item (type 0xb), else 0.</summary>
    public int PetId => Type == 0xb ? Param1 : 0;
    /// <summary>HasCubeTextureMesh (:987).</summary>
    public bool HasCubeTextureMesh => UccMesh.Length > 0;
    public bool IsRideItem => Type == 9;                       // :681
    /// <summary>GetRideeId (:1173): param1 of a ride item (type 9), else 0.</summary>
    public int RideeId => Type == 9 ? Param1 : 0;
    /// <summary>StatePlayInstrumentData::GetInstrumentId @0x140dde200 (stateplayinstrumentdata.cpp:200-205): the item's property param1, the
    /// instrument id SetInstrument takes (the OpenInstrument function itself has no param). INFERRED: no GMS2 item file writes param1 on
    /// &lt;property&gt;; its OpenInstrument function names the instrument in its parameter instead, and every item both sets share has
    /// KMS's param1 there (InstrumentItemTests). 0 without one.</summary>
    public int InstrumentId => Param1 != 0 ? Param1 : FunctionName == "OpenInstrument" ? FunctionArgInt(0, 0) : 0;
    /// <summary>FUN_14053ccc0 (:687): a ride item of subtype 1.</summary>
    public bool IsMultiRideItem => IsRideItem && Subtype == 1;
    /// <summary>FUN_14053d900 (:1056).</summary>
    public bool IsUgcType => Type == 0x16;
    public bool IsGemstone => Type == 0xd;                     // FUN_14053d840 (:1038)
    public bool IsLapenshard => Type == 0x15;                  // IsLapenshardType (:1050)
    public bool IsPieceItem => Type == 0x1b;                   // :1068
    /// <summary>
    /// The GMS2 variation table (table/itemoptionvariation_&lt;x&gt;.xml) of an item's slots: acc for a face, ear, pendant, belt,
    /// ring or mantle slot, else armor for a cap, coat, glove, shoe or pants slot, else weapon for a hand slot, else pet. INFERRED
    /// (the GMS2 exe is packed): the order and the sets are the Maple2 server reference's (RandomStats.GetRange, Item.IsAccessory,
    /// IsArmor, IsWeapon), which reads the same files.
    /// </summary>
    internal static string VariationTableOf(TableXml.Node slots)
    {
        bool acc = false, armor = false, weapon = false;
        foreach (var e in slots.Elements("slot"))
            switch (e["name"])
            {
                case "FH" or "EA" or "PD" or "BE" or "RI" or "MT": acc = true; break;
                case "CP" or "CL" or "GL" or "SH" or "PA": armor = true; break;
                case "RH" or "LH" or "OH": weapon = true; break;
            }
        return acc ? "acc" : armor ? "armor" : weapon ? "weapon" : "pet";
    }

    /// <summary>
    /// ItemProperty &lt;sell price&gt;, one price per rarity. The GMS2 item files add priceCustom: a rarity whose priceCustom is
    /// above 0 sells at it, else at price. INFERRED from the data: on the 9844 ids both data sets sell, this gives the KMS
    /// client's list for 1383 rarity prices price alone misses and misses none price alone gives.
    /// </summary>
    internal static List<long> SellList(string price, string custom)
    {
        var list = (price ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(t => (long)Atoi(t)).ToList();
        if (string.IsNullOrEmpty(custom)) return list;
        var over = custom.Split(',', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < over.Length; i++)
        {
            long v = Atoi(over[i]);
            if (v <= 0) continue;
            while (list.Count <= i) list.Add(0);
            list[i] = v;
        }
        return list;
    }

    /// <summary>
    /// GetMaidId (:1163): the npc a type 6 / subtype 7 item summons (its param2), else 0. A GMS2 item file names it in its own
    /// &lt;maid maidID&gt; (<see cref="MaidElementId"/>), which is used when set. INFERRED from the data (the GMS2 exe is packed):
    /// every GMS2 item file has a &lt;maid&gt;, 0 in all but 36, and those 36 are the KMS data's 36 type 6 / subtype 7 items
    /// with the same npc as their param2; GMS2 gives them subtype 5 and no param2. The KMS data has no &lt;maid&gt;.
    /// </summary>
    public int MaidId => MaidElementId > 0 ? MaidElementId : Type == 6 && Subtype == 7 ? Param2 : 0;
    /// <summary>The GMS2 item file's &lt;maid maidID&gt;, 0 when it has none (see <see cref="MaidId"/>).</summary>
    public int MaidElementId;
    public bool IsCashItem => ItemGroup == 4;                  // :1280
    /// <summary>:756, skinType set. The GMS2 data writes no skinType on its outfits but property@skin="1" (the KMS data has no
    /// skin attribute), and the upstream server's equip check compares the request's layer flag against that skin attribute
    /// (refused when they differ), so a GMS2 outfit counts by its skin attribute. INFERRED: the GMS2 exe is packed and its
    /// put-on code is unread; the GMS2 reader keeps both fields (skin +0x18, skinType +0x1c, @0x1403519a9).</summary>
    public bool HasSkinType => SkinType != 0 || Skin != 0;
    /// <summary>:564: not type 1, and more than one per slot.</summary>
    public bool IsStackable => Type != 1 && SlotMax > 1;
    public bool IsEquip => Type == 1;                          // FUN_14053cbc0 (:663)
    public bool IsConsumable => Type == 2;                     // FUN_14053d270 (:842)
    /// <summary>FUN_14053d150 (:799): a used type (2, 3, 4, 6, 0xd-0x10, 0x13-0x15, 0x18, 0x1b) or an item with a function.</summary>
    public bool IsUseType => Type is 2 or 3 or 4 or 6 or (>= 0xd and <= 0x10) or (>= 0x13 and <= 0x15) or 0x18 or 0x1b || HasFunction;
    public bool IsSkillItem => Type == 5;                      // :651
    public bool IsType16 => Type == 0x16;                      // FUN_14053d900 (:1056)
    public bool HasFunction => FunctionName.Length != 0;       // :707
    /// <summary>The stringTag is ItemTagKey 0xd9, "UGCMapOX" (CItemDataTable::AddItemTag list, itemdatatable.cpp:1460): a host item of
    /// the quiz, used from the quick slot without being in the bag. The GMS2 client asks for the function "Client" instead (keytable.cpp
    /// @0x140ad5c60, SkillSlot::IsDisabled skillslot.cpp:1426): its quiz items have no string tag.</summary>
    public bool IsUgcMapOX => Gms2 != null ? FunctionName == "Client" : string.Equals(StringTag, "UGCMapOX", StringComparison.OrdinalIgnoreCase);
    /// <summary>An item that gives a pet experience: the stringTag "PetEXP" (0xd8, tabcontentspetcompose.cpp:FUN_140cb5600). The GMS2
    /// client asks for the function "AddPetEXP" instead.</summary>
    public bool IsPetExp => Gms2 != null ? FunctionName == "AddPetEXP" : string.Equals(StringTag, "PetEXP", StringComparison.OrdinalIgnoreCase);
    /// <summary>IsLevelAllowed @0x14053c9a0 (:618): levelLimit &lt;= level.</summary>
    public bool IsLevelAllowed(int level) => LevelLimit <= (ushort)level;
    /// <summary>FUN_14053e460 (:1358): a consumable, skill, pet or ride item, an item with a function other than TreasureMap, or type 4.</summary>
    public bool IsQuickSlotUsable => IsConsumable || IsSkillItem || IsPetItem || IsRideItem
        || (HasFunction ? FunctionName != "TreasureMap" : Type == 4);
    /// <summary>
    /// CItemData::HasStat (itemdata.cpp:1849): the stat is the part's own base stat, which the tooltip's constant rows
    /// leave out: 0x1b and 0x1c for a weapon (FUN_14053d760 :999, equip subtype 0x1e-0x22 or 0x32-0x38), else the
    /// subtype's one (FUN_14053f7c0): 0xc / 0x14 0x1a, 0x12 / 0x13 0x19, 0xd-0x11 / 0x15 / 0x16 / 0x29 0x14, 0x28 0x18.
    /// A GMS2 item's is the one its file names (<see cref="Gms2ItemRules.IsMainStat"/>).
    /// </summary>
    public bool HasStat(int stat)
    {
        if (Gms2 != null) return Gms2.IsMainStat(stat);
        int sub = EquipSubtype;
        if ((stat == 0x1b || stat == 0x1c) && Type == 1 && (sub >= 0x1e && sub <= 0x22 || sub >= 0x32 && sub <= 0x38)) return true;
        int own = sub switch
        {
            0xc or 0x14 => 0x1a,
            0x12 or 0x13 => 0x19,
            >= 0xd and <= 0x11 or 0x15 or 0x16 or 0x29 => 0x14,
            0x28 => 0x18,
            _ => -1,
        };
        return own == stat;
    }

    /// <summary>FUN_14053e900 (:1460): a gem's subtype, else 0.
    /// INFERRED: a GMS2 gem file writes subtype 11 and no param1 on &lt;property&gt; for every gem and names the gem's kind
    /// and data in &lt;gem system property&gt;; KMS files have no &lt;gem&gt;. Of the gems both data sets have, every one's
    /// system is KMS's subtype (701..709: 1/9/11/12, 3, 4, 2, 5, 6, 8, 7, 10). Read as is, every GMS2 gem would be a pet skin
    /// (subtype 11). STILL-OPEN: the GMS2 client's reader is not in the restored source.</summary>
    public int GemSubtype => IsGemItem ? (GemSystem != 0 ? GemSystem : Subtype) : 0;

    /// <summary>A gem's data id, the Param1 CreateGem takes (itempreview.cpp:246-251): KMS's param1, a GMS2 gem's
    /// &lt;gem property&gt; (INFERRED as <see cref="GemSubtype"/>: KMS's param1 for the gems both have).</summary>
    public int GemParam => GemProperty != 0 ? GemProperty : Param1;

    /// <summary>CItemData::IsGenderAllowed (itemdata.cpp:610): genderLimit 2 is any, else the same gender.</summary>
    public bool IsGenderAllowed(int gender) => GenderLimit == 2 || GenderLimit == gender;

    /// <summary>ItemLimit::IsJobAllowed (itemdatastruct.cpp:690): job 0 never; a disabled job no; then (job 1 counted as 10) a
    /// jobLimit entry of 0, 1 or the job yes; else only an empty jobLimit.</summary>
    public bool IsJobAllowed(int job)
    {
        if (job == 0) return false;
        if (DisableJobLimit.Contains(job)) return false;
        if (job == 1) job = 10;
        foreach (var l in JobLimit)
            if (l == 0 || l == 1 || l == job) return true;
        return JobLimit.Count == 0;
    }

    /// <summary>ItemLimit::HasJobLimit (itemdatastruct.cpp:728): a disabled job is a limit; a jobLimit entry of 0 or 1 (every
    /// job) is none; else any jobLimit entry.</summary>
    public bool HasJobLimit
    {
        get
        {
            if (DisableJobLimit.Count != 0) return true;
            foreach (var l in JobLimit)
                if (l == 0 || l == 1) return false;
            return JobLimit.Count != 0;
        }
    }

    /// <summary>ItemLimit::IsJobRecommended (itemdatastruct.cpp:716): any job when the set is empty; job 1 counts as 10.</summary>
    public bool IsJobRecommended(int job)
    {
        if (RecommendJobs.Count == 0) return true;
        if (job == 1) job = 10;
        return RecommendJobs.Contains(job);
    }

    /// <summary>GetOpenGachaBoxParam0 (:1224): an OpenGachaBox item's first argument (_wtol), else 0.</summary>
    public int OpenGachaBoxParam0 => FunctionName != "OpenGachaBox" ? 0 : FunctionArgs.Count > 0 ? Atoi(FunctionArgs[0]) : 0;

    /// <summary>
    /// GMS2 CItemData customize-icon predicate (@0x140343b10): property@type == 1 and the first slot is HR (@0x14034f6b0),
    /// FD (@0x14034f700), FA (@0x14034f750) or empty (@0x14034f570). Used by the GMS2 item slot payload writer (@0x14052d170,
    /// branch @0x14052d2ad) to choose property@slotIconCustom (+0x338) over property@slotIcon (+0x330). Only the GMS2 item
    /// file carries this (<see cref="gms2File"/>): the KMS client never reads slotIconCustom, so KMS data is never a customize
    /// icon item whatever its attributes hold.
    /// </summary>
    public bool IsCustomizeIconItem => gms2File is { Type: 1 } && FirstSlot is "HR" or "FD" or "FA" or "";

    static bool HasCustomIcon(string slotIconCustom) =>
        slotIconCustom.Length > 0 && !string.Equals(slotIconCustom, "icon0.png", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Effective slot icon attribute for general item slots, shops, mail and tooltips.
    /// KMS CItemData::GetIconPath (@0x14053fdd0, itemdata.cpp:2070) reads only property@slotIcon, and so does this on KMS data.
    /// GMS2 retail reads slotIconCustom only in the package row (@0x14052d170) and WriteItemInfo (@0x1408415e0). General slots use
    /// GetSlotIcon (@0x140349740, r8d = 0), i.e. slotIcon, which is blank for customize items whose slotIcon file is absent.
    /// Deviation: we use the custom icon in every slot for GMS2 customize items so they are not blank.
    /// </summary>
    public string EffectiveSlotIcon => IsCustomizeIconItem && HasCustomIcon(SlotIconCustom) ? SlotIconCustom : NoPlaceholder(SlotIcon);

    /// <summary>
    /// GMS2 ItemProperty's constructor (@0x1403516a0, string at @0x1403516ec) fills slotIcon with "icon0.png" and the GMS2 item
    /// files write it out for rows that name no icon: 706 rows carry the value, 677 of them customize rows with a real
    /// slotIconCustom, and 29 have no custom icon either (26 without a slot, 2 hair, 1 earring). That is "no icon", not a
    /// file: wrapped into the item/icon/{0}.png pattern it names item/icon/icon0.png.png, which no pack holds. Treated as
    /// empty it falls back to item/icon/{id}.png (27 of the 29 ship that file). KMS data never holds the value, and a KMS row
    /// that does keeps the client's rule.
    /// Deviation: retail GMS2 wraps the value like any slotIcon (the only code reference to the string "icon0.png" is the
    /// constructor @0x1403516a0, so no special case exists), i.e. item/icon/icon0.png.png and a blank icon; we show
    /// item/icon/{id}.png where the pack ships it.
    /// </summary>
    string NoPlaceholder(string slotIcon) =>
        gms2File != null && string.Equals(slotIcon, "icon0.png", StringComparison.OrdinalIgnoreCase) ? "" : slotIcon;

    /// <summary>
    /// GetIconPath (:2070): without a slot icon "./Data/Resource/Image/item/icon/{id}.png"; a slot icon not starting with
    /// '.' is put into that pattern in place of the id; one starting with '.' is the path.
    /// </summary>
    public string IconPath => Ms2.Net.Packets.ItemIcon.Path(Id, EffectiveSlotIcon);

    /// <summary>
    /// Icon path for customize/beauty lists (WriteItemInfo): GMS2 (@0x1408415e0, @0x1408416b3) reads property@slotIconCustom
    /// (+0x338) directly for both hair/face/makeup and starter outfits (CL/PA/SH/RH), on GMS2 data only; KMS (@0x140f324f0,
    /// unit_140f32290_charactercustomizepayloadwriters.cpp:136) calls CItemData::GetIconPath().
    /// </summary>
    public string CustomIconPath => gms2File != null && HasCustomIcon(SlotIconCustom) ? Ms2.Net.Packets.ItemIcon.Path(Id, SlotIconCustom) : IconPath;

    // TiXmlElement::QueryIntAttribute (sscanf "%d"): a missing or unreadable attribute leaves the value
    internal static void Int(XElement e, string name, ref int v)
    {
        if ((string)e.Attribute(name) is { } s && TryScanInt(s, out long n)) v = (int)n;
    }

    internal static bool Unsigned(XElement e, string name, out uint v)
    {
        v = 0;
        if ((string)e.Attribute(name) is not { } s || !TryScanInt(s, out long n)) return false;
        v = (uint)n;
        return true;
    }

    /// <summary><see cref="Int(XElement, string, ref int)"/> from the file's bytes.</summary>
    internal static void Int(TableXml.Node e, string name, ref int v)
    {
        if (e.TryGet(name, out var s) && TryScanInt(s, out long n)) v = (int)n;
    }

    internal static bool Unsigned(TableXml.Node e, string name, out uint v)
    {
        v = 0;
        if (!e.TryGet(name, out var s) || !TryScanInt(s, out long n)) return false;
        v = (uint)n;
        return true;
    }

    internal static void Bool(TableXml.Node e, string name, ref bool v)
    {
        if (e.TryGet(name, out var s)) Bool(s, ref v);
    }

    static void Bool(ReadOnlySpan<byte> s, ref bool v)
    {
        if (System.Text.Ascii.EqualsIgnoreCase(s, "true"u8) || System.Text.Ascii.EqualsIgnoreCase(s, "yes"u8) || s.SequenceEqual("1"u8)) v = true;
        else if (System.Text.Ascii.EqualsIgnoreCase(s, "false"u8) || System.Text.Ascii.EqualsIgnoreCase(s, "no"u8) || s.SequenceEqual("0"u8)) v = false;
    }

    internal static bool TryScanInt(ReadOnlySpan<byte> s, out long v)
    {
        v = 0;
        int i = 0;
        while (i < s.Length && (s[i] == ' ' || s[i] is >= 9 and <= 13)) i++;
        // white space outside ASCII is no number's beginning in the data; the text's own scan decides on it
        if (i < s.Length && s[i] >= 0x80) return TryScanInt(System.Text.Encoding.UTF8.GetString(s), out v);
        bool neg = false;
        if (i < s.Length && (s[i] == '-' || s[i] == '+')) neg = s[i++] == '-';
        int start = i;
        while (i < s.Length && s[i] >= '0' && s[i] <= '9') v = v * 10 + (s[i++] - '0');
        if (i == start) return false;
        if (neg) v = -v;
        return true;
    }

    // TiXmlElement::QueryBoolAttribute (tinyxml.cpp:620): true/yes/1 or false/no/0, any case; anything else leaves the value
    internal static void Bool(XElement e, string name, ref bool v)
    {
        if ((string)e.Attribute(name) is not { } s) return;
        if (s.Equals("true", StringComparison.OrdinalIgnoreCase) || s.Equals("yes", StringComparison.OrdinalIgnoreCase) || s == "1") v = true;
        else if (s.Equals("false", StringComparison.OrdinalIgnoreCase) || s.Equals("no", StringComparison.OrdinalIgnoreCase) || s == "0") v = false;
    }

    internal static bool TryScanInt(string s, out long v)
    {
        v = 0;
        int i = 0;
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        bool neg = false;
        if (i < s.Length && (s[i] == '-' || s[i] == '+')) neg = s[i++] == '-';
        int start = i;
        while (i < s.Length && s[i] >= '0' && s[i] <= '9') v = v * 10 + (s[i++] - '0');
        if (i == start) return false;
        if (neg) v = -v;
        return true;
    }

    /// <summary>_wtol / atoi: the leading number, 0 when there is none.</summary>
    /// <summary>XmlSplit(str, arr, ","): each piece at ',' as a number.</summary>
    static int[] SplitIds(string s) => s.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Atoi).ToArray();
    internal static int Atoi(string s) => TryScanInt(s, out long v) ? (int)v : 0;
}

/// <summary>
/// CItemDataTable (LoadItemDataFile, itemdatatable.cpp:743): items are read per file, itemdata/&lt;id / 100000&gt;.xml (GetItemDataFileId), on
/// first use; each &lt;item&gt; uses its selected environment (FUN_14028f8d0), and one without any has no data.
/// </summary>
public sealed class ItemDataTable
{
    /// <summary>
    /// The worn layer of an item as PC::vfunc_127 / vfunc_128 (pc.cpp:1400, :1415) need it: null for an unknown item or
    /// one without a model preset (not worn); else CItem::FUN_14052a170 (item.cpp:1629) without a variant: 1 for a skin
    /// item, else 0 (property flag08's layer 3 is never loaded).
    /// </summary>
    public int? WornLayer(int itemId) => Get(itemId) is { } d && (d.ItemPreset != 0 || d.StandIn) ? (d.HasSkinType ? 1 : 0) : null;

    readonly System.Collections.Concurrent.ConcurrentDictionary<int, ItemData> standIns = new();

    /// <summary>
    /// Ours: the server named an item these files have no row for. From here on <see cref="Get"/> answers it with a stand-in, so every
    /// window shows the item (its number as the name, a neutral icon) where the client skips it. An id no packet named stays null,
    /// so what the tables alone list is as before.
    /// </summary>
    public void NoteFromServer(int id)
    {
        if (packs == null || id <= 0 || standIns.ContainsKey(id) || Get(id) != null) return;
        standIns.TryAdd(id, ItemData.StandInFor(id, packs.Exists("Resource/Image", $"item/icon/{id}.png")));
    }

    /// <summary>The data of a quest's reward item: the quest gives it, so an id without a row is shown as one the server named.</summary>
    public ItemData Reward(int id)
    {
        NoteFromServer(id);
        return Get(id);
    }

    /// <summary>Whether the files have a row for the item (a stand-in is none).</summary>
    public bool Listed(int id) => Get(id) is { StandIn: false };

    readonly PackSet packs;
    volatile bool hasItemdata;
    // read by every thread that holds the tables (GameTables.Shared; the field's prefetch reads the worn items on a worker):
    // each file is read once, and a thread that asks for it while it is read waits for that read
    readonly System.Collections.Concurrent.ConcurrentDictionary<int, Lazy<LazyRows<ItemData>>> files = new();

    /// <summary>How many itemdata files were read, for the tests: once per file.</summary>
    internal int FileLoads;

    public static readonly ItemDataTable Empty = new(null);

    public ItemDataTable(PackSet packs)
    {
        this.packs = packs;
        musicScores = new(LoadMusicScores, System.Threading.LazyThreadSafetyMode.ExecutionAndPublication);
        perItemIndex = new(() => PerItemIndex(packs.List("Xml")), System.Threading.LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>CItemDataTable::LoadMusicScore (@0x14055ad50, itemdatatable.cpp:1186): the &lt;MusicScore id&gt; rows of
    /// table/musicscore.xml, which GetMusicScore answers by item id (the write dialog's noteLengthMax, a score's play time and
    /// category). The KMS data keeps them there only; the GMS2 data has no such table and the item file's own row stands.</summary>
    readonly Lazy<Dictionary<int, TableXml.Node>> musicScores;

    Dictionary<int, TableXml.Node> LoadMusicScores()
    {
        var rows = new Dictionary<int, TableXml.Node>();
        if (packs == null || TablePath.Resolve(packs, "musicscore.xml") is not { } entry) return rows;
        foreach (var e in TableXml.Read(packs, "Xml", entry).Keep().Root.Elements("MusicScore"))   // kept: the rows are read from it
            if (int.TryParse(e["id"], out int id)) rows.TryAdd(id, e);   // std::map::insert keeps the first
        return rows;
    }

    /// <summary>FUN_14053f870: the item's data, null when unknown; a stand-in for an unknown one the server named
    /// (<see cref="NoteFromServer"/>).</summary>
    public ItemData Get(int id)
    {
        if (packs == null || id <= 0) return null;
        // the static factory and its state argument: a file already read allocates nothing (Get runs per hover and redraw)
        var rows = files.GetOrAdd(id / 100000, static (file, self) => new Lazy<LazyRows<ItemData>>(() => self.LoadFile(file),
            System.Threading.LazyThreadSafetyMode.ExecutionAndPublication), this).Value;
        if (rows.Get(id) is { } d) return d;
        // a KMS miss: itemdata/ exists, so no per-item entries. The file's own presence was asked when it was read above and
        // folded into hasItemdata, so it is not asked again on each miss (a new entry name and pack lookup per call).
        return (hasItemdata ? null : PerItem(id)) ?? (standIns.TryGetValue(id, out var shown) ? shown : null);
    }

    /// <summary>LoadItemDataFile: the rows of itemdata/&lt;file&gt;.xml, empty when the pack has no such file.</summary>
    LazyRows<ItemData> LoadFile(int file)
    {
        System.Threading.Interlocked.Increment(ref FileLoads);
        string entry = $"itemdata/{file:000}.xml";                 // LoadItemDataFile: "{0:03d}.xml"
        if (!packs.Exists("Xml", entry)) return LazyRows<ItemData>.None;
        hasItemdata = true;                                         // only ever set: a thread's miss never clears another's find
        return Rows(ItemFiles.Of(packs).DataFile(file));
    }

    /// <summary>Every item the data holds, in file order (the KMS itemdata/&lt;nnn&gt;.xml rows, else the GMS2 per-item files'
    /// ids): a whole-list sweep reads each row through <see cref="Get"/>. Reads every file; for the checks, not the game.</summary>
    public IEnumerable<int> Ids()
    {
        if (packs == null) yield break;
        bool any = false;
        foreach (var name in packs.List("Xml"))
        {
            if (!name.StartsWith("itemdata/", StringComparison.Ordinal) || !name.EndsWith(".xml", StringComparison.Ordinal)) continue;
            var stem = name.Substring("itemdata/".Length, name.Length - "itemdata/".Length - 4);
            if (stem.Length != 3 || !int.TryParse(stem, NumberStyles.None, CultureInfo.InvariantCulture, out int file)) continue;
            any = true;
            var rows = files.GetOrAdd(file, static (f, self) => new Lazy<LazyRows<ItemData>>(() => self.LoadFile(f),
                System.Threading.LazyThreadSafetyMode.ExecutionAndPublication), this).Value;
            foreach (int id in rows.Ids.Order()) yield return id;
        }
        if (any) yield break;
        foreach (var id in perItemIndex.Value.Keys.Order()) yield return id;
    }

    /// <summary>LoadItemDataFile: the root's &lt;item&gt; rows with an available environment, the first row of an id kept.</summary>
    internal LazyRows<ItemData> ParseFile(string entry) => Rows(TableXml.Read(packs, "Xml", entry).Keep());

    LazyRows<ItemData> Rows(TableXml file) => new(file.Root.Elements("item"), e => FeatureElements.SelectEnvironment(packs, e), Row);

    ItemData Row(int id, TableXml.Node environment)
    {
        var row = ItemData.Load(id, environment, GlobalTransferType());
        if (musicScores.Value.TryGetValue(id, out var ms)) row.LoadMusicScore(ms);
        return row;
    }

    /// <summary>
    /// Whether <see cref="Get"/> of <paramref name="id"/> is already answered without reading a file: its itemdata file is read
    /// and holds it, or the pack has itemdata files (a miss there is final), or its per-item file is read.
    /// </summary>
    public bool HasLoaded(int id)
    {
        if (packs == null || id <= 0) return true;
        if (!files.TryGetValue(id / 100000, out var file) || !file.IsValueCreated) return false;
        // a loaded file answers when the pack has itemdata files (its row or a final miss); else the per-item file decides
        return hasItemdata || perItemRows.ContainsKey(id);
    }

    /// <summary>LobbyFeatures GlobalTransferType (feature 0x84), asked once: 0 not asked yet, 1 off, 2 on. An int, so a thread
    /// never reads half of another's write.</summary>
    int globalTransferType, globalTransferTypeNA;

    bool GlobalTransferType() => FeatureOnce(ref globalTransferType, "GlobalTransferType");

    /// <summary>The GMS2 table's GlobalTransferTypeNA (its feature 0x93; the KMS table has no such name).</summary>
    bool GlobalTransferTypeNA() => FeatureOnce(ref globalTransferTypeNA, "GlobalTransferTypeNA");

    bool FeatureOnce(ref int kept, string name)
    {
        int v = System.Threading.Volatile.Read(ref kept);
        if (v == 0)
        {
            v = LobbyFeatures.IsEnabled(packs, name) ? 2 : 1;
            System.Threading.Volatile.Write(ref kept, v);
        }
        return v == 2;
    }

    /// <summary>
    /// The data that keeps one file per item (GMS2: item/&lt;a&gt;/&lt;bb&gt;/&lt;id&gt;.xml, whose &lt;ms2&gt; root holds the item's
    /// &lt;environment&gt; children). STILL-OPEN: the GMS2 client's own path rule (its exe is packed, so unread); the entries are
    /// indexed by the id in their file name, once, and only when the pack has no itemdata/ files, so the KMS data never pays.
    /// </summary>
    ItemData PerItem(int id)
    {
        // an id without a file is answered by the index and not kept: a lookup over an id range would otherwise keep one row per id
        if (!perItemIndex.Value.TryGetValue(id, out var entry)) return null;
        if (perItemRows.TryGetValue(id, out var d)) return d;
        d = ReadPerItem(id, entry);
        d?.FillGms2File();
        d?.FillEquipSubtype();
        d?.FillBoxType();
        // the GMS2 files have no rank: the one grade of the item's constant option code (ItemOptionTables.SingleGrade)
        if (d != null && d.Rank == 0 && Gms2RankOf != null) d.Rank = Gms2RankOf(d.ConstantId);
        return perItemRows.GetOrAdd(id, d);
    }

    ItemData ReadPerItem(int id, string entry)
    {
        using var x = TableXml.Read(packs, "Xml", entry);
        if (FeatureElements.SelectEnvironment(packs, x.Root) is not { Exists: true } env) return null;
        var d = ItemData.Load(id, env, GlobalTransferType());
        d.LoadGms2Rules(env, GlobalTransferType(), GlobalTransferTypeNA());
        return d;
    }

    /// <summary>
    /// The ids of <paramref name="wanted"/> whose per-item file passes <paramref name="rule"/>, in the order of their paths. The
    /// files are read side by side on a few threads and no row is kept (they are thousands). A row is judged as its file states
    /// it: without what <see cref="Get"/> fills in from other tables. A file that does not read is passed over.
    /// </summary>
    internal int[] SweepPerItem(IReadOnlySet<int> wanted, Func<ItemData, bool> rule)
    {
        if (packs == null) return Array.Empty<int>();
        var files = perItemIndex.Value.Where(e => wanted.Contains(e.Key)).OrderBy(e => e.Value, StringComparer.Ordinal).ToArray();
        var passed = new bool[files.Length];
        GlobalTransferType(); GlobalTransferTypeNA();
        PerFileTable.ForEach(files.Length, i =>
        {
            try { passed[i] = ReadPerItem(files[i].Key, files[i].Value) is { } d && rule(d); }
            catch (Exception bad) when (TableXml.Unreadable(bad)) { }
        });
        return files.Where((_, i) => passed[i]).Select(f => f.Key).ToArray();
    }

    /// <summary><see cref="PerItemFiles.Index(IEnumerable{string})"/>: id -> entry for every item/.../&lt;id&gt;.xml, empty when the
    /// names hold itemdata/ files.</summary>
    internal static Dictionary<int, string> PerItemIndex(IEnumerable<string> names) => PerItemFiles.Index(names);

    internal int PerItemIndexCount => perItemIndex.IsValueCreated ? perItemIndex.Value.Count : 0;

    /// <summary>The rank of a per-item file's item, by its constant option code (GameTables sets it to
    /// <see cref="ItemOptionTables.SingleGrade"/>); null leaves the rank 0.</summary>
    public Func<int, int> Gms2RankOf;
    // indexed once, on the first thread that asks; another that asks meanwhile waits for it
    readonly Lazy<Dictionary<int, string>> perItemIndex;
    readonly System.Collections.Concurrent.ConcurrentDictionary<int, ItemData> perItemRows = new();

    Dictionary<int, uint> textColors;

    /// <summary>
    /// GetTextColor (itemdatatable.cpp:399): a grade's name colour, 0xffffff for a grade without one. LoadTextColor (:1032)
    /// reads table/itemdata.xml's &lt;Text id color="r,g,b"&gt; through FUN_14028c0d0, which gives 0xffRRGGBB.
    /// </summary>
    public uint TextColor(int grade)
    {
        if (textColors == null)
        {
            // built whole, then published by one write: a thread that finds the field set reads every row (GameTables.Shared)
            var built = new Dictionary<int, uint>();
            if (packs != null && packs.Exists("Xml", "table/itemdata.xml"))
            {
                using var x = TableXml.Read(packs, "Xml", "table/itemdata.xml");
                foreach (var e in x.Root.Elements("Text"))
                {
                    int.TryParse(e["id"], out int id);
                    built[id] = Rgb(e["color"] ?? "");
                }
            }
            textColors = built;
        }
        return textColors.TryGetValue(grade, out var c) ? c : 0xffffff;
    }

    Dictionary<int, string> uiMaterialSounds;

    /// <summary>The sound group of the item sounds (PlayItemSound's CEffectService::FUN_1411a5110 category).</summary>
    public const string SoundGroup = "ms2sound/sound/item";
    /// <summary>GetDefaultUiMaterialSound (@0x1405596f0, itemdatatable.cpp:956): the destroy's sound.</summary>
    public const string DefaultUiMaterialSound = "09600011";
    const string NoUiMaterialSound = "09300001";

    /// <summary>
    /// GetUiMaterialSound (itemdatatable.cpp:775): material 0 and a material without a row give "09300001"; else the row's
    /// sound. LoadUiMaterialSound (:1107) reads Table/uiMaterialSound.xml's &lt;ms2&gt;&lt;uiMaterial id sound&gt;, a row with an
    /// empty sound skipped, a later id replacing an earlier one (SetAt).
    /// </summary>
    public string UiMaterialSound(int material)
    {
        if (uiMaterialSounds == null)
        {
            var map = new Dictionary<int, string>();
            const string entry = "table/uimaterialsound.xml";
            if (packs != null && packs.Exists("Xml", entry))
            {
                using var x = TableXml.Read(packs, "Xml", entry);
                if (x.Root.Is("ms2")) foreach (var e in x.Root.Elements("uiMaterial"))
                {
                    int.TryParse(e["id"], out int id);
                    // INFERRED: the GMS2 file has no "sound" but invenPickSound and invenDropSound, equal on all of its 16 rows;
                    // the drop one is taken (the GMS2 client's reader is not in the restored source)
                    string sound = e["sound"] ?? e["invenDropSound"] ?? e["invenPickSound"] ?? "";
                    if (sound.Length > 0) map[id] = sound;
                }
            }
            uiMaterialSounds = map;
        }
        return material != 0 && uiMaterialSounds.TryGetValue(material, out var s) ? s : NoUiMaterialSound;
    }

    /// <summary>The rows of Table/uiMaterialSound.xml (material id to sound).</summary>
    public IReadOnlyDictionary<int, string> UiMaterialRows { get { UiMaterialSound(0); return uiMaterialSounds; } }

    /// <summary>CItemData::GetMaterialSoundName's event in the item sound group; null for no item.</summary>
    public string MaterialSoundEvent(ItemData d) => d == null ? null : SoundGroup + "/" + UiMaterialSound(d.UiMaterial);

    Dictionary<string, int> tagItemIdsByName;

    /// <summary>CItemDataTable::GetTagItemId (@0x1405575b0, itemdatatable.cpp:569): the item id of a tag, 0 for a tag without one.
    /// LoadTagItemIds (:1476) reads table/itemdata.xml's &lt;tag name itemID&gt; rows by tag name (a later row replaces the earlier one).</summary>
    public int TagItemId(string name)
    {
        if (tagItemIdsByName == null)
        {
            // built whole, then published by one write: a thread that finds the field set reads every row (GameTables.Shared)
            var built = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (packs != null && packs.Exists("Xml", "table/itemdata.xml"))
            {
                using var x = TableXml.Read(packs, "Xml", "table/itemdata.xml");
                foreach (var e in x.Root.Elements("tag"))
                    if (e["name"] is { Length: > 0 } n)
                        built[n] = ItemData.Atoi(e["itemID"] ?? "0");
            }
            tagItemIdsByName = built;
        }
        return !string.IsNullOrEmpty(name) && tagItemIdsByName.TryGetValue(name, out int id) ? id : 0;
    }

    /// <summary><see cref="TagItemId(string)"/> for a tag id resolved through <see cref="ItemTags.NameOf(int, bool)"/> (0 for a tag outside the table).</summary>
    public int TagItemId(int tag, bool isGms2 = false) =>
        ItemTags.NameOf(tag, isGms2) is { } name ? TagItemId(name) : 0;

    /// <summary>FUN_14028c0d0 (commonutil): "r,g,b" as 0xffRRGGBB (atoi of each part); 0 unless there are three parts.</summary>
    static uint Rgb(string text)
    {
        var parts = text.Split(',');
        if (parts.Length != 3) return 0;
        static int Atoi(string s) { int i = 0, n = 0; s = s.TrimStart(); bool neg = false; if (i < s.Length && (s[i] == '-' || s[i] == '+')) neg = s[i++] == '-'; while (i < s.Length && char.IsAsciiDigit(s[i])) n = n * 10 + (s[i++] - '0'); return neg ? -n : n; }
        return 0xff000000u | (uint)(Atoi(parts[0]) & 0xff) << 16 | (uint)(Atoi(parts[1]) & 0xff) << 8 | (uint)(Atoi(parts[2]) & 0xff);
    }
}
