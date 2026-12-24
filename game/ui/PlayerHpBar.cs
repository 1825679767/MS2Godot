using System;
using Godot;
using Ms2.Formats.World;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The own PC's head HP bar (<c>UIHpBar::Entity</c> from <c>MyPC::vfunc_80</c> @0x141523390, <c>mypc.cpp:1271-1278</c>,
/// gated on <c>CGameOption::Status::DisplayMyHpGauge</c> both at lazy creation and every frame in
/// <c>UIHpBar::Entity::FUN_1419923f0</c> @0x1419923f0, <c>uihpbar.cpp:326-329</c>).
/// <list type="bullet">
/// <item>State rules: <see cref="OwnHpBarState"/> (hurt spawn via <c>PC::vfunc_10</c>, battle stance changes via
/// <c>PC::vfunc_66</c>, own <c>Stat</c> 0x2E via <c>PCBase::vfunc_74</c>, death/revive, mount <c>nameTagHide</c>, PvP point
/// <c>_rank100</c>, observer/cull/buff-hide, and field-change release via <c>PCBase::vfunc_16</c> / <c>vfunc_4</c>).</item>
/// <item>Rank 1 (or 100 with a PvP point, <c>FUN_141992680</c> read at open), label <c>friendly</c> (the own side,
/// <c>FUN_141992580</c>); width <c>(int)(cur / max x m_c0)</c>, no tween.</item>
/// <item>Place: the <c>Eff_UI</c> point the own name tag hangs from (<see cref="PlayerNameTag.Anchor"/>), plus
/// <c>vfunc_9</c> = <c>OffsetPcHpbar</c> (<c>m_f164</c>) + <c>m_f174</c> (the emotion states' offset, else 0) + the mount's
/// <c>hpBarOffsetY</c> (<c>PCBase::FUN_141670390</c>, <c>pcbase.cpp:2328-2335</c>) down, plus <c>FUN_1412762d0</c>, in stage
/// units; drawn on <see cref="Ms2.Ui.CommonDepth.HpBar"/> (over <see cref="PlayerNameTag"/>).</item>
/// </list>
/// </summary>
public sealed partial class PlayerHpBar : CanvasLayer
{
    readonly HpBarClip clip;
    readonly UiMovie movie;
    readonly PlayerNameTag tag;
    readonly OwnHpBarState state = new();
    readonly float offset;
    float u = 1;
    int rank = 1;
    Camera3D camera;

    /// <summary>PC::HasPvPPoint of the own player (null outside a live session: false).</summary>
    public Func<bool> HasPvpPoint;

    /// <summary>The own field's <see cref="Ms2.Ui.Skills.SurvivalFieldRules.Kind"/> (null outside a live session: none).</summary>
    public Func<int> SurvivalKind;
    bool Survival => SurvivalKind?.Invoke() is not (null or 0);

    // the own battle mount's bar on a Mushking Royale field (LiveHpBars.AddRidee's rules, always friendly)
    Mount mount;
    Ms2Godot.Net.PcHpBar mountBar;
    /// <summary>The own battle mount's bar, null without one (the checks' view).</summary>
    public Ms2Godot.Net.PcHpBar MountBar => mountBar;

    void DropMountBar() { mountBar?.Release(); mountBar = null; mount = null; }

    void TickMountBar()
    {
        var now = tag?.Mount;
        if (now != mount)
        {
            DropMountBar();
            mount = now;
            if (now?.Data.Type == Ms2.Ui.RideOff.TypeBattle && movie != null && !state.Dead && Survival
                && (GameOptions.Current?.StatusOption?.DisplayPartyHpGauge ?? true))
            {
                mountBar = new Ms2Godot.Net.PcHpBar(movie, u, this) { Ridee = true, Stretch = HpBarClip.StretchOf(true, true) };
                mountBar.SpawnShown(state.ActorHp.Cur, state.ActorHp.Max, false);
            }
        }
        if (mountBar == null) return;
        camera ??= GetViewport().GetCamera3D();
        Vector2? p = null;
        if (camera != null && (mount.EffectPoint("Eff_UI") ?? tag.Anchor) is { } at && !camera.IsPositionBehind(at))
            p = camera.UnprojectPosition(at) + new Vector2(0, (mount.Data.HpBarOffsetY + PcHpBarRules.SurvivalRaise + tag.HeightAdjust(at)) * u);
        mountBar.Update(p, culled: !mount.Shown);
    }

    /// <summary>Optional test override for <c>GameOptions.Current.StatusOption.DisplayMyHpGauge</c>; null reads the live option.</summary>
    public Func<bool> OptionOverride;

    public PlayerHpBar(UiAssets ui, ClientConstants constants, PlayerNameTag tag, Vector2 window)
    {
        Name = "PlayerHpBar";
        Layer = MovieLayerHost.WorldCanvasLayer(Ms2.Ui.CommonDepth.HpBar);
        MovieLayerHost.Bind(this, Ms2.Ui.CommonDepth.HpBar);     // CUIService::HideWorldUI loads the HP bar (0x4e36) into layer 3
        Offset = UiScale.MovieOrigin;
        this.tag = tag;
        offset = constants.Float("OffsetPcHpbar", 32);
        u = UiScale.For(window);
        try { movie = new UiMovie(ui, "uihpbar"); } catch (Exception e) { GD.PushWarning("player hp bar movie: " + e.Message); }
        clip = new HpBarClip(movie, u, this);
    }

    public PlayerHpBar() { }

    /// <summary>The own head HP bar option (<c>CGameOption::Status::DisplayMyHpGauge</c>, default false).</summary>
    bool OptionEnabled => OptionOverride != null
        ? OptionOverride()
        : GameOptions.Current?.StatusOption?.DisplayMyHpGauge ?? false;

    /// <summary>The underlying client state machine (for checks and diagnostics).</summary>
    public OwnHpBarState State => state;

    /// <summary>Whether the HP bar clip is currently drawn on screen.</summary>
    public bool Drawn => clip != null && clip.Drawn;

    /// <summary>The screen point of the last drawn frame; null before the first draw or after a field change.</summary>
    public Vector2? LastPoint { get; private set; }

    /// <summary>The frame rank last opened (1, or 100 with a PvP point).</summary>
    public int Rank => rank;

    /// <summary>
    /// The window was resized: the movie's new viewport scale (GFxManager::ResizeMovies, GFxMovie::vfunc_7,
    /// gfxmovie.cpp:146), kept alive with its state. The bar clip holds no text (RemoteCloseOutCheck.GlyphRescale), so there is no glyph to
    /// draw again: its shapes follow the clip's scale.
    /// </summary>
    public void Resize(Vector2 window)
    {
        u = UiScale.For(window);
        clip?.Rescale(u);
        mountBar?.Rescale(u);
    }

    /// <summary>CSceneStateGame::OnPlayArcade mode 0 (scenestategame.cpp:8246): RefreshHpBar(pPC->GetObjectId()) on UIHpBar (0x4e36).</summary>
    public void RefreshForArcade()
    {
        state.Reset();
        clip?.Hide();
    }

    /// <summary>The field was swapped under the HUD (HudScene.SwapField): release the old MyPC's HP bar entity
    /// (PCBase::vfunc_16 @0x14166b9e0 -&gt; RefreshHpBar -&gt; UIHpBar::Entity::vfunc_4) and drop the old camera.</summary>
    public void FieldChanged()
    {
        camera = null;
        rank = 1;
        LastPoint = null;
        DropMountBar();
        state.Reset();
        clip?.Hide();
    }

    /// <summary>PC::vfunc_10 (@0x141651370, pc.cpp:807-809): on spawn, a hurt PC's bar is made active (not shown) when
    /// DisplayMyHpGauge is on; battle stance and dead flag from FieldAddUser are recorded.</summary>
    public void Spawn(long cur, long max, bool inBattle = false, bool isDead = false) =>
        state.Spawn(cur, max, inBattle, isDead, OptionEnabled, Survival);

    /// <summary>MyPC::vfunc_66 -&gt; PC::vfunc_66 (@0x1416544f0, pc.cpp:1253): battle stance changed (on or off), calling
    /// PCBase::UpdateHpBar(false).</summary>
    public void Stance(bool battle) => state.Stance(battle, OptionEnabled);

    /// <summary>CSceneStateGame::OnStat (@0x1417176b0, scenestategame.cpp:9440-9442) -&gt; PCBase::vfunc_74 -&gt;
    /// UIHpBar::Entity::FUN_141992230 (@0x141992230, uihpbar.cpp:274-304) for the own PC.</summary>
    public void Stat(long cur, long max)
    {
        mountBar?.Stat(cur, max);
        state.Stat(cur, max, OptionEnabled);
    }

    /// <summary>MyPC::vfunc_112 (@0x1415231f0, mypc.cpp:4912-4931) overrides PCBase::vfunc_112 without touching the own
    /// HP bar; kept as a no-op so callers cannot mistake it for PCBase::vfunc_112.</summary>
    public void Hit(bool byLocalPlayer) => state.Hit();

    /// <summary>PCBase::FUN_14166ce50 (pcbase.cpp:1262): dead flag updated on DeadUser / Revival / FieldAddUser.</summary>
    public void Died(bool isDead) => state.Died(isDead);

    public override void _Process(double delta)
    {
        TickMountBar();
        if (!state.Active) return;                                    // UIHudEntity::vfunc_15 (uihudentity.cpp:375): skip when m_4c == 0
        double real = GameClock.Real(delta);                          // UIHpBar runs on real time (GetTickCountMs2), not GameTimeClock
        bool optionOn = OptionEnabled;
        if (!optionOn) { state.ShouldDraw(real, false); clip?.Hide(); return; }
        var ride = tag?.Ride;
        bool hasPoint = HasPvpPoint != null && HasPvpPoint();
        bool survival = Survival;
        if (!state.ShouldDraw(real, optionOn, ride is { NameTagHide: true }, hasPoint,
                tag?.BuffHidden == true, tag?.BarCulled == true, tag?.InObserver == true,
                survivalHidden: survival ? tag?.AnyHidden == true : null))
        {
            clip?.Hide();
            return;
        }
        camera ??= GetViewport().GetCamera3D();
        if (camera == null || tag?.Anchor is not { } anchor || camera.IsPositionBehind(anchor))
        {
            clip?.Hide();
            return;
        }
        var p = camera.UnprojectPosition(anchor);
        clip.Stretch = HpBarClip.StretchOf(survival, false);
        p.Y += (offset + (survival ? PcHpBarRules.SurvivalRaise : 0) + tag.HpBarOffset + (ride?.HpBarOffsetY ?? 0) + tag.HeightAdjust(anchor)) * u;   // + Ridee::GetHpBarOffsetY (pcbase.cpp:2327-2334)
        if (state.Dirty && state.Period > 0) state.RestartTimer();   // vfunc_6 restarts the timer when it redraws the width
        if (clip.NeedsOpen) rank = PcHpBarRules.Rank(hasPoint);      // FUN_141992680 runs at open (vfunc_5) only
        bool dirty = state.Dirty;
        clip.Draw(p, rank, true, state.Cur, state.Max, ref dirty);   // SetPositionFloat: the origin is not snapped to whole pixels
        state.Dirty = dirty;
        LastPoint = p;
    }
}
