namespace Ms2.Ui.Hud;

/// <summary>One side's portrait of a talk page: the picture ("empty" when the file is not there) and whether it is the speaker's.</summary>
public readonly record struct TalkFace(string Picture, bool Speaks);

/// <summary>A page's screen fade: what covers the screen ("mask_black", "mask_white"), "fadein" (it goes) or "fadeout" (it comes),
/// and the time in milliseconds.</summary>
public readonly record struct TalkFade(string Movie, string Action, uint Value);

/// <summary>How far a quest is, as the choice list's icons tell it.</summary>
public enum TalkQuestState { NotYet, Available, InProgress, Complete }

/// <summary>A quest of the talk: its name, how far it is, and the words the choice list puts behind the name (state and level).</summary>
public sealed record TalkQuest(string Name, TalkQuestState State, string Words);

/// <summary>One choice: its icon (a symbol of the talk movie) and its text; a quest's also has the parts of its text.</summary>
public readonly record struct TalkChoice(string Icon, string Text, TalkQuest Quest = null);

/// <summary>The amounts a reward can have, in the order the window lists them.</summary>
public enum TalkGain { Exp, Meso, Karma, Lu, GuildExp, GuildFund, Fame, Merat }

/// <summary>What a talk page gives: a title, amounts, up to five items by their slot names, or a maid's mood and affinity lines.</summary>
public sealed class TalkPageReward
{
    /// <summary>The most items the window has places for.</summary>
    public const int MaxItems = 5;

    public string Title;
    /// <summary>Each amount as the client hands it over: a grouped number as text, or a plain number.</summary>
    public readonly List<(TalkGain Gain, object Amount)> Gains = new();
    /// <summary>The maid's lines; a reward with one of them (also an empty one) is the maid's.</summary>
    public string Mood, Affinity;
    /// <summary>The maid's special success; null = not said.</summary>
    public bool? Jackpot;
    /// <summary>The items' slot names (<see cref="UiModel.ItemSlots"/>) by their place; null for one that could not be made.</summary>
    public readonly List<string> Items = new();

    /// <summary>What an accepted quest will give, not what comes now: nothing comes in, and the page waits for none of it.</summary>
    public bool Ahead;

    public bool ByMaid => Mood != null || Affinity != null;

    public void Gain(TalkGain gain, object amount) => Gains.Add((gain, amount));
}

/// <summary>Everything a talk page shows. A null part is one the client does not send for the page.</summary>
public sealed class TalkPage
{
    public string Npc, Script;
    /// <summary>The content's movie file. No script of the game's data names one. STILL-OPEN: what the original window plays for it.</summary>
    public string Movie;
    public string ImagePlate;
    public TalkFace? Left, Right;
    public TalkFade? Fade;
    /// <summary>The text of the buttons: "next|end", or one text for one button.</summary>
    public string Button;
    public IReadOnlyList<TalkChoice> Choices;
    public TalkPageReward Reward;
    /// <summary>The quest the page speaks of, only for a window that shows it (<see cref="ITalkWindow.ShowsQuest"/>).</summary>
    public TalkQuest Quest;
    /// <summary>The page's place in its script, from 0, and the script's pages; 0 when they are not known.</summary>
    public int At, Count;
    /// <summary>The page knows no end: only its next button puts it away (a quest that goes on). A window with a cross takes it for
    /// that button.</summary>
    public bool OnlyNext;
    /// <summary>The next button only turns the page: it accepts, starts and ends nothing. Quick taps may go through such pages.</summary>
    public bool Turns;
}

/// <summary>
/// The window <see cref="TalkCinematicController"/> drives when the npc talk is not its movie (<see cref="BagUiMode.Native"/>): what
/// the controller otherwise calls on the movie's entity. The controller keeps the page's content, the checks, the sounds and the
/// packets; the window shows the page and reports input back through <see cref="UiController.OnCallback"/>.
/// </summary>
public interface ITalkWindow
{
    /// <summary>Makes the window on its host's stage and gives the clip the talk is placed by.</summary>
    Ms2.Avm2.AsObject Open(UiHost host);

    /// <summary>The window shows the quest a page speaks of, and what it gives already where it is accepted. The original window
    /// shows neither.</summary>
    bool ShowsQuest => false;

    /// <summary>The client area and the scale of a stage unit; places the window (UITalkCinematic::vfunc_43). When the area is only a part
    /// of the screen, <paramref name="left"/> pixels lie beside it on either side.</summary>
    void SetStage(double clientWidth, double clientHeight, double scale, double left = 0);

    /// <summary>The bars slide in with the first page's portraits; "onLoadComplete" is reported when the panel is there.</summary>
    void Start(TalkFace? left, TalkFace? right);
    /// <summary>Shows a page; "onTalkComplete" is reported when all of it is shown (at once, or after its reward came in).</summary>
    void SetPage(TalkPage page);
    /// <summary>Another text and portraits on the shown page, whose choices go (the keys still pick); the reward that was kept for it comes in.</summary>
    void SetText(string script, TalkFace? left, TalkFace? right);
    /// <summary>The reward the next <see cref="SetText"/> shows.</summary>
    void KeepReward(TalkPageReward reward);
    void PlayFirework();
    /// <summary>A reward that still comes in is there at once.</summary>
    void Skip();
    /// <summary>False while the page's fade runs.</summary>
    bool CanNext { get; }

    /// <summary>The up and down keys: the focus of the choices, or the text's lines.</summary>
    void MoveFocus(int step);
    /// <summary>The choices there are to pick; another text hides them and leaves them to the keys.</summary>
    int PickCount { get; }
    void FocusChoice(int at);
    /// <summary>Picks the choice with the focus: reported as "onSelect" with its place.</summary>
    void PickFocused();

    /// <summary>The bars slide out; "onCloseComplete" is reported at the end.</summary>
    void Close();

    /// <summary>The panel's upper edge and the left edge of the room beside the portrait, in stage units: what other dialogs are placed by.</summary>
    double LowerCutY { get; }
    double IllustX { get; }
}
