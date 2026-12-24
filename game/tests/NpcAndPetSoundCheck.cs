using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;
using Ms2Godot.World;
using V3 = System.Numerics.Vector3;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/npc_and_pet_sound.tscn) of two sounds the server's packets start in a field:
/// - PlayNpcSound (CSceneStateGame::OnPlayNpcSound, scenestategame.cpp:7302): the voice at the npc of the id, also when the packet
///   comes in the frame of the npc's add; nothing for an unknown id or an empty name;
/// - FieldAddPet: the summon sound 02100199 at the owner, also while the pet's body still loads;
/// - FieldRemovePet (OnFieldRemovePet, :9614-9638): the system sound 02100200 at the owner, for the own pet and another player's,
///   not for a hidden pet, a pet whose owner is not here, a pet without an owner, or the same object removed by FieldRemoveNpc.
/// Needs MS2_DATA. Quits with 0 when it holds, else 1.
/// </summary>
public partial class NpcAndPetSoundCheck : Node3D
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    const int Self = 7, Other = 8, Npc = 50, Pet = 100;
    const string Away = "System/02100200", Voice = "ko/Npc/01000022";
    readonly List<string> fails = new();
    PackSet packs;
    FieldAudio audio;
    LiveSession session;
    RemoteLayer layer;
    int petId, pets;

    public override void _Ready()
    {
        try { Run(); }
        catch (Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        if (LiveSession.Instance == session) typeof(LiveSession).GetProperty(nameof(LiveSession.Instance)).SetValue(null, null);
        GD.Print($"npc and pet sound check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Run()
    {
        packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        session = new LiveSession { Name = "LiveSession", ProcessMode = ProcessModeEnum.Disabled };
        AddChild(session);
        typeof(LiveSession).GetProperty(nameof(LiveSession.Instance)).SetValue(null, session);
        audio = new FieldAudio();
        AddChild(audio);
        if (!audio.Open(Settings.DataDir, packs)) { fails.Add("no sound bank"); return; }
        audio.Viewer = () => Vector3.Zero;
        var field = new FieldStub(packs);
        AddChild(field);
        layer = new RemoteLayer(field, builder, 1);
        layer.SetProcess(false);
        field.AddChild(new RegionSkills(packs, builder) { Name = "RegionSkills", ProcessMode = ProcessModeEnum.Disabled });
        typeof(LiveSession).GetField("remote", Any).SetValue(session, layer);
        typeof(LiveSession).GetField("selfObject", Any).SetValue(session, Self);
        session.BindPets(layer);
        var visual = new Node3D { Name = "Visual" };
        var me = new Player { Name = "Me", Visual = visual };
        me.AddChild(visual);
        AddChild(me);
        me.SetProcess(false);
        me.SetPhysicsProcess(false);
        me.GlobalPosition = new Vector3(120, 0, 0);
        typeof(LiveSession).GetField("player", Any).SetValue(session, me);

        var rows = new Ms2.Formats.World.NpcTable(packs).Rows;
        petId = rows.Select(r => r.Id).Where(i => i >= 61000000 && i < 62000000).Min();
        int npcId = rows.Select(r => r.Id).Where(i => i >= 11000000 && i < 12000000).Min();

        // the npc's add and its voice in one frame
        layer.Tracker.Events.Enqueue(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = Npc, NpcId = npcId, Position = new V3(300, 40, 5) }));
        Expect("a voice in the frame of the npc's add", 1, "Npc/01000022", new Vector3(300, 5, -40), Say(Npc, Voice));
        Expect("a voice of no npc", 0, null, default, Say(Npc + 1, Voice));
        Expect("an empty name", 0, null, default, Say(Npc, ""));

        Expect("the own pet comes, its body still loading", 1, "System/02100199", me.GlobalPosition, Add(Self));
        Expect("the own pet goes", 1, Away, me.GlobalPosition, Add(Self), Remove());
        layer.Tracker.Events.Enqueue(new UserAddedEvent(0, new FieldAddUser { ObjectId = Other, Position = new V3(-200, 60, 0), User = new UserBlock { Name = "r", CharacterId = 1008, Gender = 1, Job = 10 } }, false));
        // a player who comes in stands 25 up (OnAddUser, scenestategame.cpp:11138) until there is ground under it: none here
        Expect("another player's pet goes", 1, Away, new Vector3(-200, 25, -60), Add(Other), Remove());
        Expect("the pet of a player who is not here goes", 0, null, default, Add(Other + 1), Remove());
        Expect("a pet without an owner goes", 0, null, default, Add(0), Remove());
        Expect("a pet's object removed as an npc", 0, null, default, Add(Self), new NpcRemovedEvent(0, Pet + pets, false));
        var status = GameOptions.Current.StatusOption;
        Expect("the own pet hidden for a reason of the client's goes", 0, null, default, Add(Self), Hide(), Remove());
        bool mine = status.DisplayHideMyPet, only = status.DisplayShowOnlyMyPet;
        try
        {
            status.DisplayHideMyPet = true;
            Expect("the own pet, hidden by the option, goes", 0, null, default, Add(Self), Remove());
            status.DisplayHideMyPet = false;
            status.DisplayShowOnlyMyPet = true;
            Expect("another's pet goes with only the own pet shown", 0, null, default, Add(Other), Remove());
            Expect("the own pet goes with only the own pet shown", 1, Away, me.GlobalPosition, Add(Self), Remove());
        }
        finally { status.DisplayHideMyPet = mine; status.DisplayShowOnlyMyPet = only; }
    }

    static ReplayEvent Say(int npc, string voice) => new NpcSoundEvent(0, new NpcSound(npc, voice));

    ReplayEvent Add(int owner)
    {
        var pet = new FieldAddPet(Pet + ++pets, petId, petId, new V3(0, 0, 0), V3.Zero, 1f, owner);
        return new NpcAddedEvent(0, pet.AsNpc()) { Pet = pet };
    }

    /// <summary>An event the layer leaves alone, with the last added pet hidden (AddHideReason(1), as with its owner).</summary>
    ReplayEvent Hide() { hide = Pet + pets; return new NpcSoundEvent(0, new NpcSound(0, "")); }
    int hide;

    ReplayEvent Remove() => new NpcRemovedEvent(0, Pet + pets, false) { Pet = true };

    /// <summary>The events in frames of their own; what the last one plays.</summary>
    void Expect(string what, int sounds, string path, Vector3 at, params ReplayEvent[] events)
    {
        int before = 0;
        for (int i = 0; i < events.Length; i++)
        {
            before = audio.PositionalPlayed;
            layer.Tracker.Events.Enqueue(events[i]);
            layer._Process(0);
            if (hide != 0 && layer.SetNpcHideReason(hide, 1, true)) hide = 0;
        }
        int played = audio.PositionalPlayed - before;
        if (played != sounds) { fails.Add($"{what}: {played} sounds, not {sounds} ({audio.LastEventPath})"); return; }
        if (sounds == 0) return;
        if (!audio.LastEventPath.EndsWith(path, StringComparison.OrdinalIgnoreCase)) fails.Add($"{what}: {audio.LastEventPath}, not {path}");
        if (audio.LastEventAt.DistanceTo(at) > 10f) fails.Add($"{what}: at {audio.LastEventAt}, not {at}");
    }
}
