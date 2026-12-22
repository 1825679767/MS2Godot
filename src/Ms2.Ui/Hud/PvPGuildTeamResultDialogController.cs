using Ms2.Net.Wire;
using Ms2.Net.Packets;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIPvPGuildTeamResultDialog (client/ms2/uipvpguildteamresultdialog.cpp, UI id 0x4ec7, type name "PvPGuildTeamResultDialog",
/// movie uipvpguildteamresultdialog): the result of a guild battle (Pvp 'u', SetGuildBattleResult, scenestategame.cpp:5014-5018)
/// or of a guild vs game (Guild 0x7a, SetVsGameResult, guildmanager.cpp:2698): the two guilds with their result, score, name,
/// time and mark, and the reward line. The dialog object always exists (CUIService::FindObject); a result refreshes it when its
/// movie is loaded, else opens it (FUN_141924630 / FUN_141924680). Closing a guild battle's result (mode 0) sends Pvp 0x68.
/// Tweens on; not closable (SetFlag(1, 1), <see cref="NotClosable"/>).
/// </summary>
public sealed class PvPGuildTeamResultDialogController : UiController
{
    public override string Movie => "uipvpguildteamresultdialog";
    public override string TypeName => Name;
    /// <summary>The ctor's SetFlag(1, 1) (uipvpguildteamresultdialog.cpp:110): the Esc key and CloseAllDialogs pass it by (UIDialog::vfunc_13,
    /// uidialog.cpp:848; CUIService::IsDialogClosable, uiservice.cpp:1009).</summary>
    public override bool NotClosable => true;
    public const string Name = "PvPGuildTeamResultDialog";
    public const int UiId = 0x4ec7;
    /// <summary>The guild battle's reward item (0x55d4a86) and the common strings of the time (0x3ff), the negative seconds (0x400)
    /// and the reward line (0x401).</summary>
    public const int RewardItem = 90000006, TimeText = 0x3ff, NegativeSecondsText = 0x400, RewardText = 0x401;
    /// <summary>Unload's Pvp mode for a guild battle's result.</summary>
    public const byte CloseRequest = 0x68;
    public const string BattleTitleKey = "s_PvpGuildResult_title_pvp", VsGameTitleKey = "s_PvpGuildResult_title_vsGame";
    public const string VsGameLoseKey = "s_PvpGuildResult_vsGame_result_lose", VsGameWinKey = "s_PvpGuildResult_vsGame_result_win",
        VsGameDrawKey = "s_PvpGuildResult_vsGame_result_draw";
    /// <summary>PlayResultSounds: the own guild as guild A, else the other; then the reward's.</summary>
    public const string WinSound = "massive_success", WinSound2 = "BattleField_Win", WinNotice = "system_notice_GuildBattleGuide06",
        LoseSound = "massive_fail", LoseNotice = "system_notice_GuildBattleGuide07", RewardSound = "guildBattle_Reward";

    /// <summary>Unk_PgtrGuild: a guild's name, id, score, minutes, seconds, mark, and the result and time texts.</summary>
    public sealed class Guild
    {
        public string Name = "", Mark = "", Result = "", Time = "";
        public long Id;
        public int Score, Minutes, Seconds;
    }

    protected override string EntityMethod => "setLeftData";
    protected override bool TweenEnabled => true;

    /// <summary>CGuildManager's own CGuildInfo::GetGuildId.</summary>
    public Func<long> OwnGuildId = () => 0;
    public Action<IOutPacket> Send = _ => { };
    /// <summary>PlaySystemSound(name, "").</summary>
    public Action<string> Sound = _ => { };
    /// <summary>FUN_141029590(guildId, mark, "", default) (ugcimagepath.cpp:488): the downloaded mark's path, else the default (the
    /// download then starts). Without the download service: the default.</summary>
    public Func<long, string, string, string> GuildMarkPath = (_, _, def) => def;

    /// <summary>The tables, for a result set before the movie is loaded (the dialog object outlives its movie).</summary>
    public GameTables Tables;
    GameTables T => Tables ?? Host?.Model?.Tables;

    /// <summary>m_nMode: 0 a guild battle, 1 a vs game.</summary>
    public int Mode { get; private set; }
    public string Title { get; private set; } = "";
    public string Reward { get; private set; } = "";
    /// <summary>m_nRewardItem: the reward's item id, 0 for a text line.</summary>
    public int RewardItemId { get; private set; }
    /// <summary>Whether guild A shows on the left (else guild B).</summary>
    public bool Swap { get; private set; }
    public bool PlaysSound { get; private set; }
    public bool OwnIsA { get; private set; }
    public Guild A { get; private set; } = new();
    public Guild B { get; private set; } = new();

    /// <summary>Whether the movie is loaded: vfunc_26 runs once per loaded movie. The client's vfunc_26 also runs for a movie that
    /// unloads before its load completed; ours sends nothing then.</summary>
    bool loaded;

    /// <summary>vfunc_26 (the unload): a guild battle's result sends Pvp 0x68.</summary>
    protected internal override void OnUnload()
    {
        if (!loaded) return;
        loaded = false;
        if (Mode == 0) Send(new PvpRequest(CloseRequest));
    }

    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        loaded = true;
        Show();
    }

    /// <summary>vfunc_43: UIDialog's, then align (0, 0, -30).</summary>
    public override void Layout(double stageW, double stageH)
    {
        base.Layout(stageW, stageH);
        if (Host?.Entity != null) Host.Align(Host.Entity, 0, 0, -30);
    }

    /// <summary>vfunc_28: OnClose closes it.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (!string.Equals(name, "OnClose", StringComparison.OrdinalIgnoreCase)) return false;
        Close();
        return true;
    }

    string Common(int id) => T?.Common(id) ?? "";
    string CommonKey(string key) => T?.Common(key) ?? "";

    /// <summary>SetGuildBattleResult (Pvp 'u'): mode 0; guild A won; the own guild (by A's id) on the left; A's time
    /// FormatStringId(0x3ff, min, sec); B's time its minutes, with the seconds when above 0 or BlockFormat(0x400, sec) added when
    /// below 0; the reward line FormatStringId(0x401, the item's name, count) when the count is not 0; the reward item 0x55d4a86.</summary>
    public void SetGuildBattleResult(PvpGuildBattleResult m)
    {
        Mode = 0;
        A = FromBattle(m.A);
        B = FromBattle(m.B);
        Title = CommonKey(BattleTitleKey);
        A.Result = "win";
        B.Result = "lose";
        OwnIsA = A.Id == OwnGuildId();
        PlaysSound = true;
        Swap = OwnIsA;
        A.Time = ClientFormat.Format(Common(TimeText), A.Minutes, A.Seconds);
        B.Time = ClientFormat.Format("{0}", B.Minutes);
        if (B.Seconds > 0) B.Time = ClientFormat.Format(Common(TimeText), B.Minutes, B.Seconds);
        else if (B.Seconds < 0) B.Time += ClientFormat.Format(Common(NegativeSecondsText), B.Seconds);
        Reward = "";
        if (m.RewardCount != 0)
            Reward = ClientFormat.Format(Common(RewardText), T?.StringTableText(1, RewardItem) ?? "", m.RewardCount);
        RewardItemId = RewardItem;
    }

    static Guild FromBattle(PvpResultGuild g) => new()
    {
        Name = g.Name ?? "", Id = g.GuildId, Score = g.Score, Minutes = g.Minutes, Seconds = g.Seconds, Mark = g.Mark ?? "",
    };

    /// <summary>SetVsGameResult (Guild 0x7a): mode 1; A on the left; no reward item and no sounds; the results by score; the
    /// reward line is the key of the other guild's result (lose for its win, win for its lose, draw) formatted with its name.</summary>
    public void SetVsGameResult(IReadOnlyList<(long GuildId, string Name, string Mark, int Score)> guilds)
    {
        Mode = 1;
        A = FromVsGame(guilds.Count > 0 ? guilds[0] : default);
        B = FromVsGame(guilds.Count > 1 ? guilds[1] : default);
        Title = CommonKey(VsGameTitleKey);
        Swap = true;
        RewardItemId = 0;
        PlaysSound = false;
        if (A.Score > B.Score) { A.Result = "win"; B.Result = "lose"; }
        else if (A.Score < B.Score) { A.Result = "lose"; B.Result = "win"; }
        else { A.Result = "draw"; B.Result = "draw"; }
        // FUN_1413420e0(own id, true): the guild that is not the own one
        var other = A.Id == OwnGuildId() ? B : A;
        string key = other.Result switch { "win" => VsGameLoseKey, "lose" => VsGameWinKey, "draw" => VsGameDrawKey, _ => null };
        (vsRewardKey, vsRewardGuild) = (key, other.Name);
        if (key != null) Reward = ClientFormat.Format(CommonKey(key), other.Name);
    }

    /// <summary>The vs game's reward line: its key and the other guild's name; the text to draw is made when the movie shows it.</summary>
    string vsRewardKey, vsRewardGuild;

    string ShownReward() => Mode == 1 && vsRewardKey != null && IsStreamerMode ? ClientFormat.Format(CommonKey(vsRewardKey), ShownGuild(vsRewardGuild)) : Reward;

    static Guild FromVsGame((long GuildId, string Name, string Mark, int Score) g) => new()
    {
        Id = g.GuildId, Name = g.Name ?? "", Mark = g.Mark ?? "", Score = g.Score,
    };

    /// <summary>GetGuildBySide: with the swap the left is A, else B.</summary>
    Guild Side(bool left) => Swap == left ? A : B;

    /// <summary>Streamer mode switched: the names again, without the sounds.</summary>
    public override void OnStreamerModeChanged()
    {
        if (!IsClosed && Host?.Entity != null) Draw();
    }

    /// <summary>FUN_1413418a0 (Show): with the movie, m_msg the title; setLeftData / setRightData (result, score, name, time);
    /// setRewardText (text, "item" or "text"); both marks; the reward item's setRewardIcon; the sounds.</summary>
    public void Show()
    {
        if (Host?.Entity == null) return;
        Draw();
        PlayResultSounds();
    }

    void Draw()
    {
        Host.SetChildText("m_msg", Title);
        var left = Side(true);
        var right = Side(false);
        Host.Invoke(Host.Entity, "setLeftData", left.Result, left.Score, ShownGuild(left.Name), left.Time);
        Host.Invoke(Host.Entity, "setRightData", right.Result, right.Score, ShownGuild(right.Name), right.Time);
        Host.Invoke(Host.Entity, "setRewardText", ShownReward(), RewardItemId != 0 ? "item" : "text");
        SetGuildMark(left.Id, left.Mark);
        SetGuildMark(right.Id, right.Mark);
        if (RewardItemId != 0 && T?.Items.Get(RewardItemId) is { } item)
            Host.Invoke(Host.Entity, "setRewardIcon", item.IconPath);
    }

    /// <summary>SetGuildMark: with the movie, an id not 0 that is A's or B's: the mark's path on setLeftGuildMark when it is the
    /// left guild's, else setRightGuildMark.</summary>
    public void SetGuildMark(long guildId, string mark)
    {
        if (Host?.Entity == null || guildId == 0) return;
        if (A.Id != guildId && B.Id != guildId) return;
        string url = GuildMarkPath(guildId, mark ?? "", PvPGuildTeamDialogController.DefaultMark(T));
        Host.Invoke(Host.Entity, Side(true).Id == guildId ? "setLeftGuildMark" : "setRightGuildMark", url);
    }

    /// <summary>PlayResultSounds: a guild battle's only; the own guild as A wins (the Chroma state 9 is not kept), else loses;
    /// then the reward's sound.</summary>
    void PlayResultSounds()
    {
        if (!PlaysSound) return;
        if (OwnIsA) { Sound(WinSound); Sound(WinSound2); Sound(WinNotice); }
        else { Sound(LoseSound); Sound(LoseNotice); }
        Sound(RewardSound);
    }
}
