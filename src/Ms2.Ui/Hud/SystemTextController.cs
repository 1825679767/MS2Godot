using Ms2.Avm2;
using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

/// <summary>
/// UISystemText (ms2/client/ms2/uisystemtext.cpp, "SystemText", UI id 0x4e41, a UIHeadUpDisplay), the C++ side of
/// uisystemtext: the HUD's system lines across the upper middle of the screen (the red warnings, the info, quest, GM,
/// letter, emergency, interact and guild megaphone lines, the AI warning). The movie's SystemText entity queues, plays
/// and fades each line; this side picks the AS method by the message type and parks a message shown before the movie
/// is loaded.
/// <para>By default (<see cref="ClassicBanners"/> false), the host improves delivery without replacing the movie:
/// warnings and quest updates run on separate timers instead of sharing one 800 ms timer; repeating an active warning
/// pulses it in place with an <c>xN</c> counter instead of re-queueing; rapid quest updates queue in FIFO order
/// (coalescing repeated progress counts for the same objective) instead of overwriting a single backup string;
/// consecutive <see cref="Warning2"/> lines deduplicate; and queued <see cref="Info"/>, <see cref="Info2"/>,
/// <see cref="Warning2"/> and <see cref="Letter"/> backlogs jump smoothly from their hold plateau to their native
/// fade-out frames so multi-notice bursts drain promptly. Setting <see cref="ClassicBanners"/> true restores the
/// untouched original movie timing and queues.</para>
/// vfunc_3's own part runs at a field unload (<see cref="ForgetParked"/>). STILL-OPEN: CUIService::HideWorldUI /
/// ShowWorldUI's calls of vfunc_2 / vfunc_3 (uiservice.cpp:960, :995) are not ported: this HUD has no world UI hide.
/// </summary>
public sealed class SystemTextController : UiController
{
    public override string Movie => "uisystemtext";       // GetSwfFileName: "UI" + GetTypeName (uiswfentity.cpp:100)
    protected override string EntityMethod => "appendWarningMessage";
    protected override bool IsDialog => false;              // a UIHeadUpDisplay
    public override int LoadLayer => CommonDepth.SystemText;   // m_2c = 0x24 (uisystemtext.cpp:140)
    public override int MovieGroup => PostDisplayGroup;          // m_28 = 3 (uisystemtext.cpp:139)
    public override string TypeName => "SystemText";        // GetTypeName (:149)

    /// <summary>The message types ShowMessage takes (the AS method each one calls, :236).</summary>
    public const int Warning = 1, Warning2 = 2, Info = 3, Info2 = 4, Quest = 5, Gm = 6, FieldName = 7, Letter = 8,
        Emergency = 9, Interact = 10, GuildMegaphone = 11, AiWarning = 0xc;

    /// <summary>Enhanced delivery timing constants (ms) when <see cref="ClassicBanners"/> is false.</summary>
    public const uint WarningHoldMs = 1400, WarningBacklogHoldMs = 900, WarningFadeHoldMs = 800;
    /// <summary>
    /// Hold and fade durations (ms) for quest banners in enhanced mode. Queued quest updates roll immediately on
    /// <c>m_rollingComplete</c> (~333 ms / 20 frames, matching retail <c>onRollingQuest</c>) while <c>step2</c> keeps
    /// the prior quest line readable; once the queue drains, <see cref="QuestHoldMs"/> holds the final line before
    /// <see cref="QuestFadeHoldMs"/> fades it out.
    /// </summary>
    public const uint QuestHoldMs = 1400, QuestFadeHoldMs = 800;
    const int MaxQuestQueue = 32, MaxWarningQueue = 32;

    // 1-based keyframes of uisystemtext.gfx (60 FPS) where each banner's hold plateau transitions into its native fade-out.
    const int InfoFadeFrame = 167, InfoHoldBacklog2 = 66, InfoHoldBacklog1 = 78;
    const int LetterFadeFrame = 212, LetterHoldBacklog2 = 56, LetterHoldBacklog1 = 76;
    const int Info2FadeFrame = 110, Info2HoldBacklog2 = 62, Info2HoldBacklog1 = 74;
    const int Warn2FadeFrame = 110, Warn2HoldBacklog2 = 62, Warn2HoldBacklog1 = 74;

    /// <summary>GetTickCountMs2: the millisecond tick the timed messages expire by.</summary>
    public Func<uint> TickMs = () => 0;
    /// <summary>When true (or when <see cref="IsClassicBanners"/> returns true), runs the original movie's shared 800 ms timer and queues untouched.</summary>
    public bool ClassicBanners { get; set; }
    /// <summary>Optional live setting reader for <see cref="ClassicBanners"/> (overrides the property when set).</summary>
    public Func<bool> IsClassicBanners;
    /// <summary>The target HP bar (UIUpperHpBar, 0x4e3d) the lines are placed under (vfunc_43).</summary>
    public UiController UpperHpBar;
    /// <summary>PlaySystemSound(key, ""): the emergency line plays "emergency_notice" (s_emergencyNotice, :160).</summary>
    public event Action<string> SystemSound;
    /// <summary>A window over the whole screen that says the warnings itself takes one; false = the line shows it as ever.</summary>
    public Func<string, bool> SaidByWindow;
    /// <summary>Raised whenever a system message (including timed AI warnings) is shown on screen, with its resolved text.</summary>
    public event Action<string> MessageShown;

    int parkedType;             // m_70: the parked message's type, 0 = none
    string parkedText = "";     // m_78
    uint parkedExpiry;          // m_80: the parked timed message's expiry tick
    readonly SortedDictionary<int, uint> timed = new();     // m_88: type -> expiry tick (std::map<int, unsigned int>)
    readonly List<int> expiredTimed = new();

    // Cached movie clips, slots, and private AS3 hooks (populated once on OnLoadComplete for zero-allocation per-frame Process).
    AsTimer movieTimer;
    AsMovieClip warnClip, questClip, infoClip, info2Clip, warn2Clip, letterClip;
    AsArray warnQueueArr, infoQueueArr, info2QueueArr, warn2QueueArr, letterQueueArr;
    int rollingCompleteSlot = -1, warnStep1Slot = -1, warnStep2Slot = -1;
    MethodImpl onWarningTimerMethod;
    bool lastClassic;

    // Independent warning state (enhanced mode).
    readonly List<string> warningQueue = new();
    string activeWarningRaw;
    int activeWarningCount;
    bool warnTimerActive, warningStep2Active;
    uint warnDeadlineMs;

    // Independent quest state (enhanced mode).
    readonly List<string> questQueue = new();
    bool questActive;
    uint questDeadlineMs;

    // Consecutive Warning2 dedup and backlog acceleration tracking.
    string lastWarning2Text;
    bool backlogActive;

    bool UseClassic => IsClassicBanners?.Invoke() ?? ClassicBanners;

    static int SlotOf(AsObject ent, string name) =>
        ent?.Traits?.FindAny(name) is { Kind: BindingKind.Slot } b ? b.Slot : -1;

    static object ReadSlot(AsObject ent, string name)
    {
        int slot = SlotOf(ent, name);
        return slot >= 0 && ent.Slots != null && slot < ent.Slots.Length ? ent.Slots[slot] : null;
    }

    static MethodImpl MethodOf(AsObject ent, string name) =>
        ent?.Traits?.FindAny(name) is { Kind: BindingKind.Method } b ? b.Method : null;

    bool IsRollingComplete
    {
        get
        {
            if (Host?.Entity is AsObject ent && rollingCompleteSlot >= 0 && ent.Slots != null && rollingCompleteSlot < ent.Slots.Length)
                return Rt.ToBoolean(ent.Slots[rollingCompleteSlot]);
            return questClip == null || !questClip.Playing;
        }
    }

    void InvokeOnWarningTimer()
    {
        if (onWarningTimerMethod != null && Host?.Entity != null)
            onWarningTimerMethod.Invoke(Host.Entity, Array.Empty<object>());
    }

    /// <summary>
    /// Formats a warning with an <c>xN</c> repeat suffix when <paramref name="count"/> exceeds 1.
    /// When <paramref name="text"/> ends with closing HTML tags (e.g. <c>&lt;/b&gt;&lt;/font&gt;</c>), inserts
    /// <c> xN</c> inside the trailing closing tags so styling applies to the counter too.
    /// </summary>
    public static string FormatRepeatWarning(string text, int count)
    {
        if (count <= 1) return text ?? "";
        text ??= "";
        int insertAt = text.Length;
        while (insertAt > 0 && char.IsWhiteSpace(text[insertAt - 1])) insertAt--;
        int endNonWs = insertAt;
        while (insertAt >= 4 && text[insertAt - 1] == '>')
        {
            int open = text.LastIndexOf("</", insertAt - 2, StringComparison.Ordinal);
            if (open < 0) break;
            bool validTag = open + 2 < insertAt - 1;
            for (int k = open + 2; k < insertAt - 1 && validTag; k++)
            {
                char ch = text[k];
                if (ch == '<' || ch == '>' || char.IsWhiteSpace(ch)) validTag = false;
            }
            if (!validTag) break;
            insertAt = open;
            while (insertAt > 0 && char.IsWhiteSpace(text[insertAt - 1])) insertAt--;
        }
        if (insertAt < endNonWs)
            return string.Concat(text.AsSpan(0, insertAt), " x", count.ToString(System.Globalization.CultureInfo.InvariantCulture), text.AsSpan(insertAt));
        return $"{text} x{count}";
    }

    /// <summary>
    /// Extracts a coalescing key for quest progress lines ending in a numeric counter such as <c>(3/8)</c> or <c>3/8</c>,
    /// so rapid updates for the same objective replace the queued count with the latest one while distinct objectives stay queued.
    /// Returns null when the line has no trailing <c>N/M</c> counter.
    /// </summary>
    public static string QuestObjectiveKey(string text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        int end = text.Length;
        while (end > 0 && char.IsWhiteSpace(text[end - 1])) end--;
        if (end == 0) return null;
        bool parens = text[end - 1] == ')';
        int i = parens ? end - 1 : end;
        int denEnd = i;
        while (i > 0 && char.IsAsciiDigit(text[i - 1])) i--;
        if (i == denEnd) return null;
        int denStart = i;
        while (i > 0 && char.IsWhiteSpace(text[i - 1])) i--;
        if (i == 0 || text[i - 1] != '/') return null;
        i--;
        while (i > 0 && char.IsWhiteSpace(text[i - 1])) i--;
        int numEnd = i;
        while (i > 0 && char.IsAsciiDigit(text[i - 1])) i--;
        if (i == numEnd) return null;
        if (parens)
        {
            while (i > 0 && char.IsWhiteSpace(text[i - 1])) i--;
            if (i == 0 || text[i - 1] != '(') return null;
            i--;
        }
        else if (i > 0 && !char.IsWhiteSpace(text[i - 1]) && text[i - 1] != ':' && text[i - 1] != '-')
        {
            return null;
        }
        while (i > 0 && char.IsWhiteSpace(text[i - 1])) i--;
        if (i == 0) return null;
        return string.Concat(text.AsSpan(0, i), "|/", text.AsSpan(denStart, denEnd - denStart));
    }

    /// <summary>Number of queued quest updates waiting to roll onto screen (for tests).</summary>
    public int PendingQuestCount => questQueue.Count;
    /// <summary>Number of distinct queued warnings waiting behind the active warning (for tests).</summary>
    public int PendingWarningCount => warningQueue.Count;
    /// <summary>Current repeat count of the active warning (0 when no warning is active).</summary>
    public int ActiveWarningCount => activeWarningCount;

    static bool TickReached(uint now, uint deadline) => unchecked((int)(now - deadline)) >= 0;

    void ResetEnhancedState()
    {
        movieTimer = null;
        warnClip = questClip = infoClip = info2Clip = warn2Clip = letterClip = null;
        warnQueueArr = infoQueueArr = info2QueueArr = warn2QueueArr = letterQueueArr = null;
        rollingCompleteSlot = warnStep1Slot = warnStep2Slot = -1;
        onWarningTimerMethod = null;
        warningQueue.Clear();
        activeWarningRaw = null;
        activeWarningCount = 0;
        warnTimerActive = false;
        warningStep2Active = false;
        questQueue.Clear();
        questActive = false;
        lastWarning2Text = null;
        backlogActive = false;
    }

    void CacheMovieRefs()
    {
        ResetEnhancedState();
        lastClassic = UseClassic;
        if (!Loaded || Host.Entity is not AsObject ent) return;
        movieTimer = ReadSlot(ent, "m_timer") as AsTimer;
        warnClip = Host.Child("m_gameWarnMessage") as AsMovieClip;
        questClip = Host.Child("m_questMessage") as AsMovieClip;
        infoClip = Host.Child("m_gameInfoMessage") as AsMovieClip;
        info2Clip = Host.Child("m_gameInfoMessage2") as AsMovieClip;
        warn2Clip = Host.Child("m_gameWarnMessage2") as AsMovieClip;
        letterClip = Host.Child("m_letterMessage") as AsMovieClip;
        warnQueueArr = ReadSlot(ent, "m_queueGameWarning") as AsArray;
        infoQueueArr = ReadSlot(ent, "m_queueGameInfo") as AsArray;
        info2QueueArr = ReadSlot(ent, "m_queueGameInfo2") as AsArray;
        warn2QueueArr = ReadSlot(ent, "m_queueGameWarning2") as AsArray;
        letterQueueArr = ReadSlot(ent, "m_queueLetter") as AsArray;
        rollingCompleteSlot = SlotOf(ent, "m_rollingComplete");
        warnStep1Slot = SlotOf(ent, "m_strWarningStep1");
        warnStep2Slot = SlotOf(ent, "m_strWarningStep2");
        onWarningTimerMethod = MethodOf(ent, "onWarningTimer");
    }

    string ReadWarnSlot(int slot) =>
        Host?.Entity is AsObject ent && slot >= 0 && ent.Slots != null && slot < ent.Slots.Length
            ? Rt.ToString(ent.Slots[slot]) : "";

    void SyncBannerMode()
    {
        bool classic = UseClassic;
        if (classic == lastClassic) return;
        lastClassic = classic;
        if (classic)
        {
            warningQueue.Clear();
            activeWarningRaw = null;
            activeWarningCount = 0;
            warnTimerActive = false;
            warningStep2Active = false;
            questQueue.Clear();
            questActive = false;
            backlogActive = false;
            lastWarning2Text = null;
            bool warnPlaying = warnClip != null && warnClip.Frame + 1 > 1;
            bool questPlaying = questClip != null && questClip.Frame + 1 > 1;
            if (warnPlaying || questPlaying) movieTimer?.start();
            return;
        }
        StopMovieTimer();
        uint now = TickMs();
        string step1 = ReadWarnSlot(warnStep1Slot);
        string step2 = ReadWarnSlot(warnStep2Slot);
        if (step1.Length > 0)
        {
            activeWarningRaw = step1;
            activeWarningCount = 1;
            warningStep2Active = step2.Length > 0;
            warnTimerActive = true;
            warnDeadlineMs = unchecked(now + WarningHoldMs);
        }
        else if (step2.Length > 0 || (warnClip != null && warnClip.Frame + 1 > 1))
        {
            activeWarningRaw = null;
            activeWarningCount = 0;
            warningStep2Active = true;
            warnTimerActive = true;
            warnDeadlineMs = unchecked(now + WarningFadeHoldMs);
        }
        if (warnQueueArr != null && warnQueueArr.Items.Count > 0)
        {
            for (int i = 0; i < warnQueueArr.Items.Count; i++)
            {
                string queued = Rt.ToString(warnQueueArr.Items[i]);
                if (queued.Length == 0 || queued == activeWarningRaw) continue;
                bool dup = false;
                for (int j = 0; j < warningQueue.Count; j++)
                    if (warningQueue[j] == queued) { dup = true; break; }
                if (!dup && warningQueue.Count < MaxWarningQueue)
                    warningQueue.Add(queued);
            }
            warnQueueArr.Items.Clear();
            if (warningQueue.Count > 0 && !warnTimerActive)
            {
                warnTimerActive = true;
                warnDeadlineMs = now;
            }
        }
        questActive = questClip != null && questClip.Frame + 1 > 1;
        if (questActive) questDeadlineMs = unchecked(now + QuestHoldMs);
        backlogActive = (infoClip != null && infoClip.Frame + 1 > 1)
            || (letterClip != null && letterClip.Frame + 1 > 1)
            || (info2Clip != null && info2Clip.Frame + 1 > 1)
            || (warn2Clip != null && warn2Clip.Frame + 1 > 1);
    }

    void StopMovieTimer() => movieTimer?.stop();

    /// <summary>
    /// vfunc_3 (@0x141b15e80, uisystemtext.cpp:225) after UIHeadUpDisplay::vfunc_3's unload: the parked message is
    /// forgotten (m_78.Empty(), m_70 = 0; m_80 is left). UISceneGame::vfunc_56 (WorldUnLoadComplete, @0x141ac78f0) runs
    /// it at a field unload, so a line parked during the old field is not shown in the next one.
    /// </summary>
    public void ForgetParked()
    {
        parkedText = "";
        parkedType = 0;
        ResetEnhancedState();
    }

    /// <summary>The parked message (m_70, m_78), for the tests.</summary>
    public (int Type, string Text) Parked => (parkedType, parkedText);

    bool Loaded => Host?.Entity != null;     // MS2Ptr<ASGameEntity>(dynamic_cast(m_30)).get()

    /// <summary>TSingleton&lt;CReservedWordTable&gt;::ReplaceValueWords, run on every text before the movie gets it, with the
    /// local player's name; $male / $female take the local player's gender (ReservedWords.LocalPlayerGender).</summary>
    string ReplaceValueWords(string text) =>
        Model.Tables.ReservedWords.ReplaceValueWords(text, Model.ShownSelfName);

    /// <summary>
    /// OnLoadComplete (:155): UIObject's, then the parked message replayed: a timed one (type 0xc) only while before its
    /// expiry, with the time left, any other by ShowMessage(text, type, 0); the parked fields are cleared.
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        CacheMovieRefs();
        fieldNameHidden = false;        // a new movie shows it
        if (parkedType == 0) return;
        if (parkedType == AiWarning)
        {
            uint now = TickMs();
            if (now < parkedExpiry) ShowTimedMessage(parkedText, parkedType, (int)(parkedExpiry - now));
        }
        else ShowMessage(parkedText, parkedType, 0);
        parkedText = "";
        parkedType = 0;
        parkedExpiry = 0;
    }

    /// <summary>
    /// vfunc_15 (:177), each frame: with the movie loaded, the timed messages past their expiry are erased; an expired
    /// AI warning first calls the movie's onAiWarningMessage (the next queued line, or the fade). In enhanced mode, also
    /// drives the independent warning and quest timers, drains the quest FIFO queue, and accelerates backlogged info/letter
    /// clips smoothly into their native fade-out frames (0 B/frame when idle).
    /// </summary>
    public void Process()
    {
        if (!Loaded) return;
        SyncBannerMode();
        bool hasTimed = timed.Count > 0;
        bool hasEnhanced = !lastClassic && (warnTimerActive || questActive || questQueue.Count > 0 || backlogActive);
        if (!hasTimed && !hasEnhanced) return;

        uint now = TickMs();
        if (hasTimed)
        {
            expiredTimed.Clear();
            foreach (var kv in timed)
                if (kv.Value <= now) expiredTimed.Add(kv.Key);
            for (int i = 0; i < expiredTimed.Count; i++)
            {
                int type = expiredTimed[i];
                if (type == AiWarning) Host.Invoke("onAiWarningMessage");
                timed.Remove(type);
            }
        }
        if (!hasEnhanced || lastClassic) return;

        if (warnTimerActive && TickReached(now, warnDeadlineMs))
            AdvanceWarning(now);
        if (questQueue.Count > 0 || questActive)
            AdvanceQuest(now);
        if (backlogActive)
            AccelerateBacklogs();
    }

    void AdvanceWarning(uint now)
    {
        if (warningQueue.Count > 0)
        {
            string next = warningQueue[0];
            warningQueue.RemoveAt(0);
            bool hadStep1 = ReadWarnSlot(warnStep1Slot).Length > 0;
            activeWarningRaw = next;
            activeWarningCount = 1;
            warningStep2Active = hadStep1;
            Host.Invoke(Host.Entity, "appendWarningMessage", next);
            StopMovieTimer();
            if (hadStep1) InvokeOnWarningTimer();
            warnDeadlineMs = unchecked(now + (warningQueue.Count > 0 ? WarningBacklogHoldMs : WarningHoldMs));
            if (next.Length > 0) MessageShown?.Invoke(next);
            return;
        }
        if (activeWarningRaw != null)
        {
            activeWarningRaw = null;
            activeWarningCount = 0;
            warningStep2Active = true;
            InvokeOnWarningTimer();
            warnDeadlineMs = unchecked(now + WarningFadeHoldMs);
            return;
        }
        if (warningStep2Active)
        {
            warningStep2Active = false;
            warnTimerActive = false;
            // First tick clears step2 text; second sees emptyWarning() == true and stops m_gameWarnMessage on frame 1.
            InvokeOnWarningTimer();
            InvokeOnWarningTimer();
        }
        else
        {
            warnTimerActive = false;
        }
    }

    void AdvanceQuest(uint now)
    {
        if (questQueue.Count == 0 && (!questActive || !TickReached(now, questDeadlineMs))) return;
        if (!IsRollingComplete) return;
        if (questQueue.Count > 0)
        {
            string next = questQueue[0];
            questQueue.RemoveAt(0);
            Host.Invoke(Host.Entity, "appendQuestMessage", next);
            StopMovieTimer();
            questActive = true;
            questDeadlineMs = unchecked(now + QuestHoldMs);
            if (next.Length > 0) MessageShown?.Invoke(next);
            return;
        }
        if (!questActive || !TickReached(now, questDeadlineMs)) return;
        Host.Invoke(Host.Entity, "appendQuestMessage", "", true);
        StopMovieTimer();
        int frame = questClip != null ? questClip.Frame + 1 : 1;
        if (frame <= 1) questActive = false;
        else questDeadlineMs = unchecked(now + QuestFadeHoldMs);
    }

    void AccelerateBacklogs()
    {
        bool any = false;
        any |= CheckBacklogClip(infoClip, infoQueueArr, InfoHoldBacklog2, InfoHoldBacklog1, InfoFadeFrame);
        any |= CheckBacklogClip(letterClip, letterQueueArr, LetterHoldBacklog2, LetterHoldBacklog1, LetterFadeFrame);
        any |= CheckBacklogClip(info2Clip, info2QueueArr, Info2HoldBacklog2, Info2HoldBacklog1, Info2FadeFrame);
        bool warn2Playing = CheckBacklogClip(warn2Clip, warn2QueueArr, Warn2HoldBacklog2, Warn2HoldBacklog1, Warn2FadeFrame);
        if (!warn2Playing) lastWarning2Text = null;
        any |= warn2Playing;
        if (!any) backlogActive = false;
    }

    bool CheckBacklogClip(AsMovieClip clip, AsArray queue, int holdAt2, int holdAt1, int fadeFrame)
    {
        if (clip == null) return false;
        int frame = clip.Frame + 1;
        if (frame <= 1) return false;
        int pending = queue?.Length ?? 0;
        if (pending >= 2 && frame >= holdAt2 && frame < fadeFrame)
            Host.Invoke(clip, "gotoAndPlay", fadeFrame);
        else if (pending == 1 && frame >= holdAt1 && frame < fadeFrame)
            Host.Invoke(clip, "gotoAndPlay", fadeFrame);
        return true;
    }

    void ShowWarningEnhanced(string filtered)
    {
        if (filtered.Length == 0) return;
        uint now = TickMs();
        if (activeWarningRaw != null && activeWarningRaw == filtered)
        {
            activeWarningCount++;
            string display = FormatRepeatWarning(filtered, activeWarningCount);
            if (warnClip != null)
            {
                string plainStep1 = display;
                var step1 = Host.Child("step1", warnClip) as AsDisplayObject;
                if (step1 != null)
                {
                    var tf1 = Host.Child("textField", step1);
                    if (tf1 != null)
                    {
                        Host.Set(tf1, "htmlText", display);
                        if (tf1 is AsTextField asTf) plainStep1 = asTf.Text ?? "";
                    }
                }
                var step2 = Host.Child("step2", warnClip) as AsDisplayObject;
                if (step2 != null)
                {
                    var tf2 = Host.Child("textField", step2);
                    if (tf2 != null) Host.Set(tf2, "htmlText", "");
                }
                if (Host.Entity is AsObject ent && ent.Slots != null)
                {
                    if (warnStep1Slot >= 0 && warnStep1Slot < ent.Slots.Length) ent.Slots[warnStep1Slot] = plainStep1;
                    if (warnStep2Slot >= 0 && warnStep2Slot < ent.Slots.Length) ent.Slots[warnStep2Slot] = "";
                }
                Host.Invoke(warnClip, "gotoAndPlay", 2);
            }
            StopMovieTimer();
            warningStep2Active = false;
            warnTimerActive = true;
            if (warningQueue.Count == 0)
                warnDeadlineMs = unchecked(now + WarningHoldMs);
            return;
        }
        if (activeWarningRaw == null)
        {
            activeWarningRaw = filtered;
            activeWarningCount = 1;
            warningStep2Active = false;
            Host.Invoke(Host.Entity, "appendWarningMessage", filtered);
            StopMovieTimer();
            warnTimerActive = true;
            warnDeadlineMs = unchecked(now + WarningHoldMs);
            MessageShown?.Invoke(filtered);
            return;
        }
        for (int i = 0; i < warningQueue.Count; i++)
            if (warningQueue[i] == filtered) return;
        if (warningQueue.Count < MaxWarningQueue)
            warningQueue.Add(filtered);
        uint fastDeadline = unchecked(now + WarningBacklogHoldMs);
        if (TickReached(fastDeadline, warnDeadlineMs) == false)
            warnDeadlineMs = fastDeadline;
    }

    void ShowQuestEnhanced(string filtered)
    {
        uint now = TickMs();
        if (IsRollingComplete && questQueue.Count == 0)
        {
            Host.Invoke(Host.Entity, "appendQuestMessage", filtered);
            StopMovieTimer();
            questActive = true;
            questDeadlineMs = unchecked(now + QuestHoldMs);
            if (filtered.Length > 0) MessageShown?.Invoke(filtered);
            return;
        }
        string objKey = QuestObjectiveKey(filtered);
        if (objKey != null)
        {
            for (int i = 0; i < questQueue.Count; i++)
            {
                if (QuestObjectiveKey(questQueue[i]) == objKey)
                {
                    questQueue[i] = filtered;
                    return;
                }
            }
        }
        else
        {
            for (int i = 0; i < questQueue.Count; i++)
                if (questQueue[i] == filtered) return;
        }
        if (questQueue.Count < MaxQuestQueue)
            questQueue.Add(filtered);
    }

    /// <summary>
    /// vfunc_43 (:201): the movie aligned top centre (ASDisplayObject::vfunc_2(1, 0, top)); the top is 100, or, when the
    /// upper HP bar's movie is loaded, its root's y + ceil(height) (GetHeightCeil, asdisplayobject.cpp:546) + 10.
    /// </summary>
    public override void Layout(double stageW, double stageH)
    {
        if (!Loaded) return;
        int top = 100;
        if (UpperHpBar?.Host?.Entity != null) top = (int)(UpperHpBar.Bottom + 10.0f);
        Host.Align(Host.Entity, 1, 0, top);
    }

    bool fieldNameHidden;

    /// <summary>
    /// Ours: takes the field name's banner off the screen while a phone's window has all of it, also one already playing;
    /// the notices of the same movie stay. The banner's time runs on, so a window closed early shows the rest.
    /// </summary>
    public void HideFieldName(bool hide)
    {
        if (hide == fieldNameHidden || !Loaded || Host.Child("m_fieldMessage") is not { } clip) return;
        fieldNameHidden = hide;
        Host.Set(clip, "visible", !hide);
    }

    /// <summary>
    /// GFxSceneService::FUN_1422b9ea0 (@0x1422B9EA0, gfxsceneservice.cpp:91-99): true while a cutscene (0x6200041) or
    /// in-game cinematic play (0x620007f) sub-scene is active, which makes CUIService::GetFieldNameId return 0.
    /// </summary>
    public static bool SuppressesFieldNameSubScene(int subSceneId) => subSceneId is 0x6200041 or 0x620007f;

    /// <summary>
    /// CUIService::FUN_141adba40 (@0x141adba40, uiservice.cpp:1346-1360) and CUIService::GetFieldNameId (@0x141aec350,
    /// uiservice.cpp:1484-1492): on field entry, when no cinematic sub-scene is active and the field's &lt;ui fieldName&gt;
    /// (<paramref name="fieldNameId"/>) is non-zero, feeds <see cref="FieldName"/> (7) with
    /// CubeMapInformationService::FUN_1410c3330 (cubemapinformationservice_3.cpp:1602: the house name if non-empty, else
    /// the map name). Returns true when ShowMessage was called. Our addition: a house's name is often its owner's name, so streamer mode
    /// shows the map name in its place.
    /// </summary>
    public bool ShowFieldNameOnEntry(int fieldNameId, int subSceneId, string houseName, string mapName)
    {
        if (fieldNameId == 0 || SuppressesFieldNameSubScene(subSceneId)) return false;
        string house = ShownAddress(houseName);
        string text = house.Length != 0 ? house : (mapName ?? "");
        ShowMessage(text, FieldName, 0);
        return true;
    }

    /// <summary>
    /// ShowMessage (@0x141b15ec0): with the movie loaded, the AS method of the type gets the text after
    /// ReplaceValueWords; the emergency line (9) also gets the option and plays "emergency_notice". A type with no method
    /// (e.g. 0) returns silently without invoking AS, matching Scaleform Invoke("", ...). Without the movie the type and
    /// text are parked.
    /// </summary>
    public void ShowMessage(string text, int type, int option)
    {
        text ??= "";
        if (!Loaded)
        {
            parkedType = type;
            parkedText = text;
            return;
        }
        string method = type switch
        {
            Info => "appendInfoMessage", Info2 => "appendInfoMessage2",
            Warning => "appendWarningMessage", Warning2 => "appendWarningMessage2",
            Quest => "appendQuestMessage", Gm => "setGmMessage", FieldName => "setFieldName",
            Letter => "appendLetterMessage", Emergency => "appendEmergencyMessage",
            Interact => "appendInteractMessage", GuildMegaphone => "appendGuildMegaphone",
            _ => "",
        };
        // Scaleform's Invoke("", ...) returns false silently (chatemoticoncli.cpp:235, scenestategame.cpp:9340 pass type 0 for chat-only notices).
        if (method.Length == 0) return;
        string filtered = ReplaceValueWords(text);
        if (type == Warning && filtered.Length > 0 && SaidByWindow?.Invoke(filtered) == true) { MessageShown?.Invoke(filtered); return; }
        SyncBannerMode();
        if (!lastClassic)
        {
            if (type == Warning) { ShowWarningEnhanced(filtered); return; }
            if (type == Quest) { ShowQuestEnhanced(filtered); return; }
            if (type == Warning2)
            {
                bool playing = warn2Clip != null && warn2Clip.Frame + 1 > 1;
                if (playing && lastWarning2Text == filtered) return;
                lastWarning2Text = filtered;
                Host.Invoke(Host.Entity, method, filtered);
                backlogActive = true;
                if (filtered.Length > 0) MessageShown?.Invoke(filtered);
                return;
            }
            if (type is Info or Info2 or Letter)
            {
                Host.Invoke(Host.Entity, method, filtered);
                backlogActive = true;
                if (filtered.Length > 0) MessageShown?.Invoke(filtered);
                return;
            }
        }
        if (type == Emergency)
        {
            Host.Invoke(Host.Entity, method, filtered, option);
            SystemSound?.Invoke("emergency_notice");
        }
        else Host.Invoke(Host.Entity, method, filtered);
        if (filtered.Length > 0) MessageShown?.Invoke(filtered);
    }

    /// <summary>
    /// ShowTimedMessage (@0x141b16270): only the AI warning (0xc) has a method, appendAiWarningMessage. With the movie
    /// loaded the text goes to it; a timed message of the same type still up is ended first (onAiWarningMessage) and
    /// replaced, and the type expires at now + duration. Without the movie the type, text and expiry are parked.
    /// </summary>
    public void ShowTimedMessage(string text, int type, int duration)
    {
        text ??= "";
        uint expiry = unchecked((uint)duration + TickMs());
        if (!Loaded)
        {
            parkedType = type;
            parkedText = text;
            parkedExpiry = expiry;
            return;
        }
        if (type != AiWarning) return;
        string filtered = ReplaceValueWords(text);
        Host.Invoke(Host.Entity, "appendAiWarningMessage", filtered);
        if (filtered.Length > 0) MessageShown?.Invoke(filtered);
        if (timed.ContainsKey(type))
        {
            Host.Invoke("onAiWarningMessage");      // it->first == 0xc
            timed.Remove(type);
        }
        timed[type] = expiry;
    }

    /// <summary>The timed messages' expiry ticks (m_88), for the tests.</summary>
    public IReadOnlyDictionary<int, uint> Timed => timed;
}
