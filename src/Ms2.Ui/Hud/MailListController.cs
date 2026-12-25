using Ms2.Avm2;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;

namespace Ms2.Ui.Hud;

/// <summary>
/// The C++ side of the mail list, UIMailListDialog (client/ms2/uimaillistdialog.cpp; UI id 0x4e49), for its movie
/// uimaillistdialog. The list is the player's mails (<see cref="MailBook"/>, CUserMail): tab 1 the player mails (kinds 1..3),
/// any other tab the system mails (kinds 100..0x70) and the ad mails (200), 14 rows a page. The mail sends (read, take,
/// delete; SendOp::Mail 0x2D) go through <see cref="Send"/>.
/// </summary>
public sealed class MailListController : UiController
{
    /// <summary>The blocked action of onSendMail (uimaillistdialog.cpp:834).</summary>
    public const int SendMailAction = 0xb;
    public const int UiId = 0x4e49;
    public override string Movie => "uimaillistdialog";
    protected override bool TweenEnabled => true;   // UIMailListDialog ctor: SetTweenEnabled(1) (uimaillistdialog.cpp:330)
    protected override string EntityMethod => "setMailInfo";
    /// <summary>GetTypeName (@0x1419e3630).</summary>
    public override string TypeName => "MailListDialog";

    /// <summary>The rows of one page (RefreshMailList, IsPageValid, OnMailRemoved).</summary>
    public const int PageSize = 14;

    public MailBook Book { get; }
    MailTexts Texts => Book.Texts;

    int page;                                           // m_nPage
    readonly Dictionary<long, bool> checkedMails = new(); // m_mapChecked
    bool refresh;                                       // m_bRefresh
    long timerStart;                                    // m_timer

    /// <summary>The server time (GetServerTime), unix seconds.</summary>
    public Func<long> ServerTime = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    /// <summary>A millisecond clock for m_timer (Init / Check(1000)).</summary>
    public Func<long> Milliseconds = () => Environment.TickCount64;
    /// <summary>The client language GetDateString reads (MailTexts.DateString).</summary>
    public Func<int> Language = () => 0;
    /// <summary>FUN_1419e9400(type, amount) (uimaillistdialog.cpp:254): a benefit amount as price text, FUN_1418fec00(GetPayType(type),
    /// amount, false) (uicommon.cpp:905-945), the shop's currency price text.</summary>
    public string PriceText(int type, long amount) =>
        ShopController.FormatCurrencyPrice(Model.Tables, Model.IsFeatureEnabled(Feature.RedMerat), TokenCurrency.PayType(type), amount);
    /// <summary>FUN_140710590: the send.</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>FUN_14151f150 (FUN_140d73c60 and ShowMessageBox): show a message box.</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>FUN_141275260(id, 1, 1): a system notice of a text (also to the chat log).</summary>
    public event Action<string> SystemNotice;
    /// <summary>onSendMail: OpenDialog(0x4e4a) after the block check (action 0xb blocked: its box FUN_140a30ad0, nothing
    /// opens; uimaillistdialog.cpp:834).</summary>
    public event Action SendRequested;
    /// <summary>ReplyToMail: SetReplyMail on the send dialog, then ToggleDialog(0x4e4a).</summary>
    public event Action<MailInfo> ReplyRequested;
    /// <summary>onRClickMailSender on a kind-1 mail: UIPopUpMenu 0x4e39 at (x, y) with the sender (uimaillistdialog.cpp:989).</summary>
    public event Action<string, float, float> SenderMenuRequested;
    /// <summary>CClientPlatformBase::vfunc_40(price) (@0x140c75be0, ms2clientplatformbase.cpp:316): GetMeratBalance() &gt;= price.</summary>
    public Func<long, bool> HasMerat = _ => false;
    /// <summary>CUIService::FUN_141add1f0 (uimaillistdialog.cpp:1279,1343): lack-merat prompt.</summary>
    public Action LackMerat;
    /// <summary>onBuyAd: UIMarketBillDialog 0x4f17 opened with the ad mail's bill param (uimaillistdialog.cpp:1304).</summary>
    public event Action<MarketBillParam> OpenMarketBill;
    /// <summary>onBuyAd raw notification (kept alongside <see cref="OpenMarketBill"/>).</summary>
    public event Action<MailInfo> BuyAdRequested;

    public MailListController(MailBook book) => Book = book;

    /// <summary>The window drawn by the engine; null: the movie's.</summary>
    public IMailListWindow Native { get; set; }

    public override AsObject FindEntity() => Native != null ? Native.Open(Host) : base.FindEntity();
    public override bool CoversStage => Native is { CoversStage: true };
    public override bool EscapeKey() => !IsClosed && Native?.StepBack() == true || base.EscapeKey();

    protected override bool AlignEntity(double stageW, double stageH)
    {
        if (Native == null) return base.AlignEntity(stageW, stageH);
        if (CoversStage) { SetPositionInt(0, 0); return true; }
        var (w, h) = Native.CentredSize;
        Host.Set(Host.Entity, "x", (stageW - w) / 2);
        Host.Set(Host.Entity, "y", (stageH - h) / 2);
        return true;
    }

    // ---- one request at a time

    /// <summary>How long a request that changes the letters waits for its answer.</summary>
    public const int AnswerMs = 5000;
    Func<bool> unanswered;      // what the request asks for has not happened yet
    long askedAt;

    /// <summary>A request that changes the letters is out and not answered: no second one is sent. The client sends one for each press
    /// and has the server refuse the later ones.</summary>
    public bool Waits => unanswered != null;

    /// <summary>Sends such a request. It is answered when <paramref name="open"/> is false, when the server refuses it or, at the latest,
    /// after <see cref="AnswerMs"/>.</summary>
    void Ask(IOutPacket request, Func<bool> open)
    {
        (unanswered, askedAt) = (open, Milliseconds());
        Native?.SetWaiting(true);
        Send(request);
    }

    void Answered()
    {
        if (unanswered == null) return;
        unanswered = null;
        Native?.SetWaiting(false);
    }

    void Refused(int code) { if (!MailBook.RefusesSending(code)) Answered(); }

    bool AnyLeft(IReadOnlyList<long> ids, Func<MailInfo, bool> still)
    {
        foreach (long id in ids) if (Book.Find(id) is { } m && still(m)) return true;
        return false;
    }

    protected internal override void OnUnload()
    {
        Book.ErrorCode -= Refused;
        unanswered = null;
        base.OnUnload();
    }

    /// <summary>The page shown (m_nPage).</summary>
    public int Page => page;

    /// <summary>OnLoadComplete (@0x1419e36f0): UIDialog's, the check marks cleared, page 0, the page text, SendMailMode0.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        Book.ErrorCode -= Refused;
        Book.ErrorCode += Refused;
        unanswered = null;
        checkedMails.Clear();
        page = 0;
        UpdatePageText();
        SendListRequest();
    }

    /// <summary>What a window that takes the place of the open one needs: what is shown and marked, and the request that is out.</summary>
    public sealed class View
    {
        internal int Tab, Page;
        internal long Open, AskedAt;
        internal long[] Checked;
        internal Func<bool> Unanswered;
        public bool Is(int tab, int page, long open) => (Tab, Page, Open) == (tab, page, open);
    }

    /// <summary>What the open window shows. To be read before it goes.</summary>
    public View Shown => new()
    {
        Tab = SelectedTab(), Page = page, Open = OpenMailId(), Checked = checkedMails.Where(static c => c.Value).Select(static c => c.Key).ToArray(),
        Unanswered = unanswered, AskedAt = askedAt,
    };

    /// <summary>Puts a window that took the place of another one on what that one showed. A request that is out stays the only one.</summary>
    public void ShowAgain(View was)
    {
        if (Host?.Entity == null) return;
        if (Native != null) Native.SetTab(was.Tab); else if (Child("m_tab") is { } bar) Host.Set(bar, "selectedIndex", was.Tab);
        page = IsPageValid(was.Page) ? was.Page : 0;
        checkedMails.Clear();       // the movie's tab told itself above, which drops the marks
        foreach (long id in was.Checked) checkedMails[id] = true;
        UpdatePageText();
        SetMailInfo(was.Open);
        RefreshMailList(was.Open);  // the movie takes the open letter from the chosen row, and has none yet
        (unanswered, askedAt) = (was.Unanswered, was.AskedAt);
        Native?.SetWaiting(Waits);
    }

    /// <summary>vfunc_67 (@0x1419e36b0): the attachment slots dropped, UIDialog's close, then no refresh due.</summary>
    public override void Close()
    {
        ClearAttachmentTooltips();
        base.Close();
        refresh = false;
    }

    /// <summary>
    /// vfunc_15 (@0x1419e4de0), each frame while the movie is there: the book's three flags (DAT_143af37b0 the list again
    /// and the open mail; DAT_143af37b8 one mail's view; DAT_143af37b4 a mail deleted, with notice 0x22a), then the list
    /// request one second after RequestRefresh.
    /// </summary>
    public void Process()
    {
        if (Host?.Entity == null) return;
        if (Book.ListRefresh)
        {
            Book.ListRefresh = false;
            RefreshMailList();
            long open = OpenMailId();
            if (open != 0) SetMailInfo(open);
        }
        if (Book.ListInfoId != 0)
        {
            // the client shows the letter the answer is about, also when another one was opened meanwhile, whose row and buttons
            // it leaves as they are; here the open letter stays and the other one's row says what is left in it
            if (Native == null || Book.ListInfoId == OpenMailId()) SetMailInfo(Book.ListInfoId);
            else RefreshMailList();
            Book.ListInfoId = 0;
        }
        if (Book.ListRemoved)
        {
            OnMailRemoved();
            Book.ListRemoved = false;
            SystemNotice?.Invoke(Texts.Common(0x22a));
        }
        // m_timer.Check(1000). STILL-OPEN: whether Check restarts the timer; it is only read once per RequestRefresh, as
        // SendMailMode0 clears m_bRefresh.
        if (refresh && Milliseconds() - timerStart >= 1000) SendListRequest();
        if (unanswered != null && (!unanswered() || Milliseconds() - askedAt >= AnswerMs)) Answered();
        if (Native != null) WatchTime();
    }

    /// <summary>How often the times on the page are told anew.</summary>
    public const int TimesMs = 60000;
    long timesAt, nextEnd;

    /// <summary>The client tells the time left, and takes a letter from the list whose time is over, only when a packet comes or the
    /// page is turned. The window drawn by the engine does it as time passes: a letter that ends while it is open closes, as one that
    /// was removed.</summary>
    void WatchTime()
    {
        bool ended = ServerTime() >= nextEnd;
        if (!ended && Milliseconds() - timesAt < TimesMs) return;
        ShowRows();
        if (!ended || Native.OpenId is not (> 0 and var open)) return;
        if (Book.Find(open) is not { } m || m.IsExpired(ServerTime())) SetMailInfo(0);
        else if (m.AdExpired(ServerTime())) SetMailInfo(open);
    }

    void ShowRows()
    {
        timesAt = Milliseconds();
        nextEnd = long.MaxValue;
        long now = ServerTime();
        foreach (var m in Book.Mails)
        {
            if (!m.IsExpired(now)) nextEnd = Math.Min(nextEnd, m.ExpireTime);
            if (m.AdEnd != 0 && !m.AdExpired(now)) nextEnd = Math.Min(nextEnd, m.AdEnd + 1);
        }
        Native.SetRows(PageRows());
    }

    /// <summary>The rows and the open mail are written again with the names the mode shows (the book's texts are resolved before
    /// this, <see cref="MailBook.ResolveAgain"/>).</summary>
    public override void OnStreamerModeChanged()
    {
        if (Host?.Entity == null) return;
        RefreshMailList();
        long open = OpenMailId();
        if (open != 0) SetMailInfo(open);
    }

    /// <summary>OnMailRemoved (@0x1419e4f10): the page pulled back to the last one, the list, and the view emptied.</summary>
    void OnMailRemoved()
    {
        int last = Math.Max(1, (int)MathF.Ceiling(GetTabMails().Count / 14.0f));
        if (page >= last)
        {
            page = last - 1;
            UpdatePageText();
        }
        RefreshMailList();
        SetMailInfo(0);
    }

    /// <summary>OnReadMail (@0x1419e5000): the movie's readMail with the id, and the counts.</summary>
    public void OnReadMail(long id)
    {
        if (Host?.Entity == null) return;
        if (Native != null) Native.MarkRead(id); else Host.Invoke(Host.Entity, "readMail", MailTexts.IdText(id));
        UpdateMailCount();
    }

    /// <summary>OnReceiveMail (@0x1419e50b0): the movie's receiveMail with the id. The client has no caller of it in
    /// OnMail.</summary>
    public void OnReceiveMail(long id)
    {
        if (Host?.Entity == null || Native != null) return;
        Host.Invoke(Host.Entity, "receiveMail", MailTexts.IdText(id));
    }

    /// <summary>RequestRefresh (@0x1419e5150): the list request is due in one second.</summary>
    public void RequestRefresh()
    {
        refresh = true;
        timerStart = Milliseconds();
    }

    /// <summary>UpdateMailCount (@0x1419e5900): onMailCount(the unread player mails, the unread system mails).</summary>
    void UpdateMailCount()
    {
        if (Host?.Entity == null) return;
        int user = 0, system = 0;
        for (int k = 1; k < 4; k++) user += Book.CountUnreadByKind(k);
        for (int k = 100; k < 0x71; k++) system += Book.CountUnreadByKind(k);
        if (Native != null) Native.SetUnread(user, system); else Host.Invoke("onMailCount", user, system);
    }

    static bool IsSystemKind(int kind) => kind >= 100 && kind < 0x71;

    /// <summary>
    /// The kinds whose sender, title and content a player wrote: the player mails 1 and 2 (FUN_1406926e0, the kinds
    /// CMailInfo::Read neither localizes nor resolves) and any kind the client does not know. These are escaped before the
    /// movie takes them as html, so markup in them is shown as typed and a link in them opens nothing. The notice kind 3
    /// (a template and words kind, mailattachitem.cpp:630-670), the system kinds 100..0x70 and the ad mail 200 are the
    /// server's own text and keep their formatter output (the notice templates hold links and colours).
    /// </summary>
    public static bool IsPlayerText(int kind) => !(kind == 3 || IsSystemKind(kind) || kind == 200);
    static bool IsAdMail(MailInfo m) => m.Kind == 200;              // IsAdMail @0x1419ead90
    static bool IsAdSoldOut(MailInfo m) => m.AdSold != 0;           // IsAdSoldOut @0x1419eadd0 (m_n130)

    /// <summary>
    /// SetMailInfo (@0x1419e5a10): the movie's setMailInfo with the mail's view (an empty object when not found). The
    /// system kinds' (100..0x70) sender, title and content go through ReplaceObjectAndValueWords; a player's (see
    /// <see cref="IsPlayerText"/>) three texts are escaped, so only the server's own text can carry a link. Kind 0x70 adds the ticket's "wedding"
    /// member (<see cref="ReadTicketMail"/>) first.
    /// </summary>
    public void SetMailInfo(long id)
    {
        ClearAttachmentTooltips();
        if (Host?.Entity == null) return;
        if (Native != null) { Native.ShowLetter(LetterOf(id)); return; }
        Host.Invoke("setMailInfo", Host.Obj(MailInfoMembers(id).ToArray()));
    }

    /// <summary>A letter for a window drawn by the engine, from the members the movie gets; null when it is gone. Its item slots are
    /// bound.</summary>
    MailLetter LetterOf(long id)
    {
        if (Book.Find(id) is not { } m) return null;
        var members = MailInfoMembers(id);
        string Text(string name) => members.Find(p => p.Item1 == name).Item2 as string ?? "";
        var tokens = new List<string>();
        foreach (var (name, value) in members)      // a kind without a sign has an empty text, others can follow it
            if (name.StartsWith("token", StringComparison.Ordinal) && value is string { Length: > 0 } token) tokens.Add(token);
        MailWedding wedding = null;
        if (m.Kind == 0x70)
        {
            var card = ReadTicketMail(m).ToDictionary(p => p.Item1, p => p.Item2);
            string Of(string name) => card.TryGetValue(name, out object v) ? v as string ?? "" : "";
            wedding = new MailWedding(Of("groom"), Of("bride"), Of("date"), Of("hall"), card.TryGetValue("cancelMail", out object c) && c is true);
        }
        return new MailLetter(id, Text("sender"), Text("title"), Text("content"), Text("date"))
        {
            Holds = m.HasAttachment(), Slots = (int)members.Find(p => p.Item1 == "binding").Item2,
            Meso = Text("meso"), Merat = Text("merat"), MeratRed = Text("meratRed"), Tokens = tokens,
            FromPlayer = m.Kind is 1 or 2, SenderMenu = m.Kind == 1, Answerable = m.Kind != 3,
            Ad = IsAdMail(m), Product = Text("productName"), Price = IsAdMail(m) ? Thousands(m.AdPrice) : "", SalePrice = IsAdMail(m) ? Thousands(m.AdSalePrice) : "",
            AdSold = IsAdMail(m) && IsAdSoldOut(m), AdExpired = m.AdExpired(ServerTime()), Wedding = wedding,
        };
    }

    /// <summary>The GMS2 movie's mail page takes the three amounts as uint and groups the digits itself, and the GMS2 client's
    /// SetMailInfo (0x140db2370) always hands over the plain numbers; the KMS movie takes finished text. A grouped text given to
    /// the GMS2 page is no number, so a mail with 1,000 or more showed no amount. The loaded movie's own declaration decides.</summary>
    bool AmountsAsNumbers => Host?.ClassParamType("scaleform.ms2.controls.dialog.Mail.MailPageAttached", "setMoney", 2) == "uint";

    /// <summary>The members SetMailInfo hands the movie, in the client's order (none when the mail is not found).</summary>
    public List<(string, object)> MailInfoMembers(long id)
    {
        var info = new List<(string, object)>();
        if (Book.Find(id) is { } m)
        {
            string sender = m.Sender, title = m.Title, content = m.Content;
            if (IsSystemKind(m.Kind))
            {
                sender = Texts.ReplaceObjectAndValueWords(sender);
                title = Texts.ReplaceObjectAndValueWords(title);
                content = Texts.ReplaceObjectAndValueWords(content);
            }
            else if (IsPlayerText(m.Kind))
            {
                // A player's text (the player kinds 1 and 2, an unknown kind) is shown as typed. The movie takes these
                // fields as html, so markup in them would draw as a live link. The client escapes typed text the same
                // way (texttohtml.cpp:708) and its opener checks no host (uicommon.cpp:704-710), so only the server's
                // own text may carry a link.
                sender = MessengerController.Escape(ShownName(sender));
                title = MessengerController.Escape(title);
                content = MessengerController.Escape(content);
            }
            // for the page only: a reply quotes the mail's own text
            if (MailInfo.TemplateKind(m.Kind)) content = Ms2.Formats.World.TouchWords.Shown(content);
            if (m.Kind == 0x70) info.Add(("wedding", Host.Obj(ReadTicketMail(m).ToArray())));
            info.Add(("sender", sender));
            info.Add(("title", title));
            info.Add(("content", content));
            info.Add(("attachment", m.HasAttachment() ? 1 : 0));
            info.Add(("state", StateName(m)));
            info.Add(("binding", BindAttachmentTooltips(m)));
            info.Add(("date", MailTexts.DateString(m.SentTime, Language())));
            long meso = MesoAmount(m), merat = MeratAmount(m), red = MeratRedAmount(m);
            if (AmountsAsNumbers)
            {
                info.Add(("meso", (double)meso));
                info.Add(("merat", (double)merat));
                info.Add(("meratRed", (double)red));
            }
            else
            {
                if (meso > 0) info.Add(("meso", Thousands(meso)));          // FUN_1409404f0
                if (merat > 0) info.Add(("merat", Thousands(merat)));
                if (red > 0) info.Add(("meratRed", Thousands(red)));
            }
            AddTokens(m, info);
            switch (m.Kind)
            {
                case 3:
                    info.Add(("disableReply", true));
                    break;
                case 200:
                    info.Add(("productName", m.AdName));
                    info.Add(("price", m.AdPrice.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                    info.Add(("salePrice", m.AdSalePrice.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                    info.Add(("expired", m.AdExpired(ServerTime()) ? 1 : 0));
                    break;
                default:
                    if (m.Kind >= 1 && m.Kind < 4) info.Add(("visibleUserMailIcon", true));
                    break;
            }
        }
        return info;
    }

    /// <summary>WeddingManager::ReadTicketMail (@0x141b873c0, weddingmanager.cpp:1094) for a kind 0x70 ticket mail: the mail's
    /// xml (CMailInfo::FUN_141b8ecc0, m_str68) is &lt;ms2&gt;&lt;wedding groom bride date package hall cancelMail/&gt;&lt;/ms2&gt;; the members are the
    /// two names, the date as s_common_year_month_day_hour, the hall's map name (GetHallFieldId for the package, hall and
    /// whether the date is at night) and the cancelMail flag. A body that does not parse, or has no such node, gives no
    /// members (the client's empty ASObj).</summary>
    public List<(string, object)> ReadTicketMail(MailInfo m)
    {
        var members = new List<(string, object)>();
        if (string.IsNullOrEmpty(m?.Text68)) return members;      // LoadXmlFromString gives nothing for no text
        System.Xml.Linq.XElement node;
        try { node = System.Xml.Linq.XDocument.Parse(m.Text68).Root?.Element("wedding"); }
        catch (System.Xml.XmlException) { return members; }
        if (node == null || node.Parent.Name.LocalName != "ms2") return members;
        long time = AttrNumber(node, "date");
        int package = (int)AttrNumber(node, "package"), hall = (int)AttrNumber(node, "hall");
        string groom = (string)node.Attribute("groom") ?? "", bride = (string)node.Attribute("bride") ?? "";
        bool cancelMail = AttrBool(node, "cancelMail");
        var tables = Model.Tables;
        int field = tables.WeddingHalls.FieldId(package, hall, WeddingHallTable.IsNight(time));
        var tm = Ms2.Net.MsTime.LocalTm(time);
        members.Add(("groom", ShownName(groom)));
        members.Add(("bride", ShownName(bride)));
        members.Add(("date", Ms2.Quest.ClientFormat.Format(tables.Common("s_common_year_month_day_hour") ?? "", tm.Year, tm.Month, tm.Day, tm.Hour)));
        members.Add(("hall", tables.MapName(field) ?? ""));
        members.Add(("cancelMail", cancelMail));
        return members;
    }

    static long AttrNumber(System.Xml.Linq.XElement e, string name) =>
        long.TryParse((string)e.Attribute(name), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long v) ? v : 0;

    /// <summary>XmlGetAttr(bool) (FUN_1408730a0): ParseBoolW, not empty and holding one of "1oOtT".</summary>
    static bool AttrBool(System.Xml.Linq.XElement e, string name) =>
        (string)e.Attribute(name) is { Length: > 0 } v && v.IndexOfAny("1oOtT".ToCharArray()) >= 0;

    /// <summary>GetMesoAmount (@0x1419e9160): the unclaimed meso range (a begin other than 0, no claim: not IsUnclaimed's
    /// begin above 0) plus the meso benefit (type 0, sub 0).</summary>
    public static long MesoAmount(MailInfo m) => Unclaimed(m.Meso) + Benefit(m, 0, 0);

    /// <summary>GetMeratAmount (@0x1419e9200): the unclaimed merat range plus the merat benefits (type 2, subs 0..3).</summary>
    public static long MeratAmount(MailInfo m) =>
        Unclaimed(m.Meret) + Benefit(m, 2, 0) + Benefit(m, 2, 1) + Benefit(m, 2, 2) + Benefit(m, 2, 3);

    /// <summary>GetMeratRedAmount (@0x1419e9360): the unclaimed red merat range plus the benefit type 8, sub 0.</summary>
    public static long MeratRedAmount(MailInfo m) => Unclaimed(m.RedMeret) + Benefit(m, 8, 0);

    static long Unclaimed(MailRange r) => r.Begin != 0 && r.Claim == 0 ? r.Begin : 0;

    /// <summary>FindBenefit(type, sub) then GetAvailableAmount (0 when used or not found; a negative amount counts).</summary>
    static long Benefit(MailInfo m, int type, int sub) =>
        m.Benefits.FirstOrDefault(b => b.Type == type && b.Sub == sub)?.AvailableAmount ?? 0;

    /// <summary>FUN_1419e9460: the other benefits (not types 2 or 8, sub 0) with an available amount other than 0 (a
    /// negative one shows) as "token1".."tokenN".</summary>
    void AddTokens(MailInfo m, List<(string, object)> info)
    {
        int n = 1;
        foreach (var b in m.Benefits)
        {
            if (b.Type == 2 || b.Type == 8 || b.Sub != 0 || b.AvailableAmount == 0) continue;
            info.Add(($"token{n++}", PriceText(b.Type, b.AvailableAmount)));
        }
    }

    /// <summary>GetMailStateName (@0x1419e7260).</summary>
    static string StateName(MailInfo m)
    {
        if (IsAdMail(m)) return IsAdSoldOut(m) ? "ad" : "ad_attached";
        if (m.Kind == 0x70) return "wedding_invitation";
        return m.HasAttachment() ? "attached" : "non_attached";
    }

    /// <summary>
    /// GetDaysLeftString (@0x1419e95d0): past the expiry 0x80b; under a day 0x809, or for the tooltip 0x80a(hours,
    /// minutes); else 0x807 / 0x808 (tooltip) with the days.
    /// </summary>
    public string DaysLeft(MailInfo m, bool tooltip)
    {
        long now = ServerTime(), expire = m.ExpireTime;
        if (now > expire) return Texts.Common(0x80b);
        var span = TimeSpan.FromSeconds(expire - now);
        if (span.Days < 1)
        {
            if (!tooltip) return Texts.Common(0x809);
            long secs = (long)span.TotalSeconds;
            return Texts.CommonF(0x80a, secs / 3600, secs / 60 % 60);
        }
        return Texts.CommonF(tooltip ? 0x808 : 0x807, span.Days);
    }

    /// <summary>"MailListDialog.{n}": the slot names ClearAttachmentTooltips and BindAttachmentTooltips use ("%s.%d").</summary>
    string SlotName(int n) => $"{TypeName}.{n}";

    /// <summary>
    /// BindAttachmentTooltips (@0x1419e67a0): an ad mail's ads (an item of the ad's id and rarity, its count clamped) or the
    /// attachments not yet received, each as "MailListDialog.{n}" in order (CreateMailItemSlot, an ASSlot of icon type 0x15
    /// in mailitemslot.cpp); the count bound. Each slot keeps its value (m_nValue: the ad's m_n24, the attachment's m_n20) for
    /// <see cref="GetSlotTooltip"/>, which reads it as minutes.
    /// </summary>
    int BindAttachmentTooltips(MailInfo m)
    {
        int n = 0;
        var table = Model.Tables.Items;
        for (int i = 0; i < 5; i++)
        {
            Item item;
            if (IsAdMail(m))
            {
                if (m.Ads[i] is not { } ad) continue;
                item = Item.Create(table, ad.ItemId, ad.Rarity);          // FUN_14052b130(m_n18, m_n20, 0)
                if (item == null) continue;
                item.SetCountClamped(ad.Value1c);
            }
            else
            {
                if (m.Attachments[i] is not { ReceiveTime: 0 } a) continue;
                item = a.Item != null ? InventoryController.ToItem(a.Item, table) : null;
            }
            string key = SlotName(n++);
            Model.ItemSlots[key] = new ItemInfoSlot(key, item, i, 0x15, SlotTooltipFlags);
            slotValues[key] = IsAdMail(m) ? (uint)m.Ads[i].Value24 : (uint)m.Attachments[i].Value20;
        }
        return n;
    }

    /// <summary>The members of a letter's item slot, for a window that draws it; false = no item.</summary>
    public bool SlotMembers(string name, List<(string, object)> members)
    {
        members.Clear();
        return Model != null && Model.ItemSlots.TryGetValue(name, out var slot) && slot.Members(members, Model, Model.ItemSlotSources);
    }

    /// <summary>The flags of the slot tooltip (MailItemSlot::vfunc_0 builds ASTooltip(player, 0x80, 2), mailitemslot.cpp:86).</summary>
    const int SlotTooltipFlags = 0x80;

    readonly Dictionary<string, uint> slotValues = new();           // MailItemSlot::m_nValue by slot name

    /// <summary>MailItemSlot::vfunc_0 (@0x1414725d0, mailitemslot.cpp:84): FUN_1409e25e0 of the slot's item and value, then
    /// SetEnablePuton(""); an empty tooltip when the item gives none, null for a name that is not a mail slot.</summary>
    public override IDictionary<string, object> GetSlotTooltip(string name)
    {
        if (name == null || !slotValues.TryGetValue(name, out uint value) || !Model.ItemSlots.TryGetValue(name, out var slot))
            return base.GetSlotTooltip(name);
        if (slot.Item == null || !Model.HasLocalPlayer) return new AsTooltip();
        var tip = new ItemTooltip(Model, SlotTooltipFlags);
        if (!tip.FillMailSlot(slot.Item, value)) return new AsTooltip();
        tip.SetEnablePuton("");
        return tip.Data;
    }

    /// <summary>ClearAttachmentTooltips (@0x1419e6b70): RemoveMailItemSlot of the five slot names.</summary>
    void ClearAttachmentTooltips()
    {
        if (Host?.Model is not { } model) return;
        for (int i = 0; i < 5; i++) model.UnregisterItemSlot(SlotName(i));
        slotValues.Clear();
    }

    /// <summary>FUN_1419e6c30: the movie's getMailID, atoi'd (0 when empty).</summary>
    long OpenMailId()
    {
        if (Host?.Entity == null) return 0;
        if (Native != null) return Native.OpenId;
        string s = Rt.ToString(Host.Invoke("getMailID")) ?? "";
        return s.Length != 0 ? ReservedWords.Atoi(s) : 0;
    }

    /// <summary>GetSelectedTab (@0x1419e7fd0): m_tab's selectedIndex (-1 without it).</summary>
    int SelectedTab() => Native != null ? Native.Tab : Child("m_tab") is { } bar ? Rt.ToInt32(Host.Get(bar, "selectedIndex")) : -1;

    object Child(string name) => Host?.Entity == null || Native != null ? null : Host.Child(name);

    /// <summary>IsMailInCurrentTab (@0x1419e6ec0).</summary>
    bool InCurrentTab(MailInfo m, int tab) =>
        tab == 1 ? m.Kind >= 1 && m.Kind < 4 : IsSystemKind(m.Kind) || IsAdMail(m);

    /// <summary>
    /// GetTabMails (@0x1419e6d20): the tab's ad mails in book order, then the others by FUN_1406911c0 (the sent time) from
    /// the newest. STILL-OPEN: CRBMultiMap's order of equal times; here the later-added one of a tie comes first, as the
    /// map's tail-to-head walk of an insert-after-equal tree gives.
    /// </summary>
    public List<MailInfo> GetTabMails()
    {
        int tab = SelectedTab();
        var ads = new List<MailInfo>();
        var rest = new List<(long Time, int Order, MailInfo Mail)>();
        int order = 0;
        foreach (var m in Book.Mails)
        {
            if (!InCurrentTab(m, tab)) continue;
            if (IsAdMail(m)) ads.Add(m);
            else rest.Add((m.SentTime, order++, m));
        }
        ads.AddRange(rest.OrderByDescending(r => r.Time).ThenByDescending(r => r.Order).Select(r => r.Mail));
        return ads;
    }

    /// <summary>IsPageValid (@0x1419e6fe0): 0 &lt;= page &lt; ceil(the tab's mail count / 14), counted by kind (the ad
    /// mails not counted).</summary>
    bool IsPageValid(int p)
    {
        int count = 0;
        if (SelectedTab() == 1) for (int k = 1; k < 4; k++) count += Book.CountByKind(k);
        else for (int k = 100; k < 0x71; k++) count += Book.CountByKind(k);
        int pages = (int)MathF.Ceiling(count / 14.0f);
        return p >= 0 && p < pages;
    }

    /// <summary>UpdatePageText (@0x1419e73f0): m_page shows the page + 1.</summary>
    void UpdatePageText()
    {
        if (Host?.Entity != null && Native != null) Native.SetPage(page);
        if (Child("m_page") is { } t) Host.Set(t, "text", (page + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// RefreshMailList (@0x1419e5190): m_list cleaned up, then the page's rows (an expired mail skipped, and its place on
    /// the page not given to another), the open mail's row selected (-1 when not on the page), the counts, the page buttons
    /// and m_checkAll cleared.
    /// </summary>
    public void RefreshMailList(long? shown = null)
    {
        if (Host?.Entity == null) return;
        if (Native != null)
        {
            ShowRows();
            UpdateMailCount();
            Native.SetPageButtons(IsPageValid(page - 1), IsPageValid(page + 1));
            return;
        }
        long open = shown ?? OpenMailId();
        int select = -1;
        if (Child("m_list") is { } list)
        {
            var dp = Host.Get(list, "dataProvider");
            Host.Invoke(dp, "cleanUp");                                 // FUN_1422dd1d0
            var rows = PageRows();
            for (int row = 0; row < rows.Count; row++)
            {
                var r = rows[row];
                Host.Invoke(dp, "push", Host.Obj(
                    ("mailSN", MailTexts.IdText(r.Id)),
                    ("sender", r.Sender),
                    ("content", r.Title),
                    ("date", r.Left),
                    ("dateTooltip", r.LeftTooltip),
                    ("read", r.Read ? 1 : 0),
                    ("attachment", r.Holds ? 1 : 0),
                    ("select", r.Checked ? 1 : 0),
                    ("adMail", r.Ad ? 1 : 0),
                    ("adSoldout", r.AdSold ? 1 : 0),
                    ("adExpired", r.AdExpired ? 1 : 0)));
                if (r.Id == open) select = row;
            }
            Host.Invoke(list, "invalidate");
            Host.Invoke(list, "validateNow");                           // vfunc_24(true)
            Host.Set(list, "selectedIndex", select);
        }
        UpdateMailCount();
        if (Child("m_prev") is { } prev) Host.Set(prev, "enabled", IsPageValid(page - 1));
        if (Child("m_next") is { } next) Host.Set(next, "enabled", IsPageValid(page + 1));
        if (Child("m_checkAll") is { } all) Host.Set(all, "selected", false);
    }

    /// <summary>The rows of the page: the tab's letters 14 at a time, without the expired ones.</summary>
    List<MailRow> PageRows()
    {
        var rows = new List<MailRow>();
        long now = ServerTime();
        int index = -1;
        foreach (var m in GetTabMails())
        {
            index++;
            if (index < page * PageSize) continue;
            if (index >= page * PageSize + PageSize) break;
            if (m.IsExpired(now)) continue;
            checkedMails.TryGetValue(m.Id, out bool sel);
            string sender = m.Sender, title = m.Title;
            if (IsSystemKind(m.Kind))
            {
                sender = Texts.ReplaceObjectAndValueWords(sender);
                title = Texts.ReplaceObjectAndValueWords(title);
            }
            else if (IsPlayerText(m.Kind))
            {
                // the row's sender and title are html too: a player's are shown as typed, as on the mail page
                sender = MessengerController.Escape(ShownName(sender));
                title = MessengerController.Escape(title);
            }
            rows.Add(new MailRow(m.Id, sender, title, DaysLeft(m, false), DaysLeft(m, true), m.IsRead, m.HasAttachment(), sel, IsAdMail(m), IsAdSoldOut(m), m.AdExpired(now)));
        }
        return rows;
    }

    /// <summary>SendMailMode0 (@0x1419e90d0): the list request (u8 0) while the movie is there, and no refresh due. Its second
    /// test, FUN_1422dc430, is UISwfEntity's "movie loaded" flag (m_54): set in UISwfEntityManager just before OnLoadComplete
    /// (uiswfentitymanager.cpp:552) and cleared by Unload (uiswfentity.cpp:249). Both callers (OnLoadComplete and the refresh timer) run only
    /// while the movie is loaded, so it is always true there and the entity check is the whole test.</summary>
    void SendListRequest()
    {
        if (Host?.Entity == null) return;
        Send(new MailListRequest());
        refresh = false;
    }

    /// <summary>SendMailMode2 (@0x1419e61c0): the read mark of a mail not read yet.</summary>
    void SendRead(long id)
    {
        if (Book.Find(id) is not { } m || m.ReadTime != 0) return;
        Send(new MailReadRequest(m.Id));                                // u8 2, i64 GetId
    }

    /// <summary>SendMailMode11 (@0x1419e6290): take what the mail holds, when it holds something (FUN_140690b80).</summary>
    void SendCollect(long id)
    {
        if (Waits || Book.Find(id) is not { } m || !m.HasClaimable(ServerTime())) return;
        Ask(new MailCollectRequest(m.Id), () => AnyLeft(new[] { id }, Claimable));       // u8 0xb, i64 GetId
    }

    bool Claimable(MailInfo m) => m.HasClaimable(ServerTime());

    /// <summary>
    /// FUN_1419e6410 (onRemove): no id gives box 0x23d; an expired ad mail goes at once (u8 0xd, count 1, the id); else
    /// the confirm box (0x235; an ad not sold out 0x236; a mail holding something 0x237) answered by SendMailMode13.
    /// </summary>
    void RemoveOne(long id)
    {
        if (id == 0)
        {
            ShowBox(MessageBoxQueue.Create(0, Texts.Common(0x23d), null, ""));     // FUN_140d73bc0(0x23d, 0, 0, "")
            return;
        }
        if (Book.Find(id) is not { } m) return;
        int str = 0x235;
        if (IsAdMail(m))
        {
            if (m.AdExpired(ServerTime()))
            {
                if (!Waits) AskDelete(new[] { m.Id });
                return;
            }
            if (!IsAdSoldOut(m)) str = 0x236;
        }
        else if (m.HasAttachment()) str = 0x237;
        var box = MessageBoxQueue.Create(1, Texts.Common(str), null, "");
        box.Args.Add(MailTexts.IdText(id));
        box.Callback = OnRemoveAnswer;
        Question(box);
    }

    /// <summary>HasLockedAttachment (@0x1419e74e0): an attachment not received whose item is locked
    /// (CItem::FUN_140528e20: lock state 1, or state 0 before the unlock time).</summary>
    bool HasLockedAttachment(long id)
    {
        if (Book.Find(id) is not { } m) return false;
        long now = ServerTime();
        foreach (var a in m.Attachments)
        {
            if (a == null || a.ReceiveTime > 0) continue;
            if (a.Item is { } e && (e.LockState == 1 || (e.LockState == 0 && now < e.UnlockTime))) return true;
        }
        return false;
    }

    /// <summary>ParseMailIds (@0x1419e7ea0): the ","-split ids the book has; with skipAttached a mail holding something is
    /// left out.</summary>
    List<long> ParseMailIds(string ids, bool skipAttached)
    {
        var res = new List<long>();
        foreach (var s in ids.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            long id = unchecked((long)ReservedWords.ParseUInt64(s));
            if (Book.Find(id) is not { } m) continue;
            if (m.HasAttachment() && skipAttached) continue;
            res.Add(id);
        }
        return res;
    }

    /// <summary>FUN_1419e70c0: one of the ","-split ids is a mail holding something.</summary>
    bool AnyAttached(string ids)
    {
        var parts = ids.Split(',', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return false;
        return parts.Any(s => Book.Find(unchecked((long)ReservedWords.ParseUInt64(s))) is { } m && m.HasAttachment());
    }

    static string Arg0(MessageBoxData d) => d.Args.Count > 0 ? d.Args[0] : "";     // FUN_141a02fd0(0, "")

    // of a drawn window a question that was open while another request went out sends no second one, as its buttons do (Waits)

    /// <summary>SendMailMode13 (@0x1419e7c80): OK deletes the one mail (u8 0xd, count 1, GetId) unless an attachment is
    /// locked (box s_itemlock_mail_remove).</summary>
    bool OnRemoveAnswer(int button, MessageBoxData d)
    {
        if (button != 0 || Native != null && Waits) return true;
        long id = unchecked((long)ReservedWords.ParseUInt64(Arg0(d)));
        if (HasLockedAttachment(id))
        {
            ShowBox(MessageBoxQueue.Create(0, Texts.CommonByKey("s_itemlock_mail_remove"), null, ""));
            return true;
        }
        if (Book.Find(id) is { } m) AskDelete(new[] { m.Id });
        return true;
    }

    void AskDelete(IReadOnlyList<long> ids) => Ask(new MailDeleteRequest(ids), () => AnyLeft(ids, static _ => true));

    /// <summary>SendMailMode18 (@0x1419e7640): OK marks the listed mails read (u8 0x12).</summary>
    bool OnReadListAnswer(int button, MessageBoxData d)
    {
        if (button != 0 || Native != null && Waits) return true;
        var ids = ParseMailIds(Arg0(d), false);
        Ask(new MailReadListRequest(ids), () => AnyLeft(ids, static m => !m.IsRead));
        return true;
    }

    /// <summary>SendMailMode19 (@0x1419e77c0): OK takes what the listed mails hold (u8 0x13).</summary>
    bool OnReceiveListAnswer(int button, MessageBoxData d)
    {
        if (button != 0 || Native != null && Waits) return true;
        var ids = ParseMailIds(Arg0(d), false);
        Ask(new MailCollectListRequest(ids), () => AnyLeft(ids, Claimable));
        return true;
    }

    /// <summary>
    /// FUN_1419e7940: OK deletes the listed mails (u8 0xd); the mails holding something stay out unless the box's check
    /// (FUN_141a02d50, the clicked tag) holds "true"; a locked attachment among them gives box s_itemlock_mail_remove.
    /// </summary>
    bool OnDeleteListAnswer(int button, MessageBoxData d)
    {
        if (button != 0 || Native != null && Waits) return true;
        bool found = (d.ClickedTag ?? "").Contains("true", StringComparison.Ordinal);
        var ids = ParseMailIds(Arg0(d), !found);
        if (ids.Any(HasLockedAttachment))
        {
            ShowBox(MessageBoxQueue.Create(0, Texts.CommonByKey("s_itemlock_mail_remove"), null, ""));
            return true;
        }
        AskDelete(ids);
        return true;
    }

    void ClearChecks()
    {
        checkedMails.Clear();
        if (Child("m_checkAll") is { } all) Host.Set(all, "selected", false);
    }

    /// <summary>vfunc_28 (@0x1419e37d0). Only onSelectMail and onSendMail answer 1; the others run and answer 0.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        bool any = args is { Length: > 0 };   // ASData::SetArgsIfAny
        string Str(int i) => args.Length > i ? Rt.ToString(args[i]) ?? "" : "";
        long AtoiArg() => ReservedWords.Atoi(Str(0));                  // atoi(FUN_1422b8d30())
        long U64Arg(int i) => unchecked((long)ReservedWords.ParseUInt64(Str(i)));
        switch (name.ToLowerInvariant())
        {
            case "onselectmail":
                if (any)
                {
                    long id = AtoiArg();
                    SetMailInfo(id);
                    SendRead(id);
                }
                return true;
            case "onsendmail":
                if (Model.Blocks?.BlockedBox(SendMailAction) == true) return true;
                SendRequested?.Invoke();
                return true;
            case "onselecttab":
                page = 0;
                RefreshMailList();
                SetMailInfo(0);
                UpdatePageText();
                checkedMails.Clear();
                return false;
            case "onrecieveall":
                if (any) SendCollect(AtoiArg());
                return false;
            case "onreply":
                if (any && Book.Find(AtoiArg()) is { } reply) ReplyRequested?.Invoke(reply);
                return false;
            case "onremove":
                if (any) RemoveOne(AtoiArg());
                return false;
            case "onprevpage":
            case "onnextpage":
            {
                int to = name.Equals("onPrevPage", StringComparison.OrdinalIgnoreCase) ? page - 1 : page + 1;
                if (IsPageValid(to))
                {
                    page = to;
                    RefreshMailList();
                    UpdatePageText();
                    ClearChecks();
                }
                return false;
            }
            case "onreadlist":
                if (any) ShowIdsBox(Texts.Common(0x22d), Str(0), OnReadListAnswer);
                return false;
            case "ondeletelist":
                if (any)
                {
                    string ids = Str(0);
                    if (AnyAttached(ids))
                    {
                        var box = MessageBoxQueue.Create(0x19, Texts.Common(0x231), null, "");     // FUN_140d73e40
                        box.SetButtonPreset(1);
                        box.SetCheckbox0(Texts.Common(0x232), false);
                        box.Args.Add(ids);
                        box.Callback = OnDeleteListAnswer;
                        Question(box);
                    }
                    else ShowIdsBox(Texts.Common(0x22e), ids, OnDeleteListAnswer);
                }
                return false;
            case "onreceivelist":
                if (any) ShowIdsBox(Texts.Common(0x22f), Str(0), OnReceiveListAnswer);
                return false;
            case "onclickmailcheckbox":
                if (any) checkedMails[U64Arg(0)] = args.Length > 1 && Rt.ToBoolean(args[1]);
                return false;
            case "onrclickmailsender":
                if (any && Book.Find(U64Arg(0)) is { Kind: 1 })
                {
                    float x = args.Length > 2 ? (float)Rt.ToNumber(args[2]) : 0;
                    float y = args.Length > 3 ? (float)Rt.ToNumber(args[3]) : 0;
                    SenderMenuRequested?.Invoke(RealName(Str(1)), x, y);
                }
                return false;
            case "onbuyad":
                if (any)
                {
                    long adId = U64Arg(0);
                    if (Book.Find(adId) is { } ad) BuyAdRequested?.Invoke(ad);
                    OnBuyAd(adId);
                }
                return false;
        }
        return false;
    }

    /// <summary>
    /// UIMailListDialog::OnBuyAd (@0x1419e8080, uimaillistdialog.cpp:1265-1306) and FUN_1419e8620 (@0x1419e8620, :1310-1321):
    /// checks the player's blue merat balance (CClientPlatformBase::vfunc_40) against the ad's sale price (FUN_1406925a0),
    /// shows lack-merat (CUIService::FUN_141add1f0) if short, else builds a fixed-price currency-3 <see cref="MarketBillParam"/>
    /// with one row per valid ad item and opens the market bill dialog (0x4f17).
    /// </summary>
    public bool OnBuyAd(long mailId)
    {
        if (Book.Find(mailId) is not { } mail) return false;
        long price = mail.AdSalePrice;
        if (!HasMerat(price))
        {
            LackMerat?.Invoke();
            return false;
        }
        const int currency = 3;
        var param = new MarketBillParam
        {
            Type = 3,
            DialogId = UiId,
            Currency = currency,
            Fixed = true,
            FixedPrice = price,
            Buy = (_, _) => ConfirmBuyAd(mailId),
        };
        var items = Model?.Tables?.Items;
        var rowSlots = new List<int>();                                // ASMailAdBillData::SetSlot(i) by bill index
        param.Tooltip = (args, _) => BuildBillTooltip(args, mailId, rowSlots);
        for (int i = 0; i < 5; i++)
        {
            if (mail.Ads[i] is not { } ad) continue;
            if (items?.Get(ad.ItemId) is not { } data) continue;
            rowSlots.Add(i);
            // ASBillData::SetIconFromItem (@0x1409ab990, asbilldata.cpp:141-149): iconPath + itemGrade
            var icon = new List<(string, object)> { ("iconPath", data.IconPath), ("itemGrade", ad.Rarity) };
            param.Rows.Add(new MarketBillRow
            {
                ItemId = ad.ItemId,
                Icon = icon,
                Name = Model.Tables.ItemName(ad.ItemId) ?? "",
                Price = ad.SalePrice,
                PrevPrice = ad.SalePrice,
                PayType = currency,
            });
        }
        OpenMarketBill?.Invoke(param);
        return true;
    }

    /// <summary>
    /// UIMailListDialog::FUN_1419e8b70 (@0x1419e8b70, uimaillistdialog.cpp:769-801): the bill dialog's m_dgTooltip. Nothing while
    /// the dialog is closed or the argument object is nullish; nothing when the mail is gone or the bill index has no row;
    /// otherwise ASTooltip(local player, 0x20, 2).FUN_1409e1770(item id, rank) of the ad in that row's slot.
    /// </summary>
    IDictionary<string, object> BuildBillTooltip(object[] args, long mailId, List<int> rowSlots)
    {
        if (IsClosed || Host?.Entity == null || args == null || args.Length < 2) return null;
        if (Rt.IsNullish(args[0])) return null;
        if (Book.Find(mailId) is not { } mail) return null;
        int row = (int)Rt.ToNumber(args[1]);
        if (row < 0 || row >= rowSlots.Count) return null;
        if (mail.Ads[rowSlots[row]] is not { } ad) return null;
        if (Model is not { HasLocalPlayer: true }) return null;
        return ItemTooltip.ById(Model, 0x20, ad.ItemId, ad.Rarity);
    }

    /// <summary>
    /// UIMailListDialog::FUN_1419e88b0 (@0x1419e88b0, uimaillistdialog.cpp:1325-1351): market bill buy callback for ad mail.
    /// Sends <see cref="MailBuyAdRequest"/> (SendOp::Mail mode 0xc) only while the dialog is open, the mail exists and still has
    /// something claimable (CMailInfo::FUN_140690b80), and merat covers its sale price; if short of merat, calls LackMerat and sends nothing.
    /// </summary>
    bool ConfirmBuyAd(long mailId)
    {
        if (IsClosed || Host?.Entity == null) return true;
        if (Book.Find(mailId) is not { } mail) return true;
        if (!mail.HasClaimable(ServerTime())) return true;
        long price = mail.AdSalePrice;
        if (!HasMerat(price))
        {
            LackMerat?.Invoke();
            return false;
        }
        if (Waits) return true;
        Ask(new MailBuyAdRequest(mail.Id), () => AnyLeft(new[] { mailId }, static m => m.AdSold == 0));
        return true;
    }

    /// <summary>CreateMessageBox(1, text, 0, "") with the ids as its string arg and the answer, then FUN_140d73c60.</summary>
    void ShowIdsBox(string text, string ids, Func<int, MessageBoxData, bool> answer)
    {
        var box = MessageBoxQueue.Create(1, text, null, "");
        box.Args.Add(ids);
        box.Callback = answer;
        Question(box);
    }

    MessageBoxData question;
    /// <summary>One question at a time: the client puts a second box over the first for a second press.</summary>
    void Question(MessageBoxData box)
    {
        if (MessageBoxQueue.Contains(question)) return;
        question = box;
        ShowBox(box);
    }
}
