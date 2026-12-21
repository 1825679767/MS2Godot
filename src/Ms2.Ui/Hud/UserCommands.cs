using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// CUserCommandCli (ms2/client/ms2/usercommandcli.cpp), the slash commands of the chat input: Table/chatCommand.xml's rows
/// (<see cref="Load"/>) give each alias (string table 0x38, stringchatcommand.xml) its chat type and function, and the
/// registered functions (RegisterChat @0x141362e60, RegisterDebug @0x141363160; RegisterInternalCommands @0x141364f70 the server's, <see cref="ExecuteInternal"/>)
/// run a command (<see cref="Execute"/>). The ctor (@0x141361c50) loads, then registers. The maps are CAtlMap with
/// CStringElementTraitsI, so the names are case-blind; the help order is a CRBMap by stringOrder.
/// RegisterChat's functions are ported (<see cref="RegisterChatFunctions"/>, Help <see cref="ShowHelp"/>); of RegisterDebug's
/// only PopupText and ResetOpendUgcTerms. The debug ones whose body starts with the GM level test (return 0 under 50) return 0 below it.
/// STILL-OPEN: RegisterDebug's other bodies (the developer tools: cameras, guide and npc debug, reloads, packet delays,
/// home and UGC map admin) are not ported; <see cref="Hooks.Unported"/> runs them (by default it does nothing and returns
/// 1, as most of them do; some return 0 for wrong arguments or a missing actor, which then lets the line go out as chat).
/// </summary>
public sealed class UserCommands
{
    /// <summary>TUserCommandInfo: the string id, chat type (27 when missing), function, first alias and help suffix.</summary>
    public sealed class Info
    {
        public int StringId, ChatType = NoChatType;
        public string Function = "", FirstAlias = "", Suffix = "", Names = "";
    }

    /// <summary>The chat type of a line that is not a chat command (ChatType's "not found", FUN_141a11c60's 0x1b).</summary>
    public const int NoChatType = 27;
    /// <summary>The chat types the help leaves out of the tooltip (Tooltip @0x141362480): the functions (21) and the
    /// commands sent as chat text (10).</summary>
    public const int FunctionType = 21, CommandType = 10;
    /// <summary>The GM level (DAT_143ab2914) from which Help shows nothing and under which the gated debug functions return 0.</summary>
    public const int GmCommandLevel = 0x32;

    readonly Dictionary<string, Info> aliases = new(StringComparer.OrdinalIgnoreCase);      // aliases
    readonly SortedDictionary<int, Info> ordered = new();                                   // ordered
    readonly Dictionary<string, Func<string, Hooks, int>> commands = new(StringComparer.OrdinalIgnoreCase);   // commands

    /// <summary>The common string of a key (FUN_14028dfa0's GetStringCommonByKey).</summary>
    public Func<string, string> Common = _ => null;

    /// <summary>What a command reads and writes outside the table (the table is shared by every window, as the
    /// client's singleton).</summary>
    public sealed class Hooks
    {
        /// <summary>DAT_143ab2914, the GM level the server sets (FUN_140930150, scenestategame.cpp:5854); 0 for a player.</summary>
        public Func<int> GmLevel = () => 0;
        /// <summary>FUN_1412751b0(text, kind): a system line of the chat log; null without the log.</summary>
        public Action<string, int> ChatLine;
        /// <summary>A registered function whose body is not ported, by its registered name and argument text; returns its
        /// result. STILL-OPEN: RegisterDebug's developer tools, so 1.</summary>
        public Func<string, string, int> Unported = (_, _) => 1;
        /// <summary>g_143ab2a90.SetAutoEquipEnabled (<see cref="AutoEquip.SetAutoEquipEnabled"/>), the internal command
        /// AutoInstallEquipMent's; null without the inventory.</summary>
        public Action<bool> SetAutoEquipEnabled;
        /// <summary>UICommunityPopup (0x4f5c) FUN_140bea390(text, url), PopupText's (ShowPopupText @0x14136d300,
        /// usercommandcli.cpp:2099); null without the popup.</summary>
        public Action<string, string> ShowPopupText;
        /// <summary>ResetOpenedUgcTerms' resets: UIMeratMarketDialog (FUN_140bd2c00) ResetUgcTermsAgreed (@0x141310fe0) and
        /// UIGameMenuDialog (FUN_14136f330) ResetUgcTermsAgreed (@0x14193dd70, m_bFlag258 = false), each when it exists; null
        /// without either.</summary>
        public Action ResetUgcTerms;
        /// <summary>The tester command <see cref="DebugInfo"/> (not a client function): copies the bug-report text; null without the host.</summary>
        public Action CopyDebugInfo;
        /// <summary>FindWebBrowser(0x4e6a)->Navigate(url, true), SearchMaview's; null without the browser.</summary>
        public Action<string> Navigate;
        /// <summary>UIUpperHudDialog (0x4ebe) SetNotice(text), SetEventBoardText's (@0x141366c60, usercommandcli.cpp:1139); null without the dialog.</summary>
        public Action<string> SetNotice;
        /// <summary>UIUpperHudDialog (0x4ebe) SetNoticeSpeed(speed), SetEventBoardTextSpeed's (@0x141366c00, :1138); null without the dialog.</summary>
        public Action<float> SetNoticeSpeed;
        /// <summary>CGuildManager FUN_1413b71c0 (<see cref="GuildBook.Invite"/>), InviteGuild's; null without the guild manager.</summary>
        public Action<string> GuildInvite;
        /// <summary>ConfirmLeaveGuild's ShowMessageBox(BlockFormat(0x3e0), 1, the guild dialog 0x4e4f, "leaveGuild"): a type 1 box whose
        /// button 0 leaves the guild (UIGuildDialog's answer, SendGuildMode7); null without the dialog.</summary>
        public Action ConfirmLeaveGuild;
        /// <summary>WorldService::GetLocalPlayer() != null.</summary>
        public Func<bool> HasPlayer = () => false;
        /// <summary>The local PC's GetHideAndSeekInfo()->FUN_14050a6a0(), its hide-and-seek side (0 none, 1 or 2); 0 without the info.</summary>
        public Func<int> HideAndSeekSide = () => 0;
        /// <summary>CPartyManager::IsLocalPlayerLeader.</summary>
        public Func<bool> IsPartyLeader = () => false;
        /// <summary>PlaySystemSound(name, "").</summary>
        public Action<string> PlaySound;
        /// <summary>ShowSystemNotice(text, 1, 1).</summary>
        public Action<string> SystemNotice;
        /// <summary>FUN_140710590: the packet goes out; null offline.</summary>
        public Action<Ms2.Net.Wire.IOutPacket> Send;
        /// <summary>FUN_141276f80 with a CommandChat of kind 0 (SendCommand @0x141361e60's send); null without the chat.</summary>
        public Action<string> SendChat;
        /// <summary>FUN_14092f660 (DAT_1439f4a7c == 0): the server announced no channel.</summary>
        public Func<bool> NoServerChannel = () => true;
        /// <summary>GetCurrentChannel (@0x14092f640).</summary>
        public Func<int> CurrentChannel = () => 0;
        /// <summary>The scene is the game's (CStateService::GetCurrentSceneId() == 0x620000c) and FindServerListDialog(0x4ef0) found
        /// the dialog: its GetChannelCount (@0x141ad0f80, the channels of the chosen server); null when either is not so.</summary>
        public Func<int?> ChannelCount = () => null;
    }

    static readonly Hooks NoHooks = new();

    /// <summary>The functions whose body starts `if(DAT_143ab2914&lt;50) return 0;` (SendAttendance, RequestSaleMarket,
    /// ToggleStat, PlayVoiceSound, PlayBgm, ShowBgmState, ShowSmartRecommend, SetWeather, SetMaxFps) and ShowServerTime,
    /// which tests 50 at region 0 (51 at region 2).</summary>
    static readonly HashSet<string> GmGated = new(StringComparer.OrdinalIgnoreCase)
    {
        "\uCD9C\uC11D" /* attendance */, "SaleMarket", "Stat", "ShowServerTime", "PlayVoiceSound", "PlayBgm", "ShowBgmState", "\uC2A4\uB9C8\uD2B8\uCD94\uCC9C" /* smart recommend */, "Weather", "MaxFPS",
    };

    /// <summary>RegisterChat (:770) and RegisterDebug (:784) in their order.</summary>
    public static readonly string[] Registered =
    {
        "SearchMaview", "GuildInvite", "GuildLeave", "PartyInvite", "PartyLeave", "PartyVoteReady", "HomeInvite", "Help",
        "SuperWorldChat", "MovePrevChannel", "MoveNextChannel",
        "\uCD9C\uC11D" /* attendance */, "\uCE74\uBA54\uB77C" /* camera */, "LocalCamera", "TargetCamera", "UiDev", "SaleMarket", "Stat", "GuideDebug", "GuideShowState",
        "GuideChangeState", "GuideResetClear", "GuideTestCondition", "GuideTestFunction", "GuideClearAll", "ShowServerTime",
        "PlayVoiceSound", "PlayBgm", "ShowBgmState", "ReloadString", "ReloadGuideString", "\uC2A4\uB9C8\uD2B8\uCD94\uCC9C" /* smart recommend */, "showcodename",
        "showupperversiontext", "CacheKeepTime", "RemoveNif", "RemoveTexture", "Weather", "MaxFPS", "AddDevEffect",
        "RemoveDevEffect", "SetHomePwd", "CommendHome", "GoIntoHome", "HomeNotice", "ExportUGCMap", "GoIntoDesignHome",
        "OpenVIP", "optimize", "SamplingFrame", "SetNPS", "SetForceGMId", "FindNpcGameOID", "NpcDebugMode", "NpcDebugModeByID",
        "NetStreamURL", "CutScene", "HideUI", "HideMe", "PhysXItem", "ShowNode", "CountUI", "ClubCmd", "TakeInteriorGift",
        "TakeInteriorGradeGift", "SetUGCMapBackground", "SetEventBoardTextSpeed", "SetEventBoardText", "SetUGCMapBalance",
        "AddUGCMapPriv", "RemoveUGCMapPriv", "SellMyHome", "EnableFeature", "EnableSkipFrame", "FaceEmotion", "ReloadScript",
        "SetClientItemTransferType", "PacketSendDelay", "PacketRecvDelay", "DungeonVoiceChatEnter", "DungeonVoiceChatLeave",
        "DungeonVoiceChatShowUi", "TraceQuest", "CompleteQuest", "CompleteEpicChapter", "CompleteEpicQuest",
        "SetEpicChapterStatus", "SetEpicQuestStatus", "PopupText", "DPSLog", "UseGamePad", "ClientLogLevel", "savekey",
        "combinekey", "m", "\uB9F5" /* map */, "RecordFishing", "ReportFishing", "effect_afterimage", "TestDisconnect", "EnableFog",
        "EnableEffectLimit", "GetDamageMovieCount", "SkillNotFind", "ResetOpendUgcTerms", "FishingCastingBarMode",
        "LearnAllAbility", "ShowKey", "SendPacket", "SetPosition", "ChatLog", "NoWaitRoomExit", "DamageUseOld", "DamageTestLoop",
        "SetDisableClonePC", "ShowMyPCNodes", "SkipLoadingUGCCube",
    };

    /// <summary>RegisterInternalCommands (@0x141364f70, usercommandcli.cpp:893) in its order: the commands the server sends as a
    /// type 10 chat line (<see cref="ExecuteInternal"/>).</summary>
    public static readonly string[] RegisteredInternal =
    {
        "IgnoreSkillCoolTime", "HandleRandomRegionSpawn", "CrashDump", "DumpPath", "SetPCBang", "Contract", "title", "SetQuestSeed",
        "AutoInstallEquipMent", "ReloadSkill", "DisableDirectoryWatching",
    };

    /// <summary>The internal command AutoInstallEquipMent's name.</summary>
    public const string AutoInstallEquipment = "AutoInstallEquipMent";

    /// <summary>
    /// ExecuteInternal (@0x1413621e0, usercommandcli.cpp:684), a type 10 line (UIMessenger, uimessenger.cpp:2929): the first
    /// word (Tokenize " ") looked up in the internal commands (CStringElementTraitsI: case-blind), the rest (Mid at the
    /// token's end) its arguments (ItemFunctionArgs split at " "); an unknown name does nothing. Of the functions only
    /// SetAutoInstallEquipment (@0x14136d9c0, :2178) is ported: SetAutoEquipEnabled(FUN_1408d20b0(0, 0)), the first argument's
    /// _wtoi above 0 (0 without one). STILL-OPEN: the others run <see cref="Hooks.Unported"/>.
    /// </summary>
    public static void ExecuteInternal(string command, Hooks hooks = null)
    {
        hooks ??= NoHooks;
        int start = 0;
        string name = Tokenize(command ?? "", " ", ref start);
        string arguments = Mid(command ?? "", start);
        string found = Array.Find(RegisteredInternal, n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
        if (found == null) return;
        if (found == AutoInstallEquipment)
        {
            var words = arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            hooks.SetAutoEquipEnabled?.Invoke(words.Length > 0 && Ms2.Formats.Options.GraphicOptionPage.Wtoi(words[0]) > 0);
            return;
        }
        hooks.Unported(found, arguments);
    }

    /// <summary>No table (declared after the static tables its ctor reads).</summary>
    public static readonly UserCommands Empty = new();

    public UserCommands() { Register(); }

    /// <summary>The ctor (@0x141361c50) over the client's data: <see cref="Load"/>, then the registered functions.</summary>
    public UserCommands(PackSet packs, IReadOnlyDictionary<string, string> names, Func<string, string> common) : this()
    {
        Common = common ?? Common;
        if (packs == null || !packs.Exists("Xml", "table/chatcommand.xml")) return;
        Load(GameStrings.Parse(packs.Read("Xml", "table/chatcommand.xml")), e => FeatureElements.IsAvailable(packs, e), names);
    }

    /// <summary>The registered name of ShowPopupText (Register(L"PopupText"), usercommandcli.cpp:862).</summary>
    public const string PopupText = "PopupText";

    /// <summary>The registered name of ResetOpenedUgcTerms (Register(L"ResetOpendUgcTerms"), usercommandcli.cpp:878).</summary>
    public const string ResetOpendUgcTerms = "ResetOpendUgcTerms";

    /// <summary>ResetOpenedUgcTerms (@0x14136c550, usercommandcli.cpp:1949): the merat market's and the game menu's agreed UGC
    /// terms are reset (<see cref="Hooks.ResetUgcTerms"/>), then the system line "reset 'OpenedUgcTerms'." (FUN_1412751b0
    /// kind 20). No GM test; 1.</summary>
    static int ResetOpenedUgcTerms(Hooks hooks)
    {
        hooks.ResetUgcTerms?.Invoke();
        hooks.ChatLine?.Invoke("reset 'OpenedUgcTerms'.", TalkKind.SystemNotice);
        return 1;
    }

    /// <summary>The tester command "/debuginfo" (not in the client's list): puts the bug-report text on the clipboard. 1 with or without the host.</summary>
    public const string DebugInfo = "DebugInfo";

    /// <summary>
    /// ShowPopupText (@0x14136d300, usercommandcli.cpp:2099): the community popup shows argument 0 (FUN_1408d21c0, "" when
    /// missing) with argument 1 as its address; the arguments split at " " (ItemFunctionArgs, :678; empty parts dropped).
    /// 1 with or without the popup.
    /// </summary>
    static int ShowPopupText(string arguments, Hooks hooks)
    {
        var words = (arguments ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        hooks.ShowPopupText?.Invoke(words.Length > 0 ? words[0] : "", words.Length > 1 ? words[1] : "");
        return 1;
    }

    /// <summary>The ItemFunctionArgs words (FUN_14025a680 at " ", empty parts dropped).</summary>
    static string[] Words(string arguments) => (arguments ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>FUN_1408d21c0(0, L""): argument 0, or "" without one.</summary>
    static string Arg0(string arguments) { var w = Words(arguments); return w.Length > 0 ? w[0] : ""; }

    /// <summary>The functions RegisterChat (@0x141362e60, usercommandcli.cpp:770-781) registers besides Help, by name; null for
    /// any other name.</summary>
    Func<string, Hooks, int> RegisterChatFunction(string name) => name switch
    {
        "SearchMaview" => SearchMaview,
        // SetNoticeSpeed (@0x141366c00): SetNoticeSpeed(FUN_1408d2280(0, 0)), argument 0 as a float (_wtof), 0 without one
        "SetEventBoardTextSpeed" => static (args, h) =>
        {
            var w = Words(args);
            h.SetNoticeSpeed?.Invoke(w.Length > 0 ? (float)Ms2.Formats.Text.ArgumentFormat.Atof(w[0]) : 0f);
            return 1;
        },
        // SetEventBoardText (@0x141366c60): SetNotice(args.GetText()), the whole argument text
        "SetEventBoardText" => static (args, h) => { h.SetNotice?.Invoke(args ?? ""); return 1; },
        "GuildInvite" => static (args, h) => { h.GuildInvite?.Invoke(Arg0(args)); return 1; },     // InviteGuild @0x14136c7f0
        "GuildLeave" => static (_, h) => { h.ConfirmLeaveGuild?.Invoke(); return 1; },             // ConfirmLeaveGuild @0x14136c880
        "PartyInvite" => InviteToPartyByName,
        "PartyLeave" => LeaveParty,
        "PartyVoteReady" => StartPartyReadyCheck,
        "HomeInvite" => InviteHome,
        "SuperWorldChat" => SendSuperWorldChat,
        "MovePrevChannel" => MovePrevChannel,
        "MoveNextChannel" => MoveNextChannel,
        _ => null,
    };

    /// <summary>SearchMaview (@0x14136c6f0, usercommandcli.cpp:1974): "maview:/Main/Search?tk=" and the whole argument text
    /// (GetText) to the web browser 0x4e6a; 0 without it, else 1.</summary>
    static int SearchMaview(string arguments, Hooks h)
    {
        if (h.Navigate == null) return 0;
        h.Navigate("maview:/Main/Search?tk=" + (arguments ?? ""));
        return 1;
    }

    /// <summary>The party commands' guard (:1998-2000, :2009-2011): no local player, or a hide-and-seek side, ends them with 1.</summary>
    static bool PartyBlocked(Hooks h) => !h.HasPlayer() || h.HideAndSeekSide() != 0;

    /// <summary>InviteToPartyByName (@0x14136c940, :1996): with exactly one argument CPartyManager::SendPartyMode1 (partymanager.cpp:761):
    /// a non-empty name goes out as Party u8 1 and the sound PC_InviteSuccess (DAT_143ae2ca8) plays. 1.</summary>
    static int InviteToPartyByName(string arguments, Hooks h)
    {
        if (PartyBlocked(h)) return 1;
        var words = Words(arguments);
        if (words.Length != 1) return 1;
        h.Send?.Invoke(new Ms2.Net.Packets.PartyInviteRequest(words[0]));
        h.PlaySound?.Invoke("PC_InviteSuccess");
        return 1;
    }

    /// <summary>LeaveParty (@0x14136ca90, :2007): SendPartyMode3 (Party u8 3). 1.</summary>
    static int LeaveParty(string _, Hooks h)
    {
        if (PartyBlocked(h)) return 1;
        h.Send?.Invoke(new Ms2.Net.Packets.PartyLeaveRequest());
        return 1;
    }

    /// <summary>StartPartyReadyCheck (@0x14136cb60, :2016): the leader sends SendPartyMode46 (Party u8 0x2e), anyone else gets the
    /// system notice s_party_err_can_use_only_chief. 1.</summary>
    int StartPartyReadyCheck(string _, Hooks h)
    {
        if (h.IsPartyLeader()) h.Send?.Invoke(new Ms2.Net.Packets.PartyReadyCheckRequest());
        else h.SystemNotice?.Invoke(Common("s_party_err_can_use_only_chief") ?? "");
        return 1;
    }

    /// <summary>InviteHome (@0x14136cc10, :2025): with exactly one argument RequestHome u8 1 and the name. 1.</summary>
    static int InviteHome(string arguments, Hooks h)
    {
        var words = Words(arguments);
        if (words.Length == 1) h.Send?.Invoke(new Ms2.Net.Packets.HomeInviteRequest(words[0]));
        return 1;
    }

    /// <summary>SendSuperWorldChat (@0x14136d0a0, :2059): with an argument SuperWorldChat u8 0 and its _wtol (FUN_1408d1fd0(0, 0)),
    /// without one u8 1. 1.</summary>
    static int SendSuperWorldChat(string arguments, Hooks h)
    {
        var words = Words(arguments);
        h.Send?.Invoke(words.Length > 0
            ? Ms2.Net.Packets.SuperWorldChatRequest.Select(Ms2.Formats.Options.GraphicOptionPage.Wtoi(words[0]))
            : Ms2.Net.Packets.SuperWorldChatRequest.Clear());
        return 1;
    }

    /// <summary>SendCommand (@0x141361e60, :660): "/" and the command as a kind 0 CommandChat (FUN_141276f80).</summary>
    static void SendCommand(string command, Hooks h) => h.SendChat?.Invoke("/" + command);

    /// <summary>MovePrevChannel (@0x14136d170, :2073): no server channel is 1; the channel below the current one, or from channel 1
    /// the server's last (outside the game scene or without the server list 0); "MoveChannel n" goes out. 1.</summary>
    static int MovePrevChannel(string _, Hooks h)
    {
        if (h.NoServerChannel()) return 1;
        int channel = h.CurrentChannel() - 1;
        if (channel <= 0)
        {
            if (h.ChannelCount() is not { } count) return 0;
            channel = count;
        }
        SendCommand("MoveChannel " + channel.ToString(CultureInfo.InvariantCulture), h);
        return 1;
    }

    /// <summary>MoveNextChannel (@0x14136d230, :2086): no server channel is 1; the channel above the current one (0 when not above 0,
    /// outside the game scene or without the server list), past the server's last channel 1; "MoveChannel n" goes out. 1.</summary>
    static int MoveNextChannel(string _, Hooks h)
    {
        if (h.NoServerChannel()) return 1;
        int channel = h.CurrentChannel() + 1;
        if (channel <= 0) return 0;
        if (h.ChannelCount() is not { } count) return 0;
        if (channel > count) channel = 1;
        SendCommand("MoveChannel " + channel.ToString(CultureInfo.InvariantCulture), h);
        return 1;
    }

    void Register()
    {
        foreach (var name in Registered)
        {
            string n = name;
            commands[n] = n == "Help" ? (_, h) => ShowHelp(h)
                : n == PopupText ? (args, h) => ShowPopupText(args, h)
                : n == ResetOpendUgcTerms ? (_, h) => ResetOpenedUgcTerms(h)
                : RegisterChatFunction(n) is { } f ? f
                : GmGated.Contains(n) ? (args, h) => h.GmLevel() < 50 ? 0 : h.Unported(n, args)
                : (args, h) => h.Unported(n, args);
        }
        commands[DebugInfo] = (_, h) => { h.CopyDebugInfo?.Invoke(); return 1; };
    }

    public IReadOnlyDictionary<string, Info> Aliases => aliases;
    public IReadOnlyDictionary<int, Info> Ordered => ordered;

    /// <summary>
    /// Load (@0x141362920): each &lt;ms2&gt;&lt;chatCommand&gt; the client takes (IsElementAvailable) with a non-empty
    /// names text (string table 0x38 by its id) split at "\n" (FUN_14025a680, empty parts dropped): its chatType
    /// (FUN_14136f660, XmlQuery: kept when missing) and function, each trimmed non-empty name an alias (a later row's
    /// replacing an earlier one), the first the row's first alias; a stringOrder above 0 with a stringSuffix puts the row
    /// in the help order.
    /// </summary>
    public void Load(XDocument doc, Func<XElement, bool> available, IReadOnlyDictionary<string, string> names)
    {
        var root = doc?.Root;
        if (root == null || root.Name.LocalName != "ms2") return;
        foreach (var e in root.Elements("chatCommand"))
        {
            if (!available(e)) continue;
            var info = new Info { StringId = Int(e, "id", 0) };
            string text = names != null && names.TryGetValue(info.StringId.ToString(CultureInfo.InvariantCulture), out var t) ? t ?? "" : "";
            if (text.Length == 0) continue;
            var items = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            if (items.Length == 0) continue;
            info.Names = text;
            info.ChatType = Int(e, "chatType", info.ChatType);
            info.Function = (string)e.Attribute("function") ?? "";
            foreach (var item in items)
            {
                string name = Trim(item);
                if (name.Length == 0) continue;
                if (info.FirstAlias.Length == 0) info.FirstAlias = name;
                aliases[name] = info;
            }
            int order = Int(e, "stringOrder", 0);
            if (order > 0 && (string)e.Attribute("stringSuffix") is { Length: > 0 } suffix)
            {
                info.Suffix = suffix;
                ordered[order] = info;
            }
        }
    }

    static int Int(XElement e, string name, int v) =>
        (string)e.Attribute(name) is { } s && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : v;

    /// <summary>CStringW::Trim: the white space (iswspace) at both ends.</summary>
    public static string Trim(string s) => s.Trim(' ', '\t', '\n', '\v', '\f', '\r');

    /// <summary>Find (@0x141362330): the alias's row; null when none.</summary>
    public Info Find(string name) => name != null && aliases.TryGetValue(name, out var info) ? info : null;

    /// <summary>ChatType (@0x141362400): the alias's chat type, else 27.</summary>
    public int ChatType(string name) => Find(name)?.ChatType ?? NoChatType;

    /// <summary>
    /// Execute (@0x141361f00): the first word (Tokenize " ") is an alias's function, else the word without its first
    /// character; the rest (Mid at the token's end) is the function's arguments. 0 for an empty or unregistered name, else
    /// the function's result.
    /// </summary>
    public int Execute(string command, Hooks hooks = null)
    {
        hooks ??= NoHooks;
        int start = 0;
        string name = Tokenize(command, " ", ref start);
        string arguments = Mid(command, start);
        if (aliases.TryGetValue(name, out var info)) name = info.Function;
        else name = Mid(name, 1);
        if (name.Length == 0) return 0;
        return commands.TryGetValue(name, out var callback) ? callback(arguments, hooks) : 0;
    }

    /// <summary>
    /// ShowHelp (:2037): nothing (0) from the GM level 50; else each help row's s_usercommand_fmt_&lt;suffix&gt; with its
    /// names (", " between) and first alias, all in s_usercommand_fmt, as a system line of kind 20.
    /// </summary>
    public int ShowHelp(Hooks hooks = null)
    {
        hooks ??= NoHooks;
        if (hooks.GmLevel() >= GmCommandLevel) return 0;
        hooks.ChatLine?.Invoke(Help("s_usercommand_fmt", _ => false), TalkKind.SystemNotice);
        return 1;
    }

    /// <summary>Tooltip (@0x141362480): the same with s_chattooltip_fmt, the chat types 21 and 10 left out.</summary>
    public string Tooltip() => Help("s_chattooltip_fmt", i => i.ChatType is FunctionType or CommandType);

    string Help(string key, Func<Info, bool> skip)
    {
        var text = new System.Text.StringBuilder();
        foreach (var info in ordered.Values)
        {
            if (info.Suffix.Length == 0 || skip(info)) continue;
            text.Append(ClientFormat.Format(Common($"{key}_{info.Suffix}") ?? "", info.Names.Replace("\n", ", "), info.FirstAlias));
        }
        return ClientFormat.Format(Common(key) ?? "", text.ToString());
    }

    /// <summary>
    /// CStringW::Tokenize(delimiters, start): from <paramref name="start"/> (inside the text) the delimiters are skipped;
    /// the token runs to the next delimiter and start moves past it. With nothing left, "" and start -1.
    /// </summary>
    public static string Tokenize(string s, string delimiters, ref int start)
    {
        s ??= "";
        if (start >= 0 && start < s.Length)
        {
            int begin = start;
            while (begin < s.Length && delimiters.IndexOf(s[begin]) >= 0) begin++;
            if (begin < s.Length)
            {
                int end = begin;
                while (end < s.Length && delimiters.IndexOf(s[end]) < 0) end++;
                start = end + 1;
                return s.Substring(begin, end - begin);
            }
        }
        start = -1;
        return "";
    }

    /// <summary>CStringW::Mid(first): a negative first is 0, one past the end gives "".</summary>
    public static string Mid(string s, int first)
    {
        s ??= "";
        if (first < 0) first = 0;
        return first >= s.Length ? "" : s.Substring(first);
    }
}
