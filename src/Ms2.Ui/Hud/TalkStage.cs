using System.Globalization;
using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>What of the talk window has to be drawn again.</summary>
[Flags]
public enum TalkDirty
{
    None = 0,
    /// <summary>The name, the text and the reward's words: a new page or text.</summary>
    Page = 1,
    Choices = 2, Buttons = 4, Faces = 8, Plate = 16, Scroll = 32,
    /// <summary>Which reward items are there.</summary>
    Items = 64,
    /// <summary>The hovered or pressed part.</summary>
    Hover = 128,
    /// <summary>What slides or fades (<see cref="TalkStage.Moving"/>): only places and opacities.</summary>
    Motion = 256,
    Fade = 512,
    All = 1023,
}

/// <summary>
/// What the npc talk shows, whichever window shows it: its page, the portraits and the picture behind it, the fade over the screen,
/// what comes in and goes, and when the controller hears of it. It knows no engine type and sends nothing: input goes to
/// <see cref="Report"/> and from there to <see cref="TalkCinematicController"/>, which has the checks, the sounds and the packets.
/// Places are the original stage's units (1920 x 1200); times are its frames, 60 a second.
/// </summary>
public class TalkStage
{
    public const double Width = 1920, Height = 1200;
    public const double Fps = 60;
    const double LongestStep = 0.05;

    // ---- what the host gives

    public Func<UiHost, AsObject> Opening;
    /// <summary>The window is placed: its scale and corner in stage units.</summary>
    public Action<double, double, double> Placed;
    public Action<string, object[]> Report;
    public Func<string, string> Translate;
    /// <summary>The frames that pass in one sixtieth of a second (a shorter opening and closing).</summary>
    public Func<double> Speed;

    // ---- the page

    public string Npc { get; private set; } = "";
    public string Script { get; private set; } = "";
    public IReadOnlyList<TalkChoice> Choices { get; private set; } = Array.Empty<TalkChoice>();
    public int ChoiceCount => Choices.Count;
    /// <summary>The choices the keys pick from. Another text takes the list off the page, but as in the original the page still waits for
    /// one of its choices: the keys go on picking.</summary>
    public int PickCount { get; private set; }
    /// <summary>The buttons' texts; null = the button is not there.</summary>
    public string EndText { get; private set; }
    public string NextText { get; private set; }
    /// <summary>The reward the page shows, null for none.</summary>
    public TalkPageReward Reward { get; private set; }
    /// <summary>The reward's lines from top to bottom.</summary>
    public IReadOnlyList<(TalkGain Gain, string Text)> Values => values;
    readonly List<(TalkGain, string)> values = new();
    TalkPageReward kept;
    /// <summary>The quest the page speaks of, null for none (<see cref="TalkPage.Quest"/>).</summary>
    public TalkQuest Quest { get; private set; }
    /// <summary>The page's place in its script and the script's pages.</summary>
    public int PageAt { get; private set; }
    public int PageCount { get; private set; }
    /// <summary>What <see cref="TalkPage.OnlyNext"/> says.</summary>
    public bool OnlyNext { get; private set; }
    /// <summary>What <see cref="TalkPage.Turns"/> says.</summary>
    public bool Turns { get; private set; }

    public Ms2.Avm2.AsObject Open(UiHost host) => Opening?.Invoke(host);

    // ---- the place on the screen

    /// <summary>The scale of the window's units and its corner, in stage units.</summary>
    public double Scale { get; private set; } = 1;
    public double X { get; private set; }
    public double Y { get; private set; }
    /// <summary>The left edge and the width of the whole screen in the window's units: the bars and the fade fill it.</summary>
    public double ScreenX { get; private set; }
    public double ScreenY { get; private set; }
    public double ScreenWidth { get; private set; } = Width;
    public double ScreenHeight { get; private set; } = Height;

    public double LowerCutY => Math.Floor(Y + 773 * Scale + 50);
    public double IllustX => Math.Floor(X + 840 * Scale);

    /// <summary>The original window's fit: by its width while the screen's shape lies between 2:1 and 16:10, by its height
    /// otherwise, always one stage unit larger than the screen. In a part of the screen the page keeps to it; the bars and the fade
    /// still fill the screen.</summary>
    public virtual void SetStage(double clientWidth, double clientHeight, double scale, double left = 0)
    {
        double shape = clientHeight / clientWidth;
        if (shape > 0.5 && shape < 0.625)
            (Scale, X, Y) = ((clientWidth + 1) * scale / Width, 0, (clientHeight - clientWidth / 1.6) * scale + 1);
        else
            (Scale, X, Y) = ((clientHeight + 1) * scale / Height, (clientWidth - 1.6 * clientHeight) / 2 * scale, 0);
        X += left * scale;
        (ScreenX, ScreenY, ScreenWidth, ScreenHeight) = (-X / Scale, -Y / Scale, (clientWidth + 2 * left) * scale / Scale, clientHeight * scale / Scale);
        Placed?.Invoke(Scale, X, Y);
        Mark(TalkDirty.All);
    }

    // ---- opening and closing

    enum Phase { Waiting, Opening, Open, Closing, Closed }
    Phase phase;
    double frame;   // of the phase
    const double LowerIn = 21, UpperIn = 14, FacesIn = 21, LoadedAt = 29, OutTime = 9, ScriptOut = 6, ClosedAt = 15, LowerDrop = 168, LowerOut = 100;
    const double UpperHeight = 73;

    /// <summary>The page is up and takes the mouse.</summary>
    public bool Ready => phase == Phase.Open;

    static double Out(double t) => t >= 1 ? 1 : t <= 0 ? 0 : 1 - (1 - t) * (1 - t);

    /// <summary>How far the lower bar and the panel's picture stand under their place, and how high the upper bar over its own.</summary>
    public double LowerShift => phase switch
    {
        Phase.Open => 0, Phase.Closing => LowerOut * Out(frame / OutTime), Phase.Opening => LowerDrop * (1 - Out(frame / LowerIn)), _ => LowerDrop,
    };
    public double LowerAlpha => phase switch { Phase.Open => 1, Phase.Closing => 1 - Out(frame / OutTime), Phase.Opening => Out(frame / LowerIn), _ => 0 };
    public double UpperShift => -UpperHeight * (1 - UpperAlpha);
    public double UpperAlpha => phase switch
    {
        Phase.Open => 1, Phase.Closing => 1 - Math.Pow(Math.Min(1, frame / OutTime), 2), Phase.Opening => Out(frame / UpperIn), _ => 0,
    };
    /// <summary>The page over the panel.</summary>
    public double ScriptAlpha => phase switch { Phase.Open => 1, Phase.Closing => 1 - Out(frame / ScriptOut), _ => 0 };

    public void Start(TalkFace? left, TalkFace? right)
    {
        waiting = (left, right);
        (phase, frame) = (Phase.Opening, 0);
        Mark(TalkDirty.All);
    }
    (TalkFace? Left, TalkFace? Right)? waiting;

    public virtual void Close()
    {
        if (phase is Phase.Closing or Phase.Closed) return;
        Leaving();
        waiting = null;
        foreach (var f in faces) f.Leave();
        plate.To(null);
        (phase, frame) = (Phase.Closing, 0);
        Mark(TalkDirty.Motion | TalkDirty.Faces | TalkDirty.Plate);
    }

    // ---- the portraits and the picture between them

    /// <summary>One side's portrait: it slides 40 units forward to speak, back to listen, and fades in or out when it comes or goes.</summary>
    public sealed class Face
    {
        const double Time = 9, Way = 40;
        enum Move { Gone, Come, Speak, Listen, LeaveSpeaking, LeaveListening }
        Move move;
        double at = Time;

        public string Picture { get; private set; }
        public bool Moving => at < Time;
        public bool Shown => move != Move.Gone && Picture != null;
        bool Speaks => move is Move.Come or Move.Speak;

        public double Shift => move switch
        {
            Move.Come or Move.Speak => Way * Out(at / Time), Move.Listen or Move.LeaveSpeaking => Way * (1 - Out(at / Time)), _ => 0,
        };
        public double Alpha => move switch
        {
            Move.Come => Out(at / Time), Move.LeaveSpeaking => 1 - Out(at / Time), Move.LeaveListening => 1 - Math.Min(1, at / Time), Move.Gone => 0, _ => 1,
        };

        /// <summary>How much of its colour the portrait has: the one who listens is grey.</summary>
        public double Colour => move switch { Move.Speak or Move.Listen => Shift / Way, Move.LeaveListening => 0, _ => 1 };

        /// <summary>Whether the picture is another one.</summary>
        public bool To(TalkFace? face)
        {
            if (face is not { Picture: not (null or "" or "empty") } f) { Leave(); return false; }
            bool gone = move is Move.Gone or Move.LeaveSpeaking or Move.LeaveListening, other = Picture != f.Picture;
            if (!gone && !other && Speaks == f.Speaks) return false;
            move = f.Speaks ? gone ? Move.Come : Move.Speak : Move.Listen;
            at = 0;
            Picture = f.Picture;
            return other || gone;
        }

        public void Leave()
        {
            if (move is Move.Gone or Move.LeaveSpeaking or Move.LeaveListening) return;
            move = Speaks ? Move.LeaveSpeaking : Move.LeaveListening;
            at = 0;
        }

        /// <summary>Whether it was the last step of leaving.</summary>
        internal bool Step(double frames)
        {
            if (!Moving) return false;
            at = Math.Min(Time, at + frames);
            if (Moving || move is not (Move.LeaveSpeaking or Move.LeaveListening)) return false;
            (move, Picture) = (Move.Gone, null);
            return true;
        }
    }
    readonly Face[] faces = { new(), new() };
    public Face Left => faces[0];
    public Face Right => faces[1];

    void SetFaces(TalkFace? left, TalkFace? right)
    {
        bool other = Left.To(left);
        other |= Right.To(right);
        Mark(other ? TalkDirty.Faces | TalkDirty.Motion : TalkDirty.Motion);
    }

    /// <summary>The picture between the portraits: it fades in when it is another one, and out when the page has none.</summary>
    sealed class PlatePicture
    {
        const double Time = 9;
        public string Picture;
        public bool Leaving;
        public double At = Time;
        public bool Moving => At < Time;

        public bool To(string picture)
        {
            if (string.IsNullOrEmpty(picture))
            {
                if (Picture != null && !Leaving) (Leaving, At) = (true, 0);
                return false;
            }
            if (Picture == picture && !Leaving) return false;
            (Picture, Leaving, At) = (picture, false, 0);
            return true;
        }

        public bool Step(double frames)
        {
            if (!Moving) return false;
            At = Math.Min(Time, At + frames);
            if (Moving || !Leaving) return false;
            (Picture, Leaving) = (null, false);
            return true;
        }
        /// <summary>The clip comes in a tenth a frame and stops before its last: it stays a little translucent, and goes from full.</summary>
        public double Alpha => Picture == null ? 0 : Leaving ? 1 - At / Time : At / (Time + 1);
    }
    readonly PlatePicture plate = new();
    public string PlateImage => plate.Picture;
    public double PlateAlpha => plate.Alpha;

    // ---- the fade over the screen

    double fadeAt, fadeTime;
    bool fadeIn;
    /// <summary>What covers the screen ("mask_black", "mask_white"), null before the first fade; it stays as its last fade left it.</summary>
    public string FadeMask { get; private set; }
    bool Fading => fadeAt < fadeTime;
    public double FadeAlpha
    {
        get
        {
            double t = Fading ? fadeAt / fadeTime : 1;
            return FadeMask == null ? 0 : fadeIn ? 1 - t : t;
        }
    }
    public bool CanNext => !Fading;
    /// <summary>The page's two buttons are away while the screen fades.</summary>
    public bool ButtonsShown => !Fading;

    void StartFade(TalkFade? fade)
    {
        if (fade is not { } f || f.Action is not ("fadein" or "fadeout")) return;
        (FadeMask, fadeIn, fadeAt, fadeTime) = (f.Movie, f.Action == "fadein", 0, f.Value / 1000.0);
        Mark(TalkDirty.Fade | TalkDirty.Motion | TalkDirty.Buttons);
    }

    // ---- a page

    public void SetPage(TalkPage page)
    {
        if (phase is Phase.Waiting or Phase.Opening) (phase, frame) = (Phase.Open, 0);
        Npc = page.Npc ?? "";
        (Quest, PageAt, PageCount, OnlyNext, Turns) = (page.Quest, page.At, page.Count, page.OnlyNext, page.Turns);
        SetFaces(page.Left, page.Right);
        if (plate.To(page.ImagePlate)) Mark(TalkDirty.Plate);
        StartFade(page.Fade);
        SetButtons(page.Button);
        PickCount = page.Choices?.Count ?? 0;
        Fill(page.Script, page.Choices, page.Reward, true);
        Mark(TalkDirty.All & ~(TalkDirty.Faces | TalkDirty.Plate | TalkDirty.Fade));
    }

    public void SetText(string script, TalkFace? left, TalkFace? right)
    {
        SetFaces(left, right);
        var reward = kept;
        kept = null;
        Fill(script, null, reward, false);
        Mark(TalkDirty.Page | TalkDirty.Choices | TalkDirty.Items | TalkDirty.Scroll);
    }

    public void KeepReward(TalkPageReward reward) => kept = reward;

    void Fill(string script, IReadOnlyList<TalkChoice> choices, TalkPageReward reward, bool page)
    {
        Script = script ?? "";
        Choices = choices ?? Array.Empty<TalkChoice>();
        SetReward(reward);
        Filled(page);
        if (rewardTold) Told();
    }

    /// <summary>A page (<paramref name="page"/>) or another text on it is in: its places are to be found.</summary>
    protected virtual void Filled(bool page) { }
    /// <summary>What lies under a resting mouse may be another part now.</summary>
    protected virtual void PlacesChanged() { }
    /// <summary>The window begins to close.</summary>
    protected virtual void Leaving() { }

    void Told() => Report?.Invoke("onTalkComplete", Array.Empty<object>());

    /// <summary>"next|end" makes both buttons, one text the end button when it names its key (Esc) and the next button otherwise.</summary>
    void SetButtons(string text)
    {
        (NextText, EndText) = (null, null);
        if (string.IsNullOrEmpty(text)) return;
        int bar = text.IndexOf('|');
        if (bar >= 0)
        {
            int more = text.IndexOf('|', bar + 1);
            (NextText, EndText) = (text[..bar], more < 0 ? text[(bar + 1)..] : text[(bar + 1)..more]);
        }
        else if (text.Contains("esc", StringComparison.OrdinalIgnoreCase)) EndText = text;
        else NextText = text;
    }

    // ---- the reward

    /// <summary>The frames a reward takes until the talk goes on, and what comes when.</summary>
    const double RewardEnd = 58, MaidEnd = 48;
    public const double TitleAt = 0, ValuesAt = 9, SlideTime = 9, FirstItemAt = 18, ItemEvery = 10, ShineFrom = 28, ShineTime = 20;
    /// <summary>The effects over the last item end this long after it came.</summary>
    const double EffectsTime = 60;

    /// <summary>The frame of the reward's own time, which starts with its page.</summary>
    public double RewardFrame { get; private set; } = double.PositiveInfinity;
    double End => Reward?.ByMaid == true ? MaidEnd : RewardEnd;
    bool rewardTold = true;

    /// <summary>A reward does not come in piece by piece: it stands with its page. The controller hears of it as late as from the
    /// window where it comes in, or by <see cref="Skip"/>, so that a held key goes on alike.</summary>
    public bool AtOnce { get; init; }
    double untold;      // the frames until then
    /// <summary>A reward stands with its page and the controller has not heard of it yet: time passes, nothing moves.</summary>
    public bool Waits => AtOnce && !rewardTold;

    /// <summary>The items the reward has places for.</summary>
    public int ItemCount => Reward == null ? 0 : Math.Min(Reward.Items.Count, Reward.ByMaid ? 1 : TalkPageReward.MaxItems);
    /// <summary>The frame an item comes at.</summary>
    public double ItemAt(int at) => FirstItemAt + at * ItemEvery;
    public bool ItemShown(int at) => RewardFrame >= ItemAt(at);

    void SetReward(TalkPageReward reward)
    {
        values.Clear();
        Reward = null;
        RewardFrame = double.PositiveInfinity;
        rewardTold = true;
        if (reward == null) return;
        if (reward.ByMaid)
        {
            if (!string.IsNullOrEmpty(reward.Affinity)) values.Add((TalkGain.Exp, reward.Affinity));
            if (!string.IsNullOrEmpty(reward.Mood)) values.Add((TalkGain.Fame, reward.Mood));
        }
        else
        {
            foreach (var gain in ListedGains)
                foreach (var (g, amount) in reward.Gains)
                    if (g == gain && TextOf(g, amount) is { } text) values.Add((g, text));
        }
        if (values.Count == 0 && reward.Items.TrueForAll(static i => i == null)) return;
        Reward = reward;
        (RewardFrame, untold, rewardTold) = (0, End, reward.Ahead);
        if (AtOnce || reward.Ahead) RewardFrame = End + EffectsTime;
        LuckyFrame = 0;
        if (Lucky) PlayFirework();
    }

    /// <summary>A maid's lucky gift: it comes with the firework, and its glow runs as long as it is shown.</summary>
    public bool Lucky => Reward is { ByMaid: true, Jackpot: true } && ItemCount > 0;
    /// <summary>The frames since the lucky gift came: its glow starts over at its end.</summary>
    public double LuckyFrame { get; private set; }

    /// <summary>The amounts from top to bottom.</summary>
    static readonly TalkGain[] ListedGains =
        { TalkGain.Exp, TalkGain.Meso, TalkGain.Merat, TalkGain.Karma, TalkGain.Lu, TalkGain.GuildExp, TalkGain.GuildFund, TalkGain.Fame };

    /// <summary>An amount as its line shows it, null for nothing: the client groups some numbers itself, the guild's here.</summary>
    string TextOf(TalkGain gain, object amount)
    {
        string text = amount is string s ? s : Convert.ToDouble(amount, CultureInfo.InvariantCulture) is var n && n != 0 ?
            n.ToString(gain is TalkGain.GuildExp or TalkGain.GuildFund ? "#,0" : "0", CultureInfo.InvariantCulture) : null;
        if (string.IsNullOrEmpty(text) || text == "0") return null;
        return gain switch
        {
            TalkGain.Exp => Text("$s_talk_script_reward_exp", text),
            TalkGain.GuildExp => Text("$s_quest_info_guild_exp", text),
            TalkGain.Fame => Text("$s_talk_script_reward_fame", text),
            _ => text,
        };
    }

    string Text(string key, string value) => (Translate?.Invoke(key) ?? key).Replace("{0}", value);

    public void Skip()
    {
        if (rewardTold) return;
        RewardFrame = End + EffectsTime;
        Mark(TalkDirty.Motion | TalkDirty.Items);
        TellReward();
    }

    void TellReward()
    {
        if (rewardTold) return;
        rewardTold = true;
        Told();
    }

    /// <summary>The frame of the firework over the window, negative when there is none.</summary>
    public double FireworkFrame { get; private set; } = -1;
    public const double FireworkTime = 120;
    public void PlayFirework() { FireworkFrame = 0; Mark(TalkDirty.Motion); }

    // ---- time

    /// <summary>Something slides, fades or plays.</summary>
    public bool Moving => phase is Phase.Opening or Phase.Closing || Left.Moving || Right.Moving || plate.Moving || Fading || RewardMoving || FireworkFrame >= 0;
    public bool RewardMoving => Reward != null && (RewardFrame < End + EffectsTime || Lucky && !AtOnce);

    public virtual void Advance(double dt)
    {
        if (Fading)
        {
            fadeAt += dt;
            Mark(TalkDirty.Motion);
            if (!Fading) { Mark(TalkDirty.Buttons); PlacesChanged(); }
        }
        if (Waits && (untold -= dt * Fps) <= 0) TellReward();
        if (!Moving) return;
        // a long frame, as the one that built the window, does not skip its motion
        double frames = (phase == Phase.Opening ? Math.Min(dt, LongestStep) : dt) * Fps * (phase is Phase.Opening or Phase.Closing ? Speed?.Invoke() ?? 1 : 1);
        Mark(TalkDirty.Motion);
        if (Left.Step(frames) | Right.Step(frames)) Mark(TalkDirty.Faces);
        if (plate.Step(frames)) Mark(TalkDirty.Plate);
        if (FireworkFrame >= 0 && (FireworkFrame += frames) >= FireworkTime) FireworkFrame = -1;
        if (RewardMoving)
        {
            int there = ItemsThere();
            RewardFrame += frames;
            LuckyFrame += frames;
            if (ItemsThere() != there) { Mark(TalkDirty.Items); PlacesChanged(); }
            if (RewardFrame >= End) TellReward();
        }
        if (phase == Phase.Opening)
        {
            frame += frames;
            if (frame >= FacesIn && waiting is { } w) { waiting = null; SetFaces(w.Left, w.Right); }
            if (frame < LoadedAt) return;
            (phase, frame) = (Phase.Open, 0);
            Report?.Invoke("onLoadComplete", Array.Empty<object>());
        }
        else if (phase == Phase.Closing)
        {
            frame += frames;
            if (frame < ClosedAt) return;
            phase = Phase.Closed;
            Report?.Invoke("onCloseComplete", Array.Empty<object>());
        }
    }

    int ItemsThere()
    {
        int n = 0;
        while (n < ItemCount && ItemShown(n)) n++;
        return n;
    }

    // ---- what is to be drawn

    TalkDirty dirty;
    public Action Changed { get; set; }
    public bool Dirty => dirty != 0;

    protected void Mark(TalkDirty what)
    {
        bool first = dirty == 0;
        dirty |= what;
        if (first) Changed?.Invoke();
    }
    public void MarkAll() => Mark(TalkDirty.All);
    public void Wake() => Changed?.Invoke();

    public TalkDirty TakeDirty()
    {
        var d = dirty;
        dirty = 0;
        return d;
    }
}
