using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>
/// The enchant npc choice UIEnchantSelectDialog (uienchantselectdialog.cpp, swf "EnchantSelectDialog", UI 0x4e91), which the
/// inventory's enchant button toggles (OnClickItemEnchant, uiinventorydialog.cpp:1293). Two buttons share one click handler
/// (OnTypeButtonClick @0x140e29860): m_type1Button the lottery enchant (npc 0xa7dabc, mode "lottery"), m_type2Button the exp
/// enchant (npc 0xa7dabe, mode "expMode"). The click refuses in the forced-talk battle state (vfunc_65 == 1) with
/// s_error_talk_battle_state_force_talk; otherwise it begins the npc's EnchantMasterScriptID talk without the npc
/// (BeginTalkWithoutNpc(script, npc, 2, 0)), opens "ItemEnchantDialog" in the mode (FUN_141b1eb90) and closes.
/// m_recommendType2 is shown by feature 0xfc.
/// The web guide button is UIDialog::BindWebGuideButton's (<see cref="UiController.BindWebGuideButton"/>): no WebGuide row names
/// "EnchantSelectDialog" on the KMS or GMS2 data, so it is hidden.
/// <para>STILL-OPEN: the "dialog_open" / "dialog_close" logs (CBigDataLogSystem::SendLog "enchant") are not sent.</para>
/// </summary>
public sealed class EnchantSelectDialogController : UiController
{
    public override string Movie => "uienchantselectdialog";
    protected override string EntityMethod => "alignment";
    public override string TypeName => "EnchantSelectDialog";   // GetTypeName (@0x140e29310)
    /// <summary>The ctor (@0x140e291e0, uienchantselectdialog.cpp:57) has no SetTweenEnabled: the dialog opens and closes
    /// without the movie's tween.</summary>
    protected override bool TweenEnabled => false;

    public const int UiId = 0x4e91;
    /// <summary>The lottery and exp enchant npcs (OnTypeButtonClick) and their ItemEnchantDialog modes.</summary>
    public const int LotteryNpc = 0xa7dabc, ExpNpc = 0xa7dabe;
    public const string LotteryMode = "lottery", ExpMode = "expMode";
    /// <summary>CFeatureManager feature 0xfc: the recommend marker on the exp button.</summary>
    public const int RecommendFeature = 0xfc;
    public const string EnchantDialog = "ItemEnchantDialog";

    /// <summary>PCBase::vfunc_65 == 1: the forced-talk battle state.</summary>
    public Func<bool> TalkRefused = () => false;
    /// <summary>FUN_140856820(npc, EnchantMasterScriptID) then BeginTalkWithoutNpc: false when the npc has no such script.</summary>
    public Func<int, bool> BeginTalk = _ => false;
    /// <summary>UITalkManager FUN_141b1eb90(dialog, mode): the talk's open-dialog action.</summary>
    public Action<string, string> OpenTalkDialog;
    /// <summary>ShowSystemNotice(text, 1, 1).</summary>
    public event Action<string> NoticeText;

    /// <summary>The window drawn without its movie, null when the movie is the window.</summary>
    public IEnchantSelectWindow Native { get; set; }

    public override AsObject FindEntity() => Native != null ? Native.Open(Host) : base.FindEntity();

    public override bool CoversStage => Native is { CoversStage: true };

    protected override bool AlignEntity(double stageW, double stageH)
    {
        if (!CoversStage) return base.AlignEntity(stageW, stageH);
        SetPositionInt(0, 0);
        return true;
    }

    /// <summary>Feature 0xfc: the exp enchant carries the recommend marker.</summary>
    public bool Recommends => Model?.IsFeatureEnabled(RecommendFeature) == true;

    /// <summary>The recommend marker's visibility as set on load.</summary>
    public bool RecommendShown { get; private set; }

    /// <summary>OnLoadComplete (@0x140e29410): UIDialog's, the close button, both type buttons' click handlers (1 and 2), and
    /// m_recommendType2's visibility from feature 0xfc.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Native != null) { RecommendShown = Recommends; return; }
        if (Host.Child("m_close") is { } close) Click(close, Close);   // BindCloseButton: vfunc_70 -> vfunc_67
        BindWebGuideButton("m_webGuideButton");                        // FUN_1419260d0(name, 0)
        if (Host.Child("m_type1Button") is { } t1) Click(t1, () => OnTypeButtonClick(1));
        if (Host.Child("m_type2Button") is { } t2) Click(t2, () => OnTypeButtonClick(2));
        if (Host.Child("m_recommendType2") is { } rec)
        {
            RecommendShown = Recommends;
            Host.SetVisible(rec, RecommendShown);                                                    // vfunc_4
        }
    }

    void Click(object button, Action a)
    {
        Func<object[], object> f = _ => { a(); return null; };
        Host.Invoke(button, "addEventListener", "buttonClick", f, false, 0, false);   // ASButton::AddClickHandler
    }

    /// <summary>OnTypeButtonClick (@0x140e29860): button 1 the lottery npc, 2 the exp npc, any other none. In the battle state the
    /// notice shows and the window stays; otherwise the npc's talk begins (with a script), its dialog opens in the mode, and the
    /// window closes either way.</summary>
    public void OnTypeButtonClick(int button)
    {
        (int npc, string mode) = button switch { 1 => (LotteryNpc, LotteryMode), 2 => (ExpNpc, ExpMode), _ => (0, "") };
        if (CloseAsked) return;     // the second click of a double click: its talk has begun
        if (TalkRefused())
        {
            NoticeText?.Invoke(Model?.Tables.Common("s_error_talk_battle_state_force_talk") ?? "");
            return;
        }
        if (npc > 0 && BeginTalk(npc)) OpenTalkDialog?.Invoke(EnchantDialog, mode);
        Close();
    }
}
