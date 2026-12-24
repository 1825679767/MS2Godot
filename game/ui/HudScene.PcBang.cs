using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The PC bang benefits window, UIPcBangDialog (0x4ecf, movie uipcbangdialog, <see cref="PcBangDialogController"/>)
/// over the live session's <see cref="PcBangState"/>. Opened from the upper HUD PC bang button
/// (UIUpperHudDialog::SendPcBangBonus, uiupperhuddialog.cpp:491) when the server replies PcBangBonus mode 0 with show=1.
/// </summary>
public partial class HudScene
{
    PcBangDialogController pcBangDialog;
    MovieDialog pcBangMovie;
    Godot.Timer pcBangReceivableTimer;
    Godot.Timer pcBangClaimTimer;       // the global client's (5000 ms), on a GMS2 connection only
    bool pcBangWatched;
    Action unwatchPcBang;
    readonly PcBangState offlinePcBang = new();

    bool PcBangDialogOpen => pcBangDialog != null && !pcBangDialog.IsClosed && pcBangMovie != null;
    public bool PcBangDialogOpenScripted => PcBangDialogOpen;

    PcBangState ActivePcBangState => Ms2Godot.Net.LiveSession.Instance?.PcBang ?? offlinePcBang;

    void WatchPcBang()
    {
        if (pcBangWatched) return;
        pcBangWatched = true;
        var live = Ms2Godot.Net.LiveSession.Instance;
        var state = ActivePcBangState;
        Action syncUpperHud = () =>
        {
            SyncPcBangReceivableTimer(state);
            if (upperHudSide == null) return;
            upperHudSide.PcBangGrade = state.PcBangGrade;
            upperHudSide.PcBangReceivable = state.ReceivableCount;
            upperHudSide.RefreshPcBang();
        };
        Action onOpen = OpenPcBang;
        Action<byte> onNotice = code =>
        {
            int strId = code switch { 1 => 0xad3, 4 => 0xad2, _ => 0 };
            if (strId != 0) MessageBoxQueue.ShowMessageBox(hudModel.Tables.Common(strId) ?? "", 0, null, "");
        };
        Action onDailyReset = () =>
        {
            if (state.InfoState == 0) return;
            SystemNoticeText(hudModel.Tables.Common("s_pcbang_msg_reset_bonus") ?? "");
            if (PcBangDialogOpen) live?.SendPcBangBonus(PcBangBonusRequest.Request(show: false));
        };
        state.Changed += syncUpperHud;
        state.OpenRequested += onOpen;
        state.NoticeReceived += onNotice;
        if (live != null) live.DailyReset += onDailyReset;
        syncUpperHud();
        unwatchPcBang = () =>
        {
            state.Changed -= syncUpperHud;
            state.OpenRequested -= onOpen;
            state.NoticeReceived -= onNotice;
            if (live != null) live.DailyReset -= onDailyReset;
            if (pcBangDialog != null && pcBangMovie != null) pcBangDialog.CloseAtOnce();
            if (pcBangMovie != null) { pcBangMovie.Host.Unload(); pcBangMovie.QueueFree(); pcBangMovie = null; }
            pcBangDialog = null;
            if (pcBangReceivableTimer != null)
            {
                pcBangReceivableTimer.Timeout -= OnPcBangReceivableTimeout;
                pcBangReceivableTimer.Stop();
                pcBangReceivableTimer.QueueFree();
                pcBangReceivableTimer = null;
            }
            if (pcBangClaimTimer != null)
            {
                pcBangClaimTimer.Timeout -= OnPcBangClaimTimeout;
                pcBangClaimTimer.Stop();
                pcBangClaimTimer.QueueFree();
                pcBangClaimTimer = null;
            }
            pcBangWatched = false;
            unwatchPcBang = null;
        };
    }

    /// <summary>UIUpperHudDialog::SendPcBangBonus (@0x141356d30, uiupperhuddialog.cpp:491).</summary>
    public void OnUpperHudPcBangClick()
    {
        if (PcBangDialogOpen) { pcBangDialog.Close(); return; }
        if (Ms2Godot.Net.LiveSession.Instance is { } live)
            live.SendPcBangBonus(PcBangBonusRequest.Request(show: true));
        else
            OpenPcBang();
    }

    public void OpenPcBang()
    {
        if (GuideRefusesOpen("PcBangDialog")) return;
        WatchPcBang();
        if (PcBangDialogOpen) return;
        if (pcBangMovie != null) { pcBangMovie.Host.Unload(); pcBangMovie.QueueFree(); pcBangMovie = null; }
        var live = Ms2Godot.Net.LiveSession.Instance;
        var tables = hudModel.Tables;
        var c = new PcBangDialogController(ActivePcBangState)
        {
            Send = p => live?.SendPcBangBonus(p),
            ServerTick = () => (uint)Math.Max(0, live?.ServerTick ?? 0),
            PlayerLevel = () => hudModel.HasLocalPlayer ? hudModel.Player.Level : 1,
            ItemUsableState = PremiumItemUsableState,
            WornFor = item => inventory?.WornCompare(item),
            PlaySound = key => FieldAudio.Instance?.PlayUi(key),
            ShowRewardBox = gift =>
            {
                var box = MessageBoxQueue.Create(0x11, tables.Common(0xad4) ?? "", null, "");
                if (box == null) return;
                var item = Ms2.Ui.Items.Item.CreatePlain(tables.Items, gift.ItemId, gift.Rank);
                if (item == null) return;
                item.Count = (uint)Math.Max(1, gift.Count);
                box.SetItemEntry(item, tables.ItemName(gift.ItemId) ?? "", 1, 0, -1, -1, 1, tables.Items.TextColor);
                box.SetButtonLabelIds(0x475, 0, 0);
                box.Sound = PcBangDialogController.BuySound;
                MessageBoxQueue.Show(box);
            },
        };
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (pcBangMovie == m) { pcBangMovie = null; pcBangDialog = null; }
        };
        pcBangDialog = c;
        pcBangMovie = m;
        GD.Print($"pcbang dialog: load={m.Loaded}");
        uiRoot.AddChild(m);
    }

    /// <summary>
    /// UIPcBangDialog::vfunc_72 (@0x141323d60, uipcbangdialog.cpp:238-242): m_receivableTimer(10000) runs outside the
    /// dialog-open check so the upper HUD receivable badge increments every 10s while closed; driven by a Godot.Timer
    /// instead of _Process polling.
    /// </summary>
    void SyncPcBangReceivableTimer(PcBangState state)
    {
        if (state.IsPcBang)
        {
            if (!IsInsideTree()) return;
            if (pcBangReceivableTimer == null)
            {
                pcBangReceivableTimer = new Godot.Timer { WaitTime = 10.0, OneShot = false };
                pcBangReceivableTimer.Timeout += OnPcBangReceivableTimeout;
                AddChild(pcBangReceivableTimer);
            }
            if (pcBangReceivableTimer.IsStopped()) pcBangReceivableTimer.Start();
            if (Ms2Godot.Net.LiveSession.Instance?.GameProfile.IsGms2 != true) return;
            if (pcBangClaimTimer == null)
            {
                pcBangClaimTimer = new Godot.Timer { WaitTime = 5.0, OneShot = false };
                pcBangClaimTimer.Timeout += OnPcBangClaimTimeout;
                AddChild(pcBangClaimTimer);
            }
            if (pcBangClaimTimer.IsStopped()) pcBangClaimTimer.Start();
        }
        else if (pcBangReceivableTimer != null && !pcBangReceivableTimer.IsStopped())
        {
            pcBangReceivableTimer.Stop();
        }
    }

    /// <summary>The global client asks for the next reached play bonus by itself (<see cref="PcBangState.NextClaim"/>).</summary>
    void OnPcBangClaimTimeout()
    {
        if (!IsInstanceValid(this)) return;
        if (!ActivePcBangState.IsPcBang) { pcBangClaimTimer?.Stop(); return; }
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        int tier = ActivePcBangState.NextClaim((uint)Math.Max(0, live.ServerTick));
        if (tier >= 0) live.SendPcBangBonus(PcBangBonusRequest.ClaimPlayBonus((byte)tier));
    }

    void OnPcBangReceivableTimeout()
    {
        if (!IsInstanceValid(this)) return;
        var state = ActivePcBangState;
        if (!state.IsPcBang) { pcBangReceivableTimer?.Stop(); return; }
        var live = Ms2Godot.Net.LiveSession.Instance;
        state.UpdateReceivable((uint)Math.Max(0, live?.ServerTick ?? 0));
    }

    void PcBangTick()
    {
        if (PcBangDialogOpen) pcBangDialog.Tick(Time.GetTicksMsec());
    }
}
