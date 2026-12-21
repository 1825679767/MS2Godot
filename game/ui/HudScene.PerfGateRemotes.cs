using Godot;
using System.Text.Json.Nodes;
using Ms2.Net.Packets;
using Ms2.Net.Replay;

namespace Ms2Godot.Ui;

/// <summary>
/// The perf gate's other players: a <see cref="Net.RemoteLayer"/> on the offline field, fed the events a live field's
/// game connection gives it. <see cref="GateRemoteCount"/> players (MS2_PERF_GATE_REMOTES, default 20) are added around the
/// own one, wearing its offline look, with the minimap's proxies wired as the HUD wires a live field's
/// (<see cref="WatchMinimapPings"/>). The spawn is its own entry (remotes_spawn); the remotes window then has each player
/// send a walk record every 6 frames (100 ms, the client's sync cadence while moving) along the own player's walk of the
/// move window (each player at its own place on it), a jump every 300 and a normal attack cast every 120, each player on
/// its own frame offset.
/// </summary>
public partial class HudScene
{
    static readonly int GateRemoteCount = int.TryParse(TestHooks.Env(Hook.PERF_GATE_REMOTES), out var gr) && gr >= 0 ? gr : 20;
    /// <summary>MS2_PERF_GATE_REMOTE_JOBS=1: the players are of every job in turn, both genders, each with its job's whole
    /// first-rank skill tab at the table's max levels, as a crowded live field's players are sent (the first-cast prefetch's
    /// load). Off by default: the gate's players then carry no tab.</summary>
    static readonly bool GateRemoteJobs = TestHooks.Env(Hook.PERF_GATE_REMOTE_JOBS) == "1";
    static readonly int[] GateJobs = { 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110 };
    /// <summary>MS2_PERF_GATE_REMOTE_WEAPON=item id: the players wear that right-hand weapon (an idle-effect one, as the staff
    /// 15200152 with its particles), and in the remotes window each puts it off and on again every GateRemoteSwap frames on
    /// its own offset, through the put-off and put-on a live field's packets give (RemoteLayer.PutOff / PutOn). Off by
    /// default, not for baselines: the equip churn of a crowded field (its models, idle effects and kfm models made and freed).
    /// Should it enter baseline.json, its jit_methods bands come from runs with the shared effect nif parts (EffectNif.MeshesFor):
    /// their first spawn compiles about 55 methods more (remotes_spawn.session.jit_methods about 520, against about 460 without).</summary>
    static readonly int GateRemoteWeapon = int.TryParse(TestHooks.Env(Hook.PERF_GATE_REMOTE_WEAPON), out var gw) && gw > 0 ? gw : 0;
    const int GateRemoteSwap = 150;
    const long GateRemoteWeaponUid = 0x71000000L;
    /// <summary>The players' spawn frame (after the move window), the fewest frames from it to the remotes window, and the
    /// most frames it waits past those for the spawn to settle (<see cref="GateRemotesSettled"/>).</summary>
    const int GateRemotesAt = 100 + GateIdle + 30 + GateQuiet + GateIdle + GateQuiet + GateIdle + 30;
    const int GateRemoteSettle = 120, GateRemoteSettleCap = 3600, GateRemoteSpawnCap = 600, GateRemoteBase = 0x10000;
    /// <summary>The remotes window's start frame, set once the spawn settled.</summary>
    int? gateRemoteStartAt;
    bool gateSpawnDone;
    JsonObject gateRemoteSettle;
    Net.RemoteLayer gateRemotes;
    System.Numerics.Vector3[] gateRemoteAt;      // each player's place, in the packets' coordinates (z up)
    int gateRemoteSkill, gateRemoteFrame, gateRemoteTabSkills;
    long gateRemoteCast;
    GateMark gateSpawn;
    bool gateRemoteChurn;
    // the own player's place every 6 frames of the move window (packet coordinates): where its controller walked, so a
    // record from it is one a live sender's controller could have sent (not a point inside a wall or a building). Sized
    // for the whole window up front, so the move window's bytes do not include the list growing.
    readonly List<System.Numerics.Vector3> gatePath = new(GateIdle / 6 + 1);

    void GateRemotesSpawn()
    {
        GateCollect();
        gatePlayer ??= FindPlayer(this);
        if (GetTree().GetFirstNodeInGroup(Field.Group) is not Field field || gatePlayer == null)
        {
            GD.PushError("perf gate: no field or player for the remotes");
            return;
        }
        var mb = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), field.Packs);
        var player = gatePlayer;
        gateRemotes = new Net.RemoteLayer(field, mb, -1) { Viewer = () => player.GlobalPosition };
        gateRemotes.PcShown += pc => minimapSide?.AddOtherPlayer(MinimapPc(pc));
        gateRemotes.PcLeft += id => minimapSide?.RemoveOtherPlayer(id);
        var actions = assets.Table("table/weaponaction.xml") is { } wa ? Ms2.Ui.Skills.WeaponActionTable.Load(wa) : Ms2.Ui.Skills.WeaponActionTable.Empty;
        gateRemoteSkill = Ms2.Ui.Skills.SkillCast.NormalAttackSkillId(null, actions, 0);
        var g = player.GlobalPosition;
        var home = new System.Numerics.Vector3(g.X, -g.Z, g.Y);
        var worn = Look.PlayerLook.OfflineWorn ?? System.Array.Empty<EquipItem>();
        var jobs = GateRemoteJobs ? Ms2.Ui.Skills.JobTable.Load(field.Packs) : null;
        gateRemoteAt = new System.Numerics.Vector3[GateRemoteCount];
        GateCollect();
        gateSpawn = GateMark.Now();
        for (int i = 0; i < GateRemoteCount; i++)
        {
            var at = gateRemoteAt[i] = gatePath.Count > 0 ? gatePath[GatePathAt(i, 0)] : home;
            bool hurt = i % 4 == 0;   // a quarter in battle stance and hurt: their HP bars show
            var u = new FieldAddUser
            {
                ObjectId = GateRemoteBase + i,
                User = new UserBlock
                {
                    CharacterId = 0x70000000L + i, Name = "Remote" + i, Gender = (byte)Look.PlayerLook.OfflineGender, Level = 50,
                    JobCode = Look.PlayerLook.OfflineJob, Job = Look.PlayerLook.OfflineJob, GuildName = "", Motto = "", Picture = "",
                },
                Position = at, InBattle = hurt, Picture = "",
            };
            for (int k = 0; k < 3; k++) u.Stats[k] = (k == 2 && hurt ? 700 : 1000, 100, 100, 100, 100);
            if (jobs != null)
            {
                int job = GateJobs[i % GateJobs.Length];
                u.User.JobCode = u.User.Job = job;
                u.User.Gender = (byte)(i / GateJobs.Length % 2 == 0 ? Look.PlayerLook.OfflineGender : 1 - Look.PlayerLook.OfflineGender);
                if (jobs.GetJobData(job) is { } jd)
                    foreach (var sd in jd.Skills)
                        if (sd.JobLevel <= 1) u.Skills.Add(((int)sd.SkillId, Math.Max(1, (int)jobs.GetSkillMaxLevel(sd.SkillId)), false, true));
            }
            if (GateRemoteWeapon != 0)
            {
                foreach (var e in worn) if (e.Slot != EquipSlot.RH) u.Equips.Add(e);
                u.Equips.Add(GateWeapon(i));
            }
            else u.Equips.AddRange(worn);
            gateRemoteTabSkills += u.Skills.Count;
            gateRemotes.Tracker.Events.Enqueue(new UserAddedEvent(0, u, false));
        }
    }

    /// <summary>Whether the spawn window ends: every player shown, or GateRemoteSpawnCap frames after the spawn. An entering
    /// player is held while workers read its gear (RemoteLayer's held users) and shown on a later frame, so a fixed end
    /// 10 frames on would measure the add without the dress.</summary>
    bool GateRemotesShown(int t) =>
        gateRemotes == null || gateRemotes.UserCount >= GateRemoteCount || t >= GateRemotesAt + GateRemoteSpawnCap;

    void GateRemotesSpawnEnd(int t)
    {
        gateSpawnDone = true;
        var o = GateDelta(gateSpawn, GateMark.Now());
        o["remotes"] = GateRemoteCount;
        o["shown"] = gateRemotes?.UserCount ?? 0;
        o["frames"] = t - GateRemotesAt;
        if ((gateRemotes?.UserCount ?? 0) < GateRemoteCount)
            GD.PushWarning($"perf gate: {gateRemotes?.UserCount ?? 0} of {GateRemoteCount} other players shown in {GateRemoteSpawnCap} frames");
        gateOut["remotes_spawn"] = o;
    }

    /// <summary>
    /// Whether the spawn's own work is done, so the remotes window starts: every player swapped onto the pose bake and no body
    /// bake being made (<see cref="Net.RemoteBakes.Settled"/>), and the effect files their casts queued built
    /// (<see cref="Net.EffectPreload.Queued"/>, RemoteLayer.PrefetchCasts). Both run partly on workers: on a loaded machine
    /// they finished after a fixed 120 frames, and the window took all 20 swaps (objects 1215, jit 239 against 429 and 169)
    /// or the preload's last effects (2 effects kept until drawn, which a headless run never frees: nodes 180 against 155).
    /// Checked each frame from GateRemoteSettle - GateQuiet on; at GateRemoteSettleCap frames more the window starts anyway,
    /// and the result says so (remotes.settle.capped).
    /// </summary>
    bool GateRemotesSettled(int t)
    {
        int waited = t - (GateRemotesAt + GateRemoteSettle - GateQuiet);
        bool settled = (gateRemotes?.Bakes is not { } b || b.Settled) && Net.EffectPreload.Queued == 0;
        bool capped = !settled && waited >= GateRemoteSettleCap;
        if (!settled && !capped) return false;
        if (capped) GD.PushWarning($"perf gate: the other players' spawn did not settle in {GateRemoteSettleCap} frames");
        gateRemoteSettle = new JsonObject { ["frames"] = GateRemoteSettle + waited, ["capped"] = capped };
        return true;
    }

    void GateRemotesStart()
    {
        GateCollect();
        GateIdleStart("remotes");
        gateRemoteFrame = 0;
        gateRemoteChurn = gateRemotes != null;
        if (TestHooks.Env(Hook.PERF_GATE_ATTRIB) == "1") WrapperAttrib.Install(GetTree().Root);
    }

    void GateRemotesEnd()
    {
        gateRemoteChurn = false;
        GateIdleEnd();
        var o = (JsonObject)gateOut["remotes"];
        o["remotes"] = GateRemoteCount;
        o["settle"] = gateRemoteSettle;
        // the first-cast prefetch (RemoteLayer.PrefetchCasts): sequences queued, taken ready, found not ready, bytes still held
        o["cast_prefetch"] = new JsonObject
        {
            ["seqs"] = gateRemotes?.CastSeqsPrefetched ?? 0, ["files"] = gateRemotes?.CastFilesPrefetched ?? 0,
            ["read"] = Movement.ActionAnims.PrefetchRead, ["taken"] = Movement.ActionAnims.PrefetchTaken,
            ["late"] = Movement.ActionAnims.PrefetchLate, ["held_bytes"] = Movement.ActionAnims.PrefetchHeldBytes,
            ["worker_bytes"] = Movement.ActionAnims.PrefetchWorkerBytes, ["sounds_predecoded"] = FieldAudio.Instance?.SoundsPredecoded ?? 0,
            ["capped"] = Movement.ActionAnims.PrefetchCapped, ["skills_skipped"] = gateRemotes?.CastSkillsSkipped ?? 0,
            ["tab_skills"] = gateRemoteTabSkills,
        };
        // the baked pose route (RemoteBakes): players on it, swaps, refusals
        if (gateRemotes?.Bakes is { } bakes) o["pose_bake"] = bakes.Report();
    }

    static EquipItem GateWeapon(int i) => new() { Id = GateRemoteWeapon, Uid = GateRemoteWeaponUid + i, Slot = EquipSlot.RH, Rarity = 4 };

    /// <summary>Player <paramref name="i"/>'s point of the recorded walk at step <paramref name="step"/>: the players spread
    /// evenly along it, each going round it.</summary>
    int GatePathAt(int i, int step) => (i * gatePath.Count / Math.Max(1, GateRemoteCount) + step) % gatePath.Count;

    /// <summary>One frame of the remotes window's traffic (see the class summary).</summary>
    void GateRemotesTick()
    {
        int f = gateRemoteFrame++;
        var events = gateRemotes.Tracker.Events;
        for (int i = 0; i < gateRemoteAt.Length; i++)
        {
            int id = GateRemoteBase + i, fi = f + i * 7;
            if (fi % 6 == 0 && gatePath.Count > 1)
            {
                bool jump = fi % 300 == 150;
                // the next point of the own player's walk (each player at its own place on it); a jump goes up where it stands
                int k = GatePathAt(i, f / 6 + 1);
                var p = jump ? gateRemoteAt[i] : gatePath[k];
                var step = p - gateRemoteAt[i];
                var d = step.X * step.X + step.Y * step.Y > 1 ? System.Numerics.Vector2.Normalize(new(step.X, step.Y)) : new System.Numerics.Vector2(1, 0);
                gateRemoteAt[i] = p;
                float yaw = MathF.Atan2(d.Y, d.X) * 180 / MathF.PI;
                int ax = MathF.Abs(d.X) < 0.5f ? 1 : d.X > 0 ? 2 : 0, ay = MathF.Abs(d.Y) < 0.5f ? 2 : d.Y > 0 ? 3 : 1;
                var rec = new StateSync
                {
                    State = (byte)(jump ? 6 : 2), SubState = (byte)(jump ? 0x21 : 0x18),
                    Position = new Vector3S((short)p.X, (short)p.Y, (short)p.Z), Rotation = (short)(yaw * 10), Rotation2 = (short)(yaw * 10),
                    Speed = new Vector3S(57, 90, 0), Unknown1 = 2, SyncNumber = 0x7fffffff, Animation = (byte)(jump ? 0 : ax + 4 * ay),
                };
                events.Enqueue(new UserMovedEvent(0, id, false, p, yaw, rec));
            }
            if (GateRemoteWeapon != 0 && fi % GateRemoteSwap == 30) gateRemotes.PutOff(new ItemPutOff(id, GateRemoteWeaponUid + i), Net.LiveSession.WornLayer);
            if (GateRemoteWeapon != 0 && fi % GateRemoteSwap == 105) gateRemotes.PutOn(new ItemPutOn(id, 0, GateWeapon(i)), Net.LiveSession.WornLayer);
            if (fi % 120 == 60 && gateRemoteSkill != 0)
            {
                var p = gateRemoteAt[i];
                events.Enqueue(new SkillUsedEvent(0, new SkillUse(++gateRemoteCast, 0, id, gateRemoteSkill, 1, 0,
                    new Vector3S((short)p.X, (short)p.Y, (short)p.Z), new System.Numerics.Vector3(1, 0, 0), default, 1f, false, false, 0, null)));
            }
        }
    }
}
