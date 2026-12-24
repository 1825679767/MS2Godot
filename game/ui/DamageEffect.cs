using Godot;
using Ms2.Formats.World;

namespace Ms2Godot.Ui;

/// <summary>
/// The red low-HP screen effect: UIDamageEffect ("DamageEffect", UI type 0x4e3c), the uidamageeffect movie's
/// dmgeff_entity_effect (AS3 scaleform.ms2.entity.DamageEffect).
/// <list type="bullet">
/// <item>Layer: UIDamageEffect takes UI layer 0 ("GC_Gfx HUD", FUN_141277f40); it is drawn over the 3D view and under every
/// other movie (name tags, HP bars, the HUD), so here it is the lowest canvas layer.</item>
/// <item>Threshold: m_fLowHpPercent, DamageEffectMinHPPercent from the client's constants (OnLoadComplete,
/// FUN_141910ab0): 30 in the shipped constants, 0 by the constants block's default.</item>
/// <item>HP (UIStatusEventListener slot 3, vfunc_oa0_3): percent = cur x 100 / max (100 for max 0); low = percent at or
/// below the threshold; "changeHP"(percent) is sent when low changes or while it is low.</item>
/// <item>changeHP, the show and hide tweens and setAlpha: <see cref="Ms2.Ui.Hud.DamageEffectState"/>.</item>
/// <item>m_maxAlpha: "init"'s second argument x 0.01, the game option interface/damageEffectAlpha (0 to 100, default
/// 100), read at the load as OnLoadComplete does; the options dialog's save sends it again (<see cref="SetAlpha"/>,
/// CGameOptionInterface::vfunc_10, gameoptionstruct.cpp:388).</item>
/// <item>Size (alignment): scaled by stage width / m_defaultSize and stage height / m_defaultSize, m_defaultSize = m_eff's
/// width (1200), and centred, so m_eff covers the movie's whole viewport, one pixel past the window on every side.</item>
/// <item>Art: plain timelines at the movie's 60 fps with no frame script, so every clip loops: the entity (70 frames,
/// m_eff 1 -> 0.80 -> 1), m_eff's two cross-fading vignettes (200 frames), m_backEff's drifting layers (490 frames) and
/// its additive (blend 8) pulse, 70 frames from alpha 0.398 down to 0.078 and back. One pulse is 70 frames, 1.17 s.</item>
/// </list>
/// In the original client, death did not hide it (HP 0 is under the threshold); here <see cref="Ms2.Ui.Hud.DamageEffectState"/>
/// intentionally hides it when dead / HP &lt;= 0 (default-on). The client also hides it (FUN_141910660, "onHide") and shows it
/// again (FUN_141910700) around spectating: StateObserver (state 0x3f, stateobserver.cpp:406, 426) and MyPC's
/// StartObserving / StopObserving (mypc.cpp:3692, 3712, 3867). The party spectate runs both (<see cref="HideForObserving"/>,
/// <see cref="ShowAfterObserving"/>), as do StateObserver's enter and leave (<see cref="Ms2.Ui.Hud.StateObserverController"/>)
/// and the PvP observer's team camera (MyPC FUN_14152a640, mypc.cpp:3861-3867: <see cref="Ms2.Ui.Hud.PartyObserving.ObserveCenter"/>).
/// The rest of uidamageeffect.cpp:
/// <list type="bullet">
/// <item>The ctor (@0x141910480): low 0, threshold 30 until the load reads the constant, layer 1 (m_2c), UI layer 0.</item>
/// <item>The dtor (@0x141910550) is empty; GetTypeName (@0x1419105b0) is "DamageEffect", the node name.</item>
/// <item>vfunc_3 (@0x141910600), the close: off the status listeners and low back to 0; the effect lives as long as the HUD,
/// so nothing here closes it.</item>
/// <item>FUN_141910700 (@0x141910700), the show after spectating: back on the status listeners, then the HP as at the load
/// (<see cref="ShowAfterObserving"/>).</item>
/// <item>vfunc_43 (@0x1419108e0), the layout: the entity's vfunc_25, its "alignment", which is <see cref="Align"/>.</item>
/// <item>FUN_141910ab0 (@0x141910ab0) reads the threshold (constants m_c818, DamageEffectMinHPPercent) and m_fOption80
/// (m_c870). STILL-OPEN: m_fOption80 is read, but no function of this file uses it after the read.</item>
/// <item>FUN_141910b10 (@0x141910b10) is empty.</item>
/// </list>
/// </summary>
public sealed partial class DamageEffect : CanvasLayer
{
    const float DefaultSize = 1200;      // m_eff.width

    readonly MovieClipNode node;
    readonly MovieClipNode[] clips;
    readonly Ms2.Ui.Hud.DamageEffectState state = new();
    bool appliedVisible;
    double appliedAlpha = -1;
    float appliedSpeed = 1f;
    /// <summary>Plays a system UI sound key for the optional critical-HP audio cue (null = silent).</summary>
    public Action<string> PlayAudio;

    public DamageEffect(UiAssets ui, ClientConstants constants, Vector2 window, int alphaOption)
    {
        Name = "DamageEffect";
        Layer = MovieLayerHost.WorldCanvasLayer(Ms2.Ui.CommonDepth.DamageEffect);   // over the 3D view, under the name tags and the HUD
        MovieLayerHost.Bind(this, Ms2.Ui.CommonDepth.DamageEffect);   // UIDamageEffect's layer is 1 (m_2c, uidamageeffect.cpp:70)
        Offset = UiScale.MovieOrigin;
        state.Init(constants.Float("DamageEffectMinHPPercent", 0), alphaOption);   // the default is the client's constants block
        state.SetUrgency(Settings.LowHpUrgency);
        try { node = new UiMovie(ui, "uidamageeffect").BuildClass("dmgeff_entity_effect"); }
        catch (Exception e) { GD.PushWarning("damage effect movie: " + e.Message); }
        if (node == null) return;
        Align(window);
        clips = node.AllClips().ToArray();
        for (int i = 0; i < clips.Length; i++) clips[i].Loop();
        node.Visible = false;
        AddChild(node);
    }

    public DamageEffect() { }

    public override void _Ready() => Settings.CombatOptionsChanged += OnCombatOptionsChanged;
    public override void _ExitTree() => Settings.CombatOptionsChanged -= OnCombatOptionsChanged;

    void OnCombatOptionsChanged()
    {
        if (node == null) return;
        state.SetUrgency(Settings.LowHpUrgency);
        Show();
        FireAudioIfDue();
    }

    /// <summary>
    /// The movie's alignment for the window: setActualScale(stageWidth / m_defaultSize, stageHeight / m_defaultSize),
    /// x = stageWidth * 0.5, y = stageHeight * 0.5, in stage units; the movie is drawn at the UI scale. Run at the load
    /// and again when the window is resized (the entity's layout after the device restore, UISwfEntityManager::vfunc_1,
    /// uiswfentitymanager.cpp:413), so the effect is kept with its state.
    /// </summary>
    public void Align(Vector2 window)
    {
        if (node == null) return;
        float u = UiScale.For(window);
        var stage = UiScale.MovieStage(window);
        node.Scale = new Vector2(stage.X / DefaultSize, stage.Y / DefaultSize) * u;
        node.Position = stage * 0.5f * u;
    }

    /// <inheritdoc cref="Ms2.Ui.Hud.DamageEffectState.Low"/>
    public bool Low => state.Low;

    /// <summary>The local player's HP changed (vfunc_oa0_3).</summary>
    public void Hp(long cur, long max, bool dead = false)
    {
        if (node == null) return;        // m_30 null: nothing
        state.Hp(cur, max, dead);
        Show();
        FireAudioIfDue();
    }

    /// <summary>FUN_141910660: off the status listeners, "onHide", low back to 0 (<see cref="Ms2.Ui.Hud.DamageEffectState.HideForObserving"/>).</summary>
    public void HideForObserving()
    {
        if (node == null) return;        // m_30 null: nothing
        state.HideForObserving();
        Show();
    }

    /// <summary>FUN_141910700: back on the status listeners and the local player's HP (<see cref="Ms2.Ui.Hud.DamageEffectState.ShowAfterObserving"/>).</summary>
    public void ShowAfterObserving((long Cur, long Max)? hp, bool dead = false)
    {
        if (node == null) return;        // m_30 null: nothing
        state.ShowAfterObserving(hp, dead);
        Show();
        FireAudioIfDue();
    }

    /// <summary>UIDamageEffect::SetAlpha (@0x141910b30) with the interface option damageEffectAlpha.</summary>
    public void SetAlpha(int alphaOption)
    {
        if (node == null) return;
        state.SetAlpha(alphaOption);
        Show();
    }

    void Show()
    {
        if (appliedVisible != state.Visible)
        {
            appliedVisible = state.Visible;
            node.Visible = appliedVisible;
        }
        if (appliedAlpha != state.Alpha)
        {
            appliedAlpha = state.Alpha;
            node.Modulate = new Color(1, 1, 1, (float)appliedAlpha);
        }
        if (appliedSpeed != state.PulseSpeed)
        {
            appliedSpeed = state.PulseSpeed;
            if (clips != null)
                for (int i = 0; i < clips.Length; i++) clips[i].Speed = appliedSpeed;
        }
    }

    void FireAudioIfDue()
    {
        if (state.ConsumeAudioCue()) PlayAudio?.Invoke(Ms2.Ui.Hud.DamageEffectState.CriticalAudioKey);
    }

    public override void _Process(double delta)
    {
        if (node == null || !state.NeedsProcess) return;
        state.Advance(GameClock.Real(delta) * 1000);                  // UIDamageEffect runs on real time, not GameTimeClock
        Show();
        FireAudioIfDue();
    }
}
