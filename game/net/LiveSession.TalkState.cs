using Godot;

namespace Ms2Godot.Net;

/// <summary>
/// The own player's StateTalk, which the client itself enters and leaves around a talk (the server sends the player no state for
/// it): MyPC::vfunc_94 at the talk's start (<see cref="Ms2.Ui.Hud.MyPcTalk.Start"/>) and UITalkManager::ResetTalk at its end
/// (<see cref="Ms2.Ui.Hud.MyPcTalk.Reset"/>).
/// </summary>
public partial class LiveSession
{
    /// <summary>The object id of the npc the own StateTalk was entered for (the talk npc: GetTalkNpc is FindNpcById(m_nNpcId), which
    /// a mode 10 talk sets to the packet's npc although the talk has none of its own); 0 when no talk entered it.</summary>
    int talkStateNpc;

    /// <summary>UITalkManager::FUN_141b1ff80 and FUN_141b200d0 (uitalkcinematic.cpp:1456-1500): MyPC::vfunc_94(npc id) after
    /// m_nNpcId is set. <paramref name="npcAt"/> is the npc's place in the field, <paramref name="dummyNpc"/> its property
    /// tag 8.</summary>
    internal void BeginOwnTalk(int npcObjectId, Vector3 npcAt, bool dummyNpc)
    {
        if (player == null || !IsInstanceValid(player)) return;
        talkStateNpc = npcObjectId;
        var target = new System.Numerics.Vector3(npcAt.X, -npcAt.Z, npcAt.Y);   // the MS2 axes (z up), as Player.LookAtPointMs2 reads them
        Ms2.Ui.Hud.MyPcTalk.Start(true, dummyNpc, target, t => player.LookAtPointMs2(t, false), EnterOwnClientState);
    }

    /// <summary>The own client's vfunc_59(state), as OnUserState runs it for a state the server sets: the state, the held item put
    /// away and the body's entry.</summary>
    bool EnterOwnClientState(int st)
    {
        if (!Me.EnterOwnState(st)) return false;
        HeldItem.UserState(st, Send);
        if (player != null && IsInstanceValid(player) && !player.RideeRefuses(st))
            player.EnterServerState(Ms2.Ui.OwnStateExit.BodyEntryOf(st));
        return true;
    }

    /// <summary>UITalkManager::ResetTalk (uitalkcinematic.cpp:1507-1519): the player still in StateTalk goes to StateIdle.</summary>
    void ResetOwnTalk()
    {
        talkStateNpc = 0;
        Ms2.Ui.Hud.MyPcTalk.Reset(Me.State, () =>
        {
            if (Me.LeaveServerState(Ms2.Ui.Hud.MyPcTalk.StateTalk) && LiveCheck) GD.Print("live: the talk is over, the own pc leaves StateTalk");
        });
    }
}
