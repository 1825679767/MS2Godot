using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The kinds of a chat log line (MessengerData::TalkLog::m_nKind), as the panel filters read them
/// (messengerdata.cpp:286-581). Only the kinds the port writes are named.
/// </summary>
public static class TalkKind
{
    /// <summary>RequireSetting "meso" (FUN_1414818b0): the meso gain and spend lines (FUN_1413612c0).</summary>
    public const int Meso = 5;
    /// <summary>RequireSetting "item" (FUN_1414818b0): the item gain lines (FUN_141a24890).</summary>
    public const int Item = 9;
    /// <summary>RequireSetting "merat" and "token" (FUN_1414818b0): the merat lines (OnMeret, OnMeretUse) and the token gain lines (FUN_141361460).</summary>
    public const int Merat = 6, Token = 7;
    /// <summary>RequireSetting "auth" (FUN_1414818b0): the trophy reward lines of a buy or use authority (CAchieveManager::NotifyReward).</summary>
    public const int Auth = 0x1c;
    /// <summary>NoticeSetting "user" (FUN_141481040, messengerdata.cpp:299): the plain user notice lines, as the fishing grade-up lines
    /// (OnMastery's FUN_1412751b0(.., 10), scenestategame.cpp:3942-3944).</summary>
    public const int UserNotice = 10;
    /// <summary>NoticeSetting "friend" (FUN_141481040, messengerdata.cpp:299): the buddy lines (CBuddyManager::OnBuddy's
    /// FUN_1412751b0(.., 12)).</summary>
    public const int Friend = 0xc;
    /// <summary>SystemSetting "event" and "notice" (FUN_1414813b0): the welcome line and the chat copies of the notices.</summary>
    public const int SystemEvent = 0x13, SystemNotice = 0x14;
    /// <summary>SubjectSetting "party" (messengerdata.cpp:561): the party chat lines; NoticeSetting "party" (:299): the party
    /// notice lines (FUN_1412751b0(.., 0xe)); SubjectSetting "partyInvite": the invite line (FUN_141a239e0).</summary>
    public const int PartyChat = 2, PartyNotice = 0xe, PartyInvite = 0x19;
    /// <summary>SubjectSetting "dungeonHelp": a party looks for a dungeon helper or for members (uimessenger.cpp:3033, :3065).</summary>
    public const int DungeonHelp = 0x1b;
    /// <summary>SubjectSetting::FUN_141481e90 never hides it: the top layer notices (ShowTopLayerNotify @0x141275400).</summary>
    public const int TopLayer = 0x1d;
}

/// <summary>MessengerData::ScreenSetting (messengerdata.cpp:374): fontSize 17, backgroundAlpha 50, showDamage 1.</summary>
public sealed class ScreenSetting { public int FontSize = 0x11, BackgroundAlpha = 0x32, ShowDamage = 1; }

/// <summary>
/// MessengerData::PanelSetting (messengerdata.cpp:234-683): the switches of a tab, which choose the log lines it shows.
/// Each setting reads its element (XmlChild(.., true) adds a missing one, so the read always succeeds), and its "all" is
/// then recomputed: 0 when every other switch is 0, else 1. A kind is hidden when its setting's "all" is 0 or its own
/// switch is 0.
/// </summary>
public sealed class PanelSetting
{
    /// <summary>The settings' elements and switches, in read order (each default 1: the setting ctors).</summary>
    static readonly (string Element, string[] Keys)[] Settings =
    {
        ("Notice", new[] { "all", "user", "trade", "community", "friend", "guild", "club", "party", "mentoring", "etc" }),   // FUN_141480d00
        ("System", new[] { "all", "event", "notice" }),                                                                       // FUN_141481250
        ("Require", new[] { "all", "meso", "merat", "token", "item", "experience", "auth" }),                                // FUN_141481640
        ("Subject", new[] { "all", "super", "world", "channel", "social", "party", "guild", "whisper", "club", "partyInvite", "dungeonHelp" }),   // FUN_141481ab0
    };

    /// <summary>The kinds each setting decides (FUN_141481040, FUN_1414813b0, FUN_1414818b0, FUN_141481e90): kind, element, switch.</summary>
    static readonly Dictionary<int, (string Element, string Key)> Kinds = new()
    {
        [10] = ("Notice", "user"), [0xb] = ("Notice", "community"), [0xc] = ("Notice", "friend"), [0xd] = ("Notice", "guild"),
        [0xe] = ("Notice", "party"), [0xf] = ("Notice", "club"), [0x10] = ("Notice", "mentoring"), [0x11] = ("Notice", "etc"),
        [0x12] = ("Notice", "trade"),
        [0x13] = ("System", "event"), [0x14] = ("System", "notice"),
        [5] = ("Require", "meso"), [6] = ("Require", "merat"), [7] = ("Require", "token"), [8] = ("Require", "experience"),
        [9] = ("Require", "item"), [0x1c] = ("Require", "auth"),
        [0x17] = ("Subject", "super"), [0x15] = ("Subject", "world"), [0x16] = ("Subject", "channel"), [1] = ("Subject", "social"),
        [2] = ("Subject", "party"), [3] = ("Subject", "guild"), [0x18] = ("Subject", "guild"), [4] = ("Subject", "whisper"),
        [0x1a] = ("Subject", "club"), [0x19] = ("Subject", "partyInvite"), [0x1b] = ("Subject", "dungeonHelp"),
    };

    /// <summary>The club and dungeon help switches are read only with features 0x56 (== 1) and 0x93 (FUN_141481ab0).</summary>
    public const int ClubFeature = 0x56, DungeonHelpFeature = 0x93;

    readonly Dictionary<string, Dictionary<string, int>> switches = Settings.ToDictionary(s => s.Element, s => s.Keys.ToDictionary(k => k, _ => 1));
    /// <summary>m_screen, the tab's own screen setting.</summary>
    public readonly ScreenSetting Screen = new();

    /// <summary>A switch's value (1 = shown).</summary>
    public int this[string element, string key] => switches[element][key];

    /// <summary>A switch set as the tab settings dialog reads it (FUN_141b23ab0); "all" is not recomputed there.</summary>
    public void Set(string element, string key, int value) => switches[element][key] = value;

    /// <summary>
    /// FUN_141482220 (:620), the &lt;PanelSetting&gt; of a tab: "global" into the browser's s_nGlobal (kept when missing), the
    /// notice, system and screen settings, require, subject, and while s_nGlobal is set the screen setting again into the
    /// shared one (DAT_143adda48).
    /// </summary>
    public void Read(XElement panel, MessengerBrowser shared, Func<int, bool> featureEnabled)
    {
        int g = shared.Global ? 1 : 0;
        Attr(panel, "global", ref g);
        shared.Global = g != 0;
        foreach (var (element, keys) in Settings)
        {
            if (element == "Require") ReadScreen(Screen, panel);
            var e = panel?.Element(element);
            var s = switches[element];
            foreach (var key in keys)
            {
                if (key == "club" && element == "Subject" && !featureEnabled(ClubFeature)) continue;
                if (key == "dungeonHelp" && !featureEnabled(DungeonHelpFeature)) continue;
                int v = s[key];
                Attr(e, key, ref v);
                s[key] = v;
            }
            s["all"] = keys.Skip(1).All(k => s[k] == 0) ? 0 : 1;
        }
        if (shared.Global) ReadScreen(shared.GlobalScreen, panel);
    }

    /// <summary>ScreenSetting::FUN_141481480 (:380): fontSize and backgroundAlpha are 0 when missing, showDamage is kept.</summary>
    static void ReadScreen(ScreenSetting s, XElement panel)
    {
        int fontSize = 0, alpha = 0;
        var e = panel?.Element("Screen");
        Attr(e, "fontSize", ref fontSize);
        Attr(e, "backgroundAlpha", ref alpha);
        Attr(e, "showDamage", ref s.ShowDamage);
        s.FontSize = fontSize;
        s.BackgroundAlpha = alpha;
    }

    internal static void Attr(XElement e, string name, ref int v)
    {
        if ((string)e?.Attribute(name) is { } s && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)) v = i;
    }

    /// <summary>
    /// FUN_141482340 (:647), the tab's &lt;PanelSetting&gt; written under <paramref name="tab"/> (XmlChild(.., true): found or
    /// added): "global" from s_nGlobal, then Notice, System, Screen, Require and Subject with every switch ("club" only with
    /// feature 0x56, "dungeonHelp" only with 0x93, FUN_141481cf0), and while s_nGlobal is set the shared screen setting over
    /// the Screen element (DAT_143adda48.FUN_141481540).
    /// </summary>
    public void Write(XElement tab, MessengerBrowser shared, Func<int, bool> featureEnabled)
    {
        var panel = Child(tab, "PanelSetting");
        panel.SetAttributeValue("global", shared.Global ? 1 : 0);
        foreach (var (element, keys) in Settings)
        {
            if (element == "Require") WriteScreen(Screen, panel);
            var e = Child(panel, element);
            foreach (var key in keys)
            {
                if (key == "club" && element == "Subject" && !featureEnabled(ClubFeature)) continue;
                if (key == "dungeonHelp" && !featureEnabled(DungeonHelpFeature)) continue;
                e.SetAttributeValue(key, switches[element][key]);
            }
        }
        if (shared.Global) WriteScreen(shared.GlobalScreen, panel);
    }

    /// <summary>ScreenSetting::FUN_141481540 (:398).</summary>
    static void WriteScreen(ScreenSetting s, XElement panel)
    {
        var e = Child(panel, "Screen");
        e.SetAttributeValue("fontSize", s.FontSize);
        e.SetAttributeValue("backgroundAlpha", s.BackgroundAlpha);
        e.SetAttributeValue("showDamage", s.ShowDamage);
    }

    /// <summary>XmlChild(e, name, true) (tinyxmlhelper.cpp:101): the first child of that name, added when missing.</summary>
    internal static XElement Child(XElement e, string name)
    {
        var c = e.Element(name);
        if (c == null) e.Add(c = new XElement(name));
        return c;
    }

    /// <summary>FUN_141482460 (:665): a kind one of the settings hides (kind 0x1d never is).</summary>
    public bool Hidden(int kind)
    {
        if (!Kinds.TryGetValue(kind, out var k)) return false;
        var s = switches[k.Element];
        return s["all"] == 0 || s[k.Key] == 0;
    }
}

/// <summary>
/// UIMessengerBrowser (uimessenger.cpp), the side all chat windows share: the log of chat lines (m_logs, at most 500), the
/// lines not yet shown (m_pendingLogs), the windows, and the panel statics (s_nGlobal and the shared screen setting
/// DAT_143adda48, messengerdata.cpp:600). The browser's own movie and its listener slots other than the item gain are not
/// ported. A user's chat line (RecvOp 0x1d) goes in
/// through <see cref="OnUserChat"/>, the items lines link (RecvOp 0x1e) through <see cref="OnItemLinks"/>.
/// </summary>
public sealed class MessengerBrowser
{
    /// <summary>The movie the browser's entity loads (UIMessengerBrowser, GetTypeName "MessengerBrowser" @0x141a21a50). It draws
    /// nothing of its own: the chat windows show the log. The class has no callback handler (no vfunc_28), so nothing the movie
    /// does reaches the browser, and the log, the windows and the sends all live in the class; the port keeps no movie for it.</summary>
    public const string Movie = "uimessengerbrowser";

    /// <summary>The ctor's (@0x141a20f90, :2690) m_18c, m_190 and m_198: the log's size, and the lines past which (shown
    /// plus pending) or at which (pending) the windows redraw their tab instead of appending.</summary>
    public const int MaxLogs = 500, RedrawTotal = 600, RedrawPending = 10;

    /// <summary>MessengerData::TalkLog: the line's html, its kind, and the local arrival time (for optional timestamps).</summary>
    public readonly record struct TalkLog(string Msg, int Kind, DateTime LocalTime = default);

    /// <summary>Local wall clock for optional chat timestamps (injectable for deterministic tests).</summary>
    public Func<DateTime> LocalNow = () => DateTime.Now;
    /// <summary>Optional local-time prefix shown before chat and system lines (off by default, matching retail).</summary>
    public ChatTimestampMode TimestampMode { get; set; }
    /// <summary>When enabled, right-clicking a chat line or player name offers a Copy entry (off by default).</summary>
    public bool CopyEnabled { get; set; }
    /// <summary>Web addresses in players' chat lines are links that ask before they open (<see cref="ChatWebLinks"/>); set
    /// through <see cref="SetWebLinks"/> so the kept lines follow.</summary>
    public bool WebLinks { get; private set; } = true;

    /// <summary>Turns <see cref="WebLinks"/> on or off and draws the kept player lines again with or without the links.</summary>
    public void SetWebLinks(bool on)
    {
        if (WebLinks == on) return;
        WebLinks = on;
        RefreshStreamerMode();
    }
    /// <summary>How the player's own name is marked in other players' chat lines (<see cref="ChatNameMark"/>); set through
    /// <see cref="SetNameMark"/> so the kept lines follow.</summary>
    public int NameMark { get; private set; } = ChatNameMark.Name;

    /// <summary>Sets <see cref="NameMark"/> and draws the kept player lines again with it.</summary>
    public void SetNameMark(int mode)
    {
        if (NameMark == mode) return;
        NameMark = mode;
        RefreshStreamerMode();
    }
    /// <summary>The confirm box of the last clicked web address, shown, queued or answered: all chat windows ask one at a
    /// time (<see cref="MessageBoxQueue.Contains"/>).</summary>
    internal MessageBoxData WebLinkBox;
    /// <summary>Plain text of the chat line at the last right-click that opened <see cref="OpenUserMenu"/>.</summary>
    public string LastMenuLineText { get; set; }
    /// <summary>Opens the copy-only popup menu at (x, y) for a right-clicked chat line (own name, body, or system line).</summary>
    public Action<float, float, string> OpenCopyMenu;
    /// <summary>Opt-in background plain-text daily chat logger (null or disabled by default).</summary>
    public ChatFileLogger FileLogger { get; set; }

    /// <summary>True when at least one open chat window's current tab shows <paramref name="kind"/> (not hidden by PanelSetting).</summary>
    public bool IsShownInAnyWindow(int kind)
    {
        for (int i = 0; i < Windows.Count; i++)
        {
            var tab = Windows[i]?.CurrentTab;
            if (tab != null && !tab.Panel.Hidden(kind)) return true;
        }
        return false;
    }

    void LogShownPending()
    {
        var logger = FileLogger;
        if (logger == null || !logger.Enabled || pending.Count == 0) return;
        for (int i = 0; i < pending.Count; i++)
        {
            var log = pending[i];
            if (IsShownInAnyWindow(log.Kind))
                logger.Enqueue(log.LocalTime == default ? LocalNow() : log.LocalTime, log.Msg);
        }
    }

    /// <summary>Updates <see cref="TimestampMode"/> and redraws every open chat window live.</summary>
    public void SetTimestampMode(ChatTimestampMode mode)
    {
        if (TimestampMode == mode) return;
        TimestampMode = mode;
        RedrawAll();
    }

    /// <summary>Formats one logged line for display at <paramref name="fontSize"/>, prepending the local timestamp when enabled.</summary>
    public string FormatDisplayLine(TalkLog log, uint fontSize) => ReplaceFontSize(fontSize, StampedLine(log, fontSize));

    /// <summary>A logged line as it is kept, with the local timestamp before it when enabled.</summary>
    public string StampedLine(in TalkLog log, uint fontSize) =>
        TimestampMode == ChatTimestampMode.Off || log.Msg.Length == 0 ? log.Msg
            : ChatHtml.WithTimestamp(log.Msg, log.LocalTime == default ? LocalNow() : log.LocalTime, TimestampMode, fontSize);

    readonly LinkedList<TalkLog> logs = new();                // m_logs
    readonly LinkedList<Func<bool, string>> lineRenderers = new();
    readonly List<TalkLog> pending = new();                   // m_pendingLogs
    int shown;                                                // m_194, lines the windows show
    /// <summary>m_windows.</summary>
    public readonly List<MessengerController> Windows = new();
    /// <summary>m_hiddenTypes: the chat types the windows' target lists leave out (<see cref="OnStamp"/>).</summary>
    public readonly HashSet<int> HiddenTypes = new();

    /// <summary>HasHiddenTypes (@0x141a26480, uimessenger.cpp:3606).</summary>
    public bool HasHiddenTypes => HiddenTypes.Count != 0;
    /// <summary>HideType (@0x141a26560, :3624).</summary>
    public void HideType(int type) => HiddenTypes.Add(type);
    /// <summary>ShowType (@0x141a265a0, :3630).</summary>
    public void ShowType(int type) => HiddenTypes.Remove(type);
    /// <summary>ShowAllTypes (@0x141a265d0, :3636).</summary>
    public void ShowAllTypes() => HiddenTypes.Clear();

    /// <summary>FUN_141a26600 (:3642): each window's RestoreSubject.</summary>
    public void RestoreSubjects()
    {
        foreach (var w in Windows) w?.RestoreSubject();
    }

    /// <summary>The global client's rule when the server takes the own player out of a Mushking Royale squad field it is still in
    /// (@gms 0x140dde1b0): the windows go to the party's chat (SelectSubject: the current window). Other fields change nothing.</summary>
    public void OwnPcRemoved()
    {
        if (SurvivalField() != Skills.SurvivalFieldRules.Squad) return;
        foreach (var w in Windows) w?.SelectSubject(MessengerController.Party);
    }

    /// <summary>FUN_141a23a70 (@0x141a23a70, uimessenger.cpp:3076): each window's SelectDefaultSubject (a super chat item changed).</summary>
    public void SelectDefaultSubjects()
    {
        foreach (var w in Windows.ToArray()) w?.SelectDefaultSubject();
    }

    /// <summary>UIMessenger::FUN_141a0f550 (@0x141a0f550, uimessenger.cpp:1254), a SaleChat event started or stopped: each window's
    /// target list is built again, with the new prices. Nothing without the local player (RebuildSubjectList :4521-4523): the sales
    /// also stop when the session ends.</summary>
    public void RebuildSubjectLists()
    {
        if (Model?.HasLocalPlayer != true) return;
        foreach (var w in Windows) if (w?.Host?.Entity != null) w.RebuildSubjectList();
    }

    /// <summary>
    /// UIMessengerBrowser::vfunc_43 (@0x141a21e90, uimessenger.cpp:2784), the reset of the UI positions: the windows are stacked upwards
    /// from the bottom left corner, 10 apart, above the HUD's bottom area (<see cref="StageMargins.BottomOfStage"/>). Past 50 below the
    /// top the next ones go 100 to the right, from the left again at 100 before the right edge; the client does not go back down then.
    /// Nothing is written to the windows' files here.
    /// </summary>
    public void RestackWindows(int stageW, int stageH, int bottomOfStage)
    {
        float x = 0, y = -bottomOfStage;
        int top = 50 - stageH, right = stageW - 100;
        foreach (var w in Windows)
        {
            if (w?.Host?.Entity == null) continue;
            y -= w.PlaceAtBottomLeft((int)x, (int)y) + 10;
            if (y >= top) continue;
            x += 100;
            if (x > right) x = 0;
        }
    }

    /// <summary>
    /// CSceneStateGame::OnMessengerBrowserStamp (@0x14173f0c0, scenestategame.cpp:6842-6855): all types shown again, the
    /// stamp's types hidden, then each window's subject list rebuilt.
    /// </summary>
    public void OnStamp(Ms2.Net.Packets.MessengerBrowserStamp stamp)
    {
        ShowAllTypes();
        foreach (var t in stamp.HiddenTypes) HideType(t);
        RestoreSubjects();
    }
    /// <summary>PanelSetting::s_nGlobal: the tabs use <see cref="GlobalScreen"/> (FUN_1414821b0).</summary>
    public bool Global;
    /// <summary>DAT_143adda48, the shared screen setting: its font size is the one the lines are made with.</summary>
    public readonly ScreenSetting GlobalScreen = new();
    /// <summary>The tables and the local player the lines are made with.</summary>
    public UiModel Model;

    public MessengerBrowser(UiModel model = null) { Model = model; }

    static readonly System.Reflection.FieldInfo[] HostFields = CallbackFields(typeof(MessengerBrowser)), HookFields = CallbackFields(typeof(UserCommands.Hooks));

    static System.Reflection.FieldInfo[] CallbackFields(Type type) =>
        type.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .Where(f => typeof(Delegate).IsAssignableFrom(f.FieldType)).ToArray();

    object host;

    /// <summary>The HUD that sets the callbacks from here on. The log outlives every HUD (a field move makes a new one), so what
    /// an earlier one still has here goes back first.</summary>
    public void BeginHost(object owner)
    {
        if (host != null) ReleaseHost(host);
        host = owner;
    }

    /// <summary>The HUD's end: each callback field, <see cref="CommandHooks"/>' as well, is again what a new log has. The lines, tabs
    /// and settings stay, and of the model what a line said before the next HUD is made with: the tables, the own name and the
    /// streamer labels (its functions are the HUD's). Nothing when a newer HUD has the log.</summary>
    public void ReleaseHost(object owner)
    {
        if (host == null || !ReferenceEquals(host, owner)) return;
        host = null;
        var plain = new MessengerBrowser();
        foreach (var f in HostFields) f.SetValue(this, f.GetValue(plain));
        foreach (var f in HookFields) f.SetValue(CommandHooks, f.GetValue(plain.CommandHooks));
        if (Model is not { } m) return;
        Model = new UiModel(m.Tables) { StreamerMode = m.StreamerMode, StreamerNames = m.StreamerNames, HasLocalPlayer = m.HasLocalPlayer };
        Model.Player.Name = m.Player.Name;
    }

    public IReadOnlyCollection<TalkLog> Logs => logs;
    public IReadOnlyList<TalkLog> Pending => pending;

    /// <summary>FUN_1414821b0 (:600): the shared screen setting while s_nGlobal is set, else the tab's.</summary>
    public ScreenSetting ScreenOf(PanelSetting panel) => Global ? GlobalScreen : panel.Screen;

    /// <summary>FUN_141a26e00 (:3732): the line joins the log and the pending lines; the oldest goes past 500.</summary>
    public void AddLog(string html, int kind) => AddLog(html, kind, null);

    void AddLog(string html, int kind, Func<bool, string> renderer)
    {
        var log = new TalkLog(html, kind, LocalNow());
        logs.AddLast(log);
        lineRenderers.AddLast(renderer);
        pending.Add(log);
        if (logs.Count > MaxLogs)
        {
            logs.RemoveFirst();
            lineRenderers.RemoveFirst();
        }
        LineAdded?.Invoke(html, kind);
    }

    /// <summary>A line joined the log: its html and its kind.</summary>
    public event Action<string, int> LineAdded;
    /// <summary>The lines of the log were written again (<see cref="RefreshStreamerMode"/>).</summary>
    public event Action LinesRewritten;

    /// <summary>Re-renders stored user chat lines for the current <see cref="StreamerMode"/> and <see cref="WebLinks"/> state and
    /// redraws open chat windows.</summary>
    public void RefreshStreamerMode()
    {
        bool sm = IsStreamerMode;
        var logNode = logs.First;
        var renderNode = lineRenderers.First;
        while (logNode != null && renderNode != null)
        {
            if (renderNode.Value is { } render)
                logNode.Value = logNode.Value with { Msg = render(sm) };
            logNode = logNode.Next;
            renderNode = renderNode.Next;
        }
        RedrawAll();
        LinesRewritten?.Invoke();
    }

    GameTables Tables => Model?.Tables ?? GameTables.Empty;

    /// <summary>Unk_MsgHistory (uimessenger.cpp): a sent line and the links the input held (m_keys).</summary>
    public readonly record struct HistoryEntry(string Text, IReadOnlyList<string> Links);

    /// <summary>The history FUN_141a25f70 (@0x141a25f70, :3555) keeps: at most this many lines (nMax).</summary>
    public const int MaxHistory = 10;
    readonly List<HistoryEntry> history = new();              // m_history
    int historyAt;                                            // m_itHistory as an index, history.Count = end()
    public IReadOnlyList<HistoryEntry> History => history;
    public int HistoryPosition => historyAt;

    /// <summary>
    /// FUN_141a25f70 (:3555), a sent line joins the history: none for an empty text; the same text as the last entry only
    /// takes the position back to the end; else the entry (text and a copy of the links) is added, the oldest goes past
    /// ten, and the position is the end.
    /// </summary>
    public void RecordHistory(string text, IReadOnlyList<string> links)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (history.Count > 0 && history[^1].Text == text) { historyAt = history.Count; return; }
        history.Add(new HistoryEntry(text, links.ToArray()));
        if (history.Count > MaxHistory) history.RemoveAt(0);
        historyAt = history.Count;
    }

    /// <summary>
    /// GetHistoryEntry (@0x141a261b0, :3575): none for an empty history. Up (bUp) moves the position back, none at the
    /// first entry; down moves it on, none at the end. Moving onto the end gives no entry but still counts as a move (the
    /// client leaves its out entry empty then, so the input is emptied).
    /// </summary>
    public bool GetHistoryEntry(bool up, out HistoryEntry entry)
    {
        entry = new HistoryEntry("", System.Array.Empty<string>());
        if (history.Count == 0) return false;
        if (up) { if (historyAt == 0) return false; historyAt--; }
        else { if (historyAt == history.Count) return false; historyAt++; }
        if (historyAt != history.Count) entry = history[historyAt];
        return true;
    }

    /// <summary>vfunc_91 (:2150), the window's focus out: the position goes back to the end.</summary>
    public void ResetHistoryPosition() => historyAt = history.Count;

    /// <summary>
    /// FUN_141a247c0 (:3247), the system lines (FUN_1412751b0, unit_141274d10_uihelpers.cpp:247): none for an empty text;
    /// the value words replaced (ReplaceValueWords: the local player's name; the gender words read no gender here), then
    /// FUN_14183f080(line, 0, font size) (texttohtml.cpp:401): s_html_chat_notice (0x676) with s_color21
    /// (chatTextSystemMessage) and the shared font size. The callers give a finished text, so for a later switch to streamer mode
    /// the names in it are found among the ones last drawn (<see cref="StreamerNames.DrawnIn"/>). A line made with the mode on
    /// keeps its labels. <paramref name="hidden"/>: the line streamer mode has in place of this one, when it is not only names.
    /// </summary>
    public void AddSystemLine(string text, int kind, string hidden)
    {
        if (string.IsNullOrEmpty(text)) return;
        bool now = IsStreamerMode;
        string self = Model?.HasLocalPlayer == true ? Model.Player.Name : null;
        if (hidden != null) { AddLog(Line(now ? hidden : text, now), kind, sm => Line(sm ? hidden : text, sm)); return; }
        string line = Line(text, now);
        // the own name's words are put in here, after the caller's names
        var names = now ? null : Model?.StreamerNames.DrawnIn(Tables.ReservedWords.ReplaceValueWords(text, self));
        AddLog(line, kind, names == null ? null : sm => Line(sm ? StreamerNames.Hide(text, names, (name, k) => k switch
        {
            StreamerNames.NameKind.Group => Model.StreamerNames.GroupLabel(name, true),
            StreamerNames.NameKind.Guild => Model.StreamerNames.GuildLabel(name, true),
            _ => ShownName(name, true),
        }) : text, sm));

        string Line(string t, bool sm) => ClientFormat.Format(Tables.Common("s_html_chat_notice"), Tables.ChatTextColors["chatTextSystemMessage"],
            (uint)GlobalScreen.FontSize, Tables.ReservedWords.ReplaceValueWords(t, self == null ? null : ShownName(self, sm)));
    }

    /// <summary>A system line whose names are all that streamer mode hides.</summary>
    public void AddSystemLine(string text, int kind) => AddSystemLine(text, kind, null);

    string ShownName(string name, bool enabled)
    {
        bool isSelf = Model?.HasLocalPlayer == true && name == Model.Player.Name;
        return Model != null ? Model.StreamerNames.Label(name, isSelf, enabled) : Ms2.Formats.Options.StreamerMode.PlayerName(name, isSelf, enabled);
    }

    /// <summary>
    /// UIMessengerBrowser::FUN_141a239e0 (uimessenger.cpp:3069) with FUN_141841fd0 (texttohtml.cpp:667): the line that offers
    /// to invite <paramref name="name"/> to the party. s_html_chat_invite_party carries the link 'event:inviteParty,name',
    /// s_html_chat_invite_party_message the name and that link, s_html_chat_system_notice the colour s_color16 and the font size.
    /// </summary>
    public void AddInvitePartyLine(string name)
    {
        string link = ClientFormat.Format(Tables.Common("s_html_chat_invite_party"), $"'event:inviteParty,{PlayerText.Attribute(name)}'");
        // the link keeps the name for the invite; streamer mode hides the drawn one
        string Line(bool sm)
        {
            string message = ClientFormat.Format(Tables.Common("s_html_chat_invite_party_message"), PlayerText.Escape(ShownName(name, sm)), link);
            return ClientFormat.Format(Tables.Common("s_html_chat_system_notice"), Tables.ChatColor(16), (uint)GlobalScreen.FontSize, message);
        }
        AddLog(Line(IsStreamerMode), TalkKind.PartyInvite, Line);
    }

    /// <summary>
    /// The line of a party that looks for a dungeon helper (FUN_141841c60 @0x141841c60, texttohtml.cpp:655) or for members
    /// (FUN_141a233d0 @0x141a233d0, uimessenger.cpp:3055-3065): the leader's user link, the room's link, the members of the room's
    /// most, for members also how many members and helpers are needed (in that order), and the join link; in
    /// s_html_chat_system_notice with the colour s_color25 and the font size, kind 0x1b.
    /// </summary>
    public void AddDungeonHelpLine(Ms2.Net.Packets.DungeonHelpMessage m, Ms2.Formats.World.DungeonRoomData room)
    {
        var need = m as Ms2.Net.Packets.DungeonHelpMember;
        string leader = PlayerText.Attribute(m.Leader);
        string user = $"'event:userSelect,{leader},{(ulong)m.AccountId},{(ulong)m.CharacterId}'";
        string join = ClientFormat.Format(Tables.Common("s_html_chat_join_party"),
            $"'event:{(need != null ? "joinPartyDungeonMember" : "joinPartyDungeonHelper")},{(uint)m.PartyId},{leader},{(uint)m.RoomId}'");
        string group = room.GroupType > 0 && room.GroupType < AchieveController.DungeonGroupKeys.Length       // TranslateEnumDungeonGroup
            ? Tables.Common("s_enum_dungeon_group_" + AchieveController.DungeonGroupKeys[room.GroupType]) ?? "" : "";
        string dungeon = ClientFormat.Format(Tables.Common("s_html_chat_dungeon_name"), $"'event:dungeonRoom,{(uint)m.RoomId}'", group,
            Tables.FieldEnteranceName(m.RoomId) ?? "");
        // the links keep the name; the data's strings draw no name, and one that does is hidden in streamer mode
        string Line(bool sm)
        {
            string shown = PlayerText.Escape(ShownName(m.Leader, sm));
            string body = need != null
                ? ClientFormat.Format(Tables.Common("s_html_chat_find_dungeon_member"),
                    ClientFormat.Format(Tables.Common("s_html_chat_user_dungeon_member"), user, shown), dungeon, m.Members, room.MaxUserCount,
                    need.NeedMember, need.NeedHelper, join)
                : ClientFormat.Format(Tables.Common("s_html_chat_find_dungeon_helper"),
                    ClientFormat.Format(Tables.Common("s_html_chat_user_dungeon_helper"), user, shown), dungeon, m.Members, room.MaxUserCount, join);
            return ClientFormat.Format(Tables.Common("s_html_chat_system_notice"), Tables.ChatColor(25), (uint)GlobalScreen.FontSize, body);
        }
        AddLog(Line(IsStreamerMode), TalkKind.DungeonHelp, Line);
    }

    /// <summary>
    /// OnItemDropNotice (scenestategame.cpp:8023): common string 0x342 of the dropper's name and the item's link
    /// (FUN_140d2e2b0, <see cref="ItemLink"/>), as a system line of kind 0x14 (FUN_1412751b0).
    /// </summary>
    public void AddItemDropNotice(string name, int itemId, int grade, long uid) =>
        AddSystemLine(ClientFormat.Format(Tables.Common(0x342), ShownName(name, IsStreamerMode), ItemLink(itemId, grade, uid)), TalkKind.SystemNotice);

    /// <summary>
    /// AppendMessageKillBoss (FUN_141a22ee0 @0x141a22ee0, uimessenger.cpp:2983): common string 0x898 of the killer's name and the
    /// npc's display name (FUN_1401aa6a0, <see cref="GameTables.NpcNameWithTitle"/>), as a system line of kind 0x14.
    /// </summary>
    public void AddBossKillNotice(string killer, int npcId) =>
        AddSystemLine(ClientFormat.Format(Tables.Common(BossKillNotice.MessageId), ShownName(killer, IsStreamerMode), Tables.NpcNameWithTitle(npcId)), TalkKind.SystemNotice);

    /// <summary>
    /// AppendMessageAssistBonus (FUN_141a22fc0 @0x141a22fc0, uimessenger.cpp:2994): common string 0xaf2 of the npc's display name,
    /// as a system line of kind 0x14.
    /// </summary>
    public void AddBossAssistNotice(int npcId) =>
        AddSystemLine(ClientFormat.Format(Tables.Common(BossAssistNotice.MessageId), Tables.NpcNameWithTitle(npcId)), TalkKind.SystemNotice);

    /// <summary>
    /// UIMessengerBrowser::vfunc_5 (@0x141a25e10, :3526), the item event dispatcher's new item (ItemInventory mode 7,
    /// CSceneStateGame::OnItemInventory, scenestategame.cpp:2836): nothing for a UGC item (type 0x16), else
    /// FUN_1412750f0(item, count, 0x2ba, 0x2b9) -> FUN_141a24890 (:3258): the item's html (FUN_141841b40,
    /// texttohtml.cpp:645: s_html_chat_linkable_title with '' as the link, the grade's colour, the shared font size and
    /// s_format_item of the name), in s_msg_take_item_count(_ugc_cube) with the count when it is over 1, else in
    /// s_msg_take_item(_ugc_cube) (the _ugc_cube strings for an install item), as a system line of kind 9. The debug
    /// mode's count suffix is left out.
    /// </summary>
    public void AddItemLine(Item item, uint count)
    {
        if (item?.Data == null || item.Data.IsUgcType) return;
        AddTakeItemLine(item, count);
    }

    /// <summary>FUN_1412750f0(item, count, 0x2ba, 0x2b9) itself, with no UGC-type skip: the blueprint result
    /// (UIItemBlueprintCreateDialog::OnItemEditComplete, uiitemblueprintcreatedialog.cpp:5319) calls it for its made item.</summary>
    public void AddTakeItemLine(Item item, uint count) => AddItemCountLine(item, count, 0x2ba, 0x2b9);

    /// <summary>FUN_1412750f0(item, count, 0x28b, 0x28a) at the end of RequestSellItem (@0x141425fc0, itemugcmesh.cpp:1106): the
    /// line of an item sold to a shop.</summary>
    public void AddSoldItemLine(Item item, uint count) => AddItemCountLine(item, count, 0x28b, 0x28a);

    /// <summary>FUN_141a24890 (uimessenger.cpp:3258): the caller's string for a count over 1 and the one for a single item; an
    /// install item always takes the _ugc_cube pair (700 / 699), so a sold one writes the line of a taken one, as the client does.</summary>
    void AddItemCountLine(Item item, uint count, int manyId, int oneId)
    {
        if (item?.Data == null) return;
        var t = Tables;
        string name = Model != null ? new ItemTooltip(Model, 0).Name(item) : t.ItemName(item.ItemId);
        string html = ClientFormat.Format(t.Common("s_html_chat_linkable_title"), "''", t.Items.TextColor(item.Rarity),
            (uint)GlobalScreen.FontSize, ClientFormat.Format(t.Common("s_format_item"), name));
        bool install = item.Data.IsInstallItem;
        string text = count > 1
            ? ClientFormat.Format(t.Common(install ? 700 : manyId), html, count)
            : ClientFormat.Format(t.Common(install ? 699 : oneId), html);
        AddSystemLine(text, TalkKind.Item);
    }

    /// <summary>
    /// UIMessengerBrowser::vfunc_17 (@0x141a25e60, uimessenger.cpp:3534), the item event dispatcher's vfunc_16: the furnishing
    /// storage's obtained notice (FurnishingStorage mode 5, CSceneStateGame::OnFurnishingStorage, scenestategame.cpp:2771-2785,
    /// furnishing given through the bag): FUN_1412750f0(item, count, 0x2ba, 0x2b9) with the packet's count, the same line as
    /// the bag's new item (<see cref="AddTakeItemLine"/>, no UGC-type skip).
    /// </summary>
    public void AddFurnishingLine(FurnishingStock.Stored stored, int count)
    {
        if (stored?.Item == null) return;
        AddTakeItemLine(InventoryController.ToItem(stored.Item, Tables.Items), (uint)count);
    }

    /// <summary>The browser as a listener of the furnishing storage's notice (<see cref="AddFurnishingLine"/>); returns the
    /// unsubscribe.</summary>
    public Action WatchFurnishing(FurnishingStock stock)
    {
        Action<FurnishingStock.Stored, int> on = AddFurnishingLine;
        stock.Notice += on;
        return () => stock.Notice -= on;
    }

    /// <summary>
    /// vfunc_15 (:3095), each frame: with pending lines, the windows redraw their tab when there are 10 or more or the
    /// shown and pending lines pass 600 (FUN_141a27bf0 :3891), else they append them (FlushPendingLogs :3904). The
    /// browser's own gates are UIDialog's m_68 (closed) and m_4c (the movie is loaded, as UIMessenger::vfunc_4 reads it): the
    /// browser is opened with the HUD and kept as long, so both pass for as long as the HUD runs, as here.
    /// </summary>
    public void Process()
    {
        if (pending.Count == 0) return;
        LogShownPending();
        if (pending.Count >= RedrawPending || shown + pending.Count > RedrawTotal) RedrawAll();
        else FlushPending();
    }

    /// <summary>FUN_141a27bf0 (:3891): every window redraws its tab; all lines are shown.</summary>
    void RedrawAll()
    {
        foreach (var w in Windows) w.ReselectCurrentTab();
        shown = logs.Count;
        pending.Clear();
    }

    /// <summary>FlushPendingLogs (:3904): every window appends each pending line its tab shows (in one appendHtml,
    /// <see cref="MessengerController.AppendLines"/>).</summary>
    void FlushPending()
    {
        foreach (var w in Windows) w.AppendLines(pending);
        shown += pending.Count;
        pending.Clear();
    }

    /// <summary>The end of UIMessenger::vfunc_97 (:2237): a window drew the whole log.</summary>
    internal void Drawn()
    {
        shown = logs.Count;
        pending.Clear();
    }

    /// <summary>FUN_141a23c20 (:3114): the whisper and talk targets and the last channel, the shown count, the log, the
    /// linked items, the pending lines, the reports and the input history (with its position) cleared, and the messenger state's
    /// window names (GetState()->Clear(), Unk_MdNames::Clear @0x141482b70: no current name and no focus names). The client's
    /// m_184 = 1 (the first-load flag of the windows made next, :3165) is not kept here: HudScene gives every window it builds
    /// the flag.</summary>
    public void Clear()
    {
        WhisperTarget = "";
        TalkTarget = "";
        LastChannel = 0;
        shown = 0;
        logs.Clear();
        linkedItems.Clear();
        pending.Clear();
        reports.Clear();
        history.Clear();
        historyAt = 0;
        names.Clear();
        currentName = "";
    }

    // ---- RecvOp 0x1e: the linked items ------------------------------------------------------------------------------

    /// <summary>m_linkedItems (+0x268, a CAtlMap of item uid to CItem): the items chat lines link.</summary>
    readonly Dictionary<long, Item> linkedItems = new();

    /// <summary>
    /// vfunc_85 (@0x141a22cd0, :2963): each item, made from its id and rarity with its uid and read body (see
    /// <see cref="Ms2.Net.Packets.ChatItemLinks"/>), set in the linked items by uid. Each also gets SetObjectId(g_upperTargetId) (the own object id), which only the item
    /// tooltip's set block reads (astooltip.cpp:961: FindPCById of it, else the local player for 0): both give the local player,
    /// so the port keeps no object id on an item (<see cref="ItemTooltip"/> falls back to the local player).
    /// </summary>
    public void OnItemLinks(Ms2.Net.Packets.ChatItemLinks links)
    {
        if (Model == null) return;
        foreach (var e in links.Items)
        {
            var item = InventoryController.ToItem(e, Model.Tables.Items);
            if (item == null) continue;
            item.Slot = -1;                                  // a made item: the ctor's slot; the body has none
            linkedItems[e.Uid] = item;
        }
    }

    /// <summary>FUN_141a263d0 (:3596): the linked item of the uid; null when there is none.</summary>
    public Item LinkedItem(long uid) => linkedItems.TryGetValue(uid, out var item) ? item : null;

    // ---- item links into the input (unit_140d2a7e0_chatlinkhelpers.cpp) ----------------------------------------------

    /// <summary>
    /// The held containers FUN_140d2e2b0 searches by uid: g_143ab2a90.FindItemByUid (the bag), then the local PC's
    /// FUN_141655b80, the pet inventory and MS2_STORE_TABLE; null when none holds it. Only the bag is wired here.
    /// </summary>
    public Func<long, Item> FindHeldItem = _ => null;

    /// <summary>ASTooltip::SetAchieveTooltip of a trophy and grade (<see cref="AchieveTexts.Tooltip"/>) for a trophy link's
    /// tooltip; null without the trophy's data, or while the trophy texts are not wired.</summary>
    public Func<int, int, AsTooltip> AchieveTooltip = (_, _) => null;

    /// <summary>FUN_140d2cfc0 (:578): an item's link (its id, rarity and uid) put in the input; nothing for null.</summary>
    public void LinkItem(Item item)
    {
        if (item == null) return;
        LinkItem(item.Data.Id, item.Rarity, item.Uid);
    }

    /// <summary>
    /// FUN_140d2d060 (:586): <see cref="ItemLink"/> put in the chat log's input (m_pLog, FUN_141a24fb0), then in the group
    /// messenger's (m_pMessenger, UIGroupMessengerBrowser::FUN_141953660, <see cref="GroupLink"/>).
    /// </summary>
    public void LinkItem(int id, int grade, long uid)
    {
        string link = ItemLink(id, grade, uid);
        AppendToInput(link);
        GroupLink?.Invoke(link);
    }

    /// <summary>FUN_140d2cca0 (chatlinkhelpers.cpp:540): a link text (a trophy's) put in the chat log's input (m_pLog,
    /// FUN_141a24fb0), then in the group messenger's (m_pMessenger, FUN_141953660, <see cref="GroupLink"/>).</summary>
    public void LinkText(string link)
    {
        AppendToInput(link);
        GroupLink?.Invoke(link);
    }

    /// <summary>The game state's m_pMessenger, UIGroupMessengerBrowser::FUN_141953660: the link in the current group
    /// window's input; null without the group messenger.</summary>
    public Action<string> GroupLink;

    /// <summary>
    /// FUN_140d2e2b0 (:716): the href 'event:itemTooltip,{uid},3,{uid},{id},{grade}' (CHATLINK_ITEM_UID; the uid and
    /// the id formatted unsigned), the grade's colour (CItemDataTable::GetTextColorString, itemdatatable.cpp:408:
    /// "#{0:x}" of GetTextColor) and the held item's name (CItem::FUN_140527b10, <see cref="ItemTooltip.Name"/>), else
    /// <see cref="GameTables.ItemDisplayName"/> (GetItemDisplayName @0x141425950, itemugcmesh.cpp:1014, with its pet-item form:
    /// common 0xcd5 / 0xcd6 of the pet's name).
    /// </summary>
    public string ItemLink(int id, int grade, long uid)
    {
        string href = "'event:itemTooltip," + ((ulong)uid).ToString(CultureInfo.InvariantCulture) + ",3,"
            + ((ulong)uid).ToString(CultureInfo.InvariantCulture) + "," + ((uint)id).ToString(CultureInfo.InvariantCulture) + ","
            + grade.ToString(CultureInfo.InvariantCulture) + "'";
        string color = "#" + Tables.Items.TextColor(grade).ToString("x", CultureInfo.InvariantCulture);
        var held = FindHeldItem?.Invoke(uid);
        string name = held != null && Model != null ? new ItemTooltip(Model, 0).Name(held) : Tables.ItemDisplayName(id);
        return LinkMarkup(href, color, name);
    }

    /// <summary>FUN_140d2cf00 (:568): <see cref="ItemRefLink"/> put in the chat log's input only (m_pLog, FUN_141a24fb0;
    /// unlike <see cref="LinkItem(int, int, long)"/> not in the group messenger's).</summary>
    public void LinkItemRef(long sn, Item item) => AppendToInput(ItemRefLink(sn, item));

    /// <summary>
    /// FUN_140d2e090 (:700): the link of an item that is not held, by its listing's number (the black market's): the href
    /// 'event:itemTooltip,{sn},6,{sn},0,0' (CHATLINK_ITEM_REF; the number formatted unsigned, no item id or grade), the
    /// item's rarity colour (GetTextColorString) and its name (CItem::FUN_140527b10, <see cref="ItemTooltip.Name"/>);
    /// "" for no item.
    /// </summary>
    public string ItemRefLink(long sn, Item item)
    {
        if (item == null) return "";
        string n = ((ulong)sn).ToString(CultureInfo.InvariantCulture);
        string href = "'event:itemTooltip," + n + ",6," + n + ",0,0'";
        string color = "#" + Tables.Items.TextColor(item.Rarity).ToString("x", CultureInfo.InvariantCulture);
        string name = Model != null ? new ItemTooltip(Model, 0).Name(item) : Tables.ItemName(item.ItemId);
        return LinkMarkup(href, color, name);
    }

    /// <summary>FUN_140d2ce40 (:559): <see cref="MeratProductLink"/> put in the chat log's input only (m_pLog, FUN_141a24fb0).</summary>
    public void LinkMeratProduct(Ms2.Net.Packets.MeratProduct product)
    {
        if (MeratProductLink(product) is { Length: > 0 } link) AppendToInput(link);
    }

    /// <summary>
    /// FUN_140d2dc70 (:679): the link of a merat market product: the href 'event:searchFromMeratmarket,{id},7,{id},{ugc},,{category},{item}'
    /// (CHATLINK_MERAT), the colour of its grade and its name in common 0xabe; "" for a product without a category.
    /// </summary>
    public string MeratProductLink(Ms2.Net.Packets.MeratProduct product)
    {
        if (product == null || Model == null) return "";
        bool ugc = product.Kind == 1;
        int category = ugc ? product.Ugc?.CategoryId ?? 0 : product.Premium?.CategoryId ?? 0;
        if (category == 0) return "";
        string id = (ugc ? product.Ugc.Uid : product.Premium.Id).ToString(CultureInfo.InvariantCulture);
        int item = ugc ? product.Ugc.ItemId : product.Premium.ItemId;
        int grade = ugc ? Tables.Items.Get(item)?.Rank ?? 0 : product.Premium.Grade;
        string name = ugc ? Shop.MeratMarketRows.ProductName(product, Model) : product.Premium.Name;
        string href = string.Create(CultureInfo.InvariantCulture, $"'event:searchFromMeratmarket,{id},7,{id},{(ugc ? 1 : 0)},,{category},{item}'");
        return LinkMarkup(href, "#" + Tables.Items.TextColor(grade).ToString("x", CultureInfo.InvariantCulture),
            Ms2.Quest.ClientFormat.Format(Tables.Common(0xabe) ?? "", name ?? ""));
    }

    /// <summary>FUN_140d2ef00 (:802): "&amp;" in the text escaped (EscapeAmpersand, :460), then
    /// &lt;a href={href}&gt;&lt;FONT color='{color}'&gt;[{text}]&lt;/FONT&gt;&lt;/a&gt;. The entities of an angle bracket stay: a name a player typed comes escaped (<see cref="PlayerText.Escape"/>).</summary>
    public static string LinkMarkup(string href, string color, string text) =>
        "<a href=" + href + "><FONT color='" + color + "'>["
        + (text ?? "").Replace("&", "&amp;").Replace("&amp;lt;", "&lt;").Replace("&amp;gt;", "&gt;") + "]</FONT></a>";

    /// <summary>
    /// FUN_141a24fb0 (uimessenger.cpp:3332): AppendToInput on each window whose name is GetState()->GetCurrentName()
    /// (<see cref="GetCurrentName"/>; a group window's focus makes another name the current one).
    /// </summary>
    public void AppendToInput(string link)
    {
        string current = GetCurrentName();
        foreach (var w in Windows.ToArray())
            if (w != null && w.Name == current) w.AppendToInput(link);
    }

    /// <summary>
    /// FUN_140d2a7e0 (chatlinkhelpers.cpp:180): the link is one of the list's: both without their A and FONT tags
    /// (RemoveHtmlTag; the link's &amp;apos;, &amp;lt;, &amp;gt; and &amp;nbsp; then read back) are the same text, and
    /// both link the same id (<see cref="LinkUid"/>), not 0.
    /// </summary>
    public static bool IsListedLink(string link, IReadOnlyList<string> links)
    {
        string plain = RemoveHtmlTag(RemoveHtmlTag(link, "A"), "FONT")
            .Replace("&apos;", "'").Replace("&lt;", "<").Replace("&gt;", ">").Replace("&nbsp;", " ");
        foreach (var other in links)
        {
            if (plain != RemoveHtmlTag(RemoveHtmlTag(other, "a"), "FONT")) continue;
            long id = LinkUid(link), otherId = LinkUid(other);
            if (id != 0 && id == otherId) return true;
        }
        return false;
    }

    /// <summary>
    /// ColorItemLinks (@0x141a25ad0, :3486): every "&lt;A HREF=" .. "/A&gt;" of the html (FindLinks) wrapped in
    /// FUN_14183e930's "&lt;FONT color='#%x'&gt;" of its linked item's grade colour (CItemDataTable::GetTextColor), white
    /// (0xffffff) when the uid links none; CStringW::Replace replaces every copy of the link, each time it is found.
    /// </summary>
    public string ColorItemLinks(string html)
    {
        foreach (var link in FindLinks(html, "<A HREF=", "/A>"))
        {
            uint color = LinkedItem(LinkUid(link)) is { } item ? Tables.Items.TextColor(item.Rarity) : 0xffffff;
            html = html.Replace(link, $"<FONT color='#{color:x}'>{link}</FONT>", StringComparison.Ordinal);
        }
        return html;
    }

    /// <summary>
    /// FindLinks (@0x140d2c080, unit_140d2a7e0_chatlinkhelpers.cpp:396): every text from a <paramref name="begin"/> through
    /// the next <paramref name="end"/>, in order; none for an empty text, begin or end.
    /// </summary>
    public static List<string> FindLinks(string text, string begin, string end)
    {
        var links = new List<string>();
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(begin) || string.IsNullOrEmpty(end)) return links;
        int pos = 0;
        while (true)
        {
            int first = text.IndexOf(begin, pos, StringComparison.Ordinal);
            if (first < 0) break;
            int last = text.IndexOf(end, first, StringComparison.Ordinal);
            if (last < 0) break;
            last += end.Length - 1;
            pos = last + 1;
            links.Add(text.Substring(first, last - first + 1));
        }
        return links;
    }

    /// <summary>
    /// FUN_140d2caf0 (chatlinkhelpers.cpp:521), a link's item uid: of each "&lt;" .. "&gt;" group (FUN_14028cf00,
    /// commonutil.cpp:544, which looks for the "&gt;" from the end of the last group, not from the "&lt;"), the second of its
    /// ","-separated numbers (FUN_140d2f020: CStringW::Tokenize, so empty parts are skipped; each _wtoi64) when it has more
    /// than two; else 0. For 'event:itemTooltip,{uid},..' that is the uid.
    /// </summary>
    public static long LinkUid(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        int pos = 0;
        while (true)
        {
            int open = text.IndexOf('<', pos);
            if (open == -1) break;
            int close = text.IndexOf('>', pos);
            if (close == -1) break;
            if (close >= open)
            {
                var ids = text.Substring(open, close - open + 1).Split(',', StringSplitOptions.RemoveEmptyEntries);
                if (ids.Length > 2) return NumberText.ParseInt64W(ids[1]);
            }
            pos = close + 1;
        }
        return 0;
    }

    // ---- sending: UIMessenger::SendChat (@0x141a10660, :4208) and FUN_141276f80 (unit_141274d10_uihelpers.cpp:913) ----

    /// <summary>m_1b0: the kind (FUN_141482f00) of the last line sent; with 4 or 0x1a, Return on an unfocused input starts
    /// a whisper to <see cref="WhisperTarget"/> or a talk to <see cref="TalkTarget"/> (FUN_141a11e30 :1532).</summary>
    public int LastChannel;
    /// <summary>m_strWhisperTarget, the last whisper's recipient.</summary>
    public string WhisperTarget = "";
    /// <summary>m_1a8, the last club line's club name.</summary>
    public string TalkTarget = "";

    /// <summary>FUN_140710590 of packet 0x11 (the game session's send); null = no session, nothing goes out.</summary>
    public Action<UserChatRequest> SendPacket;
    /// <summary>MyPC::IsInParty.</summary>
    public Func<bool> IsInParty = () => false;
    /// <summary>HandlePartyLink's world (the party manager, the dungeon table and the sends); null = the links do nothing.</summary>
    public PartyLinks PartyLinks;
    /// <summary>CGuildManager::IsInGuild (@0x1413b6160); <see cref="BindGuild"/> wires it to the guild book, false without one.</summary>
    public Func<bool> IsInGuild = () => false;
    /// <summary>CGuildManager::HasMemberPermission(name, permission) (@0x1404d06a0); <see cref="BindGuild"/> wires it, false without a guild book.</summary>
    public Func<string, int, bool> HasGuildPermission = (_, _) => false;
    /// <summary>
    /// Wires the guild chat gates (the guild line and the guild megaphone in FUN_141a11e30's send, uimessenger.cpp) to
    /// the guild book, the CGuildManager of the client; null resets them to "not in a guild".
    /// </summary>
    public void BindGuild(GuildBook guild)
    {
        IsInGuild = guild != null ? () => guild.InGuild : () => false;
        HasGuildPermission = guild != null ? guild.HasMemberPermission : (_, _) => false;
    }
    /// <summary>CClubClientManager::GetClubIdByName (@0x140b14fc0, uimessenger.cpp:4400); 0 = no such established club.</summary>
    public Func<string, long> ClubIdByName = _ => 0;
    /// <summary>CClubClientManager::GetClub(id) is not null (@0x140b14d80, uimessenger.cpp:4341).</summary>
    public Func<long, bool> HasClub = _ => false;

    /// <summary>
    /// Wires the club chat lookups to <see cref="ClubBook"/> (CClubClientManager::GetClubName in texttohtml.cpp:571,
    /// GetClub in uimessenger.cpp:4341, GetClubIdByName in uimessenger.cpp:4400); null resets them to empty/none.
    /// </summary>
    public void BindClubs(ClubBook clubs)
    {
        ClubName = clubs != null ? clubs.GetClubName : _ => "";
        ClubIdByName = clubs != null ? clubs.GetClubIdByName : _ => 0;
        HasClub = clubs != null ? clubs.HasClub : _ => false;
    }
    /// <summary>MyPC FUN_1416639e0 (pc.cpp:2324, m_n11f0): the local player's selected super chat item id, 0 for none; set by the
    /// SuperWorldChat packet (networkservice.cpp:1204) and the field entry (scenestategame.cpp:11157). The HUD wires it to the session.</summary>
    public Func<int> SuperChatItemId = () => 0;
    /// <summary>The function name of the local player's selected super chat item (MyPC FUN_1416639e0, then the item
    /// data's function.name); "" without one.</summary>
    public Func<string> SuperChatItemFunction = () => "";
    /// <summary>Whether the local player has a super chat item (MyPC FUN_1416639e0 -> Unk_Inventory::FUN_140a5e2e0 finds it
    /// in the bag); Tab skips the super row without one.</summary>
    public Func<bool> HasSuperChatItem = () => false;
    /// <summary>CGameRule's world / channel chat rates (m_2b0 / m_2d0 Get(0, 0), gamerule.cpp:757, :766) the SaleChat game events set
    /// (<see cref="GameRuleSales.WorldChatRate"/>); 0 = no event. The HUD wires them to the session.</summary>
    public Func<uint> WorldChatRate = () => 0, ChannelChatRate = () => 0;
    /// <summary>DAT_143ab2914, the local player's GM level (FUN_140930150, scenestategame.cpp:5854); 0 by default.</summary>
    public Func<int> GmLevel = () => 0;
    /// <summary>ExecuteEmotionCommand(text) (<see cref="ExecuteEmotionCommand"/>): an emotion's slash command ran; the HUD
    /// wires it to the local player's emotions, so without that none runs.</summary>
    public Func<string, bool> ExecuteEmotion = _ => false;

    /// <summary>
    /// UIMessenger::ExecuteEmotionCommand @0x141a148b0 (uimessenger.cpp:1986-2020), the first step of a typed line
    /// (FUN_141a10fd0, :4366): false without the local player (<paramref name="hasPlayer"/>) or with no valid emotion
    /// (CSkillSystem::GetValidEmotions, <paramref name="valid"/>). The line without its P/BR/TEXTFORMAT/FONT tags
    /// (FUN_140d2c650); from its first '/' (anywhere in the line) to the next space or the end, trimmed on the right, is
    /// the command. Each valid emotion in list order: no dynamic action row (CDynamicActionData::Find,
    /// <paramref name="reserved"/> null) ends the search with false; a reserved word equal to the command (CompareNoCase)
    /// uses the row's skill (MyPC::FUN_141525480(id, 0), <paramref name="use"/>) and returns true.
    /// </summary>
    public static bool ExecuteEmotionCommand(string text, bool hasPlayer, IReadOnlyList<Emotion> valid,
        Func<uint, IReadOnlyList<string>> reserved, Action<uint> use)
    {
        if (!hasPlayer || valid == null || valid.Count == 0) return false;
        string line = RemoveChatTags(text ?? "");
        int begin = line.IndexOf('/');
        if (begin < 0) return false;
        int end = line.IndexOf(' ', begin);
        if (end < 0) end = line.Length;
        string command = line.Substring(begin, Math.Min(end - begin + 1, line.Length - begin)).TrimEnd();
        for (int i = 0; i < valid.Count; i++)
        {
            uint id = (uint)valid[i].Id;
            var words = reserved(id);
            if (words == null) return false;
            for (int j = 0; j < words.Count; j++)
                if (string.Compare(words[j], command, StringComparison.OrdinalIgnoreCase) == 0) { use(id); return true; }
        }
        return false;
    }
    /// <summary>The account file's community block, whose first three switches (m_b0 / m_b1 / m_b2, displayChatComfirmSuper /
    /// World / Channel, default on; gameoptionstruct.cpp:1752-1756) make a super / world / channel line ask first
    /// (<see cref="MessengerController.AskBeforeSend"/>); null = none, so no box.</summary>
    public Func<Ms2.Formats.Options.GameOption.AccountCommunity> Community = () => null;
    /// <summary>CGameOption::SaveGameSettings, after a box's "do not ask again" turned a switch off.</summary>
    public Action SaveCommunity;
    /// <summary>FUN_140d73c60: shows a message box (the message box queue); null shows nothing, so the line is not held back.</summary>
    public Action<MessageBoxData> ShowBox;
    /// <summary>MyPC FUN_1416639e0, then g_143ab2a90.FUN_140a5e2e0: the bag's selected super chat item; null = the bag holds none.</summary>
    public Func<Ms2.Ui.Items.Item> SuperChatBagItem = () => null;
    /// <summary>CFeatureManager::IsRegionJP: the boxes' "do not ask again" check box is off there.</summary>
    public Func<bool> RegionJp = () => false;
    /// <summary>CUIService::OpenDialog(0x4f58), the super chat pick dialog (UISelectSuperWorldChatDialog); the HUD opens it, null does nothing.</summary>
    public Action OpenSuperChatDialog;
    /// <summary>CUIService::ToggleDialog(0x4e7a), the dynamic action dialog (uimessenger.cpp:4052-4055); null does nothing.</summary>
    public Action ToggleDynamicAction;
    /// <summary>The local player's CChatEmoticonCli (GetMyCharacter()->GetChatEmoticon()); null = none (the client's asserts return).</summary>
    public ChatEmoticons.ChatEmoticonState ChatEmoticons;
    /// <summary>WorldService::ResetIdleTimer.</summary>
    public Action ResetIdleTimer;
    /// <summary>The ban word checker (CommonString::GetChecker); null = none, as the client's null checks skip every filter.</summary>
    public Ms2.Formats.Text.BanTextChecker Checker;
    /// <summary>CDynamicBanWordManager, the running server's ban words: received lines only, a sent one passes only
    /// <see cref="FilterChatText"/>; null = none.</summary>
    public Func<DynamicBanWords> ServerBanWords;
    /// <summary>CContentShutdown::Get(0x3a), the content whose shutdown turns the URL filter off (FilterReservedWords, commonstringtable.cpp:1233).</summary>
    public Func<bool> UrlFilterShutdown = () => false;

    /// <summary>
    /// The line the client sends or shows: MaskBannedWords then FilterReservedWords of the checker (uimessenger.cpp:4214-4217 in
    /// SendChat, :2837-2841 in vfunc_84), both skipped from GM level 0x32. The same text instance without a checker or a hit.
    /// </summary>
    public string FilterChatText(string text)
    {
        if (Checker == null) return text;
        int gm = GmLevel();
        return Checker.FilterReservedWords(Checker.MaskBannedWords(text, gm), gm, UrlFilterShutdown());
    }

    /// <summary>FUN_141276e00 (:882)'s CBanTextChecker FUN_140225210 of a whisper target (the character name check, long form: 2 to
    /// 24 letters, every table but the UGC one); nonzero = refused, 0 without a checker.</summary>
    public int TargetCheck(string target) => Checker?.CheckCharacterName(target ?? "", out _, false) ?? 0;

    /// <summary>CBlockManager::FindBlockedAction(2), a chat penalty: its kind and, for other kinds than 2, the
    /// FUN_140a2fcd0 span line; null = none.</summary>
    public Func<(int Kind, string Remaining)?> ChatPenalty = () => null;
    /// <summary>The field data's HasLimitContent(0x100); false until the HUD wires the current field's.</summary>
    public Func<bool> FieldChatLimited = () => false;
    /// <summary>The own field's <see cref="Skills.SurvivalFieldRules.Kind"/> (a global session's Mushking Royale field), 0 for others.</summary>
    public Func<int> SurvivalField = () => 0;
    /// <summary>The own player is dead or watches another: on a survival field it can only whisper.</summary>
    public Func<bool> OutOfGame = () => false;
    /// <summary>The hooks of the slash command functions (<see cref="UserCommands.Execute"/>).</summary>
    public readonly UserCommands.Hooks CommandHooks = new();

    /// <summary>
    /// FUN_141276f80 (unit_141274d10_uihelpers.cpp:913), a CommandChat send. A whisper (kind 4) to the local player's own
    /// name (CompareNoCase, FUN_141276e00 result 10) gets the system line 0x430, a target the checker refuses 0x431; a chat
    /// penalty gets 0x433 (penalty kind 2) or 0x442 and the remaining time; under GM level 0x32 a field that limits chat
    /// gets s_field_limit_content_chat (all kind 0x14 lines, FUN_1412751b0); else packet 0x11 (FUN_1401fa700 writes the
    /// record) goes out. 1 = sent.
    /// </summary>
    public int SendUserChat(UserChatRequest chat)
    {
        var t = Tables;
        if (chat.Kind == 4)
        {
            int result = 0;
            if (Model?.HasLocalPlayer == true && string.Equals(chat.Target ?? "", Model.Player.Name ?? "", StringComparison.OrdinalIgnoreCase)) result = 10;
            else result = TargetCheck(chat.Target ?? "");
            if (result != 0)
            {
                AddSystemLine(t.Common(result == 10 ? 0x430 : 0x431), TalkKind.SystemNotice);
                return 0;
            }
        }
        if (ChatPenalty() is { } penalty)
        {
            if (penalty.Kind == 2) AddSystemLine(t.Common(0x433), TalkKind.SystemNotice);
            else
            {
                AddSystemLine(t.Common(0x442), TalkKind.SystemNotice);
                AddSystemLine(penalty.Remaining, TalkKind.SystemNotice);
            }
            return 0;
        }
        int survival = GmLevel() < UserCommands.GmCommandLevel ? SurvivalField() : 0;
        if (survival != 0)      // instead of the field data's flag (the global unit_141274d10_uihelpers.cpp:1102-1128)
        {
            if (Model?.HasLocalPlayer != true) return 0;
            if (!Skills.SurvivalFieldRules.ChatAllowed(survival, chat.Kind, OutOfGame()))
            {
                AddSystemLine(t.Common("s_field_limit_content_chat"), TalkKind.PartyNotice);
                return 0;
            }
        }
        else if (GmLevel() < UserCommands.GmCommandLevel && FieldChatLimited())
        {
            AddSystemLine(t.Common("s_field_limit_content_chat"), TalkKind.SystemNotice);
            return 0;
        }
        SendPacket?.Invoke(chat);
        return 1;
    }

    /// <summary>FUN_141275260 (unit_141274d10_uihelpers.cpp:267): the common string of the id, unless empty, through
    /// ShowSystemNotice(text, 1, 1).</summary>
    public void Notice(int id) => Notice(id, true);

    /// <summary>FUN_141275260(id, 1, log): the same with the chat log flag of the caller; the wedding refusals pass 0.</summary>
    void Notice(int id, bool log)
    {
        string text = Tables.Common(id);
        if (!string.IsNullOrEmpty(text)) ShowSystemNotice?.Invoke(text, 1, log);
    }

    /// <summary>The refusals of WeddingManager::CanStartWedding: FUN_141275260(id, 1, 0) (weddingmanager.cpp:1202-1225), the center
    /// notice without a chat log line.</summary>
    void WeddingNotice(int id) => Notice(id, false);

    internal bool IsFeatureEnabled(int id) => Feature(id);

    // ---- RecvOp 0x1d: UIMessengerBrowser::vfunc_84 (@0x141a22140, uimessenger.cpp:2829) -------------------------------

    /// <summary>ShowSystemNotice(text, type, bLog) (@0x1412751f0, unit_141274d10_uihelpers.cpp:255): UISystemText 0x4e41's
    /// ShowMessage(text, type, 0), and with bLog a system line of kind 0x14; nothing without the system text.</summary>
    public Action<string, int, bool> ShowSystemNotice;
    /// <summary>PlaySystemSound(name, "") (@0x141276180): the game's UI sound player (<see cref="UiSound.PlayName"/>); null plays nothing.</summary>
    public Action<string> SystemSound;
    /// <summary>The local player's character id (MyPC FUN_141656a80); 0 without one.</summary>
    public Func<long> LocalCharacterId = () => 0;
    /// <summary>BlindManager::IsBlocked(0, name) (<see cref="BlindList"/>); nobody until the game wires the account's list.</summary>
    public Func<string, bool> IsBlinded = _ => false;
    /// <summary>CBuddyManager FUN_140ae5240(name) / FUN_140ae51b0(character id), the buddy list's blocked entries
    /// (<see cref="BuddyBook.IsBlockedName"/>, <see cref="BuddyBook.IsBlocked"/>); nobody until the game wires the book.</summary>
    public Func<string, long, bool> IsBlockedBuddy = (_, _) => false;
    /// <summary>
    /// The whisper block option (CGameOption community settings m_b7, the account file's disableWhisperNotify): instead of
    /// showing a whisper the client sends CommandChat kind 6 to its sender (FUN_141276f80, uimessenger.cpp:2868-2875).
    /// </summary>
    public Func<bool> RefuseWhispers = () => false;
    /// <summary>UIWhisperNotifyDialog (0x4e5e) AddWhisper(character id, text, the line's string: the sender's profile picture
    /// key, which the dialog shows); null without the dialog.</summary>
    public Action<long, string, string> WhisperNotify;
    /// <summary>CUIService::FUN_141add1f0 = ShowLackMeratAsk (uiservice.cpp:1100), a type 0xd / 0xe line with string id 0x35 (the
    /// lack-merat box instead of a system line); null shows nothing.</summary>
    public Action FieldStringNotice;

    // ---- type 0xf: FUN_140d2ab10 (unit_140d2a7e0_chatlinkhelpers.cpp:227) ---------------------------------------------

    /// <summary>FUN_14053f8c0 (itemdata.cpp:1889): the item ids that stand for meso in an announcement.</summary>
    static bool IsMesoAnnounceId(uint id) => id is 0x55d4a81 or 0x55d4a82 or 0x55d4a83;
    /// <summary>FUN_14053f940 (itemdata.cpp:1918): the item ids that stand for merat in an announcement.</summary>
    static bool IsMeratAnnounceId(uint id) => id is 0x55d4a84 or 0x55d4a8b or 0x55d4a8f or 0x55d4a90;

    /// <summary>
    /// FUN_140d2ab10: a type 0xf line "source,uid,kind,args" (fields split by "," like CStringW::Tokenize) made the announcement
    /// its kind stands for; null when the line is unusable (fewer than 4 fields, a source other than 2 / 3, or a linked item that
    /// was never sent). Source 2 with a currency id (FUN_14053f8c0 / FUN_14053f940) keeps the line (kind 3: the open-box
    /// announcement of "name:item id:count" in meso or merat), source 2 otherwise and source 3 look the item up by uid
    /// (<see cref="LinkedItem"/>) and give <see cref="AnnouncementText"/>.
    /// </summary>
    public string Announce(string line)
    {
        var parts = ItemTooltip.SplitTokens(line ?? "", ',');
        if (parts.Count < 4) return null;
        int source = ItemTooltip.ParseInt(parts[0]);
        _ = ulong.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out ulong uid);
        int kind = ItemTooltip.ParseInt(parts[2]);
        string args = parts[3];
        if (Tables == null) return null;
        if (source == 2 && (IsMesoAnnounceId((uint)uid) || IsMeratAnnounceId((uint)uid)))
        {
            if (kind != 3) return line;
            var fields = ItemTooltip.SplitTokens(args, ':');
            if (fields.Count != 3) return line;
            string name = ShownName(fields[0], IsStreamerMode), item = Tables.ItemDisplayName(ItemTooltip.ParseInt(fields[1]));
            string count = NumberText.Group(ItemTooltip.ParseInt(fields[2]).ToString());          // FUN_140763e10
            return ClientFormat.Format(Tables.Common(IsMesoAnnounceId((uint)uid) ? "s_msg_item_open_item_announce_to_world_meso" : "s_msg_item_open_item_announce_to_world_merat"), name, item, count);
        }
        if (source is not (2 or 3) || LinkedItem((long)uid) is not { } linked) return null;
        return AnnouncementText(args, linked, kind);
    }

    /// <summary>
    /// FUN_140d2b190 (:285): the announcement text of a linked item by what it came from. Kind 1 s_..0x960 of the args and the
    /// item's link; 2 "name:filter" in 0x962 with the item's max stat lines (<see cref="ItemTooltip.MaxStatLines"/>); 3 and 6
    /// "name:item id" in s_msg_item_open_item_announce_to_world / s_msg_item_identified_item_announce_to_world; 4 0xc42; 5
    /// s_item_merge_chat_maxoption with the merge option's first line; another kind "". A kind 2 / 3 / 6 whose fields do not fit
    /// gives "".
    /// </summary>
    public string AnnouncementText(string args, Item item, int kind)
    {
        var tip = new ItemTooltip(Model, 0);
        string link = LinkMarkup("'event:itemTooltip," + ((ulong)item.Uid).ToString(CultureInfo.InvariantCulture) + ",3,"
            + ((ulong)item.Uid).ToString(CultureInfo.InvariantCulture) + "," + ((uint)item.ItemId).ToString(CultureInfo.InvariantCulture) + ","
            + item.Rarity.ToString(CultureInfo.InvariantCulture) + "'",
            "#" + Tables.Items.TextColor(item.Rarity).ToString("x", CultureInfo.InvariantCulture), tip.Name(item));       // FUN_140d2e6f0
        var t = Tables;
        switch (kind)
        {
            case 1: return ClientFormat.Format(t.Common(0x960), ShownName(args, IsStreamerMode), link);
            case 2:
            {
                var fields = ItemTooltip.SplitTokens(args, ':');
                string first = fields.Count > 0 ? ShownName(fields[0], IsStreamerMode) : "", second = fields.Count > 1 ? fields[1] : "";
                return ClientFormat.Format(t.Common(0x962), first, link, tip.MaxStatLines(item, second));
            }
            case 3 or 6:
            {
                var fields = ItemTooltip.SplitTokens(args, ':');
                if (fields.Count != 2) return "";
                return ClientFormat.Format(t.Common(kind == 3 ? "s_msg_item_open_item_announce_to_world" : "s_msg_item_identified_item_announce_to_world"),
                    ShownName(fields[0], IsStreamerMode), t.ItemDisplayName(ItemTooltip.ParseInt(fields[1])), link);
            }
            case 4: return ClientFormat.Format(t.Common(0xc42), ShownName(args, IsStreamerMode), link);
            case 5: return ClientFormat.Format(t.Common("s_item_merge_chat_maxoption"), ShownName(args, IsStreamerMode), link, tip.MergeOptionFirstLine(item));
        }
        return "";
    }
    /// <summary>CUserCommandCli::ExecuteInternal(text), a type 10 line (<see cref="UserCommands.ExecuteInternal"/>).</summary>
    public Action<string> UserCommand;
    /// <summary>ShowChatBalloon(name, text, type), the speech balloon over the speaker (<see cref="ChatSpeakerBalloon.Show"/>).</summary>
    public Action<string, string, int> ChatBalloon;
    /// <summary>Deliberate addition for accessibility text-to-speech: raised after a non-blocked user chat line is added
    /// to the log in <see cref="OnUserChat"/> (uimessenger.cpp:2829), with (chat type, sender name, filtered text).</summary>
    public event Action<int, string, string> UserChatReceived;
    /// <summary>Another player wrote the local player's name (chat type, sender name); whatever <see cref="NameMark"/> is.
    /// A whisper does not raise it: it has an alert of its own.</summary>
    public event Action<int, string> NameCalled;
    /// <summary>CFeatureManager::IsFeatureEnabled; the model's when null.</summary>
    public Func<int, bool> FeatureEnabled;
    /// <summary>CClubClientManager::GetClubName for type 0x14 lines (see <see cref="ChatHtml.Context.ClubName"/>).</summary>
    public Func<long, string> ClubName = _ => "";
    /// <summary>FUN_14083bdc0(CMsTime(t), true, "/", ":") for a type 0x19 line's wedding time (see <see cref="ChatHtml.Context.DateText"/>).</summary>
    public Func<long, string> DateText = unix => MailTexts.DateString(unix, 0);
    /// <summary>Streamer mode: masks sender names and hides whisper / guild / club chat text.</summary>
    public Func<bool> StreamerMode;
    public bool IsStreamerMode => StreamerMode?.Invoke() ?? Model?.IsStreamerMode ?? false;

    /// <summary>The wedding feature vfunc_84 tests before a type 0x19 line.</summary>
    public const int WeddingFeature = 0x104;
    /// <summary>The system sounds of a whisper and a guild megaphone line (uimessenger.cpp s_strWhisperSound,
    /// s_strGuildMegaphoneSound).</summary>
    public const string WhisperSound = "system_notice_whisper", GuildMegaphoneSound = "System_GuildMegaphone";

    bool Feature(int id) => FeatureEnabled?.Invoke(id) ?? Model?.IsFeatureEnabled(id) ?? false;

    /// <summary>
    /// vfunc_84 (:2829). The text (the reader's: a common string id's GetStringCommon, else the packet's) loses its P, BR,
    /// TEXTFORMAT and FONT tags (FUN_140d2c650 / <see cref="RemoveHtmlTag"/>), then masked (<see cref="FilterChatText"/>). An empty text or a blinded name ends it; then by type: 5 the common string 0x4d as the text and as a system
    /// notice; 6 FormatStringId(0x8cd, name) as a notice; 3 a whisper (the block reply, else each window's
    /// <see cref="MessengerController.WhisperFrom"/>, the notify dialog and the whisper sound); 0x11 and 0x1a the text as a
    /// logged notice; 0xd / 0xe the same, or FUN_141add1f0 for string id 0x35; 0xf only when the announcement is usable;
    /// 0x10 / 0x19 for the local player's own line FormatStringId(0xac7 / 0xaca, the item's name) as a logged notice.
    /// Type 10 is a user command and ends it. Other than a whisper sent (4), a blocked name or character ends it. The item
    /// links are coloured (<see cref="ColorItemLinks"/>, :2939). The balloon, then for 0x12 s_guild_chat_mega_phone as a guild
    /// megaphone notice with its sound. The html is the wedding line for 0x19 (read only with feature 0x104, else the line
    /// is dropped; <see cref="ChatHtml.WeddingLine"/>, FUN_141841180) or <see cref="ChatHtml.Line"/> at the shared
    /// font size, and goes into the log (FUN_141a26e00) and the report log (<see cref="ReportLine"/>) by its kind
    /// (<see cref="ChatHtml.Kind"/>). <paramref name="readWedding"/> reads the packet's WeddingChatHall.
    /// </summary>
    public void OnUserChat(ChatMessage m, Func<WeddingChatHall> readWedding = null)
    {
        var t = Tables;
        string name = m.Name ?? "";
        string text = m.Common ? t.Common(m.CommonId) ?? "" : m.Text ?? "";
        int type = m.Type;
        long charId = m.CharacterId;
        text = RemoveChatTags(text);
        // MaskBannedWords + FilterReservedWords (uimessenger.cpp:2837-2841), then the server's own words
        // (CDynamicBanWordManager::FilterText, :2842-2851): a line one of them hides ends here
        text = FilterChatText(text);
        if (ServerBanWords?.Invoke() is { } serverWords && (text = serverWords.Filter(text)) == null) return;
        // another player's line is shown as typed, except for client-built item links / emoticons (PlayerText.Chat)
        // and party/chaos DPS meter notices on party chat (type 7: UIPartyDPSDialog / UIChaosDPSDialog onNotice,
        // uipartydialog.cpp:1342-1368, uichaosdpsdialog.cpp:238-264), whose template <b> tags render bold as in retail
        // UIMessengerBrowser::vfunc_84 (uimessenger.cpp:2837,2957).
        if (!m.Common && PlayerText.IsPlayerChatType(type) && !(type == 7 && PlayerText.IsDpsNotice(text, t)))
            text = PlayerText.Chat(text);
        if (text.Length == 0) return;
        if (IsBlinded(name)) return;
        switch (type)
        {
            case 5:
                text = t.Common(0x4d) ?? "";
                if (text.Length > 0) ShowSystemNotice?.Invoke(text, 1, false);        // FUN_141275260(0x4d, 1, 0)
                break;
            case 6:
            {
                string target = Ms2.Formats.Options.StreamerMode.PlayerName(name, false, IsStreamerMode);
                text = ClientFormat.Format(t.Common(0x8cd), PlayerText.Escape(target));
                ShowSystemNotice?.Invoke(text, 1, false);
                break;
            }
            case 3:
                if (RefuseWhispers()) { SendUserChat(new UserChatRequest(6, "", name, 0)); return; }
                string whisperText = Ms2.Formats.Options.StreamerMode.WhisperNotifyText(text, IsStreamerMode);
                foreach (var w in Windows) w?.WhisperFrom(whisperText, m.WhisperWindow ?? "");
                WhisperNotify?.Invoke(charId, whisperText, m.WhisperWindow ?? "");
                SystemSound?.Invoke(WhisperSound);
                break;
            case 0x11 or 0x1a:
                ShowSystemNotice?.Invoke(text, 1, true);
                break;
            case 0xd or 0xe:
                if (m.CommonId == 0x35) FieldStringNotice?.Invoke();
                else ShowSystemNotice?.Invoke(text, 1, true);
                break;
            case 0xf:
                if (Announce(text) is not { } line) return;
                text = line;
                break;
            case 0x10 or 0x19:
                if (Model?.HasLocalPlayer == true && LocalCharacterId() == charId)
                    ShowSystemNotice?.Invoke(ClientFormat.Format(t.Common(type == 0x10 ? 0xac7 : 0xaca), t.ItemName(m.ItemId)), 1, true);
                break;
        }
        if (type == 10) { UserCommand?.Invoke(text); return; }
        if (type != 4 && IsBlockedBuddy(name, charId)) return;
        text = ColorItemLinks(text);
        ChatBalloon?.Invoke(name, text, type);
        bool sm = IsStreamerMode;
        if (type == 0x12)
        {
            string megaName = PlayerText.Escape(Ms2.Formats.Options.StreamerMode.ChatSender(name, Model?.HasLocalPlayer == true && Model.Player.Name == name, sm));
            string megaText = Ms2.Formats.Options.StreamerMode.ChatText(type, text, sm);
            ShowSystemNotice?.Invoke(ClientFormat.Format(t.Common("s_guild_chat_mega_phone"), megaName, megaText), SystemTextController.GuildMegaphone, false);
            SystemSound?.Invoke(GuildMegaphoneSound);
        }
        string localName = Model?.HasLocalPlayer == true ? Model.Player.Name : null;
        WeddingChatHall wed = null;
        if (type == 0x19)
        {
            if (!Feature(WeddingFeature)) return;
            // FUN_1407a5960 reads the hall block, FUN_141841180 makes the line (uimessenger.cpp:2950-2953)
            // (no reader: no block to read, an empty line as before)
            wed = readWedding?.Invoke();
        }
        string RenderLine(bool streamer) => RenderMarked(streamer, NameMark);
        string RenderMarked(bool streamer, int nameMark)
        {
            var c = new ChatHtml.Context
            {
                Tables = t, LocalName = localName, FeatureEnabled = Feature, ClubName = ClubName, DateText = DateText, StreamerMode = streamer,
                WebLinks = WebLinks, NameMark = nameMark,
            };
            uint fontSize = (uint)GlobalScreen.FontSize;      // now: a line drawn again after SetFontSize keeps the new size
            if (type == 0x19) return wed != null ? ChatHtml.WeddingLine(c, m, wed, text, fontSize) : "";
            return ChatHtml.Line(c, m, text, fontSize);
        }
        string html = RenderLine(sm);
        int kind = ChatHtml.Kind(type);
        AddLog(html, kind, RenderLine);
        bool called = !m.Common && ChatNameMark.Applies(type) && ChatNameMark.Names(text, localName);
        // a report carries what was said, whatever the screen shows
        ReportLine(name, sm || (called && NameMark != ChatNameMark.Off) ? RenderMarked(false, ChatNameMark.Off) : html, kind);
        // Do not echo the local player's own chat lines (e.g. echoed party chat) back to accessibility TTS listeners
        bool isOwn = (charId != 0 && LocalCharacterId() == charId)
            || (!string.IsNullOrEmpty(localName) && string.Equals(name, localName, StringComparison.Ordinal));
        if (!isOwn) UserChatReceived?.Invoke(type, name, text);
        if (!isOwn && called && type != 3) NameCalled?.Invoke(type, name);
    }

    /// <summary>FUN_140d2c650 (unit_140d2a7e0_chatlinkhelpers.cpp:468): the P, BR, TEXTFORMAT and FONT tags removed.</summary>
    public static string RemoveChatTags(string text)
    {
        foreach (var tag in new[] { "P", "BR", "TEXTFORMAT", "FONT" }) text = RemoveHtmlTag(text, tag);
        return text;
    }

    /// <summary>
    /// RemoveHtmlTag (@0x140d2c730, :478), case-blind: up to 20 times the first "&lt;tag" up to its "&gt;" and then the first
    /// "&lt;/tag&gt;" are removed; an open tag without its "&gt;" or its close clears the text, and so does an open tag
    /// (matched case-sensitively, as the client's last Find on the text) left after 20.
    /// </summary>
    public static string RemoveHtmlTag(string text, string tag)
    {
        string lowerTag = Lower(tag), open = "<" + lowerTag, end = "</" + lowerTag + ">";
        var sb = new System.Text.StringBuilder(text);
        var lower = new System.Text.StringBuilder(Lower(text));
        for (int n = 0; n < 20; n++)
        {
            int begin = lower.ToString().IndexOf(open, StringComparison.Ordinal);
            if (begin < 0) return sb.ToString();
            int close = lower.ToString().IndexOf('>', begin);
            if (close < 0 || close <= begin) return "";
            lower.Remove(begin, close - begin + 1);
            sb.Remove(begin, close - begin + 1);
            begin = lower.ToString().IndexOf(end, StringComparison.Ordinal);
            if (begin < 0) return "";
            lower.Remove(begin, end.Length);
            sb.Remove(begin, end.Length);
        }
        string s = sb.ToString();
        return s.IndexOf(open, StringComparison.Ordinal) >= 0 ? "" : s;
    }

    /// <summary>CStringW::MakeLower, one character for one (the indexes stay the text's).</summary>
    static string Lower(string s) => string.Create(s.Length, s, (span, src) => { for (int i = 0; i < src.Length; i++) span[i] = char.ToLowerInvariant(src[i]); });

    /// <summary>A report line: the speaker and the line's html (MessengerData::ReportLog).</summary>
    public readonly record struct ReportLog(string Name, string Text);

    readonly List<(long Time, string Line)> timedLogs = new();    // m_timedLogs, a multimap by server time
    readonly LinkedList<ReportLog> reports = new();               // m_reports
    /// <summary>GetServerTime for the report lines.</summary>
    public Func<long> ServerTime = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    /// <summary>UIMessenger::vfunc_45 "menu" (@0x141a0a900, uimessenger.cpp:4674-4698): x, y, account, character, name,
    /// formatted report history; opens UIPopUpMenu (0x4e39) with menu type 4.</summary>
    public Action<float, float, long, long, string, string> OpenUserMenu;
    /// <summary>UIMessenger::vfunc_45 "joinUGCEvent" (@0x141a0a900, uimessenger.cpp:4771-4790): (accountId, characterId, rules);
    /// checks FUN_1418fd330 and opens the UGC OX move-home confirmation (FUN_140dff3a0).</summary>
    public Action<long, long, Ms2.Net.Packets.UgcOxRules> JoinUgcEvent;
    /// <summary>UIMessenger::vfunc_45 "moveToHome" (@0x141a0a900, uimessenger.cpp:4699-4713): (name, accountId, characterId);
    /// FUN_1418fd330 then FUN_1418fde20 kind 4 (the home visit confirm box; its yes is OnReportConfirm -> FUN_1418fd740).</summary>
    public Action<string, long, long> MoveToHome;
    /// <summary>The wedding manager (TSingleton&lt;WeddingManager&gt;): CanStartWedding's own wedding id. Null = none (SendWeddingInvitation stops).</summary>
    public WeddingManagerState Wedding;
    /// <summary>The facts CanStartWedding reads (the local pc, its field, its state), the same snapshot as the home visit gate.</summary>
    public Func<HomeVisitState> WeddingFacts;
    /// <summary>WeddingManager::SendInvitation (@0x141b86750, weddingmanager.cpp:386): the wedding hall enter request of this id.</summary>
    public Action<ulong> EnterWeddingHall;

    /// <summary>
    /// SendWeddingInvitation (@0x1418fdfd0, uicommon.cpp:650-663): feature 0x104 on, a local pc, the wedding manager,
    /// <see cref="WeddingManagerState.CanStartWedding"/> (its refusal notices go through the center notice without a chat line), then
    /// <see cref="EnterWeddingHall"/>.
    /// </summary>
    public void SendWeddingInvitation(long key)
    {
        if (!Feature(WeddingFeature)) return;
        var facts = WeddingFacts?.Invoke();
        if (facts is not { HasLocalPlayer: true } f || Wedding == null) return;
        if (!Wedding.CanStartWedding(key, f, WeddingNotice)) return;
        EnterWeddingHall?.Invoke((ulong)key);
    }

    /// <summary>The wedding hall link's check before its confirm box: the same gates as <see cref="SendWeddingInvitation"/> without the send.</summary>
    internal bool CanStartWedding(long key)
    {
        var facts = WeddingFacts?.Invoke();
        return facts is { HasLocalPlayer: true } f && Wedding != null && Wedding.CanStartWedding(key, f, WeddingNotice);
    }
    /// <summary>UIMessenger::vfunc_45 "billDialog" (uimessenger.cpp:4714-4720) -> FUN_141a16bb0 (:2338): the product id; the
    /// cash shop dialog's OpenBillDialog("OnUserBillDialog", {id}, false).</summary>
    public Action<int> OpenCashBill;
    /// <summary>UIMessenger::vfunc_45 "searchFromMeratmarket" (uimessenger.cpp:4721-4730): (key, exact, text, value) ->
    /// UIMeratMarketDialog::SearchByKey (@0x14130f9e0).</summary>
    public Action<string, bool, string, int> SearchMeratMarket;
    /// <summary>UIMessenger::vfunc_45 "itemSelect,HongBao,id" (uimessenger.cpp:4731-4750): SendOp::ItemBillboard mode 1 with
    /// the envelope id.</summary>
    public Action<Ms2.Net.Packets.ItemBillboardRequest> SendEnvelopeOpen;

    public IReadOnlyList<(long Time, string Line)> TimedLogs => timedLogs;
    public IReadOnlyCollection<ReportLog> Reports => reports;

    /// <summary>
    /// UIMessengerBrowser::FUN_141a254c0 (@0x141a254c0, uimessenger.cpp:3405-3423): walks m_timedLogs backward from the last
    /// entry before <paramref name="since"/> (lower_bound reverse), stripping tags and appending "[%2d:%2d:%2d] %s\n" until the
    /// next line would push length past 2000 characters.
    /// </summary>
    public string FormatReportHistory(long since)
    {
        int upper = 0;
        while (upper < timedLogs.Count && timedLogs[upper].Time < since) upper++;
        var sb = new System.Text.StringBuilder();
        for (int i = upper - 1; i >= 0; i--)
        {
            var (t, raw) = timedLogs[i];
            string stripped = Ms2.Formats.World.ReservedWords.StripTags(raw ?? "");
            if (sb.Length + stripped.Length > 2000) break;
            var dt = Ms2.Net.MsTime.LocalTm(t);   // CMsTime: the server's zone, not the PC's (uimessenger.cpp:3412-3415)
            sb.AppendFormat(CultureInfo.InvariantCulture, "[{0,2}:{1,2}:{2,2}] {3}\n", dt.Hour, dt.Minute, dt.Second, stripped);
        }
        return sb.ToString();
    }

    /// <summary>
    /// FUN_141a271b0 (:3772): a user line of kind 1, 2, 3, 0x18, 4, 0x15, 0x16, 0x17 or 0x1a ([Normal], [Party], [Guild],
    /// [GuildMegaphone], [Whisper], [World], [Channel], [Super], [Club]) is kept as "tag[name] html" by the server time
    /// (the earliest dropped past 51) and as a report line (the oldest dropped past 500); false for other kinds.
    /// </summary>
    public bool ReportLine(string name, string html, int kind)
    {
        string tag = kind switch
        {
            1 => "[Normal]", 2 => "[Party]", 3 => "[Guild]", 0x18 => "[GuildMegaphone]", 4 => "[Whisper]", 0x15 => "[World]",
            0x16 => "[Channel]", 0x17 => "[Super]", 0x1a => "[Club]", _ => null,
        };
        if (tag == null) return false;
        if (timedLogs.Count > 0x32) timedLogs.RemoveAt(0);
        long now = ServerTime();
        int at = timedLogs.FindLastIndex(e => e.Time <= now) + 1;   // multimap::insert: after the equal keys
        timedLogs.Insert(at, (now, $"{tag}[{name}] {html}"));
        reports.AddLast(new ReportLog(name, html));
        if (reports.Count > MaxLogs) reports.RemoveFirst();
        return true;
    }

    // Unk_MdNames (messengerdata.cpp:746), the messenger state's window names: the focused ones, the last at the tail
    readonly LinkedList<string> names = new();               // m_names
    string currentName = "";                                  // m_strCurrent

    /// <summary>Unk_MdNames::FUN_141482c80 (messengerdata.cpp:802), a window's focus-in (UIMessenger::vfunc_90,
    /// uimessenger.cpp:2141): the name moves to the tail and is the current one; an empty name is ignored.</summary>
    public void MakeCurrent(string name)
    {
        if (string.IsNullOrEmpty(name)) return;
        RemoveName(name);
        names.AddLast(name);
        currentName = name;
    }

    /// <summary>Unk_MdNames::GetCurrentName (@0x1414829e0, messengerdata.cpp:754): with no current name the next one is
    /// taken first (<see cref="SelectNextName"/>).</summary>
    public string GetCurrentName()
    {
        if (currentName.Length == 0) SelectNextName();
        return currentName;
    }

    /// <summary>Unk_MdNames::SelectNextName (@0x141482bb0, messengerdata.cpp:788): with no names the chat log's first
    /// window's (GetFirstWindowName), else the tail name, which leaves the list.</summary>
    void SelectNextName()
    {
        if (names.Count == 0) currentName = Windows.Count > 0 ? Windows[0].Name : "";
        else { currentName = names.Last.Value; names.RemoveLast(); }
    }

    /// <summary>Unk_MdNames::RemoveName (messengerdata.cpp:813).</summary>
    public void RemoveName(string name)
    {
        while (names.Remove(name)) { }
        if (currentName == name) currentName = "";
    }

    /// <summary>Unk_MdNames::GetValidName (messengerdata.cpp:764) with the browser there: the first name from the head
    /// that is a window's (FUN_141a23d70, uimessenger.cpp:3137), else the first window's (GetFirstWindowName, :3454).</summary>
    public string ValidName()
    {
        foreach (var n in names)
            if (Windows.Any(w => w.Name == n)) return n;
        return Windows.Count > 0 ? Windows[0].Name : "";
    }

    /// <summary>A whisper is about to be written, for what lies over the chat.</summary>
    public Action<string> WhisperBegins = static _ => { };

    /// <summary>FUN_141a252a0 (uimessenger.cpp:3378), a whisper in the valid window: each window of that name begins a
    /// whisper to <paramref name="target"/> (UIMessenger::FUN_141a14bb0).</summary>
    public void Whisper(string target)
    {
        WhisperBegins(target);
        string valid = ValidName();
        foreach (var w in Windows.ToArray())
            if (w.Name == valid) w.WhisperTo(target);
    }

    /// <summary>The chat font size range. Original client clamped to 12..18 (UIMessenger::ReplaceFontSize @0x141a0ead0,
    /// uimessenger.cpp:1143; UIMessengerBrowser::FUN_141a27ad0, uimessenger.cpp:3873; m_sliderFontsize in
    /// uitalkpanelsettingdialog); intentionally extended to 24 for readability on high-resolution displays.</summary>
    public const int MinFontSize = 12, ClientMaxFontSize = 18, MaxFontSize = 24;

    static readonly Regex FontSizes = new("size='(1[2-9]|2[0-4])'", RegexOptions.CultureInvariant);

    // ---- the windows: lookup, new names, closing an empty one, a window for detached tabs

    /// <summary>FUN_141a23d70 (:3137): a window of this name is open.</summary>
    public bool HasWindow(string name) => Windows.Any(w => w.Name == name);

    /// <summary>FindMessengerByName (@0x141a184c0, :2529): the UI entity of that name as a chat window (the entities the
    /// chat windows are, <see cref="Windows"/>); null for none.</summary>
    public MessengerController FindMessengerByName(string name) => Windows.FirstOrDefault(w => w.Name == name);

    /// <summary>FUN_141a26cd0 (@0x141a26cd0, :3717): the first "messengerdialog&lt;i&gt;.xml", i below 100, no window has
    /// ("MessengerDialog" lowered by FUN_140841420, as the default windows' names); "" when all are taken.</summary>
    public string NewWindowName()
    {
        for (int i = 0; i < 100; i++)
        {
            string name = "messengerdialog" + i.ToString(CultureInfo.InvariantCulture) + ".xml";
            if (!HasWindow(name)) return name;
        }
        return "";
    }

    /// <summary>FUN_141a25410 (@0x141a25410, :3389): no window has a tab of that name other than <paramref name="except"/>
    /// (UIMessenger::vfunc_86 each).</summary>
    public bool TabNameFree(MessengerController.TalkTab except, string name) => Windows.All(w => w.HasNoTabNamed(except, name));

    /// <summary>A window this browser made (CreateWindowWithTabs) that its host is to show; the default windows are the host's own.</summary>
    public event Action<MessengerController> WindowCreated;
    /// <summary>A window CloseEmptyWindow took away (vfunc_84 and RemoveEntity): its host frees its movie.</summary>
    public event Action<MessengerController> WindowClosed;

    /// <summary>
    /// CloseEmptyWindow (@0x141a245d0, :3227): the window of that name, when it has no tab left, leaves the focus names
    /// (Unk_MdNames::RemoveName), closes (vfunc_84) and leaves m_windows and the entity manager.
    /// </summary>
    public void CloseEmptyWindow(string name)
    {
        for (int i = 0; i < Windows.Count; i++)
        {
            var w = Windows[i];
            if (w.Name != name || w.Tabs.Count != 0) continue;
            RemoveName(w.Name);
            w.DeleteFile();                                   // vfunc_84: the window's file goes
            Windows.RemoveAt(i);
            WindowClosed?.Invoke(w);
            return;
        }
    }

    /// <summary>
    /// CreateWindowWithTabs (@0x141a24160, :3176): a &lt;MessengerDialog&gt; document with width, height, offsetX, offsetY,
    /// alignType 5, additive 0, targetSelectedIndex and a &lt;Tab&gt; per tab (TalkTab::FUN_141482880), loaded as a new
    /// window (not a first load) under the next free name (<see cref="NewWindowName"/>), shown and kept.
    /// </summary>
    public MessengerController CreateWindowWithTabs(IReadOnlyList<MessengerController.TalkTab> tabs, int x, int y, int width, int height, int target)
    {
        var root = new XElement("MessengerDialog",
            new XAttribute("width", width), new XAttribute("height", height),
            new XAttribute("offsetX", x), new XAttribute("offsetY", y),
            new XAttribute("alignType", 5), new XAttribute("additive", 0), new XAttribute("targetSelectedIndex", target));
        Func<int, bool> feature = Model != null ? Model.IsFeatureEnabled : _ => false;
        foreach (var tab in tabs)
            if (tab != null) tab.Write(PanelSetting.Child(root, "Tab"), this, feature);
        var window = new MessengerController(new XDocument(root), NewWindowName(), false, this);
        WindowCreated?.Invoke(window);
        return window;
    }

    /// <summary>The messenger state's m_nNewTabMode and m_pNewTabWindow, read by the tab name dialog (0x4e62): 1 = a new tab
    /// (the tab menu), 2 = rename the additive one just made.</summary>
    public int NewTabMode;
    public MessengerController NewTabWindow;
    /// <summary>CUIService::IsDialogClosed(0x4e62), the tab settings dialog (<see cref="TalkPanelSettingController"/>); the
    /// HUD answers it, closed when nothing does.</summary>
    public Func<bool> IsNewTabDialogClosed = () => true;
    /// <summary>CUIService::OpenDialog(0x4e62), the tab settings dialog; the HUD opens it.</summary>
    public Action OpenNewTabDialog;

    /// <summary>The messenger state's FUN_141482e50: the new tab mode and window cleared (the tab settings dialog's close).</summary>
    public void ResetNewTab()
    {
        NewTabMode = 0;
        NewTabWindow = null;
    }

    /// <summary>SetFontSize (@0x141a25130, :3343): every logged line's size='12' .. size='24' becomes the size
    /// (FUN_141a27ad0 :3873; extended from 12..18 to 12..24), then every window redraws its tab (FUN_141a27bf0).</summary>
    public void SetFontSize(uint size)
    {
        for (var n = logs.First; n != null; n = n.Next) n.Value = n.Value with { Msg = ReplaceFontSize(size, n.Value.Msg) };
        RedrawAll();
    }

    /// <summary>SetBackgroundAlpha (@0x141a25160, :3350): each window's backgroundAlpha (UIMessenger::SetBackgroundAlpha :1156).</summary>
    public void SetBackgroundAlpha(uint alpha)
    {
        foreach (var w in Windows) w?.SetBackgroundAlpha(alpha);
    }

    /// <summary>FUN_141a25210 (@0x141a25210, :3367): each window takes the mouse or not (vfunc_85); the tab settings dialog
    /// turns them off while it is open.</summary>
    public void SetWindowsActive(bool active)
    {
        foreach (var w in Windows) w?.SetMouseActive(active);
    }

    /// <summary>
    /// FUN_141a27570 (@0x141a27570, :3809) and LoadWindows (@0x141a26a00, :3689): the character folder's
    /// messengerdialog&lt;i&gt;.xml, i below 100, each checked: a file without a MessengerDialog or without a Tab, a tab that
    /// does not read (no tabName) or a tab name already seen (in any file) makes all of them invalid, and then all 100 files
    /// are deleted. The saved windows load only when they are valid and one of their tabs is additive; else the default
    /// windows load (LoadDefaultWindows). A file that does not load is skipped. Each loaded file is given with its name.
    /// </summary>
    public static List<(XDocument Doc, string Name)> SavedWindows(ICharacterFolder folder)
    {
        var loaded = new List<(XDocument Doc, string Name)>();
        if (folder == null) return loaded;
        bool valid = true, any = false;
        var names = new HashSet<string>();
        for (int i = 0; i < 100 && valid; i++)
        {
            string file = "messengerdialog" + i.ToString(CultureInfo.InvariantCulture) + ".xml";
            var doc = LoadXml(folder.Read(file));
            if (doc == null) continue;
            var dialog = doc.Root?.Name.LocalName == "MessengerDialog" ? doc.Root : null;
            var tabs = dialog?.Elements("Tab").ToList();
            if (tabs == null || tabs.Count == 0) { valid = false; break; }
            foreach (var t in tabs)
            {
                string name = (string)t.Attribute("tabName") ?? "";
                if (name.Length == 0 || !names.Add(name)) { valid = false; break; }   // TalkTab::FUN_1414827c0 fails on no name
                if (int.TryParse((string)t.Attribute("additive"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var additive) && additive != 0)
                    any = true;
            }
            loaded.Add((doc, file));
        }
        if (!valid)
        {
            for (int i = 0; i < 100; i++) folder.Delete("messengerdialog" + i.ToString(CultureInfo.InvariantCulture) + ".xml");
            loaded.Clear();
        }
        else if (!any) loaded.Clear();
        return loaded;
    }

    /// <summary>TiXmlDocument::LoadFile: null when there is no file or it does not parse.</summary>
    static XDocument LoadXml(string text)
    {
        if (text == null) return null;
        try { return XDocument.Parse(text); } catch (System.Xml.XmlException) { return null; }
    }
    /// <summary>CUIService::ToggleDialog(0x4f80), the chat emoticon dialog (the HUD's ChatEmoticonDialogController); null does nothing.</summary>
    public Action ToggleEmoticonDialog;
    /// <summary>
    /// The checks of SendEmoticon / SetEmoticonFavorite: the emoticon is in CChatEmoticonTable and the local character's
    /// CChatEmoticonCli IsEmoticonUsable; the HUD wires it to the own <see cref="ChatEmoticons"/>, so without that none
    /// is usable.
    /// </summary>
    public Func<int, bool> IsEmoticonUsable = _ => false;
    /// <summary>The ChatSticker sends (SendOp 0xB7, FUN_140710590).</summary>
    public Action<Ms2.Net.Packets.ChatStickerRequest> SendSticker;

    /// <summary>UIMessenger::ReplaceFontSize (:1143): each size='12' .. size='24' becomes the given size (extended from 12..18).</summary>
    public static string ReplaceFontSize(uint size, string html) =>
        FontSizes.Replace(html, ChatHtml.SingleQuoteSizeAttr(size));
}
