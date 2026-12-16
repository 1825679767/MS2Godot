using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The local player's party spectate (<see cref="PartyObserving"/>, MyPC::StartObserving / StopObserving) and its dialog
/// UIObserveDialog (0x4e8a, <see cref="ObserveDialogController"/>).
/// </summary>
public partial class HudScene
{
    readonly PartyObserving observing = new();
    ObserveDialogController observeDialog;
    MovieDialog observeMovie;

    /// <summary>UIPartyDialog onCameraClick (uipartydialog.cpp:651-662): the member's pc by character id (FUN_141bd1530) and the
    /// local player; StartObserving when both are there.</summary>
    void ObserveMember(long characterId)
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live == null || player == null) return;
        if (live.PcOfCharacter(characterId) is not { } target) return;
        WireObserving();
        observing.Start(target);
    }

    Ms2Godot.Net.LiveSession observeLive;
    Action unwatchObserveLive;

    /// <summary>The stops that come from the session: another pc's ~PC and the own revival. Wired with the HUD, not at the
    /// first spectate: OnRevival runs StopObserving on every own revival (scenestategame.cpp:7402), spectating or not, so
    /// the camera snaps back (SetTarget(this, 1)) and the damage effect reads the HP again after each one. Re-run at a
    /// spectate start for a session made after the HUD; one handler each whatever the count.</summary>
    void WireObserving()
    {
        if (Ms2Godot.Net.LiveSession.Instance is { } live && live != observeLive)
        {
            unwatchObserveLive?.Invoke();
            observeLive = live;
            Action<string> destroyed = name => { if (player != null) observing.PcDestroyed(name); };   // ~PC: GetLocalPlayer
            Action revived = () => { if (player != null) { observing.Party = partyBook; observing.Stop(); } };
            live.FieldPcDestroyed += destroyed;
            live.OwnRevivalStopsObserving += revived;
            unwatchObserveLive = () => { live.FieldPcDestroyed -= destroyed; live.OwnRevivalStopsObserving -= revived; };
        }
        observing.Party = partyBook;
        observing.OpenDialog ??= OpenObserveDialog;
        observing.CloseDialog ??= CloseObserveDialog;
        observing.SetCameraTarget ??= SetObserveCameraTarget;
        observing.ClearCameraTarget ??= () => field?.ClearCameraTarget();
        observing.DamageEffectShown ??= ObserveDamageEffect;
        observing.DialogOpen ??= () => observeMovie != null && observeDialog?.IsClosed == false;
        observing.PvpObserverOpen ??= () => pvpObserverMovie != null && pvpObserver?.IsClosed == false;
        observing.ResetTriggerCamera ??= () => (field ?? FindField(this))?.Triggers?.ResetCamera(0f);   // FUN_141863460(0)
        observing.QueueTeamCamera ??= team =>
        {
            if ((field ?? FindField(this))?.Triggers is not { } t) return;
            t.ClearCameraSteps();
            t.QueueCameraStep(team, true);
        };
    }

    /// <summary>The HUD leaves: off the session's events.</summary>
    void UnwatchObserving()
    {
        unwatchObserveLive?.Invoke();
        unwatchObserveLive = null;
        observeLive = null;
    }

    /// <summary>CameraMgr::SetTarget for the spectate: the watched pc's place, or the own player (null).</summary>
    void SetObserveCameraTarget(ObservedPc target, bool snap)
    {
        if (field == null) return;
        if (target == null) { field.SetCameraTarget(null, snap); return; }
        int id = target.ObjectId;
        field.SetCameraTarget(new Ms2Godot.Field.OtherCameraTarget(
            () => Ms2Godot.Net.LiveSession.Instance?.PcCameraPosition(id),
            () => Ms2Godot.Net.LiveSession.Instance?.PcRotZ(id),
            z => Ms2Godot.Net.LiveSession.Instance?.SetPcRotZ(id, z),
            mode => Ms2Godot.Net.LiveSession.Instance?.SetPcCameraMode(id, mode)) { Pc = () => Ms2Godot.Net.LiveSession.Instance?.PcOf(id), Model = () => Ms2Godot.Net.LiveSession.Instance?.PcOf(id)?.Visual }, snap);
    }

    /// <summary>UIDamageEffect FUN_141910660 / FUN_141910700; the show reads the local player's HP, as the HP events do.</summary>
    void ObserveDamageEffect(bool shown)
    {
        if (!shown) damageEffect?.HideForObserving();
        else damageEffect?.ShowAfterObserving(player != null && hudModel != null ? (hudModel.Player.HpCur, hudModel.Player.HpMax) : null,
            Ms2Godot.Net.LiveSession.Instance?.Me.Dead == true);
    }

    /// <summary>MyPC's per-frame check (mypc.cpp:2982-2988): the watched pc's buff hide takes the camera target away and gives
    /// it back (<see cref="PartyObserving.Tick"/>).</summary>
    void TickObserving()
    {
        if (observing.Observed is not { } watched) return;
        observing.Tick(Ms2Godot.Net.LiveSession.Instance?.PcBuffHidden(watched.ObjectId) ?? false);
    }

    /// <summary>OpenDialog(0x4e8a): opens only a closed dialog; the movie loads and OnLoadComplete fills it from the kept fields.</summary>
    void OpenObserveDialog()
    {
        if (observeMovie != null && observeDialog?.IsClosed == false) return;
        if (observeMovie != null)
        {
            observeMovie.Host.Unload();
            observeMovie.QueueFree();
            observeMovie = null;
        }
        var c = observeDialog = new ObserveDialogController { State = observing.Dialog, StopObserving = observing.Stop };
        var m = observeMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (observeMovie == m) observeMovie = null;
        };
        uiRoot.AddChild(m);
    }

    /// <summary>CloseDialog(0x4e8a).</summary>
    void CloseObserveDialog()
    {
        if (observeMovie != null && observeDialog?.IsClosed == false) observeDialog.Close();
    }
}
