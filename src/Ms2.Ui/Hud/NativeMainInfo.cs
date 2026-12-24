using System.Globalization;
using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

/// <summary>
/// The main bar's middle without its movie (ours): HP, SP and EP, the job, the name line, the mount's own bars, and the line of news
/// over them. <see cref="MainPlayerInfoController"/> says what it shows, a canvas draws it. The places, sizes and colours of the
/// frames stay in the player's movie file; here is which frame each part stands at and what starts it, measured on the running bar
/// of both data sets. What stands still costs nothing.
/// </summary>
public sealed class NativeMainInfo : NativeHudPart
{
    /// <summary>The clip all of it stands in, by its frames: it goes out and the mount's comes in, and back. The way back runs over the
    /// timeline's end (<see cref="InfoFrames"/>) into the entry.</summary>
    internal const int InfoFrames = 60, Entered = 15, MountFirst = 16, MountLast = 45, BackLast = InfoFrames + Entered;
    /// <summary>The hexagon's clip: a hit shakes it, and runs on through the entry's frames.</summary>
    const int StatFrames = 30, HitFirst = 15, HitLast = StatFrames + 14;
    /// <summary>The job's battle light: it comes on, and goes out.</summary>
    const int BattleLast = 14, PeaceFirst = 15, PeaceLast = 29;
    /// <summary>The infinity mark over the SP: it comes and goes; the last frame of each shows the clip's first.</summary>
    const int InfinityFirst = 1, InfinityLast = 70, InfinityOutFirst = 71, InfinityOutLast = 90;
    const int WarningLast = 39;
    /// <summary>The HP share from which the warning light is on.</summary>
    public const double WarningShare = 0.3;
    public const int EpGauges = 6;
    /// <summary>The mount's bars at their full width.</summary>
    public const double MountFull = 287;

    /// <summary>What has to be drawn again.</summary>
    [Flags]
    public enum Marks
    {
        None = 0, Info = 1, Shake = 2, Hp = 4, Sp = 8, Ep = 16, Numbers = 32, Tag = 64, Job = 128, Battle = 256, Warning = 512,
        Infinity = 1024, Mount = 2048, MountHp = 4096, MountSp = 8192, Leave = 16384, Message = 32768, Lines = 65536, Picture = 131072,
        All = 262143,
    }

    static readonly object Body = new(), LeaveButton = new();

    readonly MainPlayerInfoController controller;
    readonly Reel info = new(), stat = new(14), battle = new(PeaceLast), warning = new(), infinity = new(), leave = new(LeaveOff + 9);
    readonly Reel[] ep = new Reel[EpGauges];
    readonly PartPlace leaveAt;
    (long Cur, long Max) hp, sp;
    string name = "", jobName = "";
    uint level;

    public Marks Marked { get; private set; } = Marks.All;

    /// <summary>The frame of the whole, and that of the hexagon.</summary>
    public int InfoFrame => info.Frame % InfoFrames;
    public int StatFrame => stat.Frame % StatFrames;
    public int BattleFrame => battle.Frame;
    public int WarningFrame => warning.Frame;
    public int InfinityFrame => infinity.Frame is InfinityLast or InfinityOutLast ? 0 : infinity.Frame;
    public int LeaveFrame => leave.Frame;

    public StatusFill Hp { get; } = new();
    public StatusFill Sp { get; } = new();
    public BarFill MountHp { get; } = new(MountFull, 0);
    public BarFill MountSp { get; } = new(MountFull, 0);
    public MessageLine Message { get; } = new();

    public string HpText => hpText.Text;
    public string MaxHpText => maxHpText.Text;
    public string SpText => spText.Text;
    public string MaxSpText => maxSpText.Text;
    public string MountHpText { get; private set; } = "";
    public string MountSpText { get; private set; } = "";

    /// <summary>A number with its text, which is made anew only for another number.</summary>
    struct Number
    {
        long? of;
        string text;
        public readonly string Text => text ?? "";
        public bool Set(long n)
        {
            if (n == of) return false;
            (of, text) = (n, Digits(n));
            return true;
        }
    }

    Number hpText, maxHpText, spText, maxSpText;
    /// <summary>Level, job and name in one line.</summary>
    public string Tag { get; private set; } = "";
    /// <summary>What the letters of that line fill once the hexagon is in, in the space of <see cref="NativeHudPart.Root"/>: who draws
    /// them says it. Empty before.</summary>
    public RectD TagLetters { get; set; }
    public bool TagShown { get; private set; } = true;
    public uint Job { get; private set; }
    public bool WarningShown { get; private set; }
    public bool InfinityShown { get; private set; }

    /// <summary>The character rides a mount that has its own bars: HP and SP go there and not to the hexagon.</summary>
    public bool OnMount { get; private set; }
    /// <summary>The mount's name is shown: not while the values are hidden for a game.</summary>
    public bool NameShown => OnMount && !HideAndSeek;
    /// <summary>The hexagon is out, and the mount's part is in.</summary>
    public bool Away { get; private set; }
    public string MountName { get; private set; } = "";
    /// <summary>The mount has a button to get off.</summary>
    public bool CanLeave { get; private set; }
    /// <summary>The mount's face is asked for.</summary>
    public bool PictureShown { get; private set; }
    /// <summary>The address of the picture of the mount's face.</summary>
    public string FaceImage => "img://" + Host.Id + ":" + RideeAvatar.ImageName + "/100/100";
    public bool HideAndSeek { get; private set; }

    protected override int TooltipId => -12;

    /// <summary>The frame a gauge of the EP stands at: it stays full, stays empty, is used, or comes back.</summary>
    public int EpFrame(int i) => ep[i].Frame;

    const int EpStays = 0, EpEmpty = 10, EpUsed = 20, EpBack = 30, EpEnd = 44;
    const int LeaveUp = 0, LeaveOver = 10, LeaveDown = 20, LeaveOff = 30;

    /// <summary>The part on <paramref name="root"/>, its place in the bar; <paramref name="leaveAt"/>: where the button to get off
    /// stands while the mount's part is in.</summary>
    public NativeMainInfo(MainPlayerInfoController controller, object root, PartPlace leaveAt) : base(controller.Host, root)
    {
        (this.controller, this.leaveAt) = (controller, leaveAt);
        for (int i = 0; i < EpGauges; i++) ep[i] = new Reel(EpEmpty + 9);
        info.Play(1, Entered);
        warning.Play(0, WarningLast, true);
        Listen("mouseDown", Down);
        Listen("mouseUp", () => { if (LeaveInUse) RunLeave(pointed == LeaveButton ? LeaveOver : LeaveUp); });
        HitsChanged();
    }

    /// <summary>All values anew: the bar comes in again, and HP and SP move from where they stood.</summary>
    public void Init(in MainBarStatus s)
    {
        (level, name) = (s.Level, s.Name);
        SetJob(s.Job, s.JobName);
        SetStatus(ref hp, s.Hp, s.MaxHp);
        SetStatus(ref sp, s.Sp, s.MaxSp);
        ShowStatus();
        Hp.Go(Share(hp));
        Sp.Go(Share(sp));
        SetEp(s.Ep, s.Ep, s.MaxEp);
        SetBattle(s.Battle);
        Away = false;
        info.Play(1, Entered);
        HitsChanged();
        Mark(Marks.All);
    }

    static void SetStatus(ref (long Cur, long Max) of, long cur, long max) => of = (cur, max);
    static double Share((long Cur, long Max) v) => v.Max > 0 ? (double)v.Cur / v.Max : 0;
    static string Digits(long n) => n.ToString(CultureInfo.InvariantCulture);
    static string OfText((long Cur, long Max) v) => Digits(v.Cur) + " / " + Digits(v.Max);

    // the hexagon's numbers and the light of a low HP, whose clip pauses while it is hidden and goes on from there
    void ShowStatus()
    {
        if (hpText.Set(hp.Cur) | maxHpText.Set(hp.Max) | spText.Set(sp.Cur) | maxSpText.Set(sp.Max)) Mark(Marks.Numbers);
        bool low = hp.Max > 0 && Share(hp) <= WarningShare;
        if (low == WarningShown) return;
        WarningShown = low;
        Mark(Marks.Warning);
    }

    /// <summary>On a mount with its own bars only those move; the hexagon takes the values when it comes back.</summary>
    public void SetHp(long cur, long max)
    {
        bool other = hp != (cur, max);
        SetStatus(ref hp, cur, max);
        if (OnMount)
        {
            if (other) MountHpText = OfText(hp);
            MountHp.Go(Share(hp));
            Mark(Marks.MountHp);
            return;
        }
        Hp.Go(Share(hp));
        ShowStatus();
    }

    public void SetSp(long cur, long max)
    {
        bool other = sp != (cur, max);
        SetStatus(ref sp, cur, max);
        if (OnMount)
        {
            if (other) MountSpText = OfText(sp);
            MountSp.Go(Share(sp));
            Mark(Marks.MountSp);
            return;
        }
        Sp.Go(Share(sp));
        ShowStatus();
    }

    static bool EpFull(uint ep, uint max, int i) => max > 0 && (double)ep * EpGauges >= (double)max * (i + 1);

    /// <summary>Six gauges share the EP; one is full when the EP fills its whole share. Every call runs all six, from what
    /// <paramref name="before"/> filled and not from what they showed.</summary>
    public void SetEp(uint before, uint cur, uint max)
    {
        for (int i = 0; i < EpGauges; i++)
        {
            bool had = EpFull(before, max, i);
            int from = EpFull(cur, max, i) ? had ? EpStays : EpBack : had ? EpUsed : EpEmpty;
            ep[i].Play(from, from == EpBack ? EpEnd : from + 9);
        }
        Mark(Marks.Ep);
    }

    public void SetLevel(uint level)
    {
        this.level = level;
        NewTag();
    }

    public void SetName(string name)
    {
        this.name = name;
        NewTag();
    }

    public void SetJob(uint job, string name)
    {
        jobName = name;
        if (Job != job) { Job = job; Mark(Marks.Job); }
        NewTag();
    }

    void NewTag()
    {
        string tag = "LV " + Digits(level) + " " + jobName + " " + name;
        if (tag == Tag) return;
        Tag = tag;
        Mark(Marks.Tag);
    }

    public void ShowTag(bool shown)
    {
        if (TagShown == shown) return;
        TagShown = shown;
        Mark(Marks.Tag);
    }

    /// <summary>The character was hurt: the hexagon's middle shakes, from the start also when it still shook.</summary>
    public void Hit()
    {
        stat.Play(HitFirst, HitLast);
        Mark(Marks.Shake);
    }

    public void SetBattle(bool on)
    {
        if (on) battle.Play(0, BattleLast); else battle.Play(PeaceFirst, PeaceLast);
        Mark(Marks.Battle);
    }

    public void SetInfinity(bool shown)
    {
        InfinityShown = shown;
        if (shown) infinity.Play(InfinityFirst, InfinityLast); else infinity.Play(InfinityOutFirst, InfinityOutLast);
        Mark(Marks.Infinity);
    }

    /// <summary>The character got on a mount, or left it. A mount without own values to show still brings its bars, without a name.</summary>
    public void Ride(in MainBarRide r)
    {
        SetStatus(ref hp, r.Hp, r.MaxHp);
        SetStatus(ref sp, r.Sp, r.MaxSp);
        OnMount = r.Riding;
        (MountName, CanLeave) = (r.Mount ?? "", r.Mount != null && r.CanLeave);
        if (OnMount)
        {
            (MountHpText, MountSpText) = (OfText(hp), OfText(sp));
            MountHp.Set(Share(hp));
            MountSp.Set(Share(sp));
            Run(MountFirst, MountLast);
            if (CanLeave) RunLeave(LeaveUp);
            Mark(Marks.MountHp | Marks.MountSp);
            return;
        }
        Hp.Go(Share(hp));
        Sp.Go(Share(sp));
        ShowStatus();
        // the movie does not come back from a mount whose ride went on after a hide and seek: its clip stops on this very frame
        Run(MountLast, BackLast);
    }

    /// <summary>The hexagon leaves for a game that shows no values, and comes back. A mount's bars stay as they were.</summary>
    public void SetHideAndSeek(bool on)
    {
        HideAndSeek = on;
        if (on) Run(MountFirst, MountLast); else Run(1, Entered);
    }

    // runs the whole's clip
    void Run(int from, int to)
    {
        info.Play(from, to);
        Away = to == MountLast;
        HitsChanged();
        Mark(Marks.Info | Marks.Mount | Marks.Leave);
    }

    public void ShowPicture(bool shown)
    {
        if (PictureShown == shown) return;
        PictureShown = shown;
        Mark(Marks.Picture);
    }

    public void AppendMessage(string text, string kind)
    {
        Message.Show(text, kind);
        Mark(Marks.Message | Marks.Lines);
    }

    /// <summary>Stage units the message line stands above its place (<see cref="MainPlayerInfoController.MessageLift"/>).</summary>
    public double MessageLift
    {
        get => messageLift;
        set
        {
            if (value == messageLift) return;
            messageLift = value;
            Mark(Marks.Message);
        }
    }
    double messageLift;

    /// <summary>Lets <paramref name="ms"/> pass, also while the bar is hidden.</summary>
    public void Step(double ms)
    {
        var what = Marks.None;
        if (info.Step(ms)) what |= Marks.Info;
        if (stat.Step(ms)) what |= Marks.Shake;
        if (battle.Step(ms)) what |= Marks.Battle;
        if (WarningShown && warning.Step(ms)) what |= Marks.Warning;
        if (infinity.Step(ms)) what |= Marks.Infinity;
        if (leave.Step(ms)) what |= Marks.Leave;
        for (int i = 0; i < EpGauges; i++) if (ep[i].Step(ms)) what |= Marks.Ep;
        if (Hp.Step(ms)) what |= Marks.Hp;
        if (Sp.Step(ms)) what |= Marks.Sp;
        if (MountHp.Step(ms)) what |= Marks.MountHp;
        if (MountSp.Step(ms)) what |= Marks.MountSp;
        var line = Message.Step(ms);
        if ((line & MessageLine.Change.Frame) != 0) what |= Marks.Message;
        if ((line & MessageLine.Change.Lines) != 0) what |= Marks.Lines;
        if (what != Marks.None) Mark(what);
    }

    void Mark(Marks what)
    {
        Marked |= what;
        Mark();
    }

    public override void MarkAll() => Mark(Marks.All);

    /// <summary>What has to be drawn again since the last call.</summary>
    public Marks TakeMarks()
    {
        var what = Marked;
        Marked = Marks.None;
        return what;
    }

    object pointed;
    const double LeaveWidth = 40, LeaveHeight = 41;
    // what is drawn: the hexagon, or the mount's face and its two bars
    static readonly RectD HexBox = new(215, 0, 168, 188);
    static readonly RectD[] MountBoxes = { new(226, 8, 146, 159), new(386, 35, 302, 53), new(386, 89, 302, 53) };
    RectD LeaveBox => new(leaveAt.X, leaveAt.Y, LeaveWidth * leaveAt.ScaleX, LeaveHeight * leaveAt.ScaleY);
    bool LeaveInUse => Away && OnMount && CanLeave;

    void RunLeave(int from)
    {
        leave.Play(from, from + 9);
        Mark(Marks.Leave);
    }

    // The movie also takes the mouse with the whole fields of its texts, shown or not (the name line, the mount's name, both lines of
    // news); here a click passes where nothing is drawn.
    int MountHits => !Away ? 0 : OnMount ? MountBoxes.Length : 1;

    protected override void AddHits(AsGraphics g)
    {
        if (!Away) g.drawRect(HexBox.X, HexBox.Y, HexBox.W, HexBox.H);
        for (int i = 0; i < MountHits; i++) g.drawRect(MountBoxes[i].X, MountBoxes[i].Y, MountBoxes[i].W, MountBoxes[i].H);
    }

    public override object At(double x, double y)
    {
        if (!Away) return HexBox.Contains(x, y) ? Body : null;
        if (LeaveInUse && LeaveBox.Contains(x, y)) return LeaveButton;
        for (int i = 0; i < MountHits; i++) if (MountBoxes[i].Contains(x, y)) return Body;
        return null;
    }

    public override RectD PlaceOf(object hit) => hit == LeaveButton ? LeaveBox : HexBox;

    protected override void HoverChanged(object hit)
    {
        pointed = hit;
        if (LeaveInUse) RunLeave(hit == LeaveButton ? LeaveOver : LeaveUp);
    }

    void Down()
    {
        if (pointed == null) return;
        Host.Player.External?.Invoke(Host.Id, new object[] { "OnTopMostLayer" });
        if (pointed != LeaveButton) return;
        QuietTip(LeaveButton);
        RunLeave(LeaveDown);
    }

    public override void Press(object hit)
    {
        if (hit == LeaveButton) controller.OnCallback("onRideOff", Array.Empty<object>());
    }

    public override AsTooltip TooltipOf(object hit) =>
        hit == LeaveButton ? AsTooltip.Text("$s_mainplayerinfo_ride_off_tooltip") : null;
}
