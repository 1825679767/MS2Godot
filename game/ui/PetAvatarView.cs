using Godot;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Caster = Ms2.Audio.SoundMusicEffectState;

namespace Ms2Godot.Ui;

/// <summary>
/// The render target of a pet window's <see cref="PetPreviewAvatar"/> (UIAvatarPet::vfunc_28 @0x1418becb0: CreateModelView at
/// the target's size with the 0.9 light dimmer).
/// <list type="bullet">
/// <item>Model (AvatarPet::vfunc_62 @0x1409f8760, avatarpc.cpp:1150-1201): the kfm of the npc whose id is the pet row's code at
/// the npc's model scale (m_fScaleAC), at the origin, playing Idle_A (AvatarPet::vfunc_12 @0x1409f8c00), lit by its own pair
/// (<see cref="PortraitView.OwnLights"/>). A new row (<see cref="PetPreviewAvatar.Changed"/>) builds the model again in the
/// same render target.</item>
/// <item>Turning (UIAvatarBase::vfunc_19 / vfunc_20 through <see cref="AvatarControl"/>): FromEulerAnglesXYZ of the control's
/// angles on the model's root, starting at <see cref="PetPreviewAvatar.StartAngle"/>.</item>
/// <item>Camera (PetInfoPreview::vfunc_7 @0x140cbc010, tabcontentspetinfo.cpp:1063-1083): ApplyRideeCamera's target
/// (UgcshopRideeCameraLookat) and eye (the target plus UgcshopRideeCameraPos), the zoom along that line
/// (<see cref="AvatarZoom"/>) between the window's min and max distance at UgcshopRideeCameraZoomVelocity; the frustum
/// <see cref="RideeAvatar.Frustum"/> at near 10, far 100000.</item>
/// </list>
/// The npc's keepEffect stays on the model as on the field pet's (AvatarPet::FUN_1409f8e10, avatarpc.cpp:1225-1245), in an
/// effect layer of the view's own world that only an npc with one gets. Nothing runs per frame but a running zoom and that
/// effect's own parts.
/// </summary>
public sealed partial class PetAvatarView : Node
{
    const float Near = 10f, Far = 100000f;

    SubViewport view;
    Camera3D camera;
    Node3D turn;            // the root the control's angles turn; the model hangs under it at its own scale
    Mount mount;
    AvatarZoom zoom;
    Vector3 target, dir;
    float eye, zoomMin, zoomMax, zoomSpeed;
    int zoomSteps;
    PackSet packs;
    string nifXml;
    int keepEffect;

    /// <summary>The view's effect layer, null until an npc with a keepEffect is shown (for the checks).</summary>
    public WindowEffects Effects { get; private set; }

    /// <summary>The keepEffect's handle in <see cref="Effects"/>, 0 without one (for the checks).</summary>
    public int KeepEffect => keepEffect;

    /// <summary>The avatar the view draws.</summary>
    public PetPreviewAvatar Avatar { get; private set; }

    /// <summary>The npc id of the model built now, 0 without one.</summary>
    public int ModelNpc { get; private set; }

    /// <summary>The render target the movie shows.</summary>
    public Texture2D Image => view?.GetTexture();

    /// <summary>The camera's distance from the target, for the live check.</summary>
    public float Distance => zoom?.Distance ?? 0f;

    /// <summary>The turn root's basis, for the live check.</summary>
    public Basis Turn => turn?.Basis ?? Basis.Identity;

    /// <summary>The view of <paramref name="avatar"/> at <paramref name="size"/> with the camera of <paramref name="tables"/>'
    /// ridee constants and the window's zoom range; null without the nif description. The node has to stay in the tree to render.</summary>
    public static PetAvatarView Create(PackSet packs, string nifXml, GameTables tables, PetPreviewAvatar avatar, Vector2I size,
        float minDistance = PetPreviewAvatar.MinDistance, float maxDistance = PetPreviewAvatar.MaxDistance, int steps = PetPreviewAvatar.ZoomSteps)
    {
        if (string.IsNullOrEmpty(nifXml) || avatar == null || tables == null) return null;
        var v = new PetAvatarView { Name = "PetAvatarView", Avatar = avatar, packs = packs, nifXml = nifXml };
        v.view = new SubViewport
        {
            Size = size, TransparentBg = true, OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
        };
        v.AddChild(v.view);
        AlphaSortGuard.Attach(v.view);
        v.turn = new Node3D { Name = "Turn" };
        v.view.AddChild(v.turn);
        var (_, halfH) = RideeAvatar.Frustum(size.X, size.Y);
        v.camera = new Camera3D
        {
            Fov = Mathf.RadToDeg(2f * MathF.Atan(halfH)), Near = Near, Far = Far, KeepAspect = Camera3D.KeepAspectEnum.Height,
            Current = true, Compositor = Ms2Bloom.GammaOut(),   // character_lit writes gamma values
            CullMask = AvatarView.ModelViewMask,   // unlightable model view: no haze, no glow pass twins (AvatarView)
        };
        v.view.AddChild(v.camera);
        // the client's (x, y, z) is Godot's (x, z, -y); the actor is at the origin (CreateAvatarPet's vfunc_19(ZERO))
        var (lx, ly, lz) = tables.RideeCameraLookat;
        var (px, py, pz) = tables.RideeCameraPos;
        v.target = new Vector3(lx, lz, -ly);
        var offset = new Vector3(px, pz, -py);
        float distance = offset.Length();
        v.dir = distance > 0f ? offset / distance : Vector3.Right;
        (v.eye, v.zoomMin, v.zoomMax, v.zoomSpeed, v.zoomSteps) = (distance, minDistance, maxDistance, tables.RideeCameraZoomVelocity, steps);
        v.zoom = new AvatarZoom(distance, minDistance, maxDistance, v.zoomSpeed, steps);
        v.Build();
        avatar.Changed += v.Rebuild;
        avatar.Control.Turned += v.TurnModel;
        avatar.Control.Zoom += v.StartZoom;
        avatar.Control.CameraReset += v.ResetZoom;
        v.TurnModel();
        v.Place();
        return v;
    }

    /// <summary>The npc model of the avatar's row under the turn root, or none when the row's npc has no kfm in the packs.</summary>
    void Build()
    {
        StopKeepEffect();
        if (mount != null) { mount.Visual.QueueFree(); mount = null; }
        ModelNpc = 0;
        var row = Avatar.Row;
        if (row == null) return;
        var npc = World.FieldContents.Npcs(packs).Find((int)row.Id);    // FindNpcData(kPet->GetId())
        if (npc == null || string.IsNullOrEmpty(npc.Kfm)) return;
        try
        {
            mount = Mount.LoadKfm(packs, ModelBuilder.Ui(packs, nifXml), npc.Kfm, npc.Scale);
            turn.AddChild(mount.Visual);
            PortraitView.OwnLights(mount.Visual, PortraitView.ModelViewLightDir);
            ModelNpc = (int)row.Id;
        }
        catch (Exception ex)
        {
            GD.PushWarning($"pet avatar {row.Id}: {ex.Message}");
            mount = null;
        }
    }

    /// <summary>AvatarPet::vfunc_12 (@0x1409f8c00, avatarpc.cpp:1203-1213), once the model is in the tree: Idle_A looping and the
    /// npc's keepEffect.</summary>
    public override void _Ready() => Shown();

    void Shown()
    {
        if (mount == null || !IsInsideTree()) return;
        mount.PlaySequence("Idle_A");
        StartKeepEffect();
    }

    /// <summary>AvatarPet::FUN_1409f8e10 (@0x1409f8e10, avatarpc.cpp:1225-1245): the npc's keepEffect on the pet's model with the npc's
    /// object kind, a boss's 6, else 5; kept until the model goes.</summary>
    void StartKeepEffect()
    {
        StopKeepEffect();
        var npc = World.FieldContents.Npcs(packs).Find(ModelNpc);
        if (npc == null || string.IsNullOrEmpty(npc.KeepEffect)) return;
        if (Effects == null) view.AddChild(Effects = new WindowEffects(packs, ModelBuilder.Ui(packs, nifXml).Spec));
        keepEffect = Effects.SpawnOn(npc.KeepEffect, mount.Visual, npc.IsBoss ? Caster.CasterBoss : Caster.CasterNpc, sound: true);
    }

    /// <summary>AvatarPet::FUN_1409f9010 (avatarpc.cpp:1248): the kept effect stopped at once.</summary>
    void StopKeepEffect()
    {
        if (keepEffect != 0) Effects.FadeOut(keepEffect, 0);
        keepEffect = 0;
    }

    /// <summary>SetItemData with a new row: the model again (the control has already turned back to the start angle).</summary>
    void Rebuild()
    {
        if (!IsInstanceValid(this)) return;
        Build();
        TurnModel();
        Shown();
    }

    /// <summary>vfunc_20: the root's rotation FromEulerAnglesXYZ of the control's angles.</summary>
    void TurnModel()
    {
        var g = Avatar.Control.GodotRotation();
        turn.Basis = new Basis(new Vector3((float)g[0], (float)g[3], (float)g[6]), new Vector3((float)g[1], (float)g[4], (float)g[7]),
                               new Vector3((float)g[2], (float)g[5], (float)g[8]));
    }

    void StartZoom(bool zoomIn) => zoom.Start(zoomIn);

    /// <summary>The camera back at the eye, no steps done.</summary>
    void ResetZoom()
    {
        zoom = new AvatarZoom(eye, zoomMin, zoomMax, zoomSpeed, zoomSteps);
        Place();
    }

    /// <summary>The camera at the zoom's distance from the target along the eye's line, looking at the target.</summary>
    void Place() => camera.LookAtFromPosition(target + dir * zoom.Distance, target, Vector3.Up);

    public override void _Process(double delta)
    {
        if (zoom.Update((float)delta)) Place();
    }

    public override void _ExitTree()
    {
        if (Avatar == null) return;
        Avatar.Changed -= Rebuild;
        Avatar.Control.Turned -= TurnModel;
        Avatar.Control.Zoom -= StartZoom;
        Avatar.Control.CameraReset -= ResetZoom;
        Avatar = null;
    }
}
