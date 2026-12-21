using System.Globalization;
using Ms2.Avm2;
using Ms2.Quest;
using Ms2.Ui.Skills;

namespace Ms2.Ui.Hud;

/// <summary>
/// UILapenshardShieldBar (guess/uilapenshardsystemdialog.cpp:903-1065, :2229-2260, UI id 0x4f73, "LapenshardShieldBar", a
/// UIHeadUpDisplay), the C++ side of uilapenshardshieldbar: the big shield gauge under the target bar while the target's
/// shield effect (a level whose &lt;Shield uiType&gt; is set) holds, with the shield's value, its time left, the skill the
/// effect binds (uiTypeValue) in a slot, and a screen effect.
/// <list type="bullet">
/// <item>Who drives it: AdditionalCliList::Add makes such an effect the list's m_spShield and hands it to the bar when the
/// target bar's current entity is the owner (additionalcli_2.cpp:220-234); every hit the target bar shows does the same
/// for the hit actor (uiupperhpbar.cpp:330-338), hiding a bar that holds another effect; the target bar's RemoveBuff of the
/// shown shield effect plays the end (:160-170).</item>
/// <item>Load: the ctor sets m_2c 0x12 (the UpperHpBar depth) and m_58 0 (hidden at load); SetBuff loads it (vfunc_2) when
/// it is not, and the load's OnLoadComplete opens the bar; vfunc_3 unloads it.</item>
/// </list>
/// STILL-OPEN: OnLoadInit registers the bar as a UIEntityEventListener (FUN_1419308c0) whose events are not traced; the slot
/// is built once at the open (<see cref="GetBinding"/>): the cooldown events a registered SkillSlot gets later (vfunc_23,
/// NotifyCooldownStart, skillslot.cpp:880) are not traced to this slot, which sits in no SkillSlotBag.
/// </summary>
public sealed class LapenshardShieldBarController : UiController, ILapenshardShieldBar
{
    public const int UiId = 0x4f73;

    public override string Movie => "uilapenshardshieldbar";
    public override bool FullViewportOverlay => true;
    /// <summary>A method of LapenshardShieldBar in both data sets' movies (the GMS2 movie has no alignmentWithHpBarOffsetY).</summary>
    protected override string EntityMethod => "impending";
    protected override bool IsDialog => false;                  // a UIHeadUpDisplay
    public override string TypeName => "LapenshardShieldBar";    // GetTypeName (@0x140c5f120)
    public override int LoadLayer => CommonDepth.UpperHpBar;     // m_2c = 0x12 in the ctor (@0x140c5efa0)
    /// <summary>m_58 = 0 in the ctor: hidden at load.</summary>
    public override bool VisibleOnLoad => false;

    /// <summary>OpenShieldBar's binding name (m_strBind) for the skill slot.</summary>
    public const string BindName = "LapenshardShieldBarSkillBindID";

    /// <summary>vfunc_2: the host loads the movie (it calls <see cref="OnLoadComplete"/>).</summary>
    public Action OpenRequested;
    /// <summary>UIHeadUpDisplay::vfunc_3: the host unloads the movie.</summary>
    public Action CloseRequested;
    /// <summary>The target bar (UIUpperHpBar, 0x4e3d) vfunc_43 places the bar under; null when it is not loaded.</summary>
    public UiController UpperHpBar;
    /// <summary>GetServerTick: the clock the effect's end tick is on.</summary>
    public Func<uint> ServerTick = () => 0;
    /// <summary>GetTickCountMs2: m_tick's clock.</summary>
    public Func<uint> NowMs = () => (uint)Environment.TickCount;
    /// <summary>WorldService::GetLocalPlayer is set.</summary>
    public Func<bool> HasLocalPlayer = () => true;
    /// <summary>FindRewardNotify(0x4e5d)->FUN_141ac05d0(skill, message, 1); null without the reward notify.</summary>
    public Action<uint, string> SkillMessage;
    /// <summary>FindRewardNotify(0x4e5d)->RewardComplete(); null without the reward notify.</summary>
    public Action RewardComplete;
    /// <summary>The local player's state the slot reads (cooldowns, gray state); null = one with only the model's tables.</summary>
    public Func<SlotWorld> SlotWorld;

    AdditionalBuff buff;      // m_spBuff
    bool pending;             // m_nPending
    bool impending;           // m_bImpending
    bool ended;               // m_bEnded
    uint tickLast;            // m_tick (Unk_IntervalTimer m_nLast)
    string bind = "";         // m_strBind
    bool loaded;

    /// <summary>FUN_141986d30: the movie is loaded.</summary>
    public bool IsLoaded => loaded;
    /// <summary>GetBuff (@0x140c5f990).</summary>
    public AdditionalBuff Buff => buff;
    /// <summary>The binding OpenShieldBar registered (empty when none).</summary>
    public string Binding => bind;
    /// <summary>The bar played its end (m_bEnded).</summary>
    public bool Ended => ended;
    /// <summary>The bar played "impending" (m_bImpending).</summary>
    public bool Impending => impending;

    public LapenshardShieldBarController()
    {
        Unloaded += Forget;
    }

    /// <summary>vfunc_26 (@0x140c5f200): the binding unregistered and forgotten.</summary>
    void Forget()
    {
        loaded = false;
        bind = "";
    }

    /// <summary>SetBuff (@0x140c5f8f0): the same effect again does nothing; else the bar is loaded when it is not, the effect
    /// kept and the open asked for (m_nPending). The client's load is asynchronous, so its OnLoadComplete already sees the
    /// effect; here the effect is kept before the load is asked for.</summary>
    public void SetBuff(AdditionalBuff b)
    {
        if (buff == b) return;
        buff = b;
        pending = true;
        if (!loaded) OpenRequested?.Invoke();
    }

    /// <summary>OnLoadComplete (@0x140c5f1d0): UIObject's, then OpenShieldBar.</summary>
    public override void OnLoadComplete()
    {
        loaded = true;
        OpenShieldBar();
    }

    /// <summary>vfunc_3 (@0x140c5f5b0): UIHeadUpDisplay::vfunc_3 (unloaded), no effect, and the reward notify's
    /// RewardComplete.</summary>
    public void Hide()
    {
        if (loaded) CloseRequested?.Invoke();
        Forget();
        buff = null;
        RewardComplete?.Invoke();
    }

    /// <summary>
    /// OpenShieldBar (@0x140c5fbd0): m_bImpending and m_bEnded cleared, m_tick started; with an effect, the skill slot bound
    /// as <see cref="BindName"/> (SkillSlot(name, 0, uiTypeValue, 0, 0), fixed), open(shield value, the level's hpValue,
    /// the time left, the binding), and when the level lets skills be used (attackPossibleSkillIDs) the reward notify's
    /// s_lapenshard_skill_possible_msg with the first skill's name; m_nPending cleared.
    /// </summary>
    void OpenShieldBar()
    {
        impending = false;
        ended = false;
        tickLast = NowMs();
        if (buff == null || Host?.Entity == null) return;
        bind = BindName;
        var level = buff.LevelData;
        Host.Invoke(Host.Entity, "open", (double)buff.Shield, (double)(level?.ShieldHpValue ?? 0), RemainText(), bind);
        if (level?.AttackPossibleSkillIds is { Length: > 0 } skills)
        {
            uint skill = skills[0];
            string msg = ClientFormat.Format(Model.Tables.Common("s_lapenshard_skill_possible_msg") ?? "", Model.Tables.SkillName(skill));
            SkillMessage?.Invoke(skill, msg);
        }
        pending = false;
    }

    /// <summary>
    /// FUN_140c5f9e0 (@0x140c5f9e0): the effect's end and the server tick, each as whole seconds (FUN_14028d280: ms * 0.001f,
    /// then CMsTime's __int64), their CTimeSpan as "{0:02}:{1:02}" of its minutes and seconds (GetMinutes, GetSeconds: the
    /// span's parts below the hour and the minute). A span already past the end has negative parts, which fmt's zero-padded
    /// width 2 counts the sign in ("-3", not "-03"): the open of an effect past its end shows "00:-3" as the client's does.
    /// </summary>
    public string RemainText()
    {
        if (buff == null) return "";
        long span = (long)(buff.EndTick * 0.001f) - (long)(ServerTick() * 0.001f);
        long seconds = span % 60, minutes = span / 60 % 60;
        return Pad2(minutes) + ":" + Pad2(seconds);
    }

    /// <summary>fmt's "{0:02}" of an integer: zero-padded to two characters, a minus sign counted in the width.</summary>
    static string Pad2(long v) => v < 0
        ? "-" + (-v).ToString("0", CultureInfo.InvariantCulture)
        : v.ToString("00", CultureInfo.InvariantCulture);

    /// <summary>
    /// vfunc_15 (@0x140c5f610) every frame with the movie and an effect: a pending open; then, until the end plays, every
    /// 100 ms (m_tick.Check(100)) with a local player: "impending" once when less than 5000 ms are left, and while time is
    /// left setValue(shield value, the level's hpValue, the time left).
    /// </summary>
    public void Process()
    {
        if (!loaded || Host?.Entity == null || buff == null) return;
        if (pending) OpenShieldBar();
        if (ended) return;
        uint now = NowMs();
        if (tickLast != 0 && now - tickLast < 100) return;
        tickLast = now;
        if (!HasLocalPlayer()) return;
        uint remain = buff.RemainTicks;
        if (!impending && remain < 5000)
        {
            Host.Invoke(Host.Entity, "impending");
            impending = true;
        }
        if (remain == 0) return;
        Host.Invoke(Host.Entity, "setValue", (double)buff.Shield, (double)(buff.LevelData?.ShieldHpValue ?? 0), RemainText());
    }

    /// <summary>PlayEnd (@0x140c5faf0): once, with the movie and an effect: end(shield value); the movie hides at once for
    /// an empty shield (onEnd) and plays its "end" otherwise; either way it reports onEndComplete.</summary>
    public void PlayEnd()
    {
        if (ended || Host?.Entity == null || buff == null) return;
        ended = true;
        Host.Invoke(Host.Entity, "end", (double)buff.Shield);
    }

    /// <summary>vfunc_28 (@0x140c5f870): onEndComplete hides the bar (vfunc_3).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (!string.Equals(name, "onEndComplete", StringComparison.OrdinalIgnoreCase)) return false;
        Hide();
        return true;
    }

    /// <summary>
    /// vfunc_43 (@0x140c5f2a0): the entity aligned top centre (vfunc_2(1, 0, 0)) and shown (vfunc_3(1)); the offset is 0x96,
    /// or with the target bar loaded its root's y + ceil(height) + 30; aligned again that far down; then
    /// alignmentWithHpBarOffsetY(offset, the x and y before, the x and y after) places the screen effect.
    /// </summary>
    public override void Layout(double stageW, double stageH)
    {
        var root = Host.Entity;
        int x0 = (int)Rt.ToNumber(Host.Get(root, "x")), y0 = (int)Rt.ToNumber(Host.Get(root, "y"));
        Host.Align(root, 1, 0, 0);
        Host.SetVisible(root, true);
        int offset = 0x96;
        if (UpperHpBar?.Host?.Entity is { } upper)
        {
            float y = (float)Rt.ToNumber(UpperHpBar.Host.Get(upper, "y"));
            int h = (int)Math.Ceiling(Rt.ToNumber(UpperHpBar.Host.Get(upper, "height")));
            offset = (int)(y + (float)h + 30.0f);
        }
        Host.Align(root, 1, 0, offset);
        int x1 = (int)Rt.ToNumber(Host.Get(root, "x")), y1 = (int)Rt.ToNumber(Host.Get(root, "y"));
        if (Host.Has(root, "alignmentWithHpBarOffsetY"))      // the GMS2 movie has none: the client's Invoke does nothing there
            Host.Invoke(root, "alignmentWithHpBarOffsetY", offset, x0, y0, x1, y1);
    }

    /// <summary>
    /// The skill slot bound as <see cref="BindName"/>: SkillSlot(m_strBind, 0, uiTypeValue, 0, 0), fixed (OpenShieldBar,
    /// uilapenshardsystemdialog.cpp:2236-2239), whose object is SkillSlot::vfunc_8 (@0x14175e9e0, skillslot.cpp:793-868):
    /// the icon, the gray state (IsDisabled), the key of index 0 (GetHotkey(0), :1235: no m_kKeys entry for 0, so
    /// FindKeyByQuickSlot(0, 0), the first quick slot's key), the cooldown's total and remaining time (0 for a skill whose
    /// UseCoolDownShowUI is off) and the cooldown strings; disableDrag 1 (IsFixed, FUN_141761990 :1433). Built at the open.
    /// </summary>
    public override object GetBinding(string name)
    {
        if (name != BindName || bind.Length == 0 || buff?.LevelData is not { } level) return base.GetBinding(name);
        var w = SlotWorld?.Invoke() ?? new SlotWorld
        {
            Tables = Model.Tables.Skills, ItemData = Model.Tables.Items.Get, Level = Model.Player.Level, HasPc = Model.HasLocalPlayer,
        };
        var s = new SkillSlotState(w, level.ShieldUiTypeValue, 0, 0);
        float total = s.CooldownDuration(), remain = s.CooldownRemain();
        if (w.HasPc && s.SkillId != 0 && w.Tables.GetSkillData(s.SkillId) is { Condition.UseCoolDownShowUI: false })
        {
            total = 0;
            remain = 0;
        }
        string icon = s.IconName();
        if (s.Replacement() is { } r && r.Icon.Length != 0) icon = r.Icon;   // FUN_141761530: the replacement's own icon
        int hotkey = Model.Keys.FindKeyByQuickSlot(0, 0);
        var d = new List<(string, object)>(18);                                // ASSlot(2) (asitemslot.cpp:740)
        if (!Model.IsFeatureEnabled(0x8c)) d.Add(("itemPet", s.IsPetItem ? 1 : 0));   // on, the pet rank parts need an item: none here
        d.Add(("iconPath", icon));
        d.Add(("grayColor", s.IsDisabled(hotkey) ? 1 : 0));
        d.Add(("itemCount", s.ItemCount(false)));
        d.Add(("itemPcBang", s.IsPcBangItem ? 1 : 0));
        d.Add(("itemLock", 0));                                                // FUN_14175cc60 returns 0
        d.Add(("shortcutKey", Model.Keys.GetSlotKeyLabel(hotkey)));
        d.Add(("itemVIP", s.IsVipItem ? 1 : 0));
        d.Add(("disableDrag", 1));
        if (s.RechargeMax > 0) d.Add(("rechargeRemainCount", s.RechargeRemaining));
        d.Add(("totalTime", (double)total));                                   // ASSlot::SetTotalTime / SetRemainTime
        d.Add(("remainTime", (double)remain));
        d.Add(("cooldownSecStr", Model.Tables.Common("s_word_sec") ?? ""));    // SetCooldownStrings: GetStringCommon 0x5cb/0x5ca/0x5cc/0x5ce
        d.Add(("cooldownMinStr", Model.Tables.Common("s_word_min") ?? ""));
        d.Add(("cooldownHourStr", Model.Tables.Common("s_word_hour") ?? ""));
        d.Add(("cooldownDayStr", Model.Tables.Common("s_word_day") ?? ""));
        return Host.Obj(d.ToArray());
    }
}
