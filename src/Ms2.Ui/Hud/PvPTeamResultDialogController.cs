using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Items;
using Ms2.Ui.Skills;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIPvPTeamResultDialog (client/ms2/uipvpteamresultdialog.cpp, UI id 0x4ed2, type name "PvPTeamResultDialog", movie
/// uipvpteamresultdialog): the team PvP's two member tables, the scores and the end result with its reward. Unk_PvpEntryBlock::OnMessage
/// (unit_14101b7f0_pvpteammembertables.cpp:71-160) drives it: 0x6b resets it and sets the own team, 0x6c the scores, 0x6d the
/// members, 0x6e the result (opening it when closed); the score dialog's OnShowResult toggles it. Its close sends Pvp 0x6e once a
/// result was set.
/// </summary>
public sealed class PvPTeamResultDialogController : UiController
{
    public PvPTeamResultDialogController(PvpTeamTables teams, GameTables tables) { Teams = teams; Tables = tables; }

    public override string Movie => "uipvpteamresultdialog";
    protected override bool TweenEnabled => true;   // UIPvPTeamResultDialog ctor: SetTweenEnabled(1) (uipvpteamresultdialog.cpp:112)
    protected override string EntityMethod => "showLastResult";
    public override string TypeName => Name;
    public const string Name = "PvPTeamResultDialog";
    public const int UiId = 0x4ed2;
    /// <summary>The statics s_strBattleFieldWin and s_strMassiveFail: the result's win and lose sounds.</summary>
    public const string WinSound = "BattleField_Win", LoseSound = "massive_fail";
    public const string WinnerRewardKey = "s_team_pvp_winner_reward_one_type", LoserRewardKey = "s_team_pvp_loser_reward_one_type";
    /// <summary>BindRewardItem's CreateItemInfoSlot icon type.</summary>
    public const int RewardIconType = 0x411;

    public PvpTeamTables Teams { get; }
    /// <summary>The ClientConstants reward item, the item and string tables and the common strings.</summary>
    public GameTables Tables { get; }

    /// <summary>The local PC's character id (PCBase::FUN_141656a80), null without a local PC.</summary>
    public Func<long?> OwnCharacterId = () => null;
    /// <summary>The local PC's CPvPInfo point (GetPoint), null without a local PC.</summary>
    public Func<int?> OwnPvpPoint = () => null;
    /// <summary>The send of the close's Pvp 0x6e.</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>PlaySystemSound(name, "").</summary>
    public Action<string> Sound = _ => { };

    /// <summary>m_nCount: the result's reward count, -1 before a result.</summary>
    public int Count { get; private set; } = -1;
    /// <summary>m_nWinTeam and m_nMyTeam: 1 for team 0xc9, 2 for 0xca, 0 for none.</summary>
    public int WinTeam { get; private set; }
    public int MyTeam { get; private set; }

    /// <summary>The members given to AddOrUpdateTeamMember (red team flag, row), in call order, for checks.</summary>
    public IReadOnlyList<(bool Red, IDictionary<string, object> Row)> SentRows => sentRows;
    readonly List<(bool, IDictionary<string, object>)> sentRows = new();
    /// <summary>The last showLastResult reward text, for checks.</summary>
    public string LastRewardText { get; private set; } = "";
    readonly SortedSet<string> slots = new(StringComparer.Ordinal);

    /// <summary>OnLoadComplete: UIDialog's, then FUN_141345de0 (the own team, the members, the scores and the result).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        ShowAll();
    }

    /// <summary>vfunc_43: UIDialog's, then align (1, 0, 150).</summary>
    public override void Layout(double stageW, double stageH)
    {
        base.Layout(stageW, stageH);
        if (Host?.Entity != null) Host.Align(Host.Entity, 1, 0, 150);
    }

    /// <summary>vfunc_28: OnClose closes.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (string.Equals(name, "OnClose", StringComparison.OrdinalIgnoreCase)) { Close(); return true; }
        return false;
    }

    /// <summary>vfunc_67: with a result set (count 0 or more) Pvp 0x6e goes and the count goes back to -1; the reward slots are
    /// unbound (UnbindRewardSlots), then UIDialog's close.</summary>
    public override void Close()
    {
        if (Count >= 0)
        {
            Send(new PvpRequest(0x6e));
            Count = -1;
        }
        UnbindRewardSlots();
        base.Close();
    }

    /// <summary>FUN_141345de0: needs the movie; UpdateMyTeam, UpdateTeamMembers, the scores (FUN_1413456a0), the result
    /// (FUN_1413457f0).</summary>
    void ShowAll()
    {
        if (Host?.Entity == null) return;
        UpdateMyTeam();
        UpdateTeamMembers();
        UpdateScore();
        ShowResult();
    }

    /// <summary>ResetResult (Pvp 0x6b): no result, no teams.</summary>
    public void ResetResult()
    {
        Count = -1;             // m_nUnk17c (-1 here, 0 in SetResult) is read nowhere in the class
        WinTeam = 0;
        MyTeam = 0;
    }

    static int TeamIndex(int point) => point == PvpTeamTables.RedTeam ? 1 : point == PvpTeamTables.BlueTeam ? 2 : 0;

    /// <summary>SetMyTeam (Pvp 0x6b, uipvpteamresultdialog.cpp:157-171): without a local PC nothing changes; else its PvP point
    /// as 1 (0xc9), 2 (0xca) or 0, then UpdateMyTeam.</summary>
    public void SetMyTeam()
    {
        if (OwnPvpPoint() is not { } point) return;
        MyTeam = TeamIndex(point);
        UpdateMyTeam();
    }

    /// <summary>UpdateMyTeam: needs the movie; SetMyTeam(team).</summary>
    void UpdateMyTeam()
    {
        if (Host?.Entity == null) return;
        Host.Invoke(Host.Entity, "SetMyTeam", MyTeam);
    }

    /// <summary>Streamer mode switched: the rows again.</summary>
    public override void OnStreamerModeChanged()
    {
        if (!IsClosed && Host?.Entity != null) UpdateTeamMembers();
    }

    /// <summary>UpdateTeamMembers (Pvp 0x6d): needs the movie; each row of team 0xc9, then 0xca, to AddOrUpdateTeamMember(red, row)
    /// (FUN_141345c60: needs the local PC).</summary>
    public void UpdateTeamMembers()
    {
        if (Host?.Entity == null) return;
        foreach (int team in new[] { PvpTeamTables.RedTeam, PvpTeamTables.BlueTeam })
        {
            var rows = Teams.Rows(team);
            for (int j = 0; j < rows.Count; j++)
            {
                if (Row(j, rows[j]) is not { } row) continue;
                bool red = team == PvpTeamTables.RedTeam;
                sentRows.Add((red, row));
                Host.Invoke(Host.Entity, "AddOrUpdateTeamMember", red, Host.Obj(PvPRankingDialogController.Pairs(row)));
            }
        }
    }

    /// <summary>FUN_141345c60: index, charName, kill (the row's win), death (its lose), steal (its kill), isOffline, isMe, job;
    /// null without a row or a local PC.</summary>
    Dictionary<string, object> Row(int index, PvpTeamTables.Row r)
    {
        if (r == null || OwnCharacterId() is not long own) return null;
        return new Dictionary<string, object>
        {
            ["index"] = index,
            ["charName"] = ShownName(r.Name),
            ["kill"] = r.Win,
            ["death"] = r.Lose,
            ["steal"] = r.Kill,
            ["isOffline"] = !r.Online,
            ["isMe"] = own == r.CharacterId,
            ["job"] = r.Job,
        };
    }

    /// <summary>FUN_1413456a0 (Pvp 0x6c): needs the movie; UpdateScore(red, blue).</summary>
    public void UpdateScore()
    {
        if (Host?.Entity == null) return;
        var (red, blue) = Teams.Scores;
        Host.Invoke(Host.Entity, "UpdateScore", red, blue);
    }

    /// <summary>SetResult (Pvp 0x6e): the count, the winning team as 1, 2 or 0; then the result when the movie is there.</summary>
    public void SetResult(int team, int count)
    {
        Count = count;
        WinTeam = TeamIndex(team);
        if (Host?.Entity != null) ShowResult();
    }

    /// <summary>
    /// FUN_1413457f0: before a result showLastResult(false, "", "", "", 0). With one: the constants' pvpBtiRewardItem bound with the
    /// count ("PvPTeamResultDialog_&lt;item&gt;"; the icon empty for a count of 0), its name (string table 1); the own team winning plays
    /// BattleField_Win and takes s_team_pvp_winner_reward_one_type(name, count), else massive_fail and the loser text; then
    /// showLastResult(true, icon, "", text, winning team). The client also sets the Razer Chroma state 9 on a win; there is no
    /// keyboard lighting here.
    /// </summary>
    void ShowResult()
    {
        if (Host?.Entity == null) return;
        if (Count < 0)
        {
            LastRewardText = "";
            Host.Invoke(Host.Entity, "showLastResult", false, "", "", "", 0);
            return;
        }
        int item = Tables?.PvpBtiRewardItem ?? 0;
        string icon = BindRewardItem(item, Count);
        string name = Tables?.StringTableText(1, item) ?? "";
        if (Count == 0) icon = "";
        string text;
        if (MyTeam == WinTeam)
        {
            Sound(WinSound);
            text = ClientFormat.Format(Tables?.Common(WinnerRewardKey) ?? "", name, Count);
        }
        else
        {
            Sound(LoseSound);
            text = ClientFormat.Format(Tables?.Common(LoserRewardKey) ?? "", name, Count);
        }
        LastRewardText = text;
        Host.Invoke(Host.Entity, "showLastResult", true, icon, "", text, WinTeam);
    }

    /// <summary>BindRewardItem: the slot "PvPTeamResultDialog_&lt;item&gt;", made once with the item at rarity 1 and the count
    /// (CreateItemInfoSlot(key, item, 0, 0x411, 0)); "" for an item the table lacks.</summary>
    string BindRewardItem(int itemId, int amount)
    {
        string key = TypeName + "_" + itemId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (slots.Contains(key)) return key;
        if (Host?.Model is not { } model || Tables == null || Item.CreatePlain(Tables.Items, itemId, 1) is not { } item) return "";
        item.SetCountClamped(amount);
        model.ItemSlots[key] = new ItemInfoSlot(key, item, 0, RewardIconType, 0);
        slots.Add(key);
        return key;
    }

    /// <summary>UnbindRewardSlots: every bound slot destroyed (DestroyItemInfoSlot).</summary>
    void UnbindRewardSlots()
    {
        if (Host?.Model is { } model) foreach (var s in slots) model.UnregisterItemSlot(s);
        slots.Clear();
    }
}
