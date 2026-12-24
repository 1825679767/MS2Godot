using System;
using System.Collections.Generic;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>What the push classes ask the field (smartpush.cpp vfunc_2, vfunc_3, vfunc_6 of each class). A null answer
/// function leaves that question at "no": the push is not wanted or no extra action runs.</summary>
public sealed class SmartPushField
{
    /// <summary>WorldService::GetLocalPlayer() != 0.</summary>
    public Func<bool> HasPlayer = () => false;
    /// <summary>MyPC::IsRiding().</summary>
    public Func<bool> IsRiding = () => false;
    /// <summary>GetRidee()->GetData()->m_basic.m_nType (1 and 2 are not wanted by the riding pushes).</summary>
    public Func<int> RideeType = () => 0;
    /// <summary>The player's buff list HasEnabledWithEventBuffType(type).</summary>
    public Func<int, bool> EventBuff = _ => false;
    /// <summary>CAdventureLevelTableHelper::IsReached(player level).</summary>
    public Func<bool> AdventureReached = () => false;
    /// <summary>CFieldData::IsSurvivalField of the player's field: the global client offers no riding push there (smartpush.cpp:916).
    /// The Korean client has no such test and leaves this unset.</summary>
    public Func<bool> SurvivalField = () => false;
    /// <summary>FUN_140954150 != 0, the gate of the auto fishing push.</summary>
    public Func<bool> FishingAllowed = () => false;
    /// <summary>CFishingManager::FUN_140cdbb90 (fishingmanager.cpp:1025): m_nBiteEnd == 0, no bite is pending.</summary>
    public Func<bool> FishingBiteNone = () => false;
    /// <summary>CFishingManager::SendFishingMode9 (@0x140cdb1e0, fishingmanager.cpp:857): the Fishing packet's mode 9 with the float's cell.</summary>
    public Action SendFishingMode9;
    /// <summary>GetEtc()->m_n2c = value, then CGameOption::SaveCharacterSettings (smartpush.cpp:497-498).</summary>
    public Action<int> SaveAutoFishingMoneyType;
    /// <summary>The instrument manager for AutoPlayInstrument::vfunc_6 (:1830): 0 not wanted, 1 wanted, 2 wanted and the
    /// ensemble can be played (the player is in state 0x2f, performing, and not a remote performer).</summary>
    public Func<int> Instrument = () => 0;
    /// <summary>Direct override for AutoInteraction vfunc_6; when 0, falls back to nearby gathering / function cube probes.</summary>
    public Func<string, int> Interaction = _ => 0;
    /// <summary>IsFirstUseRedMerat(kind): the description with the red merat text.</summary>
    public Func<int, bool> FirstUseRedMerat = _ => false;
    /// <summary>CGameRule GetAutoFishingSale / GetAutoPlayInstrumentSale: the sale in hundredths of a percent, 0 = none.</summary>
    public Func<string, uint> Sale = _ => 0;

    // ---- Auto-interaction detection & confirm (smartpush.cpp:1119-1455) ----

    /// <summary>CSmartPushAutoInteractObject::FUN_140dd3dd0 (:1233): nearby interactable gathering object's recipe id
    /// for mastery kind (actionValue), or 0 when none is in range.</summary>
    public Func<int, int> FindNearbyGatheringRecipe;
    /// <summary>CSmartPushAutoFunctionCubeObject::FUN_140dd4230 (:1261): nearby home function cube's recipe id for
    /// mastery kind (actionValue) when not in cube mode and inside own home, or 0.</summary>
    public Func<int, int> FindNearbyFunctionCubeRecipe;
    /// <summary>CStringTable::FUN_141811980(0x2f, recipeId): recipe name for the confirm box.</summary>
    public Func<int, string> RecipeName;
    /// <summary>CalcGatheringObjectgMaxCount(recipe): max daily gather count for <paramref name="recipeId"/>.</summary>
    public Func<int, int> RecipeMaxGatherCount;
    /// <summary>Inventory item count by (itemId, tag) (GetItemCountByTag / FUN_140a5f180, :1144-1147).</summary>
    public Func<uint, string, int> CountInventoryItem;
    /// <summary>Item name for lack-item / buff-use notices (CStringTable::FUN_141811980(1, itemId)).</summary>
    public Func<uint, string> ItemName;
    /// <summary>CSmartPushAutoInteraction::FUN_140dd3a70 (:1176): starts StateAutoInteraction (or RideOffActionAutoInteraction
    /// when riding) with (pushId, count, recipeId).</summary>
    public Action<int, int, int> StartAutoInteraction;
    /// <summary>FindBestBuffItemId(ability) (:1401, :1443): best inventory buff item id for the mastery ability, or 0.</summary>
    public Func<int, int> FindBestBuffItemId;
    /// <summary>Uses the confirmed buff item id (FUN_140a635f0, :1411, :1450).</summary>
    public Action<int> UseBuffItem;

    // ---- Auto-fishing & auto-play-instrument renewal (vfunc_2) & confirm (vfunc_3) ----

    /// <summary>CGameRule::GetAutoFishingName (defaults to "AutoFishing").</summary>
    public Func<string> AutoFishingPackageName = () => "AutoFishing";
    /// <summary>CGameRule::GetAutoPlayInstrumentName (defaults to "AutoPlayInstrument").</summary>
    public Func<string> AutoInstrumentPackageName = () => "AutoPlayInstrument";
    /// <summary>CFishingManager::GetAutoCount / SetAutoCount.</summary>
    public Func<int> GetAutoFishingCount = () => 0;
    public Action<int> SetAutoFishingCount;
    public Func<uint> ExtendAutoFishMaxCount = () => 10;
    /// <summary>CInstrumentManager auto-play remaining count (GetVolume / SetVolume in smartpush.cpp:658,664).</summary>
    public Func<uint> GetAutoInstrumentCount = () => 0;
    public Action<uint> SetAutoInstrumentCount;
    public Func<uint> ExtendAutoInstrumentMaxCount = () => 10;
    /// <summary>The confirmed package's index (from 0) into the character's etc options, before the price check (smartpush.cpp:595, :848).</summary>
    public Action<int> SaveAutoFishingPackage;
    public Action<int> SaveAutoInstrumentPackage;
    /// <summary>UISystemShopDialog (0x4f07) open state &amp; transitions for CSmartPushAutoPlayInstrument::vfunc_2 (:685-702).</summary>
    public Func<bool> IsSystemShopOpen = () => false;
    public Action OpenSystemShopMode5;
    public Action CloseSystemShop;
    /// <summary>UIPlayInstrumentDialog::GetAutoPlay (:698).</summary>
    public Func<bool> PlayInstrumentAutoPlay = () => false;
    /// <summary>CanPayPackagePrice (:530, :812): whether the player can pay merat (with optional red merat first) or meso.</summary>
    public Func<long, bool, bool> CanPayMerat;
    public Func<long, bool> CanPayMeso;
    /// <summary>CUIService::FUN_141add1f0 (lack merat ask) / FUN_140d73bc0(0x34) (lack meso notice).</summary>
    public Action ShowLackMerat;
    public Action ShowLackMeso;
    /// <summary>ShowSystemNotice(text, 1, 1) and ShowMessageBox(text, 0, 0, "").</summary>
    public Action<string> ShowSystemNotice;
    public Action<string> ShowSimpleBox;
    /// <summary>CReservedWordTable::ReplaceObjectAndValueWords (@0x1416fb300, smartpush.cpp:1129, :1389, :1431).</summary>
    public Func<string, string> ReplaceObjectAndValueWords;
    /// <summary>FormatCommon(stringId, args): formats common string by numeric id (0x97c/0x97d/0x97f, 0xc66, 0xc68).</summary>
    public Func<int, object[], string> FormatCommon;
    /// <summary>CStringTable::FUN_141812290(buffId, level, "tooltipDescription") used by CMsgBoxData::SetBuff (@0x141a02880).</summary>
    public Func<int, int, string> BuffTooltipDesc;
    /// <summary>Creates the required CItem and its display name + rarity color function for CSmartPushAutoInteraction::vfunc_3 SetItemEntry (:1158-1167).</summary>
    public Func<uint, int, (Items.Item Item, string Name, Func<int, uint> TextColor)?> CreateRequireItem;
}

/// <summary>
/// CSmartPushManager (smartpushmanager.cpp) with the CSmartPush objects it keeps: one push per table row whose content has a
/// class (CreatePushes, :79), polled every 100 ms against the field (UpdatePushes @0x140dd8440) to add and remove the strip's
/// buttons and run each push's vfunc_2 auto-renewal (:120), and answered through each class's vfunc_3 click handler.
/// </summary>
public sealed class SmartPushManager
{
    public sealed class Push
    {
        public int Id;
        public int N1c;
        public int State;
        public bool WasActive;
        public SmartPushTable.Data Data;
        internal SmartPushNotices.PushClass Class;
    }

    readonly SmartPushTable table;
    readonly Func<string, string> common;
    readonly SmartPushNotices notices;
    readonly SmartPushField field;
    readonly Push[] pushes;
    readonly Dictionary<int, Push> byId = new();
    readonly SmartPushView view = new();
    uint lastTick;

    /// <summary>The strip: AddPush is false and RemovePush is false while it has no entity (uismartpush.cpp:122).</summary>
    public ISmartPushStrip Strip;
    /// <summary>The GameOption status DisplayHideSmartPush (m_bSuppress): every push is then unwanted.</summary>
    public Func<bool> Suppressed = () => false;

    public SmartPushManager(SmartPushTable table, SmartPushNotices notices, Func<string, string> commonByKey, SmartPushField field)
    {
        this.table = table ?? SmartPushTable.Empty;
        this.notices = notices;
        common = commonByKey;
        this.field = field ?? new SmartPushField();
        var list = new List<Push>();
        foreach (var d in this.table.All)
        {
            var c = SmartPushNotices.ClassOf(d.Content);
            if (c == SmartPushNotices.PushClass.None) continue;                    // CreatePushes: no class, no push
            var p = new Push { Id = d.Id, Data = d, Class = c };
            list.Add(p);
            byId[d.Id] = p;
        }
        list.Sort((a, b) => a.Id.CompareTo(b.Id));       // the client walks a hash map; the order is not kept
        pushes = list.ToArray();
        if (notices != null) notices.AutoFishingResult = OnAutoFishingResult;
    }

    /// <summary>CSmartPushAutoFishing::vfunc_4 after the base notice (@0x140dd03e0, smartpush.cpp:493-498): with fishing active and no
    /// bite pending the float's cell goes out (SendFishingMode9); then the push's package money type (FUN_140dd06b0: GetPackage of
    /// the auto fishing name at m_n1c, 2 merat or 0 meso) is saved to the etc option, whatever the fishing state.</summary>
    public void OnAutoFishingResult(int id)
    {
        var p = Get(id);
        if (p == null || p.Class != SmartPushNotices.PushClass.AutoFishing) return;
        if (field.FishingAllowed() && field.FishingBiteNone()) field.SendFishingMode9?.Invoke();
        field.SaveAutoFishingMoneyType?.Invoke(PackageCurrencyKind(table.GetPackage(field.AutoFishingPackageName(), p.N1c)));
    }

    public int Count => pushes.Length;
    public Push Get(int id) => byId.TryGetValue(id, out var p) ? p : null;

    /// <summary>Updates m_n1c (selected package index) for the push matching <paramref name="content"/>.</summary>
    public void SelectPackage(string content, int packageIndex)
    {
        for (int i = 0; i < pushes.Length; i++)
            if (string.Equals(pushes[i].Data.Content, content, StringComparison.Ordinal))
                pushes[i].N1c = packageIndex;
    }

    /// <summary>CSmartPush::vfunc_6 of the push's class.</summary>
    public int Wanted(Push p)
    {
        var f = field;
        switch (p.Data.Content)
        {
            case "SafeRiding":
                if (!RidesWater(f)) return 0;
                return f.EventBuff(2) ? 2 : 1;                                       // :2140
            case "SafeWaterRiding":
                if (!RidesWater(f) || f.AdventureReached()) return 0;                // :2600
                return f.EventBuff(3) ? 2 : 1;
            case "SafeWaterRidingToggle":
                if (!RidesWater(f) || !f.AdventureReached()) return 0;               // :2b30
                return f.EventBuff(3) ? 2 : 1;
            case "AutoFishing":
                if (!f.HasPlayer() || !f.FishingAllowed()) return 0;
                return f.EventBuff(1) ? 2 : 1;
            case "AutoPlayInstrument":
                return f.HasPlayer() ? f.Instrument() : 0;                           // :1830
        }
        if (p.Class == SmartPushNotices.PushClass.AutoInteraction && f.HasPlayer())
        {
            int direct = f.Interaction(p.Data.Content);
            if (direct != 0) return direct;
            return ResolveAutoInteractionRecipe(p) != 0 ? 1 : 0;                     // :1206, :1261
        }
        return 0;
    }

    int ResolveAutoInteractionRecipe(Push p)
    {
        string c = p.Data.Content;
        if (c is "AutoGathering" or "AutoMining" or "AutoGatheringBuff" or "AutoMiningBuff")
            return field.FindNearbyGatheringRecipe?.Invoke(p.Data.ActionValue) ?? 0;
        if (c is "AutoBreeding" or "AutoFarming" or "AutoBreedingBuff" or "AutoFarmingBuff")
            return field.FindNearbyFunctionCubeRecipe?.Invoke(p.Data.ActionValue) ?? 0;
        return 0;
    }

    static bool IsBuffItemContent(string content) =>
        content is "AutoGatheringBuff" or "AutoMiningBuff" or "AutoBreedingBuff" or "AutoFarmingBuff";

    /// <summary>m_nAbility per buff-item subclass (smartpush.h:242-266): Gathering 0x47, Mining 0x43, Breeding 0x44, Farming 0x48.</summary>
    public static int BuffAbilityOf(string content) => content switch
    {
        "AutoGatheringBuff" => 0x47,
        "AutoMiningBuff" => 0x43,
        "AutoBreedingBuff" => 0x44,
        "AutoFarmingBuff" => 0x48,
        _ => 0,
    };

    /// <summary>The player rides, on a ridee whose type is neither 1 nor 2, and not on a survival field (the shared head of the
    /// riding pushes' vfunc_6).</summary>
    static bool RidesWater(SmartPushField f)
    {
        if (f.SurvivalField() || !f.HasPlayer() || !f.IsRiding()) return false;
        int t = f.RideeType();
        return t != 1 && t != 2;
    }

    /// <summary>
    /// UpdatePushes (@0x140dd8440, smartpushmanager.cpp:90-122): without the strip's entity nothing happens; at most once
    /// per 100 ms each push is compared with what the field wants, a change removes or adds its button (failed add keeps
    /// the old state), then push->vfunc_2() runs auto-renewal (:120). Allocates 0 bytes when idle.
    /// </summary>
    public void Update(uint nowMs)
    {
        if (Strip == null || !Strip.Ready) return;
        if (nowMs - lastTick < 100) return;
        lastTick = nowMs;
        bool hide = Suppressed();
        for (int i = 0; i < pushes.Length; i++)
        {
            var p = pushes[i];
            int wanted = hide ? 0 : Wanted(p);
            if (p.State != wanted)
            {
                if (wanted == 0) { Strip.RemovePush(p.Id); p.State = 0; }
                else
                {
                    int old = p.State;
                    p.State = wanted;
                    if (!AddToStrip(p)) p.State = old;
                }
            }
            TickRenewal(p);                                                          // smartpushmanager.cpp:120
        }
    }

    /// <summary>CSmartPush::vfunc_2 auto-renewal for AutoFishing (:413) and AutoPlayInstrument (:647).</summary>
    void TickRenewal(Push p)
    {
        string c = p.Data.Content;
        if (c == "AutoFishing") TickAutoFishingRenewal(p);
        else if (c == "AutoPlayInstrument") TickAutoInstrumentRenewal(p);
    }

    /// <summary>CSmartPushAutoFishing::vfunc_2 (@0x140dcf960, smartpush.cpp:413-454).</summary>
    void TickAutoFishingRenewal(Push p)
    {
        if (!field.HasPlayer() || !field.FishingAllowed()) return;
        bool hasBuff = field.EventBuff(1);
        if (p.WasActive && !hasBuff)
        {
            int count = field.GetAutoFishingCount();
            if (count > 0)
            {
                string pkgName = field.AutoFishingPackageName();
                var pkg = table.GetPackage(pkgName, p.N1c);
                if (pkg == null)
                {
                    field.SetAutoFishingCount?.Invoke(0);
                    field.ShowSimpleBox?.Invoke(common("s_msg_autofishing_extend_merat_warn"));
                    return;
                }
                if (CanPayPackage(pkg, p.Id, field.Sale("AutoFishing")))
                {
                    field.SetAutoFishingCount?.Invoke(count - 1);
                    notices.Answer(p.Id, p.N1c, true);
                    string dur = table.GetPackageDurationText(pkgName, p.N1c, field.FormatCommon);
                    field.ShowSystemNotice?.Invoke(ClientFormat.Format(common("s_msg_autofishing_extend_complete"), dur));
                }
                else
                {
                    field.SetAutoFishingCount?.Invoke(0);
                    NotifyCannotPay(pkg);
                }
            }
        }
        p.WasActive = hasBuff;
    }

    /// <summary>CSmartPushAutoPlayInstrument::vfunc_2 (@0x140dd0d50, smartpush.cpp:647-706).</summary>
    void TickAutoInstrumentRenewal(Push p)
    {
        if (!field.HasPlayer()) return;
        int instState = field.Instrument();
        if (instState == 0) return;
        bool ensembleOn = instState == 2;
        if (p.WasActive && !ensembleOn)
        {
            uint count = field.GetAutoInstrumentCount();
            if (count > 0)
            {
                string pkgName = field.AutoInstrumentPackageName();
                var pkg = table.GetPackage(pkgName, p.N1c);
                if (pkg != null && CanPayPackage(pkg, p.Id, field.Sale("AutoPlayInstrument")))
                {
                    field.SetAutoInstrumentCount?.Invoke(count - 1);
                    notices.Answer(p.Id, p.N1c, true);
                    string dur = table.GetPackageDurationText(pkgName, p.N1c, field.FormatCommon);
                    field.ShowSystemNotice?.Invoke(ClientFormat.Format(common("s_msg_auto_play_instrument_extend_complete"), dur));
                }
                else
                {
                    if (PackageCurrencyKind(pkg) == 2)
                    {
                        field.SetAutoInstrumentCount?.Invoke(0);
                        field.ShowLackMerat?.Invoke();
                    }
                    else
                    {
                        field.ShowLackMeso?.Invoke();
                    }
                }
            }
        }
        else if (!p.WasActive && !ensembleOn)
        {
            if (field.GetAutoInstrumentCount() == 0 && field.IsSystemShopOpen())
            {
                field.CloseSystemShop?.Invoke();
                field.ShowSystemNotice?.Invoke(common("s_msg_auto_play_instrument_end"));
            }
        }
        else if (p.WasActive && ensembleOn)
        {
            if (field.PlayInstrumentAutoPlay() && !field.IsSystemShopOpen())
                field.OpenSystemShopMode5?.Invoke();
        }
        p.WasActive = ensembleOn;
    }

    /// <summary>FUN_140dd06b0 / FUN_140dd1aa0 (:798): 2 for merat (or missing), 0 for meso.</summary>
    static int PackageCurrencyKind(SmartPushTable.PricePackage pkg) =>
        pkg == null ? 2 : pkg.Merat != 0 ? 2 : pkg.Meso != 0 ? 0 : 2;

    /// <summary>
    /// CSmartPushAutoFishing::CanPayPackagePrice (@0x140dd07b0, smartpush.cpp:559-584) /
    /// CSmartPushAutoPlayInstrument::CanPayPackagePrice (@0x140dd1ba0, :812-837) merat check via
    /// CClientPlatformBase::vfunc_41 (ms2clientplatformbase.cpp:328, red merat when Feature.RedMerat is on)
    /// and vfunc_40 (:316, CurrencyWallet.Merat). Fails closed when there is no local player.
    /// </summary>
    public static bool CanPayMeratBalance(PlayerState player, bool hasPlayer, bool redMeratFeature, long price, bool firstUseRedMerat)
    {
        if (!hasPlayer || player == null) return false;
        if (firstUseRedMerat && redMeratFeature && player.RedMerat >= price) return true;
        return Shop.CurrencyWallet.Merat(player) >= price;
    }

    /// <summary>Meso balance check (DAT_143ab2898 >= nPrice, smartpush.cpp:581, :834); fails closed without a local player.</summary>
    public static bool CanPayMesoBalance(PlayerState player, bool hasPlayer, long price) =>
        hasPlayer && player != null && player.Mesos >= price;

    /// <summary>CanPayPackagePrice (smartpush.cpp:559, :812): applies sale rate (price -= price * sale / 10000); fails closed when wallet probe is null.</summary>
    bool CanPayPackage(SmartPushTable.PricePackage pkg, int pushId, uint sale)
    {
        if (pkg == null) return false;
        if (pkg.Merat != 0)
        {
            long price = pkg.Merat;
            if (sale != 0) price -= (price * (long)sale) / 10000;
            return field.CanPayMerat?.Invoke(price, field.FirstUseRedMerat(pushId)) ?? false;
        }
        if (pkg.Meso != 0)
        {
            long price = pkg.Meso;
            if (sale != 0) price -= (price * (long)sale) / 10000;
            return field.CanPayMeso?.Invoke(price) ?? false;
        }
        return true;
    }

    void NotifyCannotPay(SmartPushTable.PricePackage pkg)
    {
        if (PackageCurrencyKind(pkg) == 2) field.ShowLackMerat?.Invoke();
        else field.ShowLackMeso?.Invoke();
    }

    /// <summary>CSmartPushManager::FUN_140dd87d0 (@0x140dd87d0, smartpushmanager.cpp:151): without the strip's entity nothing happens;
    /// else every push the field wants (vfunc_6 != 0) is added to the strip again, so a button's text and sale popup follow a change
    /// of the auto fishing or auto instrument sale. A push's state is not touched. The Suppressed() skip is ours, not the client's (the
    /// client re-adds without it): it matches the normal add path, so a refresh shows no buttons while the strip is hidden.</summary>
    public void RefreshStrip()
    {
        if (Strip == null || !Strip.Ready) return;
        bool hide = Suppressed();
        foreach (var p in pushes)
            if (!hide && Wanted(p) != 0) AddToStrip(p);
    }

    bool AddToStrip(Push p)
    {
        var v = view;
        v.Id = p.Id;
        v.Text = Text(p);
        v.Icon = p.Data.ImgPath;
        v.IsToggle = p.Data.Content == "SafeWaterRidingToggle";                      // vfunc_11
        v.Active = p.State == 2;
        v.IsSmallActiveIcon = p.Data.Content == "SafeRiding" && field.AdventureReached();   // :2470
        v.ActiveMovie = p.Data.Content is "AutoFishing" or "AutoPlayInstrument" ? "UISmartPush_autofish" : p.Data.ImgPath;
        v.EventPopup = EventPopup(p);
        return Strip.AddPush(v);
    }

    /// <summary>vfunc_7: the button's text by content and active state.</summary>
    string Text(Push p)
    {
        bool on = p.State == 2;
        string key = p.Data.Content switch
        {
            "AutoFishing" => on ? "s_smartpush_autofishing_active" : "s_smartpush_autofishing",
            "AutoPlayInstrument" => on ? "s_msg_auto_play_instrument_active" : "s_msg_auto_play_instrument",
            "SafeRiding" => on ? "s_smartpush_saferiding_active" : "s_smartpush_saferiding",
            "SafeWaterRiding" or "SafeWaterRidingToggle" => on ? "s_smartpush_saferiding_water_active" : "s_smartpush_saferiding_water",
            _ when p.Class == SmartPushNotices.PushClass.AutoInteraction => "s_mastery_" + p.Data.Content.ToLowerInvariant() + "_button",
            _ => null,
        };
        return key == null ? "" : common(key) ?? "";
    }

    /// <summary>vfunc_10 of the fishing and instrument pushes: the sale popup with the sale in percent, "" without one.</summary>
    string EventPopup(Push p)
    {
        if (p.Data.Content is not ("AutoFishing" or "AutoPlayInstrument")) return "";
        uint sale = field.Sale(p.Data.Content);
        return sale == 0 ? "" : ClientFormat.Format(common("s_smartpush_autoaction_sale_popup"), sale / 100);
    }

    /// <summary>vfunc_9: the confirmation text of the riding pushes (the red merat form when it is the first use).</summary>
    string Description(Push p)
    {
        switch (p.Data.Content)
        {
            case "SafeRiding":
                return ClientFormat.Format(common(field.FirstUseRedMerat(2) ? "s_smartpush_saferiding_rbmerat_desc" : "s_smartpush_saferiding_desc"), (long)p.Data.RequireMerat);
            case "SafeWaterRiding":
                return ClientFormat.Format(common(field.FirstUseRedMerat(3) ? "s_smartpush_saferiding_water_rbmerat_desc" : "s_smartpush_saferiding_water_desc"), (long)p.Data.RequireMerat);
        }
        return "";
    }

    /// <summary>
    /// OnPushClicked (smartpushmanager.cpp:125) dispatching to each push class's vfunc_3:
    /// - Toggle: immediate Answer(false) (:2a80).
    /// - AutoFishing (:457) / AutoPlayInstrument (:709) when packages exist: type 0x24 package confirm box.
    /// - AutoInteraction buff items (:1375, :1417) when buff probe wired: type 1 buff item confirm box.
    /// - AutoInteraction gather/farm (:1119) when nearby probe wired: type 0x26 count confirm box.
    /// - Base (:285): free pushes answer immediately; priced pushes show type 0x20 yes/no box.
    /// </summary>
    public void OnPushClicked(int id)
    {
        var p = Get(id);
        if (p == null) return;
        if (p.Class == SmartPushNotices.PushClass.Toggle) { notices.Answer(p.Id, p.N1c, false); return; }

        if (p.Data.Content == "AutoFishing")
        {
            if (table.GetPackageCount(field.AutoFishingPackageName()) == 0) return;
            string buffExtra = field.FormatCommon?.Invoke(0xc66, new object[] { field.ExtendAutoFishMaxCount() })
                ?? ClientFormat.Format(common("s_msg_autofishing_extend_desc"), field.ExtendAutoFishMaxCount());
            ShowAutoActionConfirm(p, field.AutoFishingPackageName(), "s_auto_action_fishing",
                field.FormatCommon?.Invoke(0xc68, Array.Empty<object>()) ?? common("s_system_autofishing_extend"),
                buffExtra, field.FirstUseRedMerat(1), field.Sale("AutoFishing"),
                (pkgIdx, extendChecked) =>
                {
                    p.N1c = pkgIdx;
                    field.SaveAutoFishingPackage?.Invoke(pkgIdx);
                    var pkg = table.GetPackage(field.AutoFishingPackageName(), pkgIdx);
                    if (!CanPayPackage(pkg, p.Id, field.Sale("AutoFishing")))
                    {
                        field.SetAutoFishingCount?.Invoke(0);
                        NotifyCannotPay(pkg);
                        return;
                    }
                    notices.Answer(p.Id, p.N1c, false);
                    field.SetAutoFishingCount?.Invoke(extendChecked ? (int)field.ExtendAutoFishMaxCount() : 0);
                });
            return;
        }
        if (p.Data.Content == "AutoPlayInstrument")
        {
            if (table.GetPackageCount(field.AutoInstrumentPackageName()) == 0) return;
            string buffExtra = ClientFormat.Format(common("s_msg_auto_play_instrument_extend_desc"), field.ExtendAutoInstrumentMaxCount());
            ShowAutoActionConfirm(p, field.AutoInstrumentPackageName(), "s_auto_action_play_instrument",
                common("s_system_auto_play_instrument_extend"),
                buffExtra, field.FirstUseRedMerat(4), field.Sale("AutoPlayInstrument"),
                (pkgIdx, extendChecked) =>
                {
                    p.N1c = pkgIdx;
                    field.SaveAutoInstrumentPackage?.Invoke(pkgIdx);
                    var pkg = table.GetPackage(field.AutoInstrumentPackageName(), pkgIdx);
                    if (!CanPayPackage(pkg, p.Id, field.Sale("AutoPlayInstrument")))
                    {
                        field.SetAutoInstrumentCount?.Invoke(0);
                        NotifyCannotPay(pkg);
                        return;
                    }
                    notices.Answer(p.Id, p.N1c, false);
                    field.SetAutoInstrumentCount?.Invoke(extendChecked ? field.ExtendAutoInstrumentMaxCount() : 0);
                });
            return;
        }
        if (p.Class == SmartPushNotices.PushClass.AutoInteraction)
        {
            if (IsBuffItemContent(p.Data.Content))
            {
                if (field.FindBestBuffItemId != null) ShowBuffItemConfirm(p);
            }
            else if (field.FindNearbyGatheringRecipe != null || field.FindNearbyFunctionCubeRecipe != null)
            {
                ShowAutoInteractionConfirm(p);
            }
            return;
        }

        if (p.Data.RequireMerat == 0) { notices.Answer(p.Id, p.N1c, false); return; }
        var box = MessageBoxQueue.CreateWithCallback(Description(p), 0x20, (result, _) =>
        {
            if (result == 0) notices.Answer(p.Id, p.N1c, false);                       // FUN_140dcf800
            return true;
        });
        box.SetButtonPreset(1);                                                       // :296 yes / no
        box.SetBuff(p.Data.ActionValue, 1, field.BuffTooltipDesc?.Invoke(p.Data.ActionValue, 1) ?? "", ""); // :298
        box.EnterAllowed = false;                                                     // :301 FUN_141a024a0(0)
        notices.ShowBox?.Invoke(box);
    }

    void ShowAutoActionConfirm(Push p, string packageName, string actionNameKey, string checkboxText,
        string buffExtra, bool firstUseRedMerat, uint saleRate, Action<int, bool> onConfirm)
    {
        var pkgs = table.GetPackages(packageName);
        var box = MessageBoxQueue.CreateWithCallback("", 0x24, (result, b) =>
        {
            if (result != 0) return true;
            // CSmartPushAutoFishing::FUN_140dd0a00 (smartpush.cpp:591-594) and
            // CSmartPushAutoPlayInstrument::FUN_140dd1df0 (:844-847): ClickedTag is "<bool>,<1-based index>".
            var parts = (b?.ClickedTag ?? "").Split(',');
            bool extend = parts.Length > 0 && string.Equals(parts[0].Trim(), "true", StringComparison.OrdinalIgnoreCase);
            int idx = parts.Length > 1 ? MessageBoxData.WToI(parts[1]) - 1 : -1;
            if (idx < 0 || idx >= pkgs.Count) return true;
            onConfirm(idx, extend);
            return true;
        });
        box.SetButtonPreset(1);
        box.SetBuff(p.Data.ActionValue, 1, field.BuffTooltipDesc?.Invoke(p.Data.ActionValue, 1) ?? "", buffExtra); // :469, :721
        box.EnterAllowed = false;
        box.SetCheckbox0(checkboxText ?? "", false);
        for (int i = 0; i < pkgs.Count; i++)
        {
            box.Values[$"autoActionMinute{i}"] = pkgs[i].DurationMinutes;
            box.Values[$"autoActionMerat{i}"] = pkgs[i].Merat;
            box.Values[$"autoActionMeso{i}"] = pkgs[i].Meso;
        }
        box.Values["firstUseRedMerat"] = firstUseRedMerat;
        box.Values["actionName"] = common(actionNameKey);
        box.Values["saleRate"] = saleRate;
        box.Values["packageCount"] = pkgs.Count;
        notices.ShowBox?.Invoke(box);
    }

    /// <summary>CSmartPushAutoInteraction::vfunc_3 (@0x140dd2fc0, smartpush.cpp:1119-1201).</summary>
    void ShowAutoInteractionConfirm(Push p)
    {
        int recipeId = ResolveAutoInteractionRecipe(p);
        if (recipeId == 0) return;
        int maxCount = field.RecipeMaxGatherCount?.Invoke(recipeId) ?? 0;
        notices.GatherCounts.TryGetValue(recipeId, out int used);
        int avail = Math.Max(0, maxCount - used);
        if (avail == 0)
        {
            field.ShowSystemNotice?.Invoke(common("s_mastery_autointeraction_none_available_count"));
            return;
        }
        int have = field.CountInventoryItem?.Invoke(p.Data.RequireItemId, p.Data.RequireItemTag) ?? 0;
        if (have == 0)
        {
            string itemName = field.ItemName?.Invoke(p.Data.RequireItemId) ?? "";
            field.ShowSystemNotice?.Invoke(ClientFormat.Format(common("s_mastery_autointeraction_lack_item"), itemName));
            return;
        }
        int useCount = Math.Min(have, avail);
        string lower = p.Data.Content.ToLowerInvariant();
        string recipeName = field.RecipeName?.Invoke(recipeId) ?? "";
        string msg = ClientFormat.Format(common($"s_mastery_{lower}_msgbox_msg"), recipeName);
        // smartpush.cpp:1128-1129: ReplaceObjectAndValueWords on buffDesc before box setup
        string buffDesc = ReplaceWords(ClientFormat.Format(common($"s_mastery_{lower}_msgbox_buff"), p.Data.RequireItemId, recipeId));
        var box = MessageBoxQueue.CreateWithCallback(msg, 0x26, (result, b) =>
        {
            if (result != 0) return true;
            // smartpush.cpp:1185: FUN_140dd3a70 re-evaluates vfunc_14() on OK so a player who walked away does not cast on a stale node
            int currentRecipe = ResolveAutoInteractionRecipe(p);
            if (currentRecipe == 0) return true;
            string raw = (b?.ClickedTag ?? "").Replace(",", "");
            int count = int.TryParse(raw, out int parsed) && parsed > 0 ? Math.Min(parsed, useCount) : useCount;
            field.StartAutoInteraction?.Invoke(p.Id, count, currentRecipe);
            return true;
        });
        box.SetButtonPreset(1);
        box.EnterAllowed = false;
        box.Values["buffIcon"] = p.Data.ImgPath;
        box.Values["buffDesc"] = buffDesc;
        // smartpush.cpp:1158-1167: CItem + SetItemEntry(item, name, 1, requireCount, useCount, -1, 1)
        if (field.CreateRequireItem?.Invoke(p.Data.RequireItemId, (int)p.Data.RequireItemCount) is { Item: not null } req)
            box.SetItemEntry(req.Item, req.Name, 1, (int)p.Data.RequireItemCount, useCount, -1, 1, req.TextColor);
        notices.ShowBox?.Invoke(box);
    }

    /// <summary>CSmartPushAutoInteractObjectBuffItem / CSmartPushAutoFunctionCubeObjectBuffItem::vfunc_3 (:1375, :1417).</summary>
    void ShowBuffItemConfirm(Push p)
    {
        string lower = p.Data.Content.ToLowerInvariant();
        int itemId = field.FindBestBuffItemId(BuffAbilityOf(p.Data.Content));
        if (itemId == 0)
        {
            string btn = common($"s_mastery_{lower}_button");
            field.ShowSimpleBox?.Invoke(ClientFormat.Format(common("s_mastery_autointeraction_lack_buff_item"), btn));
            return;
        }
        string itemName = field.ItemName?.Invoke((uint)itemId) ?? "";
        // smartpush.cpp:1388-1389, :1430-1431: ReplaceObjectAndValueWords before CreateMessageBox
        string msg = ReplaceWords(ClientFormat.Format(common("s_mastery_autointeraction_buff_use"), itemName));
        var box = MessageBoxQueue.CreateWithCallback(msg, 1, (result, _) =>
        {
            // FUN_140dd4b70 / FUN_140dd4ff0 (:1407, :1448): the yes searches the bag again and uses what it finds then
            if (result == 0 && field.FindBestBuffItemId(BuffAbilityOf(p.Data.Content)) is var now and not 0) field.UseBuffItem?.Invoke(now);
            return true;
        });
        notices.ShowBox?.Invoke(box);
    }

    /// <summary>The bag category FindBestBuffItemId searches.</summary>
    public const int BuffItemCategory = 10;

    /// <summary>FindBestBuffItemId (@0x140dd5340, smartpush.cpp:1507): of the category 10 items, the id of the one whose skill gives
    /// an effect with the special ability for the longest time; the first of equals, 0 for none. An effect without a duration never counts.</summary>
    public static int BestBuffItemId(IEnumerable<Ms2.Ui.Items.Item> items, Ms2.Ui.Skills.SkillDataTable skills, Ms2.Ui.Skills.AdditionalTable effects, int ability)
    {
        uint best = 0;
        int itemId = 0;
        foreach (var item in items)
        {
            if (item?.Data is not { SkillId: not 0 } data) continue;
            if (skills.GetSkillLevelData((uint)data.SkillId, data.SkillLevel) is not { } level) continue;
            foreach (var (id, lv) in level.Additional)
            {
                if (effects.GetLevel(id, lv) is not { SpecialAbilities: { } has } effect) continue;
                if (!has.ContainsKey(ability) || best >= effect.DurationTick) continue;
                itemId = item.ItemId;
                best = effect.DurationTick;
                break;
            }
        }
        return itemId;
    }

    string ReplaceWords(string text) => field.ReplaceObjectAndValueWords != null ? field.ReplaceObjectAndValueWords(text) : text;

    /// <summary>ResetPushStates: every push forgets that its button is shown (UISmartPush::vfunc_3), so the next update adds
    /// the wanted ones again.</summary>
    public void ResetPushStates()
    {
        for (int i = 0; i < pushes.Length; i++) pushes[i].State = 0;
    }
}
