using System;
using Godot;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The minigame dialogs' host: the arcade (0x4efd main window, 0x4efc life bar, 0x4f82 text effect, the 0x4ee4 score dialog the
/// PlayArcade packet drives), the blue marble (0x4f15), the card reverse game (0x4f02), the game maker console (0x4f6f) and the
/// UGC PvP control (0x4f64). Each dialog's controller is made on first use, as the client's Unk_SSGGetDialog finds its object,
/// and its movie is loaded by <c>FUN_141924680</c> (no local player, no dialog).
/// STILL-OPEN: where the client creates these dialog objects (Unk_SSGGetDialog's lookup) is not traced; the controllers here exist
/// from the first packet or open. Mode 2 opens the result dialog 0x4ee5 in its arcade mode (<see cref="ShowStreamResult"/>);
/// mode 7 is the dance buttons (0x4f70, <see cref="MicroGameCoupleDanceController"/> in its arcade mode).
/// </summary>
public partial class HudScene
{
    ArcadeMainDialogController arcadeMain;       MovieDialog arcadeMainMovie;
    ArcadeLifeBarController arcadeLife;          MovieDialog arcadeLifeMovie;
    ArcadeTextEffectDialogController arcadeText; MovieDialog arcadeTextMovie;
    GameMakerMainDialogController gameMaker;     MovieDialog gameMakerMovie;
    DesignLabBrowseController labBrowse;         MovieDialog labBrowseMovie;
    DesignLabEditorController labEditor;         MovieDialog labEditorMovie;
    readonly LabScripts labScripts = new();      // the scripts of the player's projects and the held one (the console's and the editor's)
    UgcPvpControlDialogController ugcPvp;        MovieDialog ugcPvpMovie;
    CardReverseGameDialogController cardReverse; MovieDialog cardReverseMovie;
    BlueMarbleGameDialogController blueMarble;   MovieDialog blueMarbleMovie;
    readonly PlayArcadeHud playArcadeHud = new();
    PlayArcadeHudHost playArcadeHudHost;
    bool minigamesWatched;
    Action unwatchMinigames;                     // WatchMinigames' handlers, removed as the HUD leaves the tree

    bool ArcadeMainOpen => arcadeMain is { IsClosed: false } && arcadeMainMovie != null;
    bool BlueMarbleOpen => blueMarble is { IsClosed: false } && blueMarbleMovie != null;
    bool CardReverseOpen => cardReverse is { IsClosed: false } && cardReverseMovie != null;
    bool GameMakerOpen => gameMaker is { IsClosed: false } && gameMakerMovie != null;
    bool LabBrowseOpen => labBrowse is { IsClosed: false } && labBrowseMovie != null;
    bool LabEditorOpen => labEditor is { IsClosed: false } && labEditorMovie != null;

    /// <summary>The movie of a controller (FUN_141924680): none without a local player; <paramref name="set"/> keeps it, and the
    /// controller's unload frees it.</summary>
    MovieDialog MountMini(UiController c, Func<MovieDialog> get, Action<MovieDialog> set)
    {
        if (!hudModel.HasLocalPlayer || get() != null) return get();
        if (GuideRefusesOpen(c.TypeName)) return null;
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        set(m);
        Action unloaded = null;
        unloaded = () =>
        {
            c.Unloaded -= unloaded;     // one movie per mount: a kept controller (the arcade window) is mounted again later
            m.Host.Unload();
            m.QueueFree();
            if (get() == m) set(null);
        };
        c.Unloaded += unloaded;
        uiRoot.AddChild(m);
        return m;
    }

    string FormatKey(string key, params object[] args) => ClientFormat.Format(hudModel.Tables.Common(key) ?? key, args);

    void WatchMinigames()
    {
        if (minigamesWatched || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        minigamesWatched = true;
        Action<PlayArcadeMessage> arcade = OnPlayArcade;
        Action<MapleopolyMessage> marble = m => { if (BlueMarbleOpen) blueMarble.OnMessage(m); };
        Action<CardReverseMessage> cards = m => { if (CardReverseOpen) cardReverse.OnMessage(m); };
        Action<UgcPvpControl> pvp = m => EnsureUgcPvp().OnControl(m);
        live.PlayArcadeReceived += arcade;
        live.MapleopolyReceived += marble;
        live.CardReverseReceived += cards;
        live.UgcPvpControlReceived += pvp;
        Action ownPc = OpenGameMakerOnEntry;   // the Design Lab's console, once the player exists
        live.OwnPcCreated += ownPc;
        Action<UgdReply> ugd = m =>
        {
            if (!GameMakerEntry.IsBrowseAnswer(m.Sub)) { if (GameMakerOpen) gameMaker.OnReply(m); else labScripts.OnReply(m); }
            else if (LabBrowseOpen) labBrowse.OnReply(m);
        };
        Action<NoticeMessage> labNotice = n => { if (LabEditorOpen && !n.Text.Formatted) labEditor.OnNotice(n.Text.Text); };
        live.Notice += labNotice;
        Action handCubes = () => { if (GameMakerOpen) gameMaker.CubesUnsaved = true; };
        live.UgdReceived += ugd;
        Action<DesignLabScriptMessage> labStored = m => labScripts.OnStored(m.ProjectId, m.Version, m.Script);
        live.LabScriptReceived += labStored;
        live.OwnCubesEdited += handCubes;
        live.GameLinkLost += RestorePlayArcadeHud;
        live.GameLinkLost += labScripts.LeaveRoom;
        unwatchMinigames = () =>
        {
            live.LabScriptReceived -= labStored;
            live.PlayArcadeReceived -= arcade;
            live.MapleopolyReceived -= marble;
            live.CardReverseReceived -= cards;
            live.UgcPvpControlReceived -= pvp;
            live.OwnPcCreated -= ownPc;
            live.UgdReceived -= ugd;
            live.Notice -= labNotice;
            live.OwnCubesEdited -= handCubes;
            live.GameLinkLost -= RestorePlayArcadeHud;
            live.GameLinkLost -= labScripts.LeaveRoom;
            labScripts.Reset();
            arcadeMain?.RunUnload();
            arcadeMain?.DetachRankingSource?.Invoke();   // the dialog object goes with the HUD (the client's dtor waits for the worker)
            arcadeMain = null;
            RestorePlayArcadeHud();
            minigamesWatched = false;
        };
    }

    // ---- the arcade ------------------------------------------------------------------------------------------------------

    /// <summary>CSceneStateGame::OnPlayArcade (@0x141734e00, scenestategame.cpp:8208): the score dialog's modes, then the packet
    /// goes to the arcade window, the life bar and the text effect.</summary>
    void OnPlayArcade(PlayArcadeMessage m)
    {
        switch (m.Mode)
        {
            case PlayArcadeMessage.Start:
            {
                var s = EnsureScoreDialog();
                s.SetCur(0);
                s.SetOffsetY(-80);
                s.SetAlign(6);
                if (m.Type == 3) { s.SetOffsetY(100); s.SetAlign(1); }
                OpenScoreDialog(s);
                playArcadeHud.OnStart(playArcadeHudHost ??= new PlayArcadeHudHost(this));
                break;
            }
            case PlayArcadeMessage.ScoreUpdate: EnsureScoreDialog().SetCur(m.Score); break;
            case PlayArcadeMessage.ResultMode:
                ShowStreamResult(m.Result, true);   // CloseDialog(0x4ee4), OpenDialog(0x4ee5), SetMode(true), ReadResultPacket
                break;
            case PlayArcadeMessage.CloseScore:
                if (ScoreDialogOpen) scoreDialog.Close();
                break;
            case PlayArcadeMessage.ScoreDialog:
            {
                var s = EnsureScoreDialog();
                s.SetCur(0);
                if (m.Align == 1) { s.SetOffsetY(0); s.SetAlign(1); }
                else if (m.Align == 2) { s.SetOffsetY(-80); s.SetAlign(6); }
                OpenScoreDialog(s);
                break;
            }
            case PlayArcadeMessage.Input:
                playArcadeHud.OnInputMode(m.On, playArcadeHudHost ??= new PlayArcadeHudHost(this));
                break;
        }
        EnsureArcadeMain().OnPlayArcade(m);
        EnsureArcadeLife().OnPlayArcade(m);
        // UIMicroGameCoupleDance::OnCoupleEvent (@0x140e647c0): mode 7 shows the three dance buttons in the arcade mode with the
        // packet's countdown, or hides them
        if (m.Mode == PlayArcadeMessage.Buttons)
        {
            if (m.On) { EnsureMicroDance().Show(1, m.Time); OpenMicroDance(); }
            else microDance?.Hide();
        }
        EnsureArcadeText().OnPlayArcade(m);
    }

    void RestorePlayArcadeHud() => playArcadeHud.Restore(playArcadeHudHost ??= new PlayArcadeHudHost(this));

    sealed class PlayArcadeHudHost(HudScene hud) : IPlayArcadeHudHost
    {
        Player OwnPlayer => hud.player != null && IsInstanceValid(hud.player) ? hud.player : null;
        public bool HasLocalPlayer => OwnPlayer != null;
        public void SetMainPlayerInfoHide(uint mask, bool show) => hud.playerInfo?.SetHideReason(mask, show);
        public void SetUpperHpBarLoaded(bool loaded) => hud.UpperHpBarLoaded(loaded);
        public void SetKillCountLoaded(bool loaded) => hud.KillCountLoaded(loaded);
        public void SetMovieLayerVisible(int layer, bool visible) => MovieLayerHost.Layers.SetVisible(layer, visible);
        public void SetOwnNameTagHidden(bool hidden) => hud.playerNameTag?.SetArcadeHidden(hidden);
        public void RefreshOwnHpBar() => hud.playerBar?.RefreshForArcade();
        public void ZeroOwnMotion() => OwnPlayer?.ZeroMotion();
        public void SetOwnStateFlags(uint flags, bool on)
        {
            if (OwnPlayer is not { } p) return;
            if (on) p.AddStateFlags(flags);
            else p.RemoveStateFlags(flags);
        }
    }

    DarkStreamScoreDialogController EnsureScoreDialog() => ScoreDialogOpen ? scoreDialog : (scoreDialog = new DarkStreamScoreDialogController());

    void OpenScoreDialog(DarkStreamScoreDialogController s)
    {
        if (scoreDialogMovie == null) OpenScoreBoardDialog(s);
    }

    /// <summary>The arcade window's one dialog object: it outlives its movie, so the region and scores of mode 9, the boards, the
    /// selection and the ten minute ranking tick (RequestRanking) carry over to the next open, as the client's object does.</summary>
    ArcadeMainDialogController EnsureArcadeMain()
    {
        if (arcadeMain != null) return arcadeMain;
        var live = Ms2Godot.Net.LiveSession.Instance;
        var cli = BindLiveGameRanking();
        Func<int> arcadeSeason = () => hudModel.Tables.SeasonTable("Arcade")?.Current(GuildServerTime(), Ms2.Net.MsTime.CalcZoneOffset)?.Id ?? 0;
        Action detachRanking = null;
        var rankingSource = cli == null ? null : ArcadeMainDialogController.CreateInGameRankingSource(cli, arcadeSeason, out detachRanking);
        var c = new ArcadeMainDialogController
        {
            ArcadeOpen = id => live?.IsArcadeOpen(id) == true,
            SeasonRegion = arcadeSeason,
            RankingSource = rankingSource,
            DetachRankingSource = detachRanking,
            Player = () => live?.Me?.User == null ? null : (live.Me.Dead, live.SelfInBattle, live.FieldId ?? 0),
            Movable = MayMoveFromHere,      // FUN_1418fe060 (uiarcademaindialog.cpp:415): else the box asks before the move
            Notice = id => SystemNoticeText(hudModel.Tables.Common(id)),
            ShowBox = MessageBoxQueue.Show,
            Send = p => live?.SendMinigame(p),
        };
        c.OpenRequested = () => MountMini(c, () => arcadeMainMovie, m => arcadeMainMovie = m);
        return arcadeMain = c;
    }

    ArcadeLifeBarController EnsureArcadeLife()
    {
        if (arcadeLife is { IsClosed: false }) return arcadeLife;
        var c = new ArcadeLifeBarController();
        c.OpenRequested = () => MountMini(c, () => arcadeLifeMovie, m => arcadeLifeMovie = m);
        return arcadeLife = c;
    }

    ArcadeTextEffectDialogController EnsureArcadeText()
    {
        if (arcadeText is { IsClosed: false }) return arcadeText;
        var c = new ArcadeTextEffectDialogController { Format = (key, n) => FormatKey(key, n) };
        c.OpenRequested = () => MountMini(c, () => arcadeTextMovie, m => arcadeTextMovie = m);
        return arcadeText = c;
    }

    /// <summary>The game menu entry 6 (CUIService::ToggleDialog(0x4efd)): the window opens, loads and asks for the ranking.</summary>
    void ToggleArcadeMain()
    {
        if (ArcadeMainOpen) { arcadeMain.Close(); return; }
        EnsureArcadeMain().OpenRequested();
    }

    /// <summary>CloseClosableDialogs (uiservice.cpp:1496), at the scene leave and at every field unload: the arcade window is a closable dialog.</summary>
    void CloseArcadeOnSceneLeft()
    {
        if (ArcadeMainOpen) arcadeMain.Close();
    }

    /// <summary>UISceneGame::vfunc_49 (uiscenegame.cpp:225-226), the scene leave only: the arcade window's scores are cleared. The field
    /// unload (UISceneGamePlay::vfunc_56, uiscenegame.cpp:1150) keeps them, so the season bests sent before a result outlive the move out.</summary>
    void ClearArcadeScoresOnSceneLeft() => arcadeMain?.ClearScores();

    // ---- the UGC PvP control, the game maker ----------------------------------------------------------------------------------

    UgcPvpControlDialogController EnsureUgcPvp()
    {
        if (ugcPvp is { IsClosed: false }) return ugcPvp;
        var live = Ms2Godot.Net.LiveSession.Instance;
        var c = new UgcPvpControlDialogController { Send = p => live?.SendMinigame(p) ?? false };
        c.OpenRequested = () => MountMini(c, () => ugcPvpMovie, m => ugcPvpMovie = m);
        return ugcPvp = c;
    }

    GameMakerMainDialogController EnsureGameMaker()
    {
        if (gameMaker is { IsClosed: false }) return gameMaker;
        var live = Ms2Godot.Net.LiveSession.Instance;
        return gameMaker = new GameMakerMainDialogController
        {
            Send = p => live?.SendMinigame(p) ?? false,
            ChooseFile = ChooseLuaFile,
            SystemMessage = text => ChatLog.AddSystemLine(text, TalkKind.SystemNotice),
            ReadFile = ReadLuaFile,
            Confirm = AskGameMakerBox,
            Scripts = labScripts,
            OpenBrowse = () => OpenLabBrowse(),
            OpenEditor = () => OpenLabEditor(),
        };
    }

    bool LabDialogAllowed() =>
        Ms2Godot.Net.LiveSession.Instance is { } live && GameMakerEntry.MayOpenLabDialog(GameMakerOpen, live.GameProfile.IsGms2);

    /// <summary>The console's Browse: the published projects (our own dialog on the mail list movie); an open one stays.</summary>
    bool OpenLabBrowse()
    {
        if (LabBrowseOpen) return true;
        if (!LabDialogAllowed()) return false;
        var live = Ms2Godot.Net.LiveSession.Instance;
        var c = new DesignLabBrowseController
        {
            Send = p => live.SendMinigame(p),
            SystemMessage = text => ChatLog.AddSystemLine(text, TalkKind.SystemNotice),
            IsGm = () => GameMakerEntry.IsGmGrade(live.Me?.User?.GmGrade ?? 0),
            MyName = () => hudModel.HasLocalPlayer ? hudModel.Player.Name : "",
            Played = e => { if (GameMakerOpen && e != null) gameMaker.OnPlayed(e.Name); },
        };
        labBrowse = c;
        MountMini(c, () => labBrowseMovie, m => labBrowseMovie = m);
        return LabBrowseOpen;
    }

    /// <summary>The console's Script: the held project's script editor (our own dialog on the mail writing movie); an open one
    /// stays. It shows the held project's script of <see cref="labScripts"/>.</summary>
    bool OpenLabEditor()
    {
        if (LabEditorOpen) return true;
        if (!LabDialogAllowed()) return false;
        var c = new DesignLabEditorController
        {
            Scripts = labScripts,
            Confirm = AskGameMakerBox,
            SaveScript = b => LabConsoleOpen() && gameMaker.SaveScript(b),
            RunScript = b => LabConsoleOpen() && gameMaker.RunScript(b),
            ChooseFile = ChooseLuaFile,
            ReadFile = ReadLuaFile,
            SystemMessage = text => ChatLog.AddSystemLine(text, TalkKind.SystemNotice),
        };
        labEditor = c;
        MountMini(c, () => labEditorMovie, m => labEditorMovie = m);
        return LabEditorOpen;
    }

    /// <summary>The editor saves and runs through the console: with that closed a system line says so.</summary>
    bool LabConsoleOpen()
    {
        if (!GameMakerOpen) ChatLog.AddSystemLine(GameMakerText.EditorNeedsConsole, TalkKind.SystemNotice);
        return GameMakerOpen;
    }

    /// <summary>The console's yes/no question in the client's own confirm box (type 1, OK and Cancel); the answer is true for OK.</summary>
    static void AskGameMakerBox(string text, Action<bool> answer)
    {
        var box = MessageBoxQueue.CreateWithCallback(text, 1, (button, _) => { answer(button == 0); return true; });
        MessageBoxQueue.Show(box);
    }

    /// <summary>The Design Lab's opener (our own feature, retail has none): the field entry of a GameMaker room opens the console
    /// (<see cref="GameMakerEntry.Decide"/>). The field unload closes it with the other dialogs (<see cref="CloseClosableDialogs"/>).
    /// Runs at <see cref="WorldLoadComplete"/> and again when the own player is made (a first call may find no player).</summary>
    void OpenGameMakerOnEntry()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live || live.CurrentEntry is not { } entry) return;
        if (!GameMakerEntry.Decide(entry.MapId, entry.InstanceType, hudModel.HasLocalPlayer, GameMakerOpen, live.GameProfile.IsGms2)) return;
        labScripts.LeaveRoom();   // a new room: the list answer below tells what it holds
        OpenMinigameDialog("GameMakerMainDialog");
        if (GameMakerOpen) gameMaker.RequestList(quiet: true);   // the title shows the project the room holds
    }

    /// <summary>The raw bytes of a script file, at most <see cref="GameMakerMainDialogController.MaxReadBytes"/> of them (a bigger file
    /// is never loaded whole); null when it cannot be opened or read.</summary>
    static byte[] ReadLuaFile(string path)
    {
        try
        {
            using var fs = new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite);
            var b = new byte[(int)Math.Min(fs.Length, GameMakerMainDialogController.MaxReadBytes)];
            fs.ReadExactly(b);
            return b;
        }
        catch (System.IO.IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    FileDialog luaPicker;   // the shown "Lua Script" dialog, for the live step

    /// <summary>The "Lua Script" open dialog (GameMakerMainDialogController.Filter). The client builds a CFileDialog with
    /// bOpenFileDialog 0 (a save-style box that also takes a name of no file, which OnPlay then cannot open); this one is an open
    /// box, so only a script that exists can be kept: OnPlay reads the kept path. Like the client's, the box is the OS's own where
    /// the platform has one (Godot's otherwise).</summary>
    void ChooseLuaFile(Action<(string Path, string FileName)?> done)
    {
        var d = new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.OpenFile, Access = FileDialog.AccessEnum.Filesystem, UseNativeDialog = true,
            Filters = new[] { "*.lua ; Lua Script" },
        };
        bool answered = false;
        void Answer((string, string)? r)
        {
            if (answered) return;
            answered = true;
            d.QueueFree();
            done(r);
        }
        d.FileSelected += p => Answer((p, System.IO.Path.GetFileName(p)));
        d.Canceled += () => Answer(null);
        d.TreeExiting += () => { if (luaPicker == d) luaPicker = null; };
        luaPicker = d;
        AddChild(d);
        d.PopupCentered(new Vector2I(720, 480));
    }

    // ---- the interact objects' and talk ui dialogs --------------------------------------------------------------------------

    /// <summary>The dialog of a UI interact object or NPC talk ui named BlueMarbleGameDialog, CardReverseGameDialog or
    /// GameMakerMainDialog (CUIService::OpenDialog; an open one stays): its ui class id, or 0.</summary>
    int OpenMinigameDialog(string name)
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) { GD.Print($"minigame {name}: needs the live session"); return 0; }
        if (name.Equals("BlueMarbleGameDialog", StringComparison.OrdinalIgnoreCase))
        {
            if (!BlueMarbleOpen)
            {
                if (blueMarble is { IsClosed: false }) return 0;
                var c = new BlueMarbleGameDialogController
                {
                    Send = p => live.SendMinigame(p),
                    ShowBox = MessageBoxQueue.Show,
                    SystemNotice = SystemNoticeText,
                    ReplaceObjectAndValueWords = ReplaceWords,
                    ItemCountOf = BagCountOf,
                    Rewards = () => live.BlueMarble.Rewards,
                    MiniGameScene = MiniGameSubScene,
                    IsGms2 = live.GameProfile.IsGms2,
                };
                blueMarble = c;
                MountMini(c, () => blueMarbleMovie, m => blueMarbleMovie = m);
            }
            else blueMarble.OpenAgain();
            return BlueMarbleOpen ? BlueMarbleGameDialogController.UiId : 0;
        }
        if (name.Equals("CardReverseGameDialog", StringComparison.OrdinalIgnoreCase))
        {
            if (!CardReverseOpen)
            {
                var c = new CardReverseGameDialogController
                {
                    Send = p => live.SendMinigame(p),
                    ShowBox = MessageBoxQueue.Show,
                    ReplaceObjectAndValueWords = ReplaceWords,
                    FormatNotice = (key, item, n) => FormatKey(key, item, n),
                    MiniGameScene = MiniGameSubScene,
                };
                cardReverse = c;
                MountMini(c, () => cardReverseMovie, m => cardReverseMovie = m);
            }
            return CardReverseOpen ? CardReverseGameDialogController.UiId : 0;
        }
        if (name.Equals("GameMakerMainDialog", StringComparison.OrdinalIgnoreCase))
        {
            var c = EnsureGameMaker();
            MountMini(c, () => gameMakerMovie, m => gameMakerMovie = m);
            return GameMakerOpen ? GameMakerMainDialogController.UiId : 0;
        }
        return 0;
    }

    /// <summary>The Mapleopoly and card reverse dialogs' SetSubScene(0x6200022) / back to 0x620001d: the field's layers hide
    /// for UpperHud, SystemText and Tooltip (uiservice.cpp:847-850), the dialogs stay in Scene. Message boxes asked meanwhile (the
    /// Mapleopoly close confirm, the errors) draw in PopupModal as in the beauty shop, since the Dialog layer is hidden.</summary>
    static void MiniGameSubScene(bool on)
    {
        if (on) MovieLayerHost.Layers.EnterSubScene(Ms2.Ui.SubSceneId.MiniGame);
        else MovieLayerHost.Layers.LeaveSubScene(Ms2.Ui.SubSceneId.MiniGame);
        MessageBoxQueue.Layer?.DrawOverPopupModal(MiniGameSceneSource, on);
    }
    static readonly object MiniGameSceneSource = new();

    string ReplaceWords(string s) =>
        hudModel.Tables.ReservedWords.ReplaceValueWords(hudModel.Tables.ReservedWords.ReplaceObjectWords(s), hudModel.ShownSelfName);

    bool MinigameDialogClosed(int id) => id switch
    {
        BlueMarbleGameDialogController.UiId => !BlueMarbleOpen,
        CardReverseGameDialogController.UiId => !CardReverseOpen,
        GameMakerMainDialogController.UiId => !GameMakerOpen,
        _ => true,
    };

    void CloseMinigameDialog(int id)
    {
        if (id == BlueMarbleGameDialogController.UiId && BlueMarbleOpen) blueMarble.RequestClose();
        else if (id == CardReverseGameDialogController.UiId && CardReverseOpen) cardReverse.Close();
        else if (id == GameMakerMainDialogController.UiId && GameMakerOpen) gameMaker.Close();
    }

    // the live run's steps
    internal bool BlueMarbleOpenScripted() => OpenMinigameDialog("BlueMarbleGameDialog") != 0;
    /// <summary>A click on the Mapleopoly board's dice button; false when it is off or no board is open.</summary>
    internal bool BlueMarbleRollScripted()
    {
        if (!BlueMarbleOpen || blueMarble.Host is not { } h || !Ms2.Avm2.Rt.ToBoolean(h.Get(h.Child("m_dice"), "enabled"))) return false;
        GameMakerClick(h, "m_dice");
        return true;
    }
    /// <summary>The roll's notice: shown or not, and its text.</summary>
    internal string BlueMarbleNoticeScripted() => BlueMarbleOpen && blueMarble.Host is { } h && h.Child("m_notifyDice") is { } n
        ? $"{h.Get(n, "visible")} '{h.Get(h.Get(h.Get(n, "result"), "textField"), "text")}'" : "none";
    internal bool CardReverseOpenScripted() => OpenMinigameDialog("CardReverseGameDialog") != 0;
    internal bool GameMakerOpenScripted() => OpenMinigameDialog("GameMakerMainDialog") != 0;

    /// <summary>The movie's "..." button (onClickOpen -> OnOpen): true when the Lua Script dialog is up (a native one leaves the
    /// FileDialog node hidden; the node lives until the answer).</summary>
    internal bool GameMakerBrowseScripted()
    {
        if (!GameMakerOpen || gameMaker.Host is not { } h) return false;
        GameMakerClick(h, "m_buttonOpen");
        return luaPicker != null;
    }

    /// <summary>Picks <paramref name="file"/> in the shown Lua Script dialog, then reads the movie's project label.</summary>
    internal string GameMakerPickScripted(string file)
    {
        if (luaPicker is not { } d || gameMaker?.Host is not { } h) return null;
        d.EmitSignal(FileDialog.SignalName.FileSelected, file);
        return h.Get(h.Child("m_labelTitle"), "text")?.ToString();
    }

    /// <summary>The movie's play button (onClickPlay -> OnPlay).</summary>
    internal void GameMakerPlayScripted() { if (GameMakerOpen && gameMaker.Host is { } h) GameMakerClick(h, "m_buttonPlay"); }

    /// <summary>One console action by its button label (Save, Load, Start, Stop, then a listed project's Load, Rename, Delete by
    /// nth), after the name box got <paramref name="name"/> when it is not null; the line the notice and the title show after.</summary>
    internal bool GameMakerRowScripted(string label, int nth, string name)
    {
        if (!GameMakerOpen) return false;
        if (name != null) gameMaker.TypeNameScripted(name);
        return gameMaker.ClickLabelScripted(label, nth);
    }

    /// <summary>The console's project label text.</summary>
    internal string GameMakerTitleScripted() => GameMakerOpen && gameMaker.Host is { } h ? h.Get(h.Child("m_labelTitle"), "text")?.ToString() : null;

    /// <summary>Answers the open confirm box (OK) when one is up.</summary>
    internal bool ConfirmBoxOkScripted() => MessageBoxQueue.Layer is { CurrentBox: { } box } layer && Answer(layer, box);

    static bool Answer(MessageBoxController layer, MessageBoxData box) { layer.OnClick(0, box.Id, "", null); return true; }

    static void GameMakerClick(Ms2.Ui.UiHost h, string button) =>
        h.Invoke(h.Child(button), "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.MouseEvent"), new object[] { "click" }));
    /// <summary>The console's Browse or Script button; true when that dialog is open after it.</summary>
    internal bool LabOpenScripted(bool browse)
    {
        if (!GameMakerOpen || !gameMaker.ClickLabelScripted(browse ? GameMakerText.Browse : GameMakerText.Editor)) return false;
        return browse ? LabBrowseOpen : LabEditorOpen;
    }

    /// <summary>Publish of the held project's row in the open list, the description typed, then the box's Publish.</summary>
    internal bool LabPublishHeldScripted(string description)
    {
        if (!GameMakerOpen || !gameMaker.ListOpen || gameMaker.HeldId == 0) return false;
        if (!gameMaker.ClickRowButtonScripted(GameMakerText.Publish, gameMaker.HeldId)) return false;
        return gameMaker.TypeDescriptionScripted(description) && gameMaker.ClickLabelScripted(GameMakerText.Publish, 0);
    }

    /// <summary>One browse dialog action: tab=i, search=text, clearsearch, next, prev, pick=name (the row of that entry), or a
    /// page or choice button by its label.</summary>
    internal bool LabBrowseScripted(string what)
    {
        if (!LabBrowseOpen) return false;
        int eq = what.IndexOf('=');
        string key = eq < 0 ? what : what[..eq], arg = eq < 0 ? "" : what[(eq + 1)..];
        switch (key)
        {
            case "tab": return labBrowse.SelectTabScripted(int.Parse(arg, System.Globalization.CultureInfo.InvariantCulture));
            case "search": return labBrowse.TypeSearchScripted(arg) && labBrowse.ClickLabelScripted(GameMakerText.Search);
            case "clearsearch": return labBrowse.ClickLabelScripted(GameMakerText.Clear);
            case "next": return labBrowse.PageScripted(true);
            case "prev": return labBrowse.PageScripted(false);
            case "pick":
                for (int i = 0; i < labBrowse.Entries.Count; i++)
                    if (labBrowse.Entries[i].Name == arg) return labBrowse.SelectRowScripted(i);
                return false;
            default: return labBrowse.ClickLabelScripted(what);
        }
    }

    /// <summary>The editor: type=text (\n as line ends), save, run.</summary>
    internal bool LabEditorScripted(string what)
    {
        if (!LabEditorOpen) return false;
        if (what.StartsWith("type=")) return labEditor.TypeScripted(what[5..]);
        return what switch
        {
            "save" => labEditor.ClickScripted(GameMakerText.Save),
            "run" => labEditor.ClickScripted(GameMakerText.Run),
            _ => false,
        };
    }

    /// <summary>The lab dialogs as the live log shows them.</summary>
    internal string LabStateScripted()
    {
        var sb = new System.Text.StringBuilder();
        sb.Append($"console={GameMakerOpen} held={(gameMaker?.HeldId ?? 0)}:'{gameMaker?.HeldName}' holds={gameMaker?.HoldsProject == true} ");
        if (LabBrowseOpen)
        {
            sb.Append($"browse sort={labBrowse.Sort} page={labBrowse.Page + 1}/{labBrowse.Pages} search='{labBrowse.SearchText}' selected={labBrowse.Selected} rows=[");
            foreach (var e in labBrowse.Entries)
                sb.Append($"{e.Id}:{e.Name}/{e.Author} v{e.Version} r{e.RatingCount}@{e.Average100} c{e.Clears}{(e.Hidden ? " hidden" : "")}{(e.ClearedByMe ? " cleared" : "")} s{e.MyScore}; ");
            sb.Append("] ");
        }
        else sb.Append("browse=closed ");
        if (LabEditorOpen) sb.Append($"editor bytes={labEditor.Bytes} errors=[{string.Join(" | ", labEditor.Errors)}] unsaved={labScripts.Unsaved} status='{labScripts.Status}'");
        else sb.Append("editor=closed");
        return sb.ToString();
    }

    internal bool ArcadeMainOpenScripted() { ToggleArcadeMain(); return ArcadeMainOpen; }
    internal bool ArcadeSelectGameScripted(int index) { if (!ArcadeMainOpen) return false; arcadeMain.OnGameButton(index); return true; }
    internal string ArcadeBoardSummaryScripted()
    {
        if (arcadeMain == null || arcadeMain.Games.Count == 0) return "none";
        int id = arcadeMain.Games[0].Id;
        var board = arcadeMain.BoardOf(id);
        return $"id={id} top='{board[0].Name}':{board[0].Score}";
    }
    internal bool ArcadeInjectScripted(byte mode)
    {
        var none = new PlayArcadeMessage(mode, 0, 0, null, 0, 0, 0, 0, 0, 0, null, 0, false);
        OnPlayArcade(mode switch
        {
            PlayArcadeMessage.Start => none with { Type = 1 },
            PlayArcadeMessage.ScoreUpdate => none with { Score = 1234 },
            PlayArcadeMessage.LifeInit => none with { Init = 3, Life = 3, MaxLife = 5 },
            PlayArcadeMessage.LifeUpdate => none with { Life = 2, MaxLife = 5 },
            PlayArcadeMessage.TextEffect => none with { Flag = 0, Count = 3 },
            PlayArcadeMessage.Ranking => none with { Region = 0, Scores = new[] { new ArcadeScore(1, 4000), new ArcadeScore(2, 900) } },
            _ => none,
        });
        return true;
    }
    internal bool ArcadeEnterScripted(int id) => (ArcadeMainOpen || ArcadeMainOpenScripted()) && arcadeMain.Enter(id);
    internal bool UgcPvpScripted(byte flags) { EnsureUgcPvp().OnControl(new UgcPvpControl(flags, 0, 1, 0, 1, 0)); return ugcPvp?.IsClosed == false; }
    internal bool UgcPvpStartScripted() => ugcPvp?.OnCallback("OnStart", new object[] { 1, 0, 1, 0, 1, 0 }) ?? false;
    internal bool MinigameCloseAllScripted()
    {
        CloseMinigameDialog(BlueMarbleGameDialogController.UiId);
        CloseMinigameDialog(CardReverseGameDialogController.UiId);
        CloseMinigameDialog(GameMakerMainDialogController.UiId);
        if (LabBrowseOpen) labBrowse.Close();
        if (LabEditorOpen) labEditor.Close();
        if (ArcadeMainOpen) arcadeMain.Close();
        return true;
    }
    internal string MinigameState =>
        $"arcade={(arcadeMain == null ? "none" : $"open={ArcadeMainOpen} region={arcadeMain.Region} games={arcadeMain.Games.Count}")} " +
        $"life={(arcadeLife == null ? "none" : $"{arcadeLife.Life}/{arcadeLife.MaxLife}")} score={ScoreDialogText()} " +
        $"marble={(blueMarble == null ? "none" : $"open={BlueMarbleOpen} pos={blueMarble.Position} dice={blueMarble.FreeDice} idle={blueMarble.Idle}")} " +
        $"cards={(cardReverse == null ? "none" : $"open={CardReverseOpen} deck={cardReverse.Deck.Count} picks={cardReverse.PicksLeft}")} " +
        $"maker={GameMakerOpen} pvp={(ugcPvp == null ? "none" : string.Join("", ugcPvp.Flags))}";
}
