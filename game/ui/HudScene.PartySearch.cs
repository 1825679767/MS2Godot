using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The party search listing: UIPartySearchDialog (0x4eda, movie uipartysearchdialog, game menu entry 25 "partysearch") and its
/// register window UIPartySearchRegisterDialog (0x4edb), over the party book's listing state (the PartySearch packets, 0xBB in
/// and 0x6E out). The book's notices and boxes are the common strings shown by CPartyManager (ShowSystemNotice and
/// ShowMessageBox); the register controller is kept, as its m_190 (the last title and check) outlives the window.
/// </summary>
public partial class HudScene
{
    /// <summary>The blocked action of the register window's open (uipartysearchregisterdialog.cpp:133).</summary>
    const int PartySearchRegisterAction = 0xe;
    PartySearchDialogController partySearch;
    MovieDialog partySearchMovie;
    PartySearchRegisterDialogController partySearchRegister;
    MovieDialog partySearchRegisterMovie;
    Action unwatchPartySearch;

    bool PartySearchOpen => partySearch != null && !partySearch.IsClosed;
    bool PartySearchRegisterOpen => partySearchRegister != null && !partySearchRegister.IsClosed;

    /// <summary>The party book's sends and UI calls for the listing; once per scene, after <see cref="WatchParty"/>.</summary>
    void WatchPartySearch()
    {
        if (partyBook == null || unwatchPartySearch != null) return;
        var book = partyBook;
        var t = (menuModel ??= NewModel()).Tables;
        book.Send = PartySend;
        book.PlaySound = PartySound;
        Action<int, object[]> notice = (id, args) =>
            SystemNoticeText(args is { Length: > 0 } ? Ms2.Quest.ClientFormat.Format(t.Common(id), args) : t.Common(id));
        Action<int> box = id => MessageBoxQueue.Show(MessageBoxQueue.Create(0, t.Common(id), null, ""));
        Action<string> boxByKey = key => MessageBoxQueue.Show(MessageBoxQueue.Create(0, t.Common(key) ?? "", null, ""));
        Action<int, int> line = (id, kind) => ChatLog.AddSystemLine(t.Common(id), kind);
        book.Notice += notice; book.Box += box; book.BoxByKey += boxByKey; book.ChatLine += line;
        unwatchPartySearch = () =>
        {
            book.Notice -= notice; book.Box -= box; book.BoxByKey -= boxByKey; book.ChatLine -= line;
            partySearch?.Detach();
            partySearchRegister?.Detach();
        };
    }

    void TogglePartySearch()
    {
        if (PartySearchOpen) partySearch.Close();
        else OpenPartySearch();
    }

    /// <summary>OpenDialog(0x4eda): the search window, one search sent after its delay (Tick).</summary>
    void OpenPartySearch()
    {
        if (!PartySearchOpen && !PartySearchDialogController.CanOpen(id => Ms2Godot.Net.LiveSession.Instance?.ContentShutdown.IsShutdown(id) == true, id => SystemNoticeText(hudModel.Tables.Common(id) ?? ""))) return;
        if (GuideRefusesOpen("PartySearchDialog")) return;
        if (PartySearchOpen || partyBook == null) return;
        WatchPartySearch();
        if (partySearchMovie != null) { partySearchMovie.Host.Unload(); partySearchMovie.QueueFree(); partySearchMovie = null; }
        var t = (menuModel ??= NewModel()).Tables;
        var live = Ms2Godot.Net.LiveSession.Instance;
        partySearch?.Detach();
        var c = new PartySearchDialogController(partyBook)
        {
            Common = t.Common,
            PlayerCharId = () => live?.CharacterId ?? PartyFixture.SelfCharacterId,
            PlayerName = () => hudModel.HasLocalPlayer ? hudModel.Player.Name : null,
            CheckSearchText = text => PartyTextChecker().CheckPartySearchText(text, out var msg) == 0 ? null : msg ?? "",
            Notice = id => SystemNoticeText(t.Common(id)),
            Whisper = ChatLog.Whisper,
            OpenRegister = OpenPartySearchRegister,
            ChiefMenu = (x, y, account, charId, name) => { EnsurePopupMenu().OpenForPartySearch(x, y, account, charId, name, hudModel.HasLocalPlayer ? hudModel.Player : null); },
            CloseRegister = () => { if (PartySearchRegisterOpen) partySearchRegister.Close(); },
        };
        var m = NewPartySearchView(c);
        c.Unloaded += () =>
        {
            if (partySearch != c) return;       // the next window has its own
            partySearchMovie?.Host.Unload();
            partySearchMovie?.QueueFree();
            partySearchMovie = null;
        };
        partySearch = c; partySearchMovie = m;
        GD.Print($"party search: load={m.Loaded}");
        uiRoot.AddChild(m);
    }

    /// <summary>OpenDialog(0x4edb) from the search window's register button; the controller is made once and kept. Its open
    /// (vfunc_73, uipartysearchregisterdialog.cpp:133) first shows the box of a blocked action 0xe and stays shut.</summary>
    void OpenPartySearchRegister()
    {
        if (PartySearchRegisterOpen || partyBook == null) return;
        if (Ms2Godot.Net.LiveSession.Instance?.Blocks.BlockedBox(PartySearchRegisterAction) == true) return;
        var t = (menuModel ??= NewModel()).Tables;
        if (partySearchRegister == null)
        {
            var c = new PartySearchRegisterDialogController(partyBook)
            {
                ComboValues = t.PartySearchRegisterComboValues,
                Common = t.Common,
                CheckTitle = title => PartyTextChecker().CheckPartyRecruitTitle(title, out var msg) == 0 ? null : msg ?? "",
                SearchDialogOpen = () => PartySearchOpen,
            };
            c.Unloaded += () => { partySearchRegisterMovie?.Host.Unload(); partySearchRegisterMovie?.QueueFree(); partySearchRegisterMovie = null; };
            partySearchRegister = c;
        }
        if (partySearchRegisterMovie != null) { partySearchRegisterMovie.Host.Unload(); partySearchRegisterMovie.QueueFree(); }
        partySearchRegisterMovie = NewPartyRegisterView(partySearchRegister);
        uiRoot.AddChild(partySearchRegisterMovie);
    }

    /// <summary>--uigen-open partysearch[register]: the search window offline on a local book (sends logged), its delayed
    /// search answered with a fixture page of listings, for the gallery (no server).</summary>
    void OpenPartySearchShot()
    {
        partyBook ??= new PartyBook();
        OpenPartySearch();
        var page = new PartyRecruit[5];
        for (int i = 0; i < page.Length; i++)
            page[i] = new PartyRecruit
            {
                Id = 100 + i, PartyId = 10 + i, Title = "Fixture listing " + (i + 1), AutoJoin = i % 2 == 0,
                MemberCount = 1 + i % 4, MaxMembers = 4, LeaderAccountId = 200 + i, LeaderCharacterId = 300 + i,
                LeaderName = "Leader" + (i + 1), Created = 1_700_000_000 + i * 60,
            };
        partyBook.Apply(new PartySearchResults(page));
    }

    /// <summary>Scripted live run: the open state, the list rows and the own listing, for the log.</summary>
    public string PartySearchText()
    {
        var b = partyBook;
        if (b == null) return "no party book";
        var rows = string.Join(",", b.Results.Select(r => r.Title + "/" + r.LeaderName + "/" + r.MemberCount + "of" + r.MaxMembers));
        return $"search open {PartySearchOpen}, register open {PartySearchRegisterOpen}, own listing {(b.Recruitment.IsEmpty ? "none" : b.Recruitment.Title + "/" + b.Recruitment.MaxMembers + "/" + b.Recruitment.AutoJoin)}, results [{rows}]";
    }

    /// <summary>Scripted live run: the game menu's "partysearch" entry.</summary>
    public bool PartySearchOpenScripted()
    {
        if (!PartySearchOpen) OpenPartySearch();
        return PartySearchOpen;
    }

    /// <summary>Scripted live run: the register button (onClickRegisterMemeberSearch), then the title typed into the register
    /// window and its register button.</summary>
    public bool PartySearchRegisterScripted(string title, bool autoJoin, bool modify)
    {
        if (!PartySearchOpen) return false;
        partySearch.OnCallback(modify ? "onClickRegisterMemeberSearchModify" : "onClickRegisterMemeberSearch", Array.Empty<object>());
        if (!PartySearchRegisterOpen || partySearchRegister.Host?.Entity == null) return false;
        var h = partySearchRegister.Host;
        if (modify) return true;                // with an own listing the register button is disabled: the window only shows it and removes
        if (partySearchRegister.Native is PartyRegisterState own)
        {
            own.Input.SetText(title);
            if (own.AutoJoin != autoJoin) own.PickAutoJoin();
            own.PickDo();
            return true;
        }
        h.Set(h.Child("m_inputTitle"), "text", title);
        h.Set(h.Child("m_checkAllowAutoJoin"), "selected", autoJoin);
        partySearchRegister.OnRegisterClicked();
        return true;
    }

    /// <summary>Scripted live run: the register window's fields (title, enabled flags of the title, register and remove buttons).</summary>
    public string PartySearchRegisterText()
    {
        if (!PartySearchRegisterOpen || partySearchRegister.Host?.Entity == null) return "register window closed";
        if (partySearchRegister.Native is PartyRegisterState own)
            return $"title '{own.Title}' enabled {!own.Listed}, register visible {!own.Listed}, remove visible {own.Listed}";
        var h = partySearchRegister.Host;
        string En(string n) => Ms2.Avm2.Rt.ToBoolean(h.Get(h.Child(n), "enabled")).ToString();
        string Vis(string n) => Ms2.Avm2.Rt.ToBoolean(h.Get(h.Child(n), "visible")).ToString();      // vfunc_4 shows or hides
        return $"title '{Ms2.Avm2.Rt.ToString(h.Get(h.Child("m_inputTitle"), "text"))}' enabled {En("m_inputTitle")}, register visible {Vis("m_btnRegister")}, remove visible {Vis("m_btnRemove")}";
    }

    /// <summary>Scripted live run: the register window's remove button and its box's yes.</summary>
    public bool PartySearchRemoveScripted()
    {
        if (!PartySearchOpen) return false;
        partySearch.OnCallback("onClickRegisterMemeberSearchModify", Array.Empty<object>());
        if (!PartySearchRegisterOpen) return false;
        partySearchRegister.OnRemoveClicked();
        return true;
    }

    /// <summary>Scripted live run: a row's button of the listing whose title matches: join, whisper, invite or the chief name's right click.</summary>
    public bool PartySearchRowScripted(string title, string action)
    {
        if (!PartySearchOpen || partyBook == null) return false;
        var r = partyBook.Results.FirstOrDefault(x => x.Title == title);
        if (r == null) return false;
        switch (action)
        {
            case "join": return partySearch.OnCallback("onClickPartyJoin", new object[] { r.Id.ToString() });
            case "whisper": return partySearch.OnCallback("onClickWhisper", new object[] { r.LeaderName });
            case "invite": return partySearch.OnCallback("onClickPartyInvite", new object[] { r.LeaderName });
            case "chief": partySearch.RightClickChiefShot(r.Id); return true;
        }
        return false;
    }

    /// <summary>Scripted live run: the refresh button.</summary>
    public bool PartySearchRefreshScripted() => PartySearchOpen && partySearch.OnCallback("onClickRefresh", new object[] { "" });

    Ms2.Formats.Text.BanTextChecker PartyTextChecker() =>
        partyNameChecker ??= Ms2.Formats.Text.BanTextChecker.FromPacks(assets.Packs, assets.Language);

    /// <summary>The search window's vfunc_15 (the delayed search) each frame while it is open.</summary>
    void TickPartySearch()
    {
        if (PartySearchOpen) partySearch.Tick();
    }

    /// <summary>Return goes to the open register or search window's onProcessKey (their Escape is the key walk's), each only
    /// while it is the top dialog of its layer (GetTopEntity(m_e0) == this: uipartysearchregisterdialog.cpp:219,
    /// uipartysearchdialog.cpp:411).</summary>
    bool PartySearchKeys(InputEventKey k)
    {
        if (PartySearchRegisterOpen && ViewShown(partySearchRegisterMovie) && DialogGates.IsTop(MovieDialog.Live, partySearchRegister))
        {
            if (k.Keycode is Key.Enter or Key.Tab) { partySearchRegister.Key(k.Keycode != Key.Tab); return true; }
        }
        if (PartySearchOpen && ViewShown(partySearchMovie) && DialogGates.IsTop(MovieDialog.Live, partySearch))
        {
            if (k.Keycode == Key.Enter) return partySearch.EnterKey();
        }
        return false;
    }
}
