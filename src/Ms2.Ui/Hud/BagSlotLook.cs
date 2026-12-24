namespace Ms2.Ui.Hud;

/// <summary>One picture of a bag slot: a symbol of the shared library at a place in the slot, with its own text when it has one.
/// <see cref="NeedsIcon"/>: it shows only once the item's icon is there.</summary>
public readonly record struct BagSlotLayer(string Symbol, double X, double Y, double ScaleX = 1, string Text = null, double TextX = 0, double TextScale = 1, bool NeedsIcon = false);

/// <summary>
/// What a bag slot shows for the members <see cref="Items.ItemSlot.Build(List{ValueTuple{string, object}}, Data.Item, bool, int, UiModel, Items.ItemSlot.Sources)"/>
/// sets on it: the pictures under the icon, the icon, and the pictures over it, bottom first. Places are in slot pixels (60 x 60).
/// </summary>
public sealed class BagSlotLook
{
    public readonly List<BagSlotLayer> Under = new(4), Over = new(8);
    public string Icon;
    /// <summary>The icon's left and top, and its size: a pet's rank frame and its skin frame leave it less room.</summary>
    public double IconAt, IconSize = 60;
    public bool Empty = true, NoDrag;
    /// <summary>The colour of the glow around the icon (0xRRGGBB), null = none.</summary>
    public uint? Glow;
    /// <summary>The cooldown the slot was built with (0 = none), and its unit texts.</summary>
    public float Remain, Total;
    public string Sec = "", Min = "", Hour = "", Day = "";

    public void Clear()
    {
        Under.Clear(); Over.Clear();
        Icon = null; IconAt = 0; IconSize = 60; Glow = null; Empty = true; NoDrag = false; Remain = Total = 0;
    }

    static readonly string[] Grades = { null, null, "export_slot_rank_02", "export_slot_rank_03", "export_slot_rank_04", "export_slot_rank_05", "export_slot_rank_06" };
    static readonly string[] PetGrades = { null, "export_slot_pet_rank_normal", "export_slot_pet_rank_rare", "export_slot_pet_rank_elite",
        "export_slot_pet_rank_excellent", "export_slot_pet_rank_legendary", "export_slot_pet_rank_epic" };

    /// <summary>The marks a member switches on, bottom first: the member, its picture and its place.</summary>
    static readonly (string Member, string Symbol, double X, double Y)[] Marks =
    {
        ("itemPet", "export_common_icon_pet", 45, 46),
        ("itemCash", "export_common_icon_cash", 0, 46),
        ("itemSkin", "export_common_icon_skin", 0, 46),
        ("questProgress", "export_icon_quest_progress", 0, 46),
        ("questBeginAble", "export_icon_quest_beginable", 0, 46),
        ("itemPcBang", "export_icon_pcbang", 35, 2),
        ("itemVIP", "export_icon_vip", 35, 3),
        ("itemWedding", "export_icon_wedding", 35, 3),
        ("itemIconLock", "export_common_icon_lock", 44, 1),
        ("itemIconUnLock", "export_common_icon_unlock", 38, 1),
        ("itemPiece", "export_common_icon_piece", 42, 3),
    };
    /// <summary>The covers over the whole slot and the corner signs over them: of each list only the last one that is on shows.</summary>
    static readonly (string Member, string Symbol, double X, double Y)[] Covers =
    {
        ("itemLock", "export_slot_lock", 0, 0),
        ("itemConditionLock", "export_slot_condition_lock", 0, 0),
        ("disable", "export_slot_disable", 0, 0),
        ("itemSeal", "export_slot_seal", 0, 0),
    };
    static readonly (string Member, string Symbol, double X, double Y)[] Signs =
    {
        ("itemNew", "export_icon_new", 0, 0),
        ("itemEquip", "export_icon_equip", -1, -1),
        ("itemSummon", "export_icon_summon", -1, -1),
        ("itemEvent", "export_icon_event", 0, 0),
    };

    /// <summary>The pictures a slot can show in place (the ones with a number are stretched to it), for a window that prepares them.</summary>
    public static IEnumerable<string> Symbols => Grades.Concat(PetGrades).Where(s => s != null).Concat(Marks.Concat(Covers).Concat(Signs).Select(m => m.Symbol))
        .Concat(new[] { "export_slot_rank_unlimited", "export_icon_enchant", "export_icon_unlimited", "export_slot_itemcount", "export_icon_item_season",
            "export_slot_ugc_clothes", "export_slot_ugc_build", "export_slot_ugc_ridee", "export_slot_search_on", "export_slot_pet_skin_frame" });

    /// <summary>Reads the slot's members; false = the slot is empty and shows its ground only.</summary>
    public void Read(List<(string Name, object Value)> members)
    {
        Clear();
        if (members == null || members.Count == 0) return;
        Empty = false;
        int grade = Int(members, "itemGrade"), pet = Int(members, "itemPetRank");
        if (Find(members, "gradeBG", out var ground) && !On(ground)) grade = 0;
        int unlimited = Int(members, "unlimited"), enchant = Int(members, "enchant");
        if (unlimited > 0) Under.Add(new("export_slot_rank_unlimited", 0, 0));   // in place of the grade's frame
        else if (grade > 1 && grade < Grades.Length) Under.Add(new(Grades[grade], 0, 0));
        Icon = Find(members, "iconPath", out var icon) ? icon as string : null;
        Glow = !On(members, "dropShadowDisable") && Find(members, "itemColor", out var colour) && colour is not (null or string) ? Convert.ToUInt32(colour) & 0xffffff : null;
        NoDrag = On(members, "disableDrag");
        if (On(members, "itemPetSkin")) (IconAt, IconSize) = (11, 38);
        else if (pet > 0) (IconAt, IconSize) = (2, 56);

        switch (Int(members, "ugctag"))
        {
            case 1: Over.Add(new("export_slot_ugc_clothes", 0, 0)); break;
            case 2: Over.Add(new("export_slot_ugc_build", 0, 0)); break;
            case 3: Over.Add(new("export_slot_ugc_ridee", 0, 0)); break;
        }
        Add(members, Marks);
        if (enchant > 0) Over.Add(Badge("export_icon_enchant", "+", enchant));
        if (unlimited > 0) Over.Add(Badge("export_icon_unlimited", "*", unlimited));
        if (Find(members, "itemCount", out var c) && Convert.ToString(c, System.Globalization.CultureInfo.InvariantCulture) is { Length: > 0 } count && count != "0") Over.Add(new("export_slot_itemcount", 0, 39, 1, count));
        if (Text(members, "itemSeason") is { Length: > 0 } season) Over.Add(new("export_icon_item_season", 0, 44, 1, season));
        AddLast(members, Covers);
        if (On(members, "updateIconSearchOn")) Over.Add(new("export_slot_search_on", 0, 0));
        if (pet > 0 && pet < PetGrades.Length) Over.Add(new(PetGrades[pet], 0, 0));
        if (On(members, "itemPetSkin")) Over.Add(new("export_slot_pet_skin_frame", 0, 0, NeedsIcon: true));
        AddLast(members, Signs);

        if (Find(members, "remainTime", out var remain) && Find(members, "totalTime", out var total))
        {
            Remain = (float)Convert.ToDouble(remain); Total = (float)Convert.ToDouble(total);
            Sec = Text(members, "cooldownSecStr") ?? ""; Min = Text(members, "cooldownMinStr") ?? "";
            Hour = Text(members, "cooldownHourStr") ?? ""; Day = Text(members, "cooldownDayStr") ?? "";
        }
    }

    // the badge widens with the digits, its text keeps its own width
    static BagSlotLayer Badge(string symbol, string sign, int level) => level < 10
        ? new(symbol, 0, 44, 0.909, sign + level, 2, 1)
        : new(symbol, 0, 44, 1.227, sign + level, 2, 1);

    void Add(List<(string, object)> members, (string Member, string Symbol, double X, double Y)[] table)
    {
        foreach (var (member, symbol, x, y) in table)
            if (On(members, member) && !(member == "itemSkin" && On(members, "itemCash")))   // the cash mark stands in the skin mark's place
                Over.Add(new(symbol, x, y));
    }

    void AddLast(List<(string, object)> members, (string Member, string Symbol, double X, double Y)[] table)
    {
        for (int i = table.Length - 1; i >= 0; i--)
            if (On(members, table[i].Member)) { Over.Add(new(table[i].Symbol, table[i].X, table[i].Y)); return; }
    }

    // the last set of a member counts, as it does on the slot object
    internal static bool Find(List<(string Name, object Value)> members, string name, out object value)
    {
        for (int i = members.Count - 1; i >= 0; i--) if (members[i].Name == name) { value = members[i].Value; return true; }
        value = null;
        return false;
    }

    internal static bool On(object v) => v switch { null => false, bool b => b, string s => s.Length > 0, _ => Convert.ToDouble(v) != 0 };
    internal static bool On(List<(string, object)> members, string name) => Find(members, name, out var v) && On(v);
    internal static int Int(List<(string, object)> members, string name) => Find(members, name, out var v) && v is not (null or string) ? Convert.ToInt32(v) : 0;
    internal static string Text(List<(string, object)> members, string name) => Find(members, name, out var v) ? v as string : null;

    /// <summary>The cooldown's text: whole seconds, tenths under one second (a bare 0 at the last), else whole minutes, hours or days.</summary>
    public string CooldownText(float remain) => remain switch
    {
        <= 0 => "",
        < 1 => (Math.Floor(remain * 10) / 10).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture),
        < 60 => (int)remain + Sec,
        < 3600 => (int)(remain / 60) + Min,
        < 86400 => (int)(remain / 3600) + Hour,
        _ => (int)(remain / 86400) + Day,
    };
}
