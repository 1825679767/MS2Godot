using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIPvPRankDuelResultDialog (client/ms2/uipvprankduelresultdialog.cpp, UI id 0x4f05, type name "PvPRankDuelResultDialog", movie
/// uipvprankduelresultdialog): the rank duel's two sides with the winner, the score, the rating line and each side's profile
/// picture, and the own reward line. Pvp 0x12 (CPvpRankDuelComponent::OnMessage, pvprankduelcomponent.cpp:280-286) opens it when
/// closed and gives it the result; its close always sends Pvp 0x68.
/// </summary>
public sealed class PvPRankDuelResultDialogController : UiController
{
    public PvPRankDuelResultDialogController(GameTables tables) { Tables = tables; }

    public override string Movie => "uipvprankduelresultdialog";
    protected override bool TweenEnabled => true;   // UIPvPRankDuelResultDialog ctor: SetTweenEnabled(1) (uipvprankduelresultdialog.cpp:78)
    /// <summary>PvPRankDuelResultDialog's own method (scaleform.ms2.controls.dialog.PVP.PvPRankDuelResultDialog).</summary>
    protected override string EntityMethod => "setLeftData";
    public override string TypeName => Name;
    /// <summary>The ctor's SetFlag(1, 1) (uipvprankduelresultdialog.cpp:79): the Esc key and CloseAllDialogs pass it by (UIDialog::vfunc_13,
    /// uidialog.cpp:848; CUIService::IsDialogClosable, uiservice.cpp:1009).</summary>
    public override bool NotClosable => true;
    public const string Name = "PvPRankDuelResultDialog";
    public const int UiId = 0x4f05;
    /// <summary>The reward item (0x55d4a86) the reward line names and the icon shows.</summary>
    public const int RewardItem = 90000006;
    /// <summary>The rating line with a gain ("{min} {sec}" form), the loss part appended, and the reward line.</summary>
    public const int GainTextId = 0x3ff, LossTextId = 0x400, RewardTextId = 0x401;
    /// <summary>s_strGuildBattleReward: played when the reward item is not in the item table.</summary>
    public const string RewardSound = "guildBattle_Reward";

    /// <summary>The item and string tables.</summary>
    public GameTables Tables { get; }

    /// <summary>The local PC's character id (MyPC, PCBase::FUN_141656a80), null without a local PC.</summary>
    public Func<long?> OwnCharacterId = () => null;
    /// <summary>WorldService::FUN_141bd1530(id) then FUN_141028be0(id, PC::FUN_1416612e0, 1, ""): the profile picture path of the
    /// field's PC with this character id; null when no such PC is in the field.</summary>
    public Func<long, string> ProfileUrl = _ => null;
    /// <summary>The send of the close's Pvp 0x68.</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>PlaySystemSound(name, "").</summary>
    public Action<string> Sound = _ => { };

    /// <summary>m_result: the last result given (a zero winner before any).</summary>
    public PvpRankDuelResult Result { get; private set; }
    /// <summary>The reward line the last show sent to setRewardText, for checks.</summary>
    public string LastRewardText { get; private set; }
    /// <summary>The side rating lines the last show sent (left, right), for checks.</summary>
    public (string Left, string Right) LastRatingTexts { get; private set; }

    /// <summary>OnLoadComplete (@0x140f90950): UIDialog's, then the result when it has a winner.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Result is { WinnerId: not 0 }) Show(Result);
    }

    /// <summary>vfunc_43 (@0x140f90a60): UIDialog's, then align (0, 0, 0).</summary>
    public override void Layout(double stageW, double stageH)
    {
        base.Layout(stageW, stageH);
        if (Host?.Entity != null) Host.Align(Host.Entity, 0, 0, 0);
    }

    /// <summary>vfunc_28 (@0x140f909c0): OnClose closes (vfunc_67). The movie's button calls OnCloseDialog, which the base
    /// dialog callback closes.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (string.Equals(name, "OnClose", StringComparison.OrdinalIgnoreCase)) { Close(); return true; }
        return false;
    }

    /// <summary>vfunc_67 (@0x140f908f0): Pvp 0x68 is sent on every close, then UIDialog's close.</summary>
    public override void Close()
    {
        Send(new PvpRequest(0x68));
        base.Close();
    }

    /// <summary>FUN_140f90b10 (@0x140f90b10): the result is kept (m_result); with the movie it is shown.</summary>
    public void SetResult(PvpRankDuelResult result)
    {
        Result = result;
        if (Host?.Entity == null) return;
        Show(result);
    }

    /// <summary>Streamer mode switched: both sides' names again.</summary>
    public override void OnStreamerModeChanged()
    {
        if (IsClosed || Host?.Entity == null) return;
        if (Result is { } r) ShowSides(r);
    }

    /// <summary>
    /// FUN_140f91120 (@0x140f91120): needs a winner and a local PC. Each side gets setLeftData / setRightData(winner, me, score,
    /// name, rating line): a gain (seconds field above 0) is common 0x3ff of both numbers, otherwise the first number with, for a
    /// loss (below 0), common 0x400 of the second appended. Then each side's profile (SetPlayerProfile), the own side's reward in
    /// common 0x401 with the reward item's name (empty when 0) to setRewardText, and the item's icon to setRewardIcon; without the
    /// item guildBattle_Reward plays instead.
    /// </summary>
    void Show(PvpRankDuelResult r)
    {
        if (r.WinnerId == 0) return;
        if (OwnCharacterId() is not long me) return;
        var t = Tables;
        ShowSides(r);
        SetPlayerProfile(r.Left.CharacterId, true);
        SetPlayerProfile(r.Right.CharacterId, false);
        int reward = me == r.Left.CharacterId ? r.Left.Reward : me == r.Right.CharacterId ? r.Right.Reward : 0;
        string text = reward == 0 ? "" : ClientFormat.Format(t?.Common(RewardTextId) ?? "", t?.StringTableText(1, RewardItem) ?? "", reward);
        LastRewardText = text;
        Host.Invoke(Host.Entity, "setRewardText", text);
        if (t != null && Item.Create(t.Items, RewardItem, 1) is { } item)
        {
            Host.Invoke(Host.Entity, "setRewardIcon", item.IconPath ?? "");
            return;
        }
        Sound(RewardSound);
    }

    void ShowSides(PvpRankDuelResult r)
    {
        if (r.WinnerId == 0 || OwnCharacterId() is not long me) return;
        string left = RatingText(r.Left), right = RatingText(r.Right);
        Host.Invoke(Host.Entity, "setLeftData", r.Left.CharacterId == r.WinnerId, me == r.Left.CharacterId, r.Left.Score, ShownName(r.Left.Name), left);
        Host.Invoke(Host.Entity, "setRightData", r.Right.CharacterId == r.WinnerId, me == r.Right.CharacterId, r.Right.Score, ShownName(r.Right.Name), right);
        LastRatingTexts = (left, right);
    }

    string RatingText(PvpDuelSide s)
    {
        if (s.Seconds > 0) return ClientFormat.Format(Tables?.Common(GainTextId) ?? "", s.Minutes, s.Seconds);
        string text = s.Minutes.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (s.Seconds < 0) text += ClientFormat.Format(Tables?.Common(LossTextId) ?? "", s.Seconds);
        return text;
    }

    /// <summary>SetPlayerProfile (@0x140f90ec0): needs the movie, a character id and that PC in the field; its picture path goes to
    /// setLeftCharProfile (left) or setRightProfile (right).</summary>
    void SetPlayerProfile(long characterId, bool left)
    {
        if (Host?.Entity == null || characterId == 0) return;
        if (ProfileUrl(characterId) is not { } url) return;
        Host.Invoke(Host.Entity, left ? "setLeftCharProfile" : "setRightProfile", url);
    }
}
