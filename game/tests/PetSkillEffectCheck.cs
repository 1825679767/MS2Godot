using System.Collections.Generic;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/pet_skill_effect.tscn, game data) of OnSkillUse's pet part (scenestategame.cpp:3343-3347): a
/// SkillUse with the pet flag plays the PetEffectSkill constant on the caster's summoned pet (PCBase::FUN_141676a10, the
/// object m_unk_b70 names), once per packet, for:
/// - another PC whose FieldAddUser named the pet (scenestategame.cpp:11285);
/// - another PC whose pet OnPetSummoned named later (FUN_141676a50, petmanager.cpp:797);
/// - the own PC (its session pet id);
/// and nothing for the same cast without the flag, a PC with no pet, or a pet id that names no placed pet.
/// The constant names a file of the effect pack on the loaded data (its doubled backslash taken as one separator).
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class PetSkillEffectCheck : Node3D
{
    const int Self = 5, WithPet = 21, Later = 22, NoPet = 23, Gone = 24;
    const int SelfPet = 102, AddPet = 100, LaterPet = 101, GonePet = 103;
    /// <summary>Knight Shield Rush, on both data sets.</summary>
    const int Skill = 10100091, Level = 1;
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    RemoteLayer layer;
    int serial = 1;

    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var field = new FieldStub(packs);
        AddChild(field);
        layer = new RemoteLayer(field, builder, 1);
        layer.Tracker.Entered(Self);
        layer.OwnPetObjectId = () => SelfPet;

        string fx = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage).PetEffectSkill;
        string entry = "effect/" + fx.Replace('\\', '/').ToLowerInvariant();
        Check(packs.Exists("Xml", entry), $"PetEffectSkill {fx} names no effect file ({entry})");

        var table = new Ms2.Formats.World.NpcTable(packs);
        int npcId = 0;
        foreach (int id in new[] { 61000001, 21000001, 11000001 })
            if (table.Find(id) != null) { npcId = id; break; }
        Check(npcId != 0, "no npc row");

        foreach (var (id, pet) in new[] { (WithPet, AddPet), (Later, 0), (NoPet, 0), (Gone, GonePet) })
        {
            var u = new FieldAddUser { ObjectId = id, User = new UserBlock { Name = "r" + id, CharacterId = 100 + id, Gender = 1 }, PetObjectId = pet };
            u.Position = new System.Numerics.Vector3(-1000 + 300 * id, 0, 10);
            u.Stats[0].Health = 100; u.Stats[2].Health = 100;
            layer.Tracker.Events.Enqueue(new UserAddedEvent(0, u, false));
        }
        foreach (var (obj, owner) in new[] { (AddPet, WithPet), (LaterPet, Later), (SelfPet, Self) })
        {
            var p = new FieldAddPet(obj, npcId, npcId, new System.Numerics.Vector3(obj, 200, 10), System.Numerics.Vector3.Zero, 1f, owner);
            layer.Tracker.Events.Enqueue(new NpcAddedEvent(0, p.AsNpc()) { Pet = p });
        }
        layer._Process(0);

        Cast(WithPet, true, 1, "a PC with a FieldAddUser pet");
        Cast(WithPet, false, 0, "the same cast without the pet flag");
        Cast(Later, true, 0, "a PC before OnPetSummoned named its pet");
        layer.SetPcPet(Later, LaterPet);
        Cast(Later, true, 1, "a PC whose pet OnPetSummoned named");
        Cast(NoPet, true, 0, "a PC with no pet");
        Cast(Gone, true, 0, "a PC whose pet id names no placed pet");
        Cast(Self, true, 1, "the own PC");

        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? $"pet skill effect: ok ({fx})" : $"pet skill effect: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Cast(int actor, bool petFlag, int want, string what)
    {
        int before = layer.PetSkillEffects;
        layer.Tracker.Events.Enqueue(new SkillUsedEvent(0, new SkillUse(900 + serial, serial++, actor, Skill, Level, 0, default,
            new System.Numerics.Vector3(0, 1, 0), default, 0f, petFlag, false, 0, null)));
        layer._Process(0);
        int got = layer.PetSkillEffects - before;
        Check(got == want, $"{what}: {got} pet effects, not {want}");
    }
}
