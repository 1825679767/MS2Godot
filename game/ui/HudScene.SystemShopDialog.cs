using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;

namespace Ms2Godot.Ui;

/// <summary>
/// The auto-fishing / auto-play pane (UISystemShopDialog 0x4f07, <see cref="SystemShopController"/>). The fishing manager
/// opens it with mode 4 when a rod is cast (fishingmanager.cpp:1312) and closes it when the fishing ends (:1338); the
/// instrument manager opens it with mode 5 (instrumentmanager.cpp:997). The bait id and auto count live only on
/// <see cref="Ms2Godot.Net.LiveSession.Fishing"/> (one copy for this pane and the SmartPush auto-fishing buy); fishing
/// needs a live session, so offline both read 0.
/// </summary>
public partial class HudScene
{
    SystemShopController systemShop;
    MovieDialog systemShopMovie;
    uint instrumentAutoCount;

    bool SystemShopDialogOpen => systemShop != null && !systemShop.IsClosed;

    int GetFishingBaitId() => Ms2Godot.Net.LiveSession.Instance?.Fishing.BaitId ?? 0;
    void SetFishingBaitId(int id)
    {
        if (Ms2Godot.Net.LiveSession.Instance is { } live) live.Fishing.BaitId = id;
    }

    int GetFishingAutoCount() => Ms2Godot.Net.LiveSession.Instance?.Fishing.AutoCount ?? 0;
    void SetFishingAutoCount(int n)
    {
        if (Ms2Godot.Net.LiveSession.Instance is { } live) live.Fishing.AutoCount = n;
        if (SystemShopDialogOpen) systemShop.RefreshFishing();
    }

    Item FindInventoryBaitItem(int itemId)
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live == null || itemId == 0) return null;
        foreach (var e in live.Items.All)
            if (e.Id == itemId) return InventoryController.ToItem(e, hudModel.Tables.Items);
        return null;
    }

    bool CanUseFishingBaitItem(Item item)
    {
        if (item?.Data == null || !hudModel.HasLocalPlayer) return false;
        var live = Ms2Godot.Net.LiveSession.Instance;
        long now = live?.GameSession?.ServerTime ?? System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var d = item.Data;
        bool notExpired = ItemLevels.Usable(item, now);
        bool pcBang = (live?.Me.User?.PcBangGrade ?? 0) > 0;
        bool vip = (live?.Me.PremiumTime ?? 0) > now;
        bool married = (live?.Me.WeddingState ?? 0) != 0;
        bool levelOk = d.IsLevelAllowed(hudModel.Player.Level);
        bool jobOk = d.IsJobAllowed(hudModel.Player.JobGroup);
        return FishingState.CanUseBait(true, notExpired, d.PCBang, pcBang, d.Vip, vip, d.Wedding, married, levelOk, jobOk);
    }

    System.Func<int, ItemData> baitItemData;
    System.Func<int, int, int> baitFirstAdditional;
    System.Func<uint, bool> baitBuffOn;

    /// <summary>The first additional effect id of a skill's level (level 0 asks level 1), 0 without one: FUN_140cdbe80's lookup.</summary>
    int BaitFirstAdditionalId(int skillId, int skillLv)
    {
        var lv = hudModel.Tables.Skills.Skills.GetSkillLevelData((uint)skillId, (ushort)System.Math.Max(1, skillLv));
        return lv != null && lv.Additional.Count > 0 ? (int)lv.Additional[0].Id : 0;
    }

    /// <summary>
    /// CFishingManager::Update (fishingmanager.cpp:985-995) once the 1000 ms tick passes while fishing with auto on: the bait's
    /// buff on the own list (AdditionalCliList::FUN_140970020(nBuff, 0, 0, 1)) ends it with nothing else looked up
    /// (<see cref="FishingState.AutoBaitSkill"/>); else the bag's bait (FUN_140a5e2e0) that passes CanUseBait gives its skill to
    /// FUN_14092f4e0 (<see cref="UseSkillById"/>), the bag item use the client's bait goes through.
    /// </summary>
    void TryUseAutoFishingBait(int baitId)
    {
        if (Ms2Godot.Net.LiveSession.Instance == null || baitId == 0) return;
        baitItemData ??= hudModel.Tables.Items.Get;
        baitFirstAdditional ??= BaitFirstAdditionalId;
        baitBuffOn ??= id => ownBuffs != null && ownBuffs.Has(id, 0, 0, 1);
        int skill = FishingState.AutoBaitSkill(baitId, baitItemData, baitFirstAdditional, baitBuffOn);
        if (skill == 0) return;
        var item = FindInventoryBaitItem(baitId);
        if (item?.Data == null || !CanUseFishingBaitItem(item)) return;
        UseSkillById((uint)skill);
    }

    int AutoFishingSmartPushBuffId() => SmartPushBuffId("AutoFishing");

    /// <summary>The buff a smart push row gives (its action value), 0 without the row.</summary>
    int SmartPushBuffId(string content)
    {
        foreach (var row in hudModel.Tables.SmartPush.All)
            if (row.Content == content) return row.ActionValue;
        return 0;
    }

    /// <summary>Opens the pane in mode 4 (fishing) or 5 (instrument); an open pane only changes its mode and fills again.</summary>
    public void OpenSystemShopDialog(int mode)
    {
        if (SystemShopDialogOpen)
        {
            systemShop.Mode = mode;
            if (mode == 4) systemShop.RefreshFishing(); else systemShop.RefreshInstrument();
            return;
        }
        if (systemShopMovie != null) { systemShopMovie.Host.Unload(); systemShopMovie.QueueFree(); systemShopMovie = null; }
        var c = new SystemShopController
        {
            Mode = mode,
            ToggleShop = ToggleShopTab,   // uisystemshopdialog.cpp:257
            GetBaitId = GetFishingBaitId,
            SetBaitId = SetFishingBaitId,
            FindBaitItem = FindInventoryBaitItem,
            CanUseBait = CanUseFishingBaitItem,
            HasAutoFishingBuff = () => ownBuffs?.HasEnabledWithEventBuffType(1) == true,
            AutoFishingBuffId = AutoFishingSmartPushBuffId,
            GetAutoFishingCount = GetFishingAutoCount,
            SetAutoFishingCount = SetFishingAutoCount,
            AutoFishingPackages = () => MapPackages(hudModel.Tables.SmartPush.GetPackages(Ms2Godot.Net.LiveSession.Instance?.GameRuleSales.AutoFishingName ?? "AutoFishing")),
            AutoFishingSaleRate = () => Ms2Godot.Net.LiveSession.Instance?.GameRuleSales.AutoFishingSale ?? 0,
            SelectAutoFishingPackage = idx => smartPushManager?.SelectPackage("AutoFishing", idx),
            IsFirstUseRedMeratFishing = () => Ms2.Ui.Hud.SmartPushTable.IsFirstUseRedMerat(1, hudModel.IsFeatureEnabled(0x10c)),
            AutoInstrumentBuffId = () => SmartPushBuffId("AutoPlayInstrument"),
            AutoInstrumentPackages = () => MapPackages(hudModel.Tables.SmartPush.GetPackages(Ms2Godot.Net.LiveSession.Instance?.GameRuleSales.AutoPlayInstrumentName ?? "AutoPlayInstrument")),
            AutoInstrumentSaleRate = () => Ms2Godot.Net.LiveSession.Instance?.GameRuleSales.AutoPlayInstrumentSale ?? 0,
            SelectAutoInstrumentPackage = idx => smartPushManager?.SelectPackage("AutoPlayInstrument", idx),
            IsFirstUseRedMeratInstrument = () => Ms2.Ui.Hud.SmartPushTable.IsFirstUseRedMerat(4, hudModel.IsFeatureEnabled(0x10c)),
            GetAutoInstrumentCount = () => instrumentManager != null ? (uint)System.Math.Max(0, instrumentManager.AutoPlayVolume) : instrumentAutoCount,
            SetAutoInstrumentCount = n =>
            {
                instrumentAutoCount = n;
                if (instrumentManager != null) instrumentManager.SetAutoPlayVolume((int)n);
                else if (SystemShopDialogOpen) systemShop.RefreshInstrument();
            },
            CanPlayEnsemble = () => instrumentManager?.CanPlayEnsemble() ?? false,
        };
        c.Unloaded += () =>
        {
            systemShopMovie?.Host.Unload(); systemShopMovie?.QueueFree(); systemShopMovie = null;
        };
        systemShop = c;
        BindBoxAnswers();
        systemShopMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        uiRoot.AddChild(systemShopMovie);
    }

    /// <summary>Fishing ended (@0x140cdd030): the auto count is zeroed and an open pane closes.</summary>
    public void CloseSystemShopDialog()
    {
        SetFishingAutoCount(0);
        if (SystemShopDialogOpen) systemShop.Close();
    }

    static System.Collections.Generic.IReadOnlyList<SystemShopController.AutoActionPackage> MapPackages(
        System.Collections.Generic.IReadOnlyList<Ms2.Ui.Hud.SmartPushTable.PricePackage> rows)
    {
        if (rows == null || rows.Count == 0) return System.Array.Empty<SystemShopController.AutoActionPackage>();
        var list = new System.Collections.Generic.List<SystemShopController.AutoActionPackage>(rows.Count);
        for (int i = 0; i < rows.Count; i++)
            list.Add(new SystemShopController.AutoActionPackage(rows[i].DurationMinutes, rows[i].Merat, rows[i].Meso));
        return list;
    }
}
