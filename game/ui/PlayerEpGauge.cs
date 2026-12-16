using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The own PC's EP hexagon (UIEpProgress, the uiepprogress movie), run by <see cref="EpProgressController"/> on the HUD's
/// model, so the EP status event reaches it as it reaches the client's UIStatusEventListener.
/// <list type="bullet">
/// <item>Made per MyPC: MyPC::vfunc_88 (@0x141523670) makes it on first use, which is the own FieldAddUser
/// (scenestategame.cpp:11299), and starts it in mode 1; here the movie is made when the field's player is found and dropped
/// at a field swap (<see cref="FieldChanged"/>), as the old MyPC goes.</item>
/// <item>Layer: the ctor's LoadSwf(3), the HP bar's depth.</item>
/// <item>Each frame (UIPopupEntity::vfunc_15 @0x141a7cdf0) while it runs: the own tag's Eff_UI anchor projected in whole
/// twips at the movie scale, vfunc_59 (the PC's vfunc_89), FUN_1412762d0's pitch shift, and the own name tag's clip for
/// vfunc_53's place left of the name.</item>
/// <item>An EP ball pickup (scenestategame.cpp:2438-2446) calls <see cref="SetEp"/>.</item>
/// </list>
/// </summary>
public sealed partial class PlayerEpGauge : CanvasLayer
{
    readonly UiAssets assets;
    readonly UiModel model;
    readonly PlayerNameTag tag;
    MovieDialog movie;
    EpProgressController controller;
    Field field;
    Player player;
    Camera3D camera;
    Vector2 window;
    float u = 1;

    public PlayerEpGauge(UiAssets assets, UiModel model, PlayerNameTag tag, Vector2 window)
    {
        Name = "PlayerEpGauge";
        Layer = MovieLayerHost.WorldCanvasLayer(CommonDepth.HpBar);   // added after the own tag, so its anchor is this frame's
        MovieLayerHost.Bind(this, CommonDepth.HpBar);   // UIEpProgress's ctor: LoadSwf(3)
        Offset = UiScale.MovieOrigin;
        this.assets = assets;
        this.model = model;
        this.tag = tag;
        this.window = window;
        u = UiScale.For(window);
    }

    public PlayerEpGauge() { }

    /// <summary>The gauge of the current MyPC, null before the field's player is found or when the movie did not load.</summary>
    public EpProgressController Controller => controller;

    /// <summary>The window was resized: the movie laid out for it.</summary>
    public void Resize(Vector2 window)
    {
        this.window = window;
        u = UiScale.For(window);
        movie?.Relayout(window);
    }

    /// <summary>The field was swapped under the HUD: the old MyPC's gauge goes with it; the new field's player makes a new one.</summary>
    public void FieldChanged()
    {
        Drop();
        field = null; player = null; camera = null;
    }

    /// <summary>SetEp (@0x141931bd0) of the own gauge: an EP ball picked up, the EP plus the ball's.</summary>
    public void SetEp(long ep, long max) => controller?.SetEp(Clamp(ep), Clamp(max));

    static int Clamp(long v) => v > int.MaxValue ? int.MaxValue : v < int.MinValue ? int.MinValue : (int)v;

    void Drop()
    {
        if (movie == null) return;
        movie.Host.Unload();
        RemoveChild(movie);
        movie.QueueFree();
        movie = null;
        controller = null;
    }

    /// <summary>MyPC::vfunc_88: the gauge made and started in mode 1, its first EP the PC's current one (from m_e0 0).</summary>
    void Make()
    {
        var c = new EpProgressController
        {
            Enabled = () => GameOptions.Current.BattleOption.DisplayEpGauge,
            // GFxSceneService's sub scene: only the field's (0x620001d) shows it. The NPC talk, the cinematic key mode (0x6200041),
            // the beauty shop (0x620001f), UI hide (0x6200020, UISceneGame::vfunc_13 left Ctrl+T in HudScene.SceneHotkeys) and the
            // mini games' 0x6200022 (Mapleopoly and card reverse, uibluemarblegamedialog.cpp:192, uicardreversegamedialog.cpp:152) are
            // tracked here, and 0x6200086 (OnRequestFieldEnter, scenestategame.cpp:2360-2361, with DAT_143ab287c 0xd; LiveSession enters it, a talk,
            // cut scene or beauty shop replaces it).
            InFieldScene = () => MovieLayerHost.Layers.InFieldSubScene && Ms2Godot.Net.LiveSession.Instance?.Cinematic.KeyMode != true,
        };
        if (HudScene.GateTickMs != null) c.TickMs = HudScene.GateTickMs;
        try
        {
            movie = new MovieDialog(assets, c, model, window);
            AddChild(movie);
            controller = c;
        }
        catch (Exception e) { GD.PushWarning("ep gauge movie: " + e.Message); movie = null; return; }
        c.Start(1);
        c.OnStatus(StatusEvent.Ep);
    }

    public override void _Process(double delta)
    {
        if (player == null || field == null)
        {
            field ??= GetTree().GetFirstNodeInGroup(Field.Group) as Field;
            player ??= GetTree().GetFirstNodeInGroup(Player.Group) as Player;
            if (player == null || field == null) return;
            if (movie == null) Make();
        }
        var c = controller;
        if (c == null || !c.Active) return;           // vfunc_15: nothing while not started
        if (!IsInstanceValid(player)) { player = null; return; }
        camera ??= GetViewport().GetCamera3D();
        var o = c.Pc0;
        o.Present = camera != null && tag?.Anchor != null;
        o.Dead = Ms2Godot.Net.LiveSession.Instance?.Me.Dead == true;
        var f = new EpProgressController.Frame();
        if (o.Present && tag.Anchor is { } anchor && !camera.IsPositionBehind(anchor))
        {
            var p = camera.UnprojectPosition(anchor);
            f.Projected = true;
            f.X = (float)(Math.Floor(p.X / u * 20.0) / 20.0);
            f.Y = (float)(Math.Floor(p.Y / u * 20.0) / 20.0);
            f.Offset = tag.EntityOffset;
            f.Shift = tag.HeightAdjust(anchor);
            f.TagVisible = tag.TagVisible;
            f.TagPlaced = true;
            var at = tag.StagePosition;
            f.TagX = at.X; f.TagY = at.Y;
            f.TagTextWidth = tag.TextWidthCeil;
        }
        c.Process(f);
    }
}
