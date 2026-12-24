using System;
using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The dungeon result window, UIDungeonRewardDialog (0x4ef9, movie uidungeonrewarddialog; uidungeonrewarddialog.cpp). The server's
/// DungeonReward packet (opcode 0x1B) reaches OnPacket (@0x140e22130): an open window is closed and reset, the mode's state is stored and
/// modes 0, 1 and 3 open the window (FUN_141924680); mode 2 only stores. DungeonRecordManagerCli::OnOpenDialog (dungeonrecordcli.cpp:306)
/// opens it without a packet's state. The per-frame work (vfunc_72) is <see cref="DungeonRewardDialogController.Tick"/>.
/// </summary>
public partial class HudScene
{
    DungeonRewardDialogController dungeonReward;
    MovieDialog dungeonRewardMovie;
    /// <summary>The character's render target (m_rewardAvatar's "avatar"): the shared paper doll view, only while the window is up.</summary>
    AvatarView dungeonRewardView;

    /// <summary>The dialog object's state and what a packet and OnOpenDialog do with it (<see cref="DungeonRewardWindow"/>).</summary>
    DungeonRewardWindow dungeonRewardWindow;

    bool DungeonRewardOpen => dungeonReward != null && !dungeonReward.IsClosed;

    DungeonRewardWindow RewardWindow() => dungeonRewardWindow ??= new DungeonRewardWindow
    {
        Create = NewDungeonReward,
        Open = OpenDungeonReward,
        IsOpen = () => DungeonRewardOpen,
        CloseWindow = CloseDungeonReward,
        HeldBack = () => Ms2Godot.Net.LiveSession.Instance?.GameProfile?.IsGms2 == true && ClosingPhotoWindow().HoldsReward,
    };

    /// <summary>OnPacket (@0x140e22130, :386): close an open window, reset, then the mode's state and open.</summary>
    void OnDungeonReward(DungeonRewardPacket packet) => RewardWindow().OnPacket(packet);

    /// <summary>OnOpenDialog (@0x140b21190): OpenDialog(0x4ef9) with the state the last packet stored (reset after a close).</summary>
    void OnDungeonRewardOpenRequested() => RewardWindow().OnOpenRequested();

    DungeonRewardDialogController NewDungeonReward()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        return new DungeonRewardDialogController
        {
            PreloadTables = hudModel.Tables,
            IsGms2 = live?.GameProfile?.IsGms2 == true,
            Records = live?.DungeonRecords ?? new DungeonRecordBook(),
            Send = p =>
            {
                if (live != null) live.SendParty(p);
                else GD.Print($"dungeon reward: offline, not sent: {p}");
            },
            HasLocalPlayer = () => hudModel.HasLocalPlayer,
            PlayEmotion = row => dungeonRewardView?.PlayEmotion(row),
            PlayWinPose = () => dungeonRewardView?.PlayWinPose(),
            SystemSound = key => FieldAudio.Instance?.PlayUi(key),
            GetStage = () => Ms2Godot.Net.LiveSession.Instance?.Stage,
            NowMs = () => (long)Time.GetTicksMsec(),
            MassiveEvent = () => massiveEvent,          // FindMassiveEvent(0x4e4c)
            MarkDungeonClear = dungeonClear.Mark,       // vfunc_67's CQuestManager::MarkField180
        };
    }

    /// <summary>FUN_141924680 (uidialog.cpp:445): the window opens unless there is no local player.</summary>
    bool OpenDungeonReward(DungeonRewardDialogController c)
    {
        if (!hudModel.HasLocalPlayer) return false;
        if (GuideRefusesOpen("DungeonReward")) return false;
        // the HUD's model: its player is the local player SetCharacterInfo reads (the name and the sub job of m_charInfo)
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            FreeDungeonRewardView();
            m.Host.Unload();
            m.QueueFree();
            if (dungeonRewardMovie == m) dungeonRewardMovie = null;
        };
        // m_rewardAvatar's loadRenderTarget asks for "img://<movie>:avatar/<w>/<h>": the copy of the player in the shared view, made at
        // the first ask (the camera of ApplyCharCamera with the 300 far zoom of vfunc_25 @0x140e21dc0 is the view's default)
        string avatar = "img://" + m.Host.Id + ":avatar/";
        if (m.View is { } v) v.ImageLookup = url =>
            {
                if (!url.StartsWith(avatar, StringComparison.OrdinalIgnoreCase) || c.Avatar == null || c.IsClosed) return null;
                if (dungeonRewardView == null && AvatarView.SizeOf(url) is { } size
                    && (dungeonRewardView = AvatarView.Create(assets.Packs, Settings.NifXml, size, c.Avatar)) != null)
                {
                    AddChild(dungeonRewardView);
                    c.AvatarReady();      // vfunc_25: the pose of the result
                }
                return dungeonRewardView?.Image;
            };
        dungeonReward = c; dungeonRewardMovie = m;
        GD.Print($"dungeon reward: type {c.Type} win={c.Win} load={m.Loaded}");
        uiRoot.AddChild(m);
        return true;
    }

    /// <summary>The render target's view out of the tree: no draw and no per-frame work once the window is gone.</summary>
    void FreeDungeonRewardView()
    {
        dungeonRewardView?.QueueFree();
        dungeonRewardView = null;
    }

    void CloseDungeonReward()
    {
        if (DungeonRewardOpen) dungeonReward.Close();
        FreeDungeonRewardView();
        if (dungeonRewardMovie != null)
        {
            dungeonRewardMovie.Host.Unload(); dungeonRewardMovie.QueueFree(); dungeonRewardMovie = null;
        }
        dungeonReward = null;
    }

    /// <summary>
    /// The game scene's leave (<see cref="SceneChange.SceneLeft"/>: a scene state change such as the GameToGame move, and CSceneStateGame::OnLeave):
    /// UISceneGame::vfunc_49 (@0x141ac74f0, uiscenegame.cpp:218) runs FUN_141ada610(0x620001d), which calls CloseClosableDialogs
    /// (@0x141adc050, uiservice.cpp:1496) and closes every open dialog without flag 2: the dungeon lobby (flag 0, uidungeonlobby.cpp:50), the boss
    /// bar (flag 1, uishadowexpeditionbossbar.cpp:244) and the result window (no flag, uidungeonrewarddialog.cpp:293; <see cref="DungeonRewardWindow.OnSceneLeft"/>) and the home menu (flag 0, uihomemenudialog.cpp:225), and the guild battle HUD and result (<see cref="CloseGuildTeamDialogs"/>).
    /// The HUD's owners of those forget theirs first; then every other open dialog without flag 2 is closed at once (vfunc_68), so its
    /// Unloaded takes its handlers off the session, which outlives the HUD. A dialog whose close throws is logged and passed: the
    /// leave and the later dialogs go on. The ones the next entry opens again stay (<see cref="Ms2.Ui.UiController.ReopenedAtFieldEnter"/>):
    /// the HUD is kept at a GameToGame move, and its end (_ExitTree) drops them. Then the same call's 0x620001d branch,
    /// CMeratMarketMan::CloseMarketAndClearAds (uiservice.cpp:1154): the market's page lists and ad products dropped and its pending
    /// purchases finished.
    /// The field unload runs the same CloseClosableDialogs (UISceneGamePlay::vfunc_56, uiscenegame.cpp:1150) and so this too (<see cref="CloseClosableDialogs"/>).
    /// </summary>
    void OnSceneLeft()
    {
        ClosePopupMenu();       // CloseAllDialogs' (unit_141274d10_uihelpers.cpp:172): the menu is no dialog, and a list's or the own one has no player who leaves
        CloseDungeonLobby();
        CloseBossBar();
        CloseArcadeOnSceneLeft();
        ClosingPhotoWindow().OnSceneLeft();
        RewardWindow().OnSceneLeft();
        CloseGuildTeamDialogs();
        DialogGates.CloseClosable(MovieDialog.Live, CurrentFieldEnterReopenContext(),
            (d, e) => GD.PushError($"hud: closing {d.Movie} at the scene leave failed: {e}"));
        CloseMarketAndClearAds();
    }

    /// <summary>vfunc_72 (@0x140e21bd0), per frame.</summary>
    void TickDungeonReward()
    {
        if (DungeonRewardOpen) dungeonReward.Tick();
    }

    /// <summary>Scripted runs: whether the window is open, and the meso line it shows.</summary>
#if MS2_TESTHOOKS
    public bool DungeonRewardOpenScripted => DungeonRewardOpen;
    public string DungeonRewardMesoScripted() => DungeonRewardOpen ? dungeonReward.MesoShown() : "";
#endif

    /// <summary>Scripted runs: the state of the window, for the log.</summary>
    public string DungeonRewardText() => !DungeonRewardOpen ? $"closed view={dungeonRewardView != null}"
        : $"open type={dungeonReward.Type} win={dungeonReward.Win} load={dungeonRewardMovie?.Loaded} avatar={dungeonReward.Avatar != null} view={dungeonRewardView != null} emotion={dungeonRewardView?.EmotionState ?? "-"} tip={dungeonReward.Tip.Replace('\n', '|')}";
}
