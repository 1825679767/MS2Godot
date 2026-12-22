using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Items;
using Ms2.Ui.Skills;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIPvPResultDialog (client/ms2/uipvpresultdialog.cpp, UI id 0x4e9b, type name "PvPResultDialog", movie uipvpresultdialog): the
/// field PvP's whole ranking with kills, deaths, damage and each row's reward count, and the own last rank's reward line. The
/// ranking dialog's result button opens it; Pvp 0x68 (PvpTimer::OnMessage, unit_141017950_pvprankinglist.cpp:166-178) opens it
/// when closed and sets the last rank; 0x67 and 0x6a update the rows that moved while it is open. Its close sends Pvp 0x68 once a
/// last rank was set.
/// </summary>
public sealed class PvPResultDialogController : UiController
{
    public PvPResultDialogController(PvpRankingList ranking, GameTables tables) { Ranking = ranking; Tables = tables; }

    public override string Movie => "uipvpresultdialog";
    protected override bool TweenEnabled => true;   // UIPvPResultDialog ctor: SetTweenEnabled(1) (uipvpresultdialog.cpp:86)
    /// <summary>PvPResultDialog's own method (scaleform.ms2.controls.dialog.PVP.PvPResultDialog).</summary>
    protected override string EntityMethod => "showLastResult";
    public override string TypeName => Name;                 // GetTypeName (@0x141343a70)
    public const string Name = "PvPResultDialog";
    public const int UiId = 0x4e9b;
    /// <summary>The ctor's mode (m_178) and reward item (m_17c, 0x55d4a86) before the own PvP info sets them.</summary>
    public const int DefaultMode = 2, DefaultRewardItem = 90000006;
    /// <summary>CPvPInfo modes: free for all and one punch (IsOnePunchMode, pvpinfo.cpp:78).</summary>
    public const int FfaMode = 2, OnePunchMode = 5;
    /// <summary>The reward line's format (FormatStringId 0x401: the item's name, the rank).</summary>
    public const int RewardTextId = 0x401;
    /// <summary>The rows that get a reward by rank (1 to 10, the constants' ten counts).</summary>
    public const int RewardRanks = 10;

    public PvpRankingList Ranking { get; }

    /// <summary>The local PC's character id (PCBase::FUN_141656a80), null without a local PC.</summary>
    public Func<long?> OwnCharacterId = () => null;
    /// <summary>WorldService::FUN_141bd1530 then GetSubJob: the sub job of the field's PC with this character id, null when none is in
    /// the field.</summary>
    public Func<long, int?> FieldPcSubJob = _ => null;
    /// <summary>The local PC's CPvPInfo mode (m_nMode), null without a local PC or without PvP info.</summary>
    public Func<int?> OwnPvpMode = () => null;
    /// <summary>The send of the close's Pvp 0x68.</summary>
    public Action<IOutPacket> Send = _ => { };

    /// <summary>m_178: the PvP mode the reward counts follow.</summary>
    public int Mode { get; private set; } = DefaultMode;
    /// <summary>m_17c: the reward item.</summary>
    public int RewardItem { get; private set; } = DefaultRewardItem;
    /// <summary>m_180: the own last rank, -1 when none was set.</summary>
    public int LastRank { get; private set; } = -1;
    /// <summary>The text the last showLastResult call had.</summary>
    public string LastResultText { get; private set; } = "";
    /// <summary>The rows given to AddOrUpdateMember, in call order (the movie keeps them in its list).</summary>
    public IReadOnlyList<IDictionary<string, object>> SentRows => sentRows;
    readonly List<IDictionary<string, object>> sentRows = new();

    /// <summary>The ClientConstants rewards, the item and string tables (read before the movie loads, too).</summary>
    public GameTables Tables { get; }

    /// <summary>OnLoadComplete (@0x141343b70): UIDialog's, then every row and the last result (FUN_141344780 with m_180).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        ShowAll(LastRank);
    }

    /// <summary>vfunc_43 (@0x141344990): UIDialog's, then align (1, 0, 150).</summary>
    public override void Layout(double stageW, double stageH)
    {
        base.Layout(stageW, stageH);
        if (Host?.Entity != null) Host.Align(Host.Entity, 1, 0, 150);
    }

    /// <summary>vfunc_28 (@0x1413448f0): OnClose closes (vfunc_67).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (string.Equals(name, "OnClose", StringComparison.OrdinalIgnoreCase)) { Close(); return true; }
        return false;
    }

    /// <summary>vfunc_67 (@0x141343af0): with a last rank set (m_180 &gt;= 0) the close sends Pvp 0x68; the rank goes back to -1.</summary>
    public override void Close()
    {
        if (LastRank >= 0) Send(new PvpRequest(0x68));
        LastRank = -1;
        base.Close();
    }

    /// <summary>FUN_141344780 (@0x141344780): needs the movie. Ranks 1 to the row count to AddOrUpdateMember, then
    /// SetLastResult(rank).</summary>
    void ShowAll(int rank)
    {
        if (Host?.Entity == null) return;
        for (int n = 1; n <= Ranking.Count; n++) AddRow(n);
        SetLastResult(rank);
    }

    /// <summary>Streamer mode switched: the rows again.</summary>
    public override void OnStreamerModeChanged()
    {
        if (!IsClosed && Host?.Entity != null) UpdateRows(1, Ranking.Count);
    }

    /// <summary>FUN_141343c10 (@0x141343c10): needs the movie. The ranks from the lower to the higher of the two that have a row
    /// go to AddOrUpdateMember.</summary>
    public void UpdateRows(int from, int to)
    {
        if (Host?.Entity == null) return;
        for (int n = Math.Min(from, to); n <= Math.Max(from, to); n++) AddRow(n);
    }

    void AddRow(int rank)
    {
        if (Row(rank, Ranking.At(rank)) is not { } row) return;
        sentRows.Add(row);
        Host.Invoke(Host.Entity, "AddOrUpdateMember", Host.Obj(PvPRankingDialogController.Pairs(row)));
    }

    /// <summary>
    /// SetLastResult (@0x141343da0): the rank is kept (m_180); with the movie, a rank above 0 makes the reward line (common 0x401
    /// with the reward item's name and the rank) for setRewardText, and the item's icon goes to setRewardIcon; then
    /// showLastResult(rank, line), the line empty for any other rank. The movie has no setRewardText (its Invoke finds no
    /// method), so it is called only when the movie has it.
    /// </summary>
    public void SetLastResult(int rank)
    {
        LastRank = rank;
        if (Host?.Entity == null) return;
        string text = "";
        if (rank > 0)
        {
            text = ClientFormat.Format(Tables?.Common(RewardTextId) ?? "", Tables?.StringTableText(1, RewardItem) ?? "", rank);
            if (Host.Has(Host.Entity, "setRewardText")) Host.Invoke(Host.Entity, "setRewardText", text);
            if (RewardIcon() is { } icon) Host.Invoke(Host.Entity, "setRewardIcon", icon);
        }
        LastResultText = text;
        Host.Invoke(Host.Entity, "showLastResult", rank, text);
    }

    /// <summary>FUN_1413440a0 (@0x1413440a0): with the local PC's PvP info, the mode and the reward item come from it
    /// (CPvPInfo::GetRewardItemId, pvpinfo.cpp:139: one punch mode's item, else the free for all one).</summary>
    public void ApplyOwnPvpInfo()
    {
        if (OwnPvpMode() is not int mode) return;
        Mode = mode;
        if (Tables is { } t) RewardItem = mode == OnePunchMode ? t.PvpOnePunchRewardItem : t.PvpFfaRewardItem;
    }

    /// <summary>FUN_14053f870(m_17c) then GetIconPath: null when the item table has no such item.</summary>
    string RewardIcon() => Tables is { } t && Item.Create(t.Items, RewardItem, 1) is { } item ? item.IconPath : null;

    /// <summary>
    /// FUN_141344210 (@0x141344210): needs a row and a local PC. rank, charName, rankText ("-" unless HasRank and online), score,
    /// kill, death, damage, isOffline, isMe, job (the field PC's sub job, else 0), rewardIcon (the reward item's icon or "") and
    /// rewardCount: 0 offline; a ranked row (HasRank) at 1 to 10 gets the mode's count for its rank (free for all adds the
    /// addition rate per kill), a ranked row past 10 gets 0; an unranked row gets the mode's tenth count. Modes other than 2
    /// and 5 get 0.
    /// </summary>
    Dictionary<string, object> Row(int rank, PvpRankingList.Row entry)
    {
        if (entry == null || OwnCharacterId() is not long own) return null;
        var t = Tables;
        int count = 0;
        if (!entry.Online) count = 0;
        else if (entry.HasRank)
        {
            if (rank > 0 && rank <= RewardRanks && t != null)
            {
                if (Mode == FfaMode) count = t.PvpFfaRewardCounts[rank - 1] + t.PvpFfaAdditionRewardRate * entry.Kill;
                else if (Mode == OnePunchMode) count = t.PvpOnePunchRewardCounts[rank - 1];
            }
        }
        else if (t != null)
        {
            if (Mode == FfaMode) count = t.PvpFfaRewardCounts[RewardRanks - 1];
            else if (Mode == OnePunchMode) count = t.PvpOnePunchRewardCounts[RewardRanks - 1];
        }
        return new Dictionary<string, object>
        {
            ["rank"] = rank,
            ["charName"] = ShownName(entry.Name),
            ["rankText"] = entry.HasRank && entry.Online ? rank.ToString() : "-",
            ["score"] = entry.Score,
            ["kill"] = entry.Kill,
            ["death"] = entry.Death,
            ["damage"] = (double)(long)entry.Damage,
            ["isOffline"] = !entry.Online,
            ["isMe"] = own == entry.CharacterId,
            ["job"] = FieldPcSubJob(entry.CharacterId) ?? 0,
            ["rewardIcon"] = RewardIcon() ?? "",
            ["rewardCount"] = count,
        };
    }
}
