using System;

namespace Ms2.Ui.Hud;

/// <summary>
/// The local player's head HP bar state machine (<c>UIHpBar::Entity</c> created lazily by <c>MyPC::vfunc_80</c>):
/// <list type="bullet">
/// <item><b>Option gate (creation)</b>: <c>MyPC::vfunc_80</c> (@0x141523390, <c>mypc.cpp:1271-1278</c>) reads
/// <c>CGameOption::Status::DisplayMyHpGauge</c> (default <c>false</c>, <c>gameoptionstruct.cpp:1351</c>). While the option is off,
/// <c>vfunc_80</c> returns null and no entity is created or updated.</item>
/// <item><b>Option gate (per frame)</b>: <c>UIHpBar::Entity::vfunc_8</c> (@0x141991da0, <c>uihpbar.cpp:186</c>) calls
/// <c>UIHpBar::Entity::FUN_1419923f0</c> (@0x1419923f0, <c>uihpbar.cpp:326-329</c>), which re-reads
/// <c>DisplayMyHpGauge</c> every frame. Toggling the option off hides an existing bar on the next frame (<c>vfunc_7</c>);
/// toggling it back on shows the existing active+shown bar on the next frame (<c>vfunc_5</c>/<c>vfunc_6</c>).</item>
/// <item><b>Activation (<c>m_4c</c> + keep-alive <c>m_60</c>)</b>: <c>PCBase::UpdateHpBar</c> (@0x141670180,
/// <c>pcbase.cpp:2300-2310</c>) calls <c>UIHpBar::Entity::FUN_141992180</c> (@0x141992180, <c>uihpbar.cpp:259-271</c>) with
/// the PC's current/max HP, unless dead. Its two PC callers are: (1) <c>PC::vfunc_10</c> (@0x141651370, <c>pc.cpp:807-809</c>,
/// via <c>MyPC::vfunc_10</c> @0x141521430) on spawn when hurt (<c>cur != max</c>); (2) <c>PC::vfunc_66</c> (@0x1416544f0,
/// <c>pc.cpp:1253</c>, via <c>MyPC::vfunc_66</c> @0x1415216c0 &lt;- <c>PCBase::SetEmotion</c> @0x14166ce70) on every battle
/// stance change (entering or leaving battle). <c>FUN_141992180</c> sets <c>m_60 = 1</c> (keep-alive) and <c>m_4c = 1</c>
/// (active) and never clears <c>m_60</c>: once active and shown, the bar stays visible even at full HP out of battle.</item>
/// <item><b>Shown (<c>m_b8</c>)</b>: <c>CSceneStateGame::OnStat</c> (@0x1417176b0, <c>scenestategame.cpp:9440-9442</c>) calls
/// <c>PC::vfunc_74</c> -&gt; <c>PCBase::vfunc_74</c> (@0x14166fbf0, <c>pcbase.cpp:1631-1636</c>) -&gt;
/// <c>UIHpBar::Entity::FUN_141992230</c> (@0x141992230, <c>uihpbar.cpp:274-304</c>) on every own <c>Stat</c> (0x2E) packet,
/// unconditionally (even when only SP/EP/other stats changed). When <c>m_bc != 0 || m_a0 != cur || m_a8 != max</c> (which is
/// true on a freshly created entity whose <c>m_a0 = m_a8 = 0</c>, or after <c>FUN_141992180</c> set <c>m_bc = 1</c>), the PC
/// branch (<c>IsKindOf(0x6200003)</c>) sets <c>m_b8 = 1</c> (<c>shown</c>), <c>m_bc = 1</c>, expires <c>m_68</c> and sets
/// <c>m_64 = (cur == max ? 2000 : 0)</c>. <c>MyPC::vfunc_112</c> (@0x1415231f0, <c>mypc.cpp:4912-4931</c>) overrides
/// <c>PCBase::vfunc_112</c> without calling it or <c>vfunc_80</c>: hits on the local player reach the head HP bar via the
/// accompanying <c>OnStat</c> packet, not via <c>vfunc_112</c>.</item>
/// <item><b>Hide &amp; field change</b>: <c>vfunc_8</c> hides while the option is off, not shown, dead (<c>IsDead()</c>,
/// <c>uihpbar.cpp:193-195</c>), or mounted with <c>nameTagHide</c> (<c>uihpbar.cpp:205-212</c>); a PvP point shows unless
/// buff-hidden (<c>:213-219</c>); battle stance or <c>cur != max</c> shows before the base (<c>:220-223</c>); otherwise
/// <c>TimerEntity::vfunc_8</c> (<c>uihudentity.cpp:292-297</c>) and <c>Entity::vfunc_8</c> (<c>uihudentity.cpp:185-214</c>)
/// apply. On field change, <c>PCBase::vfunc_16</c> (@0x14166b9e0, <c>pcbase.cpp:881,889</c>) releases the entity
/// (<c>UIHpBar::Entity::vfunc_4</c>, @0x141991870, <c>uihpbar.cpp:117-127</c>) and a fresh <c>MyPC</c> spawns.</item>
/// </list>
/// </summary>
public sealed class OwnHpBarState
{
    long actorCur, actorMax;    // PCBase stat 4 (FUN_141670a00 / FUN_141670a30)
    long cur, max;              // UIHpBar::Entity m_a0 / m_a8
    bool created;               // MyPC::m_spA58 != 0
    bool active;                // UIHudEntity::Entity m_4c
    bool keepAlive;             // UIHudEntity::TimerEntity m_60
    bool shown;                 // UIHpBar::Entity m_b8
    bool dead;                  // PCBase::m_unk_15c (IsDead)
    bool battle;                // PCBase::m_unk_160 (vfunc_65)
    bool dirty;                 // UIHpBar::Entity m_bc
    int period;                 // UIHudEntity::TimerEntity m_64 (ms)
    double timerLeft;           // UIHudEntity::TimerEntity m_68 (ms)

    /// <summary>Whether <c>MyPC::m_spA58</c> has been created for the current MyPC.</summary>
    public bool Created => created;
    /// <summary>UIHudEntity::Entity m_4c: the entity is active in UIHudEntity::vfunc_15.</summary>
    public bool Active => created && active;
    /// <summary>UIHudEntity::TimerEntity m_60: keep-alive flag set by FUN_141992180.</summary>
    public bool KeepAlive => keepAlive;
    /// <summary>UIHpBar::Entity m_b8: shown flag set by FUN_141992230 on a PC stat change.</summary>
    public bool Shown => shown;
    /// <summary>PCBase::IsDead (m_unk_15c).</summary>
    public bool Dead => dead;
    /// <summary>PCBase::vfunc_65 (m_unk_160 != 0): battle stance.</summary>
    public bool InBattle => battle;
    /// <summary>The own PC's hp and max hp as last told, whether or not the bar exists.</summary>
    public (long Cur, long Max) ActorHp => (actorCur, actorMax);
    /// <summary>UIHpBar::Entity m_a0: entity's current HP (0 before creation/first update).</summary>
    public long Cur => cur;
    /// <summary>UIHpBar::Entity m_a8: entity's max HP (0 before creation/first update).</summary>
    public long Max => max;
    /// <summary>UIHpBar::Entity m_bc: HP changed since the last vfunc_6 draw.</summary>
    public bool Dirty { get => dirty; set => dirty = value; }
    /// <summary>TimerEntity m_64 (ms): 2000 at full HP, 0 below full HP.</summary>
    public int Period => period;
    /// <summary>TimerEntity m_68 remaining ms.</summary>
    public double TimerLeft => timerLeft;

    /// <summary>MyPC::vfunc_80 (@0x141523390, mypc.cpp:1271-1278): returns false while DisplayMyHpGauge is off; otherwise
    /// lazily creates the entity and returns true.</summary>
    bool TryEntity(bool displayMyHpGauge)
    {
        if (!displayMyHpGauge) return false;
        created = true;
        return true;
    }

    /// <summary>CSceneStateGame::OnAddUser (scenestategame.cpp:11184-11214) -&gt; MyPC::vfunc_10 -&gt; PC::vfunc_10
    /// (@0x141651370, pc.cpp:807-809): records spawn HP, battle stance and dead flag on the actor; activates via
    /// UpdateHpBar(false) only when spawned hurt (<c>hpCur != hpMax</c>). On a global session's Mushking Royale field
    /// (<paramref name="survival"/>) PC::vfunc_12 (@gms 0x140b988a0) runs UpdateHpBar(true): active and shown at full HP too.</summary>
    public void Spawn(long hpCur, long hpMax, bool inBattle, bool isDead, bool displayMyHpGauge, bool survival = false)
    {
        actorCur = hpCur;
        actorMax = hpMax;
        battle = inBattle;
        dead = isDead;
        if (hpCur != hpMax || survival) UpdateHpBar(displayMyHpGauge);
        if (survival && active) shown = true;
    }

    /// <summary>PCBase::SetEmotion (@0x14166ce70, pcbase.cpp:1268-1274) -&gt; MyPC::vfunc_66 -&gt; PC::vfunc_66
    /// (@0x1416544f0, pc.cpp:1253): updates battle stance and calls UpdateHpBar(false) on both entering and leaving battle.</summary>
    public void Stance(bool inBattle, bool displayMyHpGauge)
    {
        battle = inBattle;
        UpdateHpBar(displayMyHpGauge);
    }

    /// <summary>PCBase::UpdateHpBar (@0x141670180, pcbase.cpp:2300-2310) -&gt; UIHpBar::Entity::FUN_141992180
    /// (@0x141992180, uihpbar.cpp:259-271): unless dead, pushes the PC's HP to the entity, sets m_bc when changed,
    /// sets keep-alive m_60 and active m_4c, and starts timer m_68 with m_64.</summary>
    void UpdateHpBar(bool displayMyHpGauge)
    {
        if (dead) return;
        if (!TryEntity(displayMyHpGauge)) return;
        dirty = dirty || cur != actorCur || max != actorMax;
        cur = actorCur;
        max = actorMax;
        keepAlive = true;     // TimerEntity::FUN_140f49470 (uihudentity.cpp:271-274): m_60 = 1
        active = true;        // Entity::vfunc_2 (uihudentity.cpp:156-160): m_4c = 1
        timerLeft = period;   // TimerEntity::vfunc_2 (uihudentity.cpp:277-281): m_68.Start(m_64)
    }

    /// <summary>CSceneStateGame::OnStat (@0x1417176b0, scenestategame.cpp:9440-9442) -&gt; PC::vfunc_74 -&gt; PCBase::vfunc_74
    /// (@0x14166fbf0, pcbase.cpp:1631-1636) -&gt; UIHpBar::Entity::FUN_141992230 (@0x141992230, uihpbar.cpp:274-304):
    /// called on every own Stat (0x2E) packet. When DisplayMyHpGauge is on and the entity's HP pair or dirty flag differs,
    /// marks dirty, sets shown (m_b8 = 1), expires the timer and sets m_64 to 2000 at full HP or 0 below.</summary>
    public void Stat(long hpCur, long hpMax, bool displayMyHpGauge)
    {
        actorCur = hpCur;
        actorMax = hpMax;
        if (!TryEntity(displayMyHpGauge)) return;
        bool changed = dirty || cur != hpCur || max != hpMax;
        cur = hpCur;
        max = hpMax;
        if (active && changed) dirty = true;
        if (!changed) return;
        dirty = true;
        shown = true;                      // FUN_141992140(1)
        timerLeft = 0;                     // m_68.SetExpired()
        period = hpCur == hpMax ? 2000 : 0; // m_64
    }

    /// <summary>MyPC::vfunc_112 (@0x1415231f0, mypc.cpp:4912-4931) overrides PCBase::vfunc_112 without calling it or
    /// vfunc_80: hits on the local player do not set m_b8 directly (the accompanying Stat packet's vfunc_74 does).</summary>
    public void Hit() { }

    /// <summary>PCBase::FUN_14166ce50 (pcbase.cpp:1262): set by OnDeadUser / MyPC::vfunc_137 / OnAddUser(hp==0),
    /// cleared by OnRevival (scenestategame.cpp:7397).</summary>
    public void Died(bool isDead) => dead = isDead;

    /// <summary>PCBase::vfunc_16 (@0x14166b9e0, pcbase.cpp:881,889) -&gt; RefreshHpBar -&gt; ReleaseEntity -&gt;
    /// UIHpBar::Entity::vfunc_4 (@0x141991870, uihpbar.cpp:117-127) and a fresh MyPC on field change.</summary>
    public void Reset()
    {
        actorCur = actorMax = cur = max = 0;
        created = active = keepAlive = shown = dead = battle = dirty = false;
        period = 0;
        timerLeft = 0;
    }

    /// <summary>UIHpBar::Entity::vfunc_6 (@0x141991a80, uihpbar.cpp:151-154): restarts timer m_68 with m_64 when a dirty
    /// redraw runs with m_64 &gt; 0.</summary>
    public void RestartTimer()
    {
        if (period > 0) timerLeft = period;
    }

    /// <summary>
    /// One frame check (<c>UIHudEntity::vfunc_15</c> @0x140f49950 + <c>UIHpBar::Entity::vfunc_8</c> @0x141991da0 +
    /// <c>FUN_1419923f0</c> @0x1419923f0 + <c>TimerEntity::vfunc_8</c> @0x140f49540 + <c>Entity::vfunc_8</c> @0x140f490b0):
    /// returns true when the own PC's head HP bar should be drawn this frame, false when it should be hidden.
    /// <paramref name="survivalHidden"/> is set on a global session's Mushking Royale field only: whether the PC has a hide reason,
    /// which alone decides there (<see cref="PcHpBarRules.SurvivalHidden"/>).
    /// </summary>
    public bool ShouldDraw(double deltaSec, bool displayMyHpGauge, bool rideHidesTag = false, bool hasPvpPoint = false,
        bool buffHidden = false, bool culled = false, bool observer = false, bool far = false, bool? survivalHidden = null)
    {
        if (timerLeft > 0) timerLeft = Math.Max(0, timerLeft - deltaSec * 1000.0);
        if (!created || !active) return false;
        if (!displayMyHpGauge) return false;              // FUN_1419923f0 (uihpbar.cpp:326-329)
        if (!shown || dead) return false;                 // vfunc_8 (uihpbar.cpp:191-195)
        if (survivalHidden is { } gone) return !gone;
        if (rideHidesTag) return false;                   // vfunc_8 (uihpbar.cpp:205-212)
        if (hasPvpPoint) return !buffHidden;              // vfunc_8 (uihpbar.cpp:213-219)
        if (battle || actorCur != actorMax) return true;  // vfunc_8 (uihpbar.cpp:220-223)
        if (!keepAlive && timerLeft <= 0) return false;   // TimerEntity::vfunc_8 (uihudentity.cpp:294-295)
        return !PcHpBarRules.BaseHidden(far, culled, buffHidden, observer); // Entity::vfunc_8(0) (uihudentity.cpp:185-213)
    }
}
