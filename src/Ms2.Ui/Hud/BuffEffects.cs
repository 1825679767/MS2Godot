using System.Globalization;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Quest;
using Ms2.Ui.Skills;

namespace Ms2.Ui.Hud;

/// <summary>
/// ASEffect (client/ms2/aseffect.cpp:70-300): one buff icon, an "export_additional_effect" (component_v1's
/// scaleform.ms2.additional.Effect) the manager adds to its buff or debuff container. m_cooldown's timeline is the cooldown
/// ring: frames 0-29 the 500 ms appear, 30-149 the time used, 0x95 the end.
/// Intentional improvements over the original client:
/// <list type="bullet">
/// <item>Immediate timer text (default-on): remaining time displays on frame 1 instead of staying blank during the first
/// 500 ms appear frames (original ASEffect::Update returned early at aseffect.cpp:124-130).</item>
/// <item>Compact accurate timer formatting (default-on): uses 1-letter units ("59m", "23h", "1d") so 32 px icons never clip
/// "59min" to "59mi", shows "m:ss" for 1-9 min ("1:59" instead of truncated "1min"), and tenths ("4.9s") under 5.0 s
/// (original ASEffect::FormatRemain @0x1409b3d50).</item>
/// <item>Optional expiring pulse (Experimental -> Combat, off by default): gently pulses icon alpha under 3.0 s remaining.</item>
/// </list>
/// </summary>
public sealed class BuffEffect
{
    /// <summary>Remaining seconds threshold under which the optional expiring pulse activates.</summary>
    public const float ExpiringPulseThresholdSec = 3.0f;

    // Pre-cached short timer labels so all combat countdowns under 24h allocate 0 bytes.
    static readonly string[] TenthsCache = BuildTenths();
    static readonly string[] SecsCache = BuildRange(60, "s");
    static readonly string[] MinsSecsCache = BuildMinsSecs();
    static readonly string[] MinsCache = BuildRange(60, "m");
    static readonly string[] HoursCache = BuildRange(24, "h");

    static string[] BuildTenths()
    {
        var a = new string[50];
        for (int i = 1; i < a.Length; i++)
            a[i] = string.Create(CultureInfo.InvariantCulture, $"{i / 10}.{i % 10}s");
        return a;
    }

    static string[] BuildMinsSecs()
    {
        var a = new string[540]; // 1:00..9:59 (seconds 60..599)
        for (int i = 0; i < a.Length; i++)
        {
            int n = i + 60;
            int m = n / 60, s = n % 60;
            a[i] = string.Create(CultureInfo.InvariantCulture, $"{m}:{s:00}");
        }
        return a;
    }

    static string[] BuildRange(int count, string suffix)
    {
        var a = new string[count];
        for (int i = 0; i < count; i++) a[i] = i.ToString(CultureInfo.InvariantCulture) + suffix;
        return a;
    }

    readonly BuffEffectManager owner;
    UiHost Host => owner.Host;
    /// <summary>m_buff.</summary>
    public AdditionalBuff Buff { get; private set; }
    /// <summary>m_value: the AS object, null until BindChildren made it.</summary>
    public object Value { get; private set; }
    /// <summary>The icon as values, for a strip the engine draws (ours): in the place of <see cref="Value"/>, never beside it.</summary>
    public BuffIcon Icon { get; private set; }
    object cooldown, border, textField, countField;
    /// <summary>m_e0: the tooltip align; m_e4: the sort order; m_90: the add tick.</summary>
    public int TooltipAlign, SortOrder;
    public uint StartTime;
    /// <summary>m_e8 (still counting) and m_e9 (the icon needs a refresh).</summary>
    public bool IsTimed { get; private set; }
    bool iconDirty = true;
    /// <summary>m_94, the remain text's 100 ms Unk_IntervalTimer.</summary>
    ulong lastText;
    bool textTimerStarted;
    /// <summary>The remain text on the field as its <see cref="RemainKey"/>, -1 when the field holds another text: the 100 ms
    /// timer sets the text only when it changes (the same text set again draws the same; it cost a format and an AS set).</summary>
    long shownRemain = -1;
    /// <summary>Quantized alpha step (0..20, where 20 = 1.0) currently applied for the optional expiring pulse.</summary>
    int appliedAlphaStep = 20;

    /// <summary>The icon's m_textField (for copying text format onto overflow badges).</summary>
    internal AsTextField TextFieldObj => textField as AsTextField;

    /// <summary>The ctor @0x1409b2d70.</summary>
    public BuffEffect(BuffEffectManager owner, AdditionalBuff buff)
    {
        this.owner = owner;
        Buff = buff;
        IsTimed = buff.IsActive;
    }

    /// <summary>IsLoaded @0x1409b3300: the value is an object (or the icon is one of a <see cref="BuffStrip"/>).</summary>
    public bool IsLoaded => Value is AsObject || Icon != null;

    /// <summary>The time left in ticks, as large as can be without an end.</summary>
    internal long TimeLeft => Buff.RemainOverride == null && Buff.StartTick == Buff.EndTick ? long.MaxValue : Buff.RemainTicks;

    /// <summary>IsBuffType @0x1409b37e0.</summary>
    public bool IsBuffType => Buff.LevelData.IsBuff;

    /// <summary>BindChildren @0x1409b2fb0: CreateObject("export_additional_effect"), its m_cooldown, m_buffBorder,
    /// m_textField and m_textCountField, the member function GetTooltipCallback (Effect.getTooltipData calls it), and
    /// FUN_1422c6380 (TooltipManager.registerMouseEvent).</summary>
    public void BindChildren()
    {
        if (IsLoaded) return;
        if (owner.Strip is { } strip)
        {
            Icon = strip.Add(!IsBuffType, GetTooltip);
            return;
        }
        var cls = Host.RT.GetClass("export_additional_effect");
        if (cls == null) return;
        object v = null;
        Host.RT.Guard("create export_additional_effect", () => v = Host.RT.Construct(cls, Array.Empty<object>()));
        if (v is not AsObject) return;
        Value = v;
        cooldown = Host.Get(v, "m_cooldown");
        border = Host.Get(v, "m_buffBorder");
        textField = Host.Get(v, "m_textField");
        countField = Host.Get(v, "m_textCountField");
        Host.Set(v, "GetTooltipCallback", new AsPlainFunction(Host.RT, new NativeMethod("GetTooltipCallback", (_, _) => Host.ToAs(GetTooltip()))));
        TooltipManager("registerMouseEvent");
    }

    /// <summary>The dtor @0x1409b2ec0 (the last reference goes when RemoveEffect drops it): FUN_1422c63f0
    /// (TooltipManager.unregisterMouseEvent) and clearIcon when loaded.</summary>
    public void Release()
    {
        if (Icon != null) { Icon.Remove(); return; }
        if (!IsLoaded) return;
        TooltipManager("unregisterMouseEvent");
        Host.Invoke(Value, "clearIcon");
    }

    /// <summary>Lets the icon go but not the effect: the next Update attaches it again, on the side that draws then.</summary>
    internal void Unload()
    {
        Release();
        Value = cooldown = border = textField = countField = null;
        Icon = null;
        iconDirty = true;
        shownRemain = -1;
        stoppedFrame = -1;
        appliedAlphaStep = 20;
    }

    internal void Show(bool on)
    {
        if (Icon != null) Icon.Visible = on;
        else Host.SetVisible(Value, on);
    }

    internal void MoveTo(int x, int y)
    {
        if (Icon != null) { Icon.MoveTo(x, y); return; }
        Host.Set(Value, "x", x);
        Host.Set(Value, "y", y);
    }

    void SetText(string text)
    {
        if (Icon != null) Icon.Text = text;
        else Host.Set(textField, "text", text);
    }

    void SetAlpha(double alpha)
    {
        if (Icon != null) Icon.Alpha = alpha;
        else if (Value is AsDisplayObject d) d.alpha = alpha;
    }

    void TooltipManager(string method)
    {
        if (Host.RT.GetClass("scaleform.ms2.manager.TooltipManager") is { } tm) Host.Invoke(tm, method, Value);
    }

    /// <summary>SetBuff @0x1409b3740.</summary>
    public void SetBuff(AdditionalBuff buff)
    {
        Buff = buff;
        iconDirty = true;
        IsTimed = buff.IsActive;
    }

    /// <summary>
    /// Update @0x1409b3330 (loaded and timed only): UpdateIcon; the first 500 ms after the add plays appear frames
    /// elapsed*60/1000 on m_cooldown while still displaying remaining time immediately for timed effects; an effect without
    /// a span (start == end) or with a hidden buff icon holds frame 0x1e with no text; else while time is left frame
    /// 30 + 120 * used / total and, every 100 ms (or immediately when blank), the remain text; then not timed, frame 0x95
    /// and no text.
    /// STILL-OPEN: frame 0 (the first 17 ms) goes through the AS gotoAndStop, which clamps it to the first frame.
    /// </summary>
    public void Update(uint nowMs)
    {
        if (!IsLoaded || !IsTimed) return;
        UpdateIcon();
        uint elapsed = nowMs - StartTime;
        bool appear = !Buff.ImmediateTimer && elapsed < 500;
        if ((Buff.RemainOverride == null && Buff.StartTick == Buff.EndTick) || Buff.LevelData.IsHideBuffIcon)
        {
            GotoFrame(appear ? (int)(elapsed * 60 / 1000) : 0x1e);
            RestoreAlpha();
            return;
        }
        float remain = Buff.RemainTicks * 0.001f;           // FUN_14028d280
        if (remain > 0f)
        {
            if (appear)
            {
                GotoFrame((int)(elapsed * 60 / 1000));
            }
            else
            {
                float total = Buff.Duration * 0.001f;
                GotoFrame((int)(30f + 120f * (total - remain) / total));
            }
            if (shownRemain == -1 || !textTimerStarted || nowMs - lastText >= 100)
            {
                textTimerStarted = true;
                lastText = nowMs;
                long key = RemainKey(remain);
                if (key != shownRemain)
                {
                    SetText(FormatRemainText(remain));
                    shownRemain = key;
                }
            }
            if (owner.ExpiringPulse && remain < ExpiringPulseThresholdSec)
                ApplyPulseAlpha(remain);
            else
                RestoreAlpha();
            return;
        }
        IsTimed = false;
        GotoFrame(0x95);
        SetText("");
        shownRemain = -1;
        RestoreAlpha();
    }

    void ApplyPulseAlpha(float remain)
    {
        // Gentle 2 Hz pulse between 0.45 and 1.00 alpha, quantized to 0.05 steps to avoid needless display marks.
        double wave = 0.725 + 0.275 * Math.Sin(remain * Math.PI * 4.0);
        int step = Math.Clamp((int)Math.Round(wave * 20.0), 9, 20);
        if (step == appliedAlphaStep) return;
        appliedAlphaStep = step;
        SetAlpha(step * 0.05);
    }

    /// <summary>Restores icon alpha back to 1.0 when not pulsing (no-op if already 1.0).</summary>
    internal void RestoreAlpha()
    {
        if (appliedAlphaStep == 20) return;
        appliedAlphaStep = 20;
        SetAlpha(1.0);
    }

    /// <summary>The frame the last gotoAndStop put the ring clip on (stopped there, so it holds), -1 before one.</summary>
    int stoppedFrame = -1;

    /// <summary>The ring clip to <paramref name="frame"/>: nothing when it was stopped there (a held frame, 0x1e of a no-ring
    /// effect, costs no AS property read per frame), else gotoAndStop unless the clip is on it already.</summary>
    void GotoFrame(int frame)
    {
        if (Icon != null) { Icon.Frame = frame; return; }
        if (frame == stoppedFrame) return;
        if ((int)Rt.ToNumber(Host.Get(cooldown, "currentFrame")) != frame)
        {
            Host.Invoke(cooldown, "gotoAndStop", frame);
            stoppedFrame = frame;
        }
    }

    /// <summary>IsOwnerAlive @0x1409b3840: false without a buff, when IsUpperTargetId(owner) is 1, or when
    /// IsUpperTargetId(caster) is 0.</summary>
    public bool IsOwnerAlive => Buff != null && !owner.IsUpperTargetId(Buff.OwnerId) && owner.IsUpperTargetId(Buff.CasterId);

    /// <summary>UpdateIcon @0x1409b3a20 (loaded, icon dirty): the border "none" for a buff, else "yellow" when
    /// <see cref="IsOwnerAlive"/>, else "red"; the overlap count above 1; no remain text; setIcon(icon).</summary>
    void UpdateIcon()
    {
        if (!IsLoaded || !iconDirty) return;
        string count = Buff.OverlapCount > 1 ? Buff.OverlapCount.ToString(CultureInfo.InvariantCulture) : "";
        if (Icon != null)
        {
            Icon.Border = Buff.LevelData.IsBuff ? BuffBorder.None : IsOwnerAlive ? BuffBorder.Yellow : BuffBorder.Red;
            Icon.Count = count;
            Icon.Text = "";
            Icon.Picture = Buff.LevelData.Icon;
            shownRemain = -1;
            iconDirty = false;
            return;
        }
        string frame = Buff.LevelData.IsBuff ? "none" : IsOwnerAlive ? "yellow" : "red";
        Host.Invoke(border, "gotoAndStop", frame);
        Host.Set(countField, "text", count);
        Host.Set(textField, "text", "");
        shownRemain = -1;
        Host.Invoke(Value, "setIcon", Buff.LevelData.Icon);
        iconDirty = false;
    }

    /// <summary>
    /// Change key matching <see cref="FormatRemainText"/>'s display buckets so <c>m_textField</c> is only written when the
    /// rendered text actually changes.
    /// </summary>
    public static long RemainKey(float seconds)
    {
        if (seconds < 5f) return (uint)Math.Clamp((int)(seconds * 10f), 1, 49);
        int n = (int)seconds;
        if (n >= 86400) return (5L << 32) | (uint)(n / 86400);
        if (n >= 3600) return (4L << 32) | (uint)(n / 3600);
        if (n >= 600) return (3L << 32) | (uint)(n / 60);
        if (n >= 60) return (2L << 32) | (uint)n;
        return (1L << 32) | (uint)n;
    }

    /// <summary>
    /// Compact, accurate remain timer (improving on retail FormatRemain @0x1409b3d50):
    /// <list type="bullet">
    /// <item>&gt;= 1 day: "{d}d" (e.g. "2d")</item>
    /// <item>1-23 hours: "{h}h" (e.g. "23h")</item>
    /// <item>10-59 minutes: "{m}m" (e.g. "59m", never cramped "59mi")</item>
    /// <item>1-9 minutes: "{m}:{ss}" (e.g. "1:59" instead of truncated "1min")</item>
    /// <item>5-59 seconds: "{s}s" (e.g. "5s", "59s")</item>
    /// <item>&lt; 5.0 seconds: "{0.1}s" (e.g. "4.9s", "0.4s")</item>
    /// </list>
    /// </summary>
    public static string FormatRemainText(float seconds)
    {
        if (seconds < 5f) return TenthsCache[Math.Clamp((int)(seconds * 10f), 1, 49)];
        int n = (int)seconds;
        if (n >= 86400) return (n / 86400).ToString(CultureInfo.InvariantCulture) + "d";
        if (n >= 3600)
        {
            int h = n / 3600;
            return (uint)h < (uint)HoursCache.Length ? HoursCache[h] : h.ToString(CultureInfo.InvariantCulture) + "h";
        }
        if (n >= 600) return MinsCache[n / 60];
        if (n >= 60) return MinsSecsCache[n - 60];
        return SecsCache[n];
    }

    /// <summary>
    /// Whether a boss/monster debuff counts as a raid/shared debuff or boss mechanic under the optional "Mine + raid"
    /// filter: keeps boss/self/non-PC-cast mechanics, Category 9 / Priority debuffs, CC/shield/invincible states, and
    /// shared combat-impact stat/vulnerability debuffs (defense shred, damage-taken amplification, resistance/evasion/attack
    /// reduction), while filtering out other players' personal DoTs.
    /// </summary>
    public static bool IsRaidOrSharedDebuff(AdditionalBuff buff, Func<int, bool> isPcCaster = null)
    {
        if (buff?.LevelData is not { } lv) return false;
        if (buff.CasterId == buff.OwnerId || buff.CasterId == 0) return true;
        if (isPcCaster != null && !isPcCaster(buff.CasterId)) return true;
        if (lv.Parent?.Category == 9 || lv.Priority != 0) return true;
        if (lv.Stun != 0 || lv.ConfusionMove != 0 || lv.SkillUseDisable != 0
            || lv.HasShieldGauge || lv.SuperArmor != 0 || lv.Invincible != 0) return true;
        if (lv.SpecialAbilities is { Count: > 0 } sa)
        {
            foreach (var kv in sa)
                if (IsRaidSpecialAbility(kv.Key)) return true;
        }
        return false;
    }

    /// <summary>SpecialAbility IDs (1-based rows of table/specialAbilityStringTable.xml / Gms2SpecialAbilities.DefaultRows)
    /// that affect the whole party's damage or survival against a boss. The GMS2 rows have some of them under other numbers
    /// (Gms2SpecialAbilities: 224 and up); their 171, 175 and 176 (socket unlock chance, survival experience) are abilities no
    /// visible debuff of that data has.</summary>
    static bool IsRaidSpecialAbility(int id) => id is
        17 or                               // receivedhealincrease (healing reduction)
        28 or 29 or 30 or 31 or 32 or 33 or // elemental damage reduce / vulnerability
        37 or 38 or                         // near/long distance damage reduce / vulnerability
        119 or 188 or                       // atpRate, atp (attack power)
        120 or 189 or                       // evpRate, evp (evasion)
        122 or 192 or                       // carRate, car (crit evasion)
        123 or 193 or                       // nddRate, ndd (defense shred: Shield Toss, Static Flash, ...)
        125 or 126 or 195 or 196 or         // papRate, mapRate, pap, map (boss physical/magical attack)
        127 or 128 or 197 or 198 or         // parRate, marRate, par, mar (physical/magical resistance)
        171 or 175 or 176 or                // defensive_damageV, defensive_physicaldamage, defensive_magicaldamage (Decay, Smiting Aura, ...)
        224 or 225 or 227 or 228 or         // GMS2 rows: atpRate, evpRate, carRate, nddRate
        230 or 231 or 232 or 233 or         // GMS2 rows: papRate, mapRate, parRate, marRate
        238 or 239 or 240 or                // GMS2 rows: defensive_damageV, defensive_physicaldamage, defensive_magicaldamage
        177 or 178;                         // offensive_physicaldamage, offensive_magicaldamage

    /// <summary>GetTooltip @0x1409b3950: ASTooltip(2).FUN_1409e2750(level, m_e0, GetRemainTicks).</summary>
    AsTooltip GetTooltip() => BuffTooltip.Build(owner.Model.Tables, Buff.LevelData, TooltipAlign, Buff.RemainTicks);
}

/// <summary>Where a row of a <see cref="BuffStrip"/> stands instead of the movie's place (ours): the corner of its first icon in the
/// clip's space, how large it is drawn, the least size of its texts in stage units, and its shape. The first icon is in the bottom
/// row; the others go to the right or to the left of it.</summary>
public readonly record struct BuffRowPlace(double X, double Y, double Scale, float LeastText, int Columns, int Rows, bool Leftward);

/// <summary>
/// ASEffectManager (aseffect.cpp:325-560) over a panel's effect clip: a buff container (A) and a debuff container (B), each
/// effect attached on the first Update after its add, laid out in rows of <see cref="Columns"/> 42 px apart.
/// Intentional improvements over the original client:
/// <list type="bullet">
/// <item>Key-overwrite leak fix (default-on): AddEffect detaches and releases any existing effect at the same key instead of
/// orphaning its Flash clip in the container/list (original ASEffectManager::AddEffect @0x1409b5940).</item>
/// <item>+N overflow badge (default-on): displays a compact "+N" indicator when active icons exceed <see cref="Max"/>
/// (original ASEffectManager::Layout @0x1409b5f10 silently hid extras).</item>
/// <item>Optional expiring pulse &amp; 3-way boss debuff filter (Experimental -> Combat, off / Default by default).</item>
/// </list>
/// </summary>
public sealed class BuffEffectManager
{
    static readonly string[] OverflowCache = BuildOverflowCache();
    static string[] BuildOverflowCache()
    {
        var a = new string[65];
        for (int i = 1; i < a.Length; i++) a[i] = "+" + i.ToString(CultureInfo.InvariantCulture);
        return a;
    }

    public readonly UiHost Host;
    public readonly UiModel Model;
    readonly object overflowA, overflowB, a, b;
    AsSprite pillA, pillB;
    AsTextField badgeA, badgeB;
    int shownOverflowA, shownOverflowB;
    /// <summary>m_a0 the effects' tooltip align, m_a4 the most shown, m_ac the columns, m_b0 rows go up, m_b1 hide effects
    /// whose owner is not alive.</summary>
    public int TooltipAlign = 7, Max = 10, Columns = 0x14;
    public bool Up, Filter;
    /// <summary>Optional expiring icon pulse under 3.0 s remaining (Experimental -> Combat, off by default).</summary>
    public bool ExpiringPulse { get; private set; }
    /// <summary>Optional 3-way debuff filter override (Experimental -> Combat, Default follows <see cref="Filter"/>).</summary>
    public CombatOptions.BossDebuffFilterMode FilterOverride { get; private set; }
    bool dirty = true;
    /// <summary>m_b8, by key. STILL-OPEN: the client's CAtlMap hash order decides the attach order (so the order of effects
    /// with the same sort order); here it is the Dictionary's.</summary>
    readonly Dictionary<int, BuffEffect> effects = new();
    /// <summary>m_100 (buffs) and m_110 (debuffs), by sort order.</summary>
    readonly List<BuffEffect> buffs = new(), debuffs = new();
    /// <summary>GetTickCountMs2.</summary>
    public Func<uint> TickMs = () => 0;
    /// <summary>IsUpperTargetId.</summary>
    public Func<int, bool> IsUpperTargetId = _ => false;
    /// <summary>Optional predicate returning true when a caster object ID is a player character (used by Mine + raid filter).</summary>
    public Func<int, bool> IsPcCaster;

    /// <summary>How many active buff icons are currently hidden past <see cref="Max"/>.</summary>
    public int BuffOverflow => shownOverflowA;
    /// <summary>How many active debuff icons are currently hidden past <see cref="Max"/>.</summary>
    public int DebuffOverflow => shownOverflowB;
    /// <summary>The "+N" overflow badge text field for buffs (created lazily on first overflow; null if never overflowed).</summary>
    public AsTextField BuffOverflowBadge => badgeA;
    /// <summary>The "+N" overflow badge text field for debuffs (created lazily on first overflow; null if never overflowed).</summary>
    public AsTextField DebuffOverflowBadge => badgeB;

    /// <summary>The keys of the effects held (m_b8), in no order.</summary>
    public IEnumerable<int> Keys => effects.Keys;
    /// <summary>The buffs of the effects held, in no order.</summary>
    public IEnumerable<Skills.AdditionalBuff> Held { get { foreach (var e in effects.Values) if (e.Buff != null) yield return e.Buff; } }
    /// <summary>Whether an effect of additional effect <paramref name="id"/> is held and attached (drawn in a container).</summary>
    public bool ShowsId(uint id)
    {
        foreach (var e in effects.Values)
            if (e.IsLoaded && (e.Buff?.Id == id || e.Buff?.LevelData?.Parent?.Id == id)) return true;
        return false;
    }
    /// <summary>The buff (A) and debuff (B) containers.</summary>
    public object ContainerA => a;
    public object ContainerB => b;
    /// <summary>Whether a child of the clip belongs to the buffs, or to the debuffs: the icons' container or its badge's.</summary>
    public bool IsBuffSide(object child) => child == a || child == overflowA;
    public bool IsDebuffSide(object child) => child == b || child == overflowB;

    /// <summary>The ctor @0x1409b5200: two flash.display.MovieClip containers added to the clip (preceded by two sibling
    /// containers for "+N" overflow badges so ContainerA/B stay the last two children and hold only icon clips).</summary>
    public BuffEffectManager(UiHost host, UiModel model, object clip)
    {
        Host = host;
        Model = model;
        overflowA = NewClip();
        overflowB = NewClip();
        a = NewClip();
        b = NewClip();
        Host.Invoke(clip, "addChild", overflowA);
        Host.Invoke(clip, "addChild", overflowB);
        Host.Invoke(clip, "addChild", a);
        Host.Invoke(clip, "addChild", b);
    }

    object NewClip()
    {
        object v = null;
        if (Host.RT.GetClass("flash.display.MovieClip") is { } cls)
            Host.RT.Guard("create MovieClip", () => v = Host.RT.Construct(cls, Array.Empty<object>()));
        return v;
    }

    /// <summary>The strip the engine draws the icons of (ours), null while they are the movie's.</summary>
    public BuffStrip Strip { get; private set; }
    int posAx, posAy, posBx, posBy;

    /// <summary>
    /// Gives the icons to <paramref name="strip"/>, or back to the movie with null, also while effects run: every shown effect
    /// changes sides in the order the rows have (the effects' map has another one), with its time and its start as they were. The
    /// "+N" of hidden icons stays the movie's own object on both sides.
    /// </summary>
    public void SetStrip(BuffStrip strip)
    {
        if (Strip == strip) return;
        walk.Clear();
        walk.AddRange(buffs);
        walk.AddRange(debuffs);
        foreach (var e in walk)
        {
            Detach(e);
            e.Unload();
        }
        Strip = strip;
        PlaceRow(debuffs: false);
        PlaceRow(debuffs: true);
        foreach (var e in walk) Attach(e);
        walk.Clear();
        dirty = true;
    }

    /// <summary>SetPosA / SetPosB: the containers' positions.</summary>
    public void SetPosA(int x, int y)
    {
        (posAx, posAy) = (x, y);
        Host.Set(a, "x", x); Host.Set(a, "y", y);
        PlaceRow(debuffs: false);
    }
    public void SetPosB(int x, int y)
    {
        (posBx, posBy) = (x, y);
        Host.Set(b, "x", x); Host.Set(b, "y", y);
        PlaceRow(debuffs: true);
    }

    BuffRowPlace? placeA, placeB;

    /// <summary>Another place and shape for a row of the strip's icons (ours), null for the movie's. The movie's own icons never
    /// take it.</summary>
    public void PlaceStrip(bool debuffs, BuffRowPlace? place)
    {
        ref var at = ref (debuffs ? ref placeB : ref placeA);
        if (at == place) return;
        at = place;
        PlaceRow(debuffs);
        dirty = true;
    }

    BuffRowPlace? together;
    int togetherMost;

    /// <summary>One place for the buffs and the debuffs of the strip (ours), null for a place each. At most <paramref name="most"/>
    /// icons show, the debuffs first and each kind by the time it has left; the "+N" counts the rest of both. The debuffs are
    /// the upper rows and the buffs the lower ones while the shape has room for that.</summary>
    public void PlaceTogether(BuffRowPlace? place, int most = 0)
    {
        if (together == place && togetherMost == most) return;
        (together, togetherMost) = (place, most);
        PlaceRow(debuffs: false);
        PlaceRow(debuffs: true);
        dirty = true;
    }

    /// <summary>How many icons would show with room for all.</summary>
    public int Active
    {
        get
        {
            int n = 0;
            foreach (var e in buffs) if (e.IsTimed) n++;
            foreach (var e in debuffs) if (e.IsTimed && ShowDebuff(e)) n++;
            return n;
        }
    }

    /// <summary>The place in force: only the strip's icons have one of their own.</summary>
    BuffRowPlace? PlaceOf(bool debuffs) => Strip == null ? null : together ?? (debuffs ? placeB : placeA);

    void PlaceRow(bool debuffs)
    {
        var at = PlaceOf(debuffs) ?? new BuffRowPlace(debuffs ? posBx : posAx, debuffs ? posBy : posAy, 1, 0, Columns, 0, false);
        Strip?.MoveRow(debuffs, at.X, at.Y, at.Scale, at.LeastText);
        var over = debuffs ? overflowB : overflowA;
        Host.Set(over, "x", at.X); Host.Set(over, "y", at.Y);
        Host.Set(over, "scaleX", at.Scale); Host.Set(over, "scaleY", at.Scale);
    }

    /// <summary>SetFilter @0x1409b58f0.</summary>
    public void SetFilter(bool filter)
    {
        if (Filter == filter) return;
        dirty = true;
        Filter = filter;
    }

    /// <summary>Sets the optional 3-way debuff filter override live (Experimental -> Combat).</summary>
    public void SetFilterOverride(CombatOptions.BossDebuffFilterMode mode)
    {
        if (FilterOverride == mode) return;
        FilterOverride = mode;
        dirty = true;
    }

    /// <summary>Enables or disables the optional expiring icon pulse live (Experimental -> Combat).</summary>
    public void SetExpiringPulse(bool on)
    {
        if (ExpiringPulse == on) return;
        ExpiringPulse = on;
        if (!on)
            foreach (var e in effects.Values) e.RestoreAlpha();
    }

    /// <summary>The font of the icons' texts where there is no icon of the movie's (a host without it).</summary>
    public string IconFont { get; init; }

    /// <summary>The effects Update walks, copied into one reused list (an AS3 call in the walk may reach the map).</summary>
    readonly List<BuffEffect> walk = new();

    /// <summary>Update @0x1409b5610: attach the unloaded effects, update the timed ones, then lay both lists out when one
    /// stopped or anything changed. Runs per frame for every shown strip: allocates nothing once the walk list has grown.</summary>
    public void Update()
    {
        uint now = TickMs();
        walk.Clear();
        walk.AddRange(effects.Values);
        for (int i = 0; i < walk.Count; i++)
        {
            var e = walk[i];
            if (!e.IsLoaded) Attach(e);
            if (!e.IsTimed) continue;
            e.Update(now);
            if (!e.IsTimed) dirty = true;
        }
        walk.Clear();
        if (!dirty) return;
        if (Strip != null && together is { } one) LayoutTogether(one);
        else
        {
            Layout(buffs, isDebuff: false);
            Layout(debuffs, isDebuff: true);
        }
        Strip?.Settle();
        dirty = false;
    }

    /// <summary>AddEffect @0x1409b5940 with the original key-overwrite leak fixed: detaches and releases any existing
    /// effect already at <paramref name="buff"/>'s key before inserting the new one.</summary>
    public void AddEffect(AdditionalBuff buff)
    {
        if (effects.ContainsKey(buff.Key)) RemoveEffect(buff.Key);
        var e = new BuffEffect(this, buff) { TooltipAlign = TooltipAlign, StartTime = TickMs(), SortOrder = buff.SortOrder };
        effects[buff.Key] = e;
    }

    /// <summary>UpdateEffect @0x1409b5aa0.</summary>
    public void UpdateEffect(AdditionalBuff buff)
    {
        if (effects.TryGetValue(buff.Key, out var e)) e.SetBuff(buff);
        dirty = true;
    }

    /// <summary>RemoveEffect @0x1409b5b60: detach a loaded effect, then drop it (its dtor).</summary>
    public void RemoveEffect(int key)
    {
        if (!effects.Remove(key, out var e)) return;
        Detach(e);   // also one whose icon was let go with the strip (SetStrip): it is still in its row
        e.Release();
    }

    /// <summary>Clear @0x1409b5c20.</summary>
    public void Clear()
    {
        foreach (var key in effects.Keys.ToList()) RemoveEffect(key);
        if (badgeA != null) badgeA.SetVisible(false);
        if (pillA != null) pillA.SetVisible(false);
        if (badgeB != null) badgeB.SetVisible(false);
        if (pillB != null) pillB.SetVisible(false);
        shownOverflowA = shownOverflowB = 0;
    }

    /// <summary>InsertSorted @0x1409b5d10: after the last effect whose sort order is not below the new one's.</summary>
    static void InsertSorted(List<BuffEffect> list, BuffEffect e)
    {
        int i = list.Count;
        while (i > 0 && list[i - 1].SortOrder < e.SortOrder) i--;
        list.Insert(i, e);
    }

    bool ShowDebuff(BuffEffect e) => FilterOverride switch
    {
        CombatOptions.BossDebuffFilterMode.All => true,
        CombatOptions.BossDebuffFilterMode.MineOnly => e.IsOwnerAlive,
        CombatOptions.BossDebuffFilterMode.MineAndRaid => e.IsOwnerAlive || BuffEffect.IsRaidOrSharedDebuff(e.Buff, IsPcCaster),
        _ => !Filter || e.IsOwnerAlive,
    };

    /// <summary>Layout @0x1409b5f10: hide the effects that stopped (and debuffs excluded by the active filter); show
    /// the first <see cref="Max"/> others at (col * 42, row * 42), rows going up with <see cref="Up"/>; display a "+N"
    /// overflow badge when eligible effects exceed <see cref="Max"/>.</summary>
    void Layout(List<BuffEffect> list, bool isDebuff)
    {
        int shown = 0, overflow = 0, max = Max, columns = Columns, step = 0x2a;
        if (PlaceOf(isDebuff) is { } place)
        {
            // the "+N" has the last of its places when not all find one: nothing may stand outside them
            int all = 0;
            foreach (var e in list) if (e.IsTimed && (!isDebuff || ShowDebuff(e))) all++;
            max = place.Columns * place.Rows;
            if (all > max) max--;
            (columns, step) = (place.Columns, place.Leftward ? -0x2a : 0x2a);
        }
        for (int i = 0; i < list.Count; i++)
        {
            var e = list[i];
            if (!e.IsTimed || (isDebuff && !ShowDebuff(e)))
            {
                e.Show(false);
                continue;
            }
            if (shown < max)
            {
                int col = shown % columns, row = shown / columns;
                e.Show(true);
                e.MoveTo(col * step, Up ? row * -0x2a : row * 0x2a);
                shown++;
            }
            else
            {
                e.Show(false);
                overflow++;
            }
        }
        UpdateOverflowBadge(isDebuff, list, shown, overflow, columns, step);
    }

    readonly List<BuffEffect> soonest = new();

    /// <summary>Fills <see cref="soonest"/> with a row's shown effects, the one that ends first in front; one without an end is last.</summary>
    void SortByTimeLeft(List<BuffEffect> list, bool isDebuff)
    {
        soonest.Clear();
        foreach (var e in list)
        {
            if (!e.IsTimed || isDebuff && !ShowDebuff(e)) { e.Show(false); continue; }
            long left = e.TimeLeft;
            int i = soonest.Count;
            while (i > 0 && soonest[i - 1].TimeLeft > left) i--;
            soonest.Insert(i, e);
        }
    }

    void LayoutTogether(in BuffRowPlace place)
    {
        int columns = place.Columns, step = place.Leftward ? -0x2a : 0x2a, cells = columns * place.Rows, all = Active;
        int most = Math.Min(togetherMost, all > cells ? cells - 1 : cells), used = Math.Min(all, most) + (all > most ? 1 : 0);
        SortByTimeLeft(debuffs, isDebuff: true);
        int upper = Math.Min(soonest.Count, most), lower = used - upper;
        int rows = Math.Min(place.Rows, Math.Max((upper + columns - 1) / columns + (lower + columns - 1) / columns, (used + columns - 1) / columns));
        for (int i = 0; i < soonest.Count; i++)
        {
            soonest[i].Show(i < upper);
            if (i < upper) soonest[i].MoveTo(i % columns * step, (rows - 1 - i / columns) * -0x2a);
        }
        SortByTimeLeft(buffs, isDebuff: false);
        int cell = 0;       // from the lowest row up, over what the debuffs have left free
        for (int i = 0; i < Math.Max(soonest.Count, lower); i++, cell++)
        {
            if (i < lower) while ((rows - 1 - cell / columns) * columns + cell % columns < upper) cell++;
            int x = cell % columns * step, y = cell / columns * -0x2a;
            if (i < soonest.Count) soonest[i].Show(i < most - upper);
            if (i < most - upper && i < soonest.Count) soonest[i].MoveTo(x, y);
            else if (i == lower - 1 && all > most) (badgeX, badgeY) = (x, y);
        }
        soonest.Clear();
        PlaceOverflowBadge(isDebuff: false, buffs, all - Math.Min(all, most), badgeX, badgeY);
        PlaceOverflowBadge(isDebuff: true, debuffs, 0, 0, 0);
    }

    int badgeX, badgeY;

    void UpdateOverflowBadge(bool isDebuff, List<BuffEffect> list, int shown, int overflow, int columns, int step)
    {
        int row = shown / columns;
        PlaceOverflowBadge(isDebuff, list, overflow, shown % columns * step, Up ? row * -0x2a : row * 0x2a);
    }

    /// <summary>The "+N" in the cell at (<paramref name="x"/>, <paramref name="y"/>), gone with nothing left over.</summary>
    void PlaceOverflowBadge(bool isDebuff, List<BuffEffect> list, int overflow, int x, int y)
    {
        ref var pill = ref (isDebuff ? ref pillB : ref pillA);
        ref var badge = ref (isDebuff ? ref badgeB : ref badgeA);
        ref int last = ref (isDebuff ? ref shownOverflowB : ref shownOverflowA);
        if (overflow <= 0)
        {
            if (last != 0)
            {
                last = 0;
                if (badge != null) badge.SetVisible(false);
                if (pill != null) pill.SetVisible(false);
            }
            return;
        }
        if (badge == null) (pill, badge) = CreateOverflowBadge(isDebuff ? overflowB : overflowA, list);
        if (badge == null) { last = overflow; return; }
        double px = x + 2, py = y + 9;
        if (pill != null)
        {
            pill.x = px;
            pill.y = py;
            pill.SetVisible(true);
        }
        else
        {
            badge.x = px;
            badge.y = py;
        }
        badge.SetVisible(true);
        if (last != overflow)
        {
            last = overflow;
            string text = (uint)overflow < (uint)OverflowCache.Length
                ? OverflowCache[overflow]
                : "+" + overflow.ToString(CultureInfo.InvariantCulture);
            Host.Set(badge, "text", text);
        }
    }

    (AsSprite Pill, AsTextField Badge) CreateOverflowBadge(object container, List<BuffEffect> list)
    {
        if (container == null || Host.RT.GetClass("flash.text.TextField") is not { } cls) return (null, null);
        AsSprite pill = null;
        if (Host.RT.GetClass("flash.display.Sprite") is { } spCls)
        {
            object spObj = null;
            Host.RT.Guard("create overflow pill", () => spObj = Host.RT.Construct(spCls, Array.Empty<object>()));
            if (spObj is AsSprite sp)
            {
                pill = sp;
                var g = pill.graphics;
                g.beginFill(0x181818u, 0.85);
                g.lineStyle(Rt.Num(1), Rt.Uint(0xD4AF37u), Rt.Num(1));
                g.drawRoundRect(0, 0, 36, 20, 4, 4);
                g.endFill();
                Host.Set(pill, "mouseEnabled", false);
                Host.Set(pill, "mouseChildren", false);
                Host.Invoke(container, "addChild", pill);
            }
        }
        object obj = null;
        Host.RT.Guard("create overflow badge", () => obj = Host.RT.Construct(cls, Array.Empty<object>()));
        if (obj is not AsTextField tf) return (pill, null);
        AsTextField sample = null;
        for (int i = 0; i < list.Count; i++)
            if (list[i].TextFieldObj is { } s) { sample = s; break; }
        // a strip's icons have no text field: one of the movie's icons, never shown, gives its text's look
        if (sample == null && Strip != null && Host.RT.GetClass("export_additional_effect") is { } icon)
        {
            object v = null;
            Host.RT.Guard("create export_additional_effect", () => v = Host.RT.Construct(icon, Array.Empty<object>()));
            if (v is AsObject) sample = Host.Get(v, "m_textField") as AsTextField;
        }
        if (sample?.Symbol != null) tf.FromSymbol(sample.Symbol);
        else tf.antiAliasType = "normal";   // as the icons' texts are
        if (Host.RT.GetClass("flash.text.TextFormat") is { } fmtCls)
        {
            var fmt = (AsTextFormat)fmtCls.Construct();
            if (sample?.Format != null) fmt.MergeFrom(sample.Format);
            else fmt.font = IconFont;
            fmt.size = Rt.Num(12);
            fmt.color = Rt.Uint(0xFFE066u);
            fmt.align = "center";
            tf.Format = fmt;
        }
        tf.Box = new RectD(0, 0, 36, 20);
        Host.Set(tf, "selectable", false);
        Host.Set(tf, "mouseEnabled", false);
        Host.Invoke(pill ?? container, "addChild", tf);
        return (pill, tf);
    }

    /// <summary>Attach @0x1409b6170: BindChildren, then into container A and the buff list, or B and the debuff list. Ours: an icon that
    /// could not be made is asked for again with every update and keeps its one place in the list.</summary>
    void Attach(BuffEffect e)
    {
        e.BindChildren();
        if (e.IsBuffType)
        {
            if (e.Value is AsObject) Host.Invoke(a, "addChild", e.Value);
            if (!buffs.Contains(e)) InsertSorted(buffs, e);
        }
        else
        {
            if (e.Value is AsObject) Host.Invoke(b, "addChild", e.Value);
            if (!debuffs.Contains(e)) InsertSorted(debuffs, e);
        }
        dirty = true;
    }

    /// <summary>Detach @0x1409b6370.</summary>
    void Detach(BuffEffect e)
    {
        if (e.IsBuffType)
        {
            if (e.Value is AsObject) Host.Invoke(a, "removeChild", e.Value);
            buffs.Remove(e);
        }
        else
        {
            if (e.Value is AsObject) Host.Invoke(b, "removeChild", e.Value);
            debuffs.Remove(e);
        }
        dirty = true;
    }
}

/// <summary>ASTooltip::FUN_1409e2750 (astooltip.cpp:4978): the buff tooltip.</summary>
public static class BuffTooltip
{
    /// <summary>
    /// The name in #00AEFF (a debuff #FF4040) and a line break, then the description; for an effect with a duration, time
    /// left and a shown buff icon two line breaks and s_word_remain of the time left (FormatTimeSpan, every part; under a
    /// second s_common_millisec). The text tooltip class, delays 0, the align and max width 0x198. Null without a level.
    /// </summary>
    public static AsTooltip Build(GameTables t, AdditionalLevelData level, int align, uint remainTicks)
    {
        if (level == null) return null;
        uint id = level.Parent?.Id ?? 0;
        string name = t.AdditionalDescription(id, level.Level, "name");
        string text = ClientFormat.Format(level.IsBuff ? "<FONT color='#00AEFF'>{0}</FONT>\n" : "<FONT color='#FF4040'>{0}</FONT>\n", name);
        string desc = t.AdditionalDescription(id, level.Level, "tooltipDescription");
        if (remainTicks > 0 && level.DurationTick > 0 && !level.IsHideBuffIcon)
        {
            string time = FormatTimeSpan(t, (long)(remainTicks * 0.001f));
            if (time.Length == 0 && remainTicks < 1000)
                time = CommonFormat(t, "s_common_millisec", remainTicks / 1000f);
            string remain = ClientFormat.Format(t.Common("s_word_remain") ?? "", time);
            desc += ClientFormat.Format("\n\n{0}", remain);
        }
        var tip = new AsTooltip
        {
            ["tooltip"] = "export_common_tooltip_tooltipText",
            ["text"] = text + desc,
            ["onDelay"] = 0,
            ["offDelay"] = 0,
        };
        tip.SetTooltipAlign(align);
        tip["maxWidth"] = 0x198;
        return tip;
    }

    /// <summary>FormatTimeSpan (timeutil.cpp:371) with every part: the non-zero days, hours, minutes and seconds of the span
    /// (FormatStringId 2426 s_common_day, 2429 s_common_hour, 2428 s_common_min, 2427 s_common_sec), joined by spaces.</summary>
    public static string FormatTimeSpan(GameTables t, long seconds) => FormatTimeSpan(t, seconds, true, true, true, true);

    /// <summary>FormatTimeSpan (timeutil.cpp:371, @0x14086aec0): each part whose flag is set and which is not zero.</summary>
    public static string FormatTimeSpan(GameTables t, long seconds, bool showDays, bool showHours, bool showMinutes, bool showSeconds)
    {
        var parts = new List<string>();
        long days = seconds / 86400, hours = seconds / 3600 % 24, minutes = seconds / 60 % 60, secs = seconds % 60;
        if (showDays && days > 0) parts.Add(CommonFormat(t, "s_common_day", days));
        if (showHours && hours > 0) parts.Add(CommonFormat(t, "s_common_hour", hours));
        if (showMinutes && minutes > 0) parts.Add(CommonFormat(t, "s_common_min", minutes));
        if (showSeconds && secs > 0) parts.Add(CommonFormat(t, "s_common_sec", secs));
        return string.Join(" ", parts);
    }

    /// <summary>FUN_14028dfa0 / FormatStringId: a common string formatted with the value; "" when the string is empty.</summary>
    static string CommonFormat(GameTables t, string key, object value) => ClientFormat.Format(t.Common(key) ?? "", value);
}
