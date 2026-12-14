using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/pet_revive.tscn) of a pet's StateSummonRevive (0x30) in NpcLayer, frame by frame, with its dead
/// owner not revival blocked: the state's entry starts the 3000 ms timer (vfunc_4), the update sends Revival mode 3 once the
/// timer runs out (vfunc_3, statesummon.cpp:800-815), and only a leave and a new entry send again.
/// - one entry sends once, and a later 0x30 block while the pet stays in the state (the same-state change is refused,
///   statemanager.cpp:297) sends nothing more;
/// - OnTombstone's pet part (scenestategame.cpp:9655-9659) changes the pet to state 1 in its call, and CStateManager::ChangeState
///   runs the old state's vfunc_5 at once (statemanager.cpp:301): a tomb hit and the next 0x30 block in one frame enter the state
///   anew and send again;
/// - the hit and the block in two frames send once more, not twice;
/// - any other state a block sets leaves 0x30 in the same way: a block of state 1 and a 0x30 block in one frame send again.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class PetReviveCheck : Node3D
{
    const int Owner = 7, PetObj = 100;
    ushort serial;

    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var table = new Ms2.Formats.World.NpcTable(packs);
        var npcs = new NpcLayer(packs, builder, table, this);
        var fails = new System.Collections.Generic.List<string>();
        void Check(bool ok, string what) { if (!ok) fails.Add(what); }
        int npcId = 0;
        foreach (int id in new[] { 61000001, 21000001, 11000001 })
            if (table.Find(id) != null) { npcId = id; break; }
        Check(npcId != 0, "no npc row");
        int sends = 0;
        npcs.PetOwnerState = o => (o == Owner, false);
        npcs.PetReviveSend = o => { if (o == PetObj) sends++; };
        var pet = new FieldAddPet(PetObj, npcId, npcId, System.Numerics.Vector3.Zero, System.Numerics.Vector3.Zero, 1f, Owner);
        npcs.Add(new NpcAddedEvent(0, pet.AsNpc()) { Pet = pet });
        void Block(byte state) => npcs.Move(new NpcMovedEvent(0, new NpcSync { ObjectId = PetObj, State = state, Sequence = -1, Serial = ++serial }));
        void Run(float seconds) { for (float t = 0; t < seconds; t += 0.1f) npcs.Process(0.1f); }

        Block(PetReviveState.StateId);
        npcs.Process(0.016f);
        Check(npcs.StateOf(PetObj) == PetReviveState.StateId, $"the 0x30 block left the pet in state {npcs.StateOf(PetObj)}");
        Run(3.2f);
        Check(sends == 1, $"{sends} sends after the first entry, not 1");
        Block(PetReviveState.StateId);
        Run(4f);
        Check(sends == 1, $"{sends} sends after a 0x30 block in the state, not 1");

        // the tomb hit and the next control in one frame; the hit names the pc's pet (its tomb sound), another pc has none
        int hitPet = npcs.PetTombHit(Owner);
        Check(hitPet == PetObj, $"the tomb hit found pet {hitPet}, not {PetObj}");
        Check(npcs.PetTombHit(Owner + 1) == 0, "the tomb hit found a pet for a pc without one");
        // CPet::vfunc_116: the pet's team is 1 whatever its skin row's friendly, in the hit candidates too
        Check(npcs.TeamOf(PetObj) == Ms2.Ui.Items.PetActor.Team, $"the pet's team is {npcs.TeamOf(PetObj)}, not 1");
        var cands = new System.Collections.Generic.List<Ms2.Ui.Skills.HitCandidate>();
        npcs.HitCandidates(cands);
        Check(cands.Exists(c => c.Id == PetObj && c.Team == Ms2.Ui.Items.PetActor.Team && c.Kind == Ms2.Ui.Skills.HitKind.Pet && c.PetOwned), "the pet is not an owned pet hit candidate of team 1");
        // CPet::vfunc_58: the hit effects' object kind is 2 only for a pet of the local player
        Check(cands.Exists(c => c.Id == PetObj && !c.PetOfSelf), "another player's pet is marked the local player's");
        npcs.SelfObjectId = () => Owner;
        cands.Clear();
        npcs.HitCandidates(cands);
        Check(cands.Exists(c => c.Id == PetObj && c.PetOfSelf), "the local player's pet is not marked its own");
        npcs.SelfObjectId = () => 0;
        Block(PetReviveState.StateId);
        npcs.Process(0.016f);
        Run(3.2f);
        Check(sends == 2, $"{sends} sends after the tomb hit and a 0x30 block in one frame, not 2");

        // in two frames: once more, not twice
        npcs.PetTombHit(Owner);
        npcs.Process(0.016f);
        Check(npcs.StateOf(PetObj) == 1, $"the tomb hit left the pet in state {npcs.StateOf(PetObj)}");
        Block(PetReviveState.StateId);
        npcs.Process(0.016f);
        Run(8f);
        Check(sends == 3, $"{sends} sends after the tomb hit and a 0x30 block in two frames, not 3");

        // another state's block and a 0x30 block in one frame
        Block(1);
        Block(PetReviveState.StateId);
        npcs.Process(0.016f);
        Run(3.2f);
        Check(sends == 4, $"{sends} sends after a state 1 block and a 0x30 block in one frame, not 4");

        // a hit with no new control: the pet stays out and sends nothing
        npcs.PetTombHit(Owner);
        Run(8f);
        Check(sends == 4 && npcs.StateOf(PetObj) == 1, $"{sends} sends, state {npcs.StateOf(PetObj)} after a hit with no control");

        // StateSummonItemPick (0x32): its vfunc_3 runs each frame the pet is in the state, with the pet and its owner, and stops on leaving
        int pickFrames = 0, pickOwner = 0;
        npcs.PetItemPickFrame = (pet, owner) => { if (pet == PetObj) { pickFrames++; pickOwner = owner; } };
        npcs.Process(0.016f);
        Check(pickFrames == 0, $"{pickFrames} pick frames outside the state");
        Block(NpcStates.PetItemPickState);
        npcs.Process(0.016f);
        Check(npcs.StateOf(PetObj) == NpcStates.PetItemPickState, $"the 0x32 block left the pet in state {npcs.StateOf(PetObj)}");
        Run(0.5f);
        Check(pickFrames >= 5 && pickOwner == Owner, $"{pickFrames} pick frames for owner {pickOwner} in 0.5 s");
        Block(1);
        npcs.Process(0.016f);
        int after = pickFrames;
        Run(0.5f);
        Check(pickFrames == after, $"{pickFrames - after} pick frames after leaving the state");

        GD.Print($"pet revive: npc {npcId}, {sends} sends, {(fails.Count == 0 ? "ok" : "FAIL " + string.Join("; ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
