using Godot;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2Godot.Ui;

/// <summary>
/// UIHighlightGameMenu (0x4f75, movie uihighlightgamemenu): the row of alarm buttons over the bottom bar (stat points, skill
/// points, a better item, unread mail, an enchant scroll target, a usable gemstone). The game scene opens it with the HUD
/// under feature 0xdd and it stays; its once-a-second tick (vfunc_72) runs each frame. The bottom centre align manager stacks
/// the recall notices over it.
/// </summary>
public partial class HudScene
{
    HighlightGameMenuController highlightMenu;
    MovieDialog highlightMenuMovie;
    Action unwatchHighlightMenu;
    readonly BottomCenterAlignManager bottomAlign = new();
    static readonly GemBitsByGameStart highlightGemBits = new();   // the dialog's gem and socket bits, kept across field scenes, new per game start

    void HighlightMenu(Control ui)
    {
        if (!hudModel.IsFeatureEnabled(HighlightGameMenuController.Feature)) return;
        if (highlightMenuMovie == null)
        {
            var live = Ms2Godot.Net.LiveSession.Instance;
            var t = hudModel.Tables;
            var bits = highlightGemBits.For(Ms2Godot.Flow.Session.GameStarts, out bool gameStart);
            Func<long> now = () => live?.GameSession?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var c = highlightMenu = new HighlightGameMenuController
            {
                Bits = bits,
                RegionNA = Ms2.Ui.LobbyFeatures.LocaleOf(assets.Packs) == "NA",
                UsingLevel = Ms2.Ui.FeatureElements.Constants(assets.Packs).Int(HighlightGameMenuController.UsingLevelConstant, 1),
                Level = () => hudModel.HasLocalPlayer && live?.Me?.User is { } u ? u.Level : null,
                HideMenu = () => GameOptions.Current?.StatusOption?.DisplayHideHighlightMenu ?? false,
                StatPointsLeft = () => live?.Me?.StatPoints.Remaining ?? 0,
                JobRank = () => live != null ? Ms2.Ui.Skills.JobTable.GetJobRank(EnsureSlotJobs().SubJob) : 0,
                SkillPointsLeft = rank => live?.Me?.User is { } u
                    ? live.SkillPoints.Remaining(rank, u.Level, EnsureSlotJobs().GetUsedPoint(rank), t.SkillPointLimitLevel1, t.SkillPointLimitLevel2) : 0,
                UsedSkillPoints = rank => live != null ? EnsureSlotJobs().GetUsedPoint(rank) : 0,
                MailBox = () => live?.Mails,
                Bag = () => live?.Inventory,
                WornGear = () => live?.Me?.Equips,
                SocketSystemSelectTab = SelectItemSocketSystemTab,           // UIItemSocketSystemDialog::SelectTab (FUN_140c24650)
                // asked only for a bag item made in the last 10 minutes; the worn lists alone, not the whole character record
                WornForCompare = item => live?.Me is { } me
                    ? WornEquipment.Of(new PcInfo { Equips = me.Equips, Outfit2 = me.Outfit2 }, t.Items)?.ForCompare(item, t.ItemModels, false) : null,
                ItemUseError = item => itemUse?.Error(item) ?? 11,
                JobGroup = () => hudModel.Player.JobGroup,
                ServerNow = now,
                NowMs = () => Time.GetTicksMsec(),
                FirstBagItemUid = id => live?.FirstItemUid(id) ?? 0,
                FindItemByUid = uid => live?.Inventory?.FindByUid(uid) is { } e ? InventoryController.ToItem(e, t.Items) : null,
                FindMenu = name => (gameMenuTable ??= GameMenuTable.Load(assets.Packs, hudModel.IsFeatureEnabled)).FindByName(name),
                MenuAction = GameMenuAction,
                ToggleDialog = GameMenuToggle,
                InventoryClosed = () => inventory == null || inventory.IsClosed,
                InventorySelectTab = tab =>
                {
                    // UIInventoryDialog::FUN_141999d40: the tab bar's index when the window has it, else the kept tab
                    if (inventory is { IsClosed: false } inv) inv.ShowTab(tab);
                    else live?.Inventory?.SelectTab(tab);
                },
                OpenInventory = OpenInventory,
                UseItem = UseBagItem,
                CommonByKey = key => t.Common(key) ?? "",
                AlignManager = bottomAlign,
            };
            if (gameStart) c.GameStart();                                // NotifyGameStart (:415): FUN_140c24470
            bottomAlign.Menu = c;
            if (recallNotify != null) { bottomAlign.Recall = recallNotify; recallNotify.AlignManager = bottomAlign; }
            highlightMenuMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        }
        ui.AddChild(highlightMenuMovie);
        WatchHighlightMenu();
    }

    /// <summary>The dialog's item listener (registered in OnLoadComplete): the hub's new item (mode 7, vfunc_5), an item put into
    /// the bag (vfunc_2), and the own character's put on and put off (vfunc_21, vfunc_22).</summary>
    void WatchHighlightMenu()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live == null || unwatchHighlightMenu != null || highlightMenu == null) return;
        var c = highlightMenu;
        var items = hudModel.Tables.Items;
        Action<long, int> onNew = (uid, count) => { if (live.Items.Get(uid) is { } e) c.OnItemNotifiedNew(items.Get(e.Id), count); };
        Action<EquipItem> onAdded = e => c.OnItemAdded(items.Get(e.Id));
        Action<EquipItem> onPutOn = e => c.OnOwnPutOn(e.Socket);
        Action<EquipItem> onPutOff = e => c.OnOwnPutOff(e.Socket);
        live.Items.NotifiedNew += onNew;
        live.Items.Added += onAdded;
        var me = live.Me;
        if (me != null) { me.OwnItemPutOn += onPutOn; me.OwnItemPutOff += onPutOff; }
        unwatchHighlightMenu = () =>
        {
            live.Items.NotifiedNew -= onNew;
            live.Items.Added -= onAdded;
            if (me != null) { me.OwnItemPutOn -= onPutOn; me.OwnItemPutOff -= onPutOff; }
        };
    }
}
