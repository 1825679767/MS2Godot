using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2Godot.Net;

namespace Ms2Godot.Ui;

/// <summary>
/// Render target and 5-model preview host for UIUGCItemEditDialog (LoadRenderTarget @0x141b3cd10, CreateAvatar @0x141b3da90,
/// ShowAvatar @0x141b3e410, SaveRenderTargetImage @0x14186c770; uiugcitemeditdialog.cpp:662-780, 1355-1400):
/// <list type="bullet">
/// <item>Model 0: default body of the local player's gender (UIAvatarPC(gender, true)).</item>
/// <item>Model 1: local player avatar (UIAvatarPC(pPC, true)) wearing the picked equip over own items.</item>
/// <item>Model 2: default body of the opposite gender (UIAvatarPC(oppositeGender, true)).</item>
/// <item>Model 3: cube preview model (UIAvatarCube) built from the picked install item's InstallAsset NIF.</item>
/// <item>Model 4: mount preview model (UIAvatarRidee) built from the picked ride item's RideeId via <see cref="Mount.Load"/>.</item>
/// </list>
/// One shared SubViewport and Camera3D serve all 5 slots; ModelBuilder.Ui caches loaded NIFs across repeat opens, and
/// closing the dialog frees the SubViewport and all 5 model roots via <see cref="Node.QueueFree"/>.
/// </summary>
public sealed partial class UgcItemEditPreview : Node
{
    const float Near = 10f, Far = 100000f, MinDistance = 300f, PivotRaise = 25f;
    const int ZoomSteps = 5;
    static readonly StringName BaseTexParam = "base_tex";

    readonly Node3D[] roots = new Node3D[5];
    readonly float[] pivots = new float[5];
    readonly AvatarControl[] boundControls = new AvatarControl[5];
    readonly AvatarZoom[] zooms = new AvatarZoom[5];
    readonly Vector3[] targets = new Vector3[5], eyeDirs = new Vector3[5];
    readonly int[] builtItemId = new int[5];
    readonly Ms2.Net.Packets.SkinColor?[] skins = new Ms2.Net.Packets.SkinColor?[5];
    readonly int[] poses = new int[5];
    readonly Body[] bodies = new Body[5];

    /// <summary>What a player body's poses are played with.</summary>
    sealed class Body
    {
        public AnimationPlayer Anim;
        public ModelData Model;
        public string Dir;
        public Movement.ActionAnims Anims;
    }
    readonly List<(MeshInstance3D Mesh, int Surface, Material Original)> overriddenMaterials = new();

    SubViewport view;
    Camera3D camera;
    PackSet packs;
    string nifXml;
    GameTables tables;
    UgcItemEditDialogController controller;
    ModelBuilder builder;
    int activeModel = -1;
    string previewTexturePath;

    /// <summary>The render target texture the movie displays in m_renderTarget.</summary>
    public Texture2D Image => view?.GetTexture();

    /// <summary>Whether the active model slot currently has a visible 3D root built.</summary>
    public bool ModelShown => activeModel >= 0 && activeModel < roots.Length && roots[activeModel] != null && roots[activeModel].Visible;

    /// <summary>The active model slot (0..4, or -1 before selection).</summary>
    public int ActiveModel => activeModel;

    /// <summary>Number of model slots built so far (0..5).</summary>
    public int BuiltCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < roots.Length; i++) if (roots[i] != null) n++;
            return n;
        }
    }

    public static UgcItemEditPreview Create(PackSet packs, string nifXml, GameTables tables, Vector2I size, UgcItemEditDialogController controller)
    {
        if (string.IsNullOrEmpty(nifXml) || controller == null || tables == null || size.X <= 0 || size.Y <= 0) return null;
        var p = new UgcItemEditPreview
        {
            Name = "UgcItemEditPreview",
            packs = packs,
            nifXml = nifXml,
            tables = tables,
            controller = controller,
            builder = ModelBuilder.Ui(packs, nifXml),
        };
        for (int i = 0; i < 5; i++)
            p.ResetCamera(i);
        p.view = new SubViewport
        {
            Size = size,
            TransparentBg = true,
            OwnWorld3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
        };
        p.AddChild(p.view);
        AlphaSortGuard.Attach(p.view);
        float fov = 2f * MathF.Atan(0.5f * size.Y / Math.Max(size.X, size.Y));
        p.camera = new Camera3D
        {
            Fov = Mathf.RadToDeg(fov),
            Near = Near,
            Far = Far,
            KeepAspect = Camera3D.KeepAspectEnum.Height,
            Current = true,
            Compositor = Ms2Bloom.GammaOut(),
            CullMask = AvatarView.ModelViewMask,
        };
        p.view.AddChild(p.camera);
        p.SetProcess(false);
        return p;
    }

    public override void _ExitTree()
    {
        for (int i = 0; i < 5; i++) UnbindControl(i);
        overriddenMaterials.Clear();
    }

    public override void _Process(double delta)
    {
        if (activeModel < 0 || activeModel >= 5 || zooms[activeModel] == null) { SetProcess(false); return; }
        if (zooms[activeModel].Update((float)delta)) PlaceCamera(activeModel);
        else SetProcess(false);
    }

    /// <summary>ShowAvatar (@0x141b3e410): switches the viewport to model slot <paramref name="model"/> (0..4), lazily building it.</summary>
    public void ShowModel(int model)
    {
        if (model < 0 || model >= 5 || view == null) return;
        activeModel = model;
        EnsureModel(model);
        for (int i = 0; i < 5; i++)
            if (roots[i] != null) roots[i].Visible = i == model;
        BindControl(model);
        ApplyTurn(model);
        PlaceCamera(model);
        if (!string.IsNullOrEmpty(previewTexturePath)) ApplyPreviewTexture(previewTexturePath);
    }

    /// <summary>FUN_141b3fb60: re-dresses PC models or rebuilds cube/mount model for the newly picked design item.</summary>
    public void RefreshItem(int itemId)
    {
        if (activeModel < 0 || activeModel >= 5 || view == null) return;
        ClearMaterialOverrides();
        if (roots[activeModel] == null || builtItemId[activeModel] != itemId) RebuildModel(activeModel);   // ShowModel built it already
        for (int i = 0; i < 5; i++)
            if (roots[i] != null) roots[i].Visible = i == activeModel;
        ApplyTurn(activeModel);
        PlaceCamera(activeModel);
        if (!string.IsNullOrEmpty(previewTexturePath)) ApplyPreviewTexture(previewTexturePath);
    }

    /// <summary>Applies a picked UGC image texture onto the active model's UGC mesh (UgcItemViewer.ShowOnAvatar).</summary>
    public bool ApplyPreviewTexture(string clientPath)
    {
        previewTexturePath = clientPath;
        if (activeModel < 0 || activeModel >= 5 || roots[activeModel] == null) return true;
        var tex = UgcFileService.TextureOfPath(clientPath);
        if (tex == null) return false;
        ClearMaterialOverrides();
        string targetMesh = controller.PreviewMesh();
        if (targetMesh == null) return true;   // no design item: the own items stay unpainted; the path stays for the next pick
        bool applied = ApplyTextureRecursive(roots[activeModel], tex, targetMesh, matchOnly: targetMesh.Length > 0);
        if (!applied && targetMesh.Length > 0) ApplyTextureRecursive(roots[activeModel], tex, "", matchOnly: false);
        return true;
    }

    /// <summary>Restores original materials on the active preview model (UgcItemViewer.RestoreAvatar).</summary>
    public void RestorePreviewTexture()
    {
        previewTexturePath = null;
        ClearMaterialOverrides();
    }

    /// <summary>
    /// SaveRenderTargetImage (@0x14186c770, ugcmanager_1.cpp:950): reads the viewport texture, crops to
    /// (left, top, right, bottom) clamped inside the viewport, and saves PNG to <paramref name="capturePath"/>.
    /// </summary>
    public bool CaptureRect(int left, int top, int right, int bottom, string capturePath)
    {
        if (view == null || string.IsNullOrEmpty(capturePath)) return false;
        string global = UgcFileService.GlobalUnderRoot(capturePath);
        if (global.Length == 0) return false;
        using var full = view.GetTexture()?.GetImage();
        if (full == null || full.IsEmpty()) return false;
        int vw = full.GetWidth(), vh = full.GetHeight();
        int x0 = Math.Clamp(left, 0, Math.Max(0, vw - 1));
        int y0 = Math.Clamp(top, 0, Math.Max(0, vh - 1));
        int x1 = Math.Clamp(right > left ? right : vw, x0 + 1, vw);
        int y1 = Math.Clamp(bottom > top ? bottom : vh, y0 + 1, vh);
        using var cropped = full.GetRegion(new Rect2I(x0, y0, x1 - x0, y1 - y0));
        if (cropped == null || cropped.IsEmpty()) return false;
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(global)!);
            if (System.IO.File.Exists(global)) System.IO.File.Delete(global);
            return cropped.SavePng(global) == Error.Ok;
        }
        catch (Exception) { return false; }
    }

    void EnsureModel(int model)
    {
        if (roots[model] != null && builtItemId[model] == controller.ItemId) return;
        RebuildModel(model);
    }

    void RebuildModel(int model)
    {
        if (roots[model] != null)
        {
            roots[model].QueueFree();
            roots[model] = null;
        }
        builtItemId[model] = controller.ItemId;
        Node3D built = model switch
        {
            0 or 2 => BuildDefaultPc(model),
            1 => BuildLocalPc(),
            3 => BuildCube(),
            4 => BuildMount(),
            _ => null,
        };
        if (built == null) return;
        roots[model] = built;
        view.AddChild(built);
        PortraitView.OwnLights(built, PortraitView.ModelViewLightDir);
        pivots[model] = PivotHeight(built);
    }

    /// <summary>The body's face item rest face (PCBase::FUN_14166f380 with the face item), as the field's pc has it.</summary>
    void AddFaceRest(Node3D visual, string bodyDir)
    {
        if (visual == null) return;
        int worn = visual.HasMeta(Look.FaceTexture.FaceItemMeta) ? (int)visual.GetMeta(Look.FaceTexture.FaceItemMeta) : 0;
        Look.FaceRest.Attach(visual, builder, packs, bodyDir == "male" ? 0 : 1, worn);
    }

    Node3D BuildLocalPc()
    {
        try
        {
            var (visual, anim, md, dir) = Look.PlayerLook.Build(builder, packs, own => controller.DressPc(own, 1), null, skins[1]);
            bodies[1] = new Body { Anim = anim, Model = md, Dir = dir };
            AddFaceRest(visual, dir);
            if (anim != null && anim.HasAnimation("idle")) anim.Play("idle");
            return visual;
        }
        catch (Exception ex) { GD.PushWarning("ugc edit pc preview: " + ex.Message); return null; }
    }

    static readonly Ms2.Net.Packets.SkinColor DefaultMannequinSkin = new(
        new Ms2.Net.Packets.Rgba(0xFF, 0xE1, 0xC6, 0xFF),
        new Ms2.Net.Packets.Rgba(0xE8, 0xBA, 0x9C, 0xFF));

    Node3D BuildDefaultPc(int model)
    {
        try
        {
            int g = controller.ModelGender(model);
            if (g < 0) g = model == 2 ? 0 : 1;
            var look = new CharacterLook(0, "", (byte)g, 10, Array.Empty<Ms2.Net.Packets.EquipItem>(), DefaultMannequinSkin);
            var (visual, anim, md, dir) = Look.PlayerLook.Build(builder, packs, _ => controller.DressPc(null, model), look, skins[model]);
            bodies[model] = new Body { Anim = anim, Model = md, Dir = dir };
            AddFaceRest(visual, dir);
            if (anim != null && anim.HasAnimation("idle")) anim.Play("idle");
            return visual;
        }
        catch (Exception ex) { GD.PushWarning($"ugc edit default body {model}: " + ex.Message); return null; }
    }

    Node3D BuildCube()
    {
        try
        {
            var d = controller.ItemId != 0 ? tables.Items.Get(controller.ItemId) : null;
            if (d == null || string.IsNullOrEmpty(d.InstallAsset)) return new Node3D { Name = "CubeEmpty" };
            if (ItemData.ModelPackEntry(d.InstallAsset) is not var (pack, file)) return new Node3D { Name = "CubeEmpty" };
            string entry = packs.Exists(pack, file.ToLowerInvariant()) ? file.ToLowerInvariant()
                : packs.FindByFileName(pack, System.IO.Path.GetFileName(file));
            if (string.IsNullOrEmpty(entry)) return new Node3D { Name = "CubeEmpty" };
            if (Array.IndexOf(builder.TextureArchives, pack) < 0) builder.TextureArchives = [.. builder.TextureArchives, pack];
            var md = builder.LoadModel(pack, entry);
            return builder.Build(md, "UgcCube");
        }
        catch (Exception ex) { GD.PushWarning("ugc edit cube preview: " + ex.Message); return new Node3D { Name = "CubeEmpty" }; }
    }

    Node3D BuildMount()
    {
        try
        {
            var d = controller.ItemId != 0 ? tables.Items.Get(controller.ItemId) : null;
            int rideeId = d?.RideeId ?? 0;
            if (rideeId == 0) return new Node3D { Name = "MountEmpty" };
            var mount = Mount.Load(packs, builder, rideeId, 1);
            mount.PlaySequence("Idle_A");
            return mount.Visual;
        }
        catch (Exception ex) { GD.PushWarning("ugc edit mount preview: " + ex.Message); return new Node3D { Name = "MountEmpty" }; }
    }

    void BindControl(int model)
    {
        var ctrl = controller.ModelAvatar(model);
        if (ctrl == null || boundControls[model] == ctrl) return;
        UnbindControl(model);
        boundControls[model] = ctrl;
        ctrl.Turned += OnControlTurned;
        ctrl.Moved += OnControlTurned;
        ctrl.Zoom += OnControlZoom;
        ctrl.CameraReset += OnControlReset;
        if (model > 2) return;
        ctrl.PoseChanged += OnControlPose;           // the player avatars: OnAvatarClickPose, OnAvatarSkinColor
        ctrl.SkinColorChanged += OnControlSkin;
    }

    void UnbindControl(int model)
    {
        var ctrl = boundControls[model];
        if (ctrl == null) return;
        ctrl.Turned -= OnControlTurned;
        ctrl.Moved -= OnControlTurned;
        ctrl.Zoom -= OnControlZoom;
        ctrl.CameraReset -= OnControlReset;
        ctrl.PoseChanged -= OnControlPose;
        ctrl.SkinColorChanged -= OnControlSkin;
        boundControls[model] = null;
    }

    void OnControlTurned() { if (activeModel >= 0) ApplyTurn(activeModel); }
    void OnControlZoom(bool zoomIn)
    {
        if (activeModel < 0) return;
        zooms[activeModel].Start(zoomIn);
        SetProcess(true);
    }
    void OnControlReset()
    {
        if (activeModel < 0) return;
        ResetCamera(activeModel);
        PlaceCamera(activeModel);
    }

    /// <summary>UIAvatarPC::FUN_1418bca10 (@0x1418bca10, uiavatarbase.cpp:997, :1407): the shown body in the picked skin colours.</summary>
    void OnControlSkin(uint color0, uint color1)
    {
        if (activeModel is < 0 or > 2) return;
        skins[activeModel] = AvatarView.PackedSkin(color0, color1);
        int model = activeModel;
        ClearMaterialOverrides();
        RebuildModel(model);
        ShowModel(model);
        if (poses[model] > 0) OnControlPose(poses[model]);
    }

    /// <summary>UIAvatarPC::ApplyPose (@0x1418bcd80, uiavatarbase.cpp:1471): 0 Idle_A, 1 Idle_B, 2 the held weapon's win pose,
    /// 3 Emotion_MusicStart_A; a body without the sequence stays on its idle.</summary>
    void OnControlPose(int pose)
    {
        if (activeModel is < 0 or > 2 || roots[activeModel] is not { } body || bodies[activeModel] is not { Anim: { } anim } b) return;
        poses[activeModel] = pose;
        var rig = Ms2Godot.Net.EquipApplier.RigOf(body);
        rig?.SetState(pose == 2, pose == 2);
        Ms2Godot.Net.EquipApplier.SetBattleStance(body, pose == 2);
        if (pose is >= 1 and <= 3)
        {
            var anims = b.Anims ??= Movement.ActionAnims.Body(packs, builder, b.Model, anim, b.Dir);
            string held = rig != null && Ms2.Ui.Items.WeaponStance.HoldsWeapons(true, true, rig.RightHand) ? rig.Prefix : "";
            string name = pose switch
            {
                1 => "Idle_B",
                2 => Ms2.Ui.Items.WeaponStance.WinPose(held, n => anims.Sequence(n) != null),
                _ => "Emotion_MusicStart_A",
            };
            if (name != null && anims.Sequence(name) is { } key) { anim.Play(key); anim.Seek(0, true); return; }
        }
        if (anim.HasAnimation("idle")) anim.Play("idle");
    }

    /// <summary>The model turned about its pivot and moved by the drag (UIAvatarBase::vfunc_9 / vfunc_10: place + pivot - turn * pivot).</summary>
    void ApplyTurn(int model)
    {
        var root = roots[model];
        var ctrl = controller.ModelAvatar(model);
        if (root == null || ctrl == null) return;
        var g = ctrl.GodotRotation();
        var r = new Basis(new Vector3((float)g[0], (float)g[3], (float)g[6]), new Vector3((float)g[1], (float)g[4], (float)g[7]),
                          new Vector3((float)g[2], (float)g[5], (float)g[8]));
        var p = new Vector3(0, pivots[model], 0);
        ctrl.PivotHeight = pivots[model];
        var (x, y, z) = ctrl.GodotOffset;
        root.Transform = new Transform3D(r, new Vector3(x, y, z) + p - r * p);
    }

    /// <summary>ResetCamera (@0x141b3f180, <see cref="UgcItemEditDialogController.ResetCamera"/>) for the model's kind, the
    /// client's (x, y, z) as Godot's (x, z, -y) with the model at the origin; the view's farthest zoom stays <see cref="MinDistance"/>.</summary>
    void ResetCamera(int model)
    {
        var (t, e, closest, speed) = UgcItemEditDialogController.ResetCamera(tables, model);
        var target = new Vector3(t.X, t.Z, -t.Y);
        var offset = new Vector3(e.X, e.Z, -e.Y) - target;
        float distance = offset.Length();
        targets[model] = target;
        eyeDirs[model] = distance > 0f ? offset / distance : Vector3.Right;
        zooms[model] = new AvatarZoom(distance, MinDistance, closest, speed, ZoomSteps);
    }

    void PlaceCamera(int model)
    {
        if (camera == null || model < 0 || model >= 5) return;
        camera.LookAtFromPosition(targets[model] + eyeDirs[model] * zooms[model].Distance, targets[model], Vector3.Up);
    }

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
            int count = n.GetChildCount();
            for (int i = 0; i < count; i++) Walk(n.GetChild(i));
        }
    }

    static Transform3D Rel(Node3D n, Node3D root)
    {
        var t = Transform3D.Identity;
        for (Node c = n; c != null && c != root; c = c.GetParent())
            if (c is Node3D c3) t = c3.Transform * t;
        return t;
    }

    void ClearMaterialOverrides()
    {
        for (int i = 0; i < overriddenMaterials.Count; i++)
        {
            var (mi, surf, orig) = overriddenMaterials[i];
            if (GodotObject.IsInstanceValid(mi)) mi.SetSurfaceOverrideMaterial(surf, orig);
        }
        overriddenMaterials.Clear();
    }

    bool ApplyTextureRecursive(Node node, Texture2D tex, string targetMesh, bool matchOnly)
    {
        bool any = false;
        if (node is MeshInstance3D mi && mi.Mesh != null)
        {
            bool nameMatch = !matchOnly || mi.Name.ToString().Contains(targetMesh, StringComparison.OrdinalIgnoreCase);
            if (nameMatch)
            {
                int surfs = mi.Mesh.GetSurfaceCount();
                for (int s = 0; s < surfs; s++)
                {
                    var orig = mi.GetSurfaceOverrideMaterial(s);
                    var baseMat = orig ?? mi.Mesh.SurfaceGetMaterial(s);
                    Material copy = null;
                    if (baseMat is ShaderMaterial sm)
                    {
                        var dup = MaterialCopy.Of(sm);
                        dup.SetShaderParameter(BaseTexParam, tex);
                        copy = dup;
                    }
                    else if (baseMat is StandardMaterial3D std)
                    {
                        var dup = (StandardMaterial3D)std.Duplicate();
                        dup.AlbedoTexture = tex;
                        copy = dup;
                    }
                    if (copy != null)
                    {
                        overriddenMaterials.Add((mi, s, orig));
                        mi.SetSurfaceOverrideMaterial(s, copy);
                        any = true;
                    }
                }
            }
        }
        int count = node.GetChildCount();
        for (int i = 0; i < count; i++)
            any |= ApplyTextureRecursive(node.GetChild(i), tex, targetMesh, matchOnly);
        return any;
    }
}
