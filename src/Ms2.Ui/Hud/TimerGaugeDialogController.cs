namespace Ms2.Ui.Hud;

/// <summary>
/// UITimerGaugeDialog (client/ms2/uitimergaugedialog.cpp, "TimerGaugeDialog", UI id 0x4f61 = 20321, movie uitimergaugedialog on
/// movie layer 19): the room timer's gauge window (<see cref="RoomTimerManager"/> type 2). Every 500 ms of its frame the gauge
/// bar shows the elapsed time over the duration; every second each lap icon's "m_activateEffect" shows while its time is less
/// than 30 seconds ahead. The lap icons (the movie's UITimerGaugeLapIcon) sit along the bar at their time's share of 678 pixels.
/// The ctor (@0x140edec30) sets SetFlag(0, 1): an always-on dialog. The window's open is the host's (<see cref="OpenRequested"/>).
/// </summary>
public sealed class TimerGaugeDialogController : UiController, IRoomTimerWindow
{
    public const int UiId = 0x4f61;       // vfunc_48 (@0x140ee0d20)
    /// <summary>The lap icon's library symbol (CreateLapIcons).</summary>
    public const string LapIconClass = "UITimerGaugeLapIcon";
    /// <summary>The bar's width in pixels of SetLapIconPosition (@0x140edf480).</summary>
    public const double BarWidth = 678.0;
    /// <summary>UpdateLapEffects' lead: a lap's effect shows while its time is less than this many ms ahead.</summary>
    public const uint LapLeadMs = 30000;
    /// <summary>The intervals of vfunc_72's two checks (m_tick1, m_tick2).</summary>
    public const uint GaugeMs = 500, LapMs = 1000;

    public override string Movie => "uitimergaugedialog";
    /// <summary>The CommonDepth layer of the movie: the ctor sets m_2c to 19 (uitimergaugedialog.cpp, @0x140edec30).</summary>
    public override int LoadLayer => CommonDepth.Timer;
    protected override string EntityMethod => "alignment";
    public override string TypeName => "TimerGaugeDialog";   // GetTypeName (@0x140eded70)
    public override bool AlwaysOn => true;                    // ctor SetFlag(0, 1)
    /// <summary>No SetTweenEnabled in the ctor (uitimergaugedialog.cpp:47) or UITimerBase's: m_c4 stays 0, no startOpen / startClose.</summary>
    protected override bool TweenEnabled => false;

    /// <summary>CMainSystem::GetServerTick.</summary>
    public Func<int> ServerTick = () => 0;
    /// <summary>The ms tick of the two interval checks.</summary>
    public Func<uint> NowMs = () => (uint)Environment.TickCount;
    /// <summary>FUN_141924680: the host loads the movie when it is not.</summary>
    public Action OpenRequested;

    sealed class Lap
    {
        public object Clip;     // Lap.first (MS2Ptr<ASMovieClip>)
        public uint Time;       // Lap.second
    }

    uint start, duration; int offset;                         // UITimerBase m_start, m_duration, m_offset
    object gauge;                                             // m_gauge (ASGaugeControl)
    readonly SortedDictionary<uint, Lap> laps = new();        // m_laps (std::map<unsigned long, Lap>)
    uint lastGauge, lastLap;                                  // m_tick1 / m_tick2's last (Unk_IntervalTimer::Check: 0 is due at once)

    /// <summary>The gauge's last setValue (elapsed, duration), for checks.</summary>
    public (int Cur, int Max)? ShownValue { get; private set; }
    /// <summary>The laps by id: their time and icon, for checks.</summary>
    public IEnumerable<(uint Id, uint Time, object Clip)> Laps
    {
        get { foreach (var (id, l) in laps) yield return (id, l.Time, l.Clip); }
    }

    /// <summary>UITimerBase::vfunc_84 (@0x140edeb10): the three kept.</summary>
    public void SetTime(uint s, uint d, int o)
    {
        start = s; duration = d; offset = o;
    }

    /// <summary>UITimerBase::vfunc_85 / vfunc_86 (@0x140edeb60 / @0x140edeb70): nothing for the gauge.</summary>
    public void ShowIncreaseEffect() { }
    public void ShowDecreaseEffect() { }

    /// <summary>
    /// vfunc_87 (@0x140edf060): a known lap's time replaced and its icon moved; a new lap kept without an icon, then
    /// CreateLapIcons.
    /// </summary>
    public void SetLap(int id, int time)
    {
        uint key = (uint)id;
        if (laps.TryGetValue(key, out var lap))
        {
            lap.Time = (uint)time;
            if (lap.Clip != null) SetLapIconPosition(lap.Clip, lap.Time);
        }
        else
        {
            laps.Add(key, new Lap { Time = (uint)time });
            CreateLapIcons();
        }
    }

    public void Open() => OpenRequested?.Invoke();

    /// <summary>UIDialog::vfunc_68 (@0x141924df0): the close at once (m_c4 is 0, so no stopTweens).</summary>
    public void CloseNow()
    {
        if (Host?.Entity == null || IsClosed) return;
        CloseAtOnce();
    }

    /// <summary>OnLoadComplete (@0x140edee40, :43): m_gauge (a SwfLoadError without it), then CreateLapIcons.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        gauge = Host.Child("m_gauge");
        if (gauge == null) Host.RT.NoteMissing("timer gauge: m_gauge");
        CreateLapIcons();
    }

    /// <summary>UITimerBase FUN_140edeba0 (@0x140edeba0): the server tick, plus the offset in seconds when above 0.</summary>
    uint Now()
    {
        uint now = (uint)ServerTick();
        if (offset > 0) now += (uint)(offset * 1000);
        return now;
    }

    /// <summary>vfunc_72 (@0x140ededc0), each frame while open: UpdateGauge every 500 ms, UpdateLapEffects every second.</summary>
    public void Update()
    {
        if (Host?.Entity == null || IsClosed) return;
        uint ms = NowMs();
        if (lastGauge == 0 || ms - lastGauge >= GaugeMs) { lastGauge = ms; UpdateGauge(); }
        if (lastLap == 0 || ms - lastLap >= LapMs) { lastLap = ms; UpdateLapEffects(); }
    }

    /// <summary>UpdateGauge (@0x140edf200): the gauge's setValue(elapsed, duration), the elapsed time 0 before the start.</summary>
    void UpdateGauge()
    {
        if (gauge == null) return;
        uint now = Now();
        uint elapsed = now > start ? now - start : 0;
        ShownValue = ((int)elapsed, (int)duration);
        Host.Invoke(gauge, "setValue", (int)elapsed, (int)duration);
    }

    /// <summary>
    /// UpdateLapEffects (@0x140edf2b0): from the start on, each lap with an icon shows its "m_activateEffect" while the lap's time is
    /// ahead of the elapsed time by less than 30 seconds, else hides it.
    /// </summary>
    void UpdateLapEffects()
    {
        if (laps.Count == 0) return;
        uint now = Now();
        if (start > now) return;
        uint elapsed = now - start;
        foreach (var lap in laps.Values)
        {
            if (lap.Clip == null) continue;
            bool active = elapsed < lap.Time && lap.Time - elapsed < LapLeadMs;
            SetEffectVisible(lap.Clip, active);
        }
    }

    /// <summary>SetChildVisible(clip, "m_activateEffect", visible).</summary>
    void SetEffectVisible(object clip, bool visible)
    {
        if (Host.Child("m_activateEffect", clip) is { } e) Host.SetVisible(e, visible);
    }

    /// <summary>SetLapIconPosition (@0x140edf480): nothing without a duration; else x = 678 * time / duration (SetPositionUInt(x, 0)).</summary>
    void SetLapIconPosition(object clip, uint time)
    {
        if (duration == 0) return;
        double ratio = (double)time / duration;
        uint x = (uint)(BarWidth * ratio);
        Host.Set(clip, "x", x);
        Host.Set(clip, "y", 0);
    }

    /// <summary>
    /// CreateLapIcons (@0x140edf530): with the dialog's clip, each lap without an icon gets a new UITimerGaugeLapIcon added to the
    /// dialog, its "m_activateEffect" hidden, at its place.
    /// </summary>
    void CreateLapIcons()
    {
        if (Host?.Entity == null) return;
        foreach (var lap in laps.Values)
        {
            if (lap.Clip != null) continue;
            object clip = null;
            Host.RT.Guard("timer gauge lap icon", () => clip = Host.RT.Construct(Host.RT.GetClass(LapIconClass), Array.Empty<object>()));
            if (clip == null) { Host.RT.NoteMissing("timer gauge: " + LapIconClass); return; }
            lap.Clip = clip;
            Host.Invoke(Host.Entity, "addChild", clip);
            SetEffectVisible(clip, false);
            SetLapIconPosition(clip, lap.Time);
        }
    }

    /// <summary>vfunc_26 (@0x140edf010): UIDialog's, then m_gauge dropped and the laps cleared.</summary>
    protected internal override void OnUnload()
    {
        gauge = null;
        laps.Clear();
        ShownValue = null;
    }
}
