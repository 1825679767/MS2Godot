using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/wild_pet_tag.tscn) of the name tag of a wild pet (FieldAddPet without an owner and without a name),
/// built by the live tag layer from the game data's own rows:
/// - the hungry slime (61000002) has a tag with its pet table name behind the taming prefix, another prefix at the maximum point;
/// - a plain npc without a name has none;
/// - the pet's tag is drawn with the monster and npc name options off, a monster's and an npc's are not.
/// - a pet's tag has the friendly colour, alive and dead, an owned one the text colour of its owner's pet item's grade.
/// Run it with --options-file: it sets the name options of the options in use (they are not saved).
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class WildPetTagCheck : Node3D
{
    const int Slime = 61000002, Owner = 9;

    public override async void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var tags = new LiveNameTags(packs);
        AddChild(tags);
        var fails = new System.Collections.Generic.List<string>();
        void Check(bool ok, string what) { if (!ok) fails.Add(what); }
        var tables = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage);
        var row = new NpcTable(packs, GameOptions.StringLanguage).Find(Slime);
        string petName = tables.StringTableText(Ms2.Ui.Items.PetActor.PetNameTable, Slime);
        Check(row is { Nametag: true } && petName.Length > 0, $"the slime's row or name is missing: '{petName}'");

        Node3D AddNpc(NpcRow npc, FieldAddPet pet = null, bool max = false)
        {
            var root = new Node3D(); var visual = new Node3D { Name = "Visual" };
            AddChild(root); root.AddChild(visual);
            tags.AddNpc(root, visual, npc, pet, max);
            return root;
        }
        FieldAddPet Pet(int owner) => new(7, Slime, Slime, System.Numerics.Vector3.Zero, System.Numerics.Vector3.Zero, 1f, owner) { Name = "" };
        string Named(string prefix) => Ms2.Quest.ClientFormat.Format(tables.Common("s_pet_tamingnpc_name"), tables.Common(prefix), petName);

        var wild = AddNpc(row, Pet(0));
        string shown = tags.ShownName(wild), hungry = Named("s_pet_tamingnpc_default_perfix_name"), full = Named("s_pet_tamingnpc_max_perfix_name");
        Check(shown == hungry, $"the wild slime shows '{shown}', want '{hungry}'");
        var tamed = AddNpc(row, Pet(0), max: true);
        Check(tags.ShownName(tamed) == full && full != hungry, $"at the maximum point it shows '{tags.ShownName(tamed)}', want '{full}'");
        var owned = AddNpc(row, Pet(Owner));
        Check(tags.ShownName(owned) == petName, $"an owned one shows '{tags.ShownName(owned)}', want '{petName}'");
        var nameless = AddNpc(new NpcRow { Id = 1, Nametag = true });
        Check(tags.TagNode(nameless) == null, "a plain npc without a name has a tag");

        // the name options off: CPet is tested before CNpc's friendly value picks one of them
        AddChild(new Camera3D { Position = new Vector3(0, 1, 5), Current = true });
        var mob = AddNpc(new NpcRow { Id = 2, Nametag = true, Name = "Mob", Friendly = 0, Class = 1 });
        var npc = AddNpc(new NpcRow { Id = 3, Nametag = true, Name = "Npc", Friendly = 2 });
        Check(row.Friendly == 0, $"the slime's row is no monster row: friendly {row.Friendly}");
        var status = GameOptions.Current?.StatusOption;
        Check(status != null, "no option store");
        async System.Threading.Tasks.Task Frames() { for (int i = 0; i < 3; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        bool Drawn(Node3D root) => tags.TagNode(root)?.Visible == true;
        if (status != null)
        {
            foreach (bool on in new[] { true, false })
            {
                status.DisplayMonsterName = status.DisplayNpcName = on;
                await Frames();
                Check(Drawn(wild) && Drawn(tamed) && Drawn(owned), $"name options {on}: wild {Drawn(wild)}, tamed {Drawn(tamed)}, owned {Drawn(owned)} drawn, want all");
                Check(Drawn(mob) == on && Drawn(npc) == on, $"name options {on}: monster {Drawn(mob)}, npc {Drawn(npc)} drawn");
            }
        }

        // the colour: team 1, so friendly and never the dead or a class colour; an owned pet's by its owner's pet item
        var friendly = tags.ColorOf(npc);
        Check(tags.ColorOf(wild) == friendly && tags.ColorOf(owned) == friendly && tags.ColorOf(mob) != friendly,
            $"colours: wild {tags.ColorOf(wild)}, owned {tags.ColorOf(owned)}, monster {tags.ColorOf(mob)}, npc {friendly}");
        tags.Died(wild); tags.Died(mob);
        Check(tags.ColorOf(wild) == friendly && tags.ColorOf(mob) != friendly, $"dead: wild {tags.ColorOf(wild)}, monster {tags.ColorOf(mob)}");
        int? grade = 4;
        tags.PetItemGrade = id => id == Owner ? grade : null;
        Color Text(int g) { uint c = tables.Items.TextColor(g); return Color.Color8((byte)(c >> 16), (byte)(c >> 8), (byte)c); }
        await Frames();
        Check(tags.ColorOf(owned) == Text(4) && Text(4) != friendly, $"owned, grade 4: {tags.ColorOf(owned)}, want {Text(4)}");
        grade = 1;
        await Frames();
        Check(tags.ColorOf(owned) == Text(1) && Text(1) != Text(4), $"owned, grade 1: {tags.ColorOf(owned)}, want {Text(1)}");
        grade = null;
        await Frames();
        Check(tags.ColorOf(owned) == friendly && tags.ColorOf(wild) == friendly, $"no pet item: owned {tags.ColorOf(owned)}, wild {tags.ColorOf(wild)}");

        GD.Print($"wild pet tag: '{shown}'");
        GD.Print($"wild pet tag: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
