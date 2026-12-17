using System;
using System.Collections.Generic;
using Ms2.Formats.Options;
using Ms2.Formats.World;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIDamageText's names and texts: what FUN_141911e90 (@0x141911e90), FUN_141912b20 (@0x141912b20) and FUN_141913060
/// (@0x141913060) put in the object they pass to the movie's damageText / itemIcon.
/// </summary>
public static class DamageTextNames
{
    public const string User = "User", Monster = "Monster", Normal = "Normal", Critical = "Critical", Recover = "Recover";
    public const string Exp = "Exp", Meso = "Meso", Item = "Item", Miss = "Miss", Block = "Block";

    /// <summary>IsDamageGrade (@0x1419144f0): grades 0 to 3 (the recover grades are <see cref="DamageNumbers.IsRecover"/>).</summary>
    public static bool IsDamageGrade(int grade) => grade is >= 0 and <= 3;

    /// <summary>bGem's grade and target part (uidamagetext.cpp:354): FUN_141914530 (:809, grades 5 / 6 / 7) is 0 and the
    /// target is not the own PC; the caster being a PC is the caller's (a gem only a PC wears).</summary>
    public static bool GemShows(int grade, bool targetMe) => grade is not (5 or 6 or 7) && !targetMe;

    /// <summary>GetGradeName (@0x141914570): 0, 2, 3 Normal; 1 Critical; 5, 6, 7 Recover; else empty.</summary>
    public static string GradeName(int grade) => grade switch
    {
        0 or 2 or 3 => Normal,
        1 => Critical,
        5 or 6 or 7 => Recover,
        _ => "",
    };

    /// <summary>GetDamageValueText (@0x141914660): 0 and 1 the number, 5 "+" and the number, 2 Miss, 3 Block, else empty
    /// (the recover grades 6 and 7 show no number).</summary>
    public static string ValueText(long value, int grade) => grade switch
    {
        0 or 1 => value.ToString(System.Globalization.CultureInfo.InvariantCulture),
        5 => "+" + value.ToString(System.Globalization.CultureInfo.InvariantCulture),
        2 => Miss,
        3 => Block,
        _ => "",
    };

    /// <summary>
    /// <see cref="ValueText"/> written into <paramref name="dst"/> (at least 30 chars), with no string made per hit: the
    /// length, 0 for an empty text. When <paramref name="format"/> is <see cref="DamageNumberFormat.Original"/>, matches
    /// <c>GetDamageValueText</c> (@0x141914660) verbatim; <see cref="DamageNumberFormat.Grouped"/> inserts triad commas
    /// and <see cref="DamageNumberFormat.Compact"/> formats 10,000+ with K/M/B/T suffixes.
    /// </summary>
    public static int ValueChars(long value, int grade, Span<char> dst, DamageNumberFormat format = DamageNumberFormat.Original)
    {
        switch (grade)
        {
            case 0 or 1: return CombatNumberOptions.FormatDamageChars(value, format, dst);
            case 5: dst[0] = '+'; return 1 + CombatNumberOptions.FormatDamageChars(value, format, dst[1..]);
            case 2: Miss.AsSpan().CopyTo(dst); return Miss.Length;
            case 3: Block.AsSpan().CopyTo(dst); return Block.Length;
            default: return 0;
        }
    }

    /// <summary>
    /// Optional gentle horizontal fan offset (stage px) for rapid hits when Experimental <c>damage_number_spread</c> is
    /// enabled (0 when disabled, matching the original client's zero horizontal offset at uidamagetext.cpp:1290).
    /// Keyed deterministically by <paramref name="index"/> so a placed number never jitters between frames.
    /// </summary>
    public static float HorizontalSpread(int index, int grade, int type, int scaleStep, bool enabled)
    {
        if (!enabled || type != 0) return 0f;
        float baseOffset = (index & 3) switch
        {
            0 => grade == 1 ? -22f : -18f,
            1 => grade == 1 ? 22f : 18f,
            2 => grade == 1 ? -12f : -10f,
            _ => grade == 1 ? 12f : 10f,
        };
        return scaleStep > 100 ? baseOffset * (scaleStep / 100f) : baseOffset;
    }

    /// <summary>What <see cref="DamageLook.For"/> reads of a value (only DamageTextCommon.isNumber): Miss, Block, else "".</summary>
    public static string ValueKind(int grade) => grade switch { 2 => Miss, 3 => Block, _ => "" };

    /// <summary><see cref="GainValueText"/> written into <paramref name="dst"/> (at least 12 chars): the length.</summary>
    public static int GainValueChars(int value, int type, Span<char> dst)
    {
        switch (type)
        {
            case 0 or 1: return Digits(value, dst);
            case 2: dst[0] = '+'; return 1 + Digits(value, dst[1..]);
            default: return 0;
        }
    }

    static int Digits(long v, Span<char> dst) => v.TryFormat(dst, out int n, default, System.Globalization.CultureInfo.InvariantCulture) ? n : 0;

    /// <summary>GetTargetKind (@0x1419142a0): 0 for a PC (class 0x6200004, 0x6200003 or 0x6200011), else 1.</summary>
    public static int TargetKind(bool pc) => pc ? 0 : 1;

    /// <summary>GetTargetKindName (@0x1419143c0): a PC is User when <paramref name="user"/>, else Monster; kind 1 Monster.</summary>
    public static string TargetKindName(int kind, bool user) => kind switch
    {
        0 => user ? User : Monster,
        1 => Monster,
        _ => "",
    };

    /// <summary>
    /// A hit's bUser (UIDamageText::FUN_141911e90, uidamagetext.cpp:356-373), the <see cref="TargetKindName"/> flag: User when
    /// the target is the own PC; else, for a PC caster, User when the target is not hostile to it
    /// (pTarget->vfunc_122(pCaster) == 0, <paramref name="hostile"/>) and the caster's forceApplyTarget
    /// (AdditionalCliList::GetForceApplyTarget, additionalcli_2.cpp:593) has no bit 2 — unless observer mode
    /// (<paramref name="observer"/>, m_bObserver) is on and the PC caster's character id matches
    /// <paramref name="observedId"/> (m_nObservedId, uidamagetext.cpp:367-372), which forces User; any other caster gives User.
    /// </summary>
    public static bool TargetUser(bool targetMe, bool casterPc, bool hostile, int casterForceApplyTarget,
        bool observer = false, long observedId = 0, long casterCharacterId = 0)
    {
        if (targetMe) return true;
        if (!casterPc) return true;
        bool user = !hostile && (casterForceApplyTarget & 2) == 0;
        if (observer && observedId != 0 && casterCharacterId == observedId) user = true;
        return user;
    }

    /// <summary>
    /// UIDamageText::IsWithinShowDistance (@0x1419141a0, uidamagetext.cpp:715-731) for a PCBase target: observer mode
    /// (<paramref name="observer"/>, m_bObserver) always returns true (:720-721); otherwise the target must be the local
    /// player or within <paramref name="showDistance"/> (DamageDistance).
    /// </summary>
    public static bool WithinShowDistance(bool observer, bool targetMe, float distance, float showDistance) =>
        observer || targetMe || distance <= showDistance;

    /// <summary>
    /// UIDamageText::FUN_141911e90's diffScale / diffAlpha (uidamagetext.cpp:386-398): skipped while observer mode
    /// (<paramref name="observer"/>, m_bObserver) is active, or for the player's own damage or own pet; otherwise
    /// OtherDamageForm bit 1 scales by <paramref name="otherScale"/> and bit 2 sets alpha to <paramref name="otherAlpha"/>.
    /// </summary>
    public static (float Scale, float Alpha) OtherDamageStyle(bool mine, bool mySummon, bool observer, int otherForm,
        float baseScale, float otherScale, float otherAlpha)
    {
        if (observer || mine || mySummon) return (baseScale, -1f);
        float scale = (otherForm & 1) != 0 ? baseScale * otherScale : baseScale;
        float alpha = (otherForm & 2) != 0 ? otherAlpha : -1f;
        return (scale, alpha);
    }

    /// <summary>FUN_141914890 (@0x141914890): the value of a gain, type 0 exp and 1 meso the number, 2 item "+" and the count.</summary>
    public static string GainValueText(int value, int type) => type switch
    {
        0 or 1 => value.ToString(System.Globalization.CultureInfo.InvariantCulture),
        2 => "+" + value.ToString(System.Globalization.CultureInfo.InvariantCulture),
        _ => "",
    };

    /// <summary>FUN_1419149d0 (@0x1419149d0): the grade of a gain, 0 Exp, 1 Meso, 2 Item.</summary>
    public static string GainGradeName(int type) => type switch
    {
        0 => Exp,
        1 => Meso,
        2 => Item,
        _ => "",
    };

    /// <summary>FUN_141912b20's show test: an item always, a meso when DisplayGetMeso, exp when DisplayGetExp.</summary>
    public static bool GainShows(int type, bool displayMeso, bool displayExp) => type == 2 || (type == 1 ? displayMeso : displayExp);

    /// <summary>OnExpUp (scenestategame.cpp:4160): the exp types whose number waits in the gain queue (FUN_1419129d0)
    /// instead of showing at once.</summary>
    public static bool QuestExp(int type) => type is 0xc1f or 0xc20 or 0xc21 or 0xc22;

    /// <summary>Effective damage text scale percentage (50..200): the Experimental readability override when set (> 0),
    /// else the Interface option DamageTextScaleStep (client 50..150, extended here up to 200).</summary>
    public static int EffectiveScaleStep(int interfaceStep, int experimentalOverride = 0) =>
        Math.Clamp(experimentalOverride > 0 ? experimentalOverride : interfaceStep,
            Ms2.Formats.Options.GameOption.Interface.MinDamageTextScaleStep,
            Ms2.Formats.Options.GameOption.Interface.MaxDamageTextScaleStep);
}

/// <summary>
/// LoadLayoutConstants (@0x141913a20): DamageGap the line height, DamageRenderCount the newest numbers shown per owner
/// (m_nJumpCount, at least 1), DamageRenderTotalCount the numbers shown in a frame (m_nMaxShown, at least 1), the list
/// keeps 10 more (m_nMaxList), indices wrap at 1000 (m_nMaxIndex). The defaults are the client's compiled ones
/// (constantsblocks.cpp:1472-1476); the tables set them.
/// </summary>
public readonly record struct DamageTextLayout(int LineHeight, int JumpCount, int MaxShown, int MaxList, int MaxIndex, float OtherScale, float OtherAlpha, float ShowDistance)
{
    public static DamageTextLayout From(ClientConstants c)
    {
        int shown = Math.Max(1, c?.Int("DamageRenderTotalCount", 0) ?? 0);
        return new DamageTextLayout(c?.Int("DamageGap", 0) ?? 0, Math.Max(1, c?.Int("DamageRenderCount", 0) ?? 0), shown, shown + 10, 1000,
            c?.Float("DamageOtherScale", 0) ?? 0, c?.Float("DamageOtherAlpha", 0) ?? 0, c?.Float("DamageDistance", 1500) ?? 1500);
    }

    /// <summary>UpdateNormals' line heights (@0x141915990): mine (int)(gap x scale step / 100); another's the same, or
    /// (int)(gap x DamageOtherScale) when the battle option's other-damage form has bit 1 (size); the critical lift is twice each.
    /// Above the original client's 150% cap (scaleStep > 150), another's shrunken line height also scales with scaleStep
    /// so enlarged other-player numbers keep proportionate spacing.</summary>
    public (int Mine, int Other) Lines(int scaleStep, int otherForm)
    {
        int mine = (int)((float)(LineHeight * scaleStep) / 100f);
        int other = (otherForm & 1) != 0
            ? (scaleStep > Ms2.Formats.Options.GameOption.Interface.ClientMaxDamageTextScaleStep
                ? (int)((float)mine * OtherScale)
                : (int)((float)LineHeight * OtherScale))
            : mine;
        return (mine, other);
    }
}

/// <summary>
/// What the movie's DamageTextFactory builds for one damageText(obj) / itemIcon call (as_uidamagetext, DamageTextCommon):
/// the glyph classes, the DamageMovie's letter spacing, the ani, its critical text and extra effect, and the container.
/// <see cref="Glyphs"/> null means the factory has no number array for the target and grade: the AS call fails and the
/// client makes no number (FUN_1419175c0 needs an object back).
/// </summary>
public sealed record DamageLook(string Glyphs, int SignSpacing, int NumberSpacing, DamageAni Ani, string CritText, string ExEffect, int Container)
{
    /// <summary>The draw order of the factory's containers: m_listNormal, m_listCritical, m_myDamageNormal, m_myDamageCritical.</summary>
    public const int ListNormal = 0, ListCritical = 1, MyNormal = 2, MyCritical = 3;

    /// <summary>
    /// The gem font whose arrays the glyphs and the critical text come from (its id as text, the uidamagefont_&lt;id&gt; movie);
    /// null for the damage text movie's own.
    /// </summary>
    public string Font { get; init; }

    /// <summary>
    /// loadDamageFont's MonsterCriticalTxt&lt;id&gt;: getnerateMovieClipFromString("dmg_mc_monstercri_" + id), set with the
    /// font's glyphs; null for no font. The class is in commondamagefont, the font library the factory loads beside its own
    /// movie (DamageTextFactory.loadSwf("CommonDamageFont.swf")), for most ids of the data; where no loaded movie has it,
    /// Scaleform's getDefinitionByName gives undefined, the entry is null and getCriticalTxt falls back to
    /// MonsterCriticalTxt (<see cref="CritText"/>, dmg_mc_monstercri, also in commondamagefont).
    /// </summary>
    public string FontCritText { get; init; }

    /// <summary>
    /// DamageTextFactory.damageText: <paramref name="caster"/> is dropped when the number is not <paramref name="myDamage"/>.
    /// getDamageNumberArray: DamageTextCommon[caster + target + grade + gem], else without the gem. getDamageMovie:
    /// grade + "Movie", else NormalMovie. getDamageAni / getCriticalTxt / getExEff by their keys; getContainer(grade, myDamage).
    /// The client always sends an empty caster (FUN_141911e90).
    /// <para>
    /// The gem keys are the ones DamageTextCommon.loadDamageFont(id) adds once the font movie is loaded
    /// (<paramref name="gemLoaded"/>; GFxMovieDamage::LoadDamageFont, gfxmoviedamage.cpp:210, then UIDamageText::LoadFont on its
    /// loadComplete, :170): MonsterNormal&lt;id&gt; (Nor0_&lt;id&gt; .. Nor9_&lt;id&gt;, Miss_&lt;id&gt;, Block_&lt;id&gt;),
    /// MonsterCritical&lt;id&gt; (Cri0_&lt;id&gt; .. Cri9_&lt;id&gt;) and MonsterCriticalTxt&lt;id&gt; (dmg_mc_monstercri_&lt;id&gt;).
    /// So only a Monster target's Normal (Miss and Block too) and Critical take the font; without it loaded the lookup
    /// falls back to the plain array.
    /// </para>
    /// </summary>
    public static DamageLook For(string value, string target, string grade, string caster = "", string gem = "", bool myDamage = false, bool gemLoaded = false)
    {
        if (!myDamage) caster = "";
        string font = null;
        string glyphs = null;
        if (gemLoaded && !string.IsNullOrEmpty(gem) && GemArray(caster + target + grade) is { } g) { glyphs = g; font = gem; }
        glyphs ??= Array(caster + target + grade);
        var (sign, number) = Spacing(grade);
        var ani = DamageAni.For(value, target, grade);
        string crit = null, fontCrit = null;
        if (ani.HasCritText)
        {
            // getCriticalTxt: MonsterCriticalTxt<id> (set with MonsterCritical<id>) when not null, else MonsterCriticalTxt
            crit = CritTxt(caster + target + grade + "Txt");
            if (font != null && caster + target + grade + "Txt" == "MonsterCriticalTxt") fontCrit = "dmg_mc_monstercri_" + font;
            if (crit == null) glyphs = null;      // getCriticalTxt news a null constructor: the call fails
        }
        string ex = ani.HasExEffect ? ExEff(IsNumber(value) ? target + grade + "Eff" : value + target + "Eff") : null;
        int container = (myDamage ? MyNormal : ListNormal) + (grade == DamageTextNames.Critical ? 1 : 0);
        return new DamageLook(glyphs, sign, number, ani, crit, ex, container) { Font = font, FontCritText = fontCrit };
    }

    /// <summary>The itemIcon call: the same picks, always in the own player's containers, no scale or alpha.</summary>
    public static DamageLook ForItem(string value, string target, string grade) => For(value, target, grade, "", "", true);

    /// <summary>DamageTextCommon.isNumber: anything but Miss and Block (an empty text is a number).</summary>
    public static bool IsNumber(string value) => value != DamageTextNames.Miss && value != DamageTextNames.Block;

    /// <summary>The glyph class prefix of a number array (initNumbers; UserExp = MonsterExp, UserItem = MonsterNormal,
    /// PCUserRecover = UserRecover). Every array's keys are the prefix plus the glyph key (initImageText: Miss, Block, Exp).</summary>
    static string Array(string key) => key switch
    {
        "UserNormal" => "User",
        "UserCritical" => "UserCri",
        "MonsterNormal" or "UserItem" => "Monster",
        "MonsterCritical" => "MonsterCri",
        "UserRecover" or "PCUserRecover" => "Recover",
        "UserRecoverCritical" => "RecoverCri",
        "UserMeso" => "Meso",
        "MonsterExp" or "UserExp" => "Exp",
        _ => null,
    };

    /// <summary>loadDamageFont's arrays: the digit class prefix of MonsterNormal&lt;id&gt; and MonsterCritical&lt;id&gt;.</summary>
    static string GemArray(string key) => key switch
    {
        "MonsterNormal" => "Nor",
        "MonsterCritical" => "Cri",
        _ => null,
    };

    /// <summary>initMovieClip: NormalMovie -12 / -15, CriticalMovie and RecoverCriticalMovie -12 / -17, ExpMovie and
    /// MesoMovie -14 / -10, ItemMovie -11 / -11; any other grade takes NormalMovie.</summary>
    static (int, int) Spacing(string grade) => grade switch
    {
        "Critical" or "RecoverCritical" => (-12, -17),
        "Exp" or "Meso" => (-14, -10),
        "Item" => (-11, -11),
        _ => (-12, -15),
    };

    /// <summary>initImageText's critical texts.</summary>
    static string CritTxt(string key) => key switch
    {
        "UserCriticalTxt" => "dmg_mc_pccri",
        "MonsterCriticalTxt" => "dmg_mc_monstercri",
        "PCMonsterCriticalTxt" => "dmg_mc_pcmonstercri",
        "UserRecoverCriticalTxt" => "dmg_mc_recovercri",
        _ => null,
    };

    /// <summary>initMovieClip's effects (MissPCEff is BlockUserEff there).</summary>
    static string ExEff(string key) => key switch
    {
        "BlockMonsterEff" => "dmg_mc_block_monster",
        "BlockUserEff" or "BlockPCEff" or "MissPCEff" => "dmg_mc_block_pc",
        "MissMonsterEff" => "dmg_mc_miss_monster",
        "MissUserEff" => "dmg_mc_miss_pc",
        _ => null,
    };

    /// <summary>The glyph key of a character (initNumbers): digits themselves, "+" Plus, "-" Minus; null for any other
    /// (the DamageMovie traces it and skips it).</summary>
    public static string GlyphKey(char c) => c switch
    {
        >= '0' and <= '9' => Digits[c - '0'],
        '+' => "Plus",
        '-' => "Minus",
        _ => null,
    };

    static readonly string[] Digits = ["0", "1", "2", "3", "4", "5", "6", "7", "8", "9"];

    /// <summary>The glyph keys past the digits 0 to 9 (<see cref="GlyphIndex"/>, <see cref="Glyph"/>).</summary>
    public const int PlusKey = 10, MinusKey = 11, MissKey = 12, BlockKey = 13, ExpKey = 14, MesoKey = 15;
    static readonly string[] KeyNames = [.. Digits, "Plus", "Minus", DamageTextNames.Miss, DamageTextNames.Block, DamageTextNames.Exp, DamageTextNames.Meso];

    /// <summary><see cref="GlyphKey"/> as an index: 0 to 9 the digits, <see cref="PlusKey"/>, <see cref="MinusKey"/>; -1 for any other.</summary>
    public static int GlyphIndex(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        '+' => PlusKey,
        '-' => MinusKey,
        _ => -1,
    };

    string[] names;

    /// <summary>
    /// The class of the array's glyph for a key (the array's value at that key), made once per look: the array prefix and
    /// the key; in a gem font Nor / Cri, the digit and "_" id for a digit, Miss_&lt;id&gt; and Block_&lt;id&gt;, and none for
    /// the keys loadDamageFont does not set (Plus, Minus, Exp, Meso). Null without the array or for a key out of range.
    /// </summary>
    public string Glyph(int key)
    {
        if (Glyphs == null || (uint)key >= (uint)KeyNames.Length) return null;
        names ??= new string[KeyNames.Length];
        return names[key] ??= Font == null ? Glyphs + KeyNames[key]
            : key < 10 ? Glyphs + KeyNames[key] + "_" + Font
            : key is MissKey or BlockKey ? KeyNames[key] + "_" + Font : null;
    }
}

/// <summary>
/// The looks a damage text has used, by what <see cref="DamageLook.For"/> reads (the value only through isNumber), so a
/// hit after the first of its kind makes no look and no key strings.
/// </summary>
public sealed class DamageLookCache
{
    /// <summary>
    /// The key, a class so the dictionary runs the shared reference-type code the ReadyToRun image holds (a value tuple
    /// key's instantiation is not in it and would be compiled at the first hit). <see cref="probe"/> is the lookup's,
    /// so a hit makes no key; a new look stores a copy.
    /// </summary>
    sealed class Key : IEquatable<Key>
    {
        public string Kind, Target, Grade, Gem;
        public bool Mine, Item;
        public bool Equals(Key o) => o != null && Mine == o.Mine && Item == o.Item && string.Equals(Kind, o.Kind) && string.Equals(Target, o.Target)
            && string.Equals(Grade, o.Grade) && string.Equals(Gem, o.Gem);
        public override bool Equals(object o) => Equals(o as Key);
        public override int GetHashCode()
        {
            int h = (Kind?.GetHashCode() ?? 0) * 31 + (Target?.GetHashCode() ?? 0);
            h = h * 31 + (Grade?.GetHashCode() ?? 0);
            h = h * 31 + (Gem?.GetHashCode() ?? 0);
            return h * 4 + (Mine ? 2 : 0) + (Item ? 1 : 0);
        }
    }
    readonly Dictionary<Key, DamageLook> looks = new();
    readonly Key probe = new();

    /// <summary>
    /// <see cref="DamageLook.For"/> (<see cref="DamageLook.ForItem"/> when <paramref name="item"/>) with
    /// <paramref name="kind"/> from <see cref="DamageTextNames.ValueKind"/>; <paramref name="gem"/> the loaded gem font's
    /// id text, null or "" for none.
    /// </summary>
    public DamageLook Get(string kind, string target, string grade, string gem, bool mine, bool item = false)
    {
        gem ??= "";
        probe.Kind = kind; probe.Target = target; probe.Grade = grade; probe.Gem = gem; probe.Mine = mine; probe.Item = item;
        if (!looks.TryGetValue(probe, out var look))
            looks[new Key { Kind = kind, Target = target, Grade = grade, Gem = gem, Mine = mine, Item = item }] = look = item ? DamageLook.ForItem(kind, target, grade) : DamageLook.For(kind, target, grade, "", gem, mine, gem.Length > 0);
        return look;
    }

    public int Count => looks.Count;
}

/// <summary>
/// One ani class of the movie with the frames (0-based) whose frame script dispatches RemoveAni, and the child slots
/// damageText fills (dummy1 a copy of the number, mesoeff, cridmy the critical text, exeff the extra effect).
/// </summary>
public sealed record DamageAni(string Class, int[] Remove, bool HasCritText = false, bool HasExEffect = false, bool HasMesoEffect = false, bool HasCopy = false)
{
    public static readonly DamageAni NpcCritical = new("dmg_ani_npccri", [43], HasCritText: true);
    public static readonly DamageAni NpcNormal = new("dmg_ani_npcnormal", [28, 42]);
    public static readonly DamageAni PcCritical = new("dmg_ani_pccri", [39], HasCritText: true);
    public static readonly DamageAni PcNormal = new("dmg_ani_pcnormal", [34]);
    public static readonly DamageAni Recover = new("dmg_ani_recover", [28, 44]);
    public static readonly DamageAni RecoverCritical = new("dmg_ani_recovercri", [49], HasCopy: true);
    public static readonly DamageAni Miss = new("dmg_ani_miss", [28], HasExEffect: true);
    public static readonly DamageAni BlockMonster = new("dmg_ani_block_monster", [28], HasExEffect: true);
    public static readonly DamageAni BlockPc = new("dmg_ani_block_pc", [28], HasExEffect: true);
    public static readonly DamageAni Exp = new("dmg_ani_exp", [33]);
    public static readonly DamageAni Meso = new("dmg_ani_meso", [34], HasMesoEffect: true);
    public static readonly DamageAni ItemDown = new("dmg_ani_basic_down", [28]);

    /// <summary>getDamageAni(value, target, grade): value + target + "Ani" for Miss / Block, else target + grade + "Ani";
    /// then grade + "Ani"; then MissMonsterAni.</summary>
    public static DamageAni For(string value, string target, string grade) =>
        Named(DamageLook.IsNumber(value) ? target + grade + "Ani" : value + target + "Ani") ?? Named(grade + "Ani") ?? Miss;

    /// <summary>initAni's statics.</summary>
    static DamageAni Named(string key) => key switch
    {
        "MonsterCriticalAni" => NpcCritical,
        "MonsterNormalAni" => NpcNormal,
        "UserCriticalAni" => PcCritical,
        "UserNormalAni" => PcNormal,
        "UserRecoverAni" or "RecoverAni" => Recover,
        "UserRecoverCriticalAni" or "RecoverCriticalAni" => RecoverCritical,
        "MissMonsterAni" or "MissUserAni" or "MissPCAni" => Miss,
        "BlockMonsterAni" => BlockMonster,
        "BlockUserAni" or "BlockPCAni" => BlockPc,
        "MonsterExpAni" or "UserExpAni" => Exp,
        "UserMesoAni" => Meso,
        "UserItemAni" => ItemDown,
        _ => null,
    };
}

/// <summary>
/// UIDamageText::DamageInfo (@0x141910bf0): one number in a list. Type 0 a hit or heal, 1 a gain (exp, meso, item).
/// </summary>
public class DamageInfo
{
    public int Type, Grade, Index, State;     // State: 0 shown, 1 jumped, 3 hidden
    public object Owner;
    public bool Mine, CanJump = true;
    public float Scale = 1;
    public uint Start, Elapsed;

    /// <summary>Back to a new DamageInfo's fields, for an info reused from a pool.</summary>
    public void Reset()
    {
        Type = Grade = Index = State = 0;
        Owner = null;
        Mine = false; CanJump = true;
        Scale = 1;
        Start = Elapsed = 0;
    }

    /// <summary>FUN_141910e60 (@0x141910e60): the time since the first update (0 before it; a clock that went back restarts it).</summary>
    public void Tick(uint now)
    {
        if (Start == 0) Elapsed = 0;
        else if (Start > now) { Start = now; Elapsed = 0; }
        else Elapsed = now - Start;
    }

    /// <summary>FUN_141910ee0 (@0x141910ee0): the first update starts the clock.</summary>
    public void Begin(uint now) { if (Start == 0) Start = now; }

    /// <summary>FUN_141910f10 (@0x141910f10): over 1000 ms, the number leaves its list.</summary>
    public bool Expired => Elapsed > 1000;

    /// <summary>FUN_141910f60 (@0x141910f60): still shown (state 0) and over 100 ms, it may jump.</summary>
    public bool MayJump => State == 0 && Elapsed > 100;

    /// <summary>The dtor (@0x141910d10): a number not jumped (state 0, or hidden, state 3) stops its ani and dispatches
    /// RemoveAni, which removes the clip; a jumped one plays on to its ani's own RemoveAni frame.</summary>
    public bool RemovesClipOnDrop => State is 0 or 3;
}

/// <summary>
/// One of UIDamageText's two lists (m_normals with m_counter, m_ownerFollowers with m_ownerFollowerCounter) with its
/// last-appended position (m_posNormals / m_posOwnerFollowers) and per-owner counters (CounterInfo).
/// <para>
/// Intentional combat readability improvements over the original client (<c>InsertDamageInfo</c> @0x141914da0,
/// <c>UpdateNormals</c> @0x141915990, <c>uidamagetext.cpp:1023, 1238-1288</c>):
/// (1) counters are split into separate own (<see cref="DamageInfo.Mine"/> true) and other-player buckets per target
/// so party hits on a boss never advance the local player's index window or hide own numbers;
/// (2) tail eviction on non-append overflow decrements <c>removed.Owner</c> (fixing the original client's slip of
/// decrementing <c>info.Owner</c>).
/// </para>
/// </summary>
public sealed class DamageList<T> where T : DamageInfo
{
    /// <summary>CounterInfo: the owner's numbers in the list and the index the newest took, plus per-pass critical
    /// stack tracking (<see cref="CritPass"/>/<see cref="CritCount"/>) reused with zero allocation.</summary>
    public sealed class Counter
    {
        public int Count = 1, Index;
        internal int CritPass, CritCount;
    }

    readonly LinkedList<T> list = new();
    // Separate reference-keyed dictionaries for own vs other-player buckets (no value-tuple keys: keeps ReadyToRun shared code and 0 B/hit)
    readonly Dictionary<object, Counter> ownCounters = new();
    readonly Dictionary<object, Counter> otherCounters = new();
    // the list's nodes and the counters reused, so a number in and out of the list allocates nothing once warm
    readonly Stack<LinkedListNode<T>> freeNodes = new();
    readonly Stack<Counter> freeCounters = new();
    LinkedListNode<T> last;
    readonly int maxIndex;
    int passSeq;

    public DamageList(int maxIndex = 1000) { this.maxIndex = maxIndex; }

    public int Count => list.Count;
    public LinkedListNode<T> First => list.First;
    public bool HasCounters => ownCounters.Count > 0 || otherCounters.Count > 0;
    public bool TryCounter(object owner, bool mine, out Counter c) => Counters(mine).TryGetValue(owner, out c);
    public bool TryCounter(object owner, out Counter c) => ownCounters.TryGetValue(owner, out c) || otherCounters.TryGetValue(owner, out c);

    /// <summary>Advances the per-pass sequence token used by <see cref="DamageNormalsPass"/> to reset per-target crit
    /// stack counts lazily in O(1) with zero allocation.</summary>
    public int NextPass() => ++passSeq == 0 ? ++passSeq : passSeq;

    Dictionary<object, Counter> Counters(bool mine) => mine ? ownCounters : otherCounters;

    /// <summary>
    /// InsertDamageInfo (@0x141914da0). Over is checked before the insert: more than <paramref name="max"/> in the list
    /// (never while clearing).
    /// <list type="bullet">
    /// <item>Append with a last position: at the head; when over, the entry at the last position leaves (the position
    /// moves to the one before it) and its owner's bucket count drops.</item>
    /// <item>Append without one: at the head, which becomes the last position.</item>
    /// <item>Not append with a last position: after it; when over, the tail leaves and the evicted entry's owner
    /// (<c>removed.Owner</c>) drops (fixing the original client's <c>info.Owner</c> decrement slip).</item>
    /// <item>Not append without one: at the head.</item>
    /// </list>
    /// Then GetOrCreateCounter (@0x141915240) in the entry's <c>(Owner, Mine)</c> bucket: count and index advance (index
    /// wraps at <see cref="maxIndex"/>), and the entry takes that index. Returns the evicted entry, or null.
    /// </summary>
    public T Insert(bool append, T info, int max, bool clearing = false)
    {
        bool over = !clearing && list.Count > max;
        T removed = null;
        if (append)
        {
            if (last != null)
            {
                list.AddFirst(Node(info));
                if (over)
                {
                    var node = last;
                    last = node.Previous;
                    removed = node.Value;
                    list.Remove(node);
                    Free(node);
                    Decrement(removed.Owner, 1, removed.Mine);
                }
            }
            else list.AddFirst(last = Node(info));
        }
        else
        {
            if (last != null)
            {
                list.AddAfter(last, Node(info));
                if (over)
                {
                    var tail = list.Last;
                    if (tail == last) last = tail.Previous;
                    removed = tail.Value;
                    list.RemoveLast();
                    Free(tail);
                    Decrement(removed.Owner, 1, removed.Mine);
                }
            }
            else list.AddFirst(Node(info));
        }
        var map = Counters(info.Mine);
        if (map.TryGetValue(info.Owner, out var c))
        {
            c.Count++;
            if (++c.Index >= maxIndex) c.Index = 0;
        }
        else
        {
            if (freeCounters.TryPop(out c)) { c.Count = 1; c.Index = 0; c.CritPass = 0; c.CritCount = 0; }
            else c = new Counter();
            map[info.Owner] = c;
        }
        info.Index = c.Index;
        return removed;
    }

    /// <summary>RemoveNormal / RemoveOwnerFollower via FUN_141917ab0: the node leaves; the last position moves back when it was it.</summary>
    public void Remove(LinkedListNode<T> node)
    {
        if (list.Count == 0) return;
        if (node == last) last = node.Previous;
        list.Remove(node);
        Free(node);
    }

    LinkedListNode<T> Node(T info)
    {
        if (!freeNodes.TryPop(out var n)) return new LinkedListNode<T>(info);
        n.Value = info;
        return n;
    }

    void Free(LinkedListNode<T> node)
    {
        node.Value = null;
        freeNodes.Push(node);
    }

    /// <summary>DecrementCounter (@0x141915150) on the <c>(owner, mine)</c> bucket: -1 drops the counter; else its count
    /// goes down, and the counter leaves at 0.</summary>
    public void Decrement(object owner, int n, bool mine)
    {
        var map = Counters(mine);
        if (map.Count == 0 || owner == null) return;
        if (n == -1) { if (map.Remove(owner, out var gone)) freeCounters.Push(gone); return; }
        if (map.TryGetValue(owner, out var c) && (c.Count -= n) <= 0) { map.Remove(owner); freeCounters.Push(c); }
    }

    /// <summary>DecrementCounter (@0x141915150) for callers without a separate own/other flag: decrements the bucket
    /// holding <paramref name="owner"/> (or both on <paramref name="n"/> == -1).</summary>
    public void Decrement(object owner, int n)
    {
        if (owner == null) return;
        if (n == -1)
        {
            Decrement(owner, -1, true);
            Decrement(owner, -1, false);
            return;
        }
        if (otherCounters.ContainsKey(owner)) Decrement(owner, n, false);
        else if (ownCounters.ContainsKey(owner)) Decrement(owner, n, true);
    }

    public void ClearCounters()
    {
        foreach (var c in ownCounters.Values) freeCounters.Push(c);
        ownCounters.Clear();
        foreach (var c in otherCounters.Values) freeCounters.Push(c);
        otherCounters.Clear();
    }

    public void Clear()
    {
        while (list.First is { } n) { list.RemoveFirst(); Free(n); }
        ClearCounters();
        last = null;
    }
}

/// <summary>
/// One UpdateNormals pass (@0x141915990) over the normals list in order, as state carried from entry to entry.
/// <para>
/// Intentional readability improvements over <c>UIDamageText::UpdateNormals</c> (<c>uidamagetext.cpp:1238-1288</c>):
/// (1) per-target own vs other counter buckets so party hits never hide own hits;
/// (2) per-target vertical cascade for critical hits (<c>(2 + critSlot * step) * lineHeight</c>, cycled so rapid crits
/// never stack onto one pixel or fly off screen);
/// (3) other-player critical hits are capped under <c>DamageRenderTotalCount</c> and per-target <c>DamageRenderCount</c>
/// so raid crits cannot swamp the screen while own crits always display;
/// (4) optional deterministic horizontal fan (<see cref="SpreadX"/>) when Experimental <c>damage_number_spread</c> is on.
/// </para>
/// </summary>
public struct DamageNormalsPass
{
    int shown, first, next, index, stacked;
    object stackedOwner;
    bool stackedMine;
    readonly int jumpCount, maxShown, maxIndex, scaleStep, passId;
    readonly int mine, other;
    readonly bool largeScale, spread;

    public DamageNormalsPass(DamageTextLayout l, int scaleStep, int otherForm, bool spread = false, int passId = 0)
    {
        jumpCount = l.JumpCount; maxShown = l.MaxShown; maxIndex = l.MaxIndex;
        this.scaleStep = scaleStep;
        this.spread = spread;
        this.passId = passId;
        (mine, other) = l.Lines(scaleStep, otherForm);
        largeScale = scaleStep > Ms2.Formats.Options.GameOption.Interface.ClientMaxDamageTextScaleStep;
        shown = first = next = index = stacked = 0;
        stackedOwner = null;
        stackedMine = false;
    }

    /// <summary>
    /// The hide test of an entry that may still jump: own critical hits and gains (type != 0) are never hidden;
    /// other-player critical hits are capped by <c>MaxShown</c> and per-target <c>JumpCount</c> so raid crits cannot
    /// overwhelm the screen; normal hits use their own <c>(Owner, Mine)</c> counter so party hits never hide own hits.
    /// </summary>
    public bool Hidden<T>(T e, DamageList<T> list) where T : DamageInfo
    {
        if (e.Grade == 1)
        {
            if (e.Mine || e.Type != 0) return false;
            if (!list.TryCounter(e.Owner, false, out var oc) || shown >= maxShown) return true;
            return passId != 0 && oc.CritPass == passId && oc.CritCount >= jumpCount;
        }
        if (!list.TryCounter(e.Owner, e.Mine, out var c) || shown > maxShown) return true;
        first = c.Index - jumpCount + 1;
        next = c.Index + 1;
        index = e.Index;
        return first >= 0 ? index < first || next <= index : next < index && index <= maxIndex + first;
    }

    /// <summary>
    /// A placed entry (its point projects), using per-target critical stack slots stored on <paramref name="list"/>'s
    /// counter when <paramref name="list"/> is provided (zero allocation).
    /// </summary>
    public (float Lift, bool Jump) Place<T>(T e, DamageList<T> list) where T : DamageInfo
    {
        bool crit = e.Grade == 1;
        if (!crit || (!e.Mine && e.Type == 0)) shown++;
        int sameBucketStacked = ReferenceEquals(e.Owner, stackedOwner) && e.Mine == stackedMine ? stacked : 0;
        int behind = next - 1 - index - sameBucketStacked;
        float lift = 0;
        if (crit && e.Type == 0)
        {
            int slot;
            if (list != null && passId != 0 && list.TryCounter(e.Owner, e.Mine, out var c))
            {
                if (c.CritPass != passId) { c.CritPass = passId; c.CritCount = 0; }
                slot = c.CritCount++;
            }
            else
            {
                slot = sameBucketStacked;
            }
            // Each crit carries both digits and its "CRITICAL!" header (~2 lines tall), so step by 2 lines at all scales
            // and cycle across 4 vertical slots at normal scale (60/120/180/240 at 100%) or 3 slots above 150%
            // (120/240/360 at 200% so the 4th crit stays clear of the upper boss HP bar).
            int slots = largeScale ? 3 : 4;
            lift = (e.Mine ? mine : other) * (2 + (slot % slots) * 2);
            if (ReferenceEquals(e.Owner, stackedOwner) && e.Mine == stackedMine) stacked++;
            else { stackedOwner = e.Owner; stackedMine = e.Mine; stacked = 1; }
        }
        else if (e.Type == 0)
        {
            int lines = Math.Max(0, largeScale ? behind : behind - 1);
            if (lines > 0) lift = lines * (e.Mine ? mine : other);
            stacked = 0;
            stackedOwner = null;
        }
        return (lift, behind > 0 && !crit && e.MayJump);
    }

    /// <summary>Single-argument overload for callers without a <see cref="DamageList{T}"/> (uses consecutive crit stack).</summary>
    public (float Lift, bool Jump) Place(DamageInfo e) => Place<DamageInfo>(e, null);

    /// <summary>Optional horizontal fan offset (stage px) for <paramref name="e"/> (<see cref="DamageTextNames.HorizontalSpread"/>).</summary>
    public float SpreadX(DamageInfo e) => DamageTextNames.HorizontalSpread(e.Index, e.Grade, e.Type, scaleStep, spread);
}

/// <summary>
/// Optional meso pickup sum (Experimental <c>meso_pickup_sum</c>, off by default): meso drops a picker takes within
/// <see cref="WindowMs"/> of the last one add up into one gain number instead of one number per drop. The original
/// shows every pickup as its own number (FUN_141912a80 type 1 per CDropItem::SetState(3)). Each picker keeps its
/// running sum, the time of its last pickup and the number now shown for it, so the caller can take that number away
/// when the sum replaces it. A run and its picker slot are reused: a pickup allocates nothing once its picker is known.
/// </summary>
public sealed class MesoPickupSum
{
    /// <summary>A pickup later than this after the picker's last one starts a new sum.</summary>
    public const double WindowMs = 1200;

    sealed class Run
    {
        public long Sum;
        public double At;
        public object Shown;
        public int ShownGen;
    }

    readonly Dictionary<object, Run> runs = new(ReferenceEqualityComparer.Instance);
    readonly Stack<Run> free = new();

    public int Count => runs.Count;

    /// <summary>The time of the newest pickup: once <see cref="WindowMs"/> past it, no sum can grow and <see cref="Clear"/> may run.</summary>
    public double LastAt { get; private set; }

    /// <summary>
    /// A pickup of <paramref name="meso"/> by <paramref name="picker"/> at <paramref name="nowMs"/>: the sum to show
    /// (the meso alone when the last pickup is older than <see cref="WindowMs"/>, or a clock that went back). When the
    /// pickup adds to a sum, <paramref name="shown"/> and <paramref name="shownGen"/> give the number shown for the
    /// earlier part (null when none was recorded); the caller removes it and records the new one with <see cref="SetShown"/>.
    /// The sum stops at <see cref="int.MaxValue"/>, the most a gain number holds.
    /// </summary>
    public long Add(object picker, long meso, double nowMs, out object shown, out int shownGen)
    {
        shown = null; shownGen = 0;
        if (!runs.TryGetValue(picker, out var r))
        {
            r = free.TryPop(out var f) ? f : new Run();
            runs[picker] = r;
            r.Sum = 0;
        }
        else if (nowMs >= r.At && nowMs - r.At <= WindowMs)
        {
            shown = r.Shown; shownGen = r.ShownGen;
        }
        else r.Sum = 0;
        r.Sum = Math.Min(int.MaxValue, r.Sum + Math.Max(0, meso));
        r.At = LastAt = nowMs;
        r.Shown = null; r.ShownGen = 0;
        return r.Sum;
    }

    /// <summary>The number now shown for <paramref name="picker"/>'s sum (null: none was shown, the next pickup removes nothing).</summary>
    public void SetShown(object picker, object shown, int gen)
    {
        if (runs.TryGetValue(picker, out var r)) { r.Shown = shown; r.ShownGen = gen; }
    }

    /// <summary>The picker left (its root gone): its sum ends.</summary>
    public void Remove(object picker)
    {
        if (runs.Remove(picker, out var r)) { r.Shown = null; free.Push(r); }
    }

    /// <summary>
    /// The pickers whose last pickup is more than <see cref="WindowMs"/> before <paramref name="nowMs"/> let go of their
    /// runs (no sum of theirs can grow), so a picker that left while others keep picking up is not kept until the next
    /// lull. Allocates nothing: removing the current entry while enumerating a Dictionary is allowed and the enumerator
    /// is a struct.
    /// </summary>
    public void PruneExpired(double nowMs)
    {
        foreach (var kv in runs)
        {
            var r = kv.Value;
            if (nowMs - r.At <= WindowMs) continue;
            runs.Remove(kv.Key);
            r.Shown = null;
            free.Push(r);
        }
    }

    /// <summary>Every sum ends (field change, numbers cleared).</summary>
    public void Clear()
    {
        foreach (var r in runs.Values) { r.Shown = null; free.Push(r); }
        runs.Clear();
    }
}
