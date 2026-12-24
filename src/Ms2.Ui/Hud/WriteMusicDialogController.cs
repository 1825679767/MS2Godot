using System.Text;
using System.Xml.Linq;
using Ms2.Avm2;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The state UIWriteMusicDialog (id 0x4eed) keeps while it is closed: the write / view mode, the score item, the score text and the cache of the
/// texts the server sent. BeginWriteWithItem @0x140fef7b0, ViewScore @0x140fef8f0, ShowScoreText @0x140ff0260, OnScoreMade @0x140fefd00 and
/// OnMakeScoreResult @0x140ff0090 live here because the item use and the server's answers reach the dialog before it is open.
/// STILL-OPEN: ViewScore's "written by the local account" test compares the writer name with the local character name (the writer account id is not held).
/// </summary>
public sealed class WriteMusicSession
{
    /// <summary>0 idle, 1 writing a blank score, 2 viewing a written one.</summary>
    public int Mode;
    public Item Item;
    public string Text = "";
    public readonly Dictionary<long, string> Texts = new();
    public InstrumentManager Manager;
    public Func<string> LocalName = () => "";
    public Action<string> Notice = _ => { };
    public Func<string, string> Common = _ => "";
    /// <summary>BlockFormat(id): the common string by its numeric id (0x8b7 for the format-blocked answer).</summary>
    public Func<int, string> CommonById = _ => "";
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>Opens the dialog (OpenDialog 0x4eed); the scene then loads <see cref="Dialog"/>.</summary>
    public Action OpenDialog = () => { };
    /// <summary>The open dialog (null when closed).</summary>
    public WriteMusicDialogController Dialog;
    public Func<Item, string> ItemName = _ => "";
    public Func<int, uint> TextColor = _ => 0xffffff;

    /// <summary>g_143ab2a90.FindItemByUid through the manager: the bag's item of an uid (null when it is gone).</summary>
    Item FindItem(long uid) => Manager?.FindItem(uid);

    /// <summary>BeginWriteWithItem @0x140fef7b0.</summary>
    public bool BeginWriteWithItem(Item item)
    {
        if (Mode == 2) { Notice(Common("s_writemusic_error_cant_write_when_viewscore")); return false; }
        Mode = 1;
        Item = item;
        return true;
    }

    /// <summary>ViewScore @0x140fef8f0: opens a written score's text (from the cache or the server).</summary>
    public bool ViewScore(Item item)
    {
        if (Mode == 1) { Notice(Common("s_writemusic_error_cant_viewscore_when_write")); return false; }
        var r = item?.Record;
        if (r == null || string.IsNullOrEmpty(r.MusicWriter)) { Notice(Common("s_writemusic_error_cant_know_writer")); return false; }
        if (r.MusicState != 0) { Notice(Common("s_writemusic_error_cant_edit")); return false; }
        if (!string.Equals(r.MusicWriter, LocalName(), StringComparison.Ordinal)) { Notice(Common("s_writemusic_error_not_write_myself")); return false; }
        Mode = 2;
        Item = item;
        if (FindItem(item.Uid) == null) return true;   // OpenScoreByUid @0x140ff2500 (:1133-1146): an uid the bag no longer holds asks nothing
        if (Texts.TryGetValue(item.Uid, out var text)) ShowScoreText(item.Uid, text);
        else Manager.SendScoreText(item.Uid);
        return true;
    }

    /// <summary>ShowScoreText @0x140ff0260 (the server's text of score <paramref name="uid"/>): cached, then the dialog opens on it.</summary>
    public void ShowScoreText(long uid, string text)
    {
        Texts.TryAdd(uid, text ?? "");   // m_texts.insert only when the uid is missing (:782-784): a cached text stays
        Mode = 2;
        Text = text ?? "";
        if (Dialog == null) OpenDialog();
        else Dialog.LoadText(Text);
    }

    /// <summary>
    /// OnScoreMade @0x140fefd00 (uiwritemusicdialog.cpp:733-756): the composed score item exists; the movie unlocks and, for the current item,
    /// the "complete" box (0x11, tag completeMakeScore) shows with the bag item's entry, SetItemEntry(m_spItem, name, 1, 0, -1, -1, 1), only
    /// when g_143ab2a90.FindItemByUid still finds it. Its answer 0 closes the dialog (OnMessage :617-618, vfunc_67); another answer keeps it.
    /// </summary>
    public void OnScoreMade(long uid)
    {
        if (Dialog == null || Dialog.IsClosed) return;
        Dialog.Unlock();
        if (Item != null && Item.Uid == uid && FindItem(Item.Uid) is { } held)
        {
            var box = MessageBoxQueue.Create(0x11, Common("s_writemusic_complete_make"), null, "completeMakeScore");
            box.SetItemEntry(held, ItemName(held), 1, 0, -1, -1, 1, TextColor);
            box.Callback = (n, _) => { if (n == 0) Dialog?.Close(); return true; };
            ShowBox(box);
        }
        Texts.Remove(uid);
    }

    /// <summary>OnMakeScoreResult @0x140ff0090: 8 unlock, 10 unlock and idle, 0x10 unlock and the "format blocked" box.</summary>
    public void OnMakeScoreResult(byte result)
    {
        if (result is not (8 or 10 or 0x10)) return;
        Dialog?.Unlock();
        if (result == 10) Mode = 0;
        if (result == 0x10) ShowBox(MessageBoxQueue.Create(0, CommonById(0x8b7), null, ""));
    }

    public void Attach(InstrumentManager manager)
    {
        Manager = manager;
        manager.ScoreTextShown += (uid, text) => ShowScoreText(uid, text);
        manager.ScoreMade += OnScoreMade;
        manager.ComposeResult += OnMakeScoreResult;
    }
}

/// <summary>
/// UIWriteMusicDialog (client/ms2/uiwritemusicdialog.cpp, UI id 0x4eed, movie uiwritemusicdialog): the score editor. Up to ten tabs of MML text
/// (the melody and chords), the piano roll of the notes by page (12 s per page), preview play (<see cref="InstrumentManager.PreviewScore"/>),
/// make (<see cref="InstrumentManager.SendCompose"/>), save / load of .ms2mml files and the ask-close while the score is unsaved.
/// OnLoadComplete @0x140fedde0, Close @0x140fee720, vfunc_28 @0x140fee900, OnMessage @0x140fef2f0, vfunc_71 @0x140fef5d0, per frame @0x140fef6c0,
/// OnClickMake @0x140ff03b0, OnClickPlayStart @0x140ff12d0, DrawPianoRollPage @0x140ff4a80.
/// STILL-OPEN: the terms link (Common 0x9cf) is not laid out in the box, the movie lock (FUN_1412761e0) is approximated
/// by the movie's mouseChildren, and the native file dialogs (<see cref="PickSavePath"/> / <see cref="PickLoadPath"/> are injected).
/// </summary>
public sealed class WriteMusicDialogController : UiController
{
    public const int UiId = 0x4eed, MaxTabs = 10, PageMs = 12000, RollLeft = 0x23, RollWidth = 0x4b0;
    public const int MinNote = 0x18, MaxNote = 0x77, MinPlayMs = 2000;
    public static readonly uint[] TabColors = { 0xffd200, 0xff7521, 0xdf0008, 0x8dc63f, 0x139224, 0x13b5f2, 0x2960ff, 0xd85aa5, 0x822eff, 0xffffff };
    static readonly string[] NoteNames = { "C", "C+", "D", "D+", "E", "F", "F+", "G", "G+", "A", "A+", "B" };

    public override string Movie => "uiwritemusicdialog";
    protected override bool TweenEnabled => true;   // UIWriteMusicDialog ctor: SetTweenEnabled(1) (uiwritemusicdialog.cpp:340)
    protected override string EntityMethod => "";
    const string EntityClass = "scaleform.ms2.controls.dialog.Instrument.WriteMusicDialog";
    public override string TypeName => "WriteMusicDialog";
    public override bool KeysWhileTextFocused => true;   // FUN_1422dc3b0(1) in the ctor (uiwritemusicdialog.cpp:341)
    /// <summary>The ctor's SetFlag(1, 1) (uiwritemusicdialog.cpp:342): the Esc key and CloseAllDialogs pass it by (UIDialog::vfunc_13,
    /// uidialog.cpp:848; CUIService::IsDialogClosable, uiservice.cpp:1009).</summary>
    public override bool NotClosable => true;

    public override AsObject FindEntity()
    {
        static bool Is(AsClass k) { for (; k != null; k = k.Super) if (k.Name == EntityClass) return true; return false; }
        static Ms2.Avm2.Flash.AsDisplayObject Walk(Ms2.Avm2.Flash.AsDisplayObject o)
        {
            if (Is(o.Class)) return o;
            if (o is Ms2.Avm2.Flash.AsContainer c) foreach (var k in c.Children) if (Walk(k) is { } r) return r;
            return null;
        }
        return Host.Player.Root == null ? null : Walk(Host.Player.Root);
    }

    public WriteMusicSession Session;
    public InstrumentManager Manager => Session.Manager;
    public InstrumentTable Table = InstrumentTable.Of(Array.Empty<InstrumentTable.Instrument>(), Array.Empty<InstrumentTable.Category>());
    public Action<string> Notice => Session.Notice;
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>ClipboardSet: the copied note text.</summary>
    public Action<string> ClipboardSet = _ => { };
    /// <summary>The write-music help web page (the WriteMusicDetailWebPage constant); empty hides its button.</summary>
    public string WebPageUrl = "";
    public Action<string> OpenUrl = _ => { };
    /// <summary>The WriteMusicStoryBookID constant (default 0: no book).</summary>
    public int StoryBookId;
    /// <summary>onClickHelpStoryBook (uiwritemusicdialog.cpp:473-481): the cartoon dialog's OpenBook(<see cref="StoryBookId"/>, 0x22,
    /// this dialog's entity layer).</summary>
    public Action<int> OpenBook = _ => { };
    /// <summary>vfunc_67 (uiwritemusicdialog.cpp:448-453): closes cartoon dialog 0x4e87 if it is open on <see cref="StoryBookId"/>.</summary>
    public Action<int> CloseStoryBook = _ => { };
    /// <summary>The save / open file dialogs (FUN_141b6e6f0 / FUN_141b6e360, util.cpp) in ./Custom/Music for "ms2mml Files"; the
    /// client's are modal, these answer later; null or "" cancels.</summary>
    public Action<Action<string>> PickSavePath = done => done(null), PickLoadPath = done => done(null);
    /// <summary>The ban-text check of the title (CheckMusicTitle); null passes, else the message shown.</summary>
    public Func<string, string> CheckTitle = _ => null;

    string Common(string key) => Model.Tables.Common(key) ?? "";

    public WriteMusicSession State => Session;
    public int Now => Manager.ClientTick();
    public readonly ScoreDraft Draft = new();
    public int PageIndex { get; private set; }
    public bool Playing { get; private set; }
    public int StartTick { get; private set; }
    public int EndTick { get; private set; }
    public int Locked { get; private set; }
    string playText = "";
    int removeIndex = -1;

    /// <summary>pages: page → (tab, start ms) → token (a map insert: the first note at a start wins).</summary>
    readonly SortedDictionary<int, Dictionary<(int Tab, uint Start), MmlToken>> pages = new();
    readonly List<object> noteClips = new();
    object playLine, tabMusic, rollType, autoRefresh, playBar, playingMusic, drumInfo;
    // the per-frame targets (vfunc_72 while a preview plays), read once at load: m_timer of m_playingMusic and m_playingLine of
    // m_playLine; the last second and line x they show, so a frame with the same values sets nothing
    object timer, playingLine;
    int shownSecond = int.MinValue, shownLineX = int.MinValue;
    // FUN_140ff4550 (the roll type's selectedIndex, a movie getter call) read once when the preview locks the roll, not per frame
    bool playPerBar;

    bool Dirty => Host?.Entity != null && Rt.ToNumber(Host.Get(Host.Entity, "m_dirtyMusicScore")) != 0;
    void SetDirty(bool v) { if (Host?.Entity != null) Host.Set(Host.Entity, "m_dirtyMusicScore", v); }
    int PerTime => rollType == null ? 0 : (int)Rt.ToNumber(Host.Get(rollType, "selectedIndex"));
    bool IsPerBar => PerTime != 0;

    void Call(object target, string method, params object[] args)
    {
        if (target != null) Host.RT.Guard("write music " + method, () => Host.Invoke(target, method, args));
    }
    void SetText(object target, string text)
    {
        if (target != null) Host.Set(target, "text", text ?? "");   // Set runs under the runtime guard itself
    }
    void ShowError(string key) => ShowBox(MessageBoxQueue.Create(0, Common(key), null, ""));
    void ShowErrorText(string text) => ShowBox(MessageBoxQueue.Create(0, text, null, ""));

    // ---- OnLoadComplete @0x140fedde0 --------------------------------------------------------------------------------
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        Session.Dialog = this;
        var item = Session.Item;
        if (item == null) { Close(); return; }
        playLine = Host.Child("m_playLine");
        tabMusic = Host.Child("m_tabMusic");
        rollType = Host.Child("m_rollType");
        autoRefresh = Host.Child("m_autoRefreshCheck");
        playBar = Host.Child("m_playBar");
        playingMusic = Host.Child("m_playingMusic");
        timer = Host.Child("m_timer", playingMusic);
        playingLine = Host.Child("m_playingLine", playLine);
        shownSecond = shownLineX = int.MinValue;
        drumInfo = Host.Child("m_drumInfoText");
        var cats = new List<InstrumentTable.Category>(Table.Categories);
        cats.Sort((a, b) => a.Id.CompareTo(b.Id));
        var dp = NewDataProvider();
        foreach (var c in cats)
            Host.Invoke(dp, "push", Host.Obj(("id", c.Id), ("label", Common("s_play_instrument_instrument_category_name_" + c.Id))));
        bool read = Session.Mode == 2;
        var init = Host.Obj(
            ("maxLength", item.Data.MusicNoteLengthMax),
            ("dpRecommandInstrument", dp),
            ("selectedIndexRecommandInstrument", 0),
            ("readOnly", read));
        if (read) Host.Set(init, "title", item.Record?.MusicTitle ?? "");   // uiwritemusicdialog.cpp:396-397: the title member only when read-only
        Call(Host.Entity, "initData", init);
        if (Session.Text.Length > 0) { LoadText(Session.Text); SetDirty(false); }
        if (WebPageUrl.Length == 0) Call(Host.Entity, "hideWebPageButton");
        if (rollType != null)
        {
            var rp = NewDataProvider();
            Host.Invoke(rp, "push", Host.Obj(("label", Common("s_writemusic_playline_show_per_time"))));
            Host.Invoke(rp, "push", Host.Obj(("label", Common("s_writemusic_playline_show_per_bar"))));
            Host.RT.Guard("write music roll", () => { Host.Set(rollType, "dataProvider", rp); Host.Set(rollType, "selectedIndex", 0); });
        }
        if (drumInfo != null) Host.SetVisible(drumInfo, false);
        DrawPage(0);
        Manager.AddFlags(1);
    }

    object NewDataProvider() => Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());

    /// <summary>FUN_140ff41a0: the score text "melody:chord:chord" into the movie's tabs.</summary>
    public void LoadText(string text)
    {
        Session.Text = text ?? "";
        var parts = Session.Text.Split(':', StringSplitOptions.RemoveEmptyEntries); // the client's tokenizer skips empty parts
        var chords = new List<object>();
        for (int i = 1; i < parts.Length; i++) chords.Add(parts[i]);
        var arr = new AsArray(Host.RT, chords);
        Call(Host.Entity, "setTabFromText", parts.Length > 0 ? parts[0] : "", arr, Session.Item?.Record?.MusicTitle ?? " ", Session.Item?.Record?.MusicCategory ?? -1);
        SetDirty(false); // SetTabFromText @0x140ff43a0
        if (!IsClosed) DrawPage(PageIndex);
    }

    // ---- Close @0x140fee720 -----------------------------------------------------------------------------------------
    public override void Close()
    {
        if (Playing) Manager?.StopPreview(); // uiwritemusicdialog.cpp:430 stops only a playing preview; key 0 is shared with the live play
        Playing = false;
        barTooltip = false;   // vfunc_67 drops m_spPlayBar (uiwritemusicdialog.cpp:436): the next load sets the tooltip again
        Draft.Reset();
        ClearNotes();
        pages.Clear();
        if (StoryBookId != 0) CloseStoryBook(StoryBookId); // uiwritemusicdialog.cpp:448-453
        Manager?.RemoveFlags(1);
        if (Session != null)
        {
            if (Session.Dialog == this) Session.Dialog = null;
            Session.Item = null;
            Session.Mode = 0;
            Session.Text = "";
        }
        base.Close();
    }

    // ---- ask close (vfunc_71 @0x140fef5d0) --------------------------------------------------------------------------
    public void RequestClose()
    {
        if (!Dirty) { Close(); return; }
        var box = MessageBoxQueue.Create(1, Common("s_writemusic_msg_ask_close"), null, "askClose");
        box.Callback = (result, _) => { if (result == 0 && !IsClosed) Close(); return true; };
        ShowBox(box);
    }

    public override void EscapeClose() => RequestClose();

    public override bool OnCallbackBeforeDialog(string name, object[] args)
    {
        if (!string.Equals(name, "OnCloseDialog", StringComparison.OrdinalIgnoreCase)) return false;
        RequestClose();
        return true;
    }

    /// <summary>The movie lock (FUN_1412761e0): while a compose is in flight the movie takes no clicks.</summary>
    public void Lock() { Locked++; if (Host?.Entity != null) Host.Set(Host.Entity, "mouseChildren", false); }
    public void Unlock() { Locked = 0; if (Host?.Entity != null && !IsClosed) Host.Set(Host.Entity, "mouseChildren", true); }

    // ---- the callbacks (vfunc_28 @0x140fee900) ----------------------------------------------------------------------
    public override bool OnCallback(string name, object[] args)
    {
        int Arg(int i) => args != null && args.Length > i ? (int)Rt.ToNumber(args[i]) : 0;
        string Str(int i) => args != null && args.Length > i && !Rt.IsNullish(args[i]) ? Rt.ToString(args[i]) : "";
        switch (name.ToLowerInvariant())
        {
            case "onclickmake": OnClickMake(Str(0), Arg(1), args != null && args.Length > 2 ? args[2] : null); return true;
            case "onclickhelpstorybook": OpenBook(StoryBookId); return true;
            case "onclickhelpwebpage": if (WebPageUrl.Length > 0) OpenUrl(WebPageUrl); return true;
            case "onclickplaygofirstandpause": UpdateTimeText(0); PausePlayback(); return true; // @0x140ff12a0
            case "onclickplaystart": OnClickPlayStart(Arg(0), args != null && args.Length > 1 ? args[1] : null, args != null && args.Length > 2 ? Rt.ToNumber(args[2]) : 0); return true;
            case "onclickplaystop": StopPlayback(); return true;
            case "onclickplaypause": PausePlayback(); return true;
            // uiwritemusicdialog.cpp:512-515 -> FUN_140d73cd0 (unit_140d73aa0_messageboxfactory.cpp:98-101): common string 0x302 box
            case "onclickwritekeyboard": ShowBox(MessageBoxQueue.Create(0, Session.CommonById(0x302), null, "")); return true;
            case "onclicktabmusicaddmaxcount": ShowError("s_writemusic_error_add_tab_maxcount"); return true;
            case "onaskremovetabmusic": OnAskRemoveTab(Arg(0)); return true;
            case "onclickcopymusicnote": if (Str(0).Length > 0) ClipboardSet(Str(0)); return true;
            case "onclicksavefile": OnClickSaveFile(); return true;
            case "onclickloadfile": OnClickLoadFile(); return true;
            case "onchangeinstrument": if (drumInfo != null) Host.SetVisible(drumInfo, Manager.FindCategory(Arg(0)) is { IsPercussion: true }); return true;
            case "onchangevalueplaybar": OnChangeValuePlayBar(Arg(0), args != null && args.Length > 1 ? Rt.ToNumber(args[1]) : 0.0); return true;
            case "onthumbbegindragplaybar": PausePlayback(); return false;
            case "onclickplaylinepage": DrawPage(PageIndex + Arg(0)); return true;
            case "refreshpianoroll": RefreshPianoRoll(); return true;
            default: return false;
        }
    }

    /// <summary>The tabs' contents of a DataProvider (or array) argument.</summary>
    List<string> TabTexts(object tabs)
    {
        var list = new List<string>();
        if (Rt.IsNullish(tabs)) return list;
        int n = (int)Rt.ToNumber(Host.Get(tabs, "length"));
        for (int i = 0; i < n; i++)
        {
            object el = tabs is AsArray a ? (i < a.Items.Count ? a.Items[i] : null) : Host.Invoke(tabs, "requestItemAt", i);
            list.Add(Rt.IsNullish(el) ? "" : Rt.ToString(Host.Get(el, "content")));
        }
        return list;
    }

    static string Strip(string s)
    {
        var b = new StringBuilder(s.Length);
        foreach (char c in s) if (c is not (':' or ' ' or '\n' or '\t' or '\r')) b.Append(c);
        return b.ToString();
    }

    // ---- OnClickMake @0x140ff03b0 -----------------------------------------------------------------------------------
    public void OnClickMake(string title, int category, object tabs)
    {
        var item = Session.Item;
        if (item == null) { ShowError("s_writemusic_error_make"); return; }
        title = title.Trim();
        if (title.Length == 0) { ShowError("s_writemusic_error_make_empty_title"); return; }
        if (CheckTitle(title) is { } ban) { ShowErrorText(ban); return; }
        if (Manager.FindCategory(category) is not { } cat) { ShowError("s_writemusic_error_make_invalid_instrument_type"); return; }
        var texts = TabTexts(tabs);
        if (texts.Count == 0) { ShowError("s_writemusic_error_make"); return; }
        var mml = new StringBuilder();
        int now = Now, count = 0;
        uint end = (uint)now;
        for (int i = 0; i < texts.Count; i++)
        {
            if (texts[i].Length == 0) continue; // empty test before the strip (uiwritemusicdialog.cpp:849-865)
            string t = Strip(texts[i]);
            if (mml.Length > 0) mml.Append(':');
            mml.Append(t);
            count++;
            end = Math.Max(end, MmlScore.EndOfLine(t, cat.PercussionId, now, now, i == 0));
        }
        string joined = mml.ToString().Replace(" ", "");
        int length = (int)(end - (uint)now);
        if (joined.Length == 0) { ShowError("s_writemusic_error_make_empty_score"); return; }
        if (joined.Length > item.Data.MusicNoteLengthMax + count) { ShowError("s_writemusic_error_make_maxlength"); return; }
        if (length < MinPlayMs) { ShowError("s_writemusic_error_make_zero_time"); return; }
        Draft.ItemUid = item.Uid;
        Draft.Length = length;
        Draft.Instrument = category;
        Draft.Title = title;
        Draft.Mml = joined;
        var box = MessageBoxQueue.Create(1, Common("s_writemusic_msg_terms"), null, "termsYes");
        box.Callback = (result, _) =>
        {
            if (result != 0 || IsClosed) { Draft.Reset(); return true; }
            Manager.SendCompose(Draft);
            Draft.Reset();
            Lock();
            return true;
        };
        ShowBox(box);
    }

    // ---- play ------------------------------------------------------------------------------------------------------
    string JoinTabs(object tabs)
    {
        var sb = new StringBuilder();
        foreach (var t in TabTexts(tabs))
        {
            string s = Strip(t);
            if (s.Length == 0) continue;
            if (sb.Length > 0) sb.Append(':');
            sb.Append(s);
        }
        return sb.ToString();
    }

    /// <summary>OnClickPlayStart @0x140ff12d0.</summary>
    public void OnClickPlayStart(int category, object tabs, double offsetSeconds)
    {
        if (Manager.FindCategory(category) == null) { ShowError("s_writemusic_error_play_invalid_instrument_type"); return; }
        if (TabTexts(tabs).Count == 0) { ShowError("s_writemusic_error_play"); return; }
        string text = JoinTabs(tabs);
        if (text.Length == 0) { ShowError("s_writemusic_error_play_empty_score"); return; }
        int offset = (int)(offsetSeconds * 1000.0);
        playText = text;
        if (Manager.PreviewScore(text, category, offset, out int len))
        {
            SetPlayRange(offset, len);
            Playing = true;
            SetTotalTime(len);
            UpdateTimeText(offset);
            Call(Host.Entity, "startPlayMusic", Math.Max(1, len / 1000));
        }
        else ShowError("s_writemusic_error_play_zero_time");
        DrawPage(PageIndex);
        LockRoll(true);
    }

    bool barTooltip;

    /// <summary>
    /// FUN_140ff38f0 @0x140ff38f0 (uiwritemusicdialog.cpp:1378-1401): the total time text; the first call also gives the play bar its
    /// tooltiplabelFunction (<see cref="PlayBarTooltip"/>), then the bar goes back to 0.
    /// </summary>
    void SetTotalTime(int len)
    {
        if (!barTooltip && playBar != null)
        {
            barTooltip = true;
            var fn = new AsPlainFunction(Host.RT, new NativeMethod("FormatPlayBarTooltip", (_, a) => PlayBarTooltip(a)));
            Host.RT.Guard("write music bar tooltip", () => Host.Set(playBar, "tooltiplabelFunction", fn));
        }
        int totalSec = len / 1000;
        SetText(Host.Child("m_totalTimer", playingMusic), ClientFormat.Format(Common("s_writemusic_text_playtimer_total"), totalSec / 60, totalSec % 60));
        if (playBar != null) Host.Set(playBar, "value", Rt.Box(0));
        shownSecond = int.MinValue;
    }

    /// <summary>FormatPlayBarTooltip @0x140ff23b0 (uiwritemusicdialog.cpp:1114-1131): the bar's value in seconds as the current-time text (minutes, seconds).</summary>
    public string PlayBarTooltip(object[] args)
    {
        if (args == null || args.Length == 0 || playBar == null) return null;
        int sec = (int)(Rt.ToNumber(args[0]) * 1000.0) / 1000;
        return ClientFormat.Format(Common("s_writemusic_text_playtimer_cur"), sec / 60, sec % 60);
    }

    void SetPlayRange(int offset, int length)
    {
        StartTick = Now - offset;
        EndTick = StartTick + length;
    }

    void UpdateTimeText(int ms)
    {
        int sec = Math.Max(0, ms) / 1000;
        if (sec == shownSecond) return;   // FUN_140ff3610 sets the same text and bar value again; nothing to change
        shownSecond = sec;
        SetText(timer, ClientFormat.Format(Common("s_writemusic_text_playtimer_cur"), sec / 60, sec % 60));
        if (playBar != null) Host.Set(playBar, "value", Rt.Box(sec));
    }

    public void StopPlayback()
    {
        Manager.StopPreview();
        Playing = false;
        StartTick = EndTick = 0;
        shownSecond = int.MinValue;   // the movie's stopPlayMusic may move the bar
        Call(Host.Entity, "stopPlayMusic");
        LockRoll(false);
    }

    public void PausePlayback()
    {
        Manager.StopPreview();
        Playing = false;
        shownSecond = int.MinValue;
        Call(Host.Entity, "pausePlayMusic");
    }

    void OnChangeValuePlayBar(int category, double offsetSeconds)
    {
        if (Manager.FindCategory(category) == null) { ShowError("s_writemusic_error_play_invalid_instrument_type"); return; }
        int offset = (int)(offsetSeconds * 1000.0);
        UpdateTimeText(offset);
        if (!Playing) return;
        // uiwritemusicdialog.cpp:1101-1110: only a preview that starts again moves the range, hides the start button and re-draws the time
        if (!Manager.PreviewScore(playText, category, offset, out int len)) return;
        SetPlayRange(offset, len);
        Playing = true;
        Call(Host.Entity, "setPlayStartButtonVisible", false);
        UpdateTimeText(offset);
    }

    /// <summary>FUN_140ff57e0 / FUN_140ff59a0: the roll controls are locked while a preview plays.</summary>
    void LockRoll(bool locked)
    {
        foreach (var n in new[] { "m_rollType", "m_autoRefreshCheck" })
            if (Host.Child(n) is { } c) Host.RT.Guard("write music lock", () => Host.Set(c, "enabled", !locked));
        if (locked) playPerBar = IsPerBar;   // the locked roll type cannot change while the preview plays
        if (playLine == null) return;
        bool hide = locked && !playPerBar;
        foreach (var n in new[] { "m_prevPage", "m_nextPage" })
            if (Host.Child(n, playLine) is { } b) Host.SetVisible(b, !hide);
        if (!locked && playingLine != null) { shownLineX = int.MinValue; SetLineX(RollLeft); }
    }

    /// <summary>Per frame (vfunc_72 @0x140fef6c0): the time counts, the play line follows, the end stops the play.</summary>
    public void Update()
    {
        if (Host?.Entity == null || IsClosed || !Playing) return;
        int now = Now;
        if (now < EndTick)
        {
            int t = now - StartTick;
            UpdateTimeText(t);
            UpdatePlayLine(t);
        }
        else StopPlayback();
    }

    void UpdatePlayLine(int time)
    {
        if (playPerBar) return;
        int page = time / PageMs;
        if (page != PageIndex) DrawPage(page);
        if (playingLine != null) SetLineX(time % PageMs / 10 + 35 - 15);
    }

    void SetLineX(int x)
    {
        if (x == shownLineX) return;
        shownLineX = x;
        Host.Set(playingLine, "x", Rt.Box(x));   // the shared box: no allocation per frame
    }

    // ---- remove tab ------------------------------------------------------------------------------------------------
    void OnAskRemoveTab(int index)
    {
        removeIndex = index;
        if (index < 0) return;
        var box = MessageBoxQueue.Create(1, Common("s_writemusic_msg_ask_remove_tab"), null, "askRemoveTabMusic");
        box.Callback = (result, _) =>
        {
            // OnMessage askRemoveTabMusic (uiwritemusicdialog.cpp:621-627): removeTabMusic, then the index resets; no piano roll redraw
            if (result == 0 && !IsClosed) { Call(Host.Entity, "removeTabMusic", removeIndex); removeIndex = -1; }
            return true;
        };
        ShowBox(box);
    }

    // ---- save / load .ms2mml ---------------------------------------------------------------------------------------
    public void OnClickSaveFile()
    {
        if (Rt.ToNumber(Host.Get(Host.Entity, "m_totalLength")) == 0) { ShowError("s_writemusic_error_savefile_empty_score"); return; }
        PickSavePath(path =>
        {
            if (IsClosed || string.IsNullOrEmpty(path)) return;
            // :1062: CStringW::Find, anywhere in the path and with its case
            if (!path.Contains(".ms2mml", StringComparison.Ordinal)) path += ".ms2mml";
            SaveMmlFile(path);
        });
    }

    /// <summary>SaveMmlFile: &lt;ms2&gt; with the melody (tab 0) and the chords (&lt;chord index&gt;), each text in a CDATA between line breaks.
    /// The client ignores a failed SaveFile and drops the unsaved mark; here the player is told and the score stays unsaved, and
    /// the file is written whole or not at all.</summary>
    public bool SaveMmlFile(string path)
    {
        var tabs = TabTexts(tabMusic == null ? null : Host.Get(tabMusic, "dataProvider"));
        if (tabs.Count == 0) { ShowError("s_writemusic_error_savefile"); return false; }
        string Body(string t) => "\n" + t.Replace("\r", "\n") + "\n";
        var root = new XElement("ms2");
        for (int i = 0; i < tabs.Count; i++)
        {
            if (tabs[i].Length == 0) continue;   // :1250: an empty tab writes no element (the chord index stays the tab's)
            var e = new XElement(i == 0 ? "melody" : "chord", new XCData(Body(tabs[i])));
            if (i > 0) e.SetAttributeValue("index", i);
            root.Add(e);
        }
        try { Ms2.Formats.Options.AtomicFile.Write(path, new XDocument(root).Save); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShowError("s_writemusic_error_savefile");
            return false;
        }
        SetDirty(false);
        return true;
    }

    public void OnClickLoadFile()
    {
        if (Dirty)
        {
            var box = MessageBoxQueue.Create(1, Common("s_writemusic_error_loadfile_ask_during_edit"), null, "askLoadFile");
            box.Callback = (result, _) => { if (result == 0 && !IsClosed) ImportMmlFile(); return true; };
            ShowBox(box);
        }
        else ImportMmlFile();
    }

    void ImportMmlFile()
    {
        PickLoadPath(path =>
        {
            if (IsClosed || string.IsNullOrEmpty(path)) return;
            LoadMmlFile(path);
            DrawPage(0);
        });
    }

    /// <summary>LoadMmlFile @0x140ff2700 (uiwritemusicdialog.cpp:1158-1216): the melody and up to ten chords, the total counted uncut;
    /// an overflow shows the box and still loads the cut text.</summary>
    public bool LoadMmlFile(string path)
    {
        XElement root;
        try { root = XDocument.Load(path).Root; }
        catch (Exception) { ShowError("s_writemusic_error_loadfile_wrong_xml"); return false; }
        if (root == null || root.Name != "ms2") return false;
        int max = Session.Item?.Data.MusicNoteLengthMax ?? 0;
        var melody = root.Element("melody");
        if (melody == null) { ShowError("s_writemusic_error_loadfile_not_exist_melody_tag"); return false; }
        int total = 0, n = 1;
        ClipPart(melody, max, out string mel, ref total);
        var chords = new List<object>();
        if (total < max)
        {
            foreach (var c in root.Elements("chord"))
            {
                if (!ClipPart(c, max, out string t, ref total)) continue;
                if (n > 10) break;
                chords.Add(t);
                n++;
            }
        }
        if (total > max) ShowErrorText(ClientFormat.Format(Common("s_writemusic_error_loadfile_maxlength"), total, max));
        Call(Host.Entity, "setTabFromText", mel, new AsArray(Host.RT, chords), " ", -1);
        SetDirty(false); // SetTabFromText @0x140ff43a0
        return true;
    }

    /// <summary>FUN_140ff3230 (uiwritemusicdialog.cpp:1273-1297): the element's first text, trimmed of line breaks; an empty one is
    /// skipped; the uncut length adds to the total and the text loses what passes the limit.</summary>
    static bool ClipPart(XElement e, int max, out string text, ref int total)
    {
        text = e?.FirstNode is XText x ? x.Value.Trim('\n') : "";
        if (text.Length == 0) return false;
        total += text.Length;
        int over = total - max;
        if (over > 0) text = text[..Math.Max(0, text.Length - over)];
        return true;
    }

    // ---- the piano roll (FUN_140ff4610 @0x140ff4610 / DrawPianoRollPage @0x140ff4a80) ------------------------------------
    public int PageCount => pages.Count;

    public void RefreshPianoRoll() => DrawPage(PageIndex);

    void BuildPages()
    {
        pages.Clear();
        var tabs = TabTexts(tabMusic == null ? null : Host.Get(tabMusic, "dataProvider"));
        for (int tab = 0; tab < tabs.Count; tab++)
        {
            string text = Strip(tabs[tab]);
            if (text.Length == 0) continue;
            var p = new MmlParser(text) { FixedTempo = IsPerBar };
            p.Parse();
            double time = 0;
            foreach (var t in p.Tokens)
            {
                if (t.Type == 1) { time += t.Time; continue; }
                if (t.Type != 0 || t.Time <= 1.0) continue;
                uint start = (uint)time, end = (uint)(time + t.Time);
                for (int page = (int)(start / PageMs); page <= (int)((end - 1) / PageMs); page++)
                {
                    if (!pages.TryGetValue(page, out var d)) pages[page] = d = new();
                    d.TryAdd((tab, start), t);
                }
                time += t.Time;
            }
        }
    }

    void ClearNotes()
    {
        foreach (var c in noteClips)
            if (playLine != null) Host.RT.Guard("write music note", () => Host.Invoke(playLine, "removeChild", c));
        noteClips.Clear();
    }

    /// <summary>The tooltip of a note (GetNoteTooltip @0x140ff5be0, uiwritemusicdialog.cpp:1693-1706): tab, octave, note name and
    /// number. The part's name is $s_writemusic_tab_N, N from 0, through the movie's Localize.</summary>
    public string NoteTooltip(int tab, int pitch)
    {
        string key = "$s_writemusic_tab_" + tab;
        string tabText = Host.Player.Translate?.Invoke(key) ?? key;
        string color = TabColors[Math.Clamp(tab, 0, MaxTabs - 1)].ToString("x");
        return ClientFormat.Format(Common("s_writemusic_playroll_note_tooltip"), color, tabText, pitch / 12 - 1, NoteNames[pitch % 12], pitch - 12);
    }

    /// <summary>The note rectangles of a page: tab, pitch, x, y, width (the rows DrawPianoRollPage draws).</summary>
    public readonly List<(int Tab, int Pitch, int X, int Y, int W)> Drawn = new();

    public void DrawPage(int page)
    {
        BuildPages();
        if (page >= pages.Count) page = pages.Count - 1;
        if (page < 0) page = 0;
        PageIndex = page;
        ClearNotes();
        Drawn.Clear();
        if (playLine != null && pages.TryGetValue(page, out var notes))
        {
            uint pageStart = (uint)(page * PageMs);
            foreach (var (key, t) in notes)
            {
                if (key.Tab >= MaxTabs || t.Pitch < MinNote || t.Pitch > MaxNote) continue;
                int x, w;
                if (key.Start < pageStart) { x = RollLeft; w = (int)((key.Start + t.Time - pageStart) / 10); }
                else { x = RollLeft + (int)(key.Start % PageMs / 10); w = (int)(t.Time / 10); }
                int y = 0x197 - (t.Pitch * 4 - 0x60);
                if (x + w > RollLeft + RollWidth) w = RollLeft + RollWidth - x;
                Drawn.Add((key.Tab, t.Pitch, x, y, w));
                var tab = key.Tab;
                var pitch = t.Pitch;
                Host.RT.Guard("write music note", () =>
                {
                    var clip = Host.RT.Construct(Host.RT.GetClass("write_music_note"), Array.Empty<object>());
                    Host.Invoke(playLine, "addChild", clip);
                    Host.Set(clip, "x", x);
                    Host.Set(clip, "y", y);
                    Host.Invoke(clip, "setActualSize", w - 1, 3);
                    Host.Invoke(clip, "setColor", (double)TabColors[tab]);
                    Host.SetTooltipText(clip, NoteTooltip(tab, pitch));   // ASUIComponent::SetTooltipText
                    noteClips.Add(clip);
                });
            }
        }
        SetText(Host.Child("m_pageText", playLine), (page + 1).ToString());
        if (Host.Child("m_prevPage", playLine) is { } prev) Host.RT.Guard("write music page", () => Host.Set(prev, "enabled", page > 0));
        if (Host.Child("m_nextPage", playLine) is { } next) Host.RT.Guard("write music page", () => Host.Set(next, "enabled", page < pages.Count - 1));
        for (int i = 1; i <= 6; i++)
        {
            int step = i + page * 6;
            int sec = step * 2 - 2;
            string label = IsPerBar ? step.ToString() : $"{sec / 60:00}:{sec % 60:00}";
            SetText(Host.Child("m_lineStep" + i, playLine), label);
        }
    }
}
