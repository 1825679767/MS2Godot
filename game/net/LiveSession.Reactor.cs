using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Net;

/// <summary>
/// The field's reactors: CSceneStateGame::OnReactor (scenestategame.cpp:6699-6770), CReactor (reactor.cpp) and ReactorAction
/// (key 0x1a, actionkeyobject.cpp:2861-2995), with the game rule's reactor context (GameEventManagerCli).
/// </summary>
public partial class LiveSession
{
    /// <summary>The game rule's reactor context, filled from GameEvent and cleared with the game scene.</summary>
    public readonly ReactorRule ReactorRules = new();
    /// <summary>OnReactor mode 4, FUN_141abf6e0(itemId, grade): the reward toast.</summary>
    public Action<int, int> ReactorRewardSink;
    /// <summary>A reactor was added (or replaced) or removed: the field's reactor layer follows.</summary>
    public event Action<FieldReactors.Reactor> ReactorAdded, ReactorRemoved;

    /// <summary>SetEntityHighlight(entity, on, 1, false) on a reactor (its object id, on): the field's outline of it
    /// (<see cref="World.FieldInteractDraws.HighlightReactor"/>).</summary>
    public Action<int, bool> ReactorHighlight;

    FieldReactors reactors;
    bool reactorTableTried;
    // ReactorAction::m_nReactorId: the polled reactor's object id, 0 when none
    int polledReactor;
    ReactorUser reactorUser;
    ReactState reactState;

    /// <summary>The own pc's StateReact (0x3d): the react cast and the create animation.</summary>
    public ReactState React => reactState ??= new ReactState(new ReactStateHost(this), () => reactors) { Held = HeldItem };

    /// <summary>The field's reactors; null when the reactor tables do not load.</summary>
    public FieldReactors Reactors
    {
        get
        {
            if (reactors != null || reactorTableTried) return reactors;
            reactorTableTried = true;
            try
            {
                var packs = PackSet.Shared(Settings.DataDir);
                reactors = new FieldReactors(new ReactorTable(packs, e => FeatureElements.IsAvailable(packs, e)))
                    { HighlightSet = (id, on) => ReactorHighlight?.Invoke(id, on) };
            }
            catch (Exception e) { GD.PushWarning($"live: no reactor table ({e.Message})"); }
            return reactors;
        }
    }

    /// <summary>The own player for the reactor checks (CReactor::CanUse @0x140b79c30).</summary>
    sealed class ReactorUser : IReactorUser
    {
        readonly LiveSession s;
        public ReactorUser(LiveSession s) => this.s = s;
        /// <summary>FUN_140b7a5e0 (@0x140b7a5e0, reactor.cpp:585-596): player state is 1, not standing on water (FUN_141675ed0),
        /// and sub-scene is 0x620001d (the field).</summary>
        public bool CanReact => FieldReactors.CanPlayerReact(
            s.InteractPlayerStateId(),
            s.player != null && IsInstanceValid(s.player) && s.player.OnWater,
            Ms2Godot.Ui.MovieLayerHost.Layers.CurrentSubScene);
        public long CharacterId => s.CharacterId;
        public int ItemCount(int code, int rank) => s.ItemCount(code, rank);   // FUN_140a5f180 (reactor.cpp:489): the items the character can use
        public int ItemRank(int code) => s.ItemRank?.Invoke(code) ?? 1;
    }

    /// <summary>The own pc as StateReact reads it: the casting bar, the body's animation, the common strings.</summary>
    sealed class ReactStateHost : IReactStateHost
    {
        readonly LiveSession s;
        public ReactStateHost(LiveSession s) => this.s = s;
        public bool HasPlayer => s.selfObject >= 0 && s.player != null && IsInstanceValid(s.player);
        public void Send(Ms2.Net.Wire.IOutPacket packet)
        {
            s.Send(packet);
            GD.Print($"live: react send {packet}");
        }
        public bool StartCasting(ICastingEventListener listener, CastingParam param)
        {
            if (s.CastingBar == null) return false;
            s.CastingBar.StartCasting(listener, param);
            return true;
        }
        public void CancelCasting() => s.CastingBar?.Cancel();
        public void PlayPlayerAnim(string animName, bool holds)
        {
            if (HasPlayer) s.player.StartInteractAnim(animName, holds);
        }
        public void StopPlayerAnim()
        {
            if (HasPlayer) s.player.StopInteractAnim();
        }
        public string CommonByKey(string key) => MessageBoxData.CommonByKey(key);
    }

    /// <summary>Per frame: the own pc's StateReact (vfunc_3, vfunc_8). 0 B until it sends.</summary>
    public void TickReactor(Vec3 at, bool playerMoved)
    {
        if (reactState is not { Active: true } st) return;
        st.Tick(new System.Numerics.Vector3((float)at.X, (float)at.Y, (float)at.Z), playerMoved);
    }

    /// <summary>CSceneStateGame::OnReactor @0x14173c870.</summary>
    void OnReactor(ReactorMessage m)
    {
        var all = Reactors;
        switch (m.Mode)
        {
            case 0:
                if (all == null) return;
                var r = all.Add(m.Add, out var replaced);
                if (replaced != null) ReactorRemoved?.Invoke(replaced);
                if (r == null) { GD.Print($"live: reactor {m.Add.ObjectId} '{m.Add.Name}' id {m.Add.ReactorId} has no data or state {m.Add.State.StateIndex}"); return; }
                ReactorAdded?.Invoke(r);
                break;
            case 1:
                if (all?.Remove(m.ObjectId) is { } gone)
                {
                    if (polledReactor == gone.ObjectId) polledReactor = 0;
                    ReactorRemoved?.Invoke(gone);
                }
                break;
            case 3:
                all?.Update(m.ObjectId, m.State);
                break;
            case 4:
                foreach (var (itemId, grade) in m.Rewards) ReactorRewardSink?.Invoke(itemId, grade);
                break;
            case 5:
                if (!InteractKey.ServerCreate(Me, React, Reactors?.DataOf(m.ReactorId), InteractObjects, InteractNpcs))
                    GD.Print($"live: reactor {m.ReactorId}: no create animation (dead, no own pc or no reactor data)");
                break;
        }
    }

    /// <summary>The field's reactor models (<see cref="ReactorLayer"/>): the ones there already, then each add and remove
    /// until the field goes.</summary>
    void AddReactorLayer(Field field, ModelBuilder builder)
    {
        var layer = new ReactorLayer(PackSet.Shared(Settings.DataDir), builder, () => CharacterId);
        field.AddChild(layer);
        if (field.Interacts is { } draws) draws.ReactorNode = layer.RootOf;   // the polled reactor's outline
        layer.AddAll(reactors);
        ReactorAdded += layer.Add;
        ReactorRemoved += layer.Remove;
        layer.TreeExiting += () => { ReactorAdded -= layer.Add; ReactorRemoved -= layer.Remove; };
    }

    /// <summary>The field's reactors go with the field (the world's objects are freed on its unload).</summary>
    void NewFieldReactors()
    {
        polledReactor = 0;
        reactState?.End();
        reactors?.Clear();
    }

    /// <summary>ReactorAction::vfunc_1 @0x14095f130 with FUN_14095fcb0: the nearest usable reactor from
    /// <paramref name="at"/> (the ridee-aware point), with the highlight moved to it (<see cref="FieldReactors.Poll"/>).</summary>
    public bool PollReactor(Vec3 at)
    {
        if (selfObject < 0 || Reactors is not { } all) return false;
        reactorUser ??= new ReactorUser(this);
        return all.Poll(new System.Numerics.Vector3((float)at.X, (float)at.Y, (float)at.Z), reactorUser, ref polledReactor);
    }

    /// <summary>ReactorAction::vfunc_2 @0x14095f2f0: the polled reactor's game event check, then the cast, the ride-off or
    /// the StateReact send.</summary>
    public void UseReactor()
    {
        if (polledReactor == 0 || reactors?.Get(polledReactor) is not { } r || selfObject < 0) return;
        int attendCount = r.Data != null && r.Data.GameEventId != 0
            ? UserValues.GetInt(0, 0x76d, (int)r.Data.GameEventId)
            : 0;
        int check = FieldReactors.CheckGameEvent(r.Data, ReactorRules.Current, (uint)(FieldId ?? 0), attendCount);
        bool riding = player != null && IsInstanceValid(player) && player.Mount != null;
        switch (FieldReactors.Use(r.Data, check, InteractPlayerStateId(), riding))
        {
            case FieldReactors.UseOutcome.FailedRewardCount:
                SystemNoticeSink?.Invoke(MessageBoxData.CommonByKey("s_reactor_action_failed_reward_count"));
                break;
            case FieldReactors.UseOutcome.Failed:
                SystemNoticeSink?.Invoke(MessageBoxData.CommonByKey("s_reactor_action_failed"));
                break;
            case FieldReactors.UseOutcome.Cast:
                // vfunc_59(0x3d, StateReactData(reactorId, name, ""), 0x9f, 0)
                React.Begin(ReactState.KindReact, r.Data, r.Name);
                break;
            case FieldReactors.UseOutcome.RideOff:
                // never reached live, here as in the client: the poll's CanReact and FUN_140b7a5e0 need state 1, a rider is 0x21
                // RideOffActionReact(0) with the reactor's id and name, MyPC::SendRequestRideMode1. The ResponseRide answer
                // (OnResponseRide mode 1) is a plain ride off: ReadRideOffAction (rideonaction.cpp:159) has no case 20, so the
                // action reads as null and MyPC::vfunc_121's case 0x14 never runs; the react does not start (exe bug).
                var ride = player.Mount.Data;
                if (RideOff.Request(true, ride != null, ride?.Type ?? 0, ride?.EnableRideOffUI ?? false, RideOffReactRequest.ActionType,
                        false, new RideOffReactRequest(r.Data?.Id ?? 0, r.Name), Send) == RideOff.Outcome.CantRide)
                    SystemNoticeSink?.Invoke(MessageBoxData.Common(RideOff.CantRideNoticeId));
                break;
            case FieldReactors.UseOutcome.Send:
                // the move sync's update now (MyPC::FUN_14152e0c0), then CReactor::SendStateReact (actionkeyobject.cpp:2932)
                if (player != null && IsInstanceValid(player)) player.FlushStateSync();
                Send(new StateReactRequest(r.ObjectId));
                break;
        }
    }

    /// <summary>
    /// CanCreateReactor (@0x140b7a330, reactor.cpp:532-555): returns 0 when the own player may create reactor
    /// <paramref name="reactorId"/> here, -1 when there is no own player, or 1-6 (FUN_140b7b7a0 error code).
    /// Reads the daily reward count (list 0, type 0x76d) from <see cref="UserValues"/> (g_attendTable, reactor.cpp:577-580).
    /// Note: PCBase::FUN_1416769d0 (reactor.cpp:665) reads m_unk_b70, which is always 0 on CNpc/CPet entries of GetNpcMap().
    /// </summary>
    public int CheckCreateReactor(int reactorId)
    {
        if (selfObject < 0 || player == null || !IsInstanceValid(player)) return -1;
        var all = Reactors;
        var data = all?.DataOf(reactorId);
        int attendCount = data != null && data.GameEventId != 0
            ? UserValues.GetInt(0, 0x76d, (int)data.GameEventId)
            : 0;
        return FieldReactors.CheckCreate(data, ReactorRules.Current, (uint)(FieldId ?? 0), BuildReactorCreateEnv(all), attendCount);
    }

    /// <summary>CanCreateReactor (@0x140b7a330, reactor.cpp:532-555) with its system notice through <see cref="SystemNoticeSink"/>.</summary>
    public bool CanCreateReactor(int reactorId)
    {
        int err = CheckCreateReactor(reactorId);
        if (err == 0) return true;
        if (FieldReactors.CreateErrorKey(err) is { } key)
            SystemNoticeSink?.Invoke(MessageBoxData.CommonByKey(key));
        return false;
    }

    ReactorCreateEnv BuildReactorCreateEnv(FieldReactors all)
    {
        var p = player;
        var ms2Pos = World.FieldPortals.ToMs2(p.GlobalPosition);
        var cells = p.Cubes?.Cells;
        var interactPositions = new List<System.Numerics.Vector3>();
        if (InteractObjects != null)
            foreach (var o in InteractObjects.All)
                interactPositions.Add(new System.Numerics.Vector3((float)o.Position.X, (float)o.Position.Y, (float)o.Position.Z));
        var npcPositions = new List<System.Numerics.Vector3>();
        foreach (var npc in LiveNpcs)
        {
            if (npc.Row?.Friendly != 2 || npc.Root == null || !IsInstanceValid(npc.Root)) continue;
            if (NpcDead(npc.ObjectId)) continue;
            var np = World.FieldPortals.ToMs2(npc.Root.GlobalPosition);
            npcPositions.Add(new System.Numerics.Vector3((float)np.X, (float)np.Y, (float)np.Z));
        }
        var space = p.GetWorld3D()?.DirectSpaceState;
        return new ReactorCreateEnv
        {
            HasLocalPlayer = true,
            HasFieldData = FieldDataKnown,
            // FUN_140930b10() || !FUN_140930b70() || massiveEventField == 1 (reactor.cpp:610-611)
            FieldDisallowsReactor = CurrentFieldType != 0 || CurrentInstanceType != 0 || CurrentFieldIsMassiveEvent,
            PlayerStateId = OwnSkillStateRunsOf?.Invoke() == true ? OwnPcState.StateSkill : InteractPlayerStateId(),
            OnWater = p.OnWater,
            SubSceneId = Ui.MovieLayerHost.Layers.CurrentSubScene,
            PlayerPos = new System.Numerics.Vector3((float)ms2Pos.X, (float)ms2Pos.Y, (float)ms2Pos.Z),
            InteractPositions = interactPositions,
            HasReactorNamed = all == null ? null : name => all.FindByName(name) != null,
            HasPortalAt = pt => Portals != null && System.Linq.Enumerable.Any(Portals.At(new Vec3(pt.X, pt.Y, pt.Z))),
            FriendlyNpcPositions = npcPositions,
            CubeAtCell = BillboardInstallEnv.CubeLookup(cells),
            GroundWithin = space == null ? null : (pt, len) => ReactorGroundWithin(space, pt, len),
            RestrictedEntityPositions = BillboardInstallEnv.RestrictedPositionsOf(
                (GetTree().GetFirstNodeInGroup(World.FieldContents.Group) as World.FieldContents)?.Map?.Entities),
        };
    }

    /// <summary>CPhysXHelper::GetGroundDistance (physxhelper.cpp:475; reactor.cpp:689): down ray on the default ground groups.</summary>
    static bool ReactorGroundWithin(PhysicsDirectSpaceState3D space, System.Numerics.Vector3 pt, float len)
    {
        var at = new Vector3(pt.X, pt.Z, -pt.Y);
        using var q = PhysicsRayQueryParameters3D.Create(at, at + Vector3.Down * len, Movement.MoveConfig.DownRayGroups);
        q.HitBackFaces = false;
        using var hit = space.IntersectRay(q);
        return hit.Count != 0;
    }
}
