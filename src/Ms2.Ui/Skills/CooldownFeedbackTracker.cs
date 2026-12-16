using System;
using System.Collections.Generic;
using Ms2.Net.Packets;

namespace Ms2.Ui.Skills;

/// <summary>
/// One cooldown-ready alert pulse emitted when a skill with base cooldown &gt;= the player's configured threshold finishes
/// cooling down (deliberate opt-in improvement over CSkillSystem::Update @0x141766af0 / UIMainPlayerInfo::vfunc_oa0_26
/// uimainplayerinfo.cpp:781, which only flashes the active quickslot icon).
/// </summary>
public readonly record struct CooldownReadyAlert(
    uint SkillId,
    ulong CooldownKey,
    string IconPath,
    string SkillName,
    uint StartUiMs,
    uint DurationMs);

/// <summary>
/// One currently ticking cooldown for a skill bound on an inactive quickslot page (not present on the active page).
/// Mutable struct stored in a reused list so per-frame remaining-time updates allocate 0 B.
/// </summary>
public struct OffBarCooldownEntry
{
    public uint SkillId;
    public ulong CooldownKey;
    public int PageNumber;
    public string IconPath;
    public float TotalSeconds;
    public float RemainSeconds;
    public int DisplayKey;
    public string DisplayText;
}

/// <summary>
/// Event-driven tracker for two opt-in Combat cooldown feedback aids (both off by default, zero wire changes):
/// <list type="bullet">
/// <item><b>Cooldown-ready alerts</b>: listens to <see cref="SkillCooltimes.Started"/> / <see cref="SkillCooltimes.Ended"/>;
/// when a non-combo skill with <c>useCoolDownShowUI</c> and base cooldown &gt;= <see cref="ReadyThresholdSeconds"/>
/// finishes cooling, queues a brief visual pulse (deduplicated per cooldown key/group) and plays a subtle UI tick
/// (<see cref="ReadySoundKey"/>, debounced to at most once per <see cref="SoundDebounceMs"/> ms).</item>
/// <item><b>Inactive hotbar page cooldown strip</b>: tracks skills cooling on quickslot pages other than
/// <see cref="ServerKeyTable.CurrentPage"/> (excluding skills already shown on the active page and suppressing the strip
/// while locked in a skill set). Auto-hides when empty; <see cref="Tick"/> allocates 0 B when idle or ticking.</item>
/// </list>
/// </summary>
public sealed class CooldownFeedbackTracker
{
    /// <summary>Pre-decoded UI sound key (<see cref="UiSound.HudKeys"/>), present on both KMS and GMS2.</summary>
    public const string ReadySoundKey = Hud.TalkCinematicController.NextKeySound;

    /// <summary>Minimum interval between two cooldown-ready chime sounds so simultaneous ends never stack loudly.</summary>
    public const uint SoundDebounceMs = 250;

    /// <summary>Total visual duration of a cooldown-ready icon pulse in milliseconds.</summary>
    public const uint AlertDurationMs = 1100;

    public const int MaxAlerts = 4;
    public const int MaxOffBar = 12;

    readonly Func<uint, SkillData> skills;
    readonly Func<uint, float?> levelCooldown;
    readonly Func<uint, string> skillName;
    readonly Func<SkillCooltimes> cooltimes;
    readonly Func<ServerKeyTable> serverKeys;
    readonly Func<uint> serverTickMs;
    readonly Func<uint> uiTickMs;
    readonly Action<string> playSound;

    readonly Dictionary<ulong, float> startedTotals = new();
    readonly List<CooldownReadyAlert> alerts = new(MaxAlerts);
    readonly List<OffBarCooldownEntry> offBar = new(MaxOffBar);
    readonly HashSet<ulong> activePageKeys = new();
    readonly HashSet<uint> activePageSkills = new();
    readonly HashSet<ulong> seenOffBarKeys = new();
    readonly Dictionary<ulong, uint> recentKeyAlertMs = new();
    readonly Dictionary<uint, uint> recentGroupAlertMs = new();

    uint lastSoundMs;
    bool hasPlayedSound;

    /// <summary>Base cooldown threshold in seconds (0 = off, else 5..30).</summary>
    public int ReadyThresholdSeconds { get; set; }

    /// <summary>Whether the inactive hotbar page cooldown strip is enabled.</summary>
    public bool InactiveBarEnabled { get; set; }

    /// <summary>Bumped whenever the alert list or off-bar cooldown entries change visually.</summary>
    public int VisualVersion { get; private set; }

    /// <summary>Currently fading cooldown-ready alerts (at most <see cref="MaxAlerts"/>).</summary>
    public IReadOnlyList<CooldownReadyAlert> Alerts => alerts;

    /// <summary>Currently ticking cooldowns on inactive quickslot pages, sorted by remaining time ascending.</summary>
    public IReadOnlyList<OffBarCooldownEntry> OffBar => offBar;

    /// <summary>Count of active off-bar cooldown entries (0 when auto-hidden).</summary>
    public int OffBarCount => offBar.Count;

    /// <summary>Direct read of off-bar entry <paramref name="index"/> without boxing or copying a list.</summary>
    public OffBarCooldownEntry OffBarAt(int index) => offBar[index];

    /// <summary>True when either an alert pulse is fading or at least one off-bar cooldown is ticking.</summary>
    public bool HasActiveVisuals => alerts.Count > 0 || offBar.Count > 0;

    public CooldownFeedbackTracker(
        Func<uint, SkillData> skills,
        Func<uint, float?> levelCooldown,
        Func<uint, string> skillName,
        Func<SkillCooltimes> cooltimes,
        Func<ServerKeyTable> serverKeys,
        Func<uint> serverTickMs,
        Func<uint> uiTickMs,
        Action<string> playSound = null)
    {
        this.skills = skills ?? (_ => null);
        this.levelCooldown = levelCooldown ?? (_ => null);
        this.skillName = skillName ?? (_ => "");
        this.cooltimes = cooltimes ?? (() => null);
        this.serverKeys = serverKeys ?? (() => null);
        this.serverTickMs = serverTickMs ?? (() => 0u);
        this.uiTickMs = uiTickMs ?? (() => 0u);
        this.playSound = playSound;
    }

    /// <summary>Hooks <see cref="SkillCooltimes.Started"/>.</summary>
    public void OnCooldownStarted(ulong key)
    {
        var ct = cooltimes();
        var c = ct?.Get(key);
        if (c != null && !c.IsCombo)
        {
            // SkillCooltimes.SetEnd (server SkillCooldown packet) sets Start == 0 so c.Total == End * 0.001f (raw uptime).
            // Only trust c.Total when Start != 0; otherwise fall back to the skill's base cooldown.
            float total = c.Start != 0 ? c.Total : (ResolveSkillForKey(key) is { } s ? levelCooldown(s.Id) ?? 0f : 0f);
            if (total > 0f) startedTotals[key] = total;
        }
        if (InactiveBarEnabled) RebuildOffBar();
    }

    /// <summary>Hooks <see cref="SkillCooltimes.Ended"/>.</summary>
    public void OnCooldownEnded(ulong key)
    {
        startedTotals.TryGetValue(key, out float startedTotal);
        startedTotals.Remove(key);

        if (offBar.Count > 0)
        {
            bool removed = false;
            for (int i = offBar.Count - 1; i >= 0; i--)
            {
                if (offBar[i].CooldownKey == key || KeyMatchesGroup(offBar[i].CooldownKey, key))
                {
                    offBar.RemoveAt(i);
                    removed = true;
                }
            }
            if (removed) VisualVersion++;
        }

        if (ReadyThresholdSeconds <= 0) return;

        var ct = cooltimes();
        var c = ct?.Get(key);
        if (c != null && c.IsCombo) return;

        var skill = ResolveSkillForKey(key);
        if (skill == null || !skill.Condition.UseCoolDownShowUI) return;

        float baseCool = levelCooldown(skill.Id) ?? 0f;
        float trackedTotal = startedTotal > 0f ? startedTotal : (c != null && c.Start != 0 ? c.Total : 0f);
        float effectiveCool = MathF.Max(baseCool, trackedTotal);
        if (effectiveCool + 1e-4f < ReadyThresholdSeconds) return;

        uint nowUi = uiTickMs();
        uint group = (uint)(key >> 32);
        if (group == 0) group = skill.CooldownGroupId;

        // Deduplicate per cooldown key and per cooldown group within the debounce window
        if (recentKeyAlertMs.TryGetValue(key, out uint prevKeyMs) && nowUi - prevKeyMs < SoundDebounceMs)
            return;
        if (group != 0 && recentGroupAlertMs.TryGetValue(group, out uint prevGroupMs) && nowUi - prevGroupMs < SoundDebounceMs)
            return;

        recentKeyAlertMs[key] = nowUi;
        if (group != 0) recentGroupAlertMs[group] = nowUi;

        if (alerts.Count >= MaxAlerts) alerts.RemoveAt(0);
        alerts.Add(new CooldownReadyAlert(
            skill.Id,
            key,
            skill.Icon ?? "",
            skillName(skill.Id) ?? "",
            nowUi,
            AlertDurationMs));
        VisualVersion++;

        if (!hasPlayedSound || nowUi - lastSoundMs >= SoundDebounceMs)
        {
            hasPlayedSound = true;
            lastSoundMs = nowUi;
            playSound?.Invoke(ReadySoundKey);
        }
    }

    /// <summary>Refreshes the off-bar cooldown list when quickslot pages, bindings, skill-set lock, or options change.</summary>
    public void OnQuickSlotsChanged()
    {
        if (ReadyThresholdSeconds <= 0 && alerts.Count > 0)
        {
            alerts.Clear();
            VisualVersion++;
        }
        RebuildOffBar();
    }

    /// <summary>Clears all live state (e.g. on logout or field teardown).</summary>
    public void Clear()
    {
        startedTotals.Clear();
        recentKeyAlertMs.Clear();
        recentGroupAlertMs.Clear();
        bool had = alerts.Count > 0 || offBar.Count > 0;
        alerts.Clear();
        offBar.Clear();
        hasPlayedSound = false;
        if (had) VisualVersion++;
    }

    /// <summary>
    /// Per-frame update. Returns immediately with 0 B allocated when no alerts are fading and no off-bar skills are
    /// cooling; also allocates 0 B while ticking active off-bar cooldowns.
    /// </summary>
    public bool Tick()
    {
        if (alerts.Count == 0 && offBar.Count == 0) return false;

        bool changed = false;
        if (alerts.Count > 0)
        {
            uint nowUi = uiTickMs();
            for (int i = alerts.Count - 1; i >= 0; i--)
            {
                if (nowUi - alerts[i].StartUiMs >= alerts[i].DurationMs)
                {
                    alerts.RemoveAt(i);
                    changed = true;
                }
            }
        }

        if (offBar.Count > 0)
        {
            var ct = cooltimes();
            if (!InactiveBarEnabled || ct == null)
            {
                offBar.Clear();
                changed = true;
            }
            else
            {
                uint nowServer = serverTickMs();
                for (int i = offBar.Count - 1; i >= 0; i--)
                {
                    var e = offBar[i];
                    if (!ct.Remain(e.SkillId, ignoreCombo: true, nowServer, out float remain, out float total, out _) || remain <= 0f)
                    {
                        offBar.RemoveAt(i);
                        changed = true;
                        continue;
                    }
                    if (total > 0f && total != e.TotalSeconds && ct.Get(e.CooldownKey) is { Start: not 0 })
                        e.TotalSeconds = total;
                    e.RemainSeconds = remain;
                    int dKey = DisplayKeyOf(remain);
                    if (dKey != e.DisplayKey)
                    {
                        e.DisplayKey = dKey;
                        e.DisplayText = FormatCooldown(remain, dKey);
                        changed = true;
                    }
                    offBar[i] = e;
                }
                SortOffBarAscending();
            }
        }

        if (changed) VisualVersion++;
        return alerts.Count > 0 || offBar.Count > 0;
    }

    /// <summary>Rebuilds the inactive-page cooldown entries from <see cref="ServerKeyTable"/> and <see cref="SkillCooltimes"/>.</summary>
    public void RebuildOffBar()
    {
        int prevCount = offBar.Count;
        offBar.Clear();
        if (!InactiveBarEnabled)
        {
            if (prevCount > 0) VisualVersion++;
            return;
        }
        var table = serverKeys();
        var ct = cooltimes();
        if (table == null || ct == null || table.Locked || table.PageCount <= 1)
        {
            if (prevCount > 0) VisualVersion++;
            return;
        }

        int curPage = table.CurrentPage;
        activePageKeys.Clear();
        activePageSkills.Clear();
        for (int s = 0; s < Hud.MainPlayerInfoController.SlotCount; s++)
        {
            var e = table.Entry(curPage, s);
            if (e.SkillId <= 0) continue;
            uint sid = (uint)e.SkillId;
            activePageSkills.Add(sid);
            if (skills(sid) is { } sd) activePageKeys.Add(sd.CooldownKey);
        }

        uint nowServer = serverTickMs();
        seenOffBarKeys.Clear();
        for (int p = 0; p < table.PageCount; p++)
        {
            if (p == curPage) continue;
            for (int s = 0; s < Hud.MainPlayerInfoController.SlotCount; s++)
            {
                if (offBar.Count >= MaxOffBar) break;
                var entry = table.Entry(p, s);
                if (entry.SkillId <= 0) continue;
                uint sid = (uint)entry.SkillId;
                if (activePageSkills.Contains(sid)) continue;
                if (skills(sid) is not { } sd || !sd.Condition.UseCoolDownShowUI) continue;
                ulong key = sd.CooldownKey;
                if (activePageKeys.Contains(key) || !seenOffBarKeys.Add(key)) continue;
                if (!ct.Remain(sid, ignoreCombo: true, nowServer, out float remain, out float total, out _) || remain <= 0f)
                    continue;
                // Match SkillSlotState.CooldownDuration(): prefer skill's base cooldown; only use ct.Total when Start != 0
                float baseTotal = levelCooldown(sid) ?? 0f;
                float duration = baseTotal > 0f ? baseTotal
                    : (ct.Get(key) is { Start: not 0 } && total > 0f ? total : remain);
                int dKey = DisplayKeyOf(remain);
                offBar.Add(new OffBarCooldownEntry
                {
                    SkillId = sid,
                    CooldownKey = key,
                    PageNumber = p + 1,
                    IconPath = sd.Icon ?? "",
                    TotalSeconds = duration > 0f ? duration : remain,
                    RemainSeconds = remain,
                    DisplayKey = dKey,
                    DisplayText = FormatCooldown(remain, dKey),
                });
            }
        }
        SortOffBarAscending();
        if (offBar.Count != prevCount || offBar.Count > 0) VisualVersion++;
    }

    SkillData ResolveSkillForKey(ulong key)
    {
        uint low = (uint)key;
        if (low != 0 && skills(low) is { } direct) return direct;
        uint group = (uint)(key >> 32);
        if (group == 0) return null;
        var table = serverKeys();
        if (table == null) return null;
        for (int p = 0; p < table.PageCount; p++)
        {
            for (int s = 0; s < Hud.MainPlayerInfoController.SlotCount; s++)
            {
                int sid = table.Entry(p, s).SkillId;
                if (sid <= 0) continue;
                if (skills((uint)sid) is { } sd && sd.CooldownGroupId == group) return sd;
            }
        }
        return null;
    }

    static bool KeyMatchesGroup(ulong a, ulong b)
    {
        uint ga = (uint)(a >> 32);
        return ga != 0 && ga == (uint)(b >> 32);
    }

    void SortOffBarAscending()
    {
        for (int i = 1; i < offBar.Count; i++)
        {
            var cur = offBar[i];
            int j = i - 1;
            while (j >= 0 && offBar[j].RemainSeconds > cur.RemainSeconds)
            {
                offBar[j + 1] = offBar[j];
                j--;
            }
            offBar[j + 1] = cur;
        }
    }

    // Pre-cached cooldown strings so per-frame countdown ticks allocate 0 B
    static readonly string[] TenthStrings = BuildTenthStrings();
    static readonly string[] SecStrings = BuildUnitStrings(60, "s");
    static readonly string[] MinStrings = BuildUnitStrings(60, "m");
    static readonly string[] PageStrings = { "P1", "P2", "P3", "P4", "P5", "P6", "P7", "P8", "P9" };

    static string[] BuildTenthStrings()
    {
        var arr = new string[50];
        for (int i = 0; i < arr.Length; i++)
            arr[i] = (i / 10).ToString(System.Globalization.CultureInfo.InvariantCulture) + "." + (i % 10).ToString(System.Globalization.CultureInfo.InvariantCulture) + "s";
        return arr;
    }

    static string[] BuildUnitStrings(int count, string suffix)
    {
        var arr = new string[count];
        for (int i = 0; i < count; i++)
            arr[i] = i.ToString(System.Globalization.CultureInfo.InvariantCulture) + suffix;
        return arr;
    }

    /// <summary>Pre-cached short page label ("P1".."P9") for 1-based page number (0 B).</summary>
    public static string PageLabel(int pageNumber) =>
        pageNumber >= 1 && pageNumber <= PageStrings.Length
            ? PageStrings[pageNumber - 1]
            : "P" + pageNumber.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Quantized display bucket for <paramref name="remainSeconds"/> so display text only updates when changed.</summary>
    public static int DisplayKeyOf(float remainSeconds)
    {
        if (remainSeconds <= 0f) return 0;
        if (remainSeconds < 5f)
        {
            int tenths = (int)MathF.Ceiling(remainSeconds * 10f);
            return tenths < 1 ? 1 : (tenths >= 50 ? 1005 : tenths);   // 1..49 -> "0.1s".."4.9s"
        }
        int secs = (int)MathF.Ceiling(remainSeconds);
        if (secs < 60) return 1000 + secs;                           // 1005..1059 -> "5s".."59s"
        int mins = (secs + 59) / 60;
        return 2000 + mins;                                          // 2001+ -> "1m", "2m", ...
    }

    /// <summary>Compact countdown label matching <see cref="DisplayKeyOf"/> (0 B for &lt; 60 min).</summary>
    public static string FormatCooldown(float remainSeconds, int displayKey)
    {
        if (displayKey <= 0) return "";
        if (displayKey < 50) return TenthStrings[displayKey];
        if (displayKey < 1060) return SecStrings[displayKey - 1000];
        int mins = displayKey - 2000;
        if ((uint)mins < (uint)MinStrings.Length) return MinStrings[mins];
        return mins.ToString(System.Globalization.CultureInfo.InvariantCulture) + "m";
    }
}
