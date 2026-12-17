using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2Godot.Movement;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/mount_ugc_look.tscn, KMS and GMS2 game data) of type-1 RideOnActionUseItem UGC mount looks
/// (PCBase::vfunc_120 pcbase.cpp:3296-3301, Ridee::FUN_1417072b0 ridee.cpp:1050-1064, CUgcManager::DownloadRideeLook /
/// FUN_141887810 ugcmanager_4.cpp:1715-1744, :2244-2274):
/// - Every designable ride item (Type 9 with &lt;ucc mesh&gt;) loads its mount model, applies a UGC texture as decal map 0 on
///   its cubeTextureName mesh without mutating the shared mesh material, and keeps the template when inputs are empty.
/// - Own mount (LiveSession.Ride.cs): applies via ProfileImageService.Looks async .m2u decode and sync cache hit, keeps
///   the base template texture on a missing/failed download, and clears state on ride-off, DropOwnPc, and ResetSessionCaches.
/// - Remote mounts (RemoteLayer.Ride.cs): applies on FieldAddUser.Ride and OnRide mode 0 without contaminating another
///   rider on the same mount model or a failed download, clears on RideOff / UserRemoved, and unhooks on _ExitTree.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class MountUgcLookCheck : Node3D
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    readonly List<string> fails = new();
    readonly NxController.FaceGrids faceGrids = new();

    void Expect(bool ok, string what) { if (!ok) fails.Add(what); }

    static bool HasDecal(Material m, Texture2D want = null) =>
        m is ShaderMaterial sm
        && sm.GetShaderParameter(ShaderParam.HasDecal).AsBool()
        && (want == null
            ? sm.GetShaderParameter(ShaderParam.DecalTex).AsGodotObject() is Texture2D
            : sm.GetShaderParameter(ShaderParam.DecalTex).AsGodotObject() == want);

    static byte[] MakeValidM2u()
    {
        // 8x8 DXT5 DDS (4 blocks * 16 bytes), solid bright red-ish blocks, zlib-compressed as .m2u
        var pixels = new byte[4 * 16];
        for (int b = 0; b < 4; b++)
        {
            int o = b * 16;
            pixels[o] = 0xff; pixels[o + 1] = 0xff; // alpha0=255, alpha1=255 (opaque)
            pixels[o + 8] = 0x00; pixels[o + 9] = 0xf8; // rgb565 pure red
            pixels[o + 10] = 0x00; pixels[o + 11] = 0xf8;
        }
        var dds = UgcUploadFormat.BuildDds(8, 8, 1, dxt5: true, pixels);
        return UgcUploadFormat.CompressZlib(dds);
    }

    static List<int> DesignableRideItemIds(PackSet packs, ItemDataTable items)
    {
        var ids = new HashSet<int>();
        foreach (var e in packs.List("Xml"))
        {
            if (e.StartsWith("itemdata/", StringComparison.Ordinal) && e.EndsWith(".xml", StringComparison.Ordinal))
            {
                foreach (var it in PackXml.Parse(packs.Read("Xml", e)).Root.Elements("item"))
                    if (int.TryParse((string)it.Attribute("id"), out int id)) ids.Add(id);
            }
            else if (e.StartsWith("item/", StringComparison.Ordinal) && e.EndsWith(".xml", StringComparison.Ordinal))
            {
                if (int.TryParse(e[(e.LastIndexOf('/') + 1)..^4], out int id)) ids.Add(id);
            }
        }
        return ids.Where(id => items.Get(id) is { Type: 9, HasCubeTextureMesh: true }).Order().ToList();
    }

    async Task WaitUntil(Func<bool> cond, int maxFrames = 120)
    {
        for (int i = 0; i < maxFrames && !cond(); i++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    public override async void _Ready()
    {
        string testKey = $"item/ms2/01/50600045/{System.Environment.ProcessId}9001.m2u";
        string testFile = CubeLooks.FileName(testKey);
        string userFile = ProfileImageService.ItemDir + testFile;
        string missingKey = $"item/ms2/01/50600045/{System.Environment.ProcessId}9999.m2u";
        string missingFile = CubeLooks.FileName(missingKey);
        try
        {
            var packs = PackSet.Shared(Settings.DataDir);
            var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
            builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
            var items = GameTables.Shared(packs, GameOptions.StringLanguage).Items;

            // 1. Whole-list check across every designable mount item in the active data set
            var rideIds = DesignableRideItemIds(packs, items);
            Expect(rideIds.Count >= 10, $"expected >= 10 designable ride items, found {rideIds.Count}");

            var img = Image.CreateEmpty(4, 4, false, Image.Format.Rgba8);
            img.Fill(new Color(0.9f, 0.2f, 0.1f, 1f));
            var tex = ImageTexture.CreateFromImage(img);
            int checkedMounts = 0;
            foreach (int id in rideIds)
            {
                var d = items.Get(id);
                var m = Mount.Load(packs, builder, d.RideeId);
                try
                {
                    var target = CubeLookDraw.TargetIn(m.Visual, m.ModelData, d.UccMesh);
                    Expect(target != null, $"item {id} ride {d.RideeId} mesh '{d.UccMesh}': TargetIn returned null");
                    if (target != null)
                    {
                        Expect(!m.ApplyUgcLook("", tex), $"item {id}: empty mesh name should return false");
                        Expect(!m.ApplyUgcLook(d.UccMesh, null), $"item {id}: null texture should return false");
                        Expect(!HasDecal(target.GetSurfaceOverrideMaterial(0)), $"item {id}: decal applied before ApplyUgcLook");

                        Expect(m.ApplyUgcLook(d.UccMesh, tex), $"item {id} mesh '{d.UccMesh}': ApplyUgcLook returned false");
                        int surfs = target.Mesh.GetSurfaceCount();
                        Expect(surfs > 0, $"item {id}: target mesh has 0 surfaces");
                        for (int s = 0; s < surfs; s++)
                        {
                            var own = target.Mesh.SurfaceGetMaterial(s);
                            var over = target.GetSurfaceOverrideMaterial(s);
                            Expect(HasDecal(over, tex), $"item {id} surface {s}: override does not draw UGC decal");
                            Expect(!HasDecal(own, tex), $"item {id} surface {s}: shared ArrayMesh material was mutated");
                            if (over is ShaderMaterial sm)
                            {
                                Expect(ModelBuilder.IsCharacterShader(sm.Shader), $"item {id} surface {s}: override is not character_lit");
                                Expect(sm.GetShaderParameter(ShaderParam.DecalTransform).AsVector4() == new Vector4(0f, 0f, 0f, 1f), $"item {id} surface {s}: unexpected decal transform");
                                Expect(!sm.GetShaderParameter(ShaderParam.DecalTint).AsBool(), $"item {id} surface {s}: unexpected decal tint");
                            }
                        }
                    }
                    checkedMounts++;
                }
                finally { m.Visual.Free(); }
            }
            GD.Print($"mount ugc look: whole-list checked {checkedMounts} mount items");

            // 2. Stage a valid .m2u look file in ProfileImageService.ItemDir and attach ProfileImageService
            DirAccess.MakeDirRecursiveAbsolute(ProfileImageService.ItemDir);
            string globalFile = ProjectSettings.GlobalizePath(userFile);
            File.WriteAllBytes(globalFile, MakeValidM2u());
            string missingGlobal = ProjectSettings.GlobalizePath(ProfileImageService.ItemDir + missingFile);
            if (File.Exists(missingGlobal)) File.Delete(missingGlobal);

            var live = new LiveSession();
            AddChild(live);
            ProfileImageService.Attach(live);
            ProfileImageService.ReleaseLooks();
            ProfileImageService.Looks.Host = "";

            var (visual, anim, md, bodyDir) = Ms2Godot.Look.PlayerLook.Build(builder, packs);
            var pc = Player.Create(visual, anim, faceGrids);
            pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
            AddChild(pc);
            pc.SetProcess(false);
            pc.SetPhysicsProcess(false);

            var liveType = typeof(LiveSession);
            liveType.GetField("player", Any).SetValue(live, pc);
            liveType.GetField("fieldBuilder", Any).SetValue(live, builder);
            liveType.GetField("selfObject", Any).SetValue(live, 10);
            var ownRideOn = liveType.GetMethod("OwnRideOn", Any);
            var onResponseRide = liveType.GetMethod("OnResponseRide", Any);
            var dropOwnPc = liveType.GetMethod("DropOwnPc", Any);
            var ownLookKeyField = liveType.GetField("ownRideLookKey", Any);
            var ownLookMeshField = liveType.GetField("ownRideLookMesh", Any);

            int sampleId = rideIds[0];
            var sampleItem = items.Get(sampleId);
            var ugcAction = new RideOnAction(1, sampleItem.RideeId, 5101, false, sampleId, 7701, 0, 0,
                new UgcLook { Uid = 9001, Url = testKey, ItemName = "Custom Mount" });

            // 2a. Own mount: async decode from ItemDir via ProfileImageService.Looks.Download -> Looks.Ready
            Expect(ProfileImageService.LookTexture(testFile) == null, "look texture cached before first mount");
            ownRideOn.Invoke(live, new object[] { ugcAction });
            Expect(pc.Mount != null, "own mount did not spawn");
            Expect((string)ownLookKeyField.GetValue(live) == testKey, "ownRideLookKey not recorded");
            Expect((string)ownLookMeshField.GetValue(live) == sampleItem.UccMesh, "ownRideLookMesh not recorded");
            var ownTarget = CubeLookDraw.TargetIn(pc.Mount.Visual, pc.Mount.ModelData, sampleItem.UccMesh);
            Expect(ownTarget != null, "own mount missing look target mesh");

            await WaitUntil(() => ownTarget != null && HasDecal(ownTarget.GetSurfaceOverrideMaterial(0)));
            var cachedTex = ProfileImageService.LookTexture(testFile);
            Expect(cachedTex != null, "ProfileImageService.LookTexture still null after async decode");
            Expect(ownTarget != null && HasDecal(ownTarget.GetSurfaceOverrideMaterial(0), cachedTex),
                "own mount did not apply decoded UGC texture after Looks.Ready");

            // 2b. Own mount ride-off clears kept action & look state, and frees mount
            onResponseRide.Invoke(live, new object[] { new ResponseRide(1, 10, null, new RideOffAction(0, 0), 0, 0, 0, 0, false) });
            Expect(pc.Mount == null, "own ride-off did not clear Mount");
            Expect(live.OwnRideAction == null, "own ride-off did not clear OwnRideAction");
            Expect(ownLookKeyField.GetValue(live) == null && ownLookMeshField.GetValue(live) == null,
                "own ride-off did not clear ownRideLookKey/Mesh");

            // 2c. Own mount cached hit applies immediately on the same frame
            ownRideOn.Invoke(live, new object[] { ugcAction });
            var ownTarget2 = CubeLookDraw.TargetIn(pc.Mount.Visual, pc.Mount.ModelData, sampleItem.UccMesh);
            Expect(ownTarget2 != null && HasDecal(ownTarget2.GetSurfaceOverrideMaterial(0), cachedTex),
                "own mount did not apply cached UGC texture synchronously");

            // 2d. Own mount missing/failed download keeps base template texture
            onResponseRide.Invoke(live, new object[] { new ResponseRide(1, 10, null, new RideOffAction(0, 0), 0, 0, 0, 0, false) });
            var missingAction = new RideOnAction(1, sampleItem.RideeId, 5102, false, sampleId, 7702, 0, 0,
                new UgcLook { Uid = 9999, Url = missingKey });
            ownRideOn.Invoke(live, new object[] { missingAction });
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var missingTarget = CubeLookDraw.TargetIn(pc.Mount.Visual, pc.Mount.ModelData, sampleItem.UccMesh);
            Expect(missingTarget != null && !HasDecal(missingTarget.GetSurfaceOverrideMaterial(0)),
                "missing/failed UGC download should keep base template texture");
            Expect(!ProfileImageService.Looks.Pending(missingKey), "failed look download left key pending");

            // 2e. DropOwnPc (field change) clears kept action & look state
            dropOwnPc.Invoke(live, null);
            Expect(live.OwnRideAction == null, "DropOwnPc did not clear OwnRideAction");
            Expect(ownLookKeyField.GetValue(live) == null && ownLookMeshField.GetValue(live) == null,
                "DropOwnPc did not clear ownRideLookKey/Mesh");

            // 2f. ResetSessionCaches (relog) clears look state AND releases look texture cache
            liveType.GetField("player", Any).SetValue(live, pc);
            liveType.GetField("fieldBuilder", Any).SetValue(live, builder);
            ownRideOn.Invoke(live, new object[] { ugcAction });
            live.ResetSessionCaches();
            Expect(live.OwnRideAction == null, "ResetSessionCaches did not clear OwnRideAction");
            Expect(ownLookKeyField.GetValue(live) == null && ownLookMeshField.GetValue(live) == null,
                "ResetSessionCaches did not clear ownRideLookKey/Mesh");
            Expect(ProfileImageService.LookTexture(testFile) == null, "ResetSessionCaches did not release look texture cache");

            // 3. Remote riders (RemoteLayer.Ride.cs): FieldAddUser.Ride, OnRide mode 0, isolation, failed download, resets
            var field = new FieldStub(packs);
            AddChild(field);
            var layer = new RemoteLayer(field, builder, 1);

            const int UserA = 41, UserB = 42, UserC = 43;
            var addA = new FieldAddUser
            {
                ObjectId = UserA,
                User = new UserBlock { Name = "RiderA", CharacterId = 141, Gender = 1 },
                Ride = new RideOnAction(1, sampleItem.RideeId, 6101, false, sampleId, 8801, 0, 0,
                    new UgcLook { Uid = 9001, Url = testKey }),
            };
            addA.Stats[0].Health = 100; addA.Stats[2].Health = 100;
            var addB = new FieldAddUser { ObjectId = UserB, User = new UserBlock { Name = "RiderB", CharacterId = 142, Gender = 1 } };
            addB.Stats[0].Health = 100; addB.Stats[2].Health = 100;
            var addC = new FieldAddUser { ObjectId = UserC, User = new UserBlock { Name = "RiderC", CharacterId = 143, Gender = 1 } };
            addC.Stats[0].Health = 100; addC.Stats[2].Health = 100;

            layer.Tracker.Events.Enqueue(new UserAddedEvent(0, addA, false));
            layer.Tracker.Events.Enqueue(new UserAddedEvent(0, addB, false));
            layer.Tracker.Events.Enqueue(new UserAddedEvent(0, addC, false));
            layer._Process(0);

            // User B rides same mount model WITHOUT an uploaded look (Uid == 0); User C rides with missing/failed URL
            layer.OnRide(new ResponseRide(0, UserB,
                new RideOnAction(1, sampleItem.RideeId, 6102, false, sampleId, 8802, 0, 0, new UgcLook { Uid = 0, Url = "" }),
                null, 0, 0, 0, 0, false));
            layer.OnRide(new ResponseRide(0, UserC,
                new RideOnAction(1, sampleItem.RideeId, 6103, false, sampleId, 8803, 0, 0, new UgcLook { Uid = 9999, Url = missingKey }),
                null, 0, 0, 0, 0, false));

            var rideeA = layer.RideeOf(UserA);
            var rideeB = layer.RideeOf(UserB);
            var rideeC = layer.RideeOf(UserC);
            Expect(rideeA?.Mount != null && rideeB?.Mount != null && rideeC?.Mount != null, "remote ridees did not spawn");

            var targetA = CubeLookDraw.TargetIn(rideeA.Mount.Visual, rideeA.Mount.ModelData, sampleItem.UccMesh);
            var targetB = CubeLookDraw.TargetIn(rideeB.Mount.Visual, rideeB.Mount.ModelData, sampleItem.UccMesh);
            var targetC = CubeLookDraw.TargetIn(rideeC.Mount.Visual, rideeC.Mount.ModelData, sampleItem.UccMesh);

            await WaitUntil(() => targetA != null && HasDecal(targetA.GetSurfaceOverrideMaterial(0)));
            var remoteTex = ProfileImageService.LookTexture(testFile);
            Expect(remoteTex != null, "remote look texture not cached after async decode");
            Expect(targetA != null && HasDecal(targetA.GetSurfaceOverrideMaterial(0), remoteTex),
                "remote rider A (FieldAddUser.Ride) did not apply UGC mount texture");
            Expect(targetB != null && !HasDecal(targetB.GetSurfaceOverrideMaterial(0)),
                "remote rider B (no UGC look, same mount model) was contaminated with decal");
            Expect(targetC != null && !HasDecal(targetC.GetSurfaceOverrideMaterial(0)),
                "remote rider C (failed download) should keep base template texture");

            // Remote ride-off clears RideLookKey/Mesh and frees Ridee; re-mount via OnRide mode 0 applies cached texture immediately
            layer.OnRide(new ResponseRide(1, UserA, null, new RideOffAction(0, 0), 0, 0, 0, 0, false));
            Expect(layer.RideeOf(UserA) == null, "remote rider A ride-off did not free Ridee");
            layer.OnRide(new ResponseRide(0, UserA,
                new RideOnAction(1, sampleItem.RideeId, 6104, false, sampleId, 8804, 0, 0, new UgcLook { Uid = 9001, Url = testKey }),
                null, 0, 0, 0, 0, false));
            var targetA2 = CubeLookDraw.TargetIn(layer.RideeOf(UserA).Mount.Visual, layer.RideeOf(UserA).Mount.ModelData, sampleItem.UccMesh);
            Expect(targetA2 != null && HasDecal(targetA2.GetSurfaceOverrideMaterial(0), remoteTex),
                "remote rider A (OnRide mode 0 cached hit) did not apply UGC mount texture");

            // RemoteLayer._ExitTree unhooks static ProfileImageService.Looks.Ready
            var hookedField = typeof(RemoteLayer).GetField("rideLookHooked", Any);
            Expect((bool)hookedField.GetValue(layer), "RemoteLayer did not subscribe Looks.Ready");
            field.Free();
            Expect(!(bool)hookedField.GetValue(layer), "RemoteLayer._ExitTree did not unsubscribe Looks.Ready");

            // LiveSession._ExitTree unhooks static ProfileImageService.Looks.Ready
            var ownHookedField = liveType.GetField("ownRideLookHooked", Any);
            live.Free();
            Expect(!(bool)ownHookedField.GetValue(live), "LiveSession._ExitTree did not unsubscribe Looks.Ready");
            pc.Free();
            GD.Print("mount ugc look: own + remote + async decode + failed download + reset paths ok");
        }
        catch (Exception e)
        {
            fails.Add("threw " + (e.InnerException ?? e));
        }
        finally
        {
            ProfileImageService.ReleaseLooks();
            string g = ProjectSettings.GlobalizePath(userFile);
            if (File.Exists(g)) File.Delete(g);
        }

        foreach (var f in fails) GD.PrintErr("mount ugc look: FAIL " + f);
        GD.Print(fails.Count == 0 ? "mount ugc look: OK" : $"mount ugc look: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
