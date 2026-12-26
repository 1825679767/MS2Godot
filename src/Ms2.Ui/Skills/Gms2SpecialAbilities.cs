using System.Globalization;
using System.Xml.Linq;

namespace Ms2.Ui.Skills;

/// <summary>
/// The special abilities of a GMS2 additionaleffect/&lt;id&gt;.xml level as the KMS &lt;SpecialAbility&gt;&lt;v type value/&gt; list
/// (see <see cref="AdditionalLevelData.SpecialAbilities"/>), and the special ability rows of a pack without
/// table/specialAbilityStringTable.xml (the GMS2 data has none).
/// INFERRED: the rule below is read from the KMS2_DEV data, which has both forms (additional/
/// and additionaleffect/). Built over its levels that are in both, the rule gives the KMS list exactly for 13,642 of 13,963 (feature-enabled); the
/// rest differ in their values or in which abilities they have (a retuned skill), not in a name or a scale.
/// <list type="bullet">
/// <item>StatusProperty/Stat and StatusProperty/SpecialAbility: one attribute per ability. "&lt;name&gt;value" is the ability of
/// that name (a flat one, valueType 1) at the value; "&lt;name&gt;rate" is a rate one (valueType 2) at the value times 1000, the
/// per-mille int the KMS list has. A Stat rate is "&lt;name&gt;Rate" when the table has it (msprate: mspRate), else the name
/// itself (penrate: pen). The names match case-insensitively and without underscores (sp_invrate: spInvRate).</item>
/// <item>The weapon attack rate is split in two (wapminrate, wapmaxrate) where the KMS list has one wapRate; the min one is
/// taken (in the GMS2 data 3 of 314 levels have them differ).</item>
/// <item>OffensiveProperty / DefensiveProperty papDamageR and mapDamageR are offensive_ / defensive_ physicaldamage and
/// magicaldamage (times 1000); DefensiveProperty papDamageV and mapDamageV (both the same in the data) are defensive_damageV.</item>
/// </list>
/// STILL-OPEN: the flat uses of two rate abilities (sp_invvalue, penvalue) are dropped.
/// </summary>
public static class Gms2SpecialAbilities
{
    /// <summary>The last special ability number of the global client: its table has the numbers 0-0xb3 (LoadSpecialAbilities
    /// @gms 0x140470190), and a name it does not know gives 0xb4 (@gms 0x1404764c0).</summary>
    public const int LastId = 0xb3;

    /// <summary>
    /// The special abilities of a pack without table/specialAbilityStringTable.xml (option name, valueType; index + 1 is the id).
    /// Rows 1-<see cref="LastId"/> are the global client's numbers, which it has in code (LoadSpecialAbilities @gms 0x140470190):
    /// what an item option, a worn item or a packet means by a number. The client has no kind per ability (an option holds a rate
    /// or a value itself), so the valueType is the one the data uses the name with, or the KMS row's.
    /// A row without a name is a number whose name no file of either data set uses (5, 6, 10, 0x28-0x2f, 0x32-0x35, 0x77-0x80,
    /// 0x98-0x9b) or that has no option name in the client either (0x3e, 0x3f, 0x4c); an option of such a number still shows its
    /// text (<see cref="LegacyNameKeys"/>).
    /// The rows after <see cref="LastId"/> are not numbers of the client: they are the abilities <see cref="FromLevel"/> makes of
    /// the attributes the global client keeps as stats of an effect. No item option may resolve to them.
    /// </summary>
    public static readonly (string Option, int ValueType)[] DefaultRows = [.. DefaultRows1(), .. DefaultRows2()];

    // DefaultRows in 2 parts: one method with all of it has a stack frame Mono on ARM64 may not handle (docs/stack-frames.md)
    static (string Option, int ValueType)[] DefaultRows1() => new (string Option, int ValueType)[]
    {
        ("seg", 2), ("smd", 2), ("sss", 2), ("dashDistance", 1), ("", 0), ("", 0), ("finalAdditionalDamage", 2), ("cri", 2),
        ("sgi", 2), ("", 0), ("sgi_elite", 2), ("sgi_boss", 2), ("killHPRestore", 1), ("killSPRestore", 1),
        ("killEPRestore", 1), ("heal", 2), ("receivedhealincrease", 2), ("iceDamage", 2), ("fireDamage", 2), ("darkDamage", 2),
        ("lightDamage", 2), ("poisonDamage", 2), ("thunderDamage", 2), ("nddincrease", 2), ("lddincrease", 2), ("parpen", 2),
        ("marpen", 2), ("icedamagereduce", 2), ("firedamagereduce", 2), ("darkdamagereduce", 2), ("lightdamagereduce", 2),
        ("poisondamagereduce", 2), ("thunderdamagereduce", 2), ("stunReduce", 2), ("skillCooldown", 2), ("conditionReduce", 2),
        ("nearDistanceDamageReduce", 2), ("longDistanceDamageReduce", 2), ("KnockBackReduce", 1), ("", 0),
        ("", 0), ("", 0), ("", 0), ("", 0), ("", 0),
        ("", 0), ("", 0), ("npcKillDropItemIncRate", 2), ("seg_questReward", 2), ("", 0), ("", 0), ("", 0),
        ("", 0), ("pvpdamageincrease", 1), ("pvpdamagereduce", 1), ("improveguildexp", 2), ("improveguildcoin", 2),
        ("improvemassiveeventbexpball", 2), ("seg_fishingReward", 2), ("seg_arcadeReward", 2), ("seg_playinstrumentReward", 2),
        ("", 0), ("", 0), ("reduce_meso_trade_fee", 2), ("reduce_enchant_matrial_fee", 2), ("reduce_merat_revival_fee", 2),
        ("improve_mining_reward_item", 2), ("improve_breeding_reward_item", 2), ("improve_blacksmithing_reward_mastery", 2),
        ("improve_engraving_reward_mastery", 2), ("improve_gathering_reward_item", 2), ("improve_farming_reward_item", 2),
        ("improve_alchemist_reward_mastery", 2), ("improve_cooking_reward_mastery", 2), ("improve_acquire_gathering_exp", 2),
        ("", 0), ("skill_levelup_tier_1", 1), ("skill_levelup_tier_2", 1), ("skill_levelup_tier_3", 1),
        ("skill_levelup_tier_4", 1), ("skill_levelup_tier_5", 1), ("skill_levelup_tier_6", 1), ("skill_levelup_tier_7", 1),
        ("skill_levelup_tier_8", 1), ("skill_levelup_tier_9", 1), ("skill_levelup_tier_10", 1), ("skill_levelup_tier_11", 1),
        ("skill_levelup_tier_12", 1), ("skill_levelup_tier_13", 1), ("skill_levelup_tier_14", 1),
        ("improve_massive_ox_exp", 2), ("improve_massive_trapmaster_exp", 2), ("improve_massive_finalsurvival_exp", 2),
        ("improve_massive_crazyrunner_exp", 2), ("improve_massive_escape_exp", 2), ("improve_massive_springbeach_exp", 2),
        ("improve_massive_dancedance_exp", 2), ("improve_massive_ox_msp", 1), ("improve_massive_trapmaster_msp", 1),
        ("improve_massive_finalsurvival_msp", 1), ("improve_massive_crazyrunner_msp", 1), ("improve_massive_escape_msp", 1),
        ("improve_massive_springbeach_msp", 1), ("improve_massive_dancedance_msp", 1), ("npc_hit_reward_sp_ball", 2),
        ("npc_hit_reward_ep_ball", 2), ("improve_honor_token", 2), ("improve_pvp_exp", 2), ("improve_darkstream_damage", 2),
        ("reduce_darkstream_recive_damage", 2), ("improve_darkstream_evp", 2), ("fishing_double_mastery", 2),
        ("playinstrument_double_mastery", 2), ("complete_fieldmission_msp", 1), ("improve_glide_vertical_velocity", 2),
    };
    static (string Option, int ValueType)[] DefaultRows2() => new (string Option, int ValueType)[]
    {
        ("additionaleffect_95000018", 1), ("additionaleffect_95000012", 1), ("additionaleffect_95000014", 1), ("", 0), ("", 0),
        ("", 0), ("", 0), ("", 0), ("", 0), ("", 0), ("", 0), ("", 0), ("", 0), ("reduce_recovery_ep_inv", 2),
        ("improve_stat_wap_u", 2), ("mining_double_reward", 2), ("breeding_double_reward", 2), ("gathering_double_reward", 2),
        ("farming_double_reward", 2), ("blacksmithing_double_reward", 2), ("engraving_double_reward", 2),
        ("alchemist_double_reward", 2), ("cooking_double_reward", 2), ("mining_double_mastery", 2),
        ("breeding_double_mastery", 2), ("gathering_double_mastery", 2), ("farming_double_mastery", 2),
        ("blacksmithing_double_mastery", 2), ("engraving_double_mastery", 2), ("alchemist_double_mastery", 2),
        ("cooking_double_mastery", 2), ("improve_chaosraid_wap", 2), ("improve_chaosraid_asp", 1),
        ("improve_chaosraid_atp", 1), ("improve_chaosraid_hp", 1), ("improve_recovery_ball", 2), ("", 0), ("", 0), ("", 0),
        ("", 0), ("improve_pettrap_reward", 1), ("mining_multiaction", 2), ("breeding_multiaction", 2),
        ("gathering_multiaction", 2), ("farming_multiaction", 2), ("improve_massive_sh_crazyrunner_exp", 2),
        ("improve_massive_sh_crazyrunner_msp", 1), ("reduce_damage_by_targetmaxhp", 2), ("reduce_meso_revival_fee", 2),
        ("improve_riding_run_speed", 2), ("improve_dungeon_reward_meso", 2), ("improve_shop_buying_meso", 2),
        ("improve_itembox_reward_meso", 2), ("reduce_remakeoption_fee", 2), ("reduce_airtaxi_fee", 2),
        ("improve_socket_unlock_probability", 1), ("reduce_gemstone_upgrade_fee", 2), ("reduce_pet_remakeoption_fee", 2),
        ("improve_riding_speed", 2), ("improve_survival_kill_exp", 2), ("improve_survival_time_exp", 2),
        ("offensive_physicaldamage", 2), ("offensive_magicaldamage", 2), ("reduce_gameitem_socket_unlock_fee", 2),
        // past the client's numbers: the effect abilities of FromLevel
        ("hp", 1), ("hp_rgp", 1), ("sp", 1), ("sp_rgp", 1), ("ep", 1), ("ep_inv", 1), ("asp", 1), ("msp", 1), ("atp", 1),
        ("evp", 1), ("cap", 1), ("cad", 1), ("car", 1), ("ndd", 1), ("abp", 2), ("pap", 1), ("map", 1), ("par", 1), ("mar", 1),
        ("pen", 2), ("rmsp", 1), ("bap", 1), ("cap_ignore_limit", 1), ("cad_ignore_limit", 1), ("aevp", 2),
        ("cap_ignore_limit_extra", 2), ("reduce_do_heal_hp", 2), ("finalAttackPower", 2), ("wapRate", 2), ("atpToBap", 2),
        ("strRate", 2), ("dexRate", 2), ("intRate", 2), ("lukRate", 2), ("hpRate", 2), ("hpInvRate", 2), ("spRate", 2),
        ("spInvRate", 2), ("epRate", 2), ("epInvRate", 2), ("aspRate", 2), ("mspRate", 2), ("strToInt", 2), ("rmspRate", 2),
        ("atpRate", 2), ("evpRate", 2), ("capRate", 2), ("carRate", 2), ("nddRate", 2), ("jmpRate", 2), ("papRate", 2),
        ("mapRate", 2), ("parRate", 2), ("marRate", 2), ("str", 1), ("dex", 1), ("int", 1), ("luk", 1),
        ("defensive_damageV", 1), ("defensive_physicaldamage", 2), ("defensive_magicaldamage", 2),
    };

    /// <summary>
    /// The common string of an ability's name: s_item_opt_sa_&lt;stem&gt;, with _r and _v for its rate and value texts, as the
    /// global client picks it by number (GetSATypeName @gms 0x140630e10, itemsocketsystemutil.cpp). A number that is not here has
    /// no text.
    /// </summary>
    public static readonly (int Id, string Stem)[] LegacyNameKeys = [.. LegacyNameKeys1(), .. LegacyNameKeys2()];

    // LegacyNameKeys in 2 parts: one method with all of it has a stack frame Mono on ARM64 may not handle (docs/stack-frames.md)
    static (int Id, string Stem)[] LegacyNameKeys1() => new (int Id, string Stem)[]
    {
        (1, "improve_acquire_exp"), (2, "improve_acquire_meso"), (3, "improve_speed_swim"), (4, "improve_speed_dash"),
        (5, "improve_acquire_potion"), (6, "improve_acquire_equipment"), (7, "improve_damage_final"),
        (8, "improve_damage_critical"), (9, "improve_damage_normalNpc"), (10, "improve_damage_leaderNpc"),
        (11, "improve_damage_namedNpc"), (12, "improve_damage_bossNpc"), (13, "improve_recovery_hp_dokill"),
        (14, "improve_recovery_sp_dokill"), (15, "improve_recovery_ep_dokill"), (16, "improve_recovery_regen_doheal"),
        (17, "improve_recovery_regen_receiveheal"), (18, "improve_elements_ice"), (19, "improve_elements_fire"),
        (20, "improve_elements_dark"), (21, "improve_elements_light"), (22, "improve_elements_poison"),
        (23, "improve_elements_thunder"), (24, "improve_damage_nearrange"), (25, "improve_damage_longrange"),
        (26, "improve_piercing_par"), (27, "improve_piercing_mar"), (28, "reduce_elements_ice"), (29, "reduce_elements_fire"),
        (30, "reduce_elements_dark"), (31, "reduce_elements_light"), (32, "reduce_elements_poison"),
        (33, "reduce_elements_thunder"), (34, "reduce_time_stun"), (35, "reduce_time_cooldown"), (36, "reduce_time_condition"),
        (37, "reduce_damage_nearrange"), (38, "reduce_damage_longrange"), (39, "reduce_distance_knockBack"),
        (40, "probability_stun_nearrange"), (41, "probability_stun_longrange"), (42, "probability_knockback_nearrange"),
        (43, "probability_knockback_longrange"), (44, "probability_cannotmove_nearrange"),
        (45, "probability_cannotmove_longrange"), (46, "probability_splashdamage_nearrange"),
        (47, "probability_splashdamage_longrange"), (48, "improve_npckill_dropitem_incrate"),
        (49, "improve_acquire_questreward_exp"), (50, "improve_acquire_questreward_meso"), (54, "improve_damage_pvp"),
        (55, "reduce_damage_pvp"), (56, "improve_guild_exp"), (57, "improve_guild_coin"),
        (58, "improve_massive_event_expball"), (59, "improve_acquire_fishing_exp"), (60, "improve_acquire_arcade_exp"),
        (61, "improve_acquire_playinstrument_exp"), (62, "improve_maid_mood"), (63, "reduce_maid_recipe"), (64, "reduce_meso_trade_fee"), (65, "reduce_enchant_material_fee"),
        (66, "reduce_merat_revival_fee"), (67, "improve_mining_reward_item"), (68, "improve_breeding_reward_item"),
        (69, "improve_blacksmithing_reward_mastery"), (70, "improve_engraving_reward_mastery"),
        (71, "improve_gathering_reward_item"), (72, "improve_farming_reward_item"), (73, "improve_alchemist_reward_mastery"),
        (74, "improve_cooking_reward_mastery"), (75, "improve_acquire_gathering_exp"),
        (76, "improve_acquire_manufacturing_exp"), (77, "skill_levelup_tier_1"),
        (78, "skill_levelup_tier_2"), (79, "skill_levelup_tier_3"), (80, "skill_levelup_tier_4"), (81, "skill_levelup_tier_5"),
        (82, "skill_levelup_tier_6"), (83, "skill_levelup_tier_7"), (84, "skill_levelup_tier_8"), (85, "skill_levelup_tier_9"),
        (86, "skill_levelup_tier_10"), (87, "skill_levelup_tier_11"), (88, "skill_levelup_tier_12"),
        (89, "skill_levelup_tier_13"), (90, "skill_levelup_tier_14"), (91, "improve_massive_ox_exp"),
    };
    static (int Id, string Stem)[] LegacyNameKeys2() => new (int Id, string Stem)[]
    {
        (92, "improve_massive_trapmaster_exp"), (93, "improve_massive_finalsurvival_exp"),
        (94, "improve_massive_crazyrunner_exp"), (95, "improve_massive_escape_exp"), (96, "improve_massive_springbeach_exp"),
        (97, "improve_massive_dancedance_exp"), (98, "improve_massive_ox_msp"), (99, "improve_massive_trapmaster_msp"),
        (100, "improve_massive_finalsurvival_msp"), (101, "improve_massive_crazyrunner_msp"),
        (102, "improve_massive_escape_msp"), (103, "improve_massive_springbeach_msp"), (104, "improve_massive_dancedance_msp"),
        (105, "npc_hit_reward_sp_ball"), (106, "npc_hit_reward_ep_ball"), (107, "improve_honor_token"),
        (108, "improve_pvp_exp"), (109, "improve_darkstream_damage"), (110, "reduce_darkstream_recive_damage"),
        (111, "improve_darkstream_evp"), (112, "fishing_double_mastery"), (113, "playinstrument_double_mastery"),
        (114, "complete_fieldmission_msp"), (115, "improve_glide_vertical_velocity"), (116, "additionaleffect_95000018"),
        (117, "additionaleffect_95000012"), (118, "additionaleffect_95000014"), (119, "additionaleffect_95000020"),
        (120, "additionaleffect_95000021"), (121, "additionaleffect_95000022"), (122, "additionaleffect_95000023"),
        (123, "additionaleffect_95000024"), (124, "additionaleffect_95000025"), (125, "additionaleffect_95000026"),
        (126, "additionaleffect_95000027"), (127, "additionaleffect_95000028"), (128, "additionaleffect_95000029"),
        (129, "reduce_recovery_ep_inv"), (130, "improve_stat_wap_u"), (131, "mining_double_reward"),
        (132, "breeding_double_reward"), (133, "gathering_double_reward"), (134, "farming_double_reward"),
        (135, "blacksmithing_double_reward"), (136, "engraving_double_reward"), (137, "alchemist_double_reward"),
        (138, "cooking_double_reward"), (139, "mining_double_mastery"), (140, "breeding_double_mastery"),
        (141, "gathering_double_mastery"), (142, "farming_double_mastery"), (143, "blacksmithing_double_mastery"),
        (144, "engraving_double_mastery"), (145, "alchemist_double_mastery"), (146, "cooking_double_mastery"),
        (147, "improve_chaosraid_wap"), (148, "improve_chaosraid_asp"), (149, "improve_chaosraid_atp"),
        (150, "improve_chaosraid_hp"), (151, "improve_recovery_ball"), (152, "improve_fieldboss_kill_exp"),
        (153, "improve_fieldboss_kill_drop"), (154, "reduce_fieldboss_recive_damage"), (155, "additionaleffect_95000016"),
        (156, "improve_pettrap_reward"), (157, "ming_multiaction"), (158, "breeding_multiaction"),
        (159, "gathering_multiaction"), (160, "farming_multiaction"), (161, "improve_massive_sh_crazyrunner_exp"),
        (162, "improve_massive_sh_crazyrunner_msp"), (163, "reduce_damage_by_targetmaxhp"), (164, "reduce_meso_revival_fee"),
        (165, "improve_riding_run_speed"), (166, "improve_dungeon_reward_meso"), (167, "improve_shop_buying_meso"),
        (168, "improve_itembox_reward_meso"), (169, "reduce_remakeoption_fee"), (170, "reduce_airtaxi_fee"),
        (171, "improve_socket_unlock_probability"), (172, "reduce_gemstone_upgrade_fee"), (173, "reduce_pet_remakeoption_fee"),
        (174, "improve_riding_speed"), (179, "reduce_gameitem_socket_unlock_fee"),
    };

    /// <summary>The names of <see cref="LegacyNameKeys"/> from a pack's common strings (a missing or empty one left out).</summary>
    public static Dictionary<int, string> LegacyNames(IReadOnlyDictionary<string, string> common)
    {
        var d = new Dictionary<int, string>();
        foreach (var (id, stem) in LegacyNameKeys)
            if (common.TryGetValue("s_item_opt_sa_" + stem, out var n) && !string.IsNullOrEmpty(n)) d[id] = n;
        return d;
    }

    /// <summary>
    /// The value format texts of the <see cref="LegacyNameKeys"/> abilities, filed under the valueStringID the table would give
    /// (1000 + id, as every row of the KMS tables has): s_item_opt_sa_&lt;stem&gt;_r for a rate ability (valueType 2) and
    /// s_item_opt_sa_&lt;stem&gt;_v for a flat one; a missing or empty text, or an id that already has one, is left alone.
    /// The GMS2 common strings have both texts for every
    /// stem, and the _r ones format a one-decimal float (136 of 154 "{0:0.1f}%", the rest "{0}" or none), what the tooltip passes
    /// a rate (the value / 10), while the _v ones format an int ("{0:d}" or "{0}"), the flat value; the KMS value texts
    /// use the same "{0:0.1f}%" for their rate rows and "{0:d}" for the flat ones.
    /// Both texts are also filed under the id with _r and _v: a GMS2 item option shows the one of what it holds, a rate or a
    /// value (GMS2_64's FUN_140631830), whatever the ability's kind (ItemOptionTables.SpecialRateText and SpecialFlatText).
    /// </summary>
    public static void LegacyValueTexts(IReadOnlyDictionary<string, string> common, Dictionary<string, string> valueNames)
    {
        foreach (var (id, stem) in LegacyNameKeys)
        {
            if ((uint)(id - 1) >= (uint)DefaultRows.Length) continue;
            string row = (1000 + id).ToString(CultureInfo.InvariantCulture);
            foreach (string kind in new[] { "_r", "_v" })
            {
                if (!common.TryGetValue("s_item_opt_sa_" + stem + kind, out var v) || string.IsNullOrEmpty(v)) continue;
                valueNames.TryAdd(row + kind, v);
                if (kind == (DefaultRows[id - 1].ValueType == 2 ? "_r" : "_v")) valueNames.TryAdd(row, v);
            }
        }
    }

    /// <summary><see cref="DefaultRows"/> as the table's &lt;ms2&gt;&lt;key id option valueType valueStringID/&gt; document
    /// (valueStringID 1000 + id, as every KMS row has; <see cref="LegacyValueTexts"/> files the texts under it).</summary>
    public static XDocument DefaultTable() => new(new XElement("ms2", DefaultRows.Select((r, i) => new XElement("key",
        new XAttribute("id", i + 1), new XAttribute("option", r.Option), new XAttribute("valueType", r.ValueType),
        new XAttribute("valueStringID", 1000 + i + 1)))));

    static Dictionary<string, (string Option, int ValueType)> byKey;
    static string Key(string name) => name.Replace("_", "", StringComparison.Ordinal).ToLowerInvariant();

    static string Option(string name, int valueType)
    {
        if (byKey == null)
        {
            var d = new Dictionary<string, (string, int)>(StringComparer.Ordinal);
            foreach (var r in DefaultRows) d.TryAdd(Key(r.Option), r);
            byKey = d;
        }
        return byKey.TryGetValue(Key(name), out var r2) && r2.ValueType == valueType ? r2.Option : null;
    }

    static double Num(XElement e, string name) =>
        double.TryParse((string)e?.Attribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0;

    /// <summary>The level's abilities as a &lt;SpecialAbility&gt; of &lt;v type value/&gt;, null when it has none.</summary>
    public static XElement FromLevel(XElement level)
    {
        var list = new List<(string Type, int Value)>();
        void Add(string type, double value)
        {
            if (type == null || value == 0) return;
            int i = list.FindIndex(v => v.Type == type);
            if (i >= 0) list[i] = (type, (int)Math.Round(value)); else list.Add((type, (int)Math.Round(value)));
        }
        var status = level.Element("StatusProperty");
        foreach (var group in new[] { "Stat", "SpecialAbility" })
            foreach (var a in status?.Element(group)?.Attributes() ?? Enumerable.Empty<XAttribute>())
            {
                string n = a.Name.LocalName;
                double v = Num(a.Parent, n);
                if (v == 0) continue;
                if (n is "wapminrate" or "wapmaxrate")
                {
                    if (n == "wapminrate") Add("wapRate", v * 1000);
                }
                else if (n.EndsWith("value", StringComparison.Ordinal)) Add(Option(n[..^5], 1), v);
                else if (n.EndsWith("rate", StringComparison.Ordinal))
                {
                    string b = n[..^4];
                    Add((group == "Stat" ? Option(b + "rate", 2) : null) ?? Option(b, 2), v * 1000);
                }
            }
        var off = level.Element("OffensiveProperty");
        Add("offensive_physicaldamage", Num(off, "papDamageR") * 1000);
        Add("offensive_magicaldamage", Num(off, "mapDamageR") * 1000);
        var def = level.Element("DefensiveProperty");
        Add("defensive_physicaldamage", Num(def, "papDamageR") * 1000);
        Add("defensive_magicaldamage", Num(def, "mapDamageR") * 1000);
        Add("defensive_damageV", Num(def, "papDamageV") != 0 ? Num(def, "papDamageV") : Num(def, "mapDamageV"));
        return list.Count == 0 ? null
            : new XElement("SpecialAbility", list.Select(v => new XElement("v", new XAttribute("type", v.Type),
                new XAttribute("value", v.Value.ToString(CultureInfo.InvariantCulture)))));
    }
}
