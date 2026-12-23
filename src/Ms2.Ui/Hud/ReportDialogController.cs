using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Ui.Hud;

/// <summary>
/// CUserReportData (ms2clientplatformbase.h:26, ms2clientplatformbase.cpp:366-399): the target record passed to
/// CClientPlatformBase::vfunc_48 (@0x140c75e70) to open UIReportDialog (0x4e86).
/// Types: 0 character, 1 chat line, 2 wall poster, 3 design item, 4 home / real estate page, 7 pet. A design item's report
/// also carries the reported product's key (m_id, ParseOid of the row's productOID, uimeratmarketcommon.cpp:1228-1236).
/// </summary>
public sealed record UserReportData(int Type, string Target, long Id = 0, string Extra = "", int Arg1 = 0, int Arg2 = 0, string Url = "",
    MeratKey ProductKey = default)
{
    public const int TypeCharacter = 0, TypeChat = 1, TypeWallPoster = 2, TypeDesignItem = 3, TypeRealEstate = 4, TypePet = 7;

    /// <summary>Common string notice shown when a player tries to report their own market product (uimeratmarketcommon.cpp:1255).</summary>
    public const int SelfProductNotice = 0x8ae;

    public static UserReportData Character(long characterId, string target) => new(TypeCharacter, target ?? "", Id: characterId);
    public static UserReportData Chat(string target, string chat) => new(TypeChat, target ?? "", Extra: chat ?? "");
    public static UserReportData WallPoster(long posterId, int bannerId, string url, string target) =>
        new(TypeWallPoster, target ?? "", Id: posterId, Arg1: bannerId, Url: url ?? "");
    public static UserReportData DesignItem(MeratKey productKey, long itemId, string itemName, string target) =>
        new(TypeDesignItem, target ?? "", Id: itemId, Extra: itemName ?? "", ProductKey: productKey);
    public static UserReportData RealEstate(long pageId, string target, int mapId, int group) =>
        new(TypeRealEstate, target ?? "", Id: pageId, Arg1: mapId, Arg2: group);
    public static UserReportData Pet(string ownerName, string petName) => new(TypePet, ownerName ?? "", Extra: petName ?? "");

    /// <summary>ReportProduct (@0x140ec1340, uimeratmarketcommon.cpp:1223-1256): refuses self-report (notice 0x8ae),
    /// else returns a type-3 design item report.</summary>
    public static bool TryDesignItem(string localPlayerName, MeratKey productKey, long itemId, string itemName, string sellerName,
        out UserReportData report)
    {
        if (!string.IsNullOrEmpty(localPlayerName) && string.Equals(localPlayerName, sellerName, StringComparison.OrdinalIgnoreCase))
        {
            report = null;
            return false;
        }
        report = DesignItem(productKey, itemId, itemName, sellerName);
        return true;
    }
}

/// <summary>
/// The C++ side of the report form, UIReportDialog (client/ms2/uireportdialog.cpp, UI id 0x4e86, type name "ReportDialog"; ctor
/// @0x141ab8920 enables the tween), for its movie uireportdialog: a player reports a character, a chat line, a wall poster, a
/// design item, a real estate page or a pet. The opener sets the target first (SetCharacterTarget @0x141ab9aa0, SetChatTarget
/// @0x141ab9b10, SetPetTarget @0x141ab9ce0, the poster @0x141ab9a10, the design item @0x141ab9b80, the page @0x141ab9c50;
/// CClientPlatformBase::vfunc_48 @0x140c75e70), the load tells the movie the mode (OnLoadInit @0x141ab8b90: SetMode(mode, name,
/// extra)). The movie's onReport(method, mode, text, five check boxes) needs one box ticked (notice 0x8a5) and a text (0x8a4),
/// then asks in a box (0x8a7 "report" when mode is 1, else 0x8a9, or 0x8a8 for a character, chat line or pet: "reportAndBan");
/// the box's yes sends <see cref="ReportRequest"/> (SendReport @0x141ab9d70: 1..4000 characters, a target of 1..24, 16 for a
/// page), closes the dialog on a send (a refusal is the 0x8ac box) and for reportAndBan blocks the target
/// (BlockReportedTarget @0x141aba110). OnCancel closes.
/// <para>The block of those kinds is the <see cref="TargetBlocked"/> event; the HUD puts it on the blind list (BlindList:
/// BlindManager::BlockId, Block). A wall poster block also drops its banner registration (<see cref="BannerBlinded"/>).
/// A design item block also posts NotifyBlindTarget(3, key) (<see cref="DesignItemBlinded"/>), which the open merat and
/// blueprint markets answer in OnBlindTarget.</para>
/// </summary>
public sealed class ReportDialogController : UiController, IMessageBoxListener
{
    public const int UiId = 0x4e86;
    /// <summary>s_strReportSiren (ms2clientplatformbase.cpp:29): the system sound CClientPlatformBase::vfunc_48 plays on the open.</summary>
    public const string SirenSound = "PremiumShop_ReportSiren";

    public override string Movie => "uireportdialog";
    protected override bool TweenEnabled => true;   // UIReportDialog ctor: SetTweenEnabled(1) (uireportdialog.cpp:71)
    protected override string EntityMethod => "SetMode";
    /// <summary>GetTypeName (@0x141ab8b40).</summary>
    public override string TypeName => "ReportDialog";
    /// <summary>s_strReportOpen / s_strReportClose, m_c8 / m_d0 in the ctor (uireportdialog.cpp:73-74).</summary>
    public const string ReportOpenSound = "System_ReportOpen", ReportCloseSound = "System_ReportClose";
    protected override string DialogOpenSound => ReportOpenSound;
    protected override string DialogCloseSound => ReportCloseSound;

    /// <summary>The notices: no box ticked, no text, the send refused (a box).</summary>
    public const int NoCategoryNotice = 0x8a5, NoTextNotice = 0x8a4, SendFailedBox = 0x8ac;
    /// <summary>The ask boxes and the buddy request's memo.</summary>
    public const int AskReport = 0x8a7, AskReportAndBanCharacter = 0x8a8, AskReportAndBan = 0x8a9, BlockMemo = 0x8af;

    /// <summary>m_nKind: 1 character, 2 chat line, 3 wall poster, 4 design item, 5 real estate page, 6 pet; 0 none.</summary>
    int kind;
    string target = "";      // m_strTarget
    long characterId;        // m_nCharacterId
    string chat = "";        // m_strChat
    string pet = "";         // m_strPet
    string item = "";        // m_strItem (the design item's name)
    long posterId;           // m_nPosterId
    string posterUrl = "";   // m_strPosterUrl
    int bannerId;            // m_nBannerId
    long itemId;             // m_nItemId
    MeratKey productKey;     // m_key (+0x198)
    long pageId;             // m_nPageId
    int pageArg1, pageArg2;  // m_nPageArg1, m_nPageArg2
    // the form as the movie sent it (m_strMethod, m_nFlags, m_strText)
    string method = "";
    int flags;
    string text = "";

    /// <summary>GetStringCommon (BlockFormat without arguments).</summary>
    public Func<int, string> Common = _ => "";
    /// <summary>FUN_140710590: the send.</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>ShowMessageBox.</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>FUN_14151f200: the next message box.</summary>
    public Action NextBox = MessageBoxQueue.Next;
    /// <summary>The buddy list (CBuddyManager FindByAccount, SendBuddyRequest); null when there is none.</summary>
    public BuddyBook Buddies;
    /// <summary>FUN_141275260(id, 1, 1): a system notice.</summary>
    public event Action<string> SystemNotice;
    /// <summary>The blocks that are not buddy requests (BlindManager::BlockId(2, poster) and the banner, BlockId(3, item) and its
    /// notification, Block(4, page name)): the kind and the id or name; the HUD's handler writes them to BlindList.</summary>
    public event Action<ReportKind, long, string> TargetBlocked;
    /// <summary>OnSelectWallPoster's CUgcManager::FUN_1418885b0(m_nBannerId) (uireportdialog.cpp:437-438): the reported
    /// poster's banner id, after its upload id went to <see cref="TargetBlocked"/>.</summary>
    public event Action<int> BannerBlinded;
    /// <summary>OnSelectDesignItem's NotifyBlindTarget(3, m_key) (uireportdialog.cpp:443): the reported product's key, after its
    /// item id went to <see cref="TargetBlocked"/>; the open merat and blueprint markets redraw its row (OnBlindTarget,
    /// uimeratmarketdialog.cpp:5851, uiblueprintmarketdialog.cpp:786).</summary>
    public event Action<MeratKey> DesignItemBlinded;

    /// <summary>The kind the movie is told (OnLoadInit): "OnSelectCharacter" and so on; null when nothing is set.</summary>
    public string Mode => kind switch
    {
        1 => "OnSelectCharacter",
        2 => "OnSelectChatting",
        3 => "OnSelectWallPoster",
        4 => "OnSelectDesignItem",
        5 => "OnSelectRealStatePage",
        6 => "OnSelectPet",
        _ => null,
    };

    /// <summary>The target name (m_strTarget).</summary>
    public string Target => target;

    /// <summary>ClearTarget (@0x141ab9890).</summary>
    void ClearTarget()
    {
        kind = 0; target = ""; characterId = 0; chat = ""; pet = ""; item = "";
        posterId = 0; posterUrl = ""; bannerId = 0; itemId = 0; productKey = default; pageId = 0; pageArg1 = 0; pageArg2 = 0;
        method = ""; text = ""; flags = 0;
    }

    /// <summary>SetCharacterTarget (@0x141ab9aa0).</summary>
    public void SetCharacterTarget(long id, string name) { ClearTarget(); target = name ?? ""; characterId = id; kind = 1; }

    /// <summary>SetChatTarget (@0x141ab9b10): the sender's name and the reported line.</summary>
    public void SetChatTarget(string name, string line) { ClearTarget(); target = name ?? ""; chat = line ?? ""; kind = 2; }

    /// <summary>FUN_141ab9a10 (@0x141ab9a10): a wall poster.</summary>
    public void SetWallPosterTarget(long id, int banner, string url, string name)
    {
        ClearTarget(); bannerId = banner; posterId = id; posterUrl = url ?? ""; target = name ?? ""; kind = 3;
    }

    /// <summary>FUN_141ab9b80 (@0x141ab9b80, uireportdialog.cpp:316-324): a design item, with the product's key (m_key).</summary>
    public void SetDesignItemTarget(MeratKey key, long id, string itemName, string name)
    {
        ClearTarget(); productKey = key; itemId = id; item = itemName ?? ""; target = name ?? ""; kind = 4;
    }

    /// <summary>FUN_141ab9c50 (@0x141ab9c50): a real estate page.</summary>
    public void SetRealEstateTarget(long id, string name, int arg1, int arg2)
    {
        ClearTarget(); target = name ?? ""; pageArg1 = arg1; pageId = id; pageArg2 = arg2; kind = 5;
    }

    /// <summary>SetPetTarget (@0x141ab9ce0).</summary>
    public void SetPetTarget(string name, string petName) { ClearTarget(); target = name ?? ""; pet = petName ?? ""; kind = 6; }

    /// <summary>CClientPlatformBase::vfunc_48 (@0x140c75e70, ms2clientplatformbase.cpp:366-399): applies a
    /// <see cref="UserReportData"/> target by its type (0 character, 1 chat, 2 wall poster, 3 design item, 4 real estate, 7 pet);
    /// false for unsupported types (case 8 / default).</summary>
    public bool ApplyReport(UserReportData report)
    {
        if (report == null) return false;
        switch (report.Type)
        {
            case UserReportData.TypeCharacter: SetCharacterTarget(report.Id, report.Target); return true;
            case UserReportData.TypeChat: SetChatTarget(report.Target, report.Extra); return true;
            case UserReportData.TypeWallPoster: SetWallPosterTarget(report.Id, report.Arg1, report.Url, report.Target); return true;
            case UserReportData.TypeDesignItem: SetDesignItemTarget(report.ProductKey, report.Id, report.Extra, report.Target); return true;
            case UserReportData.TypeRealEstate: SetRealEstateTarget(report.Id, report.Target, report.Arg1, report.Arg2); return true;
            case UserReportData.TypePet: SetPetTarget(report.Target, report.Extra); return true;
            default: return false;
        }
    }

    bool NoMovie => Host?.Entity == null;

    /// <summary>OnLoadInit (@0x141ab8b90) tells the movie the mode: SetMode(mode, name, extra) with the design item's or the pet's
    /// name as the extra; no mode (kind 0 or an unknown one) tells nothing.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        string mode = Mode;
        if (mode == null || NoMovie) return;
        string extra = kind == 4 ? item : kind == 6 ? pet : "";
        Host.Invoke(Host.Entity, "SetMode", mode, ShownName(target, false), extra);     // the send takes m_strTarget, never the drawn name
    }

    /// <summary>Streamer mode turned on or off: the open form's page shows the target the new way; SetMode would clear the typed text.</summary>
    public override void OnStreamerModeChanged()
    {
        string page = kind switch
        {
            1 => "m_characterPage", 2 => "m_chattingPage", 3 => "m_bannerPage", 4 => "m_itemPage", 5 => "m_realstatePage", 6 => "m_petPage", _ => null,
        };
        if (page == null || IsClosed || NoMovie) return;
        if (Host.Get(Host.Entity, page) is { } p) Host.Invoke(p, "SetCharName", ShownName(target, false));
    }

    /// <summary>vfunc_28 (@0x141ab9350): onReport(method, mode, text, five flags) and OnCancel.</summary>
    public override bool OnCallback(string callback, object[] args)
    {
        if (string.Equals(callback, "onReport", StringComparison.OrdinalIgnoreCase))
        {
            if (args == null || args.Length < 8) return true;
            string m = Rt.ToString(args[0]) ?? "";
            int mode = Rt.ToInt32(args[1]);
            string t = Rt.ToString(args[2]) ?? "";
            int f = 0;
            if (Rt.ToBoolean(args[3])) f |= 1;
            if (Rt.ToBoolean(args[4])) f |= 2;
            if (Rt.ToBoolean(args[5])) f |= 4;
            if (Rt.ToBoolean(args[6])) f |= 8;
            if (Rt.ToBoolean(args[7])) f |= 0x80;
            if (f == 0) { SystemNotice?.Invoke(Common(NoCategoryNotice)); return true; }
            if (t.Length < 1) { SystemNotice?.Invoke(Common(NoTextNotice)); return true; }
            method = m; flags = f; text = t;
            if (mode == 1) Ask(Common(AskReport), "report");
            else
            {
                string ask = Common(AskReportAndBan);
                if (IsPersonMethod(method)) ask = Common(AskReportAndBanCharacter);
                Ask(ask, "reportAndBan");
            }
            return true;
        }
        if (string.Equals(callback, "OnCancel", StringComparison.OrdinalIgnoreCase)) { Close(); return true; }
        return false;
    }

    static bool IsPersonMethod(string m) =>
        string.Equals(m, "OnSelectCharacter", StringComparison.OrdinalIgnoreCase)
        || string.Equals(m, "OnSelectChatting", StringComparison.OrdinalIgnoreCase)
        || string.Equals(m, "OnSelectPet", StringComparison.OrdinalIgnoreCase);

    void Ask(string message, string tag) => ShowBox(MessageBoxQueue.Create(1, message, this, tag));

    /// <summary>OnMessage (@0x141ab8ec0) from the confirmation box: FUN_14151f200, then yes (0) with the tag "report" sends, with
    /// "reportAndBan" sends and blocks; a send that works closes the dialog, one that does not shows the 0x8ac box.</summary>
    public bool OnMessageBox(MessageBoxController sender, int button, string tag)
    {
        NextBox();
        if (button != 0 || (tag ?? "").Contains(',')) return true;
        bool ban = tag == "reportAndBan";
        if (!ban && tag != "report") return true;
        if (SendReport(method, flags, text))
        {
            if (ban) BlockReportedTarget(method);
            Close();
        }
        else ShowBox(MessageBoxQueue.Create(0, Common(SendFailedBox), null, ""));
        return true;
    }

    /// <summary>The packet SendReport (@0x141ab9d70) builds for a method, or null when it does not send (FUN_141aba4b0's length
    /// check of the target, the text length, an unknown method).</summary>
    public ReportRequest Build(string reportMethod, int reportFlags, string reportText)
    {
        int length = (reportText ?? "").Length;
        if (length > ReportRequest.TextMax || length < 1 || !TargetLengthOk(reportMethod)) return null;
        return reportMethod?.ToLowerInvariant() switch
        {
            "onselectcharacter" => new ReportRequest(ReportKind.Character, target, reportText, reportFlags),
            "onselectchatting" => new ReportRequest(ReportKind.Chatting, target, reportText, reportFlags, Chat: chat),
            "onselectwallposter" => new ReportRequest(ReportKind.WallPoster, target, reportText, reportFlags, Id: posterId, Url: posterUrl),
            "onselectdesignitem" => new ReportRequest(ReportKind.DesignItem, target, reportText, reportFlags, Id: itemId),
            // the client's SendReport compares "OnSelectRealStateItem" while the movie's mode (SetMode) is "OnSelectRealStatePage":
            // as the client does, a page report sent under the mode name is refused (the 0x8ac box)
            "onselectrealstateitem" => new ReportRequest(ReportKind.RealEstate, target, reportText, reportFlags, Id: pageId, PageArg1: pageArg1, PageArg2: pageArg2),
            "onselectpet" => new ReportRequest(ReportKind.Pet, target, reportText, reportFlags, Pet: pet),
            _ => null,
        };
    }

    bool SendReport(string reportMethod, int reportFlags, string reportText)
    {
        var packet = Build(reportMethod, reportFlags, reportText);
        if (packet == null) return false;
        Send(packet);
        return true;
    }

    /// <summary>FUN_141aba4b0 (@0x141aba4b0): the target name is 1..24 characters, 16 for a real estate page.</summary>
    bool TargetLengthOk(string reportMethod)
    {
        int max = string.Equals(reportMethod, "OnSelectRealStatePage", StringComparison.OrdinalIgnoreCase) ? 0x10 : 0x18;
        return target.Length != 0 && target.Length <= max;
    }

    /// <summary>BlockReportedTarget (@0x141aba110): a character, a chat line or a pet is a buddy block request (protocol 5, the
    /// target's name and the memo 0x8af) unless the buddy list already holds it blocked; the other kinds go to
    /// <see cref="TargetBlocked"/>.</summary>
    void BlockReportedTarget(string reportMethod)
    {
        if (!TargetLengthOk(reportMethod)) return;
        if (IsPersonMethod(reportMethod))
        {
            long buddyId = 0;
            bool request = true;
            var buddy = Buddies?.FindByAccount(characterId);
            if (buddy != null)
            {
                buddyId = buddy.Id;
                if (buddy.Blocked) request = false;
            }
            if (request) Send(BuddyRequest.Block(buddyId, target, Common(BlockMemo)));
        }
        else if (string.Equals(reportMethod, "OnSelectWallPoster", StringComparison.OrdinalIgnoreCase))
        {
            TargetBlocked?.Invoke(ReportKind.WallPoster, posterId, target);
            BannerBlinded?.Invoke(bannerId);
        }
        else if (string.Equals(reportMethod, "OnSelectDesignItem", StringComparison.OrdinalIgnoreCase))
        {
            TargetBlocked?.Invoke(ReportKind.DesignItem, itemId, target);
            DesignItemBlinded?.Invoke(productKey);
        }
        else if (string.Equals(reportMethod, "OnSelectRealStatePage", StringComparison.OrdinalIgnoreCase))
            TargetBlocked?.Invoke(ReportKind.RealEstate, pageId, target);
    }
}
