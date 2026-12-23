using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The mentoring windows: UIMentoringDialog (0x4f4b, movie uimentoringdialog) as <see cref="MentoringDialogController"/> and
/// UIInviteMentoringDialog (0x4f4c, movie uiinvitementoringdialog) as <see cref="InviteMentoringDialogController"/>, over the session's
/// CMentoringManager (<see cref="MentoringBook"/>) and the mentoring event value. The controllers are made once and kept (the game
/// menu's count reads the mentoring dialog, uigamemenudialog.cpp:1367); a movie is made on each open. Openers: the game menu's
/// mentoring entry (FUN_14193c930: the Mentor u8 9 request, the dialog shown on the manager's mode 9 answer), and the dialog's
/// invite buttons for the invite window, placed beside it.
/// STILL-OPEN: the manager's CharacterName (the character list dialog's names, class 0x4ef1) has no source in the game scene, so the
/// game menu's waiting-role notices give the candidate line. The content shutdown list is the session's (<see cref="Ms2Godot.Net.LiveSession.ContentShutdown"/>).
/// </summary>
public partial class HudScene
{
    MentoringDialogController mentoring;
    MovieDialog mentoringMovie;
    InviteMentoringDialogController inviteMentoring;
    MovieDialog inviteMentoringMovie;
    Action unwatchMentoring;

    bool MentoringOpen => mentoring != null && !mentoring.IsClosed && mentoringMovie != null;
    bool InviteMentoringOpen => inviteMentoring != null && !inviteMentoring.IsClosed && inviteMentoringMovie != null;
    /// <summary>Whether the mentoring window is up (the live run's check).</summary>
    public bool MentoringOpenScripted => MentoringOpen;
    /// <summary>Whether the invite window is up (the live run's check).</summary>
    public bool InviteMentoringOpenScripted => InviteMentoringOpen;

    /// <summary>The mentoring dialog's C++ side, made once (CUIService keeps the dialog object the menu count and the manager reach).</summary>
    MentoringDialogController Mentoring()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (mentoring == null)
        {
            var c = new MentoringDialogController
            {
                BoundModel = hudModel,
                Config = hudModel.Tables.Mentoring,
                IsShutdown = id => Ms2Godot.Net.LiveSession.Instance?.ContentShutdown.IsShutdown(id) == true,
                Notice = SystemNoticeText,                                   // FUN_141275260(text, 1, 1)
                ToggleShopTab = ToggleShopTab,
                PartyInvite = name => Ms2.Net.Packets.PartyBook.SendInvite(name, PartySend, PartySound),   // CPartyManager::SendPartyMode1
                ProfilePath = (id, picture) => Ms2Godot.Net.ProfileImageService.Images.Path(id, picture, true),
                PopupMenu = (x, y, name, id) => EnsurePopupMenu().OpenForMentoring(x, y, id, name, hudModel.Player),
                OpenInvite = OpenInviteMentoring,
            };
            c.MenuCountChanged += () => gameMenu?.UpdateNotifyCount(MentoringDialogController.UiId);
            c.Unloaded += () =>
            {
                // vfunc_67 (@0x140e5e380): the invite dialog (0x4f4c) is closed with it
                if (InviteMentoringOpen) inviteMentoring.Close();
                if (mentoringMovie == null) return;
                mentoringMovie.Host.Unload();
                mentoringMovie.QueueFree();
                mentoringMovie = null;
                gameMenu?.OnDialogClosed(MentoringDialogController.UiId);
            };
            mentoring = c;
        }
        if (live != null)
        {
            mentoring.Book = live.Mentoring;
            mentoring.Event = live.MentoringValue;
            mentoring.Now = () => live.ServerTime;
            mentoring.Send = p => live.Mentoring.Send(p);      // SendOp::Mentor and Quest, while the game connection is up
            WatchMentoring(live);
        }
        if (mentoring.Table == null && questTable != null && QuestLogSource() is { } log) { mentoring.Table = log.Table; mentoring.State = log.State; }
        return mentoring;
    }

    InviteMentoringDialogController InviteMentoring()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (inviteMentoring == null)
        {
            var c = new InviteMentoringDialogController
            {
                Checker = CommunityChecker(),
                FeatureEnabled = hudModel.IsFeatureEnabled,
                IsShutdown = id => Ms2Godot.Net.LiveSession.Instance?.ContentShutdown.IsShutdown(id) == true,
                Notice = SystemNoticeText,
                ChatLine = (text, kind) => ChatLog.AddSystemLine(text, kind),           // FUN_1412751b0(text, kind)
                BuddyQuery = (query, kind, name, id) => CommunityQuery().OnQuery(query, kind, name, id),   // UICommunityQueryDialog::OnMessage
                Whisper = name => ChatLog.Whisper(name),
                PopupMenu = (x, y, name, id) => EnsurePopupMenu().OpenForMentoring(x, y, id, name, hudModel.Player),
            };
            c.Unloaded += () =>
            {
                if (inviteMentoringMovie == null) return;
                inviteMentoringMovie.Host.Unload();
                inviteMentoringMovie.QueueFree();
                inviteMentoringMovie = null;
            };
            inviteMentoring = c;
        }
        inviteMentoring.Buddies = CommunityBook();
        if (live != null)
        {
            inviteMentoring.Book = live.Mentoring;
            inviteMentoring.Event = live.MentoringValue;
            inviteMentoring.Send = p => live.Mentoring.Send(p);
        }
        return inviteMentoring;
    }

    /// <summary>Once per session: the manager's dialog calls, chat lines and notices, the Mentoring packet and daily reset for the
    /// dialog's OnPacket / OnUpdate, the mentoring event's start and end for the game menu's entry.</summary>
    void WatchMentoring(Ms2Godot.Net.LiveSession live)
    {
        if (unwatchMentoring != null) return;
        var book = live.Mentoring;
        book.ShownName = name => hudModel.ShownName(name);
        // CMentoringManager's Unk_MMDialog is CUIService::FindObject: the C++ mentoring dialog lives for the whole run, so the mode 9
        // show (OnShowDialog, mentoringmanager.cpp:443) finds it with its movie down too and makes it (FUN_141924680); the other
        // actions are guarded by the open movie below
        book.DialogOpen = id => id == MentoringBook.MentoringDialogId || (id == MentoringBook.InviteDialogId && InviteMentoringOpen);
        book.DialogShown = () => MentoringOpen && mentoring.EntityShown;
        void OnChat(string text, int kind) => ChatLog.AddSystemLine(text, kind);
        void OnNotice(string text) => SystemNoticeText(text);
        void OnDialog(MentoringDialogAction a)
        {
            switch (a)
            {
                case MentoringDialogAction.CloseMentoring: if (MentoringOpen) mentoring.Close(); break;
                case MentoringDialogAction.RefreshMenteePage: if (MentoringOpen) mentoring.RefreshPage(); break;
                case MentoringDialogAction.RefreshInviteList: if (InviteMentoringOpen) inviteMentoring.RefreshInviteList(book.Mentors); break;
                case MentoringDialogAction.RefreshMentoring: if (MentoringOpen) mentoring.Refresh(); break;
                case MentoringDialogAction.ShowMentoring: OpenMentoring(); break;
            }
        }
        void OnPacket(int mode) => mentoring?.OnMentoringPacket(mode);
        void OnReset() => mentoring?.Notify();              // OnUpdate (@0x140e5f300), the daily reset 0x10b
        void OnEvent() => gameMenu?.MarkDirty();            // the entry's IsAvailable follows the event
        Action<int> onQuest = id => { if (MentoringOpen) mentoring.OnQuestUpdated(id); };
        book.ChatLine += OnChat;
        book.Notice += OnNotice;
        book.Dialog += OnDialog;
        live.MentoringReceived += OnPacket;
        live.DailyReset += OnReset;
        live.MentoringValue.Changed += OnEvent;
        live.Quests.Changed += onQuest;
        unwatchMentoring = () =>
        {
            book.ChatLine -= OnChat;
            book.Notice -= OnNotice;
            book.Dialog -= OnDialog;
            live.MentoringReceived -= OnPacket;
            live.DailyReset -= OnReset;
            live.MentoringValue.Changed -= OnEvent;
            live.Quests.Changed -= onQuest;
        };
    }

    /// <summary>The game menu's mentoring entry (FUN_14193c930): the controller's checks, an open window closed (CloseDialog(0x4f4b)).</summary>
    void MentoringMenu()
    {
        if (Mentoring().GameMenuClick(MentoringOpen)) mentoring.Close();
    }

    /// <summary>UIMentoringDialog::FUN_141924680, the manager's mode 9 show: the movie made when it is not up.</summary>
    void OpenMentoring()
    {
        var c = Mentoring();
        if (MentoringOpen) { c.Refresh(); return; }
        if (GuideRefusesOpen(c.TypeName)) return;
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        mentoringMovie = m;
        GD.Print($"mentoring: load={m.Loaded} role={c.Book?.LocalRole()}");
        uiRoot.AddChild(m);
        gameMenu?.OnDialogOpened(MentoringDialogController.UiId);
    }

    /// <summary>The mentoring dialog's invite buttons: FUN_140b6f4c0(0x4f4c), then ShowMentorPage / ShowMenteePage, placed beside the
    /// mentoring window (FUN_141275c30).</summary>
    void OpenInviteMentoring(bool mentorPage)
    {
        var c = InviteMentoring();
        if (InviteMentoringOpen) c.Close();
        if (mentorPage) c.ShowMentorPage(); else c.ShowMenteePage();
        c.Beside = mentoring; // read by the load (OnLoadComplete @0x140c2e2c0 ends with the placing)
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        inviteMentoringMovie = m;
        GD.Print($"invite mentoring: load={m.Loaded} mentor={mentorPage}");
        uiRoot.AddChild(m);
    }

    /// <summary>Scripted runs: the mentoring, system mail and profile picture lines together.</summary>
    public string MentoringStateLines() =>
        MentoringText() + " | " + SystemMailText() + " | " + (Ms2Godot.World.NpcEmoticons.Live?.ProfileImageLine() ?? "profiles none");

    /// <summary>Scripted runs: the state of the windows, for the log.</summary>
    public string MentoringText()
    {
        var book = Ms2Godot.Net.LiveSession.Instance?.Mentoring;
        return $"mentoring open={MentoringOpen} tabs={(mentoring == null ? "" : string.Join(',', mentoring.Tabs))} page={mentoring?.Page} "
            + $"invite open={InviteMentoringOpen} mentorPage={inviteMentoring?.MentorPage} role={book?.LocalRole()} mentors={book?.Mentors.Count} "
            + $"mentees={book?.Mentees.Count} event={Ms2Godot.Net.LiveSession.Instance?.MentoringValue.Id} count={mentoring?.Count()}";
    }
}
