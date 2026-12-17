using System.Globalization;

namespace Ms2.Quest;

/// <summary>
/// ConditionUserFindContext (ms2/placeholder/questcondition.h:13-22), filled by CQuest::CheckUserFind
/// (@0x1416c67e0, questmanager_1.cpp:168-200) from the local player and a candidate PC in the field.
/// </summary>
public readonly struct UserFindContext
{
    /// <summary>PC::GetJobGroupId of the candidate player (m_job).</summary>
    public int JobGroup { get; init; }
    /// <summary>(unsigned short)PCBase::vfunc_78 of the candidate player (m_level).</summary>
    public ushort Level { get; init; }
    /// <summary>PC::GetGender of the local player (m_myKind).</summary>
    public int MyGender { get; init; }
    /// <summary>PC::GetGender of the candidate player (m_targetKind).</summary>
    public int TargetGender { get; init; }
    /// <summary>PC::FUN_141661c50 (m_n10f4, equipped title id) of the candidate player.</summary>
    public int TitleId { get; init; }
    /// <summary>PCBase::GetRideeId of the candidate player (m_24).</summary>
    public int RideeId { get; init; }
    /// <summary>CEquipment::CollectShownItemsInLayer(0..2) -> CEquipItem::FUN_1411dc820 (item id).</summary>
    public IReadOnlyList<int> ShownEquipItemIds { get; init; }
}

/// <summary>
/// CQuestConditionCheckerUserFind (@0x1402a9100, conditionutil.cpp:875-1038) and CQuest::CheckUserFind
/// (@0x1416c67e0, questmanager_1.cpp:168-200): validates and checks "dict:" target dictionaries on user_find (0x11f)
/// quest conditions against another PC in the field.
/// </summary>
public static class UserFindCondition
{
    /// <summary>ConditionTypeFromName("user_find") (conditionutil.cpp:790).</summary>
    public const int ConditionType = 0x11f;

    static readonly HashSet<string> knownKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "jobId", "level", "gender", "equipItemIds", "equipItemIdsAnd", "equipItemIdsOr",
        "titleId", "rideeId", "oppositeGender",
    };

    /// <summary>CQuestConditionCheckerUserFind::HasHandler (@0x1402a6b80, conditionutil.cpp:875-878).</summary>
    public static bool IsKnownKey(string key) => !string.IsNullOrEmpty(key) && knownKeys.Contains(key);

    /// <summary>
    /// CConditionParam::Parse (@0x14029e160, conditionutil.cpp:131-139) + Unk_ParseExtra (@0x14015f480,
    /// achievedata.cpp:524-541): parses a "dict:{k:v, ...}" condition target string into a case-insensitive map.
    /// Returns null when <paramref name="text"/> does not start with "dict:".
    /// </summary>
    public static Dictionary<string, string> ParseDict(string text)
    {
        if (string.IsNullOrEmpty(text) || !text.StartsWith("dict:", StringComparison.Ordinal)) return null;
        string body = text.Substring(5).Trim('{', '}', ' ');
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string part in FieldMissions.Tokens(body, ","))
        {
            if (part.Length == 0) continue;
            int colon = part.IndexOf(':');
            if (colon <= 0 || part.Length <= colon) continue;
            string key = part[..colon].Trim();
            string value = part[(colon + 1)..].Trim();
            map[key] = value;
        }
        return map;
    }

    /// <summary>
    /// CConditionCommonData::Validate case 0x11f (@0x14029edc0, conditionutil.cpp:353-370): target must be a "dict:"
    /// dictionary and every key must have a handler in CQuestConditionCheckerUserFind.
    /// </summary>
    public static bool ValidateTarget(string text)
    {
        var dict = ParseDict(text);
        if (dict == null) return false;
        foreach (string key in dict.Keys)
            if (!IsKnownKey(key)) return false;
        return true;
    }

    /// <summary>
    /// CQuestConditionCheckerUserFind::Check (@0x1402a9a40, conditionutil.cpp:1003-1037): checks every recognized
    /// key in <paramref name="dict"/> against <paramref name="ctx"/>; unknown keys are skipped (matching :1031-1032).
    /// Zero allocations per call.
    /// </summary>
    public static bool Check(IReadOnlyDictionary<string, string> dict, in UserFindContext ctx)
    {
        if (dict == null) return false;
        if (dict is Dictionary<string, string> concrete)
        {
            foreach (var kv in concrete)
                if (!CheckEntry(kv.Key, kv.Value, in ctx)) return false;
            return true;
        }
        foreach (var kv in dict)
            if (!CheckEntry(kv.Key, kv.Value, in ctx)) return false;
        return true;
    }

    static bool CheckEntry(string key, string value, in UserFindContext ctx)
    {
        if (key.Equals("jobId", StringComparison.OrdinalIgnoreCase))
            return ParseInt(value.AsSpan()) == ctx.JobGroup;
        if (key.Equals("level", StringComparison.OrdinalIgnoreCase))
            return CheckLevelRange(value, ctx.Level);
        if (key.Equals("gender", StringComparison.OrdinalIgnoreCase))
        {
            int gender = ParseInt(value.AsSpan());
            return gender == 2 || gender == ctx.TargetGender;
        }
        if (key.Equals("equipItemIds", StringComparison.OrdinalIgnoreCase)
            || key.Equals("equipItemIdsAnd", StringComparison.OrdinalIgnoreCase))
            return CheckEquipItems(value, ctx.ShownEquipItemIds, requireAll: true);
        if (key.Equals("equipItemIdsOr", StringComparison.OrdinalIgnoreCase))
            return CheckEquipItems(value, ctx.ShownEquipItemIds, requireAll: false);
        if (key.Equals("titleId", StringComparison.OrdinalIgnoreCase))
            return (int)ParseUInt(value.AsSpan()) == ctx.TitleId;
        if (key.Equals("rideeId", StringComparison.OrdinalIgnoreCase))
            return (int)ParseUInt(value.AsSpan()) == ctx.RideeId;
        if (key.Equals("oppositeGender", StringComparison.OrdinalIgnoreCase))
        {
            bool opposite = ParseClientBool(value);
            return opposite ? ctx.MyGender != ctx.TargetGender : ctx.MyGender == ctx.TargetGender;
        }
        return true;
    }

    static bool CheckLevelRange(string value, ushort level)
    {
        if (string.IsNullOrEmpty(value)) return false;
        int i = 0, count = 0, min = 0, max = 0;
        while (NextToken(value, ref i, ' ', out int start, out int len))
        {
            int n = ParseInt(value.AsSpan(start, len));
            if (count == 0) min = n;
            else if (count == 1) max = n;
            count++;
            if (count > 2) return false;
        }
        return count == 2 && level >= min && level <= max;
    }

    static bool CheckEquipItems(string value, IReadOnlyList<int> shown, bool requireAll)
    {
        if (string.IsNullOrEmpty(value)) return requireAll;
        int i = 0;
        while (NextToken(value, ref i, ' ', out int start, out int len))
        {
            uint id = ParseUInt(value.AsSpan(start, len));
            bool has = ContainsId(shown, id);
            if (requireAll && !has) return false;
            if (!requireAll && has) return true;
        }
        return requireAll;
    }

    static bool NextToken(string s, ref int i, char sep, out int start, out int len)
    {
        while (i < s.Length && s[i] == sep) i++;
        start = i;
        while (i < s.Length && s[i] != sep) i++;
        len = i - start;
        return len > 0;
    }

    static int ParseInt(ReadOnlySpan<char> s)
    {
        int i = 0;
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        bool neg = false;
        if (i < s.Length && (s[i] == '-' || s[i] == '+')) neg = s[i++] == '-';
        long v = 0;
        while (i < s.Length && s[i] >= '0' && s[i] <= '9')
            v = v * 10 + (s[i++] - '0');
        return (int)(neg ? -v : v);
    }

    /// <summary>Checks one condition (must be type 0x11f with a "dict:" target).</summary>
    public static bool Check(QuestCondition cond, in UserFindContext ctx) =>
        cond != null && cond.Type == ConditionType && Check(ParseDict(cond.Target.Text), in ctx);

    /// <summary>CQuest::CheckUserFind (@0x1416c67e0, questmanager_1.cpp:168-200): true when any 0x11f condition of
    /// <paramref name="quest"/> matches <paramref name="ctx"/>.</summary>
    public static bool CheckQuest(QuestData quest, in UserFindContext ctx)
    {
        if (quest == null) return false;
        for (int i = 0; i < quest.Conditions.Count; i++)
        {
            var c = quest.Conditions[i];
            if (c.Type != ConditionType) continue;
            if (Check(ParseDict(c.Target.Text), in ctx)) return true;
        }
        return false;
    }

    /// <summary>True when <paramref name="quest"/> carries at least one user_find (0x11f) condition.</summary>
    public static bool HasUserFindCondition(QuestData quest)
    {
        if (quest == null) return false;
        for (int i = 0; i < quest.Conditions.Count; i++)
            if (quest.Conditions[i].Type == ConditionType) return true;
        return false;
    }

    /// <summary>ContainsId (@0x1402a9ca0, conditionutil.cpp:898-908).</summary>
    static bool ContainsId(IReadOnlyList<int> ids, uint id)
    {
        if (ids == null || ids.Count == 0) return false;
        for (int i = 0; i < ids.Count; i++)
            if ((uint)ids[i] == id) return true;
        return false;
    }

    /// <summary>ParseUInt (strtoul base 10): parses leading unsigned integer, 0 when invalid.</summary>
    static uint ParseUInt(ReadOnlySpan<char> s)
    {
        if (s.IsEmpty) return 0;
        int i = 0;
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        if (i < s.Length && s[i] == '+') i++;
        int start = i;
        ulong v = 0;
        while (i < s.Length && s[i] >= '0' && s[i] <= '9')
            v = v * 10 + (ulong)(s[i++] - '0');
        return i == start ? 0u : (uint)v;
    }

    /// <summary>FUN_140718390 (@0x140718390, packetlogger.cpp:180): true when non-empty and contains one of "1oOtT".</summary>
    public static bool ParseClientBool(string value)
    {
        if (string.IsNullOrEmpty(value)) return false;
        for (int i = 0; i < value.Length; i++)
            if (value[i] is '1' or 'o' or 'O' or 't' or 'T') return true;
        return false;
    }
}
