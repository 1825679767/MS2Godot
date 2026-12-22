using Ms2.Ui.Skills;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIPvPRankingDialog (client/ms2/uipvprankingdialog.cpp, UI id 0x4e9a, type name "PvPRankingDialog", movie uipvprankingdialog):
/// the field PvP's top three and the own row. Pvp 0x67 (PvpTimer::OnMessage, unit_141017950_pvprankinglist.cpp:143-165)
/// opens it when closed and refreshes it, and so does 0x6a without the open. The ctor (@0x141342f10) sets flag 1 only: not
/// closable, no tween. The movie's result button asks for the result dialog (OnShowResult).
/// </summary>
public sealed class PvPRankingDialogController : UiController
{
    public PvPRankingDialogController(PvpRankingList ranking) => Ranking = ranking;

    public override string Movie => "uipvprankingdialog";
    /// <summary>PvPRankingDialog's own method (scaleform.ms2.controls.dialog.PVP.PvPRankingDialog).</summary>
    protected override string EntityMethod => "updateMember";
    public override string TypeName => Name;                 // GetTypeName (@0x141342fc0)
    public const string Name = "PvPRankingDialog";
    public const int UiId = 0x4e9a;                          // vfunc_48 (@0x141343840)
    /// <summary>The ranking's top rows (1 to 3, the movie's RANK_MAX).</summary>
    public const int TopRanks = 3;

    /// <summary>The ctor's SetFlag(1, 1).</summary>
    public override bool NotClosable => true;
    /// <summary>The ctor has no SetTweenEnabled.</summary>
    protected override bool TweenEnabled => false;
    /// <summary>vfunc_52 (@0x141343850) returns 1: the drag bar sits in m_context.</summary>
    protected override bool HasDragBar => true;

    public PvpRankingList Ranking { get; }

    /// <summary>The local PC's character id (PCBase::FUN_141656a80), null without a local PC.</summary>
    public Func<long?> OwnCharacterId = () => null;
    /// <summary>WorldService::FUN_141bd1530 then GetSubJob: the sub job of the field's PC with this character id, null when none is in
    /// the field.</summary>
    public Func<long, int?> FieldPcSubJob = _ => null;
    /// <summary>OnShowResult (vfunc_28 :186): CUIService::OpenDialog(0x4e9b) when IsDialogClosed(0x4e9b).</summary>
    public Action ShowResult = () => { };

    /// <summary>The rows the last refresh gave updateMember and updateMe (the movie keeps no readable copy).</summary>
    public IReadOnlyList<IDictionary<string, object>> MemberRows => memberRows;
    public IDictionary<string, object> MeRow { get; private set; }
    readonly List<IDictionary<string, object>> memberRows = new();

    /// <summary>OnLoadComplete (@0x141343060): UIDialog's, then the refresh.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        Refresh();
    }

    /// <summary>vfunc_43 (@0x141343620): UIDialog's, then align (5, 0, 100) unless placed from the settings file (m_78).</summary>
    public override void Layout(double stageW, double stageH)
    {
        base.Layout(stageW, stageH);
        if (Host?.Entity != null && !PlacedFromFile) Host.Align(Host.Entity, 5, 0, 100);
    }

    /// <summary>vfunc_28 (@0x141343530): OnShowResult opens the result dialog when it is closed; OnClose closes (vfunc_67).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (string.Equals(name, "OnShowResult", StringComparison.OrdinalIgnoreCase)) { ShowResult(); return true; }
        if (string.Equals(name, "OnClose", StringComparison.OrdinalIgnoreCase)) { Close(); return true; }
        return false;
    }

    /// <summary>The movie's rank clips in m_context, rank 1 to 3.</summary>
    static readonly string[] RankClips = { "m_firstRank", "m_secondRank", "m_thirdRank" };

    /// <summary>Streamer mode switched: the rows again.</summary>
    public override void OnStreamerModeChanged()
    {
        if (!IsClosed && Host?.Entity != null) Refresh();
    }

    /// <summary>
    /// FUN_1413432b0 (@0x1413432b0): needs the movie and a local PC. Ranks 1 to 3 that have a row go to updateMember; then the own
    /// rank (FUN_1413437e0, 0 when unranked) with its row goes to updateMe. Deviation: the client leaves a rank clip with no row (and
    /// the own clip of an unranked PC) on the movie's default name and score; here those clips are hidden and shown again once a
    /// row comes.
    /// </summary>
    public void Refresh()
    {
        memberRows.Clear();
        MeRow = null;
        if (Host?.Entity == null || OwnCharacterId() is not long own) return;
        var context = Host.Child("m_context");
        for (int rank = 1; rank <= TopRanks; rank++)
        {
            var row = Row(rank, Ranking.At(rank));
            Host.SetVisible(Host.Child(RankClips[rank - 1], context), row != null);
            if (row == null) continue;
            memberRows.Add(row);
            Host.Invoke(Host.Entity, "updateMember", Host.Obj(Pairs(row)));
        }
        int mine = Ranking.RankOf(own);
        MeRow = Row(mine, Ranking.At(mine));
        Host.SetVisible(Host.Child("m_myRank", context), MeRow != null);
        if (MeRow != null) Host.Invoke(Host.Entity, "updateMe", Host.Obj(Pairs(MeRow)));
    }

    /// <summary>FUN_1413430f0 (@0x1413430f0): rank, rankText ("-" unless HasRank; the online flag is not read), charName, score,
    /// and job only when the character's PC is in the field. False without a row.</summary>
    Dictionary<string, object> Row(int rank, PvpRankingList.Row entry)
    {
        if (entry == null) return null;
        var row = new Dictionary<string, object>
        {
            ["rank"] = rank,
            ["rankText"] = entry.HasRank ? rank.ToString() : "-",
            ["charName"] = ShownName(entry.Name),
            ["score"] = entry.Score,
        };
        if (FieldPcSubJob(entry.CharacterId) is int job) row["job"] = job;
        return row;
    }

    internal static (string, object)[] Pairs(IDictionary<string, object> row)
    {
        var pairs = new (string, object)[row.Count];
        int i = 0;
        foreach (var kv in row) pairs[i++] = (kv.Key, kv.Value);
        return pairs;
    }
}
