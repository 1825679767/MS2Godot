using Ms2.Avm2;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>One player row of the hide and seek result list (UIHideAndSeekResultDialog::FUN_140c1f120, uihideandseekresultdialog.cpp:
/// 130-142): the team (HideAndSeek::Info::FUN_14050a6a0), the sub job, the name, the kills, whether the player was caught (the
/// "death" member) and the exp.</summary>
public readonly record struct HideAndSeekResultRow(int Team, int Job, string Name, int Kills, bool Caught, long Exp, bool IsMe);

/// <summary>
/// UIHideAndSeekResultDialog (client/ms2/uihideandseekresultdialog.cpp, UI id 0x4f92, type name "HideAndSeekResultDialog", movie
/// uihideandseekresultdialog): the result window of the hide and seek game, opened by HideAndSeek mode 8 for the own PC
/// (CSceneStateGame::OnHideAndSeek, scenestategame.cpp:5349-5365: SetResult, then OpenDialog). setData(round, the own row, the
/// rows) fills the lists; the own row carries the winner reward as a bound item icon and its text. The ctor sets the tween.
/// </summary>
public sealed class HideAndSeekResultDialogController : UiController
{
    public override string Movie => "uihideandseekresultdialog";
    public override string TypeName => Name;
    public const string Name = "HideAndSeekResultDialog";
    public const int UiId = 0x4f92;
    /// <summary>The result sound (s_strResultSound, :25) and the reward icon's type (FUN_140c1f300: CreateItemInfoSlot(key, item, 0,
    /// 0x411, 0)).</summary>
    public const string ResultSound = "System_HideNSeek_Result_01";
    public const int IconType = 0x411;
    /// <summary>The reward line's common string key (:93).</summary>
    public const string RewardKey = "s_hideandseek_winner_reward";

    protected override string EntityMethod => "setData";
    protected override bool TweenEnabled => true;

    /// <summary>The field's PCs with a hide and seek record, in the player map's order (FUN_140c1eb20's loop).</summary>
    public Func<IReadOnlyList<HideAndSeekResultRow>> Rows = () => Array.Empty<HideAndSeekResultRow>();
    /// <summary>PlaySystemSound(name, "").</summary>
    public Action<string> Sound = _ => { };

    /// <summary>SetResult's four values (0 from the ctor and after the close).</summary>
    public int Round { get; private set; }
    public int ItemId { get; private set; }
    public int Unused { get; private set; }
    public int Count { get; private set; }
    /// <summary>The reward icon's bind id of the last fill, "" without one; the slots made (m_boundIcons).</summary>
    public string RewardBinding { get; private set; } = "";
    /// <summary>The reward line the last fill gave the own row, "" without one.</summary>
    public string RewardText { get; private set; } = "";
    /// <summary>The rows the last fill sent, for checks.</summary>
    public IReadOnlyList<HideAndSeekResultRow> Shown { get; private set; } = Array.Empty<HideAndSeekResultRow>();

    readonly HashSet<string> boundIcons = new();

    /// <summary>SetResult @0x140c1eac0.</summary>
    public void SetResult(int round, int itemId, int unused, int count)
    {
        Round = round;
        ItemId = itemId;
        Unused = unused;
        Count = count;
    }

    /// <summary>vfunc_67 @0x140c1e890: the result back to zero, the bound icons released, then UIDialog's.</summary>
    public override void Close()
    {
        Round = ItemId = Unused = Count = 0;
        ReleaseBoundIcons();
        base.Close();
    }

    /// <summary>ReleaseBoundIcons @0x140c1f590: DestroyItemInfoSlot of every bound id.</summary>
    void ReleaseBoundIcons()
    {
        foreach (var b in boundIcons) Model?.UnregisterItemSlot(b);
        boundIcons.Clear();
    }

    /// <summary>OnLoadComplete @0x140c1e900: UIDialog's, the lists, then the result sound.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        Fill();
        Sound(ResultSound);
    }

    /// <summary>vfunc_43 @0x140c1ea10: UIDialog's, then the entity's call (1, 0, 0x96), the align of the other result windows.</summary>
    public override void Layout(double stageW, double stageH)
    {
        base.Layout(stageW, stageH);
        if (Host?.Entity != null) Host.Align(Host.Entity, 1, 0, 0x96);
    }

    /// <summary>vfunc_28 @0x140c1e970: UIDialog's, then "OnClose" closes (vfunc_67).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (base.OnCallback(name, args)) return true;
        if (!string.Equals(name, "OnClose", StringComparison.OrdinalIgnoreCase)) return false;
        Close();
        return true;
    }

    /// <summary>Streamer mode switched: the rows again.</summary>
    public override void OnStreamerModeChanged()
    {
        if (IsClosed || Host?.Entity == null) return;
        for (int i = 0; i < drawn.Count; i++) Host.Set(drawn[i], "charName", ShownName(Shown[i].Name, Shown[i].IsMe));
        foreach (string name in new[] { "m_winnerList", "m_loserList" })
        {
            if (Host.Child(name) is not { } list) continue;
            Host.Invoke(Host.Get(list, "dataProvider"), "invalidate");
            Host.Invoke(list, "validateNow");
        }
    }

    /// <summary>The rows the movie holds, in the order of <see cref="Shown"/>: its setData adds to its lists, so a drawn row is changed in place.</summary>
    readonly List<object> drawn = new();

    /// <summary>FUN_140c1eb20 @0x140c1eb20: with the movie, one row per PC of the field with a record (a team of 0 skipped); the own
    /// row also gets the winner reward; then setData(round, own row, rows).</summary>
    void Fill()
    {
        if (Host?.Entity == null) return;
        var mine = new List<(string, object)>();
        var rows = new List<object>();
        var shown = new List<HideAndSeekResultRow>();
        foreach (var r in Rows())
        {
            if (r.Team == 0) continue;
            if (r.IsMe) Reward(mine);
            rows.Add(Host.Obj(("team", r.Team), ("job", r.Job), ("charName", ShownName(r.Name, r.IsMe)), ("kill", (uint)r.Kills),
                ("death", r.Caught ? 1 : 0), ("exp", r.Exp), ("isMe", r.IsMe)));
            shown.Add(r);
        }
        Shown = shown;
        drawn.Clear();
        drawn.AddRange(rows);
        Host.Invoke(Host.Entity, "setData", Round, Host.Obj(mine.ToArray()), rows);
    }

    /// <summary>FUN_140c1eec0 @0x140c1eec0: with the reward item in the table and a count of 1 or more, the own row's "binding" and
    /// "text" (common s_hideandseek_winner_reward with the item name and the count).</summary>
    void Reward(List<(string, object)> mine)
    {
        RewardBinding = "";
        RewardText = "";
        if (Model?.Tables is not { } tables || Item.CreatePlain(tables.Items, ItemId, 1) == null) return;
        if ((uint)Count < 1u) return;
        string bind = BindReward();
        string text = ClientFormat.Format(tables.Common(RewardKey) ?? "", tables.ItemName(ItemId), Count);
        RewardBinding = bind;
        RewardText = text;
        mine.Add(("binding", bind));
        mine.Add(("text", text));
    }

    /// <summary>FUN_140c1f300 @0x140c1f300: the slot "HideAndSeekResultDialog_&lt;id&gt;", made once with the count (SetCountClamped);
    /// "" for an item that is not made.</summary>
    string BindReward()
    {
        string key = TypeName + "_" + ItemId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (boundIcons.Contains(key)) return key;
        if (Model == null || Item.CreatePlain(Model.Tables.Items, ItemId, 1) is not { } item) return "";
        item.SetCountClamped(Count);
        Model.ItemSlots[key] = new ItemInfoSlot(key, item, 0, IconType, 0);
        boundIcons.Add(key);
        return key;
    }
}
