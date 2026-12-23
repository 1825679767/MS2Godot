using Ms2.Formats.Model;

namespace Ms2.Ui;

/// <summary>
/// The interact part of the action key: GatheringAction (4), HoldAction (6), QuestUserFindAction (7),
/// TaxiStationAction (8), PullObjectWeaponAction (0xd), InteractNpcAction (0x11) and InteractAction (0x12) polled in
/// key order, and the client state the interaction gates read (MyPC::GetCurStateId) while one of their casts runs.
/// </summary>
public static class InteractKey
{
    /// <summary>StateInteraction's state id (vfunc_59(0x19), actionkeyobject.cpp:1574-1590).</summary>
    public const int StateInteraction = 0x19;
    /// <summary>StateInteractionNpc's state id (vfunc_59(0x1a), actionkeyobject.cpp:1650).</summary>
    public const int StateInteractionNpc = 0x1a;

    /// <summary>The player's state id: 0x19 while the StateInteraction cast runs, 0x1a while the StateInteractionNpc cast
    /// runs, else <paramref name="otherState"/>. Neither is a state MyPC::FUN_141527160 lets the next interaction start
    /// from (mypc.cpp:1873-1882).</summary>
    public static int StateId(LiveInteractObjects objects, LiveInteractNpc npcs, int otherState)
    {
        if (objects != null && objects.IsInInteraction) return StateInteraction;
        if (npcs != null && npcs.IsCasting) return StateInteractionNpc;
        return otherState;
    }

    /// <summary>As the other overload, with StateReact: 0x3d (<see cref="ReactState.StateId"/>) while the react cast or the
    /// create animation runs. 0x3d is none of the states FUN_141527160 lets the npc or object interaction start from, so a
    /// running react refuses them; TaxiStationAction::vfunc_1 refuses only 0x25 and still polls (actionkeyobject.cpp:769).</summary>
    public static int StateId(LiveInteractObjects objects, LiveInteractNpc npcs, ReactState react, int otherState)
    {
        int id = StateId(objects, npcs, otherState);
        return react != null ? react.CurStateId(id) : id;
    }

    /// <summary>StateSummon's state id (StateSummon::vfunc_1, statesummon.h:30).</summary>
    public const int StateSummon = 0x26;

    /// <summary>As the react overload, with StateSummon (a pet or a ride item): 0x26 while <paramref name="summon"/> casts. StateSummon
    /// is a pc state like the others, so 0x26 is what MyPC::GetCurStateId reads, and it is none of the states
    /// MyPC::FUN_141527160 lets an interaction start from (1, 0xb, 0xf, 0x21, 0x3a; mypc.cpp:1873-1882).</summary>
    public static int StateId(LiveInteractObjects objects, LiveInteractNpc npcs, ReactState react, SummonCast summon, int otherState) =>
        summon != null && summon.IsCasting ? StateSummon : StateId(objects, npcs, react, otherState);

    /// <summary>As the other overload, and a running StateSummon (0x26) is left too: its vfunc_5 (statesummon.cpp:283) cancels
    /// the bar and sends nothing, so a finished cast sends no RequestRide. StateSummon keeps State::vfunc_25 (state.cpp:751,
    /// true), so a server 0x26 keeps it.</summary>
    public static void LeaveForServerState(int state, LiveInteractObjects objects, LiveInteractNpc npcs, ReactState react,
        SummonCast summon)
    {
        LeaveForServerState(state, objects, npcs, react);
        if (state != StateSummon) summon?.Cancel();
    }

    /// <summary>The server put the own pc into a state (<see cref="Ms2.Net.Packets.MyCharacter.StateEntered"/>: OnUserState,
    /// OnDeadUser, OnRevival): MyPC::vfunc_59 -> CStateManager::ChangeState leaves the current state, so a running
    /// StateInteraction (0x19, stateinteractdata.cpp:330), StateInteractionNpc (0x1a, :613) or StateReact (0x3d) runs its
    /// vfunc_5, which cancels the bar without a send. The same state again leaves it too unless the state's vfunc_25 keeps
    /// it (statemanager.cpp:297): StateInteraction and StateReact return false, StateInteractionNpc has State::vfunc_25,
    /// which returns true, so a server 0x1a keeps the npc cast.</summary>
    public static void LeaveForServerState(int state, LiveInteractObjects objects, LiveInteractNpc npcs, ReactState react)
    {
        objects?.CancelCast();
        if (state != 0x1a) npcs?.CancelCast();
        react?.End();
    }

    /// <summary>A hit record on the own pc with damage (PC::vfunc_33 @0x141652080, pc.cpp:921-952; vfunc_35 @0x141652e20,
    /// :1043-1075; GetTotalDamage() &lt; 0, or a push while grabbed) either changes the state (vfunc_59(0xd) to StateHit, or
    /// vfunc_59(1) on a push) or keeps it and runs its vfunc_6. Both leave a running cast state: the change runs the left
    /// state's vfunc_5, and vfunc_6 of StateInteraction (0x19, stateinteractdata.cpp:405-409), StateInteractionNpc (0x1a,
    /// :663-667), StateReact (0x3d, statereact.cpp:256-260), StateSummon (0x26, statesummon.cpp:390-394) and StateRecall
    /// (statesummon.cpp:577-581) is vfunc_59(1), which runs it too. Their vfunc_5 cancels the casting bar and sends nothing, so
    /// a cast that finishes later sends nothing either. A miss (no damage) runs neither. DoT records (vfunc_34) do not reach
    /// vfunc_6; they leave a cast only through StateHit, which <see cref="HitReaction"/> already decides. Returns whether a
    /// cast was left.</summary>
    public static bool LeaveForHit(LiveInteractObjects objects, LiveInteractNpc npcs, ReactState react, SummonCast summon,
        RecallCast recall)
    {
        bool left = false;
        if (objects != null && objects.IsInInteraction) { objects.CancelCast(); left = true; }
        if (npcs != null && npcs.IsCasting) { npcs.CancelCast(); left = true; }
        if (react != null && react.Active) { react.End(); left = true; }
        if (summon != null && summon.IsCasting) { summon.Cancel(); left = true; }
        if (recall != null && recall.IsCasting) { recall.Cancel(); left = true; }
        return left;
    }

    /// <summary>A skill that starts puts the own pc into StateSkill (vfunc_59(0x10)): CStateManager::ChangeState runs the old
    /// state's vfunc_5, which cancels the casting bar and sends nothing. The casting states take a pressed skill from their
    /// own vfunc_8 (State::FUN_1417b9460, state.cpp:984): StateInteraction (stateinteractdata.cpp:401), StateInteractionNpc
    /// (:659), StateReact (statereact.cpp:252), StateSummon (statesummon.cpp:371) and StateRecall (:573).</summary>
    public static void LeaveForSkill(LiveInteractObjects objects, LiveInteractNpc npcs, ReactState react, SummonCast summon,
        RecallCast recall)
    {
        objects?.CancelCast();
        npcs?.CancelCast();
        react?.End();
        summon?.Cancel();
        recall?.Cancel();
    }

    /// <summary>The own ride on puts the pc into StateRide (the new Ridee gives its rider vfunc_59(0x21), ridee.cpp:461, :519), which leaves
    /// the casting states as a skill does: each one's vfunc_5 cancels the bar and sends nothing. A mount that comes back by
    /// itself can arrive while a summon already casts; without this its end asks for a second mount.</summary>
    public static void LeaveForRide(LiveInteractObjects objects, LiveInteractNpc npcs, ReactState react, SummonCast summon,
        RecallCast recall) => LeaveForSkill(objects, npcs, react, summon, recall);

    /// <summary>CSceneStateGame::OnReactor mode 5 (scenestategame.cpp:6756-6767): the own pc's vfunc_59(0x3d, .., 0x9e, 1).
    /// MyPC::vfunc_59 runs PC::vfunc_124 first (pc.cpp:1189), which refuses 0x3d for a dead pc
    /// (<see cref="Ms2.Net.Packets.MyCharacter.DeathOnlyStates"/>); else ChangeState leaves a running StateInteraction or
    /// StateInteractionNpc (<see cref="LeaveForServerState"/>: the bar cancelled, nothing sent), then the create animation
    /// (<see cref="ReactState.BeginCreate"/>). Returns whether the create began.</summary>
    public static bool ServerCreate(Ms2.Net.Packets.MyCharacter me, ReactState react, Ms2.Formats.World.ReactorTable.Reactor data,
        LiveInteractObjects objects, LiveInteractNpc npcs)
    {
        if (react == null || (me?.DeathOnlyStates ?? false)) return false;
        LeaveForServerState(0x3d, objects, npcs, null);
        return react.BeginCreate(data);
    }

    /// <summary>The polls by ascending key; <paramref name="npc"/> tells whether the npc action took the key. 0 B.</summary>
    public static bool Poll(LiveInteractObjects objects, LiveInteractNpc npcs, Vec3 at, Vec3 npcAt, out bool npc) =>
        Poll(objects, npcs, at, npcAt, null, out npc, out _);

    /// <summary>As the other overload, with TaxiStationAction (key 8) polled between gathering (4) and the interact npc
    /// (0x11); <paramref name="taxi"/> is its vfunc_1 and runs only when gathering doesn't apply. 0 B with a cached
    /// delegate.</summary>
    public static bool Poll(LiveInteractObjects objects, LiveInteractNpc npcs, Vec3 at, Vec3 npcAt, System.Func<bool> taxi,
                            out bool npc, out bool onTaxi) =>
        Poll(objects, npcs, at, npcAt, null, taxi, out npc, out _, out onTaxi);

    /// <summary>As the other overload, with HoldAction (key 6) polled between gathering (4) and the taxi (8);
    /// <paramref name="hold"/> is its vfunc_1 and runs only when gathering doesn't apply.</summary>
    public static bool Poll(LiveInteractObjects objects, LiveInteractNpc npcs, Vec3 at, Vec3 npcAt, System.Func<bool> hold,
                            System.Func<bool> taxi, out bool npc, out bool onHold, out bool onTaxi) =>
        Poll(objects, npcs, at, npcAt, hold, taxi, null, out npc, out onHold, out onTaxi, out _);

    /// <summary>As the other overload, with PullObjectWeaponAction (key 0xd) polled between the taxi (8) and the interact npc
    /// (0x11); <paramref name="pull"/> is its vfunc_1 and runs only when gathering, hold and taxi don't apply.</summary>
    public static bool Poll(LiveInteractObjects objects, LiveInteractNpc npcs, Vec3 at, Vec3 npcAt, System.Func<bool> hold,
                            System.Func<bool> taxi, System.Func<bool> pull, out bool npc, out bool onHold, out bool onTaxi, out bool onPull) =>
        Poll(objects, npcs, at, npcAt, hold, null, taxi, pull, out npc, out onHold, out _, out onTaxi, out onPull);

    /// <summary>As the other overload, with QuestUserFindAction (key 7, actionkeyobject.cpp:3006-3063) polled between
    /// HoldAction (6) and TaxiStationAction (8); <paramref name="userFind"/> is its vfunc_1 and runs only when gathering
    /// and hold don't apply. 0 B with cached delegates.</summary>
    public static bool Poll(LiveInteractObjects objects, LiveInteractNpc npcs, Vec3 at, Vec3 npcAt, System.Func<bool> hold,
                            System.Func<bool> userFind, System.Func<bool> taxi, System.Func<bool> pull,
                            out bool npc, out bool onHold, out bool onUserFind, out bool onTaxi, out bool onPull)
    {
        npc = false;
        onHold = false;
        onUserFind = false;
        onTaxi = false;
        onPull = false;
        if (objects != null && objects.PollGatheringAction(at)) return true;
        if (hold != null && hold()) { onHold = true; return true; }
        if (userFind != null && userFind()) { onUserFind = true; return true; }
        if (taxi != null && taxi()) { onTaxi = true; return true; }
        if (pull != null && pull()) { onPull = true; return true; }
        if (npcs != null && npcs.Poll(npcAt)) { npc = true; return true; }
        return objects != null && objects.PollInteractAction(at);
    }

    /// <summary>The key on the action the poll picked: only that action's vfunc_2 runs; its own state gate refuses it while
    /// another interaction's cast runs, and that cast keeps running.</summary>
    public static bool Use(LiveInteractObjects objects, LiveInteractNpc npcs, bool npc, Vec3 at) =>
        npc ? npcs != null && npcs.Use() : objects != null && objects.Use(at);
}
