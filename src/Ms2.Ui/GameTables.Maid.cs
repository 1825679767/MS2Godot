using System.Xml.Linq;
using Ms2.Formats.World;

namespace Ms2.Ui;

/// <summary>MaidDesc (commonfiles/maid.cpp, CMaidDescTable::Load @0x14067f320, :470-503): one &lt;Desc&gt; row of the string folder's
/// MaidPropertyString.xml; Background has its "\n" pairs turned into new lines.</summary>
public sealed record MaidDescData(int MaidId, string Specialty, string Title, string Name, string BirthDay, string Constellation,
    string Height, string Weight, string SpecialDetail, string Like, string Hate, string Hobby, string OwnerName, string BelongTo,
    string SpecialTitle, string Background);

/// <summary>MaidManufactureMsg (CMaidManufactureMsgTable::Load @0x14067f920, maid.cpp:534-565): one &lt;Message&gt; row of the
/// string folder's MaidManufactureMessage.xml, each text through ReplaceObjectWords.</summary>
public sealed record MaidManufactureMsgData(int MaidId, string SelectItem, string CraftRequest, string CraftCancel, string ReceiveItem,
    string ReceiveJackpot, string NotEnoughIngredient, string Expired);

/// <summary>MaidIngredient (maidgradejockpottable.cpp:153-178): an item id, or for a value that is not a number the item tag
/// (GetTagByName) whose item GetItemId gives.</summary>
public sealed record MaidIngredientData(int ItemId, int Tag, int Count);

/// <summary>CMaidRecipe (CMaidRecipeTable::Load @0x140684ea0, maidgradejockpottable.cpp:201-263): a &lt;recipe&gt; row of
/// Table/MaidRecipe.xml. Only the ingredients whose item id is above 0 are kept; ProductRank is clamped to 1..6.</summary>
public sealed record MaidRecipeData(int Id, IReadOnlyList<MaidIngredientData> Ingredients, int WorkbenchType, int LeadTimeNormal,
    int LeadTimeGood, int LeadTimeVeryGood, int MaidExp, int MaidMood, int ProductItemId, int ProductCount, int ProductSocketDataId,
    int ProductRank);

/// <summary>RecipeLevel (CMaidRecipeGroupTable): a recipe of a group and the affinity level it needs.</summary>
public readonly record struct MaidRecipeLevel(int RecipeId, int RequireLevel);

public sealed partial class GameTables
{
    /// <summary>Client::Constants MaidAffinityMax (default 9: constantsblocks.cpp:967): the highest affinity level; the recipe
    /// groups skip a recipe that needs more (CMaidRecipeGroupTable::Load) and CMaid::IsAffinityLevelAtMax caps with it.</summary>
    public int MaidAffinityMax = 9;
    /// <summary>Client::Constants MaidNameLengthMin/Max (+0xa0c0/+0xa118, 1 and 12: constantsblocks.cpp:1209): the limit of the
    /// maid profile's name, title and owner name (CheckMaidProfileField; the maid dialog's maxChars1).</summary>
    public int MaidNameLengthMin = 1, MaidNameLengthMax = 12;
    /// <summary>Client::Constants MaidDescLengthMin/Max (+0xa170/+0xa1c8, 1 and 16: constantsblocks.cpp:1211): the limit of the
    /// other profile fields (CheckMaidName; the maid dialog's maxChars2).</summary>
    public int MaidDescLengthMin = 1, MaidDescLengthMax = 16;

    /// <summary>Client::Constants PeriodOfMaidEmployment (+0x50d0, constantsblocks.cpp:965): the days one salary adds to a maid's
    /// employment.</summary>
    public int PeriodOfMaidEmployment = 30;

    Dictionary<int, MaidDescData> maidDescs;
    /// <summary>CMaidDescTable::Find (maid.cpp:505): the row of a maid id, null for none. With several string languages the
    /// first that has the row is used. Read on first use.</summary>
    public MaidDescData MaidDesc(int maidId)
    {
        if (maidDescs == null)
        {
            // built whole, then published by one write: a thread that finds the field set reads every row (GameTables.Shared)
            var built = new Dictionary<int, MaidDescData>();
            foreach (var lang in strings?.Languages ?? Array.Empty<string>())
            {
                string entry = $"string/{lang}/maidpropertystring.xml";
                if (packs == null || !packs.Exists("Xml", entry)) continue;
                if (Xml(entry)?.Root is not { Name.LocalName: "ms2" } root) continue;
                foreach (var e in root.Elements("Desc"))
                {
                    string S(string n) => (string)e.Attribute(n) ?? "";
                    int id = Ms2.Ui.Items.ItemData.Atoi(S("MaidID"));
                    built.TryAdd(id, new MaidDescData(id, S("Specialty"), S("Title"), S("Name"), S("BirthDay"), S("Constellation"),
                        S("Height"), S("Weight"), S("SpecialDetail"), S("Like"), S("Hate"), S("Hobby"), S("OwnerName"), S("BelongTo"),
                        S("SpecialTitle"), S("Background").Replace("\\n", "\n")));
                }
            }
            maidDescs = built;
        }
        return maidDescs.TryGetValue(maidId, out var d) ? d : null;
    }

    Dictionary<int, MaidManufactureMsgData> maidManufactureMsgs;
    /// <summary>CMaidManufactureMsgTable::Find (@0x14067fd60): the manufacture lines of a maid id, null for none. With several
    /// string languages the first that has the row is used. Read on first use.</summary>
    public MaidManufactureMsgData MaidManufactureMsg(int maidId)
    {
        if (maidManufactureMsgs == null)
        {
            var built = new Dictionary<int, MaidManufactureMsgData>();
            foreach (var lang in strings?.Languages ?? Array.Empty<string>())
            {
                string entry = $"string/{lang}/maidmanufacturemessage.xml";
                if (packs == null || !packs.Exists("Xml", entry)) continue;
                if (Xml(entry)?.Root is not { Name.LocalName: "ms2" } root) continue;
                foreach (var e in root.Elements("Message"))
                {
                    string S(string n) => ReservedWords.ReplaceObjectWords((string)e.Attribute(n) ?? "");
                    int id = Ms2.Ui.Items.ItemData.Atoi((string)e.Attribute("MaidID") ?? "");
                    built.TryAdd(id, new MaidManufactureMsgData(id, S("SelectItem"), S("CraftRequest"), S("CraftCancel"), S("RecieveItem"),
                        S("RecieveJackpot"), S("NotEnoughIgd"), S("Expired")));
                }
            }
            maidManufactureMsgs = built;
        }
        return maidManufactureMsgs.TryGetValue(maidId, out var m) ? m : null;
    }

    /// <summary>CMaidExpTable (maid.cpp:358-405): Table/MaidExp.xml's &lt;Exp Level Exp&gt; rows. Load fails (no rows) when the
    /// highest level is not the row count.</summary>
    Dictionary<int, int> MaidExps()
    {
        if (maidExpTable != null) return maidExpTable;
        var built = new Dictionary<int, int>();
        int max = 0;
        if (TableXml("maidexp.xml")?.Root is { Name.LocalName: "ms2" } root)
            foreach (var e in root.Elements("Exp"))
            {
                int level = Ms2.Ui.Items.ItemData.Atoi((string)e.Attribute("Level") ?? "");
                built[level] = Ms2.Ui.Items.ItemData.Atoi((string)e.Attribute("Exp") ?? "");
                if (max <= level) max = level;
            }
        if (max != built.Count) built = new Dictionary<int, int>();
        return maidExpTable = built;
    }
    Dictionary<int, int> maidExpTable;

    /// <summary>CMaidExpTable::GetExp (@0x14067ed30): the exp of an affinity level, 0 for none.</summary>
    public int MaidExp(int level) => MaidExps().GetValueOrDefault(level);

    /// <summary>CMaidExpTable::GetMaxLevel (@0x14067ed80): the row count.</summary>
    public int MaidMaxLevel => MaidExps().Count;

    /// <summary>CMaid::IsAffinityLevelAtMax (@0x14067dca0, maid.cpp:285): min(MaidAffinityMax, the exp table's max level) is
    /// reached.</summary>
    public bool MaidAffinityAtMax(int level) => Math.Min(MaidAffinityMax, MaidMaxLevel) <= level;

    Dictionary<int, MaidRecipeData> maidRecipes;
    /// <summary>The ids of the recipes <see cref="MaidRecipe"/> finds.</summary>
    public IReadOnlyCollection<int> MaidRecipeIds { get { MaidRecipe(0); return maidRecipes.Keys; } }

    /// <summary>CMaidRecipeTable::Find (@0x1406855c0): a recipe by id, null for none. Load reads the rows that are available
    /// (IsElementAvailable) and in the locale list. Read on first use.</summary>
    public MaidRecipeData MaidRecipe(int id)
    {
        if (maidRecipes == null)
        {
            var built = new Dictionary<int, MaidRecipeData>();
            if (TableXml("maidrecipe.xml")?.Root is { Name.LocalName: "ms2" } root)
                foreach (var e in root.Elements("recipe"))
                {
                    if (!Available(e)) continue;
                    string S(string n) => (string)e.Attribute(n) ?? "";
                    int N(string n) => Ms2.Ui.Items.ItemData.Atoi(S(n));
                    var ingredients = new List<MaidIngredientData>(3);
                    foreach (var k in new[] { "First", "Second", "Third" })
                    {
                        var ing = Ingredient(S(k + "IngredientItemID"), N(k + "IngredientCount"));
                        if (MaidIngredientItem(ing) > 0) ingredients.Add(ing);
                    }
                    int recipeId = N("Id");
                    built[recipeId] = new MaidRecipeData(recipeId, ingredients, N("WorkbenchType"), N("LeadTimeNormal"), N("LeadTimeGood"),
                        N("LeadTimeVeryGood"), N("MaidExp"), N("MaidMood"), N("ProductItemID"), N("ProductCount"),
                        N("ProductsocketDataID"), Math.Min(6, Math.Max(1, N("ProductRank"))));
                }
            maidRecipes = built;
        }
        return maidRecipes.TryGetValue(id, out var r) ? r : null;
    }

    /// <summary>MaidIngredient::SetItem (@0x140684ca0): a number above 0 is the item id, another non-empty value the tag.</summary>
    static MaidIngredientData Ingredient(string value, int count)
    {
        uint id = uint.TryParse(value.Trim(), out uint u) ? u : 0;
        if (id > 0) return new MaidIngredientData((int)id, 0, count);
        return new MaidIngredientData(0, value.Length != 0 ? Ms2.Ui.Items.ItemTags.ByName(value) : 0, count);
    }

    /// <summary>MaidIngredient::GetItemId (@0x140684c40): the id, or for a tag its item (CItemDataTable::GetTagItemId).</summary>
    public int MaidIngredientItem(MaidIngredientData i) => i.Tag == 0 ? i.ItemId : Items.TagItemId(i.Tag);

    Dictionary<int, MaidRecipeLevel[]> maidRecipeGroups;
    /// <summary>CMaidRecipeGroupTable::Find (@0x140685da0): a group's recipes sorted by level, then id (Unk_RecipeLevelLess);
    /// null for none. Load (@0x140685760, :319-352) reads the available &lt;group&gt; rows in the locale list, splits RecipeIDs
    /// and RequireLevels by commas (a count mismatch fails the whole load) and skips a recipe whose level is above
    /// MaidAffinityMax.</summary>
    public IReadOnlyList<MaidRecipeLevel> MaidRecipeGroup(int groupId)
    {
        if (maidRecipeGroups == null)
        {
            var built = new Dictionary<int, MaidRecipeLevel[]>();
            if (TableXml("maidrecipegroup.xml")?.Root is { Name.LocalName: "ms2" } root)
                foreach (var e in root.Elements("group"))
                {
                    if (!Available(e)) continue;
                    var ids = Split((string)e.Attribute("RecipeIDs"));
                    var levels = Split((string)e.Attribute("RequireLevels"));
                    if (ids.Count != levels.Count) { built.Clear(); break; }
                    var list = new List<MaidRecipeLevel>(ids.Count);
                    for (int i = 0; i < ids.Count; i++)
                        if ((uint)levels[i] <= (uint)MaidAffinityMax) list.Add(new MaidRecipeLevel(ids[i], levels[i]));
                    list.Sort((a, b) => a.RequireLevel != b.RequireLevel ? a.RequireLevel.CompareTo(b.RequireLevel) : a.RecipeId.CompareTo(b.RecipeId));
                    built[Ms2.Ui.Items.ItemData.Atoi((string)e.Attribute("GroupID") ?? "")] = list.ToArray();
                }
            maidRecipeGroups = built;
        }
        return maidRecipeGroups.TryGetValue(groupId, out var g) ? g : null;
    }

    /// <summary>The maid tables' row filter: IsElementAvailable and CFeatureManager::IsLocaleInList of "locale".</summary>
    bool Available(XElement e) => FeatureElements.IsAvailable(packs, e) && LobbyFeatures.IsLocaleInList(packs, (string)e.Attribute("locale") ?? "");

    /// <summary>XmlSplit(text, CAtlArray&lt;unsigned&gt;, ","): each comma part as a number.</summary>
    static List<int> Split(string s)
    {
        var r = new List<int>();
        if (string.IsNullOrEmpty(s)) return r;
        foreach (var part in s.Split(',', StringSplitOptions.RemoveEmptyEntries))
            r.Add(Ms2.Ui.Items.ItemData.Atoi(part.Trim()));
        return r;
    }
}
