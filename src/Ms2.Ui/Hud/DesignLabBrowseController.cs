using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Ui.Hud;

/// <summary>
/// The Design Lab's browse dialog of published projects (our feature: the client has no such dialog). It is the mail list movie,
/// uimaillistdialog, because that is the client's list dialog with every part this needs and the client look: a tab bar (the
/// four sorts), a list of one-line rows with three columns (author, project, rating), a pager, a page beside the list for the
/// selected row (author, name, date and a scrolling text) and a row of buttons under the list. The mail parts that do not apply
/// (the check boxes, read all, take all, delete all, write a mail, the page's take and delete buttons) are hidden; the search box,
/// the search buttons and the row actions are the movie's own input and button classes, built as the console builds its row.
/// <para>A tab, a page or a search sends a browse (Ugd 0x28); the answer fills the rows, 10 a page. The selected row's page shows
/// the description and the facts, and its actions: Play (0x29), Rate (0x2A, only after this character's clear of the version and
/// not yet rated, never on an own entry), Report with a reason (0x2B, not on an own entry), Withdraw (0x2C, only an own entry that
/// is not hidden) and for a GM Hide or Unhide (0x2D). Rate and Report swap the actions for their five choices and Cancel. An Ok
/// of a rate, report, withdraw or hide asks for the page again; a refusal shows its notice.</para>
/// </summary>
public sealed class DesignLabBrowseController : UiController
{
    public override string Movie => "uimaillistdialog";
    protected override bool TweenEnabled => true;   // UIMailListDialog ctor: SetTweenEnabled(1) (uimaillistdialog.cpp:330)
    protected override string EntityMethod => "setMailInfo";
    public override string TypeName => "DesignLabBrowseDialog";

    /// <summary>The rows of one page (the server's page size).</summary>
    public const int PageSize = 10;

    /// <summary>Sends a packet; false when it did not go out.</summary>
    public Func<IOutPacket, bool> Send = _ => false;
    /// <summary>Shows a system chat line.</summary>
    public Action<string> SystemMessage = _ => { };
    /// <summary>The player is a GM (the server's GM check decides; this only shows Hide and Unhide).</summary>
    public Func<bool> IsGm = () => false;
    /// <summary>The player character's name (an entry by it is the player's own).</summary>
    public Func<string> MyName = () => "";
    /// <summary>A published project was loaded into the room to play (an Ok of Play), with its entry when it is on the page.</summary>
    public Action<UgdPublishedEntry> Played = _ => { };

    enum Choice { None, Rate, Report }

    UgdBrowseSort sort;
    UgdBrowseSort entriesSort;   // the sort of the page shown; a tab click changes sort before its page comes
    int page, total;
    string search = "";
    IReadOnlyList<UgdPublishedEntry> entries = Array.Empty<UgdPublishedEntry>();
    long selected;
    Choice choice;
    UgdPublishedEntry playing;   // the entry a Play was sent for: a newer page may no longer hold it
    bool building;
    object searchBox;

    public UgdBrowseSort Sort => sort;
    public int Page => page;
    public int Pages => Math.Max(1, (total + PageSize - 1) / PageSize);
    public string SearchText => search;
    public IReadOnlyList<UgdPublishedEntry> Entries => entries;
    public long Selected => selected;

    object Child(string name) => Host?.Entity == null ? null : Host.Child(name);

    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        building = true;
        try { Build(); }
        finally { building = false; }
        sort = UgdBrowseSort.Newest; page = 0; total = 0; search = ""; selected = 0; choice = Choice.None; playing = null;
        entriesSort = UgdBrowseSort.Newest;
        entries = Array.Empty<UgdPublishedEntry>();
        Fill();
        ShowSelected();
        Request(sort, 0);
    }

    object New(string cls)
    {
        object o = null;
        Host.RT.Guard("design lab browse " + cls, () => o = Host.RT.Construct(Host.RT.GetClass(cls), Array.Empty<object>()));
        return o;
    }

    object Button(object parent, string label, double x, double y, double scaleX, double scaleY, Action click)
    {
        var b = New("export_btn_type_a");
        if (b == null) return null;
        Host.Set(b, "x", x); Host.Set(b, "y", y);
        Host.Set(b, "scaleX", scaleX); Host.Set(b, "scaleY", scaleY);
        Host.Set(b, "label", label);
        Host.Invoke(b, "addEventListener", "click",
            (Func<object[], object>)(_ => { Host.RT.Guard("design lab browse " + label, click); return null; }), false, 0, false);
        Host.Invoke(parent, "addChild", b);
        return b;
    }

    void Hide(object o) { if (o != null) Host.Set(o, "visible", false); }

    /// <summary>The mail parts turned into the browse dialog's: the title, the four sort tabs, the column heads, the search row.</summary>
    void Build()
    {
        var entity = Host.Entity;
        if (Child("m_title") is { } title) Host.Set(title, "text", GameMakerText.BrowseTitle);
        if (Child("m_tab") is { } bar)
        {
            var dp = Host.Get(bar, "dataProvider");
            if (!Rt.IsNullish(dp)) Host.Invoke(dp, "cleanUp");
            foreach (var s in GameMakerText.Sorts) Host.Invoke(dp, "push", Host.Obj(("label", s)));
            // the bar draws a tab only while its width is strictly past the tab's end plus the spacing (197 = two 97-wide mail
            // tabs, 1 apart): widen it to hold every sort
            Host.Set(bar, "width", GameMakerText.Sorts.Length * TabWidth + 1);
            Host.Invoke(bar, "invalidate");
            Host.Invoke(bar, "validateNow");
            Host.Set(bar, "selectedIndex", 0);
            // the mail's unread count badge on each tab (the mail dialog hides it by its count call, which never runs here)
            for (int i = 0; i < GameMakerText.Sorts.Length; i++)
                if (Host.Invoke(bar, "getButtonAt", (double)i) is { } tab) Hide(Host.Invoke(tab, "getChildByName", "count"));
        }
        // the column heads are the movie's unnamed text fields over the list's head band (sender at x 33, title at x 166, time left at x 320)
        for (int i = 0, n = Rt.ToInt32(Host.Get(entity, "numChildren")); i < n; i++)
        {
            if (Host.Invoke(entity, "getChildAt", (double)i) is not AsDisplayObject ch || ch.Class.Name != "flash.text.TextField") continue;
            double x = Rt.ToNumber(Host.Get(ch, "x")), y = Rt.ToNumber(Host.Get(ch, "y"));
            if (y < 95 || y > 115) continue;
            Host.Set(ch, "text", x < 100 ? GameMakerText.AuthorHead : x < 300 ? GameMakerText.ProjectHead : GameMakerText.RatingHead);
        }
        Hide(Child("m_checkAll"));
        Hide(Child("m_sendMail"));
        var readAll = Child("m_readAll");
        double sx = readAll == null ? 0.8 : Rt.ToNumber(Host.Get(readAll, "scaleX")), sy = readAll == null ? 1 : Rt.ToNumber(Host.Get(readAll, "scaleY"));
        double rowY = readAll == null ? 626 : Rt.ToNumber(Host.Get(readAll, "y"));
        Hide(readAll); Hide(Child("m_receiveAll")); Hide(Child("m_deleteAll"));
        searchBox = New("export_input_text_common");
        if (searchBox != null)
        {
            Host.Set(searchBox, "name", "m_inputSearch");
            Host.Set(searchBox, "x", 14); Host.Set(searchBox, "y", rowY + 6);
            double w = Rt.ToNumber(Host.Get(searchBox, "width"));
            if (w > 0) Host.Set(searchBox, "scaleX", Rt.ToNumber(Host.Get(searchBox, "scaleX")) * SearchBoxWidth / w);
            Host.Set(searchBox, "maxChars", GameMakerText.MaxSearch);
            Host.Invoke(entity, "addChild", searchBox);
        }
        Button(entity, GameMakerText.Search, 14 + SearchBoxWidth + 8, rowY, sx, sy, RunSearch);
        Button(entity, GameMakerText.Clear, 14 + SearchBoxWidth + 8 + 110, rowY, sx, sy, ClearSearch);
    }

    const double SearchBoxWidth = 260, TabWidth = 98;

    void RunSearch()
    {
        string text = searchBox == null ? "" : Rt.ToString(Host.Get(searchBox, "text"));
        string t = GameMakerText.CleanSearch(text);
        if (t == null) { SystemMessage(GameMakerText.SearchRule); return; }
        search = t;
        selected = 0;
        Request(sort, 0);
    }

    void ClearSearch()
    {
        if (searchBox != null) Host.Set(searchBox, "text", "");
        search = "";
        selected = 0;
        Request(sort, 0);
    }

    void Request(UgdBrowseSort s, int p) => Send(new UgdBrowseRequest(s, p, search));

    /// <summary>Streamer mode switched: the page's rows and the selected entry again.</summary>
    public override void OnStreamerModeChanged()
    {
        if (IsClosed || Host?.Entity == null) return;
        Fill();
        ShowSelected();
    }

    /// <summary>The rows of the page in the mail list's rows: author, project (hidden marked, and greyed), rating.</summary>
    void Fill()
    {
        int select = -1;
        if (Child("m_list") is { } list)
        {
            var dp = Host.Get(list, "dataProvider");
            Host.Invoke(dp, "cleanUp");
            for (int i = 0; i < entries.Count && i < PageSize; i++)
            {
                var e = entries[i];
                string rating = GameMakerText.Rating(e.RatingCount, e.Average100);
                Host.Invoke(dp, "push", Host.Obj(
                    ("mailSN", e.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    ("sender", MessengerController.Escape(ShownName(e.Author))),
                    ("content", MessengerController.Escape(GameMakerText.EntryName(e))),
                    ("date", rating),
                    ("dateTooltip", rating),
                    ("read", e.Hidden ? 1 : 0),
                    ("attachment", 0), ("select", 0), ("adMail", 0), ("adSoldout", 0), ("adExpired", 0)));
                if (e.Id == selected) select = i;
            }
            Host.Invoke(list, "invalidate");
            Host.Invoke(list, "validateNow");
            // the rows are not mails: no check box (the renderer shows one for every row with an id)
            for (int i = 0; i < PageSize; i++)
                if (Host.Invoke(list, "getRendererAt", (double)i) is { } r && !Rt.IsNullish(r)) Hide(Host.Get(r, "m_checkbox"));
            building = true;
            try { Host.Set(list, "selectedIndex", select); }
            finally { building = false; }
        }
        if (select < 0) selected = 0;
        if (Child("m_prev") is { } prev) Host.Set(prev, "enabled", page > 0);
        if (Child("m_next") is { } next) Host.Set(next, "enabled", page + 1 < Pages);
        if (Child("m_page") is { } t) Host.Set(t, "text", (page + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    UgdPublishedEntry Find(long id)
    {
        foreach (var e in entries) if (e.Id == id) return e;
        return null;
    }

    /// <summary>The entry is the player's: one on a shown own list, or one its character wrote (an empty author is no one's).</summary>
    public bool IsOwn(UgdPublishedEntry e) =>
        entriesSort == UgdBrowseSort.Mine || !string.IsNullOrEmpty(e.Author) && string.Equals(e.Author, MyName() ?? "", StringComparison.OrdinalIgnoreCase);

    /// <summary>The actions of an entry's page, in their order.</summary>
    public IReadOnlyList<string> ActionsOf(UgdPublishedEntry e)
    {
        var a = new List<string> { GameMakerText.Play };
        bool own = IsOwn(e);
        if (!own && e.ClearedByMe && e.MyScore == 0) a.Add(GameMakerText.Rate);
        if (!own) a.Add(GameMakerText.Report);
        if (own && !e.Hidden) a.Add(GameMakerText.Withdraw);
        if (IsGm()) a.Add(e.Hidden ? GameMakerText.Unhide : GameMakerText.Hide);
        return a;
    }

    /// <summary>The page beside the list: the mail page with the selected entry, its own buttons hidden and the entry's actions (or a
    /// choice of score or reason) built in their place; the empty page with our line when nothing is selected.</summary>
    void ShowSelected()
    {
        if (Host?.Entity == null) return;
        var e = Find(selected);
        if (e == null)
        {
            choice = Choice.None;
            Host.Invoke("setMailInfo", Host.Obj());
            EmptyLine(entries.Count == 0 ? GameMakerText.NoEntries : GameMakerText.PickEntry);
            return;
        }
        Host.Invoke("setMailInfo", Host.Obj(
            ("state", "normal"),
            ("sender", MessengerController.Escape(ShownName(e.Author))),
            ("title", MessengerController.Escape(GameMakerText.EntryName(e))),
            ("date", GameMakerText.Date(e.Published)),
            ("content", string.Join("<br>", GameMakerText.EntryLines(e).Select(MessengerController.Escape))),
            ("attachment", 0), ("disableReply", 1), ("visibleUserMailIcon", false)));
        var pageObj = PageObject();
        if (pageObj == null) return;
        var ok = Host.Get(pageObj, "ok");
        double y = ok == null || Rt.IsNullish(ok) ? 460 : Rt.ToNumber(Host.Get(ok, "y"));
        Hide(ok); Hide(Host.Get(pageObj, "remove"));
        if (choice == Choice.None)
        {
            var actions = ActionsOf(e);
            for (int i = 0; i < actions.Count; i++)
            {
                string label = actions[i];
                Button(pageObj, label, PageLeft + i * ActionStep, y, ActionScale, ActionScale, () => Act(label));
            }
            return;
        }
        var ask = New("export_label_title");
        if (ask != null)
        {
            Host.Set(ask, "x", PageLeft); Host.Set(ask, "y", y - 28);
            Host.Set(ask, "scaleX", 0.8); Host.Set(ask, "scaleY", 0.8);
            if (Host.Get(ask, "textField") is { } tf) Host.Set(tf, "width", 500);
            Host.Set(ask, "text", choice == Choice.Rate ? GameMakerText.RateAsk : GameMakerText.ReportAsk);
            Host.Invoke(pageObj, "addChild", ask);
        }
        for (int i = 0; i < 5; i++)
        {
            byte v = (byte)(i + 1);
            string label = choice == Choice.Rate ? v.ToString(System.Globalization.CultureInfo.InvariantCulture) : GameMakerText.Reasons[i];
            Button(pageObj, label, PageLeft + i * ChoiceStep, y, ChoiceScale, ActionScale, () => Choose(v));
        }
        Button(pageObj, GameMakerText.Cancel, PageLeft + 5 * ChoiceStep, y, ChoiceScale, ActionScale, () => { choice = Choice.None; ShowSelected(); });
    }

    const double PageLeft = 10, ActionStep = 88, ActionScale = 0.8, ChoiceStep = 72, ChoiceScale = 0.64;

    object PageObject()
    {
        if (Child("m_contents") is not { } contents || Rt.ToInt32(Host.Get(contents, "numChildren")) == 0) return null;
        return Host.Invoke(contents, "getChildAt", 0.0);
    }

    /// <summary>The empty page's line (the mail movie's "no mail selected" text field) set to ours.</summary>
    void EmptyLine(string text)
    {
        if (PageObject() is not { } empty) return;
        for (int i = 0, n = Rt.ToInt32(Host.Get(empty, "numChildren")); i < n; i++)
            if (Host.Invoke(empty, "getChildAt", (double)i) is AsDisplayObject ch && ch.Class.Name == "flash.text.TextField")
                Host.Set(ch, "text", text);
    }

    void Act(string label)
    {
        var e = Find(selected);
        if (e == null) return;
        switch (label)
        {
            case GameMakerText.Play: playing = e; Send(new UgdPlayRequest(e.Id)); break;
            case GameMakerText.Rate:
            case GameMakerText.Report:
                choice = label == GameMakerText.Rate ? Choice.Rate : Choice.Report;
                ShowSelected();
                break;
            case GameMakerText.Withdraw: Send(new UgdWithdrawRequest(e.Id)); break;
            case GameMakerText.Hide: Send(new UgdHideRequest(e.Id, true)); break;
            case GameMakerText.Unhide: Send(new UgdHideRequest(e.Id, false)); break;
        }
    }

    void Choose(byte v)
    {
        var e = Find(selected);
        var c = choice;
        choice = Choice.None;
        if (e != null)
        {
            if (c == Choice.Rate) Send(new UgdRateRequest(e.Id, v));
            else if (c == Choice.Report) Send(new UgdReportRequest(e.Id, (UgdReportReason)v));
        }
        ShowSelected();
    }

    /// <summary>The answer of a published sub (0x28-0x2D). A browse fills the page; an Ok of a rate, report, withdraw or hide asks for
    /// the page again (the server's own line says what changed); a refusal shows its notice; an unreadable answer changes nothing.</summary>
    public void OnReply(UgdReply r)
    {
        if (r.Malformed) { SystemMessage(GameMakerText.Unreadable); return; }
        if (!r.Ok) { SystemMessage(GameMakerText.For(r)); return; }
        switch (r.Sub)
        {
            case UgdSub.Browse:
                sort = entriesSort = r.Sort;
                page = Math.Max(0, r.Page);
                total = Math.Max(0, r.Total);
                entries = r.Entries;
                if (Host?.Entity == null) return;
                if (Child("m_tab") is { } bar && Rt.ToInt32(Host.Get(bar, "selectedIndex")) != (int)sort && (int)sort < GameMakerText.Sorts.Length)
                {
                    building = true;
                    try { Host.Set(bar, "selectedIndex", (int)sort); }
                    finally { building = false; }
                }
                if (Find(selected) == null) { selected = 0; choice = Choice.None; }
                Fill();
                ShowSelected();
                break;
            case UgdSub.Play:
                if (playing?.Id == r.Id) Played(playing);
                else if (Find(r.Id) is { } shown) Played(shown);
                playing = null;
                break;
            case UgdSub.Rate:
            case UgdSub.Report:
            case UgdSub.Withdraw:
            case UgdSub.Hide:
                Request(sort, page);
                break;
        }
    }

    public override bool OnCallback(string name, object[] args)
    {
        string Str(int i) => args is { Length: > 0 } && args.Length > i ? Rt.ToString(args[i]) ?? "" : "";
        switch (name.ToLowerInvariant())
        {
            case "onselectmail":
                if (building) return true;
                long.TryParse(Str(0), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long id);
                if (id != selected) choice = Choice.None;
                selected = Find(id) == null ? 0 : id;
                ShowSelected();
                return true;
            case "onselecttab":
            {
                if (building) return false;
                int i = Child("m_tab") is { } bar ? Rt.ToInt32(Host.Get(bar, "selectedIndex")) : 0;
                if (i < 0 || i >= GameMakerText.Sorts.Length) return false;
                sort = (UgdBrowseSort)i;
                selected = 0;
                choice = Choice.None;
                Request(sort, 0);
                return false;
            }
            case "onprevpage":
            case "onnextpage":
            {
                int to = name.Equals("onPrevPage", StringComparison.OrdinalIgnoreCase) ? page - 1 : page + 1;
                if (to >= 0 && to < Pages) Request(sort, to);
                return false;
            }
            // the mail page's own buttons are hidden; their calls (and the mail list's) do nothing here
            case "onrecieveall":
            case "onreply":
            case "onremove":
            case "onreadlist":
            case "ondeletelist":
            case "onsendmail":
                return true;
        }
        return false;
    }

    // ---- the live run's hands ----

    /// <summary>Clicks the nth button with the label on the dialog or the selected entry's page. False when there is none.</summary>
    public bool ClickLabelScripted(string label, int nth = 0)
    {
        if (Host?.Entity == null) return false;
        int seen = 0;
        foreach (var parent in new[] { Host.Entity, PageObject() })
        {
            if (parent == null) continue;
            for (int i = 0, n = Rt.ToInt32(Host.Get(parent, "numChildren")); i < n; i++)
            {
                if (Host.Invoke(parent, "getChildAt", (double)i) is not AsDisplayObject ch || ch.Class.Name != "export_btn_type_a") continue;
                if (!Rt.ToBoolean(Host.Get(ch, "visible")) || Rt.ToString(Host.Get(ch, "label")) != label || seen++ != nth) continue;
                Host.Invoke(ch, "dispatchEvent", Host.RT.Construct(Host.RT.GetClass("flash.events.MouseEvent"), new object[] { "click" }));
                return true;
            }
        }
        return false;
    }

    /// <summary>The live run's hands: types into the search box.</summary>
    public bool TypeSearchScripted(string text)
    {
        if (searchBox == null) return false;
        Host.Set(searchBox, "text", text);
        return true;
    }

    /// <summary>The live run's hands: picks a sort tab as a click on it would.</summary>
    public bool SelectTabScripted(int index)
    {
        if (Child("m_tab") is not { } bar || index < 0 || index >= GameMakerText.Sorts.Length) return false;
        Host.Set(bar, "selectedIndex", index);
        return true;
    }

    /// <summary>The live run's hands: selects the nth row of the page as a click on it would.</summary>
    public bool SelectRowScripted(int row)
    {
        if (Child("m_list") is not { } list || row < 0 || row >= entries.Count) return false;
        Host.Set(list, "selectedIndex", row);
        return true;
    }

    /// <summary>The live run's hands: the pager's previous or next button.</summary>
    public bool PageScripted(bool next)
    {
        if (Child(next ? "m_next" : "m_prev") is not { } b) return false;
        Host.Invoke(b, "dispatchEvent", Host.RT.Construct(Host.RT.GetClass("flash.events.MouseEvent"), new object[] { "click" }));
        return true;
    }
}
