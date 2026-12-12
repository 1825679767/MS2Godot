namespace Ms2.Ui.Hud;

/// <summary>
/// UIEpProgress (ms2/uiepprogress.cpp, vftable 0x142fa38d8, "EpProgress"), the C++ side of uiepprogress: the own PC's EP
/// (stamina) hexagon by its name tag. A UIPopupEntity (uipartydialog.cpp:1498-1690) and a UIStatusEventListener; the movie's
/// one entity clip (epprogress_entity_body1, scaleform.ms2.controls.EpProgress) runs its own setEP, calcFrame and timeline:
/// <list type="bullet">
/// <item>setEP(old, new, max) plays "hide" (the fade in) unless "show" is already on, shows the clip and sends each of the six
/// gauges to "consume" / "recovery" / "normal" / "empty" by the old and new sixths; the timeline holds the hexagon until its
/// frame 87, fades it out to frame 97 and there stops and hides the clip (about 1.45 s at 60 fps after the last setEP).</item>
/// <item>Made by MyPC::vfunc_88 (mypc.cpp:1330) at the own FieldAddUser (scenestategame.cpp:11299), which starts it in mode 1
/// (<see cref="Start"/>).</item>
/// <item>The EP status event (vfunc_oa0_5 @0x141931a50) calls setEP only on a drop; an EP ball pickup (scenestategame.cpp:2445)
/// calls <see cref="SetEp"/>, which has no drop test. Both do nothing with the DisplayEpGauge option off.</item>
/// </list>
/// The ctor (@0x141931550): m_90 = 9999999 (the timer's ms), m_94 = 1500 (the distance), LoadSwf(3) (the HP bar depth);
/// UIPopupEntity's ctor clears m_58, so the entity is hidden on load.
/// </summary>
public sealed class EpProgressController : UiController
{
    public override string Movie => "uiepprogress";
    public override string TypeName => "EpProgress";
    protected override string EntityMethod => "setEP";
    protected override bool IsDialog => false;
    /// <summary>UIPopupEntity's ctor: m_58 = 0.</summary>
    public override bool VisibleOnLoad => false;
    public override int LoadLayer => CommonDepth.HpBar;         // LoadSwf(3) (uiepprogress.cpp:47)

    /// <summary>m_90 (the ctor): the ms vfunc_54 starts the timer for.</summary>
    public const int TimerMs = 9999999;
    /// <summary>m_94 (the ctor): past this distance to the local player vfunc_58 hides it.</summary>
    public const float VisibleDistance = 1500f;
    /// <summary>vfunc_53's gap between the hexagon and the name tag's text, and its lift.</summary>
    public const float TagGap = 10f, Lift = 10f;

    /// <summary>CGameOption FUN_141248630()->m_bEnabled: the battle option DisplayEpGauge.</summary>
    public Func<bool> Enabled = () => true;
    /// <summary>GFxSceneService::GetSubSceneId() == 0x620001d: the field's own sub scene (an NPC talk or a cinematic is another).</summary>
    public Func<bool> InFieldScene = () => true;
    /// <summary>The time in ms (the timer m_98).</summary>
    public Func<long> TickMs = () => Environment.TickCount64;

    /// <summary>The own PC as vfunc_57 reads it.</summary>
    public sealed class Owner
    {
        /// <summary>m_68 is set, the local player is there, it has a scene node and an actor manager.</summary>
        public bool Present = true;
        /// <summary>PCBase FUN_141674bc0 (IsDead).</summary>
        public bool Dead;
        /// <summary>vfunc_61: GameObject FUN_140f4a450, the distance to the local player (0 for the own PC).</summary>
        public float Distance;
    }

    /// <summary>The PC the gauge is of (m_68).</summary>
    public readonly Owner Pc0 = new();

    /// <summary>What a frame gives the gauge: the projection of vfunc_60 (the "Eff_UI" point) on the stage with vfunc_59 and
    /// FUN_1412762d0, and the own name tag entity (PC::vfunc_82) as vfunc_53 reads it.</summary>
    public struct Frame
    {
        /// <summary>CameraMgr FUN_140af0700 projected the anchor.</summary>
        public bool Projected;
        /// <summary>The screen point times GetMovieScale (stage units).</summary>
        public float X, Y;
        /// <summary>vfunc_59: the owner's vfunc_89 (OffsetPcNametag + m_f170 + the mount's nameTagOffsetY).</summary>
        public float Offset;
        /// <summary>FUN_1412762d0 at the anchor.</summary>
        public float Shift;
        /// <summary>UINameTag::Entity FUN_141a5e690: the tag clip is visible.</summary>
        public bool TagVisible;
        /// <summary>FUN_141a5e5d0's test (m_38 and FUN_140f48d40): the tag gives its place.</summary>
        public bool TagPlaced;
        /// <summary>The tag clip's place (GetPosition, stage units).</summary>
        public float TagX, TagY;
        /// <summary>The tag's m_68: ceil(getTextWidth()) at its last open.</summary>
        public float TagTextWidth;
    }

    // UIPopupEntity's state
    /// <summary>m_80: the mode vfunc_54 was given (1 at the field entry, 0 from a drop).</summary>
    public int Mode { get; private set; }
    /// <summary>m_84: started.</summary>
    public bool Active { get; private set; }
    /// <summary>m_88: show the entity on the next projected frame (vfunc_52).</summary>
    public bool Reopen { get; private set; }
    long timerEnd = long.MinValue;       // m_98
    bool TimerRunning => TickMs() < timerEnd;

    /// <summary>m_e0: the EP of the last event (0 until the first; the ctor does not set it).</summary>
    public int LastEp { get; private set; }
    /// <summary>The entity's visibility as vfunc_8 last set it.</summary>
    public bool EntityShown { get; private set; }
    /// <summary>setEP calls made, for the tests.</summary>
    public int SetEpCalls { get; private set; }
    /// <summary>The last setEP's (old, new, max).</summary>
    public (uint Old, uint New, uint Max) LastSetEp { get; private set; }
    /// <summary>The entity's place (SetPositionFloat).</summary>
    public float X { get; private set; }
    public float Y { get; private set; }
    bool placed;
    double widthCeil = -1;               // ASDisplayObject GetWidthCeil of the entity

    /// <summary>The root stays where the movie put it.</summary>
    public override void Layout(double stageW, double stageH) { }

    /// <summary>UIPopupEntity::vfunc_54 (@0x141a7cf80): m_80 = mode, m_84 = m_88 = 1, the timer started for m_90.</summary>
    public void Start(int mode)
    {
        Mode = mode;
        Active = true;
        Reopen = true;
        timerEnd = TickMs() + TimerMs;
    }

    /// <summary>UIPopupEntity::vfunc_55 (@0x141a7cff0): when started, all cleared, the timer expired and the entity hidden.</summary>
    public void Stop()
    {
        if (!Active) return;
        Mode = 0;
        Active = false;
        Reopen = false;
        timerEnd = long.MinValue;
        SetEntityShown(false);
    }

    /// <summary>UIObject vfunc_8: the entity's visibility.</summary>
    void SetEntityShown(bool shown)
    {
        EntityShown = shown;
        if (Host?.Entity != null) Host.SetVisible(Host.Entity, shown);
    }

    /// <summary>UIStatusEventListener: the EP event (vfunc_oa0_5) with the own PC's EP and its max.</summary>
    public override void OnStatus(StatusEvent e)
    {
        if (e == StatusEvent.Ep) OnEp(ClampInt(Pc.EpCur), ClampInt(Pc.EpMax));
    }

    static int ClampInt(long v) => v > int.MaxValue ? int.MaxValue : v < int.MinValue ? int.MinValue : (int)v;

    /// <summary>
    /// vfunc_oa0_5 (@0x141931a50): m_e0 = the EP; when it is not below the last one (unsigned) nothing more; with the option on,
    /// started in mode 0 unless it runs, then setEP(old, ep, max).
    /// </summary>
    public void OnEp(int ep, int max)
    {
        uint old = unchecked((uint)LastEp);
        LastEp = ep;
        if (old <= unchecked((uint)ep)) return;
        if (!Enabled()) return;
        if (!Active) Start(0);
        CallSetEp(old, unchecked((uint)ep), unchecked((uint)max));
    }

    /// <summary>SetEp (@0x141931bd0), the EP ball pickup: as <see cref="OnEp"/> without the drop test.</summary>
    public void SetEp(int ep, int max)
    {
        uint old = unchecked((uint)LastEp);
        LastEp = ep;
        if (!Enabled()) return;
        if (!Active) Start(0);
        CallSetEp(old, unchecked((uint)ep), unchecked((uint)max));
    }

    /// <summary>FUN_141931d80: the entity's setEP with three uints.</summary>
    void CallSetEp(uint old, uint ep, uint max)
    {
        if (Host?.Entity == null) return;
        SetEpCalls++;
        LastSetEp = (old, ep, max);
        Host.Invoke(Host.Entity, "setEP", old, ep, max);
    }

    /// <summary>
    /// vfunc_57 (@0x1419319a0): UIPopupEntity's (@0x141a7d0c0: no owner or local player, mode 0 with the timer over, past m_94,
    /// no scene node, dead, no actor manager), then another sub scene than the field's, then the option off.
    /// </summary>
    public bool HideTest()
    {
        var o = Pc0;
        if (!o.Present) return true;
        if (Mode == 0 && !TimerRunning) return true;
        if (o.Distance > VisibleDistance) return true;
        if (o.Dead) return true;
        if (!InFieldScene()) return true;
        if (!Enabled()) return true;
        return false;
    }

    /// <summary>
    /// UIPopupEntity::vfunc_15 (@0x141a7cdf0), every frame: nothing unless started; hidden (vfunc_55) when the tests hide it or
    /// the anchor does not project; else shown when asked (vfunc_52: the entity shown, m_88 = 0) and placed (vfunc_53).
    /// </summary>
    public void Process(in Frame f)
    {
        if (!Active) return;
        if (HideTest() || !f.Projected) { Stop(); return; }
        if (Reopen && Host?.Entity != null) { SetEntityShown(true); Reopen = false; }
        Place(f);
    }

    /// <summary>
    /// vfunc_53 (@0x1419317b0), with UIPopupEntity::vfunc_15's point (y plus vfunc_59 and the pitch shift): when the own tag's clip
    /// is visible, its place less half its text width (when it gives one) and less half the entity's width and 10; then 10 up.
    /// Set only when it moved (SetPositionFloat).
    /// </summary>
    void Place(in Frame f)
    {
        var entity = Host?.Entity;
        if (entity == null) return;
        float x = f.X, y = f.Y + f.Offset + f.Shift;
        if (f.TagVisible)
        {
            if (f.TagPlaced) { x = f.TagX - f.TagTextWidth * 0.5f; y = f.TagY; }
            x -= (float)(WidthCeil() * 0.5 + TagGap);
        }
        y -= Lift;
        if (placed && x == X && y == Y) return;
        X = x; Y = y; placed = true;
        // on DisplayObject's own x / y (EpProgress does not override them): Host.Set boxes each value and makes a closure, and
        // this runs on every frame the PC moves while the gauge runs (mode 1 keeps it running for m_90 after the field entry)
        if (entity is Ms2.Avm2.Flash.AsDisplayObject d) { d.x = x; d.y = y; return; }
        Host.Set(entity, "x", (double)x);
        Host.Set(entity, "y", (double)y);
    }

    /// <summary>GetWidthCeil of the entity: read once, the six gauges keep their bounds on every frame of the timeline.</summary>
    double WidthCeil()
    {
        if (widthCeil < 0 && Host?.Entity is { } e) widthCeil = Math.Ceiling(Ms2.Avm2.Rt.ToNumber(Host.Get(e, "width")));
        return widthCeil < 0 ? 0 : widthCeil;
    }
}
