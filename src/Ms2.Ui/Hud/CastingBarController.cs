namespace Ms2.Ui.Hud;

/// <summary>
/// ICastingEventListener: what a caster implements. Slot 0 (OnCastingFinished) runs when the gauge completes, slot 1
/// (OnCastingCancelled) when another cast replaces it.
/// </summary>
public interface ICastingEventListener
{
    void OnCastingFinished();
    void OnCastingCancelled();
}

/// <summary>
/// Unk_CastingParam (uicastingbar.h, ctor 0x140ac2eb0): the arguments of one cast. The defaults are the ctor's: an
/// active cast without time lines, start 0, scale 1, the two mode strings "show" and "yellow".
/// </summary>
public sealed class CastingParam
{
    /// <summary>+0x00 the gauge time in ms.</summary>
    public int Duration;
    /// <summary>+0x04 show the two time lines.</summary>
    public bool ShowTime;
    /// <summary>+0x05 the gauge is drawn (without it only the timer runs).</summary>
    public bool Active = true;
    public float Start;
    public float Scale = 1f;
    public int N10;
    public string Str18 = "show";
    public string Str20 = "yellow";
    /// <summary>+0x28 the caption.</summary>
    public string Text = "";
    /// <summary>+0x30 the text shown when the cast ends.</summary>
    public string End = "";
}

/// <summary>
/// UICastingBar (uicameraeditdialog.cpp:903-1135, "CastingBar", UI id 0x4e72, a UIHeadUpDisplay), the C++ side of
/// uicastingbar: the cast gauge. CUIService registers it at init (uiservice.cpp:2343), loads it (vfunc_2) when the game
/// scene 0x620001d is entered (FUN_141ada6f0, uiservice.cpp:818) and hides it (vfunc_3) when the scene is left
/// (FUN_141adad20, uiservice.cpp:884). A caster starts a cast through it and is called back when the movie reports
/// OnCastingComplete or the timer expires (<see cref="Process"/>, vfunc_15), or when another cast replaces it.
/// </summary>
public sealed class CastingBarController : UiController
{
    public const int UiId = 0x4e72;

    public override string Movie => "uicastingbar";
    protected override string EntityMethod => "startCasting";
    protected override bool IsDialog => false;              // a UIHeadUpDisplay
    public override int LoadLayer => CommonDepth.HeadUpDisplay; // m_2c = 0x1f in the UICastingBar ctor (uicameraeditdialog.cpp:908), over the UIHeadUpDisplay 8
    public override int MovieGroup => PostDisplayGroup;          // m_28 = 3 (uicameraeditdialog.cpp:909, the UICastingBar ctor)
    /// <summary>m_58 = 0 in the UICastingBar ctor (uicameraeditdialog.cpp:907): hidden at load (vfunc_8(m_58)).</summary>
    public override bool VisibleOnLoad => false;
    public override string TypeName => "CastingBar";        // GetTypeName (@0x1418e1100)

    /// <summary>Timer::FUN_1408688e0: the millisecond clock the cast's timer runs on.</summary>
    public Func<long> NowMs = () => Environment.TickCount64;

    ICastingEventListener listener;     // +0x70
    object text1, text2, time1, time2;  // +0x78 .. +0xa8
    bool active;                        // +0xb8
    string end = "";                    // +0xc0
    bool finished;                      // +0xc8
    int period;                         // +0xd0 m_timer: Timer::m_nPeriod (0 = not armed)
    long start;                         //        Timer::m_nStart
    CastingParam drawn;                 // ours: the cast the gauge shows, for a load in the other form while it runs
    string caption;                     // ours: the caption it has now, the param's or the one set since
    bool textBound, timeBound;          // ours: text1/text2 and time1/time2 of a gauge without a movie

    /// <summary>The bar the engine draws in place of the movie (<see cref="UiController.PartHost"/>), null with the movie.</summary>
    public NativeCastBar Bar { get; private set; }

    /// <summary>The client's bar has nothing to do here. Ours: loaded again in the other form while a cast is drawn, that cast goes on
    /// from where it is.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        Bar = PartHost == null ? null : new NativeCastBar(Host, PartHost.Entity, () => NowMs()) { Completed = OnCastingComplete };
        if (drawn is not { } p || !active || finished || Host.Entity == null) return;
        bool timed = timeBound || time1 != null;
        ReleaseWidgets();
        BindTextFields(timed);
        if (Bar != null) { Draw(p); return; }
        double ran = Math.Clamp(NowMs() - start, 0, p.Duration), share = p.Duration <= 0 ? 1 : ran / p.Duration;
        if (p.N10 != 0) share *= share;
        Host.Invoke("startCasting", p.Start + (float)share * (p.Scale - p.Start), p.Scale, caption, (int)(p.Duration - ran), p.ShowTime, p.Str18, p.Str20, p.N10);
    }

    void Draw(CastingParam p) => Bar.Start(p.Start, p.Scale, caption, p.Duration, p.ShowTime, p.Str18, p.Str20, p.N10 != 0, start);

    /// <summary>The middle of the bar stands this far above the screen's lower edge, measured on the running movie of each data set;
    /// the one of the western client stands higher.</summary>
    const double AboveEdge = 309, AboveEdgeWestern = 334;

    /// <summary>The western client's data is played (its movie has the same layout and another place).</summary>
    public bool Western;

    public override void Layout(double stageW, double stageH)
    {
        if (PartHost == null) { base.Layout(stageW, stageH); return; }
        Host.Set(PartHost.Entity, "x", stageW / 2);
        Host.Set(PartHost.Entity, "y", stageH - (Western ? AboveEdgeWestern : AboveEdge));
    }

    /// <summary>GetListener (@0x1417f5e90).</summary>
    public ICastingEventListener Listener => listener;

    /// <summary>IsCasting (@0x1417f5f90): Timer::IsRunning, armed and not expired.</summary>
    public bool IsCasting => period != 0 && NowMs() - start < period;

    bool Expired => period != 0 && NowMs() - start >= period;

    /// <summary>UIHeadUpDisplay::vfunc_3 (uiheadupdisplay.cpp:64, FUN_1422dc080): the host unloads the movie.</summary>
    public Action UnloadMovie;

    /// <summary>vfunc_3 (@0x1418e1150, uicameraeditdialog.cpp:924-934): hiding drops the cast without calling the caster, then
    /// UIHeadUpDisplay::vfunc_3 (m_68 0 and the movie unloaded).</summary>
    public void Hide()
    {
        ReleaseWidgets();
        listener = null;
        active = false;
        end = "";
        finished = false;
        period = 0;
        drawn = null;
        Bar = null;
        UnloadMovie?.Invoke();
    }

    /// <summary>
    /// Field-leave reset for CUIService::FUN_141adad20(0x620001d) -> FUN_141add0b0(0x4e72) (uiservice.cpp:884,
    /// UICastingBar::vfunc_3 @0x1418e1150) when the HUD keeps the movie loaded across warps (FUN_141ada6f0 reloads 0x4e72
    /// at :818): stops the visible gauge without calling the caster's OnCastingCancelled and resets all cast fields.
    /// </summary>
    public void ResetForFieldUnload()
    {
        InvokeStopCasting("");
        ReleaseWidgets();
        listener = null;
        active = false;
        end = "";
        finished = false;
        period = 0;
    }

    /// <summary>vfunc_28 (@0x1418e11f0): "OnCastingComplete".</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (!string.Equals(name, "OnCastingComplete", StringComparison.OrdinalIgnoreCase)) return false;
        OnCastingComplete();
        return true;
    }

    /// <summary>vfunc_15 (@0x1418e1260), each frame: an expired timer finishes the cast with the end text.</summary>
    public void Process()
    {
        if (Expired) FinishCasting(end);
        Bar?.Step();
    }

    /// <summary>StartCasting (@0x1418e12b0).</summary>
    public void StartCasting(ICastingEventListener l, CastingParam p) => Begin(l, p);

    /// <summary>StartCastingText (@0x1418e12f0): a cast from loose arguments, the other fields the param's defaults.</summary>
    public void StartCastingText(ICastingEventListener l, string text, int duration, bool showTime, bool activeBar, string endText) =>
        Begin(l, new CastingParam { Text = text, Duration = duration, ShowTime = showTime, Active = activeBar, End = endText });

    /// <summary>FUN_1418e1390 (@0x1418e1390): stop with the end text, without calling the caster.</summary>
    public void Cancel() => CancelCasting(end);

    /// <summary>RestartCasting (@0x1418e13c0).</summary>
    public void RestartCasting(ICastingEventListener l, CastingParam p)
    {
        Cancel();
        Begin(l, p);
    }

    /// <summary>SetCastText (@0x1418e1400): both caption lines.</summary>
    public void SetCastText(string text)
    {
        if (textBound || text1 != null) caption = text ?? "";
        if (Bar != null) { if (textBound) Bar.SetText(text); return; }
        if (text1 != null) Host.Set(text1, "text", text);
        if (text2 != null) Host.Set(text2, "text", text);
    }

    /// <summary>SetCastTime (@0x1418e14b0): both time lines.</summary>
    public void SetCastTime(string text)
    {
        if (Bar != null) { if (timeBound) Bar.SetTime(text); return; }
        if (time1 != null) Host.Set(time1, "text", text);
        if (time2 != null) Host.Set(time2, "text", text);
    }

    /// <summary>UpdateValue (@0x1418e1560): the movie's "updateValue".</summary>
    public void UpdateValue(float value)
    {
        if (Bar != null) Bar.Value(value);
        else if (Host?.Entity != null) Host.Invoke("updateValue", value);
    }

    /// <summary>FUN_1418e15d0 (@0x1418e15d0): a running cast's caster is told it was replaced, then the timer starts and, with
    /// the movie and an active bar, the text fields are bound and the movie's startCasting runs.</summary>
    void Begin(ICastingEventListener l, CastingParam p)
    {
        listener?.OnCastingCancelled();
        listener = l;
        active = p.Active;
        end = p.End ?? "";
        finished = false;
        period = p.Duration;            // Timer::Start
        start = NowMs();
        drawn = null;
        if (Host?.Entity != null && p.Active)
        {
            drawn = p;
            caption = p.Text ?? "";
            BindTextFields(p.ShowTime);
            if (Bar != null) Draw(p);
            else Host.Invoke("startCasting", p.Start, p.Scale, p.Text ?? "", p.Duration, p.ShowTime, p.Str18, p.Str20, p.N10);
        }
    }

    /// <summary>CancelCasting (@0x1418e18a0).</summary>
    void CancelCasting(string text)
    {
        InvokeStopCasting(text);
        EndCasting();
    }

    /// <summary>InvokeStopCasting (@0x1418e18e0): only an active, unfinished cast stops the movie's gauge.</summary>
    void InvokeStopCasting(string text)
    {
        if (Host?.Entity == null || !active || finished) return;
        if (Bar != null) Bar.Stop(text);
        else Host.Invoke("stopCasting", (object)(text ?? ""));
    }

    /// <summary>FinishCasting (@0x1418e19c0).</summary>
    void FinishCasting(string text)
    {
        InvokeStopCasting(text);
        OnCastingComplete();
    }

    /// <summary>OnCastingComplete (@0x1418e1a00): the caster's OnCastingFinished, then the reset.</summary>
    void OnCastingComplete()
    {
        listener?.OnCastingFinished();
        EndCasting();
    }

    /// <summary>EndCasting (@0x1418e1a50).</summary>
    void EndCasting()
    {
        period = 0;                     // Timer::Reset
        listener = null;
        finished = true;
        active = false;
        ReleaseWidgets();
    }

    /// <summary>ReleaseWidgets (@0x1418e1ab0).</summary>
    void ReleaseWidgets()
    {
        text1 = text2 = time1 = time2 = null;
        textBound = timeBound = false;
    }

    /// <summary>BindTextFields (@0x1418e1b20).</summary>
    void BindTextFields(bool showTime)
    {
        textBound = true;
        timeBound |= showTime;
        if (Bar != null) return;
        if (showTime)
        {
            time1 = Host.Child("m_timetext1");
            time2 = Host.Child("m_timetext2");
        }
        text1 = Host.Child("m_text1");
        text2 = Host.Child("m_text2");
    }
}
