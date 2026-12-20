using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Ui.Skills;
using Ms2Godot.Movement;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/buff_mount.tscn, game data) of the battle mount suspension of an effect on another player through the
/// real remote layer (AdditionalCli::Update, additionalcli_1.cpp:269-296; PCBase::IsBattleRiding, pcbase.cpp:3182-3187):
/// - on a battle mount the effect without allowBattleRidingState is suspended (m_bSuspended), one that allows it is not; the scale
///   walk tests only m_bEnabled, so the suspended effect's scale holds;
/// - on a mount of another type nothing is suspended;
/// - dismounting lifts the suspension;
/// - the body keeps the buff's scale on the seat and after the dismount;
/// - the own mount's own list (<see cref="OwnMount"/>): keep effect on the mount's visual, alpha 0 hide and its remove, scale,
///   stun latch, and the list with its keep effect dropped at the ride off.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class BuffMountCheck : Node3D
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    readonly System.Collections.Generic.List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    static readonly System.Collections.Generic.Dictionary<uint, ushort> Levels = new();
    static BuffPacket Add(int key, uint id) => new(BuffPacket.Add, 5, key, 6, 0, new BuffState(0, uint.MaxValue, id, Levels.GetValueOrDefault(id, (ushort)1), 1, 1), 0);

    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var field = new FieldStub(packs);
        AddChild(field);
        var layer = new RemoteLayer(field, builder, 1);
        var table = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage).Additional;
        uint Find(System.Func<AdditionalLevelData, bool> want, params uint[] ids) =>
            ids.FirstOrDefault(i =>
            {
                for (ushort lv = 1; lv <= 6; lv++)
                    if (table.GetLevel(i, lv) is { } l && want(l)) { Levels[i] = lv; return true; }
                return false;
            });
        uint scaled = Find(l => l.Scale > 0f && !l.AllowBattleRidingState, 10300175, 19900032, 120020047, 40361111);
        uint allowed = Find(l => l.AllowBattleRidingState, 49283001);
        Check(scaled != 0, "no effect with a scale that is dropped on a battle mount");
        Check(allowed != 0, "no effect that allows the battle mount");

        Mount battle = null, other = null;
        foreach (var e in packs.List("Xml").Where(e => e.StartsWith("riding/", System.StringComparison.OrdinalIgnoreCase)).Order(System.StringComparer.Ordinal))
        {
            if (!int.TryParse(Path.GetFileNameWithoutExtension(e), out int id)) continue;
            Mount m;
            try { m = Mount.Load(packs, builder, id); } catch (System.Exception) { continue; }
            bool isBattle = m.Data.Type == Ms2.Ui.RideOff.TypeBattle;
            if (isBattle && battle == null) battle = m; else if (!isBattle && other == null) other = m; else m.Visual.Free();
            if (battle != null && other != null) break;
        }
        Check(battle != null && other != null, "the data has no battle mount and a normal mount");
        if (scaled == 0 || allowed == 0 || battle == null || other == null) { Done(); return; }
        int battleId = battle.Data.Id, otherId = other.Data.Id;
        battle.Visual.Free(); other.Visual.Free();

        var u = new FieldAddUser { ObjectId = 5, User = new UserBlock { Name = "r5", CharacterId = 105, Gender = 1 } };
        u.Stats[0].Health = 100; u.Stats[2].Health = 100;
        layer.Tracker.Events.Enqueue(new UserAddedEvent(0, u, false));
        layer._Process(0);
        var users = (IDictionary)typeof(RemoteLayer).GetField("users", Private).GetValue(layer);
        var r = users[5];
        var pc = (RemotePc)r.GetType().GetField("Pc").GetValue(r);
        var visual = (Node3D)r.GetType().GetField("Visual").GetValue(r);
        var list = layer.BuffsOf(5);
        Check(pc != null && list != null, "the player or its list is missing");
        if (pc == null || list == null) { Done(); return; }
        float target = 1f + table.GetLevel(scaled, Levels[scaled]).Scale;

        list.Apply(Add(1, scaled));
        list.Apply(Add(2, allowed));
        layer._Process(0.016f);
        Check(pc.ScaleA8 == target, $"on foot the scale target {pc.ScaleA8}, expected {target}");
        // the body's own scale: RideeInterpolator sets the rider's translation and rotation only (rideeinterpolator.cpp:94-95)
        void Settle() { for (int i = 0; i < 40; i++) layer._Process(0.05f); }
        Settle();
        Check(Mathf.IsEqualApprox(visual.Scale.X, target), $"on foot the body's scale {visual.Scale.X}, expected {target}");

        layer.OnRide(new ResponseRide(0, 5, new RideOnAction(0, otherId, 5005, false, 0, 0, 0, 0), null, 0, 0, 0, 0, false));
        layer._Process(0.016f);
        Check(pc.Ridee != null, "the normal mount was not made");
        Check(pc.ScaleA8 == target, $"on a normal mount the scale target {pc.ScaleA8}, expected {target}");
        Check(list.Find(1)?.Suspended == false, "the effect was suspended on a normal mount");
        Settle();
        Check(Mathf.IsEqualApprox(visual.Scale.X, target), $"on the seat the body's scale {visual.Scale.X}, expected {target}");
        layer.OnRide(new ResponseRide(1, 5, null, new RideOffAction(0, 0), 0, 0, 0, 0, false));
        layer._Process(0.016f);

        layer.OnRide(new ResponseRide(0, 5, new RideOnAction(0, battleId, 5006, false, 0, 0, 0, 0), null, 0, 0, 0, 0, false));
        layer._Process(0.016f);
        Check(pc.Ridee != null, "the battle mount was not made");
        Check(list.Find(1)?.Suspended == true, "the effect without allowBattleRidingState was not suspended on the battle mount");
        Check(list.Find(2)?.Suspended == false, "the effect with allowBattleRidingState was suspended on the battle mount");
        Check(pc.ScaleA8 == target, $"on the battle mount the scale target {pc.ScaleA8}, expected {target} (GetScaleMultiplier tests only the enabled flag, so a suspended effect still scales)");

        layer.OnRide(new ResponseRide(1, 5, null, new RideOffAction(0, 0), 0, 0, 0, 0, false));
        layer._Process(0.016f);
        Check(list.Find(1)?.Suspended == false, "the effect stayed suspended after the dismount");
        Check(pc.ScaleA8 == target, $"after the dismount the scale target {pc.ScaleA8}, expected {target}");
        Settle();
        Check(Mathf.IsEqualApprox(visual.Scale.X, target), $"after the dismount the body's scale {visual.Scale.X}, expected {target}");
        GD.Print($"buff mount: scale id {scaled} -> {target}, kept id {allowed}, battle mount {battleId}, normal mount {otherId}");
        OwnMount(packs, builder, otherId, table.GetLevel(Stun, 1)?.KeepEffect ?? "");
        Done();
    }

    const uint Stun = 10500051;
    const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;

    /// <summary>
    /// The own mount's own list through the session (OnBuff's owner routing, FUN_141bd1200, scenestategame.cpp:7591-7603, and
    /// the Ridee's whole AdditionalCliList::Update, additionalcli_2.cpp:448-453): a buff whose owner is the mount's object id
    /// goes to its list, not the rider's; its keep effect hangs on the mount's visual (UpdateEffects' SetActor); its alpha 0
    /// hides the mount (FUN_140972770's AddHideReason(3)) and its remove shows it again; its scale eases the mount's body
    /// (PCBase::vfunc_52); its stun latches (FUN_1409713b0); the ride off drops the list with its keep effect (ClearAll).
    /// </summary>
    void OwnMount(PackSet packs, ModelBuilder builder, int rideId, string keepXml)
    {
        Check(keepXml.Length > 0, $"the stun {Stun} has no keep effect");
        var field = new FieldStub(packs);
        AddChild(field);
        var fx = new RegionSkills(packs, builder) { Name = "RegionSkills" };
        field.AddChild(fx);
        var kept = (IDictionary)typeof(RegionSkills).GetField("kept", Private).GetValue(fx);

        var live = new LiveSession();
        AddChild(live);
        var t = typeof(LiveSession);
        ((System.Threading.CancellationTokenSource)t.GetField("exitCts", Any).GetValue(live)).Cancel();
        var instance = t.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
        instance.SetValue(null, live);   // the remote layer's BuffActor finds the own helpers' nodes through it
        var remote = new RemoteLayer(field, builder, 42);
        t.GetField("fieldBuilder", Any).SetValue(live, builder);
        t.GetField("remote", Any).SetValue(live, remote);

        var levels = new System.Collections.Generic.Dictionary<uint, AdditionalLevelData>
        {
            [1] = new() { Level = 1, KeepEffect = keepXml },
            [2] = new() { Level = 1, AlphaBlending = 0f, Hide = 1 },
            [3] = new() { Level = 1, Scale = 0.5f },
            [4] = new() { Level = 1, Stun = 1 },
        };
        live.HelperBuffLevelOf = (id, _) => levels.GetValueOrDefault(id);

        var visual = new Node3D { Name = "Model" };
        var anim = new AnimationPlayer { Name = "Anim" };
        visual.AddChild(anim);
        var body = Player.Create(visual, anim, new NxController.FaceGrids());
        body.Name = "Player";
        AddChild(body);
        body.SetProcess(false);
        body.SetPhysicsProcess(false);
        body.ScriptDriven = true;

        const int self = 100, mountObj = 7001;
        var add = new FieldAddUser
        {
            ObjectId = self,
            User = new UserBlock { CharacterId = 42, Name = "Self", Gender = 1, Level = 50 },
            Position = new System.Numerics.Vector3(150, 150, 150),
            Ride = new RideOnAction(0, rideId, mountObj, false, 0, 0, 0, 0),
        };
        add.Stats[0].Health = 100; add.Stats[1].Health = 100; add.Stats[2].Health = 100;
        t.GetField("selfObject", Any).SetValue(live, self);
        live.Me.Apply(add);
        t.GetMethod("PrepareOwnAddUserRide", Any).Invoke(live, new object[] { add });
        t.GetField("bindPending", Any).SetValue(live, true);
        t.GetMethod("TryBindPlayer", Any).Invoke(live, null);
        var mount = body.Mount;
        Check(mount?.Visual != null && remote.OwnRideeObjectId == mountObj, $"the own mount was not made (object {remote.OwnRideeObjectId})");
        if (mount?.Visual == null || remote.OwnRideeObjectId != mountObj) { instance.SetValue(null, null); return; }
        var mountVisual = mount.Visual;
        var viewAt = mountVisual.GlobalPosition;   // the ride off frees the mount; the effects after it are seen from here
        fx.ViewerOf = () => EffectView.Client(IsInstanceValid(mountVisual) && mountVisual.IsInsideTree() ? mountVisual.GlobalPosition : viewAt);

        var buffOwner = t.GetMethod("BuffOwner", Any);
        var onBuff = t.GetMethod("OnBuff", Any);   // the 0x47 handler's whole body: the actor by the owner id, then its list
        var update = t.GetMethod("HelperBuffUpdate", Any);
        BuffPacket Packet(byte mode, int key, uint id) =>
            new(mode, mountObj, key, 6, 0, mode == BuffPacket.Remove ? null : new BuffState(0, uint.MaxValue, id, 1, 1, 1), 0);
        void Send(BuffPacket b)
        {
            var owner = buffOwner.Invoke(live, new object[] { b });
            Check(owner is HelperBuffRouter.Owner.Ridee, $"the mount's buff {b.Key} routed to {owner}, want the mount's own list");
            onBuff.Invoke(live, new object[] { b });
        }
        int keepHandle = 0;
        void Played(string xml, int owner, int h) { if (owner == mountObj && h > 0) keepHandle = h; }
        RemoteLayer.BuffEffectPlayed += Played;
        try
        {
            Send(Packet(BuffPacket.Add, 1, 1));
            update.Invoke(live, null);
            Check(live.OwnRideeBuffs?.Find(1) != null, "the mount's keep buff is not in the mount's list");
            Check(live.OwnBuffList?.Find(1) == null, "the mount's keep buff went to the rider's list");
            bool onMount = false;
            if (keepHandle != 0 && kept.Contains(keepHandle))
                foreach (Node3D n in (IEnumerable)kept[keepHandle])
                    if (IsInstanceValid(n) && mountVisual.IsAncestorOf(n)) onMount = true;
            Check(keepHandle != 0 && kept.Contains(keepHandle), $"the mount's keep effect '{keepXml}' did not spawn (handle {keepHandle})");
            Check(onMount, $"the mount's keep effect {keepHandle} does not hang on the mount's visual");

            Send(Packet(BuffPacket.Add, 2, 2));
            update.Invoke(live, null);
            Check(mount.Hidden && !mountVisual.Visible, $"the alpha 0 buff left the mount shown (hidden {mount.Hidden}, visible {mountVisual.Visible})");
            Send(Packet(BuffPacket.Remove, 2, 2));
            update.Invoke(live, null);
            Check(!mount.Hidden && mountVisual.Visible, "the alpha 0 buff's remove left the mount hidden");

            Send(Packet(BuffPacket.Add, 3, 3));
            var router = (HelperBuffRouter)t.GetField("helperBuffs", Any).GetValue(live);
            Check(router != null, "no helper list was made: the mount's buffs never reached the mount");
            for (int i = 0; router != null && i < 40; i++) router.Update(true, 0.05f);
            Check(Mathf.IsEqualApprox(mount.BuffRatio, 1.5f) && Mathf.IsEqualApprox(mountVisual.Scale.X, mount.BaseScale * 1.5f),
                $"the mount's scale ratio {mount.BuffRatio} / body {mountVisual.Scale.X}, expected 1.5 x {mount.BaseScale}");
            Check(Mathf.IsEqualApprox(body.Visual.Scale.X, 1f), $"the mount's scale buff scaled the rider ({body.Visual.Scale.X})");

            Send(Packet(BuffPacket.Add, 4, 4));
            update.Invoke(live, null);
            Check(live.OwnRideeStunned, "the mount's stun buff did not latch its list's stun");

            t.GetMethod("OnResponseRide", Any).Invoke(live, new object[] { new ResponseRide(1, self, null, new RideOffAction(12, 0), 0, 0, 0, 0, false) });
            Check(live.OwnRideeBuffs == null && !live.OwnRideeStunned, "the ride off left the mount's list");
            Check(keepHandle == 0 || !kept.Contains(keepHandle), $"the ride off left the mount's keep effect {keepHandle}");
            GD.Print($"buff mount: own mount {rideId} keep '{keepXml}' -> {keepHandle}");
        }
        finally
        {
            RemoteLayer.BuffEffectPlayed -= Played;
            instance.SetValue(null, null);
        }
    }

    void Done()
    {
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "buff mount: ok" : $"buff mount: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
