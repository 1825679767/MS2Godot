using System.Globalization;
using Ms2.Avm2;
using Ms2.Formats.Options;

namespace Ms2.Ui.Hud;

/// <summary>The parts of the talk window the mouse can be on. A choice and a reward item carry their index.</summary>
public enum TalkSpot { None, Panel, Choice, End, Next, Item, ScrollUp, ScrollDown, ScrollThumb, ScrollTrack }

/// <summary>A place on the talk window.</summary>
public readonly record struct TalkHit(TalkSpot Part, int Index = 0);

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
    /// <summary>What slides or fades (<see cref="TalkWindow.Moving"/>): only places and opacities.</summary>
    Motion = 256,
    Fade = 512,
    All = 1023,
}

/// <summary>
/// The npc talk drawn by the engine, as the original window looks and behaves on a PC: its page, focus, scrolling, motions and what
/// the mouse does. It knows no engine type and sends nothing: input goes to <see cref="Report"/> and from there to
/// <see cref="TalkCinematicController"/>, which has the checks, the sounds and the packets. Places are the original stage's units
/// (1920 x 1200), measured on the running window; times are its frames, 60 a second.
/// </summary>
public class TalkWindow : ITalkWindow, IDrawnWindow
{
    public const double Width = 1920, Height = 1200;
    /// <summary>The panel: the strip at the bottom that takes the mouse, and the name's field that reaches over its edge.</summary>
    public const double PanelX = -1.45, PanelY = 862.85, PanelWidth = 1922, PanelHeight = 338;
    public const double NameX = 472, NameY = 835, NameWidth = 800, NameHeight = 60;
    /// <summary>The shown part of the text and the choices, and where the text starts in it.</summary>
    public const double ViewX = 374, ViewY = 894, ViewWidth = 1088, ViewHeight = 230, TextX = 474, TextWidth = 980;
    /// <summary>The text and the choices move by lines of this height, of which the view holds <see cref="ShownRows"/>.</summary>
    public const double RowHeight = 46;
    public const int ShownRows = 5;
    /// <summary>A choice, from the text's left edge.</summary>
    public const double ChoiceX = 34, ChoiceWidth = 954;
    public const double ButtonY = 1131, ButtonWidth = 168, ButtonHeight = 76, NextX = 1294, EndBesideX = 1124;
    public const double ScrollX = 1460, ScrollY = 894, ScrollWidth = 25, ScrollArrow = 25, ScrollTrack = 188, ScrollThumb = 94.05;
    /// <summary>The reward starts this far under the text's last line; its values, items and a maid's lines stand in it.</summary>
    public const double RewardGap = 2, ValueY = 59, ManyValuesY = 21.5, ValuePitch = 37.5, ItemsX = 320, ItemPitch = 76, ItemY = 58, MaidItemY = 15, MaidY = 16, MaidPitch = 35;
    public const double SlotX = 6, SlotY = 5, SlotSize = 60;
    /// <summary>From this many amounts on the reward has no title.</summary>
    const int ManyValues = 3;

    public const double Fps = 60;
    const double LongestStep = 0.05;

    // ---- what the host gives

    public Func<UiHost, AsObject> Opening;
    /// <summary>The window is placed: its scale and corner in stage units.</summary>
    public Action<double, double, double> Placed;
    public Action<string, object[]> Report;
    /// <summary>A choice was clicked: the controller picks it when one click is enough.</summary>
    public Action<int> Clicked;
    public Func<string, string> Translate;
    public Func<int> ScrollSpeed { set => scroll.ScrollSpeed = value; }
    /// <summary>The frames that pass in one sixtieth of a second (a shorter opening and closing).</summary>
    public Func<double> Speed;
    /// <summary>Lines of a text in the field, as the canvas lays them out; without a canvas its line breaks count.</summary>
    public Func<string, int> Measure;
    /// <summary>The mouse came to another part.</summary>
    public Action<TalkHit, TalkHit> Hovered;

    // ---- the page

    public string Npc { get; private set; } = "";
    public string Script { get; private set; } = "";
    public IReadOnlyList<TalkChoice> Choices { get; private set; } = Array.Empty<TalkChoice>();
    public int ChoiceCount => Choices.Count;
    /// <summary>The choice with the focus.</summary>
    public int Focus { get; private set; }
    /// <summary>The buttons' texts; null = the button is not there.</summary>
    public string EndText { get; private set; }
    public string NextText { get; private set; }
    /// <summary>The end button stands left of the next button, and in its place when it is the only one.</summary>
    public double EndX => NextText != null ? EndBesideX : NextX;
    /// <summary>The reward the page shows, null for none.</summary>
    public TalkPageReward Reward { get; private set; }
    /// <summary>The reward's lines and their places in it.</summary>
    public IReadOnlyList<(TalkGain Gain, string Text, double Y)> Values => values;
    readonly List<(TalkGain, string, double)> values = new();
    TalkPageReward kept;

    /// <summary>The lines the text takes.</summary>
    public int Lines { get; private set; } = 1;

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
    /// otherwise, always one stage unit larger than the screen.</summary>
    public virtual void SetStage(double clientWidth, double clientHeight, double scale)
    {
        double shape = clientHeight / clientWidth;
        if (shape > 0.5 && shape < 0.625)
            (Scale, X, Y) = ((clientWidth + 1) * scale / Width, 0, (clientHeight - clientWidth / 1.6) * scale + 1);
        else
            (Scale, X, Y) = ((clientHeight + 1) * scale / Height, (clientWidth - 1.6 * clientHeight) / 2 * scale, 0);
        (ScreenX, ScreenY, ScreenWidth, ScreenHeight) = (-X / Scale, -Y / Scale, clientWidth * scale / Scale, clientHeight * scale / Scale);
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
        MouseGone();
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
        SetFaces(page.Left, page.Right);
        if (plate.To(page.ImagePlate)) Mark(TalkDirty.Plate);
        StartFade(page.Fade);
        SetButtons(page.Button);
        Fill(page.Script, page.Choices, page.Reward);
        Mark(TalkDirty.All & ~(TalkDirty.Faces | TalkDirty.Plate | TalkDirty.Fade));
    }

    public void SetText(string script, TalkFace? left, TalkFace? right)
    {
        SetFaces(left, right);
        var reward = kept;
        kept = null;
        Fill(script, null, reward);
        Mark(TalkDirty.Page | TalkDirty.Choices | TalkDirty.Items | TalkDirty.Scroll);
    }

    public void KeepReward(TalkPageReward reward) => kept = reward;

    void Fill(string script, IReadOnlyList<TalkChoice> choices, TalkPageReward reward)
    {
        Script = script ?? "";
        Choices = choices ?? Array.Empty<TalkChoice>();
        Focus = 0;
        SetReward(reward);
        Remeasure();
        scroll.MoveTo(0);
        MouseChanged();
        if (Reward == null) Told();
    }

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

    // ---- the text's lines

    /// <summary>The text is laid out anew (another text size).</summary>
    public void Remeasure()
    {
        Lines = Math.Max(1, Measure?.Invoke(Script) ?? BreaksIn(Script));
        double height = Reward != null ? Lines * RowHeight + RewardGap + RewardHeight : (Lines + ChoiceCount) * RowHeight;
        scroll.SetRows(ShownRows + (int)Math.Max(0, Math.Ceiling((height - ViewHeight) / RowHeight)), ShownRows);
    }

    static int BreaksIn(string text)
    {
        int lines = 1;
        foreach (char c in text) if (c == '\n') lines++;
        return lines;
    }

    readonly ListScroll scroll = new() { MinThumb = ScrollThumb, MaxThumb = ScrollThumb };
    /// <summary>The scroll bar, there when the text and the choices do not fit.</summary>
    public ListScroll Scroll => scroll;
    public bool HasScroll => scroll.Last > 0;
    /// <summary>The first shown row.</summary>
    public int FirstRow => scroll.First;

    public TalkWindow()
    {
        scroll.Place(ScrollX, ScrollY, ScrollWidth, ScrollArrow, ScrollTrack);
        scroll.Moved = () => { Mark(TalkDirty.Scroll); MouseChanged(); };
    }

    /// <summary>The top of a choice in the window.</summary>
    public double ChoiceY(int at) => ViewY + (Lines + at - FirstRow) * RowHeight;

    // ---- keys

    public void MoveFocus(int step)
    {
        if (ChoiceCount == 0) { scroll.MoveTo(scroll.First + step); return; }
        if (step > 0)
        {
            // the focus waits until its choice is in view
            if (Lines + Focus >= scroll.First + ShownRows) { scroll.MoveTo(scroll.First + 1); return; }
            FocusChoice(Math.Min(Focus + 1, ChoiceCount - 1));
            if (Lines + Focus >= scroll.First + ShownRows) scroll.MoveTo(scroll.First + 1);
        }
        else
        {
            bool first = Focus == 0;
            FocusChoice(Math.Max(0, Focus - 1));
            if (first || Lines + Focus < scroll.First) scroll.MoveTo(scroll.First - 1);
        }
    }

    public void FocusChoice(int at)
    {
        if (at == Focus || (uint)at >= (uint)ChoiceCount) return;
        Focus = at;
        Mark(TalkDirty.Choices);
    }

    public void PickFocused() { if (ChoiceCount > 0) Report?.Invoke("onSelect", new object[] { Focus }); }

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

    public bool ManyLines => values.Count >= ManyValues;
    public bool HasTitle => Reward is { ByMaid: false } && !ManyLines;
    /// <summary>The items the reward has places for.</summary>
    public int ItemCount => Reward == null ? 0 : Math.Min(Reward.Items.Count, Reward.ByMaid ? 1 : TalkPageReward.MaxItems);
    public double ItemX(int at) => (Reward.ByMaid || values.Count == 0 ? 0 : ItemsX) + at * ItemPitch;
    public double ItemTop => Reward?.ByMaid == true ? MaidItemY : ItemY;
    /// <summary>The frame an item comes at.</summary>
    public double ItemAt(int at) => FirstItemAt + at * ItemEvery;
    public bool ItemShown(int at) => RewardFrame >= ItemAt(at);
    /// <summary>The top of the reward in the window.</summary>
    public double RewardY => ViewY + (Lines - FirstRow) * RowHeight + RewardGap;
    double RewardHeight => Reward.ByMaid ? 88.5 : ManyLines ? ManyValuesY + (values.Count - 1) * ValuePitch + 27 : 134;

    void SetReward(TalkPageReward reward)
    {
        values.Clear();
        Reward = null;
        RewardFrame = double.PositiveInfinity;
        rewardTold = true;
        if (reward == null) return;
        if (reward.ByMaid)
        {
            if (!string.IsNullOrEmpty(reward.Affinity)) values.Add((TalkGain.Exp, reward.Affinity, MaidY));
            if (!string.IsNullOrEmpty(reward.Mood)) values.Add((TalkGain.Fame, reward.Mood, MaidY + values.Count * MaidPitch));
        }
        else
        {
            foreach (var gain in ListedGains)
                foreach (var (g, amount) in reward.Gains)
                    if (g == gain && TextOf(g, amount) is { } text) values.Add((g, text, 0));
            double top = ManyLines ? ManyValuesY : ValueY;
            for (int i = 0; i < values.Count; i++) values[i] = (values[i].Item1, values[i].Item2, top + i * ValuePitch);
        }
        if (values.Count == 0 && reward.Items.TrueForAll(static i => i == null)) return;
        Reward = reward;
        (RewardFrame, rewardTold) = (0, false);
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
    public bool RewardMoving => Reward != null && (RewardFrame < End + EffectsTime || Lucky);
    public bool Counting => Moving || scroll.Repeating;
    public bool Pressing => Pressed.Part != TalkSpot.None;

    public void Advance(double dt)
    {
        if (Fading)
        {
            fadeAt += dt;
            Mark(TalkDirty.Motion);
            if (!Fading) { Mark(TalkDirty.Buttons); MouseChanged(); }
        }
        if (scroll.Repeating) scroll.Advance(dt, Hover == Pressed);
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
            if (ItemsThere() != there) { Mark(TalkDirty.Items); MouseChanged(); }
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

    // ---- the mouse

    public TalkHit Hover { get; private set; }
    public TalkHit Pressed { get; private set; }
    double mouseX = double.NaN, mouseY;
    TalkHit released;    // what the last press and release were both on

    static bool In(double x, double y, double left, double top, double width, double height) => x >= left && x < left + width && y >= top && y < top + height;

    public TalkHit HitTest(double x, double y)
    {
        if (!Ready) return default;
        if (ButtonsShown && EndText != null && In(x, y, EndX, ButtonY, ButtonWidth, ButtonHeight)) return new(TalkSpot.End);
        if (ButtonsShown && NextText != null && In(x, y, NextX, ButtonY, ButtonWidth, ButtonHeight)) return new(TalkSpot.Next);
        if (HasScroll && scroll.PartAt(x, y) is var part and not ScrollPart.None)
            return new(part switch { ScrollPart.Up => TalkSpot.ScrollUp, ScrollPart.Down => TalkSpot.ScrollDown, ScrollPart.Thumb => TalkSpot.ScrollThumb, _ => TalkSpot.ScrollTrack });
        if (In(x, y, ViewX, ViewY, ViewWidth, ViewHeight))
        {
            if (ChoiceCount > 0 && x >= TextX + ChoiceX && x < TextX + ChoiceX + ChoiceWidth && (int)Math.Floor((y - ChoiceY(0)) / RowHeight) is var row && (uint)row < (uint)ChoiceCount)
                return new(TalkSpot.Choice, row);
            for (int i = 0; i < ItemCount; i++)
                if (Reward.Items[i] != null && ItemShown(i) && ItemPlace(i) is var p && In(x, y, p.X, p.Y, SlotSize, SlotSize)) return new(TalkSpot.Item, i);
        }
        return In(x, y, PanelX, PanelY, PanelWidth, PanelHeight) || In(x, y, NameX, NameY, NameWidth, NameHeight) ? new(TalkSpot.Panel) : default;
    }

    /// <summary>An item's slot at rest.</summary>
    public (double X, double Y) ItemPlace(int at) => (TextX + ItemX(at) + SlotX, RewardY + ItemTop + SlotY);

    /// <summary>What lies under the resting mouse changed.</summary>
    void MouseChanged() { if (!double.IsNaN(mouseX)) SetHover(HitTest(mouseX, mouseY)); }

    void SetHover(TalkHit hit)
    {
        if (hit == Hover) return;
        var from = Hover;
        Hover = hit;
        Mark(TalkDirty.Hover);
        Hovered?.Invoke(from, hit);
    }

    public void MouseMove(double x, double y)
    {
        (mouseX, mouseY) = (x, y);
        if (scroll.Dragging) { scroll.Drag(y); return; }
        SetHover(HitTest(x, y));
    }

    public void MouseGone()
    {
        mouseX = double.NaN;
        scroll.Release();
        Press(default);
        SetHover(default);
    }

    void Press(TalkHit hit)
    {
        if (hit == Pressed) return;
        Pressed = hit;
        Mark(TalkDirty.Hover);
    }

    public void MouseDown(double x, double y)
    {
        MouseMove(x, y);
        released = default;
        Press(Hover);
        if (PartOf(Hover.Part) is var part and not ScrollPart.None) scroll.Press(part, y);
    }

    static ScrollPart PartOf(TalkSpot part) => part switch
    {
        TalkSpot.ScrollUp => ScrollPart.Up, TalkSpot.ScrollDown => ScrollPart.Down, TalkSpot.ScrollThumb => ScrollPart.Thumb, TalkSpot.ScrollTrack => ScrollPart.Track, _ => ScrollPart.None,
    };

    public void MouseUp(double x, double y, bool shift)
    {
        var pressed = Pressed;
        scroll.Release();
        Press(default);
        MouseMove(x, y);
        released = Hover == pressed ? pressed : default;
    }

    /// <summary>The press and the release were a click: on a choice it gives the focus, on a button it is the button's.</summary>
    public void Click()
    {
        if (!Ready) return;
        switch (released.Part)
        {
            case TalkSpot.Choice: FocusChoice(released.Index); Clicked?.Invoke(released.Index); break;
            case TalkSpot.End: Report?.Invoke("onEnd", Array.Empty<object>()); break;
            // beside a list the button picks the choice with the focus
            case TalkSpot.Next when ChoiceCount > 0: PickFocused(); break;
            case TalkSpot.Next: Report?.Invoke("onNext", Array.Empty<object>()); break;
        }
    }

    /// <summary>The second click of two on one spot: it picks a choice. A button takes it as another click.</summary>
    public void DoubleClick()
    {
        if (Ready && released.Part == TalkSpot.Choice) { FocusChoice(released.Index); PickFocused(); }
        else Click();
    }

    public void RightDown(double x, double y) { }
    public void RightUp(double x, double y) { }
    public void PressedOutside() { }

    public bool Wheel(double x, double y, int notches)
    {
        if (!Ready || !HasScroll) return false;
        scroll.Wheel(notches);
        return true;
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
