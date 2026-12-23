using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// What CSceneStateGame::OnSmartPush (scenestategame.cpp:7335) does with a SmartPush packet that is not a plain notice:
/// a positional one (id, value) goes to CSmartPushManager::FUN_140dd86a0 (smartpushmanager.cpp:133), which hands the value
/// to the push with that id (CSmartPush::vfunc_4, smartpush.cpp:309); mode 1 is CUIService::ShowLackMeratAsk
/// (uiservice.cpp:1110). Also the outbound answer of CSmartPush::vfunc_5 (smartpush.cpp:322).
/// </summary>
public sealed class SmartPushNotices
{
    readonly SmartPushTable table;
    readonly Func<string, string> common;
    readonly Func<int, ushort, string> effectName;

    /// <summary>ShowSystemNotice(text, 1, 1).</summary>
    public Action<string> SystemNotice;
    /// <summary>The message box queue's show (FUN_140d73c60).</summary>
    public Action<MessageBoxData> ShowBox;
    /// <summary>CFeatureManager::IsFeatureEnabled(0xc2).</summary>
    public Func<bool> ChargeFeature = () => false;
    /// <summary>The yes answer of the lack-merat box (FUN_141add940): with feature 0xc2 off FUN_140d73cd0 runs, with it on the
    /// platform charge page opens (vfunc_45 of FUN_140d86260). Argument: the feature's state. STILL-OPEN: neither is drawn
    /// here (the charge page is a web page).</summary>
    public Action<bool> ChargeRequested;
    /// <summary>SendOp SmartPush: id, the push's m_n1c, 0, accept.</summary>
    public Action<int, int, bool> SendAnswer;

    public SmartPushNotices(SmartPushTable table, Func<string, string> commonByKey, Func<int, ushort, string> additionalEffectName,
        Dictionary<int, int> sharedGatherCounts = null)
    {
        this.table = table ?? SmartPushTable.Empty;
        common = commonByKey;
        effectName = additionalEffectName;
        GatherCounts = sharedGatherCounts ?? new();
    }

    /// <summary>The push classes CSmartPushManager::CreatePushes finds by "CSmartPush{content}" (smartpushmanager.cpp:79), the
    /// types registered in smartpush.cpp. Any other content has no class: no push.</summary>
    internal enum PushClass { None, Base, AutoFishing, Toggle, AutoInteraction }

    // CreatePushes builds the push through CreateClassObject("CSmartPush" + content); smartpush.cpp:251-263 registers only 13
    // names (Breeding(Buff), Farming(Buff), Fishing, Gathering(Buff), Mining(Buff), PlayInstrument, SafeRiding, SafeWaterRiding,
    // SafeWaterRidingToggle, each under the "Auto" prefix where the class has one). The abstract bases AutoInteractObject,
    // AutoFunctionCubeObject and their BuffItem forms have no registrar, so a row with those contents makes no push.
    internal static PushClass ClassOf(string content) => content switch
    {
        "AutoPlayInstrument" or "SafeRiding" or "SafeWaterRiding" => PushClass.Base,      // vfunc_4 is CSmartPush's (:309)
        "AutoFishing" => PushClass.AutoFishing,                                          // :492
        "SafeWaterRidingToggle" => PushClass.Toggle,                                     // :1089, empty
        "AutoGathering" or "AutoMining" or "AutoBreeding" or "AutoFarming"
            or "AutoGatheringBuff" or "AutoMiningBuff" or "AutoBreedingBuff" or "AutoFarmingBuff" => PushClass.AutoInteraction,   // :1096
        _ => PushClass.None,
    };

    /// <summary>The mastery recipe id of the nearby object for the row's m_nActionValue (the mastery kind: 3 mining,
    /// 4 gathering, 5 breeding, 6 farming; CSmartPushAutoInteraction::vfunc_14); null leaves AutoInteraction pushes silent.</summary>
    public Func<int, int> RecipeOf;
    /// <summary>CStringTable::FUN_141811980(0x2f, recipe): the recipe's name.</summary>
    public Func<int, string> RecipeName;
    /// <summary>ShowSystemNotice(text, 3, 1) (smartpush.cpp:1101): the mastery result info line.</summary>
    public Action<string> MasteryNotice;
    /// <summary>Raised after CSmartPushAutoInteraction::vfunc_4 (smartpush.cpp:1104-1105) adds to GatherCounts.</summary>
    public Action<int, int> GatherAdded;
    /// <summary>CSmartPushAutoFishing::vfunc_4's tail (smartpush.cpp:493-498), given the push's id: SendFishingMode9 when fishing is
    /// active and no bite is pending, then the etc option m_n2c saved. The manager owns the push (its package index), so it sets this
    /// (<see cref="SmartPushManager.OnAutoFishingResult"/>).</summary>
    public Action<int> AutoFishingResult;

    /// <summary>g_143ab3150: the gather count per recipe id, which AutoInteraction results add to.</summary>
    public Dictionary<int, int> GatherCounts { get; }

    /// <summary>FUN_140dd86a0 (smartpushmanager.cpp:133) then the push's vfunc_4. The push exists only when the content has a class
    /// (CreatePushes), and the class decides: the base (:309) says an additionalEffect row's effect, at level 1, is active
    /// ("s_smartpush_active" with its name); the toggle shows nothing; AutoInteraction (:1096) says
    /// s_mastery_autointeraction_result with the value and the recipe's name and adds the value to the recipe's gather count;
    /// AutoFishing runs the base notice, then <see cref="AutoFishingResult"/> with the push's id.</summary>
    public void OnPositional(int id, int value)
    {
        var d = table.Get(id);
        if (d == null) return;
        switch (ClassOf(d.Content))
        {
            case PushClass.Base: BaseResult(d); break;
            case PushClass.AutoFishing: BaseResult(d); AutoFishingResult?.Invoke(id); break;
            case PushClass.AutoInteraction:
                if (RecipeOf == null) break;
                int recipe = RecipeOf(d.ActionValue);
                if (recipe <= 0) break;
                MasteryNotice?.Invoke(ClientFormat.Format(common("s_mastery_autointeraction_result"), value, RecipeName?.Invoke(recipe) ?? ""));
                if (value > 0)
                {
                    GatherCounts.TryGetValue(recipe, out int used);
                    GatherCounts[recipe] = used + value;
                    GatherAdded?.Invoke(recipe, value);
                }
                break;
        }
    }

    void BaseResult(SmartPushTable.Data d)
    {
        if (d.ActionType != SmartPushTable.ActionAdditionalEffect) return;
        string name = effectName?.Invoke(d.ActionValue, 1) ?? "";
        SystemNotice?.Invoke(ClientFormat.Format(common("s_smartpush_active"), name));
    }

    /// <summary>ShowLackMeratAsk: a type 1 box with s_err_lack_merat_ask; the yes answer (0) asks for the charge page and
    /// the box closes only when the feature is on (FUN_141add940 returns false with it off, keeping the box). With
    /// <see cref="MeratMarketClosing"/> on the global client has nothing to sell: a plain box with s_cannot_charge_merat.</summary>
    public MessageBoxData ShowLackMeratAsk()
    {
        if (MeratMarketClosing?.Invoke() != true) return ShowChargeAsk();
        var box = MessageBoxQueue.Create(0, common("s_cannot_charge_merat"), null, "");
        ShowBox?.Invoke(box);
        return box;
    }

    /// <summary><see cref="UiModel.MeratMarketClosing"/>.</summary>
    public Func<bool> MeratMarketClosing;

    /// <summary>The ask itself. The long term attendance dialog builds its own (SendEventRewardMode26, uilongtermattendgiftdialog.cpp:390)
    /// and does not test the feature, in the global client neither.</summary>
    public MessageBoxData ShowChargeAsk() => ChargeAsk("s_err_lack_merat_ask");

    /// <summary>CUIService::ShowLackMesoMarketTokenAsk: the same type 1 box with s_err_lack_meso_makret_token_ask; its yes
    /// callback (FUN_141add9b0) is the same as the merat ask's (FUN_141add940).</summary>
    public MessageBoxData ShowLackMesoMarketTokenAsk() => ChargeAsk("s_err_lack_meso_makret_token_ask");

    MessageBoxData ChargeAsk(string key)
    {
        var box = MessageBoxQueue.CreateWithCallback(common(key), 1, (result, _) =>
        {
            if (result != 0) return true;
            bool on = ChargeFeature?.Invoke() ?? false;
            ChargeRequested?.Invoke(on);
            return on;
        });
        ShowBox?.Invoke(box);
        return box;
    }

    /// <summary>CSmartPush::vfunc_5: the packet answering a push (id, n1c, 0, accept).</summary>
    public void Answer(int id, int n1c, bool accept) => SendAnswer?.Invoke(id, n1c, accept);
}
