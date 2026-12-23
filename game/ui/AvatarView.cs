using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;

namespace Ms2Godot.Ui;

/// <summary>
/// The character window's paper doll: the movie's loadRenderTarget loads "img://&lt;movie&gt;:avatar/&lt;w&gt;/&lt;h&gt;"
/// (the m_mouseArea size) into m_renderTarget, which UIMyInfoDialog::vfunc_25 (@0x141a5d0c0) fills with a UIModelView
/// over the window's UIAvatarPC.
/// <list type="bullet">
/// <item>Model: the same build as the face portrait (<see cref="Look.PlayerLook"/>), lit by its own dimmed pair
/// (<see cref="PortraitView.OwnLights"/>), in its idle (Idle_A).</item>
/// <item>Camera (vfunc_25's ApplyCharCamera): the target 65 above the avatar, the eye 190 in front of it on the x axis,
/// the zoom between 300 (min distance) and 150 (max distance) in 5 steps (<see cref="AvatarZoom"/>). The frustum is
/// 0.5 x (w, h) / max(w, h) at near 10, far 100000, so the vertical field of view is 2 atan(0.5 h / max(w, h)).</item>
/// <item>Turning (<see cref="AvatarControl"/>): FromEulerAnglesXYZ of the avatar's angles about the pivot, the avatar
/// position raised to its bound's centre but at most 25 above Eff_Body (vfunc_13).</item>
/// <item>Re-dress: a live session's put-on / put-off (MyCharacter's equip lists replaced, CSceneStateGame::OnItemPutOn /
/// OnItemPutOff) builds the model again from the new lists, keeping the turn and the zoom.</item>
/// <item>Emotion (the skill preview's, <see cref="PlayEmotion"/>): the body's emotion sequences, made at the first emotion, and
/// the face item's emotion group, put on with the dress (its rest face shows at once); <see cref="PreviewEmotion"/> runs the
/// states.</item>
/// </list>
/// </summary>
public sealed partial class AvatarView : Node
{
    /// <summary>
    /// What a model view's camera draws. The client marks a model view's roots unlightable (SetUnlightable,
    /// unit_141567000.cpp:679-687): its shimmer pass skips those (unit_14150c5e0.cpp:104-105), so no haze; and so does the
    /// glow click's material swap (MS2MaterialSwapProcessor FUN_1414cfce0, ms2materialswapprocessor.cpp:96-117), which runs
    /// on the main view only (PostProcessingService::CreateGlowClick @0x1416a92e0): no glow pass twin draws in a model view
    /// (a model built while a field wants the glow pass has them, ModelBuilder.AddGlowTwin).
    /// </summary>
    public const uint ModelViewMask = (~Field.ShimmerLayer & GlowPass.MainMask) | WindowLayer;

    /// <summary>The cull mask bit of a model view's camera: through it the effect and line shaders light by the view's own
    /// pair instead of the field's (WINDOW_LAYER, EffectInstance's LightDecl and line_lit). No mesh has the bit.</summary>
    public const uint WindowLayer = 1u << 22;

    const float Near = 10f, Far = 100000f, TargetHeight = CharTargetHeight, EyeDistance = 190f;
    /// <summary>The character camera's target height above the feet (the target a <c>targetDrop</c> is measured from).</summary>
    public const float CharTargetHeight = 65f;
    const float MinDistance = 300f, MaxDistance = 150f, ZoomSpeed = 700f, PivotRaise = 25f;
    const int ZoomSteps = 5;

    SubViewport view;
    Camera3D camera;
    Node3D copy;
    float pivot;
    AvatarControl control;
    AvatarZoom zoom;
    float minDistance = MinDistance;
    float modelScale = 1f, targetHeight = TargetHeight, eyeDistance = EyeDistance;
    Func<IReadOnlyList<Ms2.Net.Packets.EquipItem>, IReadOnlyList<Ms2.Net.Packets.EquipItem>> dress;
    bool redrawQueued;
    PackSet packs;
    string nifXml;
    object dressedWith;
    Ms2.Net.Packets.MyCharacter me;
    Ms2Godot.Net.LiveSession live;      // the own avatar's session, for its gem transparency changes
    Ms2Godot.Net.CharacterLook otherLook;
    Ms2.Net.Packets.SkinColor? skinOverride;
    int currentPose;
    AnimationPlayer anim;
    ModelBuilder builder;
    ModelData md;
    string bodyDir;
    // the emotion part, null until the first PlayEmotion (and again after a re-dress)
    PreviewEmotion emotion;
    /// <summary>The emotion's state and paramStr ("-" before the first), for the scripted live run.</summary>
    public string EmotionState => emotion == null ? "-" : $"state {emotion.State:x} anim {emotion.Anim}";
    Movement.ActionAnims anims;
    FaceEmotion face;
    string playing;                    // the sequence the emotion part played last ("idle" after StateIdle)
    double clock;                      // the view's own ms clock for the face
    readonly Ms2.Net.Replay.TextKeyReader keyRead = new();

    /// <summary>Whether the copy's weapons sit in its hands now (the weapon rig's state); false without a weapon.</summary>
    public bool WeaponsHeld => Ms2Godot.Net.EquipApplier.RigOf(copy)?.WeaponsHeld ?? false;
    /// <summary>The face's rest expression ("default", "defaultBattle"), "-" with no face (a look without a face item).</summary>
    public string FaceRest => face?.Rest ?? "-";
    /// <summary>The sequence key the body plays now, "-" before one played.</summary>
    public string PlayingSequence => playing ?? "-";

    /// <summary>The render target the movie shows.</summary>
    public Texture2D Image => view?.GetTexture();

    bool modelHidden;

    /// <summary>Whether the copy is drawn: a window whose one render target shows several models (the item design dialog's
    /// model radios) hides it while another model is shown. A rebuilt copy keeps the setting.</summary>
    public bool ModelShown
    {
        get => !modelHidden;
        set { modelHidden = !value; if (copy != null) copy.Visible = value && !tombHides; }
    }

    /// <summary>The drawn copy's turn (its basis); null before the model is made.</summary>
    public Basis? CopyBasis => copy?.Basis;

    static bool scriptsRegistered;

    /// <summary>Makes and frees one of each model preview view once per session, on the main thread behind the field's
    /// loading screen. The first instance of a C# node type pays the engine's script registration for that type
    /// (ScriptManagerBridge.GetOrLoadOrCreateScriptForType reads its methods, properties and signals by reflection); the
    /// first window with a model preview (the character window) paid it in its open.</summary>
    internal static void RegisterScripts()
    {
        if (scriptsRegistered) return;
        scriptsRegistered = true;
        new AvatarView().Free();
        new PetAvatarView().Free();
        new RideeAvatarView().Free();
        new CubeAvatarView().Free();
    }

    /// <summary>The "avatar/&lt;w&gt;/&lt;h&gt;" size of a render target url, or null.</summary>
    public static Vector2I? SizeOf(string url)
    {
        int i = url.IndexOf(":avatar/", StringComparison.OrdinalIgnoreCase);
        if (i < 0) return null;
        var p = url[(i + 8)..].Split('/');
        return p.Length >= 2 && int.TryParse(p[0], out int w) && int.TryParse(p[1], out int h) && w > 0 && h > 0
            ? new Vector2I(w, h) : null;
    }

    /// <summary>The view for <paramref name="control"/>'s avatar at <paramref name="size"/>, or null when the model cannot
    /// be built. The node has to stay in the tree to render.</summary>
    /// <param name="minDistance">The farthest the camera zooms out (the character window's 300; the shop preview's 1000).</param>
    /// <param name="dress">Changes the items the model is dressed in (the shop preview's items over the player's own); null: as they are.</param>
    /// <param name="stepsDone">The zoom steps the camera starts out from the eye (m_nStepsDone; the skill preview's 2).</param>
    /// <param name="other">Another character's look (the closing photo's copy of a party member): it is built from that and does not follow the own look's changes.</param>
    /// <param name="modelScale">The body's scale multiplier (an additional effect's motion scale on the avatar, the Mushking skin preview's 0.5); 1: as is.</param>
    /// <param name="targetDrop">How far the camera's target sits below the character camera's (the Mushking skin preview's 30;
    /// negative raises it: the merat preview's UgcshopCharCameraLookat z 70 is -5).</param>
    /// <param name="eyeDistance">The eye's start distance from the target (the merat preview's |UgcshopCharCameraPos|, 220); 0: the
    /// character camera's 190.</param>
    public static AvatarView Create(PackSet packs, string nifXml, Vector2I size, AvatarControl control,
        float minDistance = MinDistance, Func<IReadOnlyList<Ms2.Net.Packets.EquipItem>, IReadOnlyList<Ms2.Net.Packets.EquipItem>> dress = null,
        int stepsDone = 0, Ms2Godot.Net.CharacterLook other = null, float modelScale = 1f, float targetDrop = 0f, float eyeDistance = 0f)
    {
        if (string.IsNullOrEmpty(nifXml) || control == null) return null;
        var av = new AvatarView { Name = "AvatarView", control = control, packs = packs, nifXml = nifXml, dress = dress, minDistance = minDistance, otherLook = other,
            modelScale = modelScale > 0f ? modelScale : 1f, targetHeight = TargetHeight - targetDrop,
            eyeDistance = eyeDistance > 0f ? eyeDistance : EyeDistance };
        av.zoom = new AvatarZoom(av.eyeDistance, minDistance, MaxDistance, ZoomSpeed, ZoomSteps, stepsDone);
        av.dressedWith = av.Worn();
        if (!av.BuildModel(packs, nifXml, size)) { av.QueueFree(); return null; }
        control.Turned += av.Turn;
        control.Zoom += av.StartZoom;
        control.CameraReset += av.ResetZoom;
        control.PoseChanged += av.SetPose;               // UIAvatarPC::vfunc_27's OnAvatarClickPose / OnAvatarSkinColor
        control.SkinColorChanged += av.SetSkinColor;
        if (other == null && Ms2Godot.Net.LiveSession.Active && Ms2Godot.Net.LiveSession.Instance.Me is { } me)
        {
            av.me = me;
            me.Changed += av.Redress;
            av.live = Ms2Godot.Net.LiveSession.Instance;
            av.live.OwnGemHiddenChanged += av.Redress;   // the own gems worn on the avatar too (uimyinfodialog.cpp:562-579)
        }
        av.Turn();
        av.Place();
        return av;
    }

    bool BuildModel(PackSet packs, string nifXml, Vector2I size)
    {
        try
        {
            view = new SubViewport
            {
                Size = size, TransparentBg = true, OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
            };
            AddChild(view);
            AlphaSortGuard.Attach(view);
            Dress(packs, nifXml);
            float fov = 2f * MathF.Atan(0.5f * size.Y / Math.Max(size.X, size.Y));
            camera = new Camera3D
            {
                Fov = Mathf.RadToDeg(fov), Near = Near, Far = Far, KeepAspect = Camera3D.KeepAspectEnum.Height, Current = true,
                Compositor = Ms2Bloom.GammaOut(),   // character_lit writes gamma values
                CullMask = ModelViewMask,   // unlightable model view: no haze, no glow pass twins
            };
            view.AddChild(camera);
            return true;
        }
        catch (Exception ex) { GD.PushWarning("avatar view: " + ex.Message); return false; }
    }

    /// <summary>The model in the player's current look (<see cref="Look.PlayerLook"/>), in its idle, lit, with its pivot.</summary>
    void Dress(PackSet packs, string nifXml)
    {
        builder = ModelBuilder.Ui(packs, nifXml);
        dressedItems = null;
        var listed = dress;
        (var visual, anim, md, bodyDir) = Look.PlayerLook.Build(builder, packs, items => dressedItems = listed != null ? listed(items) : items, otherLook, skinOverride);
        copy = visual;
        copy.Visible = !modelHidden;
        emotion = null; anims = null; face = null; faceGroup = null; playing = null; instrument.Exit(); instrumentFxBacking?.Drop(); DropInstrumentModels(false); DropGem(false);
        view.AddChild(copy);
        // the face item's rest face at once, as the client puts the group on with the face item (CEquipItem::FUN_1411dd150,
        // equipitem.cpp:472-480: PCBase::FUN_14166f380 for the avatar pc too); without it the face mesh shows its own default
        // texture until the first emotion
        EnsureFace(false);
        if (anim.HasAnimation("idle")) anim.Play("idle");     // Idle_A
        PortraitView.OwnLights(copy, PortraitView.ModelViewLightDir);
        pivot = PivotHeight(copy);
    }

    /// <summary>The live equip lists the model was dressed from (replaced, not edited, on a put-on / put-off) and the own
    /// transparency gem's version (<see cref="Ms2Godot.Net.LiveSession.OwnGemHiddenVersion"/>).</summary>
    object Worn() => otherLook != null ? otherLook.Items : Ms2Godot.Net.LiveSession.Active && Ms2Godot.Net.LiveSession.Instance.Me is { } m
        ? (m.Equips, m.Outfit2, Ms2Godot.Net.LiveSession.Instance.OwnGemHiddenVersion) : null;

    /// <summary>The worn items changed (the shop preview's list): the model is built again once, on the main thread, keeping the turn and
    /// the zoom. Nothing is polled; an idle view costs no allocation. A burst of changes (a try-on and a MyCharacter change in one frame)
    /// is one rebuild.</summary>
    public void Refresh()
    {
        if (redrawQueued || !IsInstanceValid(this) || view == null) return;
        redrawQueued = true;
        Callable.From(() =>
        {
            redrawQueued = false;
            if (!IsInstanceValid(this) || view == null) return;
            try
            {
                var old = copy;
                Dress(packs, nifXml);
                old?.QueueFree();
                Turn();
                if (currentPose != 0) ApplyPose(currentPose);
                ReapplySkinPreview();
                MarkBuffsDirty();   // the new model's items: ClonePC::vfunc_151 again (AvatarView.Buffs)
                Refreshed?.Invoke();
            }
            catch (Exception ex) { GD.PushWarning("avatar view: refresh: " + ex.Message); }
        }).CallDeferred();
    }

    /// <summary>Raised after a <see cref="Refresh"/> built the model again (its emotion and instrument state start over).</summary>
    public event Action Refreshed;

    /// <summary>MyCharacter.Changed: a new model when the equip lists changed (on the main thread).</summary>
    void Redress()
    {
        var worn = Worn();
        if (Equals(worn, dressedWith)) return;
        dressedWith = worn;
        Refresh();
    }

    /// <summary>A wheel turn: the zoom starts (the handler is a method so the view can take it off again).</summary>
    void StartZoom(bool zoomIn) => zoom.Start(zoomIn);

    /// <summary>The zoom steps a camera reset starts out from (the merat preview's EquipPreview sets m_nStepsDone 2 for an
    /// action or score item, :5150-5151); null: none, as ItemPreview::ResetCamera.</summary>
    public Func<int> StepsDoneOnReset;

    /// <summary>ItemPreview::ResetCamera (itempreview.cpp:489-509): the zoom again from the eye, from
    /// <see cref="StepsDoneOnReset"/>'s steps.</summary>
    void ResetZoom()
    {
        zoom = new AvatarZoom(eyeDistance, minDistance, MaxDistance, ZoomSpeed, ZoomSteps, StepsDoneOnReset?.Invoke() ?? 0);
        if (camera != null) Place();
    }

    /// <summary>The bound's centre height, at most <see cref="PivotRaise"/> above Eff_Body.</summary>
    static float PivotHeight(Node3D root)
    {
        Aabb? box = null;
        Walk(root);
        float h = box is { } b ? b.GetCenter().Y : 0f;
        var sk = root.GetNodeOrNull<Skeleton3D>($"Model/{ModelBuilder.SkeletonName}");
        int body = sk?.FindBone("Eff_Body") ?? -1;
        if (body >= 0)
        {
            float cap = (Rel(sk, root) * sk.GetBoneGlobalRest(body)).Origin.Length() + PivotRaise;
            if (h > cap) h = cap;
        }
        return h;

        void Walk(Node n)
        {
            if (n is MeshInstance3D mi && mi.Mesh != null)
            {
                var a = Rel(mi, root) * mi.GetAabb();
                box = box is { } b ? b.Merge(a) : a;
            }
            foreach (var c in n.GetChildren()) Walk(c);
        }
    }

    /// <summary>A node's transform in <paramref name="root"/>'s space (the view is built before it enters the tree).</summary>
    static Transform3D Rel(Node3D n, Node3D root)
    {
        var t = Transform3D.Identity;
        for (Node c = n; c != null && c != root; c = c.GetParent())
            if (c is Node3D c3) t = c3.Transform * t;
        return t;
    }

    /// <summary>vfunc_13: R = FromEulerAnglesXYZ(angles), translate = pivot - R pivot; a scaled body (s) turns about its scaled
    /// pivot: x -> R s x + (s p - R s p).</summary>
    void Turn()
    {
        var g = control.GodotRotation();
        var r = new Basis(new Vector3((float)g[0], (float)g[3], (float)g[6]), new Vector3((float)g[1], (float)g[4], (float)g[7]),
                          new Vector3((float)g[2], (float)g[5], (float)g[8]));
        if (TurnMount(r)) return;   // riding: the drag turns the mount (UIAvatarPC::vfunc_23 is the ridee)
        var p = new Vector3(0, pivot, 0);
        if (modelScale != 1f) r = r.Scaled(new Vector3(modelScale, modelScale, modelScale));
        copy.Transform = new Transform3D(r, p * modelScale - r * p);
    }

    /// <summary>The camera at the zoom's distance on the +x axis, looking at the target.</summary>
    void Place()
    {
        var target = new Vector3(0, targetHeight, 0);
        camera.LookAtFromPosition(target + new Vector3(zoom.Distance, 0, 0), target, Vector3.Up);
    }

    long Ms => (long)clock;

    /// <summary>
    /// The emotion of <paramref name="row"/> on the avatar (UIAvatarPC::FUN_1418bce80, uiavatarbase.cpp:1509, from the skill
    /// preview): the first one loads the body's sequence list (<see cref="Movement.ActionAnims.Body"/>, no movement table) and
    /// the face item's emotion group (<see cref="Look.FaceTexture.For"/>), then <see cref="PreviewEmotion.Enter"/>.
    /// </summary>
    public void PlayEmotion(SkillData row)
    {
        if (copy == null || anim == null || row == null) return;
        EndItemActions();              // the emotion's state change leaves the ride and the glide (vfunc_59)
        DropGem(true);
        LeaveInstrument();
        if (emotion == null)
        {
            anims ??= Movement.ActionAnims.Body(packs, builder, md, anim, bodyDir);
            var group = EnsureFace(false);
            emotion = new PreviewEmotion
            {
                Animation = (n, k) => EmotionCast.Animation(group, n, k),
                Play = PlaySequence,
                Face = n => face?.Play(n, false, Ms),
                FaceRest = () => face?.ToRest(true, Ms),
                Idle = () => { if (anim.HasAnimation("idle")) { anim.Play("idle"); playing = "idle"; } },
            };
        }
        emotion.Enter(row);
    }

    readonly Ms2.Net.Replay.PlayInstrumentState instrument = new();

    /// <summary>
    /// AvatarPC::PlayInstrument (@0x1409f4620, avatarpc.cpp:544-559, from UIAvatarPC::FUN_1418bcfc0 of an instrument item's preview):
    /// StatePlayInstrument at its idle sub 0x7d (its ready sequence), then FUN_14166cc40(0x7f) = vfunc_2(0x7f), the solo score
    /// sub: the instrument row's play-idle sequence, and at every end of it PlayStateAnimation's random level (mastery grade 1, as
    /// a remote PC's). The same entry again does nothing (the state already plays this instrument).
    /// </summary>
    public void PlayInstrument(int itemId, Ms2.Ui.InstrumentTable.Instrument? row, Func<string, string> commonResource = null)
    {
        if (copy == null || anim == null || row is not { } d) return;
        if (instrument.Active && instrument.InstrumentId == d.Id) return;
        EndItemActions();              // the instrument's state change leaves the ride and the glide
        DropGem(true);
        emotion = null;                // the state change leaves the emotion it played
        instrumentFx.Drop();
        anims ??= Movement.ActionAnims.Body(packs, builder, md, anim, bodyDir);
        EnsureFace(false);
        string first = instrument.Enter(itemId, d.Id,
            new Ms2.Net.Replay.InstrumentAnimations(d.AnimationReady, d.AnimationPlayIdle, d.AnimationPlayLevel1, d.AnimationPlayLevel2, d.AnimationPlayLevel3, d.AnimationPlayLevel4),
            System.Numerics.Vector3.Zero);
        EnterInstrumentModels(itemId, d.EquipItemId, d.Asset);
        // the enter starts START_MUSIC (CommonResource +0x588; kept here, the preview has no fire and forget), then FUN_140ddfc00 runs for sub 0x7d
        // and again for 0x7f (its state effect and the row's effect; the ready effect of 0x7d is replaced at once, so only the 0x7f pair stays)
        instrumentFx.CommonResource = commonResource;
        instrumentFx.Enter(new Ms2.Net.Replay.InstrumentEffectRow(d.IsExpensive, d.ReadyEffect, d.PlayEffect), keepStart: true);
        string sub = instrument.SetSub(Ms2.Net.Replay.PlayInstrumentState.SubScore);
        instrumentFx.SubChanged(Ms2.Net.Replay.PlayInstrumentState.SubScore);
        PlaySequence(string.IsNullOrEmpty(sub) ? first : sub, true);
    }

    IReadOnlyList<Ms2.Net.Packets.EquipItem> dressedItems;   // the items the model was dressed in (Build's list after the dress callback)
    int heldInstrument;                                       // the instrument item worn on layer 5 now, 0 for none
    int instrumentModel;                                      // the row's asset model in the effect layer, 0 for none

    /// <summary>
    /// The instrument's own models of StatePlayInstrument::vfunc_4 (@0x140dde460, stateplayinstrumentdata.cpp:247-316), after
    /// the last instrument's are taken off as its exit does (vfunc_5 @0x140ddf110, :337-354: the asset model detached, the item
    /// taken off by PC::vfunc_128). An item with an ItemPreset (the guitar 34000002's tool itemPreset 19100001) is put on as a
    /// Variant 5 item, PC::vfunc_127 (:302-316): the held item's model in its first group's slot in place of the worn weapon
    /// (EquipApplier's held item); data whose instrument items name no preset holds the row's equipItemId (<see cref="Net.HeldTool"/>).
    /// A row asset that is a nif hangs under the avatar's own root (:282-298). A kfm asset (the harps) is an entity of its own in
    /// the field world, which an AvatarPC owner leaves hidden (property 0xa0b6b179 set false, :262-266): none in the window.
    /// </summary>
    void EnterInstrumentModels(int itemId, int equipItemId, string asset)
    {
        DropInstrumentModels(true);
        if (copy == null) return;
        // the held item: the item with a preset, else the row's equipItemId (data whose items name no preset, Net.HeldTool)
        var (heldId, heldSlot) = Net.HeldTool.Instrument(Net.HeldTool.Tables(packs), itemId, equipItemId);
        if (heldId != 0 && dressedItems != null && HoldOn(
                new Ms2.Net.Packets.EquipItem { Id = heldId, Slot = heldSlot, Amount = 1, Variant = 5 }))
            heldInstrument = heldId;
        if (!string.IsNullOrEmpty(asset) && !asset.EndsWith(".kfm", StringComparison.OrdinalIgnoreCase))
        {
            try { instrumentModel = EffectLayer().HangModel(asset.Replace('\\', '/').ToLowerInvariant(), copy); }
            catch (Exception ex) { GD.PushWarning($"avatar view: instrument model {asset}: {ex.Message}"); }
        }
    }

    /// <summary>The avatar dressed with <paramref name="held"/> in its hand, or without it for null: the slot's model is built
    /// anew, so it takes the view's lights as the first build did.</summary>
    bool HoldOn(Ms2.Net.Packets.EquipItem held)
    {
        if (!Look.PlayerLook.HoldOn(copy, dressedItems, held)) return false;
        PortraitView.OwnLights(copy, PortraitView.ModelViewLightDir);
        return true;
    }

    /// <summary>The instrument state left for another state (vfunc_5): its held item, row model and kept effects go.</summary>
    void LeaveInstrument()
    {
        instrument.Exit();
        instrumentFxBacking?.Drop();
        DropInstrumentModels(true);
    }

    /// <summary>StatePlayInstrument::vfunc_5's take-off (stateplayinstrumentdata.cpp:337-354): the asset model goes and the
    /// held instrument item comes off (<paramref name="redress"/>; a model built again has neither).</summary>
    void DropInstrumentModels(bool redress)
    {
        if (instrumentModel != 0) { effects?.FadeOut(instrumentModel, 0); instrumentModel = 0; }
        if (heldInstrument != 0 && redress && copy != null && dressedItems != null) HoldOn(null);
        heldInstrument = 0;
    }

#if MS2_TESTHOOKS
    /// <summary>The item whose model the avatar's right hand has built now, 0 for none (for the checks).</summary>
    public int RightHandItem => Look.PlayerLook.BuiltItemOn(copy, Ms2.Net.Packets.EquipSlot.RH);
    /// <summary>The item whose model the avatar has built in <paramref name="slot"/> now, 0 for none (for the checks).</summary>
    public int BuiltItemIn(Ms2.Net.Packets.EquipSlot slot) => Look.PlayerLook.BuiltItemOn(copy, slot);
    /// <summary>The camera's distance from the target now (for the checks).</summary>
    public float CameraDistance => zoom?.Distance ?? 0f;
    /// <summary>The camera's target height (for the checks).</summary>
    public float CameraTargetHeight => targetHeight;
    /// <summary>The instrument state's held item put on now, 0 for none (for the checks).</summary>
    public int HeldInstrument => heldInstrument;
    /// <summary>Whether the instrument row's asset model hangs on the avatar now (for the checks).</summary>
    public bool InstrumentModelShown => instrumentModel != 0 && effects != null && effects.IsKept(instrumentModel);
    /// <summary>The sequences started so far and the length of the one playing (for the checks).</summary>
    public (int Plays, double Length) Sequences => (sequencePlays, playingLength);
    /// <summary>Whether an emotion plays, whether a glide is previewed or its effect kept, and the avatar's own transform
    /// (for the checks).</summary>
    public bool EmotionActive => emotion != null;
    public bool GlideActive => skin?.Gliding != null || glideEffect != 0;
    public Transform3D CopyTransform => copy?.Transform ?? Transform3D.Identity;
    /// <summary>The texture names the view's builders (the shared UI builder of the look, the effects' own of the hung
    /// models) have looked up so far and those found in no archive (for the checks: read before and after).</summary>
    public (int Looked, int Missed) TextureCounts =>
        (builder.TextureLookups + (effects?.Builder.TextureLookups ?? 0), builder.TextureMisses + (effects?.Builder.TextureMisses ?? 0));
#endif

    Ms2.Net.Replay.PlayInstrumentEffects instrumentFx => instrumentFxBacking ??= InstrumentFxInit();
    Ms2.Net.Replay.PlayInstrumentEffects instrumentFxBacking;
    /// <summary>The shared StatePlayInstrument effects on this preview avatar: the actor is the avatar, kind 3 (not the own PC,
    /// FUN_1417b8560 = 0), nobody's buddy (never muted), the kept ones removed in this view's effect layer.</summary>
    Ms2.Net.Replay.PlayInstrumentEffects InstrumentFxInit() => new()
    {
        Spawn = SpawnInstrumentEffect,
        Remove = id => effects?.FadeOut(id, 0),
        Layer = () => effects,
    };

    /// <summary>The instrument preview's effects alive now (for the checks): the START_MUSIC one-shot, the state effect and the row's.</summary>
    public (bool Start, bool State, bool Row) InstrumentEffectsAlive
    {
        get
        {
            var h = instrumentFx.Handles;
            return (effects != null && effects.IsKept(h.Start), effects != null && effects.IsKept(h.State), effects != null && effects.IsKept(h.Row));
        }
    }

    int SpawnInstrumentEffect(string path)
    {
        if (string.IsNullOrEmpty(path) || copy == null) return 0;
        try { return EffectLayer().SpawnOn(path, copy, Ms2.Audio.SoundMusicEffectState.CasterOtherPc); }
        catch (Exception ex) { GD.PushWarning($"avatar view: instrument effect {path}: {ex.Message}"); return 0; }
    }

    /// <summary>The state's effects stop (StatePlayInstrument exit).</summary>
    internal void StopInstrumentEffects(bool leaving = true) => instrumentFxBacking?.Drop();

    static readonly Func<int, int, int> InstrumentLevel = static (range, baseValue) => baseValue + (range <= 0 ? 0 : Random.Shared.Next(range));
    bool playingLoops;
    double playingLength;
    int sequencePlays;

    /// <summary>StatePlayInstrument::EndOfSequence (stateplayinstrumentdata.cpp:457-461): the next sequence once the playing one
    /// stopped or went into its next pass.</summary>
    void TickInstrument()
    {
        if (!instrument.Active || anim == null || anims == null) return;
        bool ended = !anim.IsPlaying();
        double pos = anim.CurrentAnimationPosition;
        if (!ended && playingLoops) ended = pos + 1e-4 < instrumentPos && instrumentPos <= playingLength + 1e-4;   // a looping pass wrapped
        instrumentPos = pos;
        if (!ended) return;
        string next = instrument.OnEndOfSequence(1, InstrumentLevel);
        if (!string.IsNullOrEmpty(next)) PlaySequence(next, false);
    }

    double instrumentPos;

    EmotionGroup faceGroup;

    /// <summary>The face item's emotion part, made with the dress (<see cref="Dress"/>): the rest face of the stance
    /// (PCBase::SetEmotion, FaceEmotion.SetBattle). A face made before keeps its own state. Returns the emotion group.</summary>
    EmotionGroup EnsureFace(bool inBattle)
    {
        if (face != null) return faceGroup;
        var (f, group) = Look.FaceTexture.For(copy, builder, packs, bodyDir == "male" ? 0 : 1);
        face = f;
        faceGroup = group;
        face?.SetBattle(inBattle, Ms);
        face?.SetGroup(group, Ms);
        return group;
    }

    /// <summary>
    /// The win pose, UIAvatarPC::FUN_1418bc790(14, 85) on a window avatar whose AvatarPC has m_nType 0 (UIAvatarPC(pc, false),
    /// avatarpc.cpp:379; the reward window and the closing photo): StateWaitingSelect::vfunc_2(0x55) (@0x1417ff6c0,
    /// statewaitingselect.cpp:126-131), whatever the own combat state: SetEmotion(1) puts the weapons in the hands (the state allows
    /// them, vfunc_15 :227-232) and the face in its battle rest, UpdateWeaponAction, PlayAnimationById(1) plays Attack_Idle_A behind
    /// the held weapon prefix (<see cref="WeaponStance.WinPose"/>), with the kf's own cycle.
    /// </summary>
    public void PlayWinPose()
    {
        if (copy == null || anim == null) return;
        var rig = Ms2Godot.Net.EquipApplier.RigOf(copy);
        rig?.SetState(true, true);
        Ms2Godot.Net.EquipApplier.SetBattleStance(copy, true);    // the items' battle idle effects (equipmodel.cpp:847)
        anims ??= Movement.ActionAnims.Body(packs, builder, md, anim, bodyDir);
        EnsureFace(true);
        face?.SetBattle(true, Ms);
        string held = rig != null && Ms2.Ui.Items.WeaponStance.HoldsWeapons(true, true, rig.RightHand) ? rig.Prefix : "";
        if (Ms2.Ui.Items.WeaponStance.WinPose(held, n => anims.Sequence(n) != null) is { } pose) PlaySequence(pose, false);
    }

    /// <summary>UIAvatarPC::FUN_1418bca10 (@0x1418bca10, uiavatarbase.cpp:997,1407) with FUN_141b6dea0 (@0x141b6dea0,
    /// util.cpp:245): applies the preview skin colours (packed ARGB 0xAARRGGBB) and rebuilds the preview copy.</summary>
    public void SetSkinColor(uint color0, uint color1)
    {
        skinOverride = PackedSkin(color0, color1);
        Refresh();
    }

    /// <summary>FUN_141b6dea0 (@0x141b6dea0, util.cpp:245) of the two colours a movie sends.</summary>
    internal static Ms2.Net.Packets.SkinColor PackedSkin(uint color0, uint color1)
    {
        var primary = new Ms2.Net.Packets.Rgba((byte)color0, (byte)(color0 >> 8), (byte)(color0 >> 16), 0xFF);
        var secondary = new Ms2.Net.Packets.Rgba((byte)color1, (byte)(color1 >> 8), (byte)(color1 >> 16), 0xFF);
        return new Ms2.Net.Packets.SkinColor(primary, secondary);
    }

    /// <summary>UIAvatarPC::SetPose / ApplyPose (@0x1418bd860 / @0x1418bcd80, uiavatarbase.cpp:1007,1471,1683;
    /// FUN_1418bca60 :1416; StateIdle stateidle.cpp:405): 0 = Idle_A, 1 = Idle_B, 2 = battle/win pose (state 0xe, 0x55),
    /// 3 = Emotion_MusicStart_A (state 1, 0x16).</summary>
    public void SetPose(int pose)
    {
        if (pose < 0) return;
        currentPose = pose;
        // the pose's state change (FUN_1418bc790 / FUN_1418bca60: vfunc_59 when the state differs, :1354-1373, :1416-1424) ends
        // the instrument, the emotion and the glide; a ride stays (the rider's pose)
        LeaveInstrument();
        emotion = null;
        if (skin is { Riding: false }) { skin.Tail(); StopGlideEffect(); }
        ApplyPose(pose);
    }

    void ApplyPose(int pose)
    {
        if (copy == null || anim == null) return;
        if (gemKind is FishingRods.GemType or SwimGems.GemType) DropGem(true);   // the pose's state change leaves the gem's state
        if (pose == 2) { PlayWinPose(); return; }
        var rig = Ms2Godot.Net.EquipApplier.RigOf(copy);
        rig?.SetState(false, false);
        Ms2Godot.Net.EquipApplier.SetBattleStance(copy, false);
        face?.SetBattle(false, Ms);
        if (pose == 1 || pose == 3)
        {
            anims ??= Movement.ActionAnims.Body(packs, builder, md, anim, bodyDir);
            string seq = pose == 1 ? "Idle_B" : "Emotion_MusicStart_A";
            if (PlaySequence(seq, true) != null) return;
        }
        if (anim.HasAnimation("idle")) { anim.Play("idle"); playing = "idle"; }
    }

    /// <summary>PCBase::PlayAnimation(name, 1, bForce, false) on the avatar: the kf's own cycle, from its start; without bForce
    /// the sequence playing now is left as it is.</summary>
    (double, int)? PlaySequence(string name, bool force)
    {
        string key = anims.Sequence(name);
        if (key == null || (!force && key == playing && anim.IsPlaying())) return null;
        anim.Play(key);
        anim.Seek(0, true);
        playing = key;
        keyRead.Restart();
        anims.Kf.TryGetValue(key, out var kf);
        var played = anim.GetAnimation(key);
        playingLoops = played.LoopMode == Godot.Animation.LoopModeEnum.Linear;
        playingLength = played.Length;
        instrumentPos = 0;
        sequencePlays++;
        return (played.Length, kf?.Cycle ?? 0);
    }

    /// <summary>The keys the played sequence passed since the last frame, to the face (PCBase::TextKeyEvent's emo_ branch,
    /// pcbase.cpp:1032-1039), as the own pc's.</summary>
    void FaceKeys()
    {
        if (face == null || playing == null || !anim.IsPlaying() || !anims.Kf.TryGetValue(playing, out var kf) || kf.TextKeys.Count == 0) return;
        double pos = anim.CurrentAnimationPosition;
        bool wrap = keyRead.Backwards(pos) && anim.GetAnimation(playing)?.LoopMode == Godot.Animation.LoopModeEnum.Linear;
        var sink = new FaceSink { Face = face, Ms = Ms };
        keyRead.Advance(kf.TextKeys, pos, wrap, ref sink);
    }

    struct FaceSink : Ms2.Net.Replay.ITextKeySink
    {
        public FaceEmotion Face;
        public long Ms;
        public bool Key(double time, string key) { Face.TextKey(key, Ms); return true; }
    }

    public override void _Process(double delta)
    {
        if (camera != null && zoom.Update((float)delta)) Place();
        TickSkinPreview();
        if (emotion == null && face == null && !instrument.Active && gemKind == 0) return;
        clock += delta * 1000;
        face?.Tick(Ms);                // the face before the states, as PCBase::vfunc_53
        emotion?.Tick(delta);
        FaceKeys();
        TickInstrument();
        TickGem();
    }

    public override void _ExitTree()
    {
        if (me != null) { me.Changed -= Redress; me = null; }
        if (live != null) { live.OwnGemHiddenChanged -= Redress; live = null; }
        EndSkinPreview();
        cloneBuffs?.ClearAll(); cloneSource = null;   // the cloned keep effects end with the avatar (ClearAll stops each one)
        instrument.Exit(); instrumentFxBacking?.Drop(); DropInstrumentModels(false); DropGem(false);   // the avatar leaves the tree playing: its state and kept effects end with it
        if (control == null) return;
        control.Turned -= Turn;
        control.Zoom -= StartZoom;
        control.CameraReset -= ResetZoom;
        control.PoseChanged -= SetPose;
        control.SkinColorChanged -= SetSkinColor;
    }
}
