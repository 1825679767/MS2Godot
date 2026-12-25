using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The guild dialog: UIGuildDialog (0x4e4f, movie uiguilddialog) over CGuildManager's state. Live, the book is the session's
/// (the Guild packets, 0x8A) and the sends go out (Guild 0x4B). Offline, an empty book, and the sends are logged. The C++
/// side is kept between opens, as the client keeps its dialogs.
/// </summary>
public partial class HudScene
{
    GuildDialogController guild;            // UIGuildDialog's C++ side, kept between opens
    MovieDialog guildMovie;                 // its movie, from open until OnEndClose
    static GuildBook offlineGuild;
    bool guildWatched;
    Action unwatchGuild;

    /// <summary>CGameRule::IsGuildChampionshipOpen: the GuildChampionship game event runs (GameEventStates), false offline.</summary>
    static bool ChampionshipOpen() => Ms2Godot.Net.LiveSession.Instance?.EventStates.GuildChampionshipOpen == true;

    static long GuildServerTime() => Ms2Godot.Net.LiveSession.Instance?.GameSession?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    bool GuildOpen => guild != null && !guild.IsClosed;

    GuildHouseUpgradeDialogController guildHouseUpgrade;   // UIGuildHouseUpgradeDialog's C++ side, kept between opens
    MovieDialog guildHouseUpgradeMovie;
    bool GuildHouseUpgradeOpen => guildHouseUpgrade != null && !guildHouseUpgrade.IsClosed;

    /// <summary>CUIService::ToggleDialog(0x4e4f): open when closed, else vfunc_67.</summary>
    void ToggleGuild()
    {
        if (!GuildOpen) OpenGuild();
        else guild.Close();
    }

    GuildBook GuildState()
    {
        var book = Ms2Godot.Net.LiveSession.Instance is { } live ? live.Guilds : (offlineGuild ??= new GuildBook { Send = SendGuild });
        var t = hudModel.Tables;
        book.Common = t.Common;
        book.ShownName = name => hudModel.ShownName(name);
        book.ShownGuild = name => hudModel.ShownGuild(name);
        book.CommonByKey = key => t.Common(key) ?? "";
        book.UseItems(t.Items);   // the slot max and the tag SendStorageGift checks
        book.GuildStorageGiftNeedPeriod = () => t.GuildStorageGiftNeedPeriod;
        book.NameLengthMin = () => t.GuildNameLengthMin;
        book.CreateMinLevel = () => t.GuildCreateMinLevel;
        book.HasOwnEffect = (id, level) => ownBuffs?.HasAny(id, level) == true;
        book.OwnEffectRemainTicks = (id, level) => ownBuffs?.FindAny(id, level)?.RemainTicks ?? 0;
        book.DialogOpen = () => GuildOpen;
        if (Ms2Godot.Net.LiveSession.Instance?.Achieves is { } achieves)      // a member's trophy line (guildmanager.cpp:2303)
        {
            book.AchieveType = id => achieves.DataOf(id)?.Type;
            book.AchieveTitle = (id, grade) => AchieveTextsFor(achieves).GradeTitle(id, grade);
        }
        book.EffectName = (id, level) => t.AdditionalDescription(id, level, "name");
        book.IdText = x => Notices?.Text(x) ?? x?.Text ?? "";
        book.IsBuddy = name => CommunityBook().FindByName(name) != null;     // CBuddyManager::FindByName
        book.Level = () => hudModel.HasLocalPlayer ? hudModel.Player.Level : null;
        book.PlayerName = () => hudModel.HasLocalPlayer ? hudModel.Player.Name : null;
        book.ServerTime = GuildServerTime;
        book.GuildChampionshipOpen = ChampionshipOpen;
        var guildEvents = Ms2Godot.Net.LiveSession.Instance?.GuildEvents;
        // CGameEventValueGuildSkillSale / GuildPersonalSkillSale GetRate (gameevent.cpp:3205-3262): the game events' rates
        book.GuildSkillSaleRate = () => guildEvents?.SkillSaleRate ?? 0;
        book.GuildPersonalSkillSaleRate = () => guildEvents?.PersonalSkillSaleRate ?? 0;
        book.FundEventRate = () => guildEvents?.FundRate ?? 0;                     // CGameEventValueGuildFund (gameevent.cpp:3325-3372)
        book.LevelByExp = t.GuildLevelByExp;
        book.Property = level => t.GuildProperties.TryGetValue(level, out var p) ? p : null;
        (book.Global, book.OldLevels) = (LobbyFeatures.RegionOf(assets.Packs) == 2, t.OldGuilds);
        book.DonateMeso = () => t.GuildDonateMeso;
        var g = WindowTables.GuildTables(assets.Packs, GameOptions.StringLanguage);   // CGuildXmlData::Load's tables, one copy per pack set and language (the seasons' names): the session's book takes this scene's
        book.SkillTable = g.Skills;   // CGuildXmlData::LoadGuildBuff
        book.Events = g.Events;   // CGuildXmlData::LoadGuildEvent
        book.Houses = g.Houses;   // CGuildXmlData::LoadGuildHouse
        book.Npcs = g.Npcs;   // CGuildXmlData::LoadGuildNpc
        book.Raids = g.Raids;   // CGuildXmlData::LoadGuildRaid
        book.Seasons = g.Seasons;   // CSeasonDataTable::Load for the guild PvP category
        book.StringTableText = t.StringTableText;
        book.Mesos = () => hudModel.HasLocalPlayer ? hudModel.Player.Mesos : 0;
        book.PvpPoint = () => Ms2Godot.Net.LiveSession.Instance?.OwnPvp.HasPoint == true;   // GetPvPInfo()->HasPoint()
        book.InformArena = () => GameOptions.Etc.InformGuildArenaMatching;   // CGameOption::GetEtc m_promptArenaJoin
        var checker = CommunityChecker();
        book.CheckName = name => checker.CheckGuildName(name, t.GuildNameLengthMin, t.GuildNameLengthMax, out var msg) == 0 ? null : msg ?? "";
        book.CheckGradeName = name => checker.CheckGuildGradeName(name, regionNa: Ms2.Ui.LobbyFeatures.LocaleOf(assets.Packs) == "NA", out var msg) == 0 ? null : msg ?? "";
        book.CheckContent = text => checker.CheckContentText(text, out var msg) == 0 ? null : msg ?? "";
        book.CheckMailTitle = title => checker.CheckMailTitleText(title, out var msg) == 0 ? null : msg ?? "";   // SendGuildMail's ban check
        // CheckName (uihelpers.cpp:873): FUN_140225210(name, message, 0), the long form
        book.BannedName = name => checker.CheckCharacterName(name, out _, shortForm: false) != 0;
        book.BannedWord = text => checker.CheckGuildNoticeText(text, out _) != 0;
        book.FeatureEnabled = hudModel.IsFeatureEnabled;
        // The guild house enter's checks (CGuildManager::FUN_1413ba4b0): the own pc (dead, battle stance), the field and its
        // m_nHomeReturnable, and whether the field is a home (map type 3).
        book.LocalPlayer = () => Ms2Godot.Net.LiveSession.Instance is { } s && hudModel.HasLocalPlayer ? (s.Me.Dead, s.SelfInBattle) : null;
        book.FieldId = () => Ms2Godot.Net.LiveSession.Instance?.FieldId;
        book.FieldHomeReturnable = () => Ms2Godot.Net.LiveSession.Instance?.FieldId is int id
            ? Ms2.Formats.World.FieldData.FindById(assets.Packs, id)?.HomeReturnable ?? true : true;
        book.InHomeField = () => Ms2Godot.Net.LiveSession.Instance?.FieldId is int id && HomeOptionHost.FieldIsHome(assets.Packs, id);
        return book;
    }

    /// <summary>The book's UI calls (CGuildManager): the notices (ShowSystemNotice with the chat log), the chat lines, the
    /// boxes, the sounds and CloseDialog(0x4e4f). Subscribed once per scene.</summary>
    void WatchGuild()
    {
        if (guildWatched || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        guildWatched = true;
        var book = GuildState();
        void Notice(string text, int type, bool log)
        {
            if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"live: guild notice type {type}: {text}");
            if (string.IsNullOrEmpty(text) || SystemText == null) return;
            SystemText.ShowMessage(text, type, 0);
            if (log) ChatLog.AddSystemLine(text, TalkKind.SystemNotice);
        }
        void Chat(string text, int kind)
        {
            if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"live: guild chat kind {kind}: {text}");
            ChatLog.AddSystemLine(text, kind);
        }
        void NoticeLine(string text, string hidden, int kind)
        {
            if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"live: guild chat kind {kind}: {text}");
            ChatLog.AddSystemLine(text, kind, hidden);
        }
        void Box(string text) => MessageBoxQueue.ShowMessageBox(text, 0, null, "");
        void Sound(string key) => FieldAudio.Instance?.PlayUi(key);
        void CloseDialog() { if (GuildOpen) guild.Close(); }
        book.Notice += Notice;
        book.ChatLine += Chat;
        book.NoticeLine += NoticeLine;
        book.Box += Box;
        book.Sound += Sound;
        void InviteBox(Ms2.Net.Packets.GuildInviteInfo invite)
        {
            GuildInviteBox.Show(invite, StreamerView.ShownName, Settings.StreamerMode);
            TabOutAlertHost.Notify(Ms2.Formats.Options.TabOutAlertEvent.GuildInvite, invite?.GuildName);
        }
        void ChampionConfirm() => EnsureGuildDialog().ShowChampionGuildConfirm();   // FindGuildDialog (usercommandcli.cpp:2229) finds the dialog open or not
        void ArenaJoinBox(MessageBoxData box) => MessageBoxQueue.Show(box);
        book.DialogClose += CloseDialog;
        book.InviteBox += InviteBox;
        book.ChampionGuildConfirmRequested += ChampionConfirm;
        book.ArenaJoinBoxRequested += ArenaJoinBox;
        book.VsGameBoxRequested += ArenaJoinBox;   // FUN_140d73c60 of both boxes
        book.SayHeldNotice();   // the server enter's guild notice, which came before this HUD
        void MenuCount() => gameMenu?.UpdateNotifyCount(0x4e4f);   // UIGameMenuDialog::FUN_1419381c0
        void OwnEffect(int id, int level) => book.OwnEffectAdded(id, level);
        var buffs = ownBuffs;
        book.GameMenuGuildRefresh += MenuCount;
        var guildEvents = Ms2Godot.Net.LiveSession.Instance?.GuildEvents;
        void ExpEvent(bool show) => guild?.SetGuildExpEvent(show);   // GameEventGuildExp::OnStart / vfunc_6 -> CGuildManager::SetGuildExpEvent
        if (guildEvents != null) guildEvents.ExpEventChanged += ExpEvent;
        if (buffs != null) buffs.OwnEffectAdded += OwnEffect;
        book.ShowHeldLines();   // the login's expulsion lines
        unwatchGuild = () =>
        {
            book.Notice -= Notice; book.ChatLine -= Chat; book.NoticeLine -= NoticeLine; book.Box -= Box; book.Sound -= Sound; book.DialogClose -= CloseDialog;
            book.InviteBox -= InviteBox; book.ChampionGuildConfirmRequested -= ChampionConfirm; book.ArenaJoinBoxRequested -= ArenaJoinBox; book.VsGameBoxRequested -= ArenaJoinBox; book.GameMenuGuildRefresh -= MenuCount;
            if (guildEvents != null) guildEvents.ExpEventChanged -= ExpEvent;
            if (buffs != null) buffs.OwnEffectAdded -= OwnEffect;
            guildWatched = false;
        };
    }

    /// <summary>The guild dialog's sends: out live, logged offline.</summary>
    void SendGuild(Ms2.Net.Wire.IOutPacket packet)
    {
        if (Ms2Godot.Net.LiveSession.Instance is { } s) s.SendGuild(packet);
        else GD.Print($"guild: offline, not sent: {packet}");
    }

    /// <summary>Opens the guild dialog (FUN_141924680 -> vfunc_65): the movie runs its own ActionScript with UIGuildDialog's
    /// C++ side (GuildDialogController). The movie is dropped when its close tween ends.</summary>
    void OpenGuild()
    {
        if (GuildOpen) return;
        if (guildMovie != null) { guildMovie.Host.Unload(); guildMovie.QueueFree(); guildMovie = null; }
        var book = EnsureGuildDialog().Book;
        guildMovie = NewGuildView(guild);
        GD.Print($"guild: load={guildMovie.Loaded} (in guild {book.InGuild})");
        uiRoot.AddChild(guildMovie);
        gameMenu?.OnDialogOpened(0x4e4f);
    }

    /// <summary>UIGuildDialog's C++ side for the current guild book, made on first use and kept between opens (the client's dialog
    /// lives with the HUD, so a box it listens to is answered with its movie closed).</summary>
    GuildDialogController EnsureGuildDialog()
    {
        var book = GuildState();
        if (guild == null || guild.Book != book)
        {
            var t = hudModel.Tables;
            var c = new GuildDialogController(book)
            {
                Common = t.Common,
                CommonByKey = key => t.Common(key) ?? "",
                TargetGuildName = () => Net.LiveSession.Instance?.Guilds.TargetGuildName ?? "",   // CGuildManager::GetTargetGuildName (Pvp mode 4)
                LevelByExp = t.GuildLevelByExp,
                CreatePrice = () => t.GuildCreatePrice,
                NameLengthMin = () => t.GuildNameLengthMin,
                NameLengthMax = () => t.GuildNameLengthMax,
                PlayerName = () => hudModel.HasLocalPlayer ? hudModel.Player.Name : null,
                FeatureEnabled = hudModel.IsFeatureEnabled,
                GuildChampionshipOpen = ChampionshipOpen,
                GuildExpEventRunning = () => Ms2Godot.Net.LiveSession.Instance?.GuildEvents.ExpEventRunning == true,   // IsGuildExpEventRunning
                GuildExpRate = () => Ms2Godot.Net.LiveSession.Instance?.GuildEvents.ExpRate ?? 0,   // CGameEventValueGuildExp::GetRate
                OpenDungeonRoomDialog = type => OpenDungeonRoom(d => { d.SetGroupType(type); return true; }),   // uiguilddialog.cpp:1230
                JobName = t.JobName,
                MapName = id => t.MapName(id) ?? id.ToString(),
                StringTableText = t.StringTableText,
                ItemTextColor = grade => t.Items.TextColor(grade),   // CItemDataTable::GetTextColorString
                FieldCapacity = id => Ms2.Formats.World.FieldData.FindById(assets.Packs, id)?.Capacity,   // CFieldDataCli::Find(id)->vfunc_2
                Events = book.Events,
                ServerTime = GuildServerTime,
                DonateMeso = () => t.GuildDonateMeso,
                EffectText = t.AdditionalDescription,
                EffectIcon = (id, lv) => t.Additional.GetLevel(id, lv)?.Icon,   // SkillDataTableCli::FUN_140aafef0, GetIcon
                DateText = unix => Ms2.Ui.MailTexts.DateString(unix, ClientLanguageIndex()),   // FUN_14083bdc0(time, true, "/", ":")
                TimeSpanText = sec => Ms2.Ui.Hud.BuffTooltip.FormatTimeSpan(t, sec, true, true, true, false),
                ReplaceValueWords = s => t.ReservedWords.ReplaceValueWords(s, hudModel.ShownSelfName),
                PlayerCharId = () => hudModel.HasLocalPlayer ? Ms2Godot.Net.LiveSession.Instance?.CharacterId : null,
                ImagePath = (id, code) => Ms2Godot.Net.ProfileImageService.Images.Path(id, code, true),
                GuildMarkPath = (id, code) => Ms2Godot.Net.ProfileImageService.Marks.Path(id, code, ""),   // FUN_141029590(id, code, "", "")
                OpenGuildMarkUpload = () => Ugc().OpenGuildMarkUpload(),
                RegionNA = Ms2.Ui.LobbyFeatures.LocaleOf(assets.Packs) == "NA",   // CFeatureManager::IsRegionNA
                ExpandWebUrl = url => Ms2Godot.Ui.WebBrowser.Service.ExpandUrlPrefix(url),   // ExpandUrlPrefix(.., "api:/data/guild?guilds=")
                WebGet = Ms2Godot.Net.WebApiGet.Get,                                          // RequestHistoryGuildMarkToWeb
                AccumExp = level => t.GuildAccumExp.TryGetValue(level, out var v) ? v : 0,
                MaxLevel = () => t.GuildAccumExp.Count == 0 ? 0 : t.GuildAccumExp.Keys.Last(),
                InformArena = () => GameOptions.Etc.InformGuildArenaMatching,   // CGameOption::GetEtc m_bInformGuildArenaMatching
                SetInformArena = on => { GameOptions.Etc.InformGuildArenaMatching = on; GameOptions.SaveCharacterSettings(); },   // :1073
                PvpShutdown = () => Ms2Godot.Net.LiveSession.Instance?.ContentShutdown.IsShutdown(0x19) == true,   // uiguilddialog.cpp:1021
                RegistCountsMembers = () => Ms2Godot.Net.LiveSession.Instance?.GameProfile.IsGms2 == true,   // the GMS2 OnRegistPVP's member count
            };
            c.ProfileImagePath = (id, code) => Ms2Godot.Net.ProfileImageService.Images.Path(id, code, true);   // FUN_141028be0(id, code, 1)
            c.MemberPopupRequested += (x, y, member) => EnsurePopupMenu().OpenForGuildMember(x, y, member);   // PopUpMenuFromGuildMember
            c.RequestPopupRequested += (x, y, id, name) =>   // OnAcceptGuildMemeberPopupMenu: FUN_141a7f090 on the 0x4e39 menu
                EnsurePopupMenu().OpenForGuildRequest(x, y, id, name, hudModel.HasLocalPlayer ? hudModel.Player : null);
            c.RankingRequested += category => OpenGameRanking(category);   // SelectCategory(category, 0) then OpenDialog(0x4f24)
            c.RankPageRequested += WebBrowser.Navigate;
            c.PopupRequested += (x, y, masterId, name) =>   // OnSearchGuildMasterPopupMenu: FUN_141a7f090 on the 0x4e39 menu
                EnsurePopupMenu().OpenForGuildMaster(x, y, masterId, name, hudModel.HasLocalPlayer ? hudModel.Player : null);
            c.UpgradePopupRequested += ToggleGuildHouseUpgrade;   // openUpgradePopup: CUIService::ToggleDialog(0x4f2e)
            c.Unloaded += () => { guildMovie?.Host.Unload(); guildMovie?.QueueFree(); guildMovie = null; gameMenu?.OnDialogClosed(0x4e4f); };
            guild = c;
        }
        return guild;
    }

    /// <summary>CUIService::ToggleDialog(0x4f2e): the guild house upgrade dialog, open when closed, else vfunc_67.</summary>
    void ToggleGuildHouseUpgrade()
    {
        if (GuildHouseUpgradeOpen) { guildHouseUpgrade.Close(); return; }
        if (GuideRefusesOpen(GuildHouseUpgradeDialogController.Name)) return;
        if (guildHouseUpgradeMovie != null) { guildHouseUpgradeMovie.Host.Unload(); guildHouseUpgradeMovie.QueueFree(); guildHouseUpgradeMovie = null; }
        var book = GuildState();
        if (guildHouseUpgrade == null || guildHouseUpgrade.Book != book)
        {
            var t = hudModel.Tables;
            var c = new GuildHouseUpgradeDialogController(book)
            {
                CommonByKey = key => t.Common(key) ?? "",
                StringTableText = t.StringTableText,
                PlayerName = () => hudModel.HasLocalPlayer ? hudModel.Player.Name : null,
            };
            c.Unloaded += () => { guildHouseUpgradeMovie?.Host.Unload(); guildHouseUpgradeMovie?.QueueFree(); guildHouseUpgradeMovie = null; };
            guildHouseUpgrade = c;
        }
        guildHouseUpgradeMovie = NewGuildHouseView(guildHouseUpgrade);
        GD.Print($"guild house upgrade: load={guildHouseUpgradeMovie.Loaded}, level {guildHouseUpgrade.Level} theme {guildHouseUpgrade.Theme}");
        uiRoot.AddChild(guildHouseUpgradeMovie);
    }

    /// <summary>The guild flag tooltip (UIGuildFlagTooltip 0x4ea8, uiguildflagtooltip.cpp); the action key's interact pick shows
    /// and hides it. The client loads it hidden with the field HUD (uiservice.cpp:815); here its movie loads hidden at the first
    /// pick that would show it, and again after a failed place unloaded it (vfunc_3), where the client shows nothing more until the
    /// field HUD loads again.</summary>
    public GuildFlagTooltipController GuildFlagTooltip { get; private set; }
    MovieDialog guildFlagTooltip;
    Control guildFlagTooltipParent;
    Ms2.Formats.World.RankingArenaDataTable arenaGrades;

    void GuildFlagTooltipPane(Control ui)
    {
        guildFlagTooltipParent = ui;
        GuildFlagTooltip = new GuildFlagTooltipController
        {
            FindProp = name => Ms2Godot.Net.LiveSession.Instance?.InteractObjects?.ByName(name),
            SeasonRank = score => GuildState().GetSeason().GetRankForScore(score),
            ArenaGrade = rating => (arenaGrades ??= new Ms2.Formats.World.RankingArenaDataTable(assets.Packs)).GetGradeOfRating(rating).Id,
            Project = ProjectActionTarget,
        };
        GuildFlagTooltip.UnloadRequested += UnloadGuildFlagTooltip;
    }

    void UnloadGuildFlagTooltip()
    {
        if (guildFlagTooltip == null) return;
        guildFlagTooltip.Host.Unload();
        guildFlagTooltip.QueueFree();
        guildFlagTooltip = null;
    }

    void HideGuildFlagTooltip() => GuildFlagTooltip?.HideTooltip();

    void ShowGuildFlagTooltip(string name)
    {
        if (GuildFlagTooltip is not { } c) return;
        if (guildFlagTooltip == null && c.WouldShow(name) && guildFlagTooltipParent is { } ui && IsInstanceValid(ui))
        {
            guildFlagTooltip = new MovieDialog(assets, c, NewModel(), ScreenMode.PixelSize(GetWindow()));
            ui.AddChild(guildFlagTooltip);
        }
        c.ShowTooltip(name);
    }

    /// <summary>The scripted live run's guild house upgrade toggle (the house page's upgrade popup button).</summary>
    public void ToggleGuildHouseUpgradeScripted() => ToggleGuildHouseUpgrade();

    /// <summary>The scripted live run's guild house upgrade dialog, while it is up.</summary>
    public GuildHouseUpgradeDialogController GuildHouseUpgradeDialog => GuildHouseUpgradeOpen ? guildHouseUpgrade : null;

    /// <summary>The scripted live run's guild dialog: opened as the menu's Guild entry does (CUIService::ToggleDialog
    /// (0x4e4f)); false when it was already up.</summary>
    public bool OpenGuildScripted()
    {
        if (GuildOpen) return false;
        OpenGuild();
        return true;
    }

    /// <summary>The scripted live run's guild dialog, while it is up.</summary>
    public GuildDialogController GuildDialog => GuildOpen ? guild : null;

    /// <summary>
    /// A scripted click in the guild dialog: <paramref name="at"/> is where the path starts (a page of
    /// <see cref="GuildDialogController"/> or null for the movie root); a name is a member, "#n" the child n
    /// (getChildAt), "button:n" the category bar's button n (getButtonAt), "row:n" a list's row n (getRendererAt). The
    /// click lands at the middle of the member's bounds; false when the dialog or a step is not there.
    /// </summary>
    public bool ClickGuild(object at, params string[] path)
    {
        if (!GuildOpen || guildMovie is not { } m) return false;
        if (guild.Native is GuildWindow native) return ClickGuildPart(native, path);
        if (at == null) at = m.Host.Entity;
        foreach (var step in path)
        {
            if (step.StartsWith('#') && int.TryParse(step.AsSpan(1), out int ci)) at = m.Host.Invoke(at, "getChildAt", ci);
            else if (step.StartsWith("button:") && int.TryParse(step.AsSpan(7), out int bi)) at = m.Host.Invoke(at, "getButtonAt", bi);
            else if (step.StartsWith("row:") && int.TryParse(step.AsSpan(4), out int ri)) at = m.Host.Invoke(at, "getRendererAt", ri);
            else at = m.Host.Child(step, at);
            if (at == null) return false;
        }
        if (at is not Ms2.Avm2.Flash.AsDisplayObject o) return false;
        var b = o.GetBounds(null);
        m.Player.Click(b.X + b.W * 0.5, b.Y + b.H * 0.5);
        return true;
    }

    /// <summary>The same click in the window drawn by the engine, by the movie's name of the button.</summary>
    static bool ClickGuildPart(GuildWindow w, string[] path)
    {
        int row = 0;
        foreach (var step in path) if (step.StartsWith("row:") && int.TryParse(step.AsSpan(4), out int n)) row = n;
        var spot = path[^1] switch
        {
            "m_createGuildButton" => GuildSpot.Create, "m_joinButton" => GuildSpot.Join, "m_accept" => GuildSpot.Accept, "m_attendButton" => GuildSpot.Attend,
            "m_leaveGuild" or "m_breakGuild" => GuildSpot.Leave, _ => GuildSpot.None,
        };
        if (spot == GuildSpot.None || w.PartOf(new(spot, row)) is not { Enabled: true } part) return false;
        w.MouseDown(part.X + part.Width / 2, part.Y + part.Height / 2);
        w.MouseUp(part.X + part.Width / 2, part.Y + part.Height / 2, false);
        return true;
    }
}
