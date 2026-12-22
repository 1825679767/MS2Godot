using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIGameMakerMainDialog (client/ms2/uigamemakermaindialog.cpp, UI id 0x4f6f, type name "GameMakerMainDialog", movie
/// uigamemakermaindialog): the script console of the game maker. vfunc_28 (@0x140c19520) takes OnOpen (a file dialog with the
/// filter "Lua Script (*.lua)|*.lua|"; the chosen path is kept and its file name goes to the movie's "setLabel"), OnPlay (reads the
/// kept file and sends Ugd, i16 0x1e and the text up to its first NUL), OnConsole (nothing) and OnExecute (the command text; empty is ignored, else the
/// same Ugd packet). vfunc_43 (@0x140c19a30) puts the entity at align 8, (-5, -5).
/// A script over 65535 bytes (the u16 length of WriteString) is not sent: a system chat line says so (our own rule, the client has none).
/// <para>OnPlay with no kept path opens "" in the client (CFile::Open fails and throws); here nothing is sent then.</para>
/// <para>Our own project row (the retail console has none; built from the movie's own button, input and label classes the way
/// the options dialog builds its own tab): a name box, Save, Load, Start and Stop, and under them the project list the server's
/// Ugd 0x20 answer fills, each project with Load, Rename and Delete. The title follows the project the room holds. Start,
/// Load and Delete ask first with the client's confirm box where they would lose work.</para>
/// <para>Also ours: Script and Browse on the movie's icon row (free right of its Play and Console icons) open the script editor and
/// the browse dialog, and each listed project has Publish, which swaps the list for a one-line description box with Publish and
/// Cancel (Ugd 0x27; the description is checked here first by the server's rule, so a wrong one is never sent).</para>
/// </summary>
public sealed class GameMakerMainDialogController : UiController
{
    public const int UiId = 0x4f6f;
    public const string Filter = "Lua Script (*.lua)|*.lua|";

    public override string Movie => "uigamemakermaindialog";
    protected override string EntityMethod => "setLabel";
    /// <summary>GetTypeName (@0x140c194b0).</summary>
    public override string TypeName => "GameMakerMainDialog";

    string path = "";   // m_strPath
    string fileName = "";   // the picked file's name, shown in the title
    bool attach;   // the picked file goes with the next Save (once: a save without a script keeps the stored one)

    /// <summary>CFileDialog::DoModal for <see cref="Filter"/>: answers (path, file name) through the callback, or null when the user
    /// cancels (the client's dialog is modal; a host that cannot block answers later).</summary>
    public Action<Action<(string Path, string FileName)?>> ChooseFile = done => done(null);
    /// <summary>CFile::Open + Read of a path: the file's raw bytes, at most <see cref="MaxReadBytes"/> of them (the host reads no
    /// more, so a huge file is never loaded; what is read decides: the BOM, the first NUL and the cap are applied here); null when
    /// it cannot be read.</summary>
    public Func<string, byte[]> ReadFile = _ => null;
    /// <summary>FUN_140710590: sends a packet; false when it did not go out.</summary>
    public Func<IOutPacket, bool> Send = _ => false;
    /// <summary>The longest script one packet carries, in bytes: the u16 length of the packet's string.</summary>
    public const int MaxScriptBytes = ushort.MaxValue;
    /// <summary>What a host reads of a file at most: the cap, a UTF-8 BOM and one byte more, so that a longer file is seen as too long.</summary>
    public const int MaxReadBytes = MaxScriptBytes + 3 + 1;
    /// <summary>The system chat line for a script over <see cref="MaxScriptBytes"/>. Our own text and guard: the client's WriteString
    /// cuts the string to its first 0xffff bytes (packet.h:68-74, Left(0xffff)); a cut script would not parse, so ours refuses it
    /// and says so.</summary>
    public const string TooLongText = "The script is longer than 65535 bytes, so it was not sent.";
    /// <summary>The system chat line for a script file that could not be read (our own: the client says nothing).</summary>
    public const string UnreadableText = "The script file could not be read.";
    /// <summary>Shows a system chat line (a host stand-in for the chat's system message).</summary>
    public Action<string> SystemMessage = _ => { };
    /// <summary>Opens the published projects' browse dialog (the host's).</summary>
    public Action OpenBrowse = () => { };
    /// <summary>Opens the script editor of the held project (the host's).</summary>
    public Action OpenEditor = () => { };

    public string Path => path;

    /// <summary>vfunc_28 (@0x140c19520): UIDialog's, then OnOpen, OnPlay, OnConsole and OnExecute (compared without case).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (string.Equals(name, "OnOpen", StringComparison.OrdinalIgnoreCase)) { Open(); return true; }
        if (string.Equals(name, "OnPlay", StringComparison.OrdinalIgnoreCase)) { Play(); return true; }
        if (string.Equals(name, "OnConsole", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(name, "OnExecute", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 0 }) Execute(Ms2.Avm2.Rt.ToString(args[0]));
            return true;
        }
        return false;
    }

    void Open()
    {
        ChooseFile(f =>
        {
            if (f is not { } v || IsClosed) return;
            path = v.Path;
            fileName = v.FileName;
            attach = true;
            UpdateTitle();
        });
    }

    /// <summary>The picked file belongs to the project it was picked for: another project in the room, or the same one loaded again, forgets it.</summary>
    void ForgetFile()
    {
        path = ""; fileName = "";
        attach = false;
    }

    /// <summary>OnPlay reads the kept path each time, as the client does. The server's room then holds the script, so the next Save
    /// needs no file; a file of one line runs as a console command there, which the room does not keep.</summary>
    void Play()
    {
        if (path.Length == 0) return;
        if (ReadFile(path) is not { } bytes) { SystemMessage(UnreadableText); return; }
        SendScript(ScriptOf(bytes));
    }

    /// <summary>The script in a file's bytes: a UTF-8 BOM dropped (our own step: it is no script text), then up to the first NUL
    /// (WriteString of the read buffer, uigamemakermaindialog.cpp:84-87).</summary>
    public static byte[] ScriptOf(byte[] file)
    {
        int skip = file.Length >= 3 && file[0] == 0xEF && file[1] == 0xBB && file[2] == 0xBF ? 3 : 0;
        int end = Array.IndexOf(file, (byte)0, skip);
        return file.AsSpan(skip, (end >= 0 ? end : file.Length) - skip).ToArray();
    }

    /// <summary>The Ugd packet of a script: over <see cref="MaxScriptBytes"/> bytes it is not sent and a system line says so.</summary>
    bool SendScript(byte[] script)
    {
        if (script.Length > MaxScriptBytes) { SystemMessage(TooLongText); return false; }
        if (!Send(new UgdScriptRequest(script))) return false;
        if (Scripts.RunSent(script)) attach = false;   // the room holds a script now: that is the one a Save keeps
        return true;
    }

    void Execute(string command)
    {
        if (string.IsNullOrEmpty(command)) return;
        SendScript(System.Text.Encoding.UTF8.GetBytes(command));
    }

    /// <summary>
    /// Top right (6), 5 in from the edge, its bottom 5 above the quest guide (<see cref="QuestGuideController.TopOffset"/>), also while the list
    /// is open: the list grows upward, and holds as many rows as fit under <see cref="MinTop"/> (a pager takes the rest). The
    /// client's own vfunc_43 (@0x140c19a30, uigamemakermaindialog.cpp:111-117) aligns the console at ASDialog::vfunc_2(8, -5, -5),
    /// on the game menu, which the retail client never showed beside it: it had no opener for the console. The Design Lab (our own
    /// feature) shows the HUD's bottom block, the game menu's tutorial balloons over it (HighlightGameMenuController, 0x24 over
    /// FUN_1418dd0d0) and the quest guide at the right edge (CAlignmentInfo(6, 0, 330), uiquesteventlistener.cpp:1073), and its
    /// field hides the minimap (minimapInvisible; UIMinimapDialog::BuildUIData keeps the window minimized to its 33 high bar,
    /// uiminimapentity.cpp:3455), so the console takes the free top right between the two, by its own height.
    /// </summary>
    public override void Layout(double stageW, double stageH)
    {
        if (Host?.Entity == null) return;
        stage = (stageW, stageH);
        // by the console's own height (the clip's height property is not the grown frame's): the bottom stays above the quest guide
        Host.Align(Host.Entity, 6, -5, QuestGuideController.TopOffset - 5 - (int)(HasRow ? frameHeight : Ms2.Avm2.Rt.ToNumber(Host.Get(Host.Entity, "height"))));
    }

    // ---- our project row -----------------------------------------------------------------------------------------

    /// <summary>The widest name the server keeps (UgdProjectRules): the name box takes no more.</summary>
    public const int MaxNameChars = 30;
    /// <summary>The y of the first row under the movie's own parts, and the gap between rows.</summary>
    const double RowTop = 134, RowH = 34, ListRowH = 30, Pad = 8, NameBoxWidth = 125;
    /// <summary>The y of Script and Browse: the movie's icon row (its Play and Console icons at y 60), between the Open button and the command box.</summary>
    const double IconRowTop = 58;
    /// <summary>The description box's width (the command box's look) and the list label's text width, left of the row's four buttons.</summary>
    const double DescriptionBoxWidth = 315, ListLabelWidth = 230;
    /// <summary>The highest the open console reaches: under the minimized minimap's bar (33 high).</summary>
    public const double MinTop = 40;
    /// <summary>The room the list has between the console's shut frame and <see cref="MinTop"/>.</summary>
    const double ListRoom = QuestGuideController.TopOffset - 5 - MinTop - ClosedHeight;
    /// <summary>How many project rows one page of the list shows: all when they fit, else what fits beside the pager row.</summary>
    public static int RowsPerPage(int count) => count * ListRowH <= ListRoom ? Math.Max(count, 1) : (int)((ListRoom - ListRowH) / ListRowH);
    int page;
    double frameHeight = ClosedHeight;
    /// <summary>The console's height with the list shut: the movie's own parts and the row of the name box and the four buttons.</summary>
    const double ClosedHeight = RowTop + RowH + Pad;
    /// <summary>The movie's console height (the background's bounds): the extra rows grow it from here.</summary>
    double baseHeight;
    bool HasRow => bg != null && baseHeight > 0;

    /// <summary>The confirm box of the client (a host stand-in): asks, then answers true for OK. Without a host it answers OK.</summary>
    public Action<string, Action<bool>> Confirm = (_, answer) => answer(true);

    /// <summary>Whether the owner placed or removed hand cubes since the last save or load (the host sets it): Start and Load then ask first.</summary>
    public bool CubesUnsaved;

    /// <summary>The script texts and the held project, shared with the script editor (the host's, one for the session).</summary>
    public LabScripts Scripts = new();

    /// <summary>The project the room holds (0: none), whether its script runs, and the last list the server sent.</summary>
    public long HeldId => Scripts.HeldId;
    /// <summary>Whether the room holds a project Start can run: an own project, or a played published entry (whose copy has no id).</summary>
    public bool HoldsProject => HeldId != 0 || playing;
    public bool Running { get; private set; }
    public IReadOnlyList<UgdProjectInfo> Projects => projects;
    /// <summary>Whether the project list is shown under the buttons.</summary>
    public bool ListOpen { get; private set; }

    readonly List<UgdProjectInfo> projects = new();
    string defaultTitle = "";
    bool playing;   // the room holds a played published entry: the server's list gives its copy no id (0), so HeldId stays 0
    int quietLists;   // list requests of ours whose answer shows no refusal notice
    (double W, double H) stage;
    object bg, nameBox, btnSave, btnLoad, btnStart, btnStop;
    readonly List<object> listParts = new();

    /// <summary>The title text: the held project's name (running or not), else the picked file, else the movie's own "No Project".</summary>
    string TitleText()
    {
        string t = HeldName.Length > 0 ? HeldName : fileName.Length > 0 ? fileName : defaultTitle;
        return HoldsProject && Running ? $"{t} (running)" : t;
    }

    void UpdateTitle()
    {
        if (Host?.Entity != null) Host.Invoke(Host.Entity, "setLabel", TitleText());
    }

    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        defaultTitle = Host.Child("m_labelTitle") is { } t ? Ms2.Avm2.Rt.ToString(Host.Get(t, "text")) : "";
        BuildRow();
        RefreshState();
    }

    object New(string cls)
    {
        object o = null;
        Host.RT.Guard("game maker row " + cls, () => o = Host.RT.Construct(Host.RT.GetClass(cls), Array.Empty<object>()));
        return o as object;
    }

    /// <summary>A button of the movie's own class at (x, y), sized like the movie's Run button and given a label and a click.</summary>
    object Button(string label, double x, double y, double scaleX, double scaleY, Action click)
    {
        var b = New("export_btn_type_a");
        if (b == null) return null;
        Host.Set(b, "x", x); Host.Set(b, "y", y);
        Host.Set(b, "scaleX", scaleX); Host.Set(b, "scaleY", scaleY);
        Host.Set(b, "label", label);
        Host.Invoke(b, "addEventListener", "click",
            (Func<object[], object>)(_ => { Host.RT.Guard("game maker " + label, click); return null; }), false, 0, false);
        Host.Invoke(Host.Entity, "addChild", b);
        return b;
    }

    void BuildRow()
    {
        var entity = Host.Entity;
        bg = Host.Invoke(entity, "getChildAt", 0.0) as object;
        baseHeight = bg is AsDisplayObject d && entity is AsDisplayObject e ? d.GetBounds(e).H : 130;
        var run = Host.Child("m_buttonExecute");
        var cmd = Host.Child("m_inputCommand");
        double sx = run == null ? 0.755 : Ms2.Avm2.Rt.ToNumber(Host.Get(run, "scaleX")), sy = run == null ? 0.81 : Ms2.Avm2.Rt.ToNumber(Host.Get(run, "scaleY"));
        nameBox = New("export_input_text_common");
        if (nameBox != null)
        {
            Host.Set(nameBox, "name", "m_inputName");
            Host.Set(nameBox, "x", 15); Host.Set(nameBox, "y", RowTop);
            if (cmd != null)
            {
                // the command box's look, narrowed to leave room for the four buttons on the same row
                double w = Ms2.Avm2.Rt.ToNumber(Host.Get(cmd, "width"));
                Host.Set(nameBox, "scaleX", Ms2.Avm2.Rt.ToNumber(Host.Get(cmd, "scaleX")) * (w > 0 ? NameBoxWidth / w : 1));
                Host.Set(nameBox, "scaleY", Ms2.Avm2.Rt.ToNumber(Host.Get(cmd, "scaleY")));
            }
            Host.Set(nameBox, "maxChars", MaxNameChars);
            Host.Invoke(entity, "addChild", nameBox);
        }
        btnSave = Button(GameMakerText.Save, 150, RowTop, sx, sy, Save);
        btnLoad = Button(GameMakerText.Load, 235, RowTop, sx, sy, ToggleList);
        stateScaleX = sx; stateScaleY = sy;
        btnStart = StateButton(GameMakerText.Start, 320, StartScript, false);
        btnStop = StateButton(GameMakerText.Stop, 405, () => Send(new UgdStopRequest()), false);
        Button(GameMakerText.Editor, 320, IconRowTop, sx, sy, () => OpenEditor());
        Button(GameMakerText.Browse, 405, IconRowTop, sx, sy, () => OpenBrowse());
        SetHeight(ClosedHeight);
    }

    /// <summary>Grows (or shrinks) the console's frame to <paramref name="h"/> and docks it again at its corner.</summary>
    void SetHeight(double h)
    {
        if (bg == null || baseHeight <= 0) return;
        double scale = Ms2.Avm2.Rt.ToNumber(Host.Get(bg, "scaleY"));
        if (scaleY0 == 0) scaleY0 = scale;
        Host.Set(bg, "scaleY", scaleY0 * h / baseHeight);
        frameHeight = h;
        if (stage.W > 0) Layout(stage.W, stage.H);
    }
    double scaleY0;

    void RefreshState()
    {
        SetState(ref btnStart, HoldsProject, ref startOn, GameMakerText.Start, 320, StartScript);
        SetState(ref btnStop, Running, ref stopOn, GameMakerText.Stop, 405, () => Send(new UgdStopRequest()));
        UpdateTitle();
    }

    double stateScaleX = 0.755, stateScaleY = 0.81;
    bool startOn, stopOn;

    /// <summary>A row button that is greyed out until it applies: made with its label first, then switched off.</summary>
    object StateButton(string label, double x, Action click, bool on)
    {
        var b = Button(label, x, RowTop, stateScaleX, stateScaleY, click);
        if (b != null && !on) Host.Set(b, "enabled", false);
        return b;
    }

    /// <summary>Moves a state button to <paramref name="on"/>. The movie's button draws its label in the wrong place when it is
    /// switched on after the label was set, so a change builds the button again instead of toggling it.</summary>
    void SetState(ref object b, bool on, ref bool was, string label, double x, Action click)
    {
        if (b == null || was == on) return;
        Host.Invoke(Host.Entity, "removeChild", b);
        b = StateButton(label, x, click, on);
        was = on;
    }

    /// <summary>The live run's click on a list row's button: turns to the page that holds the project, then presses the label of its row.</summary>
    public bool ClickRowButtonScripted(string label, long projectId)
    {
        if (!ListOpen) return false;
        int at = projects.FindIndex(p => p.Id == projectId);
        if (at < 0) return false;
        int per = RowsPerPage(projects.Count);
        if (page != at / per) { page = at / per; Rebuild(); }
        return ClickLabelScripted(label, at % per);
    }

    /// <summary>The live run's hands: clicks the nth button of the row (the shut console's four, then each listed project's three) that
    /// carries the label, as a user's click would. False when there is none.</summary>
    public bool ClickLabelScripted(string label, int nth = 0)
    {
        if (Host?.Entity == null) return false;
        int seen = 0;
        for (int i = 0, n = Ms2.Avm2.Rt.ToInt32(Host.Get(Host.Entity, "numChildren")); i < n; i++)
        {
            if (Host.Invoke(Host.Entity, "getChildAt", (double)i) is not AsDisplayObject ch || ch.Class.Name != "export_btn_type_a") continue;
            if (Ms2.Avm2.Rt.ToString(Host.Get(ch, "label")) != label || seen++ != nth) continue;
            Host.Invoke(ch, "dispatchEvent", Host.RT.Construct(Host.RT.GetClass("flash.events.MouseEvent"), new object[] { "click" }));
            return true;
        }
        return false;
    }

    /// <summary>The live run's keyboard: puts the text in the name box.</summary>
    public void TypeNameScripted(string text) { if (nameBox != null) Host.Set(nameBox, "text", text); }

    /// <summary>The live run's keyboard: puts the text in the description box of an open publish. False when none is open.</summary>
    public bool TypeDescriptionScripted(string text)
    {
        if (descBox == null) return false;
        Host.Set(descBox, "text", text);
        return true;
    }

    /// <summary>The project whose description box is open (null: none).</summary>
    public UgdProjectInfo Publishing => publishing;
    UgdProjectInfo publishing;
    object descBox;

    void AskDescription(UgdProjectInfo p)
    {
        publishing = p;
        Rebuild();
    }

    /// <summary>Publish of the open description box: the server's description rule first (nothing is sent when it is broken).</summary>
    void SendPublish()
    {
        if (publishing == null) return;
        string raw = descBox == null ? "" : Ms2.Avm2.Rt.ToString(Host.Get(descBox, "text")) ?? "";
        if (GameMakerText.CleanDescription(raw) is not { } text) { SystemMessage(GameMakerText.DescriptionRule); return; }
        Send(new UgdPublishRequest(publishing.Id, text));
    }

    void CancelPublish()
    {
        publishing = null;
        Rebuild();
    }

    string NameText() => nameBox == null ? "" : (Ms2.Avm2.Rt.ToString(Host.Get(nameBox, "text")) ?? "").Trim();

    void ClearName()
    {
        if (nameBox != null) Host.Set(nameBox, "text", "");
    }

    /// <summary>Asks the server for the project list. The host asks once, quietly, when the console opens so the title shows the project the room
    /// holds; the Load button asks aloud (a refusal then shows its notice).</summary>
    public void RequestList(bool quiet)
    {
        if (!Send(new UgdListRequest())) return;
        if (quiet) quietLists++;
    }

    /// <summary>A chat line of the player's went out. The server's own /designlab command loads, saves and deletes projects too and sends
    /// no project answer, so the console asks which project the room holds now: with the old id its next save would put the new
    /// project's cubes and script into the project before it.</summary>
    public void ChatSent(string line)
    {
        const string command = "/designlab ";
        if (line != null && line.TrimStart().StartsWith(command, StringComparison.OrdinalIgnoreCase)) RequestList(quiet: true);
    }

    void ToggleList()
    {
        if (ListOpen) { ListOpen = false; publishing = null; Rebuild(); return; }
        ListOpen = true;
        page = 0;
        RequestList(quiet: false);
        Rebuild();
    }

    /// <summary>Save: the held project, unless the box holds another name (then a new project of that name). A first save needs a name.
    /// A picked file's script goes with it once; without one the server keeps the script its room holds.</summary>
    void Save()
    {
        if (Scripts.Loading) { SystemMessage(GameMakerText.StillLoading); return; }
        string name = NameText();
        long id = HeldId;
        if (id != 0 && name.Length > 0 && name != HeldName) id = 0;
        if (id == 0 && name.Length == 0) { SystemMessage(GameMakerText.NameNeeded); return; }
        if (!attach) { SendSave(id, name, null); return; }
        if (ReadFile(path) is not { } bytes) { SystemMessage(UnreadableText); return; }
        var script = ScriptOf(bytes);
        if (script.Length > MaxScriptBytes) { SystemMessage(TooLongText); return; }
        if (script.Length > 0 || id == 0 || Scripts.EraseQuestion("") is not { } ask) { SendSave(id, name, script, file: path); return; }
        string asked = path;
        Confirm(ask, yes => { if (yes && !IsClosed && !Scripts.Loading && HeldId == id && path == asked) SendSave(id, name, script, file: asked); });
    }

    bool SendSave(long id, string name, byte[] script, bool fromEditor = false, string file = "")
    {
        if (!Send(new UgdSaveRequest(id, name, script))) return false;
        Scripts.SaveSent(id, name, script, fromEditor, file);
        if (script != null) attach = false;   // the file is sent, or the editor's script is newer than it
        return true;
    }

    /// <summary>The held project's name, or the played published entry's (empty when none).</summary>
    public string HeldName => HeldId != 0 ? Scripts.HeldName : playing ? playedName : "";

    /// <summary>The script editor's Save: the typed script into the held project, under its name (the console's save path, so the
    /// answer names it as a Save from here would). False, with a system line, when no project is held or the script is too long.</summary>
    public bool SaveScript(byte[] script)
    {
        if (Scripts.Loading) { SystemMessage(GameMakerText.StillLoading); return false; }
        if (HeldId == 0 || HeldName.Length == 0) { SystemMessage(GameMakerText.EditorNeedsProject); return false; }
        if (script.Length > MaxScriptBytes) { SystemMessage(TooLongText); return false; }
        return SendSave(HeldId, HeldName, script, fromEditor: true);
    }

    /// <summary>The script editor's Run: the typed script through the console's script path (Ugd 0x1e, as Play sends a file).</summary>
    public bool RunScript(byte[] script) => SendScript(script);

    string playedName = "";

    /// <summary>The browse dialog's Play went through (Ugd 0x29 Ok): the room now holds that published entry, its cubes put and its
    /// script stopped. The title takes the entry's name and Start runs it; the list answer that follows holds the copy as id 0.</summary>
    public void OnPlayed(string name)
    {
        // the room now holds the entry's copy: the old project id goes at once, not when the list answers
        Scripts.HoldNone();
        ForgetFile();
        playing = true;
        playedName = name ?? "";
        Running = false;
        CubesUnsaved = false;
        RequestList(quiet: true);
        RefreshState();
        Rebuild();
    }

    void StartScript()
    {
        if (!HoldsProject) return;
        if (!CubesUnsaved) { Send(new UgdStartRequest()); return; }
        Confirm(GameMakerText.StartDropsCubes, yes => { if (yes) Send(new UgdStartRequest()); });
    }

    void LoadProject(UgdProjectInfo p)
    {
        // the held project again: its saved script comes back over the unsaved text (another project's text stays with that project)
        bool text = p.Id == HeldId && Scripts.Unsaved;
        void Load() { if (Send(new UgdLoadRequest(p.Id))) Scripts.LoadSent(revert: text); }
        if (!CubesUnsaved && !text) { Load(); return; }
        Confirm(!text ? GameMakerText.LoadDropsCubes : CubesUnsaved ? GameMakerText.LoadDropsBoth : GameMakerText.LoadDropsText,
            yes => { if (yes) Load(); });
    }

    void RenameProject(UgdProjectInfo p)
    {
        string name = NameText();
        if (name.Length == 0) { SystemMessage(GameMakerText.NameNeeded); return; }
        Send(new UgdRenameRequest(p.Id, name));
    }

    void DeleteProject(UgdProjectInfo p) =>
        Confirm(GameMakerText.DeleteAsk, yes => { if (yes) Send(new UgdDeleteRequest(p.Id)); });

    /// <summary>
    /// The server's Ugd 0x11D answer: the notice for its code (our own text), and on Ok the state it carries. A list fills the rows
    /// and the held project; a save, load, rename or delete refreshes the list; a start or stop sets the running state.
    /// </summary>
    public void OnReply(UgdReply r)
    {
        // a broken answer says so and changes nothing (the packet keeps only its sub and code then)
        if (r.Malformed) { SystemMessage(GameMakerText.Unreadable); return; }
        long before = HeldId;
        var save = Scripts.OnReply(r);
        if (r.Sub == UgdSub.List)
        {
            bool quiet = quietLists > 0;
            if (quiet) quietLists--;
            if (!r.Ok) { if (!quiet) SystemMessage(GameMakerText.For(r)); return; }
            projects.Clear(); projects.AddRange(r.Projects);
            if (before != 0 && HeldId != before) ForgetFile();
            if (HeldId != 0) playing = false;   // a played published entry's copy is held as id 0 (not in our list)
            Running = r.Running && HoldsProject;
            RefreshState();
            Rebuild();
            return;
        }
        if (GameMakerText.For(r) is { } text) SystemMessage(text);
        if (!r.Ok)
        {
            // a refused save kept nothing: the file it carried goes with the next one, unless another took its place
            if (save is { FilePath.Length: > 0 } && save.FilePath == path && save.Held == HeldId) attach = true;
            return;
        }
        switch (r.Sub)
        {
            case UgdSub.Save:
            case UgdSub.Load:
                CubesUnsaved = false; playing = false;
                if (r.Sub == UgdSub.Load || (HeldId != before && !attach)) ForgetFile();   // attach: picked since the save
                if (r.Sub == UgdSub.Load) Running = false;   // only a load stops the script; a save leaves it running
                ClearName();
                RequestList(quiet: true);
                break;
            case UgdSub.Start:
                CubesUnsaved = false;   // the start reset the room to the saved project: the hand cubes are gone
                Running = r.Running;
                break;
            case UgdSub.Stop:
                Running = r.Running;
                break;
            case UgdSub.Rename:
                ClearName();
                RequestList(quiet: true);
                break;
            case UgdSub.Delete:
                if (r.Id == before) { Running = false; ForgetFile(); }
                if (publishing?.Id == r.Id) publishing = null;
                RequestList(quiet: true);
                break;
            case UgdSub.Publish:
                // the server's chat line names the published entry; the box closes and the list comes back
                publishing = null;
                Rebuild();
                break;
        }
        RefreshState();
    }

    /// <summary>Redraws the list rows under the button row and fits the frame to them.</summary>
    void Rebuild()
    {
        if (Host?.Entity == null) return;
        foreach (var part in listParts) Host.Invoke(Host.Entity, "removeChild", part);
        listParts.Clear();
        // a list answer while the box is open draws it again: the typed text stays
        string typed = descBox == null ? "" : Ms2.Avm2.Rt.ToString(Host.Get(descBox, "text")) ?? "";
        descBox = null;
        double y = ClosedHeight;
        if (ListOpen && publishing != null)
        {
            // the description box in place of the list: a line naming the project, then the box, Publish and Cancel
            if (Label(GameMakerText.DescriptionOf(publishing.Name), y, 560) is { } ask) listParts.Add(ask);
            y += ListRowH;
            descBox = New("export_input_text_common");
            if (descBox != null)
            {
                Host.Set(descBox, "name", "m_inputDescription");
                Host.Set(descBox, "x", 15); Host.Set(descBox, "y", y);
                if (Host.Child("m_inputCommand") is { } cmd)
                {
                    double w = Ms2.Avm2.Rt.ToNumber(Host.Get(cmd, "width"));
                    Host.Set(descBox, "scaleX", Ms2.Avm2.Rt.ToNumber(Host.Get(cmd, "scaleX")) * (w > 0 ? DescriptionBoxWidth / w : 1));
                    Host.Set(descBox, "scaleY", Ms2.Avm2.Rt.ToNumber(Host.Get(cmd, "scaleY")) * 0.85);
                }
                Host.Set(descBox, "maxChars", GameMakerText.MaxDescription);
                if (typed.Length > 0) Host.Set(descBox, "text", typed);
                Host.Invoke(Host.Entity, "addChild", descBox);
                listParts.Add(descBox);
            }
            if (Button(GameMakerText.Publish, 340, y, 0.7, 0.7, SendPublish) is { } pb) listParts.Add(pb);
            if (Button(GameMakerText.Cancel, 410, y, 0.7, 0.7, CancelPublish) is { } cb) listParts.Add(cb);
            y += RowH;
        }
        else if (ListOpen)
        {
            int per = RowsPerPage(projects.Count), pages = Math.Max(1, (projects.Count + per - 1) / per);
            page = Math.Clamp(page, 0, pages - 1);
            foreach (var p in projects.Skip(page * per).Take(per))
            {
                var info = p;
                if (Label(GameMakerText.Row(info, info.Id == HeldId), y, ListLabelWidth) is { } label) listParts.Add(label);
                foreach (var (text, x, act) in new (string, double, Action)[]
                {
                    (GameMakerText.Load, 200, () => LoadProject(info)),
                    (GameMakerText.Publish, 270, () => AskDescription(info)),
                    (GameMakerText.Rename, 340, () => RenameProject(info)),
                    (GameMakerText.Delete, 410, () => DeleteProject(info)),
                })
                    if (Button(text, x, y, 0.7, 0.7, act) is { } b) listParts.Add(b);
                y += ListRowH;
            }
            if (projects.Count == 0 && New("export_label_title") is { } none)
            {
                Host.Set(none, "x", 15); Host.Set(none, "y", y + 2);
                Host.Set(none, "scaleX", 0.8); Host.Set(none, "scaleY", 0.8);
                Host.Set(none, "text", GameMakerText.NoProjects);
                Host.Invoke(Host.Entity, "addChild", none);
                listParts.Add(none);
                y += ListRowH;
            }
            if (pages > 1)
            {
                if (New("export_label_title") is { } pager)
                {
                    Host.Set(pager, "x", 15); Host.Set(pager, "y", y + 2);
                    Host.Set(pager, "scaleX", 0.8); Host.Set(pager, "scaleY", 0.8);
                    Host.Set(pager, "text", GameMakerText.Page(page + 1, pages));
                    Host.Invoke(Host.Entity, "addChild", pager);
                    listParts.Add(pager);
                }
                // only the buttons that lead somewhere (a disabled button of this class draws wrongly)
                foreach (var (text, x, to) in new (string, double, int)[] { (GameMakerText.PagePrev, 340, page - 1), (GameMakerText.PageNext, 410, page + 1) })
                {
                    int target = to;
                    if (target < 0 || target >= pages) continue;
                    if (Button(text, x, y, 0.7, 0.7, () => { page = target; Rebuild(); }) is { } b) listParts.Add(b);
                }
                y += ListRowH;
            }
        }
        SetHeight(y);
    }

    /// <summary>A list line: the movie's title label at 0.8, its text field <paramref name="width"/> wide (unscaled) so it ends before the row's buttons.</summary>
    object Label(string text, double y, double width)
    {
        if (New("export_label_title") is not { } label) return null;
        Host.Set(label, "x", 15); Host.Set(label, "y", y + 2);
        Host.Set(label, "scaleX", 0.8); Host.Set(label, "scaleY", 0.8);
        if (Host.Get(label, "textField") is { } tf) Host.Set(tf, "width", width);
        Host.Set(label, "text", text);
        Host.Invoke(Host.Entity, "addChild", label);
        return label;
    }
}
