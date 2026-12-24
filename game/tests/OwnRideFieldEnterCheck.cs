using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Movement;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/own_ride_field_enter.tscn, KMS and GMS2 game data) that the own FieldAddUser ride block
/// mounts the local Player on field entry (CSceneStateGame::OnAddUser @0x14170fda0, scenestategame.cpp:11200-11214 ->
/// PCBase::vfunc_10 @0x14166b550, pcbase.cpp:921 -> MyPC::vfunc_120 @0x14152c460, mypc.cpp:3295):
/// - all four ReadRideOnAction types (0 base, 1 UseItem, 2 AdditionalEffect battle mount with skillSetID, 3 HideAndSeek object);
/// - multi-seat passengers (m_mapB28) and OwnNoBoarding (PC m_b1224);
/// - deferred Player bind and pre-bind ResponseRide mode 1 (cancel) and mode 6 (flag update);
/// - unmounted field enter (portal to no-ride field) and repeat own FieldAddUser on the same field;
/// - the body that stays for a channel change takes the own effects' skill set at its bind;
/// - dead own FieldAddUser while riding (Health == 0 -> DeadFlag + EnterLoadFall + mount preserved);
/// - the ride item that comes back: a ride off at a ladder on a battle mount shows the refusal and sends nothing, on a ride item
///   it sends one and keeps the item, which another mount or a summon's request drops; a mount that arrives ends a running summon;
/// - reset paths: DropOwnPc (portal / teleport / channel change) and ResetSessionCaches (relog).
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class OwnRideFieldEnterCheck : Node3D
{
    const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception ex) { fails.Add("threw " + (ex.InnerException ?? ex)); }
        foreach (var f in fails) GD.PrintErr("own_ride_field_enter FAIL: " + f);
        GD.Print(fails.Count == 0 ? "own_ride_field_enter OK" : $"own_ride_field_enter {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static bool HasDecal(Material m, Texture2D want = null) =>
        m is ShaderMaterial sm
        && sm.GetShaderParameter(ShaderParam.HasDecal).AsBool()
        && (want == null
            ? sm.GetShaderParameter(ShaderParam.DecalTex).AsGodotObject() is Texture2D
            : sm.GetShaderParameter(ShaderParam.DecalTex).AsGodotObject() == want);

    static byte[] MakeValidM2u()
    {
        var pixels = new byte[4 * 16];
        for (int b = 0; b < 4; b++)
        {
            int o = b * 16;
            pixels[o] = 0xff; pixels[o + 1] = 0xff;
            pixels[o + 8] = 0x00; pixels[o + 9] = 0xf8;
            pixels[o + 10] = 0x00; pixels[o + 11] = 0xf8;
        }
        return UgcUploadFormat.CompressZlib(UgcUploadFormat.BuildDds(8, 8, 1, dxt5: true, pixels));
    }

    async Task WaitUntil(Func<bool> cond, int maxFrames = 120)
    {
        for (int i = 0; i < maxFrames && !cond(); i++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    static int PickLoadable(PackSet packs, ModelBuilder builder, Func<RideData, bool> match, params int[] preferred)
    {
        foreach (int id in preferred)
        {
            try
            {
                var d = RideData.Load(packs, id);
                if (d == null || !match(d)) continue;
                var m = Mount.Load(packs, builder, id, 1);
                m.Visual.Free();
                return id;
            }
            catch { }
        }
        foreach (var e in packs.List("Xml"))
        {
            if (!e.StartsWith("riding/", StringComparison.OrdinalIgnoreCase)) continue;
            if (!int.TryParse(System.IO.Path.GetFileNameWithoutExtension(e), out int id)) continue;
            try
            {
                var d = RideData.Load(packs, id);
                if (d == null || !match(d)) continue;
                var m = Mount.Load(packs, builder, id, 1);
                m.Visual.Free();
                return id;
            }
            catch { }
        }
        return 0;
    }

    static FieldAddUser MakeAdd(int objId, RideOnAction ride, long hp = 100, params (int Key, byte Value)[] passengers)
    {
        var u = new FieldAddUser
        {
            ObjectId = objId,
            User = new UserBlock { CharacterId = 42, Name = "Self", Gender = 1, Level = 50 },
            Position = new System.Numerics.Vector3(150, 150, 150),
            Rotation = new System.Numerics.Vector3(0, 0, 90),
            Ride = ride,
            Passengers = passengers ?? Array.Empty<(int, byte)>(),
        };
        u.Stats[0].Health = 100;
        u.Stats[1].Health = 100;
        u.Stats[2].Health = hp;
        return u;
    }

    Player SpawnBody()
    {
        var visual = new Node3D { Name = "Model" };
        var anim = new AnimationPlayer { Name = "Anim" };
        visual.AddChild(anim);
        var p = Player.Create(visual, anim, new NxController.FaceGrids());
        p.Name = "Player";
        AddChild(p);
        p.SetProcess(false);
        p.SetPhysicsProcess(false);
        p.ScriptDriven = true;
        return p;
    }

    async Task Run()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var field = new FieldStub(packs);
        AddChild(field);

        int normalId = PickLoadable(packs, builder, d => d.Type == 0 && d.SkillSetId == 0, 21000021, 50600001);
        int battleId = PickLoadable(packs, builder, d => d.Type == 1 && d.SkillSetId != 0);
        int objectId = PickLoadable(packs, builder, d => d.Type == 2);
        Check(normalId != 0, "no loadable normal mount row found in data");
        Check(battleId != 0, "no loadable battle mount row with skillSetID found in data");
        Check(objectId != 0, "no loadable object mount row found in data");
        if (normalId == 0 || battleId == 0 || objectId == 0) return;

        var live = new LiveSession();
        AddChild(live);
        ((System.Threading.CancellationTokenSource)typeof(LiveSession).GetField("exitCts", Any).GetValue(live)).Cancel();

        var t = typeof(LiveSession);
        var remote = new RemoteLayer(field, builder, 42);
        t.GetField("fieldBuilder", Any).SetValue(live, builder);
        t.GetField("remote", Any).SetValue(live, remote);

        var prep = t.GetMethod("PrepareOwnAddUserRide", Any);
        var tryBind = t.GetMethod("TryBindPlayer", Any);
        var drop = t.GetMethod("DropOwnPc", Any);
        var onRide = t.GetMethod("OnResponseRide", Any);
        var bindPendingField = t.GetField("bindPending", Any);
        var selfObjectField = t.GetField("selfObject", Any);
        var pendingField = t.GetField("pendingOwnRide", Any);
        Check(prep != null && tryBind != null && drop != null && onRide != null && pendingField != null, "LiveSession ride entry methods missing");
        if (prep == null || tryBind == null || drop == null || onRide == null || pendingField == null) return;

        var rideEvents = new List<Ms2.Ui.RideeRow>();
        live.OwnRideChanged += r => rideEvents.Add(r);

        // 1. All four RideOnAction types (0 base, 1 UseItem, 2 battle AdditionalEffect, 3 HideAndSeek object)
        var cases = new (byte Type, int RideId, int MountObj, bool Flag, bool ExpectSkillSet)[]
        {
            (0, normalId, 5001, false, false),
            (1, normalId, 5002, true, false),
            (2, battleId, 5003, false, true),
            (3, objectId, 5004, false, false),
        };
        foreach (var c in cases)
        {
            drop.Invoke(live, new object[] { false });
            var body = SpawnBody();
            rideEvents.Clear();
            var action = new RideOnAction(c.Type, c.RideId, c.MountObj, c.Flag, 50600001, 12345, 70000001, 1);
            var add = MakeAdd(100 + c.Type, action, hp: 100, (801, 0), (802, 1));
            selfObjectField.SetValue(live, add.ObjectId);
            live.Me.Apply(add);
            prep.Invoke(live, new object[] { add });
            bindPendingField.SetValue(live, true);
            tryBind.Invoke(live, null);

            Check(body.Mount != null, $"type {c.Type}: Player.Mount is null after own FieldAddUser");
            Check(live.OwnRidee?.Id == c.RideId, $"type {c.Type}: OwnRidee={live.OwnRidee?.Id}, expected {c.RideId}");
            Check(ReferenceEquals(live.OwnRideAction, action), $"type {c.Type}: OwnRideAction mismatch");
            Check(live.OwnNoBoarding == c.Flag, $"type {c.Type}: OwnNoBoarding={live.OwnNoBoarding}, expected {c.Flag}");
            Check(remote.OwnRideeObjectId == c.MountObj, $"type {c.Type}: remote.OwnRideeObjectId={remote.OwnRideeObjectId}, expected {c.MountObj}");
            Check(live.OwnPassengers.Count == 2 && live.OwnPassengers[801] == 0 && live.OwnPassengers[802] == 1,
                $"type {c.Type}: OwnPassengers mismatch ({live.OwnPassengers.Count})");
            Check(rideEvents.Count == 1 && rideEvents[0]?.Id == c.RideId, $"type {c.Type}: OwnRideChanged fired {rideEvents.Count} time(s)");
            Check((live.OwnSkillSets.Current != null) == c.ExpectSkillSet,
                $"type {c.Type}: OwnSkillSets.Current={(live.OwnSkillSets.Current?.Id.ToString() ?? "null")}, expected {(c.ExpectSkillSet ? "set" : "null")}");
            Check(pendingField.GetValue(live) == null, $"type {c.Type}: pendingOwnRide not consumed");

            drop.Invoke(live, new object[] { false });
            Check(live.OwnRideAction == null && pendingField.GetValue(live) == null && !live.OwnNoBoarding && live.OwnPassengers.Count == 0 && live.OwnSkillSets.Current == null,
                $"type {c.Type}: DropOwnPc did not clear ride state");
            RemoveChild(body);
            body.Free();
        }

        // 2. Deferred bind + pre-bind ResponseRide mode 6 flag update
        {
            drop.Invoke(live, new object[] { false });
            rideEvents.Clear();
            var action = new RideOnAction(1, normalId, 5100, false, 50600001, 55, 0, 0);
            var add = MakeAdd(200, action, hp: 100);
            selfObjectField.SetValue(live, add.ObjectId);
            live.Me.Apply(add);
            prep.Invoke(live, new object[] { add });
            bindPendingField.SetValue(live, true);
            tryBind.Invoke(live, null); // no Player node yet -> deferred
            Check(pendingField.GetValue(live) != null, "deferred bind dropped pendingOwnRide before Player existed");
            // mode 6 arrives before Player binds
            onRide.Invoke(live, new object[] { new ResponseRide(6, add.ObjectId, null, null, 0, 0, 0, 0, true) });
            var body = SpawnBody();
            tryBind.Invoke(live, null);
            Check(body.Mount != null && live.OwnRidee?.Id == normalId, "deferred bind did not mount Player");
            Check(live.OwnNoBoarding, "pre-bind ResponseRide mode 6 flag lost on deferred bind");
            drop.Invoke(live, new object[] { false });
            RemoveChild(body);
            body.Free();
        }

        // 3. Deferred bind cancelled by pre-bind ResponseRide mode 1 (e.g. DisableField)
        {
            drop.Invoke(live, new object[] { false });
            var action = new RideOnAction(1, normalId, 5101, false, 50600001, 56, 0, 0);
            var add = MakeAdd(201, action, hp: 100, (901, 0));
            selfObjectField.SetValue(live, add.ObjectId);
            live.Me.Apply(add);
            prep.Invoke(live, new object[] { add });
            bindPendingField.SetValue(live, true);
            onRide.Invoke(live, new object[] { new ResponseRide(1, add.ObjectId, null, new RideOffAction(12, 0), 0, 0, 0, 0, false) });
            Check(pendingField.GetValue(live) == null && live.OwnRideAction == null && live.OwnPassengers.Count == 0,
                "pre-bind ResponseRide mode 1 did not clear pending ride");
            var body = SpawnBody();
            tryBind.Invoke(live, null);
            Check(body.Mount == null && live.OwnRidee == null, "pre-bind ResponseRide mode 1 still mounted on bind");
            drop.Invoke(live, new object[] { false });
            RemoveChild(body);
            body.Free();
        }

        // 4. Repeat own FieldAddUser on the same field (mounted -> different mount, then mounted -> unmounted)
        {
            drop.Invoke(live, new object[] { false });
            var body = SpawnBody();
            rideEvents.Clear();
            var a1 = new RideOnAction(1, normalId, 5201, true, 50600001, 61, 0, 0);
            var add1 = MakeAdd(202, a1, hp: 100, (910, 0));
            selfObjectField.SetValue(live, add1.ObjectId);
            live.Me.Apply(add1);
            prep.Invoke(live, new object[] { add1 });
            bindPendingField.SetValue(live, true);
            tryBind.Invoke(live, null);
            Check(body.Mount != null && live.OwnRidee?.Id == normalId, "repeat-add setup did not mount");

            // Repeat add with battle mount replaces the normal mount
            rideEvents.Clear();
            var a2 = new RideOnAction(2, battleId, 5202, false, 0, 0, 70000001, 1);
            var add2 = MakeAdd(202, a2, hp: 100);
            live.Me.Apply(add2);
            prep.Invoke(live, new object[] { add2 });
            bindPendingField.SetValue(live, true);
            tryBind.Invoke(live, null);
            Check(body.Mount != null && live.OwnRidee?.Id == battleId, $"repeat-add swap left ridee={live.OwnRidee?.Id}, expected {battleId}");
            Check(!live.OwnNoBoarding && live.OwnPassengers.Count == 0 && live.OwnSkillSets.Current != null, "repeat-add swap state mismatch");
            Check(rideEvents.Count == 2 && rideEvents[0] == null && rideEvents[1]?.Id == battleId, "repeat-add swap did not emit off then on");

            // Repeat add without ride dismounts cleanly
            rideEvents.Clear();
            var add3 = MakeAdd(202, null, hp: 100);
            live.Me.Apply(add3);
            prep.Invoke(live, new object[] { add3 });
            bindPendingField.SetValue(live, true);
            tryBind.Invoke(live, null);
            Check(body.Mount == null && live.OwnRidee == null && live.OwnRideAction == null && live.OwnSkillSets.Current == null,
                "repeat-add unmounted left stale mount");
            Check(rideEvents.Count == 1 && rideEvents[0] == null, "repeat-add unmounted did not notify ride off");
            drop.Invoke(live, new object[] { false });
            RemoveChild(body);
            body.Free();
        }

        // 4b. The body that stays for a channel change that keeps the field: the own effects' skill set comes while it is not bound yet
        {
            drop.Invoke(live, new object[] { false });
            var body = SpawnBody();
            int setId = RideData.Load(packs, battleId).SkillSetId;
            var add = MakeAdd(205, null, hp: 100);
            selfObjectField.SetValue(live, add.ObjectId);
            live.Me.Apply(add);
            prep.Invoke(live, new object[] { add });
            t.GetField("player", Any).SetValue(live, body);
            t.GetField("channelBody", Any).SetValue(live, body);
            bindPendingField.SetValue(live, true);
            live.OwnBuffSkillSets.On(setId);
            Check(live.OwnSkillSets.Current == null, "kept body: the effect's skill set does not wait for the bind");
            tryBind.Invoke(live, null);
            Check(!(bool)bindPendingField.GetValue(live) && t.GetField("channelBody", Any).GetValue(live) == null, "kept body: not bound");
            Check(live.OwnSkillSets.Current?.Id == setId, $"kept body: skill set {live.OwnSkillSets.Current?.Id ?? 0} after the bind, expected {setId}");
            live.OwnBuffSkillSets.Off(setId);
            Check(live.OwnSkillSets.Current == null, "kept body: the skill set stays after its effect ended");
            drop.Invoke(live, new object[] { false });
            RemoveChild(body);
            body.Free();
        }

        // 5. Dead own FieldAddUser while riding (Health == 0 + Ride != null)
        {
            drop.Invoke(live, new object[] { false });
            var body = SpawnBody();
            var action = new RideOnAction(1, normalId, 5301, false, 50600001, 71, 0, 0);
            var deadAdd = MakeAdd(203, action, hp: 0);
            selfObjectField.SetValue(live, deadAdd.ObjectId);
            live.Me.Apply(deadAdd);
            prep.Invoke(live, new object[] { deadAdd });
            bindPendingField.SetValue(live, true);
            tryBind.Invoke(live, null);
            Check(body.DeadFlag && body.State == Player.MoveState.Fall, $"dead-on-entry state={body.State}, deadFlag={body.DeadFlag}");
            Check(body.Mount != null && live.OwnRidee?.Id == normalId && ReferenceEquals(live.OwnRideAction, action),
                "dead-on-entry with ride did not mount");
            drop.Invoke(live, new object[] { false });
            RemoveChild(body);
            body.Free();
        }

        // 6. ResetSessionCaches clears pendingOwnRide and OwnNoBoarding
        {
            var action = new RideOnAction(1, normalId, 5401, true, 50600001, 81, 0, 0);
            var add = MakeAdd(204, action, hp: 100, (920, 0));
            prep.Invoke(live, new object[] { add });
            onRide.Invoke(live, new object[] { new ResponseRide(6, add.ObjectId, null, null, 0, 0, 0, 0, true) });
            live.ResetSessionCaches();
            Check(pendingField.GetValue(live) == null && live.OwnRideAction == null && !live.OwnNoBoarding && live.OwnPassengers.Count == 0,
                "ResetSessionCaches did not clear pendingOwnRide / OwnNoBoarding / OwnPassengers");
        }

        // 7. Type-1 FieldAddUser.Ride with UGC look: async decode on first field enter, then sync cached hit after DropOwnPc + second enter
        {
            const int ugcItemId = 50600045;
            var items = GameTables.Shared(packs, GameOptions.StringLanguage).Items;
            var ugcItem = items.Get(ugcItemId);
            Check(ugcItem != null && ugcItem.Type == 9 && ugcItem.HasCubeTextureMesh && ugcItem.RideeId != 0,
                $"designable mount item {ugcItemId} missing in data");
            if (ugcItem != null && ugcItem.HasCubeTextureMesh && ugcItem.RideeId != 0)
            {
                string key = $"item/ms2/01/{ugcItemId}/{System.Environment.ProcessId}9551.m2u";
                string file = CubeLooks.FileName(key);
                string userFile = ProfileImageService.ItemDir + file;
                string globalFile = ProjectSettings.GlobalizePath(userFile);
                Player body1 = null, body2 = null;
                try
                {
                    DirAccess.MakeDirRecursiveAbsolute(ProfileImageService.ItemDir);
                    File.WriteAllBytes(globalFile, MakeValidM2u());
                    ProfileImageService.Attach(live);
                    ProfileImageService.ReleaseLooks();
                    ProfileImageService.Looks.Host = "";

                    var ugcAction = new RideOnAction(1, ugcItem.RideeId, 5501, false, ugcItemId, 9551, 0, 0,
                        new UgcLook { Uid = 9551, Url = key, ItemName = "Portal UGC Mount" });

                    // First field enter: async decode from ItemDir via PrepareOwnAddUserRide -> TryBindPlayer
                    drop.Invoke(live, new object[] { false });
                    body1 = SpawnBody();
                    var add1 = MakeAdd(205, ugcAction, hp: 100);
                    selfObjectField.SetValue(live, add1.ObjectId);
                    live.Me.Apply(add1);
                    prep.Invoke(live, new object[] { add1 });
                    bindPendingField.SetValue(live, true);
                    tryBind.Invoke(live, null);
                    Check(body1.Mount != null, "ugc field enter 1: Player.Mount is null");
                    var target1 = body1.Mount != null ? CubeLookDraw.TargetIn(body1.Mount.Visual, body1.Mount.ModelData, ugcItem.UccMesh) : null;
                    Check(target1 != null, "ugc field enter 1: look target mesh missing");
                    await WaitUntil(() => target1 != null && HasDecal(target1.GetSurfaceOverrideMaterial(0)));
                    var cachedTex = ProfileImageService.LookTexture(file);
                    Check(cachedTex != null, "ugc field enter 1: ProfileImageService.LookTexture null after async decode");
                    Check(target1 != null && HasDecal(target1.GetSurfaceOverrideMaterial(0), cachedTex),
                        "ugc field enter 1: decoded UGC look texture not applied");

                    // Portal / field change (DropOwnPc) + second enter: cached texture applies synchronously on same frame
                    drop.Invoke(live, new object[] { false });
                    RemoveChild(body1);
                    body1.Free();
                    body1 = null;

                    body2 = SpawnBody();
                    var add2 = MakeAdd(206, ugcAction, hp: 100);
                    selfObjectField.SetValue(live, add2.ObjectId);
                    live.Me.Apply(add2);
                    prep.Invoke(live, new object[] { add2 });
                    bindPendingField.SetValue(live, true);
                    tryBind.Invoke(live, null);
                    Check(body2.Mount != null, "ugc field enter 2: Player.Mount is null");
                    var target2 = body2.Mount != null ? CubeLookDraw.TargetIn(body2.Mount.Visual, body2.Mount.ModelData, ugcItem.UccMesh) : null;
                    Check(target2 != null && HasDecal(target2.GetSurfaceOverrideMaterial(0), cachedTex),
                        "ugc field enter 2: cached UGC look texture did not apply synchronously");
                    drop.Invoke(live, new object[] { false });
                }
                finally
                {
                    if (body1 != null && IsInstanceValid(body1)) { RemoveChild(body1); body1.Free(); }
                    if (body2 != null && IsInstanceValid(body2)) { RemoveChild(body2); body2.Free(); }
                    ProfileImageService.ReleaseLooks();
                    if (File.Exists(globalFile)) File.Delete(globalFile);
                }
            }
        }

        // 8. A new MyPC ends every own state record without a send: the re-add of the own pc (scenestategame.cpp:11115-11120,
        // the old body dropped with its state manager, worldservice_1.cpp:3126-3145) and the field change (SetMyPC(0)).
        // Each record is started, the new body comes, then the records are checked gone and the recall cast, past its
        // duration, finishes nothing (its finish would send the party recall). The body holds one state at a time, so the
        // homemade and the nurturing record take turns. While the new body comes the session has a game connection that
        // holds its sends (a fake one): every packet the session sends then is counted, and none may go out (the fake has
        // no send queue, so a send through it also throws; the throw is counted as well).
        string recordsSeen = "";
        var gameField = t.GetField("game", Any);
        var wireHomemade = t.GetMethod("WireHomemadePlayer", Any);
        foreach (bool againPath in new[] { true, false })
        foreach (bool homemade in new[] { true, false })
        {
            drop.Invoke(live, new object[] { false });
            var body = SpawnBody();
            var add = MakeAdd(207, null, hp: 100);
            selfObjectField.SetValue(live, add.ObjectId);
            live.Me.Apply(add);
            prep.Invoke(live, new object[] { add });
            bindPendingField.SetValue(live, true);
            tryBind.Invoke(live, null);

            live.RecallCast.Start(RecallChecks.NoScroll, 1, "");
            live.SummonState.Start(1, false, null);
            live.React.Begin(ReactState.KindCreate, new Ms2.Formats.World.ReactorTable.Reactor { Id = 1 }, "");
            live.StartTaxiCall(2000001, 1);
            t.GetMethod("BeginCashCall", Any).Invoke(live, new object[] { 1, 1L, 2000001 });
            t.GetMethod("BeginHomeCall", Any).Invoke(live, new object[] { 1 });
            var treeHostType = t.GetNestedType("TreeWateringHost", Any);
            var tree = new TreeWateringState((ITreeWateringHost)Activator.CreateInstance(treeHostType, Any, null, new object[] { live }, null));
            t.GetField("treeWatering", Any).SetValue(live, tree);
            tree.Begin(TreeWateringAction.KindWater, 1000, "");
            string bodyRecord = homemade ? "homemade" : "nurturing";
            wireHomemade.Invoke(live, new object[] { body });
            bool bodyStarted = homemade ? body.EnterHomemade(HomemadeState.SubSuccess) : body.EnterNurturing(NurturingState.SubEat);
            bool BodyRecordOn() => homemade ? body.Homemade.Active || body.State == Player.MoveState.Homemade
                : body.Nurturing.Active || body.State == Player.MoveState.Nurturing;
            Check(bodyStarted && BodyRecordOn(), $"records setup: {bodyRecord} entered {bodyStarted}, state {body.State}");
            object cash = t.GetField("cashCall", Any).GetValue(live), home = t.GetField("homeCall", Any).GetValue(live);
            Check(live.RecallCast.IsCasting && live.SummonState.IsCasting && live.React.Active && live.TaxiCalling && cash != null && home != null,
                $"records setup: recall {live.RecallCast.IsCasting}, summon {live.SummonState.IsCasting}, react {live.React.Active}, taxi {live.TaxiCalling}, cash {cash != null}, home {home != null}");

            string path = (againPath ? "re-add" : "field change") + " with " + bodyRecord;
            var sent = new List<string>();
            void Tap(Ms2.Net.Wire.IOutPacket pk) => sent.Add(pk.GetType().Name);
            var fakeGame = new Ms2.Net.TcpTransport();
            var fakeChannel = (Ms2.Net.Wire.MapleChannel)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Ms2.Net.Wire.MapleChannel));
            typeof(Ms2.Net.Wire.MapleChannel).GetField("profile", Any).SetValue(fakeChannel, Ms2.Net.ProtocolProfile.Default);
            typeof(Ms2.Net.TcpTransport).GetField("session", Any).SetValue(fakeGame, new Ms2.Net.ClientSession(fakeChannel));
            live.SendTap += Tap;
            gameField.SetValue(live, fakeGame);
            try
            {
                if (againPath)
                {
                    live.Me.Apply(add);
                    prep.Invoke(live, new object[] { add });
                    bindPendingField.SetValue(live, true);
                    tryBind.Invoke(live, null);
                }
                else drop.Invoke(live, new object[] { false });
            }
            catch (TargetInvocationException e) { sent.Add("(threw " + e.InnerException?.GetType().Name + ")"); }
            finally
            {
                gameField.SetValue(live, null);
                live.SendTap -= Tap;
                fakeGame.Dispose();
            }
            Check(sent.Count == 0, $"{path}: the new body sent {sent.Count} packets: {string.Join(", ", sent)}");

            var left = new List<string>();
            if (live.RecallCast.IsCasting) left.Add("recall");
            if (live.SummonState.IsCasting) left.Add("summon");
            if (live.React.Active) left.Add("react");
            if (live.TaxiCalling) left.Add("taxi");
            if (t.GetField("cashCall", Any).GetValue(live) != null) left.Add("cash call");
            if (t.GetField("homeCall", Any).GetValue(live) != null) left.Add("home call");
            if (t.GetField("treeWatering", Any).GetValue(live) != null) left.Add("tree watering");
            if (BodyRecordOn()) left.Add(bodyRecord);
            Check(left.Count == 0, $"{path}: own state records outlived the old body: {string.Join(", ", left)}");
            Check(tree.Finished && !tree.Sent, $"{path}: tree watering finished {tree.Finished}, sent {tree.Sent}");

            // past the 1 ms cast: an outliving recall would finish here and send its request
            if (againPath) selfObjectField.SetValue(live, add.ObjectId);
            ulong until = Time.GetTicksMsec() + 5;
            while (Time.GetTicksMsec() < until) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check(!live.RecallCast.Tick(false) && !live.SummonState.Tick(false), $"{path}: a cast finished after the new body came");
            recordsSeen += (recordsSeen.Length > 0 ? ", " : "") + $"{path} ended {8 - left.Count}/8, sent {sent.Count}";

            drop.Invoke(live, new object[] { false });
            RemoveChild(body);
            body.Free();
        }

        RideReturns(live, normalId, battleId, prep, tryBind, drop, onRide);
        GD.Print($"own_ride_field_enter: verified normal={normalId}, battle={battleId}, object={objectId}; state records: {recordsSeen}");
    }

    /// <summary>MyPC::SendRequestRideMode1 (mypc.cpp:3566-3590) for the ladder's RideOffActionTakeLR(1), whose m_n20 is 0, and what
    /// becomes of the kept ride item (m_sp1608).</summary>
    void RideReturns(LiveSession live, int normalId, int battleId, MethodInfo prep, MethodInfo tryBind, MethodInfo drop, MethodInfo onRide)
    {
        var t = typeof(LiveSession);
        drop.Invoke(live, new object[] { false });
        var body = SpawnBody();
        var add = MakeAdd(900, null);
        t.GetField("selfObject", Any).SetValue(live, add.ObjectId);
        live.Me.Apply(add);
        prep.Invoke(live, new object[] { add });
        t.GetField("bindPending", Any).SetValue(live, true);
        tryBind.Invoke(live, null);
        int notices = 0;
        var sink = live.SystemNoticeSink;
        live.SystemNoticeSink = _ => notices++;
        void On(byte type, int ride, long uid) => onRide.Invoke(live, new object[] { new ResponseRide(0, add.ObjectId, new RideOnAction(type, ride, 5900, false, 50600001, uid, 0, 0), null, 0, 0, 0, 0, false) });
        void Off(RideOffAction a) => onRide.Invoke(live, new object[] { new ResponseRide(1, add.ObjectId, null, a, 0, 0, 0, 0, false) });
        var takeLr = new RideOffTakeLR(1, 1, RideOff.LadderType);

        On(2, battleId, 0);
        Check(live.OwnRidee?.Id == battleId, $"return setup: riding {live.OwnRidee?.Id}, want {battleId}");
        int offs = live.ForcedRideOffsSent;
        bool sent = body.RequestRideOffTakeLR(1, RideOff.LadderType);
        Check(!sent && live.ForcedRideOffsSent == offs && notices == 1, $"battle mount at a ladder: sent {sent}, {live.ForcedRideOffsSent - offs} ride offs, {notices} notices; want none sent and 1 notice");
        sent = body.RequestRideOffAutoClimb();
        Check(!sent && live.ForcedRideOffsSent == offs && notices == 2, $"battle mount at a wall: sent {sent}, {notices} notices; want none sent and 2 notices");
        bool wait = body.RequestRideOffWater();
        Check(!wait && live.ForcedRideOffsSent == offs && notices == 3, $"battle mount on water: asks again {wait}, {notices} notices; want no and 3 notices");
        Off(new RideOffAction(0, 0));

        On(1, normalId, 9001);
        sent = body.RequestRideOffTakeLR(1, RideOff.LadderType);
        bool again = body.RequestRideOffTakeLR(1, RideOff.LadderType);
        Check(sent && !again && live.ForcedRideOffsSent == offs + 1 && notices == 3, $"ride item at a ladder: sent {sent}, again {again}, {live.ForcedRideOffsSent - offs} ride offs, {notices} notices");
        wait = body.RequestRideOffWater();
        Check(wait && live.ForcedRideOffsSent == offs + 1, $"on water while the ladder's ride off waits: asks again {wait}, {live.ForcedRideOffsSent - offs} ride offs; want yes and 1");
        Off(takeLr);
        Check(body.Mount == null && live.RideReturnPending, $"ride item off at a ladder: mounted {body.Mount != null}, kept {live.RideReturnPending}");
        On(1, normalId, 9002);
        Check(!live.RideReturnPending, "another mount keeps the item of the one before");
        Off(new RideOffAction(0, 0));
        Check(!live.RideReturnPending, "off by choice and a mount waits to come back");

        On(1, normalId, 9001);
        Off(takeLr);
        var summons = (ISummonHost)Activator.CreateInstance(t.GetNestedType("SummonHost", Any), Any, null, new object[] { live }, null);
        summons.Send(new PetSummonRequest(1));
        Check(live.RideReturnPending, "a pet summon drops the kept ride item");
        summons.Send(new RideOnItemRequest(normalId, 9002, false));
        Check(!live.RideReturnPending, "a summon asked for another mount and the kept one still comes");

        live.SummonState.Start(9002, false, null);
        Check(live.SummonState.IsCasting, "return setup: no summon casts");
        On(1, normalId, 9001);
        Check(live.OwnRidee?.Id == normalId && !live.SummonState.IsCasting, $"a mount came (riding {live.OwnRidee?.Id}) and the summon still casts {live.SummonState.IsCasting}");
        live.SystemNoticeSink = sink;
        drop.Invoke(live, new object[] { false });
        RemoveChild(body);
        body.Free();
    }
}
