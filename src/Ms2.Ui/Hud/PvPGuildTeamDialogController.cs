using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>A PC of the field the guild battle dialog shows in a slot: its character id, name (vfunc_77), guild name
/// (PC::GetGuildName), sub job (GetSubJob) and hp (FUN_141670a00(4) / FUN_141670a30(4)).</summary>
public readonly record struct GuildBattlePc(long CharacterId, string Name, string GuildName, int SubJob, long Hp, long MaxHp);

/// <summary>
/// UIPvPGuildTeamDialog (client/ms2/uipvpguildteamdialog.cpp, UI id 0x4ec4, type name "PvPGuildTeamDialog", movie
/// uipvpguildteamdialog): the guild battle's HUD with the two guilds (names and marks), the round, its time, the scores and up to
/// three fighters per side with their hp and an observe button. Pvp 'r' opens it when closed and sets the guilds
/// (scenestategame.cpp:5008-5012, FUN_14133a210); TeamPvp 's' sets the round and 't' shows the winner (vfunc_79, :230-276); the
/// PCs' hp changes reach the slots (PC::vfunc_74, pc.cpp:1505); MyPC::StopObserving clears the observed name (mypc.cpp:3726);
/// a downloaded guild mark reaches SetGuildMark (CUgcManager, ugcmanager_2.cpp:907). Tweens off; always on (SetFlag(0, 1), <see cref="AlwaysOn"/>).
/// </summary>
public sealed class PvPGuildTeamDialogController : UiController
{
    public override string Movie => "uipvpguildteamdialog";
    public override string TypeName => Name;
    public const string Name = "PvPGuildTeamDialog";
    public const int UiId = 0x4ec4;
    /// <summary>The statics s_strWinGame, s_strSemiWin and s_strSemiLose: the winner's sounds.</summary>
    public const string WinGameSound = "PC_win_game", SemiWinSound = "GuildBattle_SemiWin", SemiLoseSound = "GuildBattle_SemiLose";
    /// <summary>The common strings and massive event panel types of 't': no winner (4, 0x3fc), the own guild (2, 0x3fd), the other
    /// (0, 0x3fe), each for 4000 ms.</summary>
    public const int DrawText = 0x3fc, WinText = 0x3fd, LoseText = 0x3fe, DrawPanel = 4, WinPanel = 2, LosePanel = 0, PanelMs = 4000;
    /// <summary>CommonResource +0xa0, DEFAULT_GUILD_MARK_IMAGE_BATTLE_PATH: SetGuildMark's default for FUN_141029590.</summary>
    public const string DefaultMarkKey = "DEFAULT_GUILD_MARK_IMAGE_BATTLE_PATH";
    /// <summary>CommonResource +0x98, DEFAULT_GUILD_MARK_IMAGE_PATH (m_strNoGuild): FUN_141029590's fallback when the default is empty.</summary>
    public const string NoGuildMarkKey = "DEFAULT_GUILD_MARK_IMAGE_PATH";

    /// <summary>FUN_141029590's default mark: the battle default, else the no-guild mark when that is empty.</summary>
    public static string DefaultMark(GameTables tables)
    {
        string def = tables?.CommonResource(DefaultMarkKey);
        return string.IsNullOrEmpty(def) ? tables?.CommonResource(NoGuildMarkKey) ?? "" : def;
    }
    /// <summary>OnGuildMemberPopupMenu's Unk_PopupMenuInfo flags (mode 3, type 1, "") and FUN_141a7eb60's menu type.</summary>
    public const int PopupFlags = 0x3f3fe, PopupMenuType = 0xb;

    /// <summary>Unused: the movie class adds no public method, see FindEntity.</summary>
    protected override string EntityMethod => "";
    const string EntityClass = "PvPGuildTeamDialog";

    /// <summary>The movie's entity is found by its class (PvPGuildTeamDialog or the movie's pvp_guild_team_dialog over it).</summary>
    public override AsObject FindEntity()
    {
        static AsDisplayObject Walk(AsDisplayObject o)
        {
            for (var k = o.Class; k != null; k = k.Super) if (k.LocalName == EntityClass) return o;
            if (o is AsContainer c) foreach (var k in c.Children) if (Walk(k) is { } r) return r;
            return null;
        }
        return Host.Player.Root == null ? null : Walk(Host.Player.Root);
    }
    /// <summary>The ctor's SetTweenEnabled(0) and SetFlag(0, 1) (uipvpguildteamdialog.cpp:147 / :148): always on (UIDialog::vfunc_56),
    /// so the Esc key, the field Esc's open-dialog test and CloseAllDialogs pass it by (UIDialog::vfunc_13, uidialog.cpp:846;
    /// CUIService::IsDialogClosable, uiservice.cpp:1005). Flag 0, not flag 1: the open and close sounds are not played either.</summary>
    public override bool AlwaysOn => true;
    protected override bool TweenEnabled => false;

    /// <summary>CGuildManager's own CGuildInfo: GetGuildId (0 outside a guild) and GetGuildName.</summary>
    public Func<long> OwnGuildId = () => 0;
    public Func<string> OwnGuildName = () => "";
    /// <summary>The local PC's character id (PCBase::FUN_141656a80), null without a local PC.</summary>
    public Func<long?> OwnCharacterId = () => null;
    /// <summary>WorldService::FUN_141bd1530: the field's PC of a character id (the own PC included), null when none.</summary>
    public Func<long, GuildBattlePc?> FieldPc = _ => null;
    /// <summary>GetServerTick (ms).</summary>
    public Func<uint> ServerTick = () => 0;
    /// <summary>MyPC::StartObserving on the field's PC of this name (WorldService::FUN_141bd1420); false when no PC has it.</summary>
    public Func<string, bool> StartObserving = _ => false;
    /// <summary>MyPC::StopObserving.</summary>
    public Action StopObservingPc = () => { };
    /// <summary>FindMassiveEvent(0x4e4c)->FUN_1419f6a70(type, text, ms); false when the pane is not there.</summary>
    public Func<int, string, int, bool> MassivePanel = (_, _, _) => false;
    /// <summary>PlaySystemSound(name, "").</summary>
    public Action<string> Sound = _ => { };
    /// <summary>OnGuildMemberPopupMenu: FindProxyObjectByName(name), then the popup menu 0x4e39's FUN_141a7eb60 at (x, y) with the
    /// info (3, 0x3f3fe, 1, "") and the type 0xb.</summary>
    public Action<float, float, string> MemberPopup = (_, _, _) => { };
    /// <summary>FUN_141029590(guildId, mark, "", default) (ugcimagepath.cpp:488): the downloaded mark's path (GetGuildMarkPath), else
    /// the default (the download then starts, CUgcManager::DownloadGuildMark). Without the download service: the default.</summary>
    public Func<long, string, string, string> GuildMarkPath = (_, _, def) => def;

    /// <summary>m_info (Unk_PvPGuildTeamInfo): the two guilds of Pvp 'r'.</summary>
    public PvpGuildTeams Guilds { get; private set; }
    /// <summary>m_round: a round set while the movie was not loaded, shown at the load.</summary>
    public TeamPvpRound PendingRound { get; private set; }
    /// <summary>m_nEndTime: the round's end server tick.</summary>
    public uint EndTime { get; private set; }
    /// <summary>m_strObserved: the observed fighter's name.</summary>
    public string Observed { get; private set; } = "";

    object component;
    readonly object[] leftPlayers = new object[3], rightPlayers = new object[3];
    /// <summary>m_slots: the slot of each shown fighter's character id (a std::map, ordered by id).</summary>
    readonly SortedDictionary<ulong, object> slots = new();

    /// <summary>The character ids that have a slot, for checks.</summary>
    public IEnumerable<long> SlotIds => slots.Keys.Select(k => (long)k);

    /// <summary>OnLoadComplete: UIDialog's; m_pvpGuildTeamComponent and its m_leftPlayer1-3 / m_rightPlayer1-3; the held guilds
    /// (when guild A is set) and the held round (when its round is not 0, which is then reset).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        component = FindChild("m_pvpGuildTeamComponent", null);
        if (component == null) return;
        for (int i = 0; i < 3; i++)
        {
            leftPlayers[i] = FindChild("m_leftPlayer" + (i + 1), component);
            rightPlayers[i] = FindChild("m_rightPlayer" + (i + 1), component);
        }
        if (Guilds is { } g && g.A.GuildId != 0) ShowGuilds(g);
        if (PendingRound is { } r && r.Round != 0)
        {
            PendingRound = null;
            ShowRound(r);
        }
    }

    /// <summary>vfunc_26 (the unload): the component, the six slots and the slot map dropped.</summary>
    protected internal override void OnUnload()
    {
        component = null;
        Array.Clear(leftPlayers);
        Array.Clear(rightPlayers);
        slots.Clear();
    }

    /// <summary>vfunc_43: UIDialog's, then align (1, 0, 30).</summary>
    public override void Layout(double stageW, double stageH)
    {
        base.Layout(stageW, stageH);
        if (Host?.Entity != null) Host.Align(Host.Entity, 1, 0, 0x1e);
    }

    /// <summary>vfunc_67: UIDialog's close, then the local PC's StopObserving.</summary>
    public override void Close()
    {
        base.Close();
        if (OwnCharacterId() != null) StopObservingPc();
    }

    /// <summary>vfunc_72 each frame: while the end time has not passed, the time text.</summary>
    public void Update()
    {
        if (EndTime < ServerTick()) return;
        ShowTime(EndTime);
    }

    /// <summary>FUN_141926e30 / FUN_140accfb0: the named child (getChildByName), else the first match below it.</summary>
    object FindChild(string name, object parent)
    {
        if (Host == null) return null;
        if (Host.Child(name, parent ?? Host.Entity) is { } c) return c;
        return Host.FindNamed(name, (parent ?? Host.Entity) as AsDisplayObject);
    }

    /// <summary>FUN_14133a210 (Pvp 'r'): the guilds kept; with the movie, FUN_14133a4a0.</summary>
    public void SetGuilds(PvpGuildTeams g)
    {
        Guilds = g;
        if (Host?.Entity == null) return;
        ShowGuilds(g);
    }

    /// <summary>Streamer mode switched: the two guilds and the round's fighters again.</summary>
    public override void OnStreamerModeChanged()
    {
        if (IsClosed || Host?.Entity == null) return;
        if (Guilds is { } g) ShowGuildNames(g);
        foreach (var (id, slot) in slots)
            if (slot != null && FieldPc((long)id) is { } pc) ShowFighter(slot, pc);
    }

    /// <summary>FUN_14133a4a0: the own guild (by guild A's id) on the left, the other on the right; then both marks.</summary>
    void ShowGuilds(PvpGuildTeams g)
    {
        ShowGuildNames(g);
        SetGuildMark(g.A.GuildId, g.A.Mark);
        SetGuildMark(g.B.GuildId, g.B.Mark);
    }

    void ShowGuildNames(PvpGuildTeams g)
    {
        bool ownA = IsOwnGuildId(g.A.GuildId);
        Host.SetChildText("m_leftGuildName", ShownGuild((ownA ? g.A : g.B).Name) ?? "");
        Host.SetChildText("m_rightGuildName", ShownGuild((ownA ? g.B : g.A).Name) ?? "");
    }

    bool IsOwnGuildId(long id) => id == OwnGuildId();
    bool IsOwnGuildName(string name) => (name ?? "") == (OwnGuildName() ?? "");

    /// <summary>SetGuildMark: with the movie, a guild id not 0 that is one of the two: FUN_141029590(id, mark, "", the battle
    /// default) on setLeftGuildMark for the own guild, else setRightGuildMark.</summary>
    public void SetGuildMark(long guildId, string mark)
    {
        if (Host?.Entity == null || guildId == 0 || Guilds == null) return;
        if (Guilds.A.GuildId != guildId && Guilds.B.GuildId != guildId) return;
        string url = MarkPath(guildId, mark);
        if (component == null) return;
        Host.Invoke(component, IsOwnGuildId(guildId) ? "setLeftGuildMark" : "setRightGuildMark", url);
    }

    /// <summary>FUN_141029590(id, mark, "", the battle default): a mark's downloaded file, else the default.</summary>
    string MarkPath(long guildId, string mark) => GuildMarkPath(guildId, mark ?? "", DefaultMark(Model?.Tables));

    /// <summary>TeamPvp (vfunc_79): 's' ShowRound; 't' the winner's massive event panel with its sounds (each only when the pane
    /// is there), then StopObserving.</summary>
    public void OnTeamPvp(TeamPvpMessage m)
    {
        switch (m)
        {
            case TeamPvpRound r:
                ShowRound(r);
                break;
            case TeamPvpResult t:
                string Common(int id) => Model?.Tables?.Common(id) ?? "";
                if (t.WinnerGuildId == 0) MassivePanel(DrawPanel, Common(DrawText), PanelMs);
                else if (IsOwnGuildId(t.WinnerGuildId))
                {
                    if (MassivePanel(WinPanel, Common(WinText), PanelMs)) { Sound(WinGameSound); Sound(SemiWinSound); }
                }
                else if (MassivePanel(LosePanel, Common(LoseText), PanelMs)) Sound(SemiLoseSound);
                StopObserving();
                break;
        }
    }

    /// <summary>ShowRound: without the movie the round is kept. Else "ROUND {n}", the end time and its text, every slot's
    /// hideInfo and the slot map cleared; with an end time, the PCs of the round's list in the field fill the own guild's side
    /// (by guild name) or the other's, three each, their observe buttons off when the local PC is in the list; without one,
    /// clearTime. Then the scores, the own guild's (by score A's guild id) on the left.</summary>
    public void ShowRound(TeamPvpRound r)
    {
        if (Host?.Entity == null) { PendingRound = r; return; }
        Host.SetChildText("m_roundText", "ROUND " + r.Round);
        EndTime = (uint)r.EndTime;
        ShowTime(EndTime);
        for (int i = 0; i < 3; i++)
        {
            if (leftPlayers[i] != null) Host.Invoke(leftPlayers[i], "hideInfo");
            if (rightPlayers[i] != null) Host.Invoke(rightPlayers[i], "hideInfo");
        }
        slots.Clear();
        if (EndTime != 0)
        {
            int left = 0, right = 0;
            long own = OwnCharacterId() ?? 0;
            var ids = r.CharacterIds ?? Array.Empty<long>();
            bool playing = false;
            foreach (long id in ids) if (id != 0 && id == own) { playing = true; break; }
            foreach (long id in ids)
            {
                if (FieldPc(id) is not { } pc) continue;
                if (IsOwnGuildName(pc.GuildName))
                {
                    if (left >= 3) continue;
                    FillPlayerSlot(leftPlayers[left++], pc, playing);
                }
                else
                {
                    if (right >= 3) continue;
                    FillPlayerSlot(rightPlayers[right++], pc, playing);
                }
            }
        }
        else if (component != null) { Host.Invoke(component, "clearTime"); shownOn = null; }
        bool ownA = IsOwnGuildId(r.A.GuildId);
        Host.SetChildText("m_leftGuildScore", (ownA ? r.A : r.B).Score.ToString());
        Host.SetChildText("m_rightGuildScore", (ownA ? r.B : r.A).Score.ToString());
    }

    /// <summary>FUN_14133b900: setTime with "0000" once the end tick passed, else the minutes and seconds left as "%02d%02d".</summary>
    /// The text changes once a second: the call is skipped while the seconds left are the ones last shown.
    void ShowTime(uint endTime)
    {
        if (component == null) return;
        uint now = ServerTick();
        int sec = now > endTime ? -1 : (int)((endTime - now) / 1000);
        if (sec == shownSeconds && component == shownOn) return;
        shownSeconds = sec;
        shownOn = component;
        string text = sec < 0 ? "0000" : (sec / 60).ToString("00") + (sec % 60).ToString("00");
        Host.Invoke(component, "setTime", text);
    }

    int shownSeconds = int.MinValue;
    object shownOn;

    /// <summary>FillPlayerSlot: the slot kept for the character id; showCharInfo(name, sub job text, hp, max hp); its
    /// m_observeButton disabled while the local PC plays, else enabled and selected when its name is the observed one
    /// (case-insensitive).</summary>
    void FillPlayerSlot(object slot, GuildBattlePc pc, bool playing)
    {
        slots[(ulong)pc.CharacterId] = slot;
        if (slot == null) return;
        ShowFighter(slot, pc);
        bool observed = string.Equals(pc.Name ?? "", Observed, StringComparison.OrdinalIgnoreCase);
        if (FindChild("m_observeButton", slot) is not { } button) return;
        if (playing) Host.Set(button, "enabled", false);
        else
        {
            Host.Set(button, "enabled", true);
            Host.Set(button, "selected", observed);
        }
    }

    void ShowFighter(object slot, GuildBattlePc pc) =>
        Host.Invoke(slot, "showCharInfo", ShownName(pc.Name), pc.SubJob.ToString(), (double)pc.Hp, (double)pc.MaxHp);

    /// <summary>FUN_14133afb0 (PC::vfunc_74 of a PC with a PvP point): the slot of that character's setHpBar(hp, max).</summary>
    public void SetHp(long characterId, long hp, long maxHp)
    {
        if (!slots.TryGetValue((ulong)characterId, out var slot) || slot == null) return;
        Host?.Invoke(slot, "setHpBar", (double)hp, (double)maxHp);
    }

    /// <summary>ClearObservedPlayer (MyPC::StopObserving): no observed name, every observe button unselected.</summary>
    public void ClearObservedPlayer()
    {
        Observed = "";
        UpdateObserveButtons(null);
    }

    /// <summary>vfunc_28: onObserve(name) stops the spectate when it is the observed name (case-insensitive), else watches that
    /// player; OnGuildMemberPopupMenu(x, y, name) opens the player menu.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (string.Equals(name, "onObserve", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 0 })
            {
                string who = RealName(Rt.ToString(args[0]));
                if (string.Equals(who, Observed, StringComparison.OrdinalIgnoreCase)) StopObserving();
                else ObservePlayer(who);
            }
            return true;
        }
        if (string.Equals(name, "OnGuildMemberPopupMenu", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: >= 3 })
                MemberPopup((float)Rt.ToNumber(args[0]), (float)Rt.ToNumber(args[1]), RealName(Rt.ToString(args[2])));
            return true;
        }
        return false;
    }

    /// <summary>ObservePlayer: needs a local PC; the name kept; no PC of that name, StopObserving; else StartObserving and the
    /// buttons (the one of that PC selected).</summary>
    void ObservePlayer(string who)
    {
        if (OwnCharacterId() == null) return;
        Observed = who;
        if (!StartObserving(who)) { StopObserving(); return; }
        UpdateObserveButtons(who);
    }

    /// <summary>StopObserving: needs a local PC; no observed name, MyPC::StopObserving, every button unselected.</summary>
    void StopObserving()
    {
        if (OwnCharacterId() == null) return;
        Observed = "";
        StopObservingPc();
        UpdateObserveButtons(null);
    }

    /// <summary>UpdateObserveButtons: each slot's m_observeButton selected when it is the target's (by character id).</summary>
    void UpdateObserveButtons(string target)
    {
        if (Host == null) return;
        long? targetId = null;
        if (target != null)
            foreach (var k in slots.Keys)
                if (FieldPc((long)k) is { } pc && pc.Name == target) { targetId = (long)k; break; }
        foreach (var (id, slot) in slots)
        {
            if (slot == null || FindChild("m_observeButton", slot) is not { } button) continue;
            Host.Set(button, "selected", targetId == (long)id);
        }
    }
}
