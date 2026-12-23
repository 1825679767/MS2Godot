using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;

namespace Ms2.Ui.Items;

/// <summary>One pet's passive skill: CPetData m_passiveSkills (passiveSkillId, passiveSkillLevel).</summary>
public readonly record struct PetPassiveSkill(int SkillId, ushort Level);

/// <summary>One additional effect of a pet: CPetData m_additionalEffects (additionalEffectID, additionalEffectLevel).</summary>
public readonly record struct PetAdditionalEffect(uint EffectId, ushort Level);

/// <summary>
/// CPetData (petdata.cpp, cpetdatatable.h): one &lt;pets&gt; row of Table/petProperty.xml. Load (@0x140728320, petdata.cpp:106)
/// reads every attribute below; the constructor (@0x140728140) sets the defaults a missing attribute keeps.
/// </summary>
public sealed class PetData
{
    /// <summary>"code" (m_nId).</summary>
    public uint Id;
    /// <summary>"type" (m_nType, 0 when missing); 1 is a taming pet.</summary>
    public int Type;
    /// <summary>"slotNum" (m_nSlotNum).</summary>
    public uint SlotNum;
    /// <summary>"collectGroupId" (m_nCollectGroupId): the petCollectGroup.xml group, 0 for none.</summary>
    public uint CollectGroupId;
    /// <summary>"isCollectPreview" (m_bCollectPreview, default true).</summary>
    public bool CollectPreview = true;
    /// <summary>"tamingGroupID" (m_nTamingGroupId).</summary>
    public uint TamingGroupId;
    /// <summary>"enablePetExtraction" (m_bEnablePetExtraction).</summary>
    public bool EnablePetExtraction;
    /// <summary>"itemIDs" (m_nItemIds): GetItemId (@0x1407287e0) gives the Id when it is 0.</summary>
    public uint ItemIds;
    /// <summary>"tamingAiPresets" split at ',' (m_tamingAiPresets).</summary>
    public string[] TamingAiPresets = Array.Empty<string>();
    /// <summary>"passiveSkillId"/"passiveSkillLevel": Load always does m_passiveSkills.SetAt(id, level), a row without the
    /// attributes is 0 / 0.</summary>
    public PetPassiveSkill PassiveSkill;
    /// <summary>"warpDistance" (m_fWarpDistance, default 1500).</summary>
    public float WarpDistance = 1500f;
    /// <summary>"traceDistance" (m_fTraceDistance, default 300).</summary>
    public float TraceDistance = 300f;
    /// <summary>"battleTraceDistance" (m_fBattleTraceDistance, default 600).</summary>
    public float BattleTraceDistance = 600f;
    /// <summary>"nameTagOffsetY" (m_fNameTagOffsetY).</summary>
    public float NameTagOffsetY;
    /// <summary>"optionLevel" (m_nOptionLevel, u16).</summary>
    public ushort OptionLevel;
    /// <summary>"constantOptionFactor" (m_fConstantOptionFactor).</summary>
    public float ConstantOptionFactor;
    /// <summary>"additionalEffectID" and "additionalEffectLevel", both split at ',' and paired up to the shorter list.</summary>
    public PetAdditionalEffect[] AdditionalEffects = Array.Empty<PetAdditionalEffect>();
    /// <summary>The GMS2 row's "npcID" attribute (GMS2 CPetData::Load @0x14041eed0 reads it after enablePetExtraction); the KMS
    /// build has none and FindNpcData takes the pet's own Id (LoadProperties, petdata.cpp:~245).</summary>
    public uint NpcId;
    /// <summary>The row's &lt;skill id level&gt; children (the GMS2 data has one "0"/"0" row per pet). Neither client's Load
    /// reads them (only passiveSkillId/Level), so this is the data's shape.</summary>
    public PetPassiveSkill[] Skills = Array.Empty<PetPassiveSkill>();

    /// <summary>GetItemId (@0x1407287e0): the item id of the pet, its Id unless the row names others.</summary>
    public uint GetItemId() => ItemIds == 0 ? Id : ItemIds;

    /// <summary>CPetData::Load (@0x140728320): null when the row is not available (IsElementAvailable).</summary>
    internal static PetData Load(PackSet packs, XElement e)
    {
        if (!FeatureElements.IsAvailable(packs, e)) return null;
        var p = new PetData();
        string S(string name) => (string)e.Attribute(name);
        uint U(string name) { ItemData.Unsigned(e, name, out uint v); return v; }
        bool B(string name, bool v) { ItemData.Bool(e, name, ref v); return v; }
        float F(string name, float v) =>
            S(name) is { } s && float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? f : v;
        p.Id = U("code");
        int type = 0; ItemData.Int(e, "type", ref type); p.Type = type;
        p.SlotNum = U("slotNum");
        p.CollectGroupId = U("collectGroupId");
        p.CollectPreview = B("isCollectPreview", true);
        p.TamingGroupId = U("tamingGroupID");
        p.EnablePetExtraction = B("enablePetExtraction", false);
        p.NpcId = ItemData.Unsigned(e, "npcID", out uint npc) ? npc : p.Id;
        p.ItemIds = U("itemIDs");
        p.TamingAiPresets = (S("tamingAiPresets") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        p.PassiveSkill = new PetPassiveSkill((int)U("passiveSkillId"), (ushort)U("passiveSkillLevel"));
        p.WarpDistance = F("warpDistance", p.WarpDistance);
        p.TraceDistance = F("traceDistance", p.TraceDistance);
        p.BattleTraceDistance = F("battleTraceDistance", p.BattleTraceDistance);
        p.NameTagOffsetY = F("nameTagOffsetY", p.NameTagOffsetY);
        p.OptionLevel = (ushort)U("optionLevel");
        p.ConstantOptionFactor = F("constantOptionFactor", p.ConstantOptionFactor);
        var ids = Tokens(S("additionalEffectID"));
        var levels = Tokens(S("additionalEffectLevel"));
        int n = Math.Min(ids.Count, levels.Count);
        var fx = new PetAdditionalEffect[n];
        for (int i = 0; i < n; i++) fx[i] = new PetAdditionalEffect((uint)ids[i], (ushort)levels[i]);
        p.AdditionalEffects = fx;
        p.Skills = e.Elements("skill").Select(s =>
        {
            uint id = 0, lv = 0;
            ItemData.Unsigned(s, "id", out id);
            ItemData.Unsigned(s, "level", out lv);
            return new PetPassiveSkill((int)id, (ushort)lv);
        }).ToArray();
        return p;
    }

    // Tokenize(",") + atoi (ParseUShortList @0x140729390, FUN_1402929a0): empty tokens are skipped
    static List<long> Tokens(string s)
    {
        var l = new List<long>();
        foreach (var t in (s ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
            l.Add(ItemData.TryScanInt(t, out long v) ? v : 0);
        return l;
    }
}

/// <summary>
/// CPetDataTable (petdata.cpp), CPetData and the collection groups: LoadProperties (@0x140728a70) takes Table/petProperty.xml's
/// &lt;pets&gt; rows under &lt;ms2&gt; by FUN_14028faa0 (one per "code"); CPetData::Load (@0x140728320) skips a row that is not
/// available. LoadCollectGroups (@0x140728fe0) fills the CPetCollectTable. Read on first use, as Find does.
/// STILL-OPEN: m_petsByKfm (taming pets by their NPC's kfm) needs the NPC data table in this class.
/// </summary>
public sealed class PetDataTable
{
    readonly PackSet packs;
    Dictionary<uint, PetData> pets;     // m_pets: code -> CPetData
    PetCollectTable collect;            // m_collect

    public static readonly PetDataTable Empty = new(null);

    public PetDataTable(PackSet packs) { this.packs = packs; }

    Dictionary<uint, PetData> Pets() => pets ??= LoadProperties();

    // built whole, then published by one write: a thread that finds it set reads every row (GameTables.Shared)
    Dictionary<uint, PetData> LoadProperties()
    {
        var rows = new Dictionary<uint, PetData>();
        if (packs == null || !packs.Exists("Xml", "table/petproperty.xml")) return rows;
        var root = GameStrings.Parse(packs.Read("Xml", "table/petproperty.xml")).Root;
        if (root?.Name.LocalName != "ms2") return rows;
        foreach (var e in FeatureElements.Collect(packs, root, "pets", "code"))
        {
            var pet = PetData.Load(packs, e);
            if (pet != null) rows[pet.Id] = pet;                            // m_pets.SetAt(GetId(), spPet)
        }
        return rows;
    }

    /// <summary>Find (@0x1407290f0): the pet's row; null when the table has no pet of the id.</summary>
    public PetData Find(uint petId) => Pets().TryGetValue(petId, out var p) ? p : null;

    /// <summary>Find (@0x1407290f0): the pet's m_nType; null when the table has no pet of the id.</summary>
    public int? TypeOf(uint petId) => Find(petId)?.Type;

    /// <summary>The npc a pet is spawned as: the row's npcID (GMS2), the pet's own id without one. Null for an unknown pet.</summary>
    public uint? NpcIdOf(uint petId) => Find(petId)?.NpcId;

    /// <summary>The row's &lt;skill id level&gt; children; null for an unknown pet.</summary>
    public IReadOnlyList<PetPassiveSkill> SkillsOf(uint petId) => Find(petId)?.Skills;

    /// <summary>The pet ids of the table.</summary>
    public IEnumerable<uint> Ids => Pets().Keys;

    /// <summary>m_collect (CPetCollectTable): the petCollectGroup.xml groups and the pet -> group indexes
    /// LoadCollectGroups (@0x140728fe0) builds from every pet row.</summary>
    public PetCollectTable Collect => collect ??= new PetCollectTable(packs, Pets().Values);
}

/// <summary>
/// CPetCollectTable (petgroupinfo.cpp): Load (@0x140721190) reads Table/petCollectGroup.xml's available &lt;groupInfo
/// groupId&gt; rows (PetGroupInfo::Load @0x140721070); Add (@0x140721410) indexes a pet by its collectGroupId, 0 being none.
/// STILL-OPEN: GroupPets lists the pets in table order, the client's in CAtlMap bucket order.
/// </summary>
public sealed class PetCollectTable
{
    readonly HashSet<int> groups = new();                                   // m_groups
    readonly Dictionary<uint, int> petGroups = new();                       // m_petGroups
    readonly Dictionary<int, List<uint>> groupPets = new();                 // m_groupPets

    public PetCollectTable(PackSet packs, IEnumerable<PetData> pets)
    {
        if (packs != null && packs.Exists("Xml", "table/petcollectgroup.xml")
            && GameStrings.Parse(packs.Read("Xml", "table/petcollectgroup.xml")).Root is { Name.LocalName: "ms2" } root)
            foreach (var e in root.Elements("groupInfo"))
            {
                if (!FeatureElements.IsAvailable(packs, e)) continue;       // PetGroupInfo::Load
                int id = 0; ItemData.Int(e, "groupId", ref id);
                groups.Add(id);
            }
        foreach (var p in pets) Add(p.Id, (int)p.CollectGroupId);
    }

    void Add(uint petId, int groupId)
    {
        if (groupId == 0) return;
        petGroups[petId] = groupId;
        if (!groupPets.TryGetValue(groupId, out var l)) groupPets[groupId] = l = new List<uint>();
        l.Add(petId);
    }

    /// <summary>Find (@0x1407214c0): whether the group is in petCollectGroup.xml.</summary>
    public bool Find(int groupId) => groups.Contains(groupId);

    /// <summary>The group ids of petCollectGroup.xml.</summary>
    public IReadOnlyCollection<int> Groups => groups;

    /// <summary>PetGroups (@0x140721480): pet id -> collection group.</summary>
    public IReadOnlyDictionary<uint, int> PetGroups => petGroups;

    /// <summary>GroupPets (@0x1407214a0): collection group -> its pet ids.</summary>
    public IReadOnlyDictionary<int, List<uint>> GroupPets => groupPets;
}

/// <summary>
/// The pet part of CExpTable: LoadPetExp (@0x140352e90, exptable.cpp:296) reads Table/petExp.xml's available &lt;exp level normal
/// rare elite excellent legendary artifact&gt; rows (level 1..99) into m_petExp[1..6][level]; GetPetExp (@0x140353930,
/// exptable.cpp:470) runs the stored value through the precompiled Lua calc_petExp (CLua::CalcPetExp @0x140678cd0).
/// </summary>
public sealed class PetExpTable
{
    static readonly string[] Rows = { "normal", "rare", "elite", "excellent", "legendary", "artifact" };
    readonly PackSet packs;
    long[][] petExp;                    // m_petExp[row 0..6][level 0..99]
    readonly BalanceView<long[][]> inUse;   // the same with the connected server's numbers

    public static readonly PetExpTable Empty = new(null);

    public PetExpTable(PackSet packs)
    {
        this.packs = packs;
        inUse = new(BalanceOverlay.Of(packs), set => WithNumbers(petExp ??= Load(), set));
    }

    /// <summary>A server row is a level's exp for each rarity from 1.</summary>
    internal static long[][] WithNumbers(long[][] own, BalanceSet set)
    {
        var levels = set.Section(BalanceSection.PetExp);
        if (levels.Count == 0) return own;
        var t = own.Select(row => (long[])row.Clone()).ToArray();
        foreach (var (level, exp) in levels)
            for (int r = 1; level is >= 1 and <= 99 && r < t.Length && r <= exp.Length; r++) t[r][level] = exp[r - 1];
        set.Compare(nameof(BalanceSection.PetExp), Enumerable.Range(1, 99).Select(level =>
            (levels.ContainsKey(level), string.Join(',', own.Select(r => r[level])), string.Join(',', t.Select(r => r[level])))));
        return t;
    }

    long[][] Load()
    {
        var t = new long[7][];
        for (int i = 0; i < t.Length; i++) t[i] = new long[100];
        if (packs != null && packs.Exists("Xml", "table/petexp.xml")
            && GameStrings.Parse(packs.Read("Xml", "table/petexp.xml")).Root is { Name.LocalName: "ms2" } root)
            foreach (var e in root.Elements("exp"))
            {
                if (!FeatureElements.IsAvailable(packs, e)) continue;
                int level = 0; ItemData.Int(e, "level", ref level);
                if (level < 1 || level > 99) continue;
                for (int r = 0; r < Rows.Length; r++)
                    if ((string)e.Attribute(Rows[r]) is { } s && ItemData.TryScanInt(s, out long v)) t[r + 1][level] = v;
            }
        return t;
    }

    /// <summary>GetPetExp (exptable.cpp:470): the exp a pet of <paramref name="level"/> and rarity row <paramref name="row"/>
    /// (1 normal .. 6 artifact; 0 is an empty row) needs; <paramref name="arg"/> is the item's level limit. Int64.MaxValue for
    /// a row from 7 or a level over 50 (the client's 0x32).</summary>
    public long Need(ushort level, int row, ushort arg)
    {
        if (row >= 7) return long.MaxValue;
        if (level > 0x32) return long.MaxValue;
        if ((uint)row >= 7) return 0;                                       // STILL-OPEN: the client indexes m_petExp[row] out of range
        return CalcPetExp(inUse.Value[row][level], arg);
    }

    /// <summary>calc_petExp(exp, arg) of lua/Precompiled.m2d (source line 1047): the exp times 1.5 for an item level limit of 60,
    /// 2.25 for 70, else 1; Lua numbers are doubles and CalcPetExp casts the result back to a long long (truncation).</summary>
    public static long CalcPetExp(long exp, ushort arg)
    {
        double factor = arg == 60 ? 1.5 : arg == 70 ? 2.25 : 1.0;
        return (long)((double)exp * factor);
    }
}
