using System.Numerics;

namespace Ms2.Ui.Hud;

/// <summary>
/// The own player's half of a talk's start and end. MyPC::vfunc_94 (mypc.cpp:2908-2930), which UITalkManager::FUN_141b1ff80
/// (NpcTalk mode 1) and FUN_141b200d0 (mode 10) call with the talk npc's object id: the player looks at the npc
/// (PCBase::LookAtPoint with bTurn 0: the target yaw, not the facing), except at an npc with property tag 8 "dummy_npc", and
/// enters StateTalk (vfunc_59(0x16)) either way. UITalkManager::ResetTalk (uitalkcinematic.cpp:1507-1519) leaves StateTalk for
/// StateIdle (vfunc_59(1)) when the player is still in it. The server sends the player no state of its own for a talk.
/// </summary>
public static class MyPcTalk
{
    /// <summary>StateTalk's id.</summary>
    public const int StateTalk = 0x16;

    /// <summary>MyPC::vfunc_94 with an object id: nothing for an object that is not on the field. A "dummy_npc" is not looked at
    /// (<paramref name="dummyNpc"/>); the state is entered whatever the look did. Returns whether the object was found.</summary>
    public static bool Start(bool targetFound, bool dummyNpc, Vector3 targetMs2, Action<Vector3> lookAt, Func<int, bool> enterState)
    {
        if (!targetFound) return false;
        if (!dummyNpc) lookAt(targetMs2);
        enterState(StateTalk);
        return true;
    }

    /// <summary>ResetTalk's player part: <paramref name="leave"/> runs when the player's state is StateTalk, and only then.</summary>
    public static bool Reset(int currentState, Action leave)
    {
        if (currentState != StateTalk) return false;
        leave();
        return true;
    }
}
