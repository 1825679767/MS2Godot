using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The death state's dialog: UIRevivalDialog (0x4e38, movie uirevivaldialog) is up while the own player is dead and goes
/// when the player is alive again. Its sends go through the session (Revival 0x1F, RequestMoveField). The environment reads
/// what the Godot client has (level, meso, the dead flag, the field's revival flags, the merat wallet, the own buffs and the
/// constants, the dungeon room, the game events' meso revival rule, the own ability rates and the revival coupon, RevivalWiring).
/// </summary>
public partial class HudScene
{
    RevivalDialogController revival;
    MovieDialog revivalMovie;
    AutoReviveCountDownController autoRevive;
    MovieDialog autoReviveMovie;
    Ms2Godot.Net.LiveSession revivalLive;      // the session whose handlers are bound

    bool RevivalOpen => revival != null && !revival.IsClosed;

    /// <summary>Each frame: bind to the current session, close the dialog on the revive; the open dialog runs its 1 s refresh.
    /// The dialog is opened by <see cref="OnOwnDied"/>, never from here.</summary>
    void RevivalTick()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live != revivalLive) { RevivalUnwatch(); if (live != null) { revivalLive = live; live.AutoReviveStarted = OpenAutoRevive; live.Me.Died += OnOwnDied; live.BuffsDisableRevival = () => ownBuffs?.IsDisableRevivalHere == true; } }
        if (RevivalOpen && !(live?.Me.Dead ?? false)) revival.Close();
        if (RevivalOpen)
        {
            revival.SyncBossBarPlacement();
            revival.Update((uint)Time.GetTicksMsec());
        }
        DungeonReviveCounterTick();
        if (autoRevive is { IsClosed: false }) autoRevive.Update((uint)Time.GetTicksMsec());     // UIAutoReviveCountDownDialog::vfunc_72
    }

    void RevivalUnwatch()
    {
        if (revivalLive == null) return;
        revivalLive.Me.Died -= OnOwnDied;
        if (revivalLive.AutoReviveStarted == (Action<int>)OpenAutoRevive) revivalLive.AutoReviveStarted = null;
        revivalLive.BuffsDisableRevival = () => false;
        revivalLive = null;
    }

    /// <summary>MyPC::vfunc_137's dead branch (mypc.cpp:1347-1355), each time it runs: ClosePopupMenu and open 0x4e38 when the
    /// field has no auto revival (RevivalWiring.OpensDialog). The hide-UI key's hold stays: the client keeps UISwfEntityManager
    /// m_0a through a death, and the key still toggles while dead (uiscenegame.cpp:1110-1112 has no dead check).</summary>
    void OnOwnDied()
    {
        var live = revivalLive;
        if (live == null) return;
        if (!RevivalWiring.OpensDialog(RevivalFieldData(live), live.GlobalSurvivalKind != 0)) return;
        ClosePopupMenuOnDeath();
        if (!RevivalOpen)
        {
            OpenRevival(live);
            TabOutAlertHost.Notify(Ms2.Formats.Options.TabOutAlertEvent.OwnDeath);
        }
    }

    /// <summary>ClosePopupMenu of MyPC::vfunc_137's dead branch (mypc.cpp:1354). The popup menu is no dialog (UiController.Close
    /// returns at once for it), so the close is its own ClosePopup, which gives the move and skill keys it took back: a menu left up
    /// at the death would hold the pc still through the revive.</summary>
    void ClosePopupMenuOnDeath() => ClosePopupMenu();

    /// <summary>ClosePopupMenu: the open field popup menu closes and gives back what it held.</summary>
    public void ClosePopupMenu()
    {
        if (popupMenu is { IsClosed: false }) popupMenu.ClosePopup();
    }

    Ms2.Formats.World.FieldData RevivalFieldData(Ms2Godot.Net.LiveSession live)
    {
        if (live.FieldId is not int id) return null;
        try { return Ms2.Formats.World.FieldData.FindById(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), id); } catch { return null; }
    }

    /// <summary>OnAutoRevive (scenestategame.cpp:4332): open 0x4ea2 when it is closed, then arm it (FUN_141284d70).</summary>
    void OpenAutoRevive(int durationMs)
    {
        if (autoRevive == null || autoRevive.IsClosed)
        {
            if (autoReviveMovie != null) { autoReviveMovie.Host.Unload(); autoReviveMovie.QueueFree(); autoReviveMovie = null; }
            var c = new AutoReviveCountDownController();
            c.Unloaded += () => { autoReviveMovie?.Host.Unload(); autoReviveMovie?.QueueFree(); autoReviveMovie = null; };
            autoRevive = c;
            autoReviveMovie = new MovieDialog(assets, autoRevive, hudModel, ScreenMode.PixelSize(GetWindow()));
            uiRoot.AddChild(autoReviveMovie);
        }
        autoRevive.Arm((uint)Time.GetTicksMsec(), durationMs);
        TabOutAlertHost.Notify(Ms2.Formats.Options.TabOutAlertEvent.OwnDeath);
    }

    void OpenRevival(Ms2Godot.Net.LiveSession live)
    {
        if (revivalMovie != null) { revivalMovie.Host.Unload(); revivalMovie.QueueFree(); revivalMovie = null; }
        var c = new RevivalDialogController();
        var e = c.Env;
        RevivalWiring.Connect(e, live.Me, () => live.FieldId, _ => RevivalFieldData(live),
            live.SendRevival, text => SystemNoticeText(text), id => hudModel.Tables.Common(id),
            id => hudModel.Tables.MapName(id), PaidInputs(live), RoomInputs(live), hudModel.Tables.ServerLocale);
        // a merat revive with too little merat: CUIService::FUN_141add1f0 = ShowLackMeratAsk (uirevivaldialog.cpp:455)
        e.PaymentShort = () => SmartPushNotices.ShowLackMeratAsk();
        // WorldService::FUN_141bdb660(8) (uirevivaldialog.cpp:637): the house's own rule against paid revives
        e.PaidRevivalOffByWorld = () => live.CubeMap.PermissionApplies(8, live.OwnAccountId, hudModel.HasLocalPlayer, live.Party.IsMemberByAccountId);
        e.BossBarShown = () => TargetBar?.BossBarShown == true;
        e.BossBarBottom = () => TargetBar?.BossBarBottom ?? 0;
        e.BossBarVersion = () => TargetBar?.BossLayoutVersion ?? 0;
        c.Unloaded += () => { revivalMovie?.Host.Unload(); revivalMovie?.QueueFree(); revivalMovie = null; };
        revival = c;
        revivalMovie = new MovieDialog(assets, revival, hudModel, ScreenMode.PixelSize(GetWindow()));
        uiRoot.AddChild(revivalMovie);
    }

    /// <summary>The dungeon room's revival limits: the session's room id, the room table the HUD read at the field build, and
    /// feature 0x5d (DungeonLimitMesoRevival).</summary>
    RevivalRoomInputs RoomInputs(Ms2Godot.Net.LiveSession live)
    {
        return new RevivalRoomInputs(() => live.DungeonRoomId, id => dungeonRooms?.GetRoom(id), () => hudModel.IsFeatureEnabled(0x5d));
    }

    /// <summary>The paid revive's inputs: the merat wallet summed (DAT_143ab2978), the own buffs, the client constants, the game
    /// events' meso revival rule (with the PC bang events for a PC bang grade above 0, PC::FUN_141658f30), the own ability rates
    /// (<see cref="Ms2Godot.Net.LiveSession.OwnAbilityRate"/>) and the bag's tagged items the player can use (PC::CanUseItem);
    /// null before the own buff list exists (the paid buttons then send nothing).</summary>
    RevivalPaidInputs PaidInputs(Ms2Godot.Net.LiveSession live)
    {
        if (ownBuffs == null) return null;
        slotConstants ??= Ms2.Ui.FeatureElements.Constants(assets.Packs);
        var wallet = hudModel.Player;
        var use = new Ms2.Ui.Hud.PcItemUse.Pc { ServerTime = () => live.ServerTime };
        return new RevivalPaidInputs(() =>
        {
            long sum = 0;
            if (wallet.MeratWallet != null) foreach (var m in wallet.MeratWallet) sum += m;
            return sum;
        }, ownBuffs, slotConstants,
            () => live.MesoRevivals.Rule((live.Me.User?.PcBangGrade ?? 0) > 0),
            type => live.OwnAbilityRate(type),
            tag =>
            {
                use.PcBangGrade = live.Me.User?.PcBangGrade ?? 0; use.PremiumTime = live.Me.PremiumTime;
                use.Manager = live.Wedding; use.CharacterId = live.CharacterId;
                return Ms2.Ui.Items.InventoryCount.HasItemWithTag(live.Items.All, hudModel.Tables.Items, tag,
                    (item, data) => Ms2.Ui.Hud.PcItemUse.CanUseItem(item, data, use));
            });
    }
}
