using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;

namespace Ms2Godot.Ui;

/// <summary>
/// The game menu's face portrait: UIGameMenuDialog.loadRenderTarget loads "img://&lt;movie&gt;:faceView/92/106" into
/// m_renderTarget. GFxImageLoader makes a 92 x 106 image for it and UIGameMenuDialog::vfunc_25 fills that with
/// CreatePortrait(92, 106, portrait PC, 0.9): a UIPortrait render view whose texture the image wraps (FUN_141ab7200).
/// <list type="bullet">
/// <item>Model: the PortraitPC, a copy of the player made by CreatePortraitPC when the own user is added. It has the
/// player's body, look and shown equipment, and stands in state 1 (StateIdle, sub state 1). Its bore idles run only for
/// MyPC, so it holds the IDLE sequence: Idle_A (table/pcactiondata.xml; the job groups only override BORE).</item>
/// <item>Camera (UIPortrait vfunc_15 / vfunc_2): frustum +-0.312384 x +-0.36397 at near 10, far 100000, so a 40 degree
/// vertical field of view. Each frame it looks from 130 units in front of the copy at its "Bip01 Head" position
/// raised by 25.</item>
/// <item>Target: RenderedTextureRenderClick clears to (0, 0, 0, 0) into a texture with alpha, so the movie's backdrop
/// shows around the model.</item>
/// </list>
/// The client's frustum is 0.312384 / 0.36397 wide for a 92 x 106 image, about 1.1% narrower than square pixels give.
/// So the view renders 91 x 106 at the same vertical field of view (91 / 106 x 0.36397 = 0.31247) and is drawn
/// stretched into the 92 x 106 image (<see cref="Image"/>) the movie's loader shows in m_renderTarget, under the movie's
/// mask.
/// </summary>
public sealed partial class PortraitView : Node
{
    const int ImageWidth = 92, ImageHeight = 106, RenderWidth = 91;
    const float Fov = 40f, Near = 10f, Far = 100000f, HeadRaise = 25f, Distance = 130f, LightDimmer = 0.9f;

    SubViewport view;
    Camera3D camera;
    Node3D copy;
    Skeleton3D skeleton;
    int head = -1;
    AnimationPlayer anim;
    PackSet packs;
    ModelBuilder builder;
    ModelData body;
    string bodyDir;
    Movement.ActionAnims anims;
    Look.FaceRest faceRest;
    readonly Ms2.Net.Replay.TextKeyReader keyRead = new();
    KfAnimation playingKf;       // the played sequence's kf (its text keys), null without one
    bool playingLoops;

    SubViewport image;

    /// <summary>The portrait PC's emotion (PCBase::m_unk_160 != 0): the battle stance OnUserBattle gives it with the own PC's
    /// (scenestategame.cpp:3283-3286, FUN_141bd3620).</summary>
    public bool InBattle { get; private set; }

    /// <summary>The sequence the stand plays now, "idle" for the bore-less Idle_A the view starts with.</summary>
    public string Playing { get; private set; } = "idle";

    /// <summary>The face's rest expression ("default", "defaultBattle"), "-" with no face part.</summary>
    public string FaceRestName => faceRest?.Face?.Rest ?? "-";

    /// <summary>Whether the copy's weapons sit in its hands now; false without a weapon.</summary>
    public bool WeaponsHeld => Ms2Godot.Net.EquipApplier.RigOf(copy)?.WeaponsHeld ?? false;

    /// <summary>The 92 x 106 image the movie loads as "img://&lt;movie&gt;:faceView/92/106".</summary>
    public Texture2D Image => image?.GetTexture();

    /// <summary>The portrait PC and its views, or null when the model cannot be built. The node has to stay in the tree
    /// for the views to render; it keeps its model across HUD rebuilds, as the client keeps the portrait PC (CreatePortraitPC
    /// runs when the own user is added), so its idle runs on.</summary>
    public static PortraitView Create(PackSet packs, string nifXml)
    {
        if (string.IsNullOrEmpty(nifXml)) return null;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var pv = new PortraitView { Name = "PortraitView" };
        if (!pv.BuildModel(packs, nifXml)) { pv.QueueFree(); return null; }
        pv.image = new SubViewport
        {
            Size = new Vector2I(ImageWidth, ImageHeight), TransparentBg = true, Disable3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
        };
        pv.image.AddChild(new Sprite2D
        {
            Texture = pv.view.GetTexture(), Centered = false, Scale = new Vector2((float)ImageWidth / RenderWidth, 1f),
            TextureFilter = CanvasItem.TextureFilterEnum.Linear,
        });
        pv.AddChild(pv.image);
        pv.SetBattle(Ms2Godot.Net.LiveSession.Instance?.SelfInBattle ?? false);
        GD.Print($"portrait: built in {sw.ElapsedMilliseconds} ms");
        return pv;
    }

    bool BuildModel(PackSet packs, string nifXml)
    {
        try
        {
            var builder = ModelBuilder.Ui(packs, nifXml);
            var (visual, anim, md, dir) = Look.PlayerLook.Build(builder, packs);
            this.anim = anim; this.packs = packs; this.builder = builder; body = md; bodyDir = dir;
            view = new SubViewport
            {
                Size = new Vector2I(RenderWidth, ImageHeight), TransparentBg = true, OwnWorld3D = true,
                RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
            };
            AddChild(view);
            AlphaSortGuard.Attach(view);
            copy = visual;
            view.AddChild(copy);
            camera = new Camera3D { Fov = Fov, Near = Near, Far = Far, KeepAspect = Camera3D.KeepAspectEnum.Height, Current = true, Compositor = Ms2Bloom.GammaOut(),   // character_lit writes gamma values
                CullMask = AvatarView.ModelViewMask | PortraitLayer };   // unlightable model view: no haze, no glow pass twins (AvatarView)
            view.AddChild(camera);
            skeleton = copy.GetNode<Skeleton3D>($"Model/{ModelBuilder.SkeletonName}");
            head = skeleton.FindBone("Bip01 Head");
            if (anim.HasAnimation("idle")) PlayKey("idle", "idle_a");     // Idle_A
            OwnLights(copy, PortraitLightDir);
            // the face item's rest face, which blinks as it does on every PC the client dresses (PCBase::FUN_14166f380)
            int wornFace = copy.HasMeta(Look.FaceTexture.FaceItemMeta) ? (int)copy.GetMeta(Look.FaceTexture.FaceItemMeta) : 0;
            faceRest = Look.FaceRest.Attach(copy, builder, packs, dir == "male" ? 0 : 1, wornFace);
            return head >= 0;
        }
        catch (Exception ex) { GD.PushWarning("portrait: " + ex.Message); return false; }
    }

    /// <summary>
    /// PCBase::SetEmotion on the portrait PC (pcbase.cpp:1268-1273, from OnUserBattle for the own PC): on a change PC::vfunc_66
    /// puts the weapons in the hands (the idle state allows them) and the items' battle effects on, and the face on its battle
    /// rest; StateIdle::vfunc_9 then plays the stand of the new emotion (PlayStandAnimation, stateidle.cpp:518-531): key 1
    /// (BATTLE_IDLE, Attack_Idle_A behind the held weapon's prefix) in battle, else key 0 (IDLE, Idle_A).
    /// </summary>
    public void SetBattle(bool on)
    {
        if (copy == null || anim == null || InBattle == on) return;
        InBattle = on;
        var rig = Ms2Godot.Net.EquipApplier.RigOf(copy);
        rig?.SetState(on, true);
        Ms2Godot.Net.EquipApplier.SetBattleStance(copy, on);
        faceRest?.Face?.SetBattle(on, (long)Time.GetTicksMsec());
        if (!on)
        {
            if (anim.HasAnimation("idle")) PlayKey("idle", "idle_a");
            return;
        }
        anims ??= Movement.ActionAnims.Body(packs, builder, body, anim, bodyDir);
        string held = rig != null && Ms2.Ui.Items.WeaponStance.HoldsWeapons(true, true, rig.RightHand) ? rig.Prefix : "";
        if (Ms2.Ui.Items.WeaponStance.WinPose(held, n => anims.Sequence(n) != null) is not { } name || anims.Sequence(name) is not { } key) return;
        PlayKey(key);
    }

    /// <summary>Plays a sequence from its start (PlayAnimation: the sequence's text keys are thrown from 0 again). The player's
    /// "idle" animation is the body's idle_a.kf (PlayerLook.Build), which <paramref name="kfName"/> names for its text keys.</summary>
    void PlayKey(string key, string kfName = null)
    {
        anim.Play(key);
        anim.Seek(0, true);
        Playing = key;
        keyRead.Restart();
        playingKf = (anims ??= Movement.ActionAnims.Body(packs, builder, body, anim, bodyDir)).KfOf(kfName ?? key);
        playingLoops = anim.GetAnimation(key)?.LoopMode == Godot.Animation.LoopModeEnum.Linear;
    }

    /// <summary>The keys the played sequence passed since the last frame, to the face: the emo_ branch of PCBase::TextKeyEvent
    /// (pcbase.cpp:1032-1039) on the portrait PC, whose body plays its stands like any PC's (the portrait is a PC, so the face
    /// the text keys change is the face item's rest face).</summary>
    void FaceKeys()
    {
        if (faceRest?.Face is not { } face || playingKf == null || playingKf.TextKeys.Count == 0 || !anim.IsPlaying()) return;
        double pos = anim.CurrentAnimationPosition;
        var sink = new FaceSink { Face = face, Ms = (long)Time.GetTicksMsec() };
        keyRead.Advance(playingKf.TextKeys, pos, playingLoops && keyRead.Backwards(pos), ref sink);
    }

    struct FaceSink : Ms2.Net.Replay.ITextKeySink
    {
        public Ms2.Ui.FaceEmotion Face;
        public long Ms;
        public bool Key(double time, string key) { Face.TextKey(key, Ms); return true; }
    }

    /// <summary>The own pc's face (ClonePC's source pc), null without a field: the emotes, hurt, stun and trigger faces it plays show
    /// on the portrait's too (<see cref="Ms2.Ui.FaceEmotion.Follow"/>).</summary>
    static Ms2.Ui.FaceEmotion OwnFace() => Ms2Godot.Net.LiveSession.Instance?.OwnPlayer is { } own && IsInstanceValid(own) ? own.FaceEmotion : null;

    void OnBattleStance(int id, int emotion)
    {
        if (id == Ms2Godot.Net.LiveSession.Instance?.SelfObjectId) SetBattle(emotion != 0);
    }

    /// <summary>The items the copy is dressed in again, with the held layer-5 item: the own PC's shown items (CollectShownItems,
    /// equipment.cpp:850, all six layers). Null: <see cref="Ms2Godot.Net.LiveSession.OwnShown"/>.</summary>
    public Func<(IEnumerable<Ms2.Net.Packets.EquipItem> items, Ms2.Net.Packets.EquipItem held)> Source;

    bool dirty;
    Ms2Godot.Net.LiveSession subscribed;

    /// <summary>The copies made since the view was built (<see cref="Recopy"/>).</summary>
    public int Recopies { get; private set; }

    /// <summary>
    /// ClonePC::FUN_1410873b0 (clonepc.cpp:420), m_b12f8: the next frame copies the source PC's items again. The PortraitPC sets
    /// it from its item event listeners (vfunc_21 / 22 / 24 / 25 / 30 / 31, portraitpc.cpp:275-309), the MyPC class event
    /// (vfunc_33, :184-189) and NotifyChangeActiveMyCodiTab (FUN_14169a710); OnSetCraftMode (scenestategame.cpp:7848-7850) and
    /// the beauty, dye and item edit pages' leave (uibeautyshopdialog.cpp:1797, uiitemcoloringdialog.cpp:672,
    /// uiitemeditdialog.cpp:473) call vfunc_149 directly. Here every change of the own body's items
    /// (<see cref="Ms2Godot.Net.LiveSession.OwnLookChanged"/>) marks it, and so does the end of such a page
    /// (<see cref="Ms2Godot.Net.LiveSession.OwnEditPageLeft"/>); a part dragged there does not until then.
    /// </summary>
    public void MarkDirty() => dirty = true;

    /// <summary>
    /// PortraitPC::vfunc_149 (@0x141699d60, portraitpc.cpp:145-174) from vfunc_53 while m_b12f8 (:240-244): the source PC's shown
    /// equips copied onto the portrait again (only the changed slots are rebuilt, <see cref="Look.PlayerLook.HoldOn"/>), the
    /// gem equipment copied (the own gem transparency is in the shown items), m_b12f8 cleared. The new models take the own
    /// lights, a changed face item its rest face, and in the battle stance the new weapons go to the hands with the stand of
    /// the new prefix.
    /// </summary>
#if MS2_TESTHOOKS
    /// <summary>The copy the view shows (the PortraitPC).</summary>
    public Node3D CopyForTests => copy;
    public Ms2.Ui.FaceEmotion FaceForTests => faceRest?.Face;
#endif

    void Recopy()
    {
        dirty = false;
        var (items, held) = Source != null ? Source() : Ms2Godot.Net.LiveSession.Instance?.OwnShown() ?? default;
        if (items == null || !Look.PlayerLook.HoldOn(copy, items, held)) return;
        Recopies++;
        OwnLights(copy, PortraitLightDir);
        faceRest?.Dress(Look.PlayerLook.FaceItemOn(copy));
        faceRest?.Face?.Follow(OwnFace(), true, (long)Time.GetTicksMsec());
        if (InBattle) { InBattle = false; SetBattle(true); }
    }

    public override void _EnterTree() => Subscribe(Ms2Godot.Net.LiveSession.Instance);

    public override void _ExitTree() => Subscribe(null);

    /// <summary>Listens to <paramref name="live"/>'s own PC (null: to none). A new session (a relog) is a new MyPC, whose
    /// OnAddUser makes the portrait anew (CreatePortraitPC): the copy is marked.</summary>
    void Subscribe(Ms2Godot.Net.LiveSession live)
    {
        if (subscribed == live) return;
        if (subscribed is { } old) { old.BattleStanceChanged -= OnBattleStance; old.OwnLookChanged -= MarkDirty; }
        subscribed = live;
        if (live == null) return;
        live.BattleStanceChanged += OnBattleStance;
        live.OwnLookChanged += MarkDirty;
        dirty = true;
    }

    /// <summary>The world direction UIPortrait::vfunc_14's directional light travels (uiportrait.cpp:129-142): it sets no
    /// rotation, and an NiDirectionalLight's world direction is its rotation's first column, (1, 0, 0) from the constructor
    /// (NiDirectionalLight.cpp:25, 34). Gamebryo's (x, y, z) is Godot's (x, z, -y).
    /// STILL-OPEN: the light is fixed in the portrait's world, so how it falls on the model follows the copy's rotation there;
    /// the copy here stands unrotated (facing the client's -y).</summary>
    internal static readonly Vector3 PortraitLightDir = new(1f, 0f, 0f);

    /// <summary>The bit the portrait's camera has beside <see cref="AvatarView.WindowLayer"/>: the effects on its copy take the
    /// directional light from <see cref="PortraitLightDir"/>, not from the paper doll's direction (PORTRAIT_LAYER,
    /// EffectInstance's LightDecl). No mesh has the bit.</summary>
    internal const uint PortraitLayer = 1u << 23;

    /// <summary>The world direction UIModelView::vfunc_14's directional light travels (uimodelview.cpp:292-316, the paper
    /// doll and the mount portrait): SetRotate(MakeXRotation(11.5) * MakeYRotation(68.9) * MakeZRotation(180)), whose first
    /// column (Foundation/efd/Win32/Matrix3_Win32.cpp:76-125) is (-0.360, -0.186, -0.914) in Gamebryo's (x, y, z), Godot's
    /// (x, z, -y). Both views hold the model in that world's frame.</summary>
    internal static readonly Vector3 ModelViewLightDir = new Vector3(-0.3600f, -0.9142f, 0.1860f).Normalized();

    /// <summary>
    /// UIPortrait::vfunc_14 lights the copy with its own pair, both dimmed by the 0.9 CreatePortrait passes: a directional
    /// light with diffuse and specular (1, 1, 1) and ambient (0, 0, 0), and an ambient light with ambient (1, 1, 1).
    /// vfunc_11 attaches only these two to the copy's roots, so no field light reaches it. The character light (types 1-3)
    /// takes its direction from the camera (SetSunDirection(camera direction) sets only the character light's constants,
    /// unit_14107ac30_tcreatecharinfo.cpp:264-284); types 0 and NiStandardMaterial meshes take the directional light's own
    /// world direction, <paramref name="sunDir"/> (<see cref="PortraitLightDir"/>, <see cref="ModelViewLightDir"/>).
    /// </summary>
    internal static void OwnLights(Node n, Vector3 sunDir)
    {
        const float dim = LightDimmer;
        // a shadow-only twin (ModelBuilder.Attached's caster) draws only into the shadow map, where the own lights do nothing:
        // it stays in its form, which declares no instance uniform
        if (n is GeometryInstance3D g && g.CastShadow != GeometryInstance3D.ShadowCastingSetting.ShadowsOnly && UsesCharacterShader(g))
        {
            ModelBuilder.UseInstanceParams(g);   // the own lights are instance uniforms of the INSTANCE_PARAMS form only
            g.SetInstanceShaderParameter("own_lights", 1f);
            g.SetInstanceShaderParameter("own_sun_dir", sunDir);
            g.SetInstanceShaderParameter("own_ambient", new Vector3(dim, dim, dim));
            g.SetInstanceShaderParameter("own_sun_color", new Vector3(dim, dim, dim));
            g.SetInstanceShaderParameter("own_sun_ambient", Vector3.Zero);
            g.SetInstanceShaderParameter("own_sun_specular", new Vector3(dim, dim, dim));
        }
        else if (n is GeometryInstance3D f && f.CastShadow != GeometryInstance3D.ShadowCastingSetting.ShadowsOnly)
            ModelBuilder.UseOwnLights(f, sunDir, dim);   // a preset furnishing's field meshes
        foreach (var c in n.GetChildren()) OwnLights(c, sunDir);
    }

    static bool UsesCharacterShader(GeometryInstance3D g)
    {
        if (g.MaterialOverride is ShaderMaterial o) return IsCharacter(o);
        if (g is not MeshInstance3D mi || mi.Mesh == null) return false;
        for (int i = 0; i < mi.Mesh.GetSurfaceCount(); i++)
            if ((mi.GetSurfaceOverrideMaterial(i) ?? mi.Mesh.SurfaceGetMaterial(i)) is ShaderMaterial sm && IsCharacter(sm)) return true;
        return false;
        static bool IsCharacter(ShaderMaterial m) => ModelBuilder.IsCharacterShader(m.Shader);
    }

    public override void _Process(double delta)
    {
        if (head < 0) return;
        if (Ms2Godot.Net.LiveSession.Instance != subscribed) Subscribe(Ms2Godot.Net.LiveSession.Instance);
        if (dirty) Recopy();
        FaceKeys();
        faceRest?.Face?.Follow(OwnFace(), false, (long)Time.GetTicksMsec());
        // UIPortrait::vfunc_2: target = head + (0, 0, 25), eye = target + forward * 130, looking at the target, Z up
        var target = (skeleton.GlobalTransform * skeleton.GetBoneGlobalPose(head)).Origin + new Vector3(0, HeadRaise, 0);
        var forward = copy.GlobalBasis.Z.Normalized();          // the model faces +Z (MS2 -Y)
        camera.LookAtFromPosition(target + forward * Distance, target, Vector3.Up);
    }
}
