using System.Collections.Generic;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/pet_voice.tscn) of the idle pet's sub-states 0x10 and 0x11 in NpcLayer, frame by frame:
/// - OnSkillUse's FUN_14166cc40(0x10) (scenestategame.cpp:3343-3347) on a pet in state 1: sub 0x10, the SKILL action (0x43) when
///   the body has it (FUN_1417d02e0, stateidle.cpp:960-969) and the pet voice 0x5e once (PlayPetVoice, m_nVoiced);
/// - while a balloon shows, a sequence's end keeps the sub-state and m_nVoiced; the first end with none shown puts the sub-state
///   back to 1 (StateIdlePet::EndOfSequence, stateidle.cpp:876-891), and the next skill use speaks again;
/// - a pet in another state (StateSummonRevive) takes no sub-state and says nothing;
/// - OnTombstone's pet part (scenestategame.cpp:9655-9659): sub 0x11 with the pet voice 0x60 (PlayReviveAnimation, :971-980);
///   the revive sequence's end puts it back to 1.
/// - StateSummonExpire (0x31): the tired line 0x5b at the entry and each PetTiredTime (statesummon.cpp:854-875).
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class PetVoiceCheck : Node3D
{
    const int Owner = 7, PetObj = 100;
    ushort serial;

    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var table = new Ms2.Formats.World.NpcTable(packs);
        var npcs = new NpcLayer(packs, builder, table, this);
        var fails = new List<string>();
        void Check(bool ok, string what) { if (!ok) fails.Add(what); }
        // every pet's npc body: which have the SKILL action's sequences (the check runs on the first that has, else the first pet)
        var petNpcs = new SortedSet<int>();
        var petTable = new Ms2.Ui.Items.PetDataTable(packs);
        foreach (uint pid in petTable.Ids)
            if (petTable.NpcIdOf(pid) is uint n && n != 0 && table.Find((int)n) != null) petNpcs.Add((int)n);
        npcs.PetVoiceLine = (_, _) => null;
        int self = Owner + 1;
        npcs.SelfObjectId = () => self;   // the survey's pets are the own PC's (StateIdlePet's switch runs for the own pet only)
        int surveyObj = 1000, withSkill = 0, npcId = 0, firstPet = 0;
        var noSkill = new List<int>();
        foreach (int n in petNpcs)
        {
            int obj = ++surveyObj;
            var sp = new FieldAddPet(obj, n, n, new System.Numerics.Vector3(obj * 10, 0, 0), System.Numerics.Vector3.Zero, 1f, Owner + 1);
            npcs.Add(new NpcAddedEvent(0, sp.AsNpc()) { Pet = sp });
            npcs.Move(new NpcMovedEvent(0, new NpcSync { ObjectId = obj, State = 1, Sequence = -1, Serial = 1 }));
            npcs.Process(0.016f);
            npcs.PetSkillSub(obj);
            if (firstPet == 0) firstPet = n;
            if (npcs.PetSubOf(obj).SkillSeqs > 0) { withSkill++; if (npcId == 0) npcId = n; } else noSkill.Add(n);
            npcs.Remove(obj, false);
        }
        npcs.Process(0.016f);
        self = Owner;
        GD.Print($"pet voice: {petNpcs.Count} pet npc bodies, {withSkill} with SKILL sequences; without: {string.Join(",", noSkill.GetRange(0, System.Math.Min(20, noSkill.Count)))}{(noSkill.Count > 20 ? ",..." : "")}");
        if (npcId == 0) npcId = firstPet;
        foreach (uint pid in petTable.Ids)
            if (petTable.NpcIdOf(pid) == (uint)npcId) { GD.Print($"pet voice: npc {npcId} is pet {pid} (item {petTable.Find(pid).GetItemId()})"); break; }
        Check(npcId != 0, "no pet npc row");
        var voices = new List<int>();
        bool balloonShows = true;
        int ends = 0;
        npcs.PetVoiceLine = (id, kind) => id == PetObj ? "line" : null;
        npcs.PetVoiceGiven = (kind, npc, text) => voices.Add(kind);
        npcs.PetSequenceEnded = id => { ends++; return !balloonShows; };
        npcs.PetOwnerState = o => (o == Owner, false);
        npcs.PetReviveSend = _ => { };
        var pet = new FieldAddPet(PetObj, npcId, npcId, System.Numerics.Vector3.Zero, System.Numerics.Vector3.Zero, 1f, Owner);
        npcs.Add(new NpcAddedEvent(0, pet.AsNpc()) { Pet = pet });
        void Block(byte state) => npcs.Move(new NpcMovedEvent(0, new NpcSync { ObjectId = PetObj, State = state, Sequence = -1, Serial = ++serial }));
        void Run(float seconds) { for (float t = 0; t < seconds; t += 0.05f) npcs.Process(0.05f); }
        string Voices() => string.Join(",", voices.ConvertAll(k => $"0x{k:x}"));

        Block(1);
        npcs.Process(0.016f);
        Check(npcs.StateOf(PetObj) == 1, $"the pet starts in state {npcs.StateOf(PetObj)}, not 1");
        Check(npcs.PetSubOf(PetObj).Sub == 1, $"the pet starts in sub {npcs.PetSubOf(PetObj).Sub}, not 1");

        // a skill use: sub 0x10, the voice 0x5e once, the SKILL action when the body has one
        Check(npcs.PetSkillSub(PetObj), "the idle pet took no skill sub-state");
        npcs.Process(0.016f);
        var s = npcs.PetSubOf(PetObj);
        Check(s.Sub == 0x10 && s.Voiced, $"after a skill use: sub 0x{s.Sub:x}, voiced {s.Voiced}, not 0x10 and voiced");
        Check(Voices() == "0x5e", $"after a skill use: voices [{Voices()}], not [0x5e]");
        Check(s.SkillSeqs <= 0 || s.SkillSeq, $"the body has {s.SkillSeqs} SKILL sequences but plays none of them");
        npcs.PetSkillSub(PetObj);
        Check(Voices() == "0x5e", $"a second skill use in the sub-state spoke again: [{Voices()}]");

        // the balloon shows: sequence ends keep the sub-state (and the SKILL action) and m_nVoiced
        Run(6f);
        s = npcs.PetSubOf(PetObj);
        Check(ends > 0, "no sequence end in 6 s while the pet spoke");
        Check(s.Sub == 0x10 && s.Voiced, $"sequence ends while the balloon shows: sub 0x{s.Sub:x}, voiced {s.Voiced}");
        Check(s.SkillSeqs <= 0 || s.SkillSeq, "the SKILL action is not held in the sub-state");
        // no balloon: the next end puts it back to 1
        balloonShows = false;
        Run(6f);
        s = npcs.PetSubOf(PetObj);
        Check(s.Sub == 1 && !s.Voiced, $"a sequence end with no balloon: sub 0x{s.Sub:x}, voiced {s.Voiced}, not 1 and not voiced");
        npcs.PetSkillSub(PetObj);
        Check(Voices() == "0x5e,0x5e", $"the next skill use: voices [{Voices()}], not [0x5e,0x5e]");
        Run(6f);
        Check(npcs.PetSubOf(PetObj).Sub == 1, $"the second skill sub-state did not end: 0x{npcs.PetSubOf(PetObj).Sub:x}");

        // another PC's pet takes no sub-state (CPet::FUN_140b10360 finds no own PC)
        self = Owner + 1;
        Check(!npcs.PetSkillSub(PetObj) && voices.Count == 2, $"another PC's pet took the skill sub-state: [{Voices()}]");
        self = Owner;

        // another state takes no sub-state
        Block(PetReviveState.StateId);
        npcs.Process(0.016f);
        Check(!npcs.PetSkillSub(PetObj), "a pet in StateSummonRevive took the skill sub-state");
        Check(voices.Count == 2, $"a pet in StateSummonRevive spoke: [{Voices()}]");

        // the tomb hit on another PC's pet: it leaves StateSummonRevive, but plays and says nothing (vfunc_9 returns first)
        self = Owner + 1;
        int otherHit = npcs.PetTombHit(Owner);
        npcs.Process(0.016f);
        s = npcs.PetSubOf(PetObj);
        int revive = npcs.SequenceId(PetObj, Ms2.Ui.Items.PetActor.ReviveSequence);
        Check(otherHit == PetObj && npcs.StateOf(PetObj) == 1, $"another PC's pet at the tomb hit: found {otherHit}, state {npcs.StateOf(PetObj)}, not the pet in 1");
        Check(s.Sub == 1 && !s.Voiced && voices.Count == 2, $"another PC's pet at the tomb hit: sub 0x{s.Sub:x}, voiced {s.Voiced}, voices [{Voices()}], not 1, unvoiced, [0x5e,0x5e]");
        Check(revive < 0 || npcs.PlayingSequence(PetObj) != revive, $"another PC's pet at the tomb hit plays {Ms2.Ui.Items.PetActor.ReviveSequence}");
        self = Owner;
        Block(PetReviveState.StateId);
        npcs.Process(0.016f);

        // the tomb hit: sub 0x11, the voice 0x60, back to 1 at the revive sequence's end
        int hit = npcs.PetTombHit(Owner);
        Check(hit == PetObj, $"the tomb hit found pet {hit}");
        s = npcs.PetSubOf(PetObj);
        Check(s.Sub == 0x11 && Voices() == "0x5e,0x5e,0x60", $"after the tomb hit: sub 0x{s.Sub:x}, voices [{Voices()}], not 0x11 and [..,0x60]");
        Run(8f);
        Check(npcs.PetSubOf(PetObj).Sub == 1, $"the revive sequence's end left sub 0x{npcs.PetSubOf(PetObj).Sub:x}");

        // a clamped Revive_A (pet 60000010: 1.33 s, shorter than the balloon) ends while the 0x60 balloon shows: sub 1, still
        // voiced; the IDLE action follows it (FUN_1417cfea0), so once the balloon is gone an idle end clears m_nVoiced and the
        // next skill use speaks again
        const int ClampObj = 101, ClampNpc = 60000010;
        int skillSeqs = npcs.PetSubOf(PetObj).SkillSeqs;
        npcs.Remove(PetObj, false);
        var clampPet = new FieldAddPet(ClampObj, ClampNpc, ClampNpc, System.Numerics.Vector3.Zero, System.Numerics.Vector3.Zero, 1f, Owner);
        npcs.Add(new NpcAddedEvent(0, clampPet.AsNpc()) { Pet = clampPet });
        npcs.Move(new NpcMovedEvent(0, new NpcSync { ObjectId = ClampObj, State = 1, Sequence = -1, Serial = ++serial }));
        npcs.Process(0.016f);
        Check(npcs.SequenceId(ClampObj, Ms2.Ui.Items.PetActor.ReviveSequence) >= 0, $"pet npc {ClampNpc} has no {Ms2.Ui.Items.PetActor.ReviveSequence}");
        balloonShows = true;
        int before = voices.Count;
        Check(npcs.PetTombHit(Owner) == ClampObj && voices.Count == before + 1, $"the tomb hit on pet npc {ClampNpc}: voices [{Voices()}]");
        Run(3f);
        s = npcs.PetSubOf(ClampObj);
        Check(s.Sub == 1 && s.Voiced, $"the clamped revive ended under the balloon: sub 0x{s.Sub:x}, voiced {s.Voiced}, not 1 and voiced");
        balloonShows = false;
        Run(6f);
        s = npcs.PetSubOf(ClampObj);
        Check(!s.Voiced, "the balloon is gone but the pet stays voiced (no sequence end after the clamped revive)");
        before = voices.Count;
        npcs.PetSkillSub(ClampObj);
        Check(voices.Count == before + 1 && voices[^1] == Ms2.Ui.Items.PetVoice.Skill, $"the skill use after the clamped revive: voices [{Voices()}], no new 0x5e");

        // StateSummonExpire (0x31, statesummon.cpp:854-875): a 0x31 block enters it; the tired line (FUN_140b114e0(0x5b), no
        // m_nVoiced) comes at once, then each PetTiredTime; the idle sub-state's voice is not used; a new entry speaks at once again
        var tired = new List<long>();
        npcs.PetSayLine = (id, kind) => { if (id == ClampObj && kind == Ms2.Ui.Items.PetVoice.Tired) tired.Add((long)(npcs.Now * 1000.0)); return "tired"; };
        npcs.PetTiredTimeMs = () => 10000;
        void ClampBlock(byte state) => npcs.Move(new NpcMovedEvent(0, new NpcSync { ObjectId = ClampObj, State = state, Sequence = -1, Serial = ++serial }));
        ClampBlock(PetExpireState.StateId);
        npcs.Process(0.05f);
        Check(npcs.StateOf(ClampObj) == PetExpireState.StateId, $"a 0x31 block left the pet in state 0x{npcs.StateOf(ClampObj):x}");
        Check(tired.Count == 1, $"the entry into StateSummonExpire said {tired.Count} tired lines, not 1");
        Run(9.8f);
        Check(tired.Count == 1, $"under PetTiredTime the pet said {tired.Count} tired lines, not 1");
        Run(0.4f);
        Check(tired.Count == 2 && tired[1] - tired[0] >= 10000 && tired[1] - tired[0] < 10100, $"tired lines at [{string.Join(",", tired)}] ms, not 10 s apart");
        ClampBlock(PetExpireState.StateId);
        npcs.Process(0.05f);
        Check(tired.Count == 2, "the same state again (no entry) said the tired line again");
        ClampBlock(1);
        npcs.Process(0.05f);
        ClampBlock(PetExpireState.StateId);
        npcs.Process(0.05f);
        Check(tired.Count == 3, $"a new entry into StateSummonExpire said {tired.Count - 2} tired lines, not 1");
        GD.Print($"pet voice: tired lines at [{string.Join(",", tired)}] ms");

        GD.Print($"pet voice: npc {npcId}, SKILL sequences {skillSeqs}, {ends} sequence ends, voices [{Voices()}], "
            + (fails.Count == 0 ? "ok" : "FAIL " + string.Join("; ", fails)));
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
