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
/// Then the pet's FUN_14166cc40(0x10) (StateIdlePet sub 0x10, stateidle.cpp:961-969, run only for the own PC's pet by vfunc_9
/// :832-873): the own idle pet starts a sequence of action 0x43 ("SKILL", pcactiondata group 0), once while one plays; another
/// PC's pet and a cast without the flag start none.
/// The pet item's term of another PC's worn abilities (CEquipment::FUN_1411e76c0, equipment.cpp:3023-3049): none before
/// OnPetSummoned named its item and pet, the item's special value plus its level-scaled base after, none again once
/// OnPetUnsummoned took the item away.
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
        var skillNames = SkillNames(packs);
        Check(skillNames.Count > 0, "pcactiondata group 0 has no SKILL names");
        int npcId = SkillPetNpc(packs, table, skillNames);
        Check(npcId != 0, "no pet npc whose kfm has a SKILL sequence");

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
        // the pets' idle: the server's sync block of state 1 (ApplySyncBlock enters it)
        foreach (int obj in new[] { AddPet, LaterPet, SelfPet })
            layer.Tracker.Events.Enqueue(new NpcMovedEvent(0, new NpcSync { ObjectId = obj, State = 1, Sequence = -1, Serial = (ushort)obj }));
        layer._Process(0);

        foreach (int obj in new[] { AddPet, LaterPet, SelfPet })
            Check(layer.NpcStunView(obj)?.State == 1, $"pet {obj} is not in the idle state 1 ({layer.NpcStunView(obj)?.State})");
        Cast(WithPet, true, 1, "a PC with a FieldAddUser pet");
        Cast(WithPet, false, 0, "the same cast without the pet flag");
        Cast(Later, true, 0, "a PC before OnPetSummoned named its pet");
        PetAbilityChecks(packs);
        layer.SetPcPet(Later, false, null, LaterPet);
        Cast(Later, true, 1, "a PC whose pet OnPetSummoned named");
        Cast(NoPet, true, 0, "a PC with no pet");
        Cast(Gone, true, 0, "a PC whose pet id names no placed pet");
        foreach (int obj in new[] { AddPet, LaterPet })
            Check(!skillNames.Contains(layer.NpcStunView(obj)?.Playing ?? ""), $"another PC's pet {obj} plays {layer.NpcStunView(obj)?.Playing}");
        Cast(Self, false, 0, "the own PC without the pet flag", 0);
        Cast(Self, true, 1, "the own PC", 1);
        string playing = layer.NpcStunView(SelfPet)?.Playing ?? "";
        Check(skillNames.Contains(playing), $"the own pet plays {playing}, not a SKILL sequence ({string.Join(",", skillNames)})");
        Cast(Self, true, 1, "the own PC again while SKILL plays", 0);
        GD.Print($"pet skill effect: pet npc {npcId}, own pet plays {playing}, reactions {layer.PetSkillReactions}");

        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? $"pet skill effect: ok ({fx})" : $"pet skill effect: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    const int PetAbility = 0x5b;

    /// <summary>The worn ability total of <see cref="Later"/> (no worn items) with a pet item of a pet row that has a constant option
    /// factor: 0 before the summon, the group sum plus the scaled base after, 0 after the unsummon.</summary>
    void PetAbilityChecks(PackSet packs)
    {
        var t = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage);
        Ms2.Ui.Items.PetData row = null;
        foreach (uint id in t.Pets.Ids)
            if (t.Pets.Find(id) is { } r && r.ConstantOptionFactor >= 0.01f && t.Items.Get((int)r.GetItemId())?.PetId == (int)id) { row = r; break; }
        if (row == null) { Check(false, "no pet row with a constant option factor and an item"); return; }
        var item = new EquipItem { Id = (int)row.GetItemId(), Uid = 5, Slot = EquipSlot.Unknown, Rarity = 1, PetLevel = 4 };
        item.Options.Special[0][PetAbility] = 100;
        item.Options.Special[3][PetAbility] = 2;
        int expected = 102 + (int)(100 * (double)row.ConstantOptionFactor + 1e-06) * 3;
        Check(layer.WornAbilityTotalOf(Later, PetAbility) == 0, "a PC with no pet has a pet ability term");
        layer.SetPcPet(Later, true, item, LaterPet);
        Check(layer.WornAbilityTotalOf(Later, PetAbility) == expected, $"the summoned pet's ability term is {layer.WornAbilityTotalOf(Later, PetAbility)}, not {expected}");
        layer.SetPcPet(Later, true, null, 0);
        Check(layer.WornAbilityTotalOf(Later, PetAbility) == 0, "an unsummoned pet keeps its ability term");
        layer.SetPcPet(Later, true, item, LaterPet);   // the checks below expect the pet named
    }

    /// <summary>The npc of the lowest pet id (Table/petProperty.xml) whose kfm (in the npc archive) has a SKILL name.</summary>
    static int SkillPetNpc(PackSet packs, Ms2.Formats.World.NpcTable table, HashSet<string> skillNames)
    {
        var kfms = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
        foreach (var e in packs.List(NpcLayer.NpcArchive))
            if (e.EndsWith(".kfm", System.StringComparison.OrdinalIgnoreCase)) kfms[System.IO.Path.GetFileNameWithoutExtension(e)] = e;
        var pets = new Ms2.Ui.Items.PetDataTable(packs);
        var ids = new List<uint>(pets.Ids);
        ids.Sort();
        foreach (uint pid in ids)
        {
            if (pets.NpcIdOf(pid) is not uint nid || table.Find((int)nid) is not { } row || string.IsNullOrEmpty(row.Kfm)) continue;
            if (!kfms.TryGetValue(row.Kfm, out var entry)) continue;
            var kfm = Ms2.Formats.Model.KfmFile.Load(packs, NpcLayer.NpcArchive, entry);
            foreach (var n in skillNames) if (kfm.ByName(n) != null) return (int)nid;
        }
        return 0;
    }

    static HashSet<string> SkillNames(PackSet packs)
    {
        var x = Ms2.Formats.Text.PackXml.Parse(packs.Read("Xml", "table/pcactiondata.xml"));
        var set = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        foreach (var g in x.Root?.Elements("group") ?? System.Linq.Enumerable.Empty<System.Xml.Linq.XElement>())
        {
            if ((string)g.Attribute("groupID") != "0") continue;
            foreach (var v in g.Elements("v"))
                if (string.Equals((string)v.Attribute("type"), "SKILL", System.StringComparison.OrdinalIgnoreCase))
                    foreach (var n in ((string)v.Attribute("names") ?? "").Split(',')) if (n.Trim().Length > 0) set.Add(n.Trim());
            break;
        }
        return set;
    }

    void Cast(int actor, bool petFlag, int want, string what, int wantReactions = 0)
    {
        int before = layer.PetSkillEffects, reactBefore = layer.PetSkillReactions;
        layer.Tracker.Events.Enqueue(new SkillUsedEvent(0, new SkillUse(900 + serial, serial++, actor, Skill, Level, 0, default,
            new System.Numerics.Vector3(0, 1, 0), default, 0f, petFlag, false, 0, null)));
        layer._Process(0);
        int got = layer.PetSkillEffects - before;
        Check(got == want, $"{what}: {got} pet effects, not {want}");
        int react = layer.PetSkillReactions - reactBefore;
        Check(react == wantReactions, $"{what}: {react} pet SKILL sequences, not {wantReactions}");
    }
}
