using System.Numerics;
using Ms2.Formats.World;
using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// The game rule's reactor context (CGameRule m_be0, SetReactor @0x14047d1c0 / GetReactor @0x14047d230,
/// commonfiles/gamerule.cpp:2266-2278) as GameEventManagerCli (gameeventmanagercli.cpp) fills it from GameEventReactor:
/// OnStart sets the event's context, vfunc_6 sets null (gameevent.cpp:5480/5484) whichever reactor event held it.
/// <para>The manager keys its events by id across every type; this holder only sees the Reactor type (as
/// <see cref="ConstructionEvents"/> does its two). STILL-OPEN: an event of another type with the same id replaces the
/// reactor event in the client's map (and its remove drops it); here the two stay apart until one manager holds every
/// type.</para>
/// </summary>
public sealed class ReactorRule
{
    readonly Dictionary<int, ReactorEvent> events = new();

    /// <summary>m_be0: the running reactor event's context, or null.</summary>
    public ReactorEvent Current { get; private set; }

    /// <summary>GameEventManagerCli::Dispatch (:77-95) for one GameEvent message: kinds 0 and 1 add an id not held yet and
    /// start it, 2 stops and removes, 3 stops the previous event of the id, then sets and starts the new one.</summary>
    public void Apply(GameEventMessage m)
    {
        switch (m.Kind)
        {
            case 0:
            case 1:
                foreach (var e in m.ReactorEvents)
                {
                    if (events.ContainsKey(e.Id)) continue;
                    Current = e;
                    events[e.Id] = e;
                }
                break;
            case 2:
                foreach (int id in m.RemovedIds)
                {
                    if (!events.Remove(id)) continue;
                    Current = null;
                }
                break;
            case 3:
                foreach (var e in m.ReactorEvents)
                {
                    if (events.ContainsKey(e.Id)) Current = null;
                    events[e.Id] = e;
                    Current = e;
                }
                break;
        }
    }

    /// <summary>GameEventManagerCli::Clear (:98-107), when the game scene is left: every event's vfunc_6, then RemoveAll.</summary>
    public void Clear()
    {
        events.Clear();
        Current = null;
    }
}

/// <summary>What the own player brings to a reactor's checks (CReactor::CanUse @0x140b79c30, reactor.cpp).</summary>
public interface IReactorUser
{
    /// <summary>FUN_140b7a5e0 (@0x140b7a5e0) is 0: the player's state is 1 (idle), FUN_141675ed0 is 0 and the sub scene is
    /// 0x620001d (the field).</summary>
    bool CanReact { get; }
    /// <summary>PCBase::FUN_141656a80: the character id the reactor's player set holds.</summary>
    long CharacterId { get; }
    /// <summary>g_143ab2a90.FUN_140a5f180(code, rank): the held count of the item at that rank.</summary>
    int ItemCount(int code, int rank);
    /// <summary>GetItemRank(code): the item's own rank, for a condition of rank 0.</summary>
    int ItemRank(int code);
}

/// <summary>
/// The field's reactors: CReactor (client/ms2/reactor.cpp) and WorldService's reactor map m_7c8 (a CRBMap keyed by name,
/// worldservice_1.cpp:3163 / 3228 / 10083), with ReactorAction's checks (actionkeyobject.cpp:2860-2990).
/// </summary>
public sealed class FieldReactors
{
    /// <summary>FUN_140b7a5e0 (@0x140b7a5e0, reactor.cpp:585-596): player state is 1 (idle), PCBase::FUN_141675ed0 is 0
    /// (not standing on a water entity), and GFxSceneService::GetSubSceneId is 0x620001d (the field sub-scene).</summary>
    public static bool CanPlayerReact(int stateId, bool onWater, int subSceneId) =>
        stateId == 1 && !onWater && subSceneId == SubSceneId.Field;

    /// <summary>One CReactor.</summary>
    public sealed class Reactor
    {
        public int ObjectId;
        public string Name = "";
        public ReactorTable.Reactor Data;
        public Vector3 Position, Rotation;
        /// <summary>m_nStateIdx, m_n150, m_setPlayers, m_n158.</summary>
        public int StateIndex;
        public long Value150;
        public uint Value158;
        public readonly List<long> Players = new();
        /// <summary>m_listAnims: the animations to play, the head first.</summary>
        public readonly List<string> Animations = new();
        /// <summary>m_unk_80 (GameObject::SetEntity @0x14123c430) is set: the reactor's model is in the field. The model
        /// layer sets it when it builds the model and clears it when the model goes.</summary>
        public bool HasEntity;
        /// <summary>The action key's highlight (CReactor::FUN_140b78b40 @0x140b78b40, reactor.cpp:217-222): set only on a
        /// reactor with an entity. The host outlines the entity (<see cref="HighlightSet"/>).</summary>
        public bool Highlighted { get; private set; }

        internal FieldReactors Field;

        /// <summary>The entity went (the model layer cleared <see cref="HasEntity"/>): no highlight is left on it.</summary>
        public void ClearHighlight() => SetHighlighted(false);

        internal void SetHighlighted(bool on)
        {
            if (Highlighted == on) return;
            Highlighted = on;
            Field?.HighlightSet?.Invoke(ObjectId, on);
        }

        /// <summary>GetCurrentStateData: the state at the index, or null.</summary>
        public ReactorTable.State State => Data?.StateAt(StateIndex);

        public bool HasPlayer(long id) => Players.Contains(id);

        /// <summary>AddAnimation @0x140b78ea0: an empty name is skipped.</summary>
        public void AddAnimation(string ani)
        {
            if (!string.IsNullOrEmpty(ani)) Animations.Add(ani);
        }

        /// <summary>FUN_140b791a0 @0x140b791a0: the head of the queue is played each tick (vfunc_53), or none.</summary>
        public string Head => Animations.Count > 0 ? Animations[0] : null;

        /// <summary>EndOfSequence @0x140b7a1b0: the head is popped once the playing animation is the head.</summary>
        public bool EndOfSequence(string current)
        {
            if (Animations.Count == 0 || Animations[0] != current) return false;
            Animations.RemoveAt(0);
            return true;
        }

        void SetState(ReactorState s)
        {
            StateIndex = s.StateIndex;
            Value150 = s.Value150;
            Players.Clear();
            Players.AddRange(s.Players);
            Value158 = s.Value158;
        }

        /// <summary>FUN_140b79490 @0x140b79490's fields, then the queue holds the state's idle animation.</summary>
        internal void Init(ReactorAdd a, ReactorTable.Reactor data)
        {
            ObjectId = a.ObjectId;
            Name = a.Name ?? "";
            Data = data;
            Position = a.Position;
            Rotation = a.Rotation;
            SetState(a.State);
            Animations.Clear();
            AddAnimation(State.IdleAni);
        }

        /// <summary>FUN_140b79a10 @0x140b79a10: the fields; with a state at the new index, the queue holds its start then idle
        /// animation (else the queue is left).</summary>
        public void Update(ReactorState s)
        {
            SetState(s);
            var st = State;
            if (st == null) return;
            Animations.Clear();
            AddAnimation(st.StartAni);
            AddAnimation(st.IdleAni);
        }

        /// <summary>FUN_140b79cc0 @0x140b79cc0 is 0: by the state's type, "connect" (1) refuses a player in the set, "reward"
        /// (3) one not in it, "sleep" (2) everyone; no state refuses too.</summary>
        public bool TypeAllows(long characterId)
        {
            var st = State;
            if (st == null) return false;
            return st.Type switch
            {
                1 => !HasPlayer(characterId),
                3 => HasPlayer(characterId),
                2 => false,
                _ => true,
            };
        }

        /// <summary>FUN_140b79ee0 @0x140b79ee0 is 0: each item condition needs max(checkCount, consume) of the item at its rank
        /// (0 = the item's own rank); a condition of code 0 or need 0 is skipped.</summary>
        public bool HasItems(IReactorUser user)
        {
            var st = State;
            if (st == null) return false;
            foreach (var c in st.Conditions)
            {
                int need = Math.Max(c.CheckCount, c.Consume);
                if (c.Code == 0 || need == 0) continue;
                int rank = c.Rank == 0 ? user.ItemRank(c.Code) : c.Rank;
                if (user.ItemCount(c.Code, rank) < need) return false;
            }
            return true;
        }

        /// <summary>CanUse @0x140b79c30.</summary>
        public bool CanUse(IReactorUser user) =>
            user != null && user.CanReact && TypeAllows(user.CharacterId) && HasItems(user);

        /// <summary>UpdateConnectedEffect @0x140b79330: the data's connected effect is on while the own character is in the
        /// player set (AddEffect at pos + (0, 0, 1), the rotation in degrees), else off.</summary>
        public bool ConnectedEffectOn(long characterId) => HasPlayer(characterId);
    }

    readonly ReactorTable table;
    readonly Dictionary<int, Reactor> byId = new();
    // m_7c8: by name, ordinal (CStringT::Compare); a List kept sorted so the poll walks it without an enumerator allocation
    readonly List<Reactor> byName = new();

    public FieldReactors(ReactorTable table) => this.table = table;

    public int Count => byId.Count;
    public Reactor Get(int objectId) => byId.GetValueOrDefault(objectId);

    /// <summary>CReactorDataTable::GetReactorData: the reactor data of <paramref name="reactorId"/>, null when unknown or
    /// without the tables.</summary>
    public ReactorTable.Reactor DataOf(int reactorId) => table?.Get(reactorId);
    /// <summary>The reactors in the name map's order.</summary>
    public IReadOnlyList<Reactor> ByName => byName;

    /// <summary>
    /// OnReactor mode 0 (scenestategame.cpp:6709-6721): FUN_140b79490 fails (no add) for an unknown reactor id or a state
    /// index past its list; else OnObjectCreated (worldservice_1.cpp:3148-3163) SetAts the object id and the name. A
    /// reactor of the same name stays an object (found by id, updated, removed) but leaves the name map, so the poll no
    /// longer sees it. An object of the same id is returned in <paramref name="replaced"/>: the client leaves its entity
    /// in the field unreachable by id; here it is dropped from the name map too (port choice: its model goes with it).
    /// </summary>
    public Reactor Add(ReactorAdd a, out Reactor replaced)
    {
        replaced = null;
        var data = table?.Get(a.ReactorId);
        if (data == null || data.StateAt(a.State.StateIndex) == null) return null;
        var r = new Reactor { Field = this };
        r.Init(a, data);
        if (byId.TryGetValue(r.ObjectId, out replaced))
        {
            int j = Find(replaced.Name);
            if (j >= 0 && byName[j] == replaced) byName.RemoveAt(j);
        }
        byId[r.ObjectId] = r;
        int i = Find(r.Name);
        if (i >= 0) byName[i] = r;
        else byName.Insert(~i, r);
        return r;
    }

    /// <summary>OnReactor mode 3 (:6728-6738): FindObjectById, then the reactor's FUN_140b79a10; null when no reactor has
    /// the id.</summary>
    public Reactor Update(int objectId, ReactorState s)
    {
        if (!byId.TryGetValue(objectId, out var r)) return null;
        r.Update(s);
        return r;
    }

    /// <summary>OnReactor mode 1 (:6722-6727), FUN_141bbbcf0 → FUN_141bbb7f0 (worldservice_1.cpp:3215-3229): the object id
    /// leaves the object map and the reactor's name the name map (RemoveKey by name, so a reactor that replaced it there
    /// goes from the poll as well).</summary>
    public Reactor Remove(int objectId)
    {
        if (!byId.Remove(objectId, out var r)) return null;
        int i = Find(r.Name);
        if (i >= 0) byName.RemoveAt(i);
        return r;
    }

    /// <summary>The field is left: m_7c8.RemoveAll (worldservice_1.cpp:10083) with the objects.</summary>
    public void Clear()
    {
        byId.Clear();
        byName.Clear();
    }

    /// <summary>WorldService::FindSpawnByName as StateReact reads it (statereact.cpp:158, 223, 293): the name map's
    /// reactor, or null. No allocation.</summary>
    public Reactor FindByName(string name)
    {
        if (name == null) return null;
        int i = Find(name);
        return i >= 0 ? byName[i] : null;
    }

    int Find(string name)
    {
        int lo = 0, hi = byName.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            int c = string.CompareOrdinal(byName[mid].Name, name);
            if (c == 0) return mid;
            if (c < 0) lo = mid + 1; else hi = mid - 1;
        }
        return ~lo;
    }

    /// <summary>ReactorAction::vfunc_1 (@0x14095f130, actionkeyobject.cpp:2868-2895): the last polled reactor
    /// (m_nReactorId), when it is not the one found, loses its highlight; the nearest usable reactor gets the highlight,
    /// becomes <paramref name="polled"/> and the key applies; with none found the key does not apply and
    /// <paramref name="polled"/> keeps the last one. 0 B.</summary>
    public bool Poll(Vector3 pos, IReactorUser user, ref int polled)
    {
        var r = Nearest(pos, user);
        // the last polled reactor loses its highlight when another one (or none) is found
        if (polled != 0 && Get(polled) is { } old && old != r) SetHighlight(old, false);
        if (r == null) return false;
        SetHighlight(r, true);
        polled = r.ObjectId;
        return true;
    }

    /// <summary>
    /// ReactorAction::vfunc_6 (@0x14095f870, actionkeyobject.cpp:2940-2955), the action key's caption: "" without a polled
    /// reactor, for one that is gone, without its current state data or when the state's action string
    /// (GetStringCommonByKey(actionStringKey)) is empty; else GetActionCaption(0x65e "s_action_reactor", action string).
    /// It builds strings: call it when the polled reactor or its state changes, not per frame.
    /// The action key tooltip (UIActionTooltip 0x4e5c) shows it; no server here sends the Reactor packet, so it has no live run.
    /// </summary>
    public string Caption(int polled, Func<string, string> commonByKey)
    {
        if (polled == 0 || Get(polled) is not { } r || r.State is not { } st) return "";
        string action = commonByKey(st.ActionStringKey) ?? "";
        if (action.Length < 1) return "";
        return ActionCaption.Of(commonByKey(Ms2.Formats.Text.CommonStringIds.Key(0x65e)) ?? "", action);
    }

    /// <summary>CReactor::FUN_140b78b40 (@0x140b78b40, reactor.cpp:217-222): without the entity (m_unk_80) nothing, else
    /// SetEntityHighlight(entity id, on, 1, false).</summary>
    static void SetHighlight(Reactor r, bool on)
    {
        if (!r.HasEntity) return;
        r.SetHighlighted(on);
    }

    /// <summary>A reactor's highlight changed (SetEntityHighlight(entity id, on, 1, false), util.cpp:1426-1435): its object id and the
    /// flag. The host outlines the entity in colour 1. Raised on a change only, so a poll that keeps the same reactor costs nothing;
    /// also raised off when the entity goes (<see cref="Reactor.ClearHighlight"/>).</summary>
    public Action<int, bool> HighlightSet;

    /// <summary>
    /// WorldService::FUN_141bc6c60(pos, 1) (@0x141bc6c60, worldservice_1.cpp), ReactorAction's poll (FUN_14095fcb0): the
    /// usable reactor nearest to <paramref name="pos"/> within its data's reactDistance, walking the name map; a later
    /// reactor at the same distance replaces the earlier one (only a longer distance is skipped).
    /// </summary>
    public Reactor Nearest(Vector3 pos, IReactorUser user)
    {
        float best = float.MaxValue;
        Reactor found = null;
        for (int i = 0; i < byName.Count; i++)
        {
            var r = byName[i];
            if (!r.CanUse(user)) continue;
            if (r.Data == null) continue;
            float dist = (pos - r.Position).Length();
            if (dist > r.Data.ReactDistance) continue;
            if (dist > best) continue;
            best = dist;
            found = r;
        }
        return found;
    }

    /// <summary>
    /// CheckReactorGameEvent @0x140b7a3d0 (reactor.cpp:558-582): 1 for an unknown reactor; 0 for gameEventId 0; 4 without
    /// the rule's reactor context or for another event's; 5 when the field is not among its field ids; 6 when the event's
    /// attend count (g_attendTable.GetValue(0x76d, event, 0)) reached its m_28; else 0.
    /// </summary>
    public static int CheckGameEvent(ReactorTable.Reactor data, ReactorEvent rule, uint fieldId, int attendCount = 0)
    {
        if (data == null) return 1;
        uint ev = data.GameEventId;
        if (ev == 0) return 0;
        if (rule == null || (uint)rule.EventId != ev) return 4;
        bool inField = false;
        foreach (uint f in rule.FieldIds)
            if (f == fieldId) { inField = true; break; }
        if (!inField) return 5;
        if (attendCount >= rule.MaxCount) return 6;
        return 0;
    }

    /// <summary>ReactorAction::vfunc_2's outcome (@0x14095f2f0, actionkeyobject.cpp:2887-2938).</summary>
    public enum UseOutcome
    {
        /// <summary>Nothing happens.</summary>
        None,
        /// <summary>ShowSystemNotice(s_reactor_action_failed_reward_count, 1, 1): check 6.</summary>
        FailedRewardCount,
        /// <summary>ShowSystemNotice(s_reactor_action_failed, 1, 1): any other nonzero check.</summary>
        Failed,
        /// <summary>vfunc_59(0x3d, StateReactData(reactorId, name, ""), 0x9f, 0): the react cast.</summary>
        Cast,
        /// <summary>SendRequestRideMode1(RideOffActionReact(reactorId, name)): off the ride first, the cast after.</summary>
        RideOff,
        /// <summary>FUN_14152e0c0, then SendStateReact: a reactor of reactTimeMSec 0.</summary>
        Send,
    }

    /// <summary>
    /// ReactorAction::vfunc_2: the game event check's notices; with a reactTimeMSec the cast (or the ride-off) when MyPC may
    /// enter state 0x3d (FUN_141527160: state 1, 0xb, 0xf, 0x21 or 0x3a), else nothing; without one, the StateReact send
    /// unless the player is in state 0x10.
    /// </summary>
    public static UseOutcome Use(ReactorTable.Reactor data, int check, int playerState, bool riding)
    {
        if (data == null) return UseOutcome.None;
        if (check == 6) return UseOutcome.FailedRewardCount;
        if (check != 0) return UseOutcome.Failed;
        if (data.ReactTimeMSec != 0)
        {
            if (!CanEnterReact(playerState)) return UseOutcome.None;
            return riding ? UseOutcome.RideOff : UseOutcome.Cast;
        }
        return playerState == 0x10 ? UseOutcome.None : UseOutcome.Send;
    }

    /// <summary>MyPC::FUN_141527160(0x3d) (@0x141527160, mypc.cpp:1872-1882).</summary>
    public static bool CanEnterReact(int playerState) =>
        playerState is 1 or 0xb or 0xf or 0x21 or 0x3a;

    /// <summary>CheckReactorPlacement (@0x140b7a650, reactor.cpp:625-736) constants and FUN_140b7a5e0's field sub-scene.</summary>
    public const float CreateMinSpacing = 230f;
    public const float CreateGroundSampleStep = 75f;
    public const float CreateGroundSampleZOffset = 10f;
    public const float CreateGroundMaxDistance = 50f;
    public const int FieldSubSceneId = 0x620001d;

    /// <summary>
    /// FUN_140b7b7a0 (@0x140b7b7a0, reactor.cpp:743-776): maps CanCreateReactor's error code (1..6) to its common string
    /// key for ShowSystemNotice(GetStringCommonByKey(key), 1, 1); null for any other code.
    /// </summary>
    public static string CreateErrorKey(int error) => error switch
    {
        1 => "s_reactor_failed",
        2 => "s_reactor_create_failed_invalid_state",
        3 => "s_reactor_create_failed_invalid_position",
        4 => "s_reactor_create_failed_game_event_inactive",
        5 => "s_reactor_create_failed_invalid_field",
        6 => "s_reactor_create_failed_daily_reward_count",
        _ => null,
    };

    /// <summary>
    /// FUN_140b7a5e0 (@0x140b7a5e0, reactor.cpp:585-596): returns 0 when the local player is in idle state (1), not on
    /// water (PCBase::FUN_141675ed0 == 0), and in the field sub-scene (0x620001d); else 1.
    /// </summary>
    public static int CheckCreateAction(ReactorCreateEnv env)
    {
        if (env == null || !env.HasLocalPlayer) return 1;
        if (env.PlayerStateId != 1) return 1;
        if (env.OnWater) return 1;
        if (env.SubSceneId != FieldSubSceneId) return 1;
        return 0;
    }

    /// <summary>
    /// CheckReactorPlacement (@0x140b7a650, reactor.cpp:600-740): verifies field kind, 230-unit clearance from interact
    /// objects, no existing Reactor_{cellKey} spawn, no portal at the snapped cell center, 230-unit clearance from living
    /// friendly NPCs' cell centers, no cube occupying the target cell, 5-point ground support within 50 units, a solid
    /// ground cube directly below (z - 1) with no salable plot cube in its 3x3 neighborhood, and 230-unit clearance from
    /// the five restricted entity models. Returns 0 when placement is allowed, else 1.
    /// </summary>
    public static int CheckCreatePlacement(ReactorCreateEnv env)
    {
        if (env == null || !env.HasLocalPlayer || !env.HasFieldData) return 1;
        if (env.FieldDisallowsReactor) return 1;

        int cellKey = AutoHideZones.PcCell(env.PlayerPos);   // FUN_1408a03c0(FUN_1408a14c0(posPc))
        var cell = CubeCell.Unpack(cellKey);                  // FUN_1408a0400(nCellId)
        var ptCenter = new Vector3(cell.X * CubeCell.Size, cell.Y * CubeCell.Size, cell.Z * CubeCell.Size);   // FUN_1408a15b0

        if (env.InteractPositions != null)
        {
            foreach (var pos in env.InteractPositions)
                if (Vector3.Distance(pos, ptCenter) < CreateMinSpacing) return 1;
        }
        if (env.HasReactorNamed != null && env.HasReactorNamed($"Reactor_{cellKey}")) return 1;
        if (env.HasPortalAt != null && env.HasPortalAt(ptCenter)) return 1;

        if (env.FriendlyNpcPositions != null)
        {
            foreach (var npcPos in env.FriendlyNpcPositions)
            {
                var nc = CubeCell.Unpack(AutoHideZones.PcCell(npcPos));
                var npcCenter = new Vector3(nc.X * CubeCell.Size, nc.Y * CubeCell.Size, nc.Z * CubeCell.Size);
                if (Vector3.Distance(npcCenter, ptCenter) < CreateMinSpacing) return 1;
            }
        }

        if (env.CubeAtCell != null && env.CubeAtCell(cell).Exists) return 1;   // GetCubeByKey(nCellId) != 0

        if (env.GroundWithin != null)
        {
            float z = ptCenter.Z + CreateGroundSampleZOffset;
            if (!env.GroundWithin(new Vector3(ptCenter.X, ptCenter.Y, z), CreateGroundMaxDistance)
                || !env.GroundWithin(new Vector3(ptCenter.X + CreateGroundSampleStep, ptCenter.Y, z), CreateGroundMaxDistance)
                || !env.GroundWithin(new Vector3(ptCenter.X - CreateGroundSampleStep, ptCenter.Y, z), CreateGroundMaxDistance)
                || !env.GroundWithin(new Vector3(ptCenter.X, ptCenter.Y + CreateGroundSampleStep, z), CreateGroundMaxDistance)
                || !env.GroundWithin(new Vector3(ptCenter.X, ptCenter.Y - CreateGroundSampleStep, z), CreateGroundMaxDistance))
                return 1;
        }

        if (env.CubeAtCell != null)
        {
            var below = env.CubeAtCell((cell.X, cell.Y, cell.Z - 1));
            if (!below.Exists || !below.GroundSolid) return 1;
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    var nb = env.CubeAtCell((cell.X + dx, cell.Y + dy, cell.Z - 1));
                    if (nb.Exists && nb.SalableGroup != 0) return 1;
                }
        }

        if (env.RestrictedEntityPositions != null)
        {
            foreach (var entPos in env.RestrictedEntityPositions)
                if (Vector3.Distance(entPos, ptCenter) < CreateMinSpacing) return 1;
        }

        return 0;
    }

    /// <summary>
    /// CanCreateReactor (@0x140b7a330, reactor.cpp:532-555): returns -1 when there is no local player (silent refusal),
    /// else runs CheckReactorGameEvent (1/4/5/6), FUN_140b7a5e0 (2), and CheckReactorPlacement (3) in the client's order;
    /// 0 when placement is allowed.
    /// </summary>
    public static int CheckCreate(ReactorTable.Reactor data, ReactorEvent rule, uint fieldId, ReactorCreateEnv env, int attendCount = 0)
    {
        if (env == null || !env.HasLocalPlayer) return -1;
        int evError = CheckGameEvent(data, rule, fieldId, attendCount);
        if (evError != 0) return evError;
        if (CheckCreateAction(env) != 0) return 2;
        if (CheckCreatePlacement(env) != 0) return 3;
        return 0;
    }

    /// <summary>
    /// CanCreateReactor (@0x140b7a330, reactor.cpp:532-555) with its refusal notice (FUN_140b7b7a0): returns true on 0,
    /// else invokes <paramref name="showNoticeKey"/> with <see cref="CreateErrorKey"/> (silent on no player) and returns false.
    /// </summary>
    public static bool CanCreateReactor(ReactorTable.Reactor data, ReactorEvent rule, uint fieldId, ReactorCreateEnv env,
        Action<string> showNoticeKey, int attendCount = 0)
    {
        int err = CheckCreate(data, rule, fieldId, env, attendCount);
        if (err == 0) return true;
        if (CreateErrorKey(err) is { } key) showNoticeKey?.Invoke(key);
        return false;
    }
}

/// <summary>
/// Snapshot of world and player state checked by CanCreateReactor (@0x140b7a330), FUN_140b7a5e0 (@0x140b7a5e0) and
/// CheckReactorPlacement (@0x140b7a650, reactor.cpp:532-740).
/// </summary>
public sealed class ReactorCreateEnv
{
    public bool HasLocalPlayer;
    public bool HasFieldData;
    /// <summary>FUN_140930b10() || !FUN_140930b70() || massiveEventField == 1 (reactor.cpp:610-611).</summary>
    public bool FieldDisallowsReactor;
    /// <summary>PCBase::GetCurStateId() (must be 1 = idle).</summary>
    public int PlayerStateId = 1;
    /// <summary>PCBase::FUN_141675ed0() != 0: standing on water.</summary>
    public bool OnWater;
    /// <summary>GFxSceneService::GetSubSceneId() (must be 0x620001d = field).</summary>
    public int SubSceneId = FieldReactors.FieldSubSceneId;
    /// <summary>Local player position in client MS2 coordinates.</summary>
    public Vector3 PlayerPos;
    /// <summary>Positions of field interact objects (WorldService::GetInteractObjects).</summary>
    public IEnumerable<Vector3> InteractPositions;
    /// <summary>True when WorldService::FindSpawnByName(name) finds an existing reactor (m_7c8).</summary>
    public Func<string, bool> HasReactorNamed;
    /// <summary>True when any portal box contains the snapped cell center (WorldService::FUN_141bc2c90).</summary>
    public Func<Vector3, bool> HasPortalAt;
    /// <summary>Positions of living friendly NPCs (friendly == 2, state != 2; PCBase::FUN_1416769d0 reads m_unk_b70, always 0 on CNpc/CPet).</summary>
    public IEnumerable<Vector3> FriendlyNpcPositions;
    /// <summary>Cube lookup at cell (x, y, z): Exists, GroundSolid (m_nState == 1), SalableGroup (m_nCount). Null skips cube checks.</summary>
    public Func<(int X, int Y, int Z), (bool Exists, bool GroundSolid, int SalableGroup)> CubeAtCell;
    /// <summary>CPhysXHelper::GetGroundDistance(sample, &amp;hit, maxDist) != 0. Null skips physics ground-support samples.</summary>
    public Func<Vector3, float, bool> GroundWithin;
    /// <summary>Positions of entities carrying any of the five restricted models (WorldService::FUN_141bcfd30).</summary>
    public IEnumerable<Vector3> RestrictedEntityPositions;
}
