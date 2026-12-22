#if MS2_TESTHOOKS
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Net.Packets;

namespace Ms2Godot.Net;

public partial class LiveSession
{
    /// <summary>The closet's name and shortcut steps and the fitting doll's: closetname:&lt;name&gt;, closetkey:&lt;Godot key&gt;,
    /// closetstate, closetclose, closetuse:&lt;Godot key&gt;, dollopen, dollputon:&lt;item id&gt;, dolltransform:&lt;box|send|any|notice&gt;,
    /// dollclose. False for any other step.</summary>
    async Task<bool> ClosetDollStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        async Task Press(Key key)
        {
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
            await frames(6);
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
            await frames(20);
        }
        string Worn() => string.Join(' ', (Me.Equips ?? System.Array.Empty<EquipItem>()).Select(e => $"{e.Slot}:{e.Id}")) + " | outfit2 " +
                         string.Join(' ', (Me.Outfit2 ?? System.Array.Empty<EquipItem>()).Select(e => $"{e.Slot}:{e.Id}"));

        if (step.StartsWith("closetname:"))        // closetname:<name>: the open tab's rename box, answered with the name
        {
            string name = step[11..];
            int sent = WardrobeSent;
            check($"{step}: the closet opens", hud.ClosetScripted("open"));
            await frames(60);
            hud.ClosetScripted("rename");
            await until(() => hud.ShownBoxScripted() != null, 60 * 3);
            await frames(20);
            shot("closet_rename_box.png");
            check($"{step}: the rename box is answered", hud.MessageBoxClickScripted(0, name));
            await frames(60);
            GD.Print($"live: {step}: sent {WardrobeSent - sent}, tabs {hud.ClosetTabsScripted()}");
            shot("closet_renamed.png");
            check($"{step}: the session's tab has the name", ClosetTabs.All.Any(t => t.Name == name));
            return true;
        }
        if (step.StartsWith("closetkey:"))         // closetkey:<Godot key>: the key input clicked, then the key pressed; a used key's swap box is answered yes
        {
            var key = Enum.Parse<Key>(step[10..]);
            int sent = WardrobeSent;
            check($"{step}: the closet opens", hud.ClosetScripted("open"));
            await frames(60);
            hud.ClosetScripted("inputkey");
            await frames(10);
            await Press(key);
            if (hud.ShownBoxScripted() is { } box)
            {
                GD.Print($"live: {step}: box '{box.Msg}'");
                shot("closet_key_box.png");
                hud.MessageBoxClickScripted(0, null);
                await frames(30);
            }
            GD.Print($"live: {step}: sent {WardrobeSent - sent}, tabs {hud.ClosetTabsScripted()}");
            shot("closet_key.png");
            check($"{step}: a tab has a shortcut", ClosetTabs.All.Any(t => t.KeyId != 0));
            return true;
        }
        if (step.StartsWith("closetstate"))        // closetstate[:<name>]: the closet opened (again) shows the session's tabs; with a name, one of them has it and a shortcut
        {
            GD.Print($"live: {step}: before the window: {hud.ClosetTabsScripted()}");
            check($"{step}: the closet opens", hud.ClosetScripted("open"));
            await frames(90);
            GD.Print($"live: {step}: tabs {hud.ClosetTabsScripted()}");
            shot("closet_state.png");
            if (step.Length > 12) check($"{step}: the named tab has its shortcut", ClosetTabs.All.Any(t => t.Name == step[12..] && t.KeyId != 0));
            return true;
        }
        if (step == "closetclose")
        {
            hud.ClosetCloseScripted();
            await until(() => !hud.ClosetIsOpen, 60 * 3);
            await frames(30);
            check($"{step}: the closet is closed", !hud.ClosetIsOpen);
            return true;
        }
        if (step.StartsWith("closetuse:"))         // closetuse:<Godot key>: the key pressed in the field with the window closed; the tab's put on is sent and answered
        {
            int sent = WardrobeSent;
            string before = Worn();
            check($"{step}: the closet is closed", !hud.ClosetIsOpen);
            shot("closet_use_before.png");
            await Press(Enum.Parse<Key>(step[10..]));
            await until(() => Worn() != before, 60 * 5);
            await frames(60);
            GD.Print($"live: {step}: sent {WardrobeSent - sent}, worn {before} -> {Worn()}");
            shot("closet_use_after.png");
            check($"{step}: one put on sent with the window closed", WardrobeSent - sent == 1 && !hud.ClosetIsOpen);
            check($"{step}: the worn items changed", Worn() != before);
            return true;
        }
        if (step == "dollopen")                    // dollopen: a walk to the nearest doll until the action key polls it, then its window
        {
            await until(() => FittingDolls.Count > 0, 60 * 10);
            check($"{step}: a doll is in the field", FittingDolls.Count > 0);
            if (FittingDolls.Count == 0 || OwnPlayer == null) return true;
            for (int i = 0; i < 600 && PolledFittingDollUid == 0; i++)
            {
                var at = OwnPlayer.GlobalPosition;
                var d = FittingDolls.All.OrderBy(x => new Vector3(x.Position.X, x.Position.Z, -x.Position.Y).DistanceSquaredTo(at)).First();
                hud.DriveTowardScripted(new Vector3(d.Position.X, d.Position.Z, -d.Position.Y), true);
                await frames(1);
            }
            hud.DriveEnd();
            await frames(30);
            check($"{step}: the action key polls the doll", PolledFittingDollUid != 0);
            UseFittingDoll();
            await until(() => hud.FittingDollIsOpen, 60 * 5);
            await frames(90);
            check($"{step}: the window is open", hud.FittingDollIsOpen);
            shot("doll_open.png");
            return true;
        }
        if (step.StartsWith("dollputon:"))         // dollputon:<item id>: the item given, then right clicked in the bag with the doll's window open
        {
            int id = int.Parse(step[10..]);
            if (!Items.All.Any(e => e.Id == id)) { hud.SubmitChatLine($"/item {id}"); await until(() => Items.All.Any(e => e.Id == id), 60 * 5); }
            hud.OpenInventoryScripted();
            await frames(60);
            string slot = hud.BagSlotScripted(id, Items.TabOf(id));
            bool On() => FittingDolls.All.Any(d => d.Worn.Values.Any(e => e.Id == id));
            check($"{step}: the item is in the bag", slot != null);
            if (slot == null) return true;
            check($"{step}: the bag's slot {slot} is right clicked", hud.BagRightClickScripted(slot));
            await until(On, 60 * 5);
            await frames(30);
            shot($"doll_puton_{id}.png");
            check($"{step}: the doll wears it", On());
            return true;
        }
        if (step.StartsWith("dolltransform:"))     // dolltransform:<box|send|any|notice>: the transform button; box: the bind box comes and is answered yes, send: no box and sent at once, any: the box answered when it comes, notice: refused
        {
            string expect = step[14..];
            string DollWorn() => string.Join(" / ", FittingDolls.All.Select(d => string.Join(' ', d.Worn.Values.Select(e => $"{e.Slot}:{e.Id}"))));
            int answers = 0, result = -1;
            void On(FittingDollMessage m) { if (m is FittingDollMessage.Pose p) { answers++; result = p.Result; } }
            FittingDollReceived += On;
            string worn = Worn(), doll = DollWorn();
            check($"{step}: the button is pressed", hud.FittingDollTransformScripted());
            await frames(30);
            var box = hud.ShownBoxScripted();
            GD.Print($"live: {step}: box '{box?.Msg}', answers {answers}");
            shot($"doll_transform_{expect}_pressed.png");
            check($"{step}: the box is as expected", expect switch { "box" => box != null && answers == 0, "send" => box == null || answers > 0, _ => true });
            if (expect is "box" or "any" && answers == 0 && box != null) hud.MessageBoxClickScripted(0, null);
            await until(() => answers > 0, 60 * (expect == "notice" ? 2 : 8));
            await frames(120);
            FittingDollReceived -= On;
            GD.Print($"live: {step}: answers {answers} result 0x{result:x}, worn {worn} -> {Worn()}, doll {doll} -> {DollWorn()}");
            if (hud.ShownBoxScripted() != null) { shot($"doll_transform_{expect}_result.png"); hud.MessageBoxClickScripted(0, null); await frames(30); }
            shot($"doll_transform_{expect}.png");
            check($"{step}: {(expect == "notice" ? "nothing is sent" : "the answer is done")}", expect == "notice" ? answers == 0 : result == 0x17);
            if (expect != "notice") check($"{step}: both sides changed", Worn() != worn && DollWorn() != doll);
            return true;
        }
        if (step == "dollclose")
        {
            hud.FittingDollCloseScripted();
            hud.CloseInventoryScripted();
            await frames(60);
            check($"{step}: the window is closed", !hud.FittingDollIsOpen);
            return true;
        }
        return false;
    }
}
#endif
