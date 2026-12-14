#if MS2_TESTHOOKS
using System;
using System.Threading.Tasks;
using Godot;

namespace Ms2Godot.Net;

/// <summary>
/// The live run's own pet steps (MS2_LIVE_COMBAT_STEP): a pet item double clicked in the bag (MyPC::FUN_14152aa90's summon,
/// unsummon and transfer), and a walk with the pet following.
/// </summary>
public partial class LiveSession
{
    internal async Task<bool> PetStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        if (step.StartsWith("petuse:"))      // petuse:<item id>:<summon|unsummon|transfer>: the item given when missing, its slot double clicked
        {
            var a = step[7..].Split(':');
            int id = int.Parse(a[0]);
            string expect = a.Length > 1 ? a[1] : "summon";
            long Uid() { foreach (var e in Items.All) if (e.Id == id) return e.Uid; return 0; }
            if (Uid() == 0) { hud.SubmitChatLine($"/item {id}"); await until(() => Uid() != 0, 60 * 5); await frames(30); }
            long uid = Uid();
            check($"pet item {id} in the bag", uid != 0);
            if (uid == 0) return true;
            hud.OpenInventoryScripted();
            await frames(30);
            long before = Pets.SummonUid;
            int petBefore = Me.PetObjectId;
            string slot = hud.BagSlotScripted(id, Items.TabOf(id));
            GD.Print($"live: pet use {id} uid {uid} ({slot}), summoned {before} pet object {petBefore}: {(hud.BagUseScripted(slot) ? "double clicked" : "no slot")}");
            await frames(30);
            if (hud.ShownBoxScripted() is { Extra: "summonBindPet" } box)     // the bind-on-use pet's box (UseMode 16's summonBindPet), its yes
            {
                GD.Print($"live: pet use {id}: bind box \"{box.Msg}\" shown");
                shot($"pet_bindbox_{id}.png");
                GD.Print($"live: pet use {id}: bind box yes {(hud.BagBoxAnswerScripted(box, 0, box.Extra) ? "answered" : "no box")}");
            }
            bool Done() => expect == "unsummon" ? Pets.SummonUid == 0 && Me.PetObjectId == 0
                : Pets.SummonUid == uid && Me.PetObjectId != 0 && Me.PetObjectId != petBefore && (remote?.HasNpc(Me.PetObjectId) ?? false);
            await until(Done, 60 * 8);
            await frames(90);
            GD.Print($"live: pet use {id} {expect}: summoned {Pets.SummonUid} pet object {Me.PetObjectId} placed {remote?.HasNpc(Me.PetObjectId) ?? false} " +
                     $"menu {(OwnPetMenuInfo() is { } m ? $"attack type {m.AttackType} auto {m.Auto}" : "none")}");
            hud.CloseInventoryScripted();
            await frames(30);
            shot($"pet_{expect}_{id}.png");
            check($"pet item {id}: {expect}", Done());
            return true;
        }
        if (step.StartsWith("petautouse:"))    // petautouse:<row>:<threshold row>[:<item id>]: the auto-use dialog with the row's dropdown set, OK; RequestPet 5 is sent and the options update comes back; with an item id, the item (given when missing) is dropped from its bag slot onto the row first
        {
            var parts = step[11..].Split(':');
            int row = int.Parse(parts[0]), sel = int.Parse(parts[1]);
            int rowItem = parts.Length > 2 ? int.Parse(parts[2]) : 0;
            bool Has() { foreach (var e in Items.All) if (e.Id == rowItem) return true; return false; }
            if (rowItem != 0 && !Has()) { hud.SubmitChatLine($"/item {rowItem} -a 20"); await until(Has, 60 * 5); await frames(30); }
            var before = Pets.Options;
            check("the auto use dialog opens", hud.OpenItemAutoUseScripted());
            await frames(60);
            if (rowItem != 0) check($"item {rowItem} dropped on row {row}", hud.ItemAutoUseDropScripted(row, rowItem, Items.TabOf(rowItem)));
            shot("petautouse_open.png");
            long sentBefore = PetOptionsSent;
            check("OK sends the rows", hud.ApplyItemAutoUseScripted(row, sel));
            await until(() => PetOptionsSent > sentBefore, 60 * 5);
            await frames(60);
            GD.Print($"live: pet auto use row {row} -> {sel}: sent {PetOptionsSent - sentBefore}, options {before.Count} -> {Pets.Options.Count}");
            check("RequestPet 5 was sent once", PetOptionsSent - sentBefore == 1);
            return true;
        }
        if (step.StartsWith("nametagpick:"))   // nametagpick:<symbol>: the name tag symbol picker, the symbol's row, OK; Insignia is sent and the server's own record follows
        {
            ushort sym = ushort.Parse(step[12..]);
            int sentBefore = InsigniaSent;
            check($"the picker holds symbol {sym} and OK sends it", hud.PickNametagSymbolScripted(sym));
            await until(() => InsigniaSent > sentBefore, 60 * 5);
            await until(() => Me.Insignia == sym, 60 * 5);
            await frames(30);
            GD.Print($"live: nametag pick {sym}: sent {InsigniaSent - sentBefore}, own record {Me.Insignia} shown {Me.InsigniaShown}");
            shot($"nametagpick_{sym}.png");
            check($"Insignia {sym} sent once", InsigniaSent - sentBefore >= 1);
            return true;
        }
        if (step.StartsWith("closet:"))        // closet:<save|puton>: the closet opens, its open tab is saved or put on; Wardrobe is sent and the server's tab answer follows
        {
            int sentBefore = WardrobeSent, tabsBefore = ClosetTabs.Count;
            check("the closet opens", hud.ClosetScripted("open"));
            await frames(60);
            shot("closet_open.png");
            hud.ClosetScripted(step[7..]);
            await until(() => WardrobeSent > sentBefore, 60 * 3);
            await frames(60);
            GD.Print($"live: closet {step[7..]}: wardrobe sent {WardrobeSent - sentBefore}, tabs {tabsBefore} -> {ClosetTabs.Count}");
            shot($"closet_{step[7..]}.png");
            return true;
        }
        if (step == "eventbox")                // eventbox: the field's ItemBox event dialog (when the field has one) is up after the join
        {
            await frames(120);
            GD.Print($"live: item event box open {hud.ItemEventBoxOpenScripted}");
            if (hud.ItemEventBoxOpenScripted) shot("eventbox_open.png");
            return true;
        }
        if (step.StartsWith("petoption:"))     // petoption:<boxes>: the item get option dialog in the pet mode with only those boxes on (slash separated: equip, consume, etc, gemstone, meso, merat, token, other, pet; none for no box), OK
        {
            var before = Pets.Loot;
            hud.OpenInventoryScripted();
            await frames(10);
            check("the pet option dialog opens", hud.OpenPetOptionScripted());
            await frames(60);
            shot("petoption_open.png");
            long sentBefore = PetFlagsSent;
            check("OK applies the boxes", hud.ApplyPetOptionScripted(step[10..]));
            await until(() => PetFlagsSent > sentBefore && Pets.Loot is { } l && !Equals(l, before), 60 * 5);
            await frames(30);
            GD.Print($"live: pet option {step[10..]}: sent {PetFlagsSent - sentBefore}, loot {before} -> {Pets.Loot}");
            check("RequestPet 6 was sent once", PetFlagsSent - sentBefore == 1);
            return true;
        }
        if (step == "petesc" || step.StartsWith("petesc:"))   // petesc[:n]: Escape pressed n times (2 by default: a guide
        {                                                       // window the field entry opened closed)
            int presses = step.Length > 7 && int.TryParse(step.AsSpan(7), out int n) ? n : 2;
            for (int k = 0; k < presses; k++)
            {
                Input.ParseInputEvent(new InputEventKey { Keycode = Key.Escape, PhysicalKeycode = Key.Escape, Pressed = true });
                await frames(2);
                Input.ParseInputEvent(new InputEventKey { Keycode = Key.Escape, PhysicalKeycode = Key.Escape, Pressed = false });
                await frames(20);
            }
            return true;
        }
        if (step.StartsWith("petsub:"))     // petsub:<skill|tomb>: the summoned pet's idle sub-state as OnSkillUse (0x10) or OnTombstone (0x11) gives it, its voice and animation over 3 s
        {
            int pet = Me.PetObjectId;
            bool skill = step[7..] == "skill";
            bool given = pet != 0 && (skill ? remote?.PetSkillSub(pet) == true : remote?.PetTombHit(selfObject) == pet);
            GD.Print($"live: pet sub {step[7..]} pet {pet}: {(given ? "given" : "not given")}");
            for (int f = 0; f < 180; f += 15)
            {
                await frames(15);
                if (remote?.PetSubOf(pet) is { } s) GD.Print($"live: pet sub {step[7..]} frame {f + 15}: sub 0x{s.Sub:x} voiced {s.Voiced} anim {s.Anim} skill seq {s.SkillSeq} ({s.SkillSeqs})");
                if (f == 15) shot($"petsub_{step[7..]}.png");
            }
            check($"pet sub {step[7..]} given", given);
            return true;
        }
        if (step.StartsWith("petwalk:"))     // petwalk:<left|right|up|down>:<frames>: the arrow key held, then the pet's move and its distance to the own pc
        {
            var a = step[8..].Split(':');
            var key = a[0] switch { "left" => Key.Left, "right" => Key.Right, "down" => Key.Down, _ => Key.Up };
            int hold = a.Length > 1 ? int.Parse(a[1]) : 120;
            if (player == null || !IsInstanceValid(player)) return true;
            int pet = Me.PetObjectId;
            var start = player.GlobalPosition;
            var petStart = remote?.NpcGodotPosition(pet);
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
            for (int f = 0; f < hold; f++) await frames(1);
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
            await frames(90);
            var end = player.GlobalPosition;
            var petEnd = remote?.NpcGodotPosition(pet);
            float walked = start.DistanceTo(end);
            float petMoved = petStart is { } ps && petEnd is { } pe ? ps.DistanceTo(pe) : -1;
            float gap = petEnd is { } p2 ? p2.DistanceTo(end) : -1;
            GD.Print($"live: pet walk {key} {hold} frames: pc moved {walked:0}, pet {pet} moved {petMoved:0}, gap {gap:0}, input block {Ms2.Ui.InputBlock.Active}");
            shot($"pet_follow_{a[0]}.png");
            check("the pet follows the own pc", walked > 50 && petMoved > 50 && gap >= 0 && gap < 600);
            return true;
        }
        return false;
    }
}
#endif
