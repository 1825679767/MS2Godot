namespace Ms2.Ui.Hud;

/// <summary>
/// UIDungeonPopupRewardDialog (UI id 0x4f85, uidungeonpopuprewarddialog.cpp, movie uidungeonpopuprewarddialog, GetTypeName
/// "DungeonPopupRewardDialog"): the detail popup of the finder's weekly reward component (UIDungeonControlCenter::OnPopupDetail
/// toggles it). It shows the united weekly reward panel (<see cref="DungeonUnitedReward"/> on "m_unitedReward") and refreshes it when
/// the RoomDungeon packet's command 0x17 (the united reward reset) arrives, with a system chat line of kind 0x14.
/// </summary>
public sealed class DungeonPopupRewardController : UiController
{
    public const int UiId = 0x4f85;
    /// <summary>The chat line kind of FUN_1412751b0(s_dungeonSearch_success_united_reward_reset, 0x14).</summary>
    public const int ResetChatKind = 0x14;

    public override string Movie => "uidungeonpopuprewarddialog";
    protected override string EntityMethod => "alignment";
    public override string TypeName => "DungeonPopupRewardDialog";
    protected override bool TweenEnabled => true;                     // the ctor's SetTweenEnabled(1)

    readonly DungeonRewardEnv env;
    DungeonUnitedReward reward;

    public DungeonPopupRewardController(DungeonRewardEnv env) { this.env = env; }

    /// <summary>m_reward: the panel (null until the load and after the close, vfunc_26).</summary>
    public DungeonUnitedReward Reward => reward;

    /// <summary>
    /// OnLoadComplete (@0x140c0edb0): UIDialog's, the drag bar and BindCloseButton("m_closeButton"), the 0x1a handler, then the panel
    /// on "m_unitedReward" (the client throws SwfLoadError without it) and its Refresh.
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        BindDragBar();   // BindDragBar("m_dragBar")
        BindCloseButton("m_closeButton");
        reward = new DungeonUnitedReward(Host, Model, env);
        if (!reward.Init(Host.Child("m_unitedReward")))
        {
            Host.RT.NoteMissing("dungeon popup reward: m_unitedReward");
            return;
        }
        reward.Refresh();
    }

    void BindCloseButton(string name)
    {
        if (Host.Child(name) is not { } b) { Host.RT.NoteMissing("dungeon popup reward: " + name); return; }
        Func<object[], object> f = _ => { Close(); return null; };
        Host.Invoke(b, "addEventListener", "buttonClick", f, false, 0, false);
    }

    /// <summary>vfunc_26 (@0x140c0f140): UIDialog's close, the 0x1a handler dropped, m_reward cleared.</summary>
    public override void Close()
    {
        reward = null;
        base.Close();
    }

    /// <summary>The 0x1a handler (@0x140c0f210): the command 0x17 refreshes the panel, then the success line goes to the chat.</summary>
    public void OnRewardPacket(int command)
    {
        if (command != 0x17 || reward == null) return;
        reward.Refresh();
        env.ChatLine(Model.Tables.Common("s_dungeonSearch_success_united_reward_reset") ?? "", ResetChatKind);
    }
}
