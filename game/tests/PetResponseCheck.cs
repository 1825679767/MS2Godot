using System;
using System.Collections.Generic;
using Godot;
using Maple2.PacketLib.Tools;
using Ms2.Formats.Pack;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Net.Wire;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/pet_response.tscn) of two pet answers.
/// - Mode 0x11 (OnPetItemDataUpdate, petmanager.cpp:954-975) read by the session: the bag's pet takes the new rarity and body and
///   the bag is told to draw it again; an item the bag lacks changes nothing.
/// - A rename (OnPetRenamed, petmanager.cpp:868-892) changes the name over the pet of its owner alone, and an empty name shows
///   the pet name table's again.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class PetResponseCheck : Node3D
{
    const int Slime = 61000002, Owner = 7, OtherOwner = 8, PetObj = 100, OtherPetObj = 101;
    const long Uid = 5;
    readonly List<string> fails = new();

    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    public override void _Ready()
    {
        try { Evolved(); Renamed(); }
        catch (Exception e) { fails.Add("threw " + e); }
        foreach (var f in fails) GD.Print("pet_response FAIL: " + f);
        GD.Print(fails.Count == 0 ? "pet_response OK" : $"pet_response {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Evolved()
    {
        var live = new LiveSession();
        AddChild(live);
        live.Items.Apply(new ItemMessage.LoadTab(9, new[] { new EquipItem { Id = Slime, Uid = Uid, Rarity = 3, Amount = 1 } }));
        var changed = new List<long>();
        live.Items.Changed += changed.Add;
        PetResponse Read(long uid)
        {
            var w = new ByteWriter();
            w.WriteByte(0x11); w.WriteInt(Owner); w.WriteLong(uid); w.WriteByte(4);
            ItemReader.WriteEmptyBody(w, 2);
            return live.ReadPetResponse(new ByteReader(w.ToArray()), ProtocolProfile.Kms2525);
        }
        Check(Read(Uid + 1).Item == null && changed.Count == 0, "an item the bag lacks was read");
        var r = Read(Uid);
        var held = live.Items.Get(Uid);
        Check(r.Item?.Item != null && ReferenceEquals(r.Item.Item, held), "the bag's pet was not found");
        Check(held.Rarity == 4 && held.Amount == 2, $"the bag's pet has rarity {held.Rarity}, amount {held.Amount}, want 4 and 2");
        Check(changed.Count == 1 && changed[0] == Uid, $"the bag was told {changed.Count} times");
    }

    void Renamed()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var tags = new LiveNameTags(packs);
        AddChild(tags);
        var npcs = new NpcLayer(packs, builder, new Ms2.Formats.World.NpcTable(packs), this) { Tags = tags };
        foreach (var (id, owner) in new[] { (PetObj, Owner), (OtherPetObj, OtherOwner) })
        {
            var pet = new FieldAddPet(id, Slime, Slime, System.Numerics.Vector3.Zero, System.Numerics.Vector3.Zero, 1f, owner) { Name = "old" };
            npcs.Add(new NpcAddedEvent(0, pet.AsNpc()) { Pet = pet });
        }
        string Name(int id) => tags.ShownName(npcs.RootOf(id));
        Check(Name(PetObj) == "old" && Name(OtherPetObj) == "old", $"the new pets show '{Name(PetObj)}' and '{Name(OtherPetObj)}'");
        Check(npcs.RenamePet(Owner, "new"), "the owner's pet was not found");
        Check(Name(PetObj) == "new" && Name(OtherPetObj) == "old", $"after the rename: '{Name(PetObj)}' and '{Name(OtherPetObj)}'");
        Check(!npcs.RenamePet(Owner + 5, "new") && !npcs.RenamePet(0, "new"), "a pc without a pet renamed one");
        npcs.RenamePet(Owner, "");
        string table = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage).StringTableText(Ms2.Ui.Items.PetActor.PetNameTable, Slime);
        Check(table.Length > 0 && Name(PetObj) == table, $"an empty name shows '{Name(PetObj)}', want '{table}'");
    }
}
