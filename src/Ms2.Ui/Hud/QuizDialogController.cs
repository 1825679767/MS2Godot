using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>
/// ASCountDownTimer (client/ms2/ascountdowntimer.cpp): the number clip of a countdown. It shows the remaining whole seconds while
/// that is within the count it was given (SetCount, at most 9); the clip's "m_number" and "m_numberOutline" children stop on the
/// number's frame (10 - remain) and the clip's animation restarts each second, with a system sound.
/// </summary>
public sealed class CountDownTimer
{
    /// <summary>The count's upper limit (SetCount ignores anything above it, and the ctor starts at it).</summary>
    public const int MaxCount = 9;
    public const int SoundType1 = 1, SoundType2 = 2;
    public const string NumberEffectSound = "Count_NumEffect";

    readonly UiHost host;
    readonly Func<long> tickMs;
    readonly Action<string> sound;
    readonly Func<object> clip;
    int count = MaxCount;
    int type = SoundType1;
    int remain;
    long deadline;

    /// <summary>The clip is read through <paramref name="clip"/> each time: the movie owns it.</summary>
    public CountDownTimer(UiHost host, Func<object> clip, Func<long> tickMs, Action<string> sound)
    {
        this.host = host;
        this.clip = clip;
        this.tickMs = tickMs;
        this.sound = sound;
    }

    public int Remain => remain;
    public int Count => count;

    /// <summary>SetCount: a count above 9 is ignored.</summary>
    public void SetCount(int n)
    {
        if (n > MaxCount) return;
        count = n;
    }

    public void SetType(int t) => type = t;

    /// <summary>SetRemain: the seconds left, counted from now.</summary>
    public void SetRemain(int n)
    {
        remain = n;
        deadline = tickMs() + (long)n * 1000;
        Update();
    }

    /// <summary>vfunc_3(0): the clip hidden.</summary>
    public void Hide()
    {
        if (clip() is { } c) host.SetVisible(c, false);
    }

    /// <summary>Update: with the remaining seconds inside the count, the clip shows the number, restarts and plays its sound.</summary>
    void Update()
    {
        if (count < remain) return;
        var c = clip();
        if (c == null) return;
        host.SetVisible(c, true);
        int n = MaxCount - remain + 1;
        // FUN_140cffde0 (gfxutilwrappers): the named child clip's vfunc_14 = gotoAndStop(frame). The digit clips have 10 frames, so a
        // property write left them playing through every digit on a loop.
        if (host.Child("m_number", c) is { } num) host.Invoke(num, "gotoAndStop", n);
        if (host.Child("m_numberOutline", c) is { } outline) host.Invoke(outline, "gotoAndStop", n);
        host.Invoke(c, "gotoAndPlay", 1);
        if (type == SoundType1)
        {
            sound("Count0" + remain.ToString(System.Globalization.CultureInfo.InvariantCulture));
            sound(NumberEffectSound);
        }
        else if (type == SoundType2) sound(NumberEffectSound);
    }

    /// <summary>Tick: nothing left does nothing; the deadline passed hides the clip; otherwise a new whole second updates it.</summary>
    public void Tick()
    {
        if (remain == 0) return;
        long now = tickMs();
        if (deadline <= now)
        {
            remain = 0;
            Hide();
            return;
        }
        int n = (int)((deadline - now) / 1000) + 1;
        if (remain != n)
        {
            remain = n;
            Update();
        }
    }
}

/// <summary>
/// UIQuizDialog (client/ms2/uiquizdialog.cpp, UI id 0x4ee1, type name "QuizDialog", movie uiquizdialog): the question and the
/// answer card of the quiz event (CSceneStateGame::OnQuizEvent, scenestategame.cpp:4379 -> OnQuizPacket @0x14129a930). Mode 0
/// shows the category and the question with a countdown, mode 1 the answer with a correct / incorrect mark; each stays up for the
/// seconds the packet gave and is hidden when they run out. The ctor (@0x14129a3c0) sets SetFlag(0, 1) and the sort order 0x1e;
/// the dialog is aligned (1, 0, 200) (vfunc_43 @0x14129a730).
/// </summary>
public sealed class QuizDialogController : UiController
{
    public const int UiId = 0x4ee1;
    public const string Name = "QuizDialog";
    /// <summary>OnLoadComplete: the countdown shows from the fifth second.</summary>
    public const int CountdownFrom = 5;
    public const string CorrectFrame = "correct", IncorrectFrame = "incorrect";

    public override string Movie => "uiquizdialog";
    public override int LoadLayer => CommonDepth.MassiveEvent;   // m_2c = 0x1e (uiquizdialog.cpp:73)
    public override string TypeName => Name;
    protected override string EntityMethod => "alignment";
    public override bool AlwaysOn => true;

    /// <summary>GetTickCountMs2.</summary>
    public Func<long> TickMs = () => Environment.TickCount64;
    /// <summary>PlaySystemSound(name, "").</summary>
    public Action<string> Sound = _ => { };
    /// <summary>GetLocalizedText (@0x14083d340) of the packet's category, question and answer (ServerStringGroup.LocalizedText).</summary>
    public Func<string, string> LocalizedText = s => s;
    /// <summary>The dialog is open (FUN_141924630): a packet that arrives while it is closed opens it (FUN_141924680) first.</summary>
    public Func<bool> IsOpen = () => true;
    public Action Open = () => { };

    CountDownTimer countDown;
    int mode;
    string category = "", question = "", answer = "";
    bool correct;
    int seconds;
    long deadline;

    public int Mode => mode;
    public string Question => question;
    public string Category => category;
    public string Answer => answer;
    public bool Correct => correct;
    public int Seconds => seconds;
    public long Deadline => deadline;
    public CountDownTimer CountDown => countDown;

    /// <summary>OnLoadComplete @0x14129a5e0: UIDialog's, the countdown bound and set to count from 5, then the current page.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        countDown = new CountDownTimer(Host, () => Host.Child("m_countDown"), TickMs, Sound);
        countDown.SetCount(CountdownFrom);
        ShowCurrentPage();
    }

    /// <summary>vfunc_43 @0x14129a730: UIDialog's, then the entity aligned (1, 0, 200).</summary>
    public override void Layout(double stageW, double stageH)
    {
        base.Layout(stageW, stageH);
        if (Host?.Entity != null) Host.Align(Host.Entity, 1, 0, 200);
    }

    /// <summary>OnQuizPacket @0x14129a930: the page's texts and the time it stays; a packet of another mode only re-shows the page.</summary>
    public void OnQuizPacket(QuizEventMessage message)
    {
        switch (message)
        {
            case QuizQuestion q:
                mode = 0;
                category = LocalizedText(q.Category);
                question = LocalizedText(q.Question).Replace("\\n", "\n");
                if (!string.IsNullOrEmpty(q.Extra)) question += q.Extra;
                seconds = q.Seconds;
                deadline = TickMs() + (long)(uint)seconds * 1000;
                break;
            case QuizAnswer a:
                mode = 1;
                correct = a.Correct;
                answer = LocalizedText(a.Answer).Replace("\\n", "\n");
                seconds = a.Seconds;
                deadline = TickMs() + (long)seconds * 1000;
                break;
            case QuizOther o:
                mode = o.OtherMode;
                break;
        }
        if (IsOpen()) ShowCurrentPage();
        else Open();
    }

    /// <summary>ShowCurrentPage @0x14129ad50.</summary>
    public void ShowCurrentPage()
    {
        if (Host?.Entity == null) return;
        var q = Host.Child("m_question");
        var a = Host.Child("m_answer");
        if (mode == 0)
        {
            Host.SetVisible(a, false);
            Host.SetVisible(q, true);
            NestedText(q, "questionText", "textField", question);
            NestedText(q, "categoryText", "textField", category);
            countDown?.SetRemain(seconds);
            PlayLabel(q, "show");
        }
        else if (mode == 1)
        {
            Host.SetVisible(a, true);
            Host.SetVisible(q, false);
            string mark = correct ? CorrectFrame : IncorrectFrame;
            GotoMark(a, "correctMark1", mark);
            GotoMark(a, "correctMark2", mark);
            NestedText(a, "answerText", "textField", answer);
            PlayLabel(a, "show");
        }
    }

    /// <summary>ASMovieClip::vfunc_13 @0x1422c2220 (asmovieclip.cpp:111): GotoAndPlay(label) on the page clip. The page's "show" label
    /// plays its opening, "hide" its closing, which ends with the page made invisible by the movie's own frame script.</summary>
    void PlayLabel(object clip, string label)
    {
        if (clip != null) Host.Invoke(clip, "gotoAndPlay", label);
    }

    /// <summary>SetNestedChildText(root, clip, field, text).</summary>
    void NestedText(object root, string clip, string field, string text)
    {
        if (root is not AsDisplayObject r) return;
        if (Host.FindNamed(clip, r) is { } c) Host.SetChildText(field, text, c);
    }

    /// <summary>FUN_140cffca0: gotoAndStop(frame label) on the named clip below the root.</summary>
    void GotoMark(object root, string clip, string frame)
    {
        if (root is not AsDisplayObject r) return;
        if (Host.FindNamed(clip, r) is { } c) Host.Invoke(c, "gotoAndStop", frame);
    }

    /// <summary>vfunc_72 @0x14129a7b0 each tick: with a deadline the countdown ticks; once it passes the page is hidden.</summary>
    public void Update()
    {
        if (Host?.Entity == null || deadline == 0) return;
        countDown?.Tick();
        if (TickMs() < deadline) return;
        if (mode == 0) PlayLabel(Host.Child("m_question"), "hide");
        else if (mode == 1) PlayLabel(Host.Child("m_answer"), "hide");
        countDown?.Hide();
        deadline = 0;
    }
}
