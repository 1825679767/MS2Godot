#if MS2_TESTHOOKS
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2Godot.Flow;
using Ms2Godot.World;
using Ms2.Net.Packets;

namespace Ms2Godot.Net;

public partial class LiveSession
{
    /// <summary>The gathering objects the walk's interact step used in the last 32 s, with the time (ms) of the use (a gathering object keeps its state while it cools down for one character).</summary>
    static readonly System.Collections.Generic.Dictionary<Ms2.Ui.LiveInteractObject, long> interactUsedAt = new();

    /// <summary>
    /// MS2_LIVE_COMBAT_STEP with MS2_LIVE_COMBAT_SHOTS=<dir>: one scripted combat run against the live server, with shots and
    /// "live: combat ..." result lines (PASS / FAIL per check). Steps, comma separated, run in the one field entry:
    /// warp:<map>: the GM warp, then the field entry (the tutorial map renders black).
    /// attack: a mob spawned by the GM chat command (MS2_LIVE_COMBAT_MOB, an npc id) beside the player, the attack key pressed
    /// once a second until the mob dies (at most 30 presses); checks: the cast was sent, damage numbers came back, the mob's
    /// exp line (its death) came back.
    /// deathpush: attack, each press followed by a strip of shots, for the throw a killing hit gives the body (NpcLayer prints the
    /// throw and the landing).
    /// death: mobs spawned (MS2_LIVE_COMBAT_MOB, MS2_LIVE_COMBAT_MOBS of them) until the own character dies (at most 90 s);
    /// checks: the dead flag, the tombstone, the revival dialog (or the auto-revive countdown).
    /// revive: after death, the revival dialog's free button (onRevival 1); checks: the dead flag clears.
    /// loot: an item (MS2_LIVE_COMBAT_ITEM) and meso (MS2_LIVE_COMBAT_MESO_ITEM, MS2_LIVE_COMBAT_MESO) dropped at the player by
    /// the GM item command, the pickup key held; checks: the drop appears, the item gain and the meso gain come back, the bag
    /// and the meso count change.
    /// lift (or lift:x y z): a run to the lift at MS2_LIVE_LIFT_AT (its map point, x,y,z) or the given point, then the action key; checks: the lift craft came
    /// back, the carried model, the carry idle, then a few steps of the carry walk.
    /// putdown: the action key in cube mode where the player stands; checks: the craft ended.
    /// mobloot: MS2_LIVE_COMBAT_MOB killed until a kill drops an item (MS2_LIVE_LOOT_KILLS tries), its drops on the ground, a run to
    /// each with the pickup key held; checks: the item drop, the bag and meso gain (mobloot:id names the mob; mobmeso:id is one
    /// kill whose mesos are picked up, with no item check). watchdrops: MS2_LIVE_WATCH_SECONDS of another
    /// player's drops with the pickup key held; checks: none of them is made or picked here.
    /// bufftrace:id prints every own buff add, remove and modify of that effect id (and of the keys its adds used) to the run's
    /// end, with the own list's entry after each; buffkept:id prints that entry now (a buff kept through a job change).
    /// walkto:x y z[/x y z...] runs through map points in turn; jumpto:x y z runs to a point a level up, jumping on the way; faceto:x y z turns the player to a map point; aimcell:x y z
    /// tries the four sides of a target box's cell until the craft's cell is it, with the wheel for a box a level off the ground; scan:x0 y0 x1 y1 cell
    /// logs the ground level under each cell (negative levels as a, b, ...); keys:N presses the action key N times.
    /// place:x y z, sysshop:N[:close], displayimage:[name=]xml and trigger:kind:id:args are in <see cref="HarnessSteps"/> and
    /// LiveSession.HarnessRuns.cs. Every step of this list also runs among the moves of MS2_LIVE_MOVES as "combat:a,b", and
    /// place:, interact:, reactable:, telescope:, sysshop:, displayimage:, trigger: and learningauto: alone (after dungeon: or portal:).
    /// </summary>
    static int cubeEditKey = -1, cubeEditItem;
    static float cubeEditRotation;
    static int ItemAt(Ms2.Ui.CubeCellMap cells, int key) => cells.TryCubeItemAtKey(key, out var it) && it != null ? it.ItemId : 0;
    static long BagSum(LiveSession live) { long n = 0; foreach (var i in live.Items.All) n += i.Amount; return n; }

    /// <summary>The sequence each worn kfm model of the own pc plays (<see cref="EquipApplier.KfmPlaying"/>), one line.</summary>
    static void LogWornKfms(LiveSession live, string when)
    {
        var body = live.OwnPlayer?.Anim?.GetParent();
        var playing = EquipApplier.KfmPlaying(body).Select(k => $"{k.Player.GetParent()?.Name}={k.Playing}").ToList();
        GD.Print($"live: combat worn kfms at {when}: {(playing.Count == 0 ? "none" : string.Join(", ", playing))}");
    }

    /// <summary>A sweep entry's prep, <c>&lt;id&gt;[+&lt;id&gt;...]*&lt;casts&gt;=&lt;effect id&gt;</c>; false for anything else (the
    /// step list splits on ',', so a ',' between the prep ids never reaches here whole). <c>*0</c> casts no prep: the sweep
    /// only waits for an effect the pc gets on its own (a passive's effect that is off while the pc moves).</summary>
    static bool TryParseSweepPrep(string prep, out uint[] preps, out int most, out uint need)
    {
        preps = null; most = 0; need = 0;
        int star = prep.IndexOf('*'), eq = prep.IndexOf('=');
        if (star <= 0 || eq <= star + 1 || eq == prep.Length - 1) return false;
        var ids = prep[..star].Split('+');
        preps = new uint[ids.Length];
        for (int i = 0; i < ids.Length; i++)
            if (!uint.TryParse(ids[i], out preps[i])) return false;
        return int.TryParse(prep[(star + 1)..eq], out most) && most >= 0 && uint.TryParse(prep[(eq + 1)..], out need);
    }

    /// <summary>The action key pressed once through the engine's input (a Space key down, held a few frames so the field's
    /// physics tick reads it, then the key up).</summary>
    static async Task PressActionKey(Func<int, Task> frames)
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = Key.Space, PhysicalKeycode = Key.Space, Pressed = true });
        await frames(6);
        Input.ParseInputEvent(new InputEventKey { Keycode = Key.Space, PhysicalKeycode = Key.Space, Pressed = false });
        await frames(2);
    }

#if MS2_LIVEDRIVE   // not in an Android export (docs/stack-frames.md)
    public static async Task CombatRun(GameFlow flow, Func<int, Task> frames, Func<Func<bool>, int, Task> until, string stepsOverride = null)
    {
        try { await CombatRunSteps(flow, frames, until, stepsOverride); }
        catch (Exception ex) { GD.Print($"live: combat steps ended by {ex.GetType().Name}: {ex}"); throw; }      // a step that throws ended the whole run without a word
    }

    static async Task CombatRunSteps(GameFlow flow, Func<int, Task> frames, Func<Func<bool>, int, Task> until, string stepsOverride)
    {
        string steps = stepsOverride ?? TestHooks.Env(Hook.LIVE_COMBAT_STEP);
        string shots = TestHooks.Env(Hook.LIVE_COMBAT_SHOTS);
        if (string.IsNullOrEmpty(steps) || flow.GetTree().CurrentScene is not Ui.HudScene hud || Instance is not { } live) return;
        if (!string.IsNullOrEmpty(shots)) DirAccess.MakeDirRecursiveAbsolute(shots);
        void LogInteract(string step, Ms2.Ui.LiveInteractObject o)
        {
            if (o == null) return;
            var draws = Field.Active?.Interacts;
            var at = FieldPortals.ToMs2(live.OwnPlayer.GlobalPosition);
            GD.Print($"live: combat {step}: object {o.Name} row {o.RowId} kind {o.Kind} state {o.State} shown state {o.ShownState} " +
                     $"dialog 0x{o.DialogId:x}; drawn {draws?.Drawn(o)?.ToString() ?? "-"}, box {(draws?.Box(o) != null ? "up" : "none")}; " +
                     $"pc at {at}, {Math.Sqrt(Math.Pow(at.X - o.Position.X, 2) + Math.Pow(at.Y - o.Position.Y, 2) + Math.Pow(at.Z - o.Position.Z, 2)):F0} away");
        }

        void Shot(string name)
        {
            if (string.IsNullOrEmpty(shots)) return;
            flow.GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(shots, name)); GD.Print($"live: shot {name} at {Time.GetTicksMsec()}");
        }
        void Check(string what, bool ok) => GD.Print($"live: combat {(ok ? "PASS" : "FAIL")}: {what}");
        // the own mount's loopEffect (Ridee::vfunc_12 / ~Ridee): riding, a row with one keeps it (handle in the field's
        // effects) and a row without keeps none; after the ride off the handle is gone. Returns the riding handle.
        int RideLoopScripted(LiveSession ls, string what, bool riding, int had)
        {
            if (riding)
            {
                var m = ls.OwnPlayer?.Mount;
                string loop = m?.Data.LoopEffect;
                int h = m?.LoopFx.Handle ?? 0;
                Check($"{what}: loopEffect '{loop ?? "-"}' kept as {h}", loop == null ? h == 0 : h != 0 && ls.IsKeptEffect(h));
                return h;
            }
            if (had != 0) Check($"{what}: loopEffect {had} stopped at the ride off", !ls.IsKeptEffect(had));
            return 0;
        }
        void Shows(string what)     // the frame is not one colour: nothing full screen is left over the field
        {
            var img = flow.GetViewport().GetTexture().GetImage();
            float lo = 1, hi = 0;
            for (int y = 0; y < img.GetHeight(); y += 24)
                for (int x = 0; x < img.GetWidth(); x += 24) { float l = img.GetPixel(x, y).Luminance; lo = Mathf.Min(lo, l); hi = Mathf.Max(hi, l); }
            Check($"{what}: the frame is not one colour (luminance {lo:0.00} to {hi:0.00})", hi - lo > 0.05f);
        }
        string Env(string k, string d) => TestHooks.Env(k) is { Length: > 0 } v ? v : d;
        // MS2_LIVE_BUFF_SHOTS=N: the first N buff keep effects (RemoteLayer.BuffEffectPlayed, on any owner) shot that many frames
        // after they are kept (MS2_LIVE_BUFF_SHOT_FRAMES, "2" by default, "a/b/..." for more), during whatever step waits frames then
        if (int.TryParse(Env(Hook.LIVE_BUFF_SHOTS, "0"), out int buffShots) && buffShots > 0)
        {
            var at = Env(Hook.LIVE_BUFF_SHOT_FRAMES, "2").Split('/').Select(int.Parse).ToArray();
            int since = -1, taken = 0;
            string name = null;
            RemoteLayer.BuffEffectPlayed += (fx, owner, h) =>
            {
                if (h <= 0 || since >= 0 || taken >= buffShots) return;
                since = 0; name = $"buff{++taken}_{owner}_{System.IO.Path.GetFileNameWithoutExtension(fx)}";
            };
            var inner = frames;
            frames = async count =>
            {
                for (int i = 0; i < count; i++)
                {
                    await inner(1);
                    if (since < 0) continue;
                    since++;
                    if (at.Contains(since)) Shot($"{name}_f{since}.png");
                    if (since >= at.Max()) since = -1;
                }
            };
        }
        // MS2_LIVE_EQUIP_DIRECT=1: when the bag refuses (the tutorial guide keeps it shut and holds the put on), the equip request
        // goes out as the bag would send it, right hand first and the second copy to the left; for a start that has the weapon
        // worn already, as a created character of another server's data
        bool EquipDirect(int itemId, bool another)
        {
            if (Env(Hook.LIVE_EQUIP_DIRECT, "0") != "1" || live.Inventory?.RequestEquip is not { } send) return false;
            var worn = live.Me.Equips;
            foreach (var e in live.Items.All)
            {
                if (e.Id != itemId || worn?.Any(w => w.Uid == e.Uid) == true) continue;
                bool shield = itemId / 100000 == 141;      // a shield goes to the left hand as the bag puts it
                // the layer as the bag's put on sends it: 1 for a skin item (FUN_1414056b0 without feature 0x8e, or with action 0x4940d held)
                send(e.Uid, (byte)(another || shield ? Ms2.Net.Packets.EquipSlot.LH : Ms2.Net.Packets.EquipSlot.RH), (byte)(ItemDataOf(itemId) is { HasSkinType: true } ? 1 : 0));
                return true;
            }
            return false;
        }
        // The attack steps' weapon: a character that wears none (a level outside the auto-equip's 5-49, a created character of another
        // server's data) hits for 1, so the kill takes a score of presses. MS2_LIVE_COMBAT_WEAPON when set, else the first weapon of
        // the job's start items (table/job.xml, both data shapes); one that is worn already is left alone. Worn = an item in the RH
        // slot: every job's weapon goes there (RH and two-handed BH, a dual-wield OH fills RH first; TCreateCharInfo::FUN_14107b720,
        // CEquipment::FUN_1411e6140), whatever its item class, so the client's other weapon classes (itemdata.cpp:860/893) count too.
        // The start pick: each job's start weapon is of class 13 (one-handed) or 15 (two-handed) on both data sets.
        bool IsWeaponId(int id) => id / 1000000 is 13 or 15;
        // The pet window steps (petui:<step>): give:<item id> (the GM item command, until the bag holds it); use:<item id> (the bag's
        // double click, a shown box answered yes; logs the summoned pet and the pet item windows); window (the pet window's toggle,
        // until open; its pet, name and skill rows); rename:<name> (the rename's yes, until the window's name is it); other (RequestPet
        // 0x10 for the own summoned pet, until the other pet window opens); close (both pet windows); unsummon (the summoned pet
        // away); train:<pet item id> and extract:<pet item id> (that bag pet dropped on the open training or extraction window,
        // then its confirm, until the window closes or completes); tip:bag:<pet item id>, tip:pet and tip:other (the mouse over the pet's
        // slot in the open bag, own pet window or other player's pet window, until its tooltip shows; a shot).
        async Task RunPetUiStep(string s)
        {
            var parts = s.Split(':', 2);
            string arg = parts.Length > 1 ? parts[1] : "";
            long BagUid(int id) => live.Items.All.FirstOrDefault(e => e.Id == id)?.Uid ?? 0;
            switch (parts[0])
            {
                case "give":
                {
                    int id = int.Parse(arg);
                    int had = live.Items.All.Count(e => e.Id == id);
                    GD.Print($"live: petui give {id}: {(hud.SubmitChatLine($"/item {id}") ? "sent" : "no chat window")}");
                    await until(() => live.Items.All.Count(e => e.Id == id) > had, 60 * 10); await frames(30);
                    Check($"petui: item {id} is in the bag", live.Items.All.Count(e => e.Id == id) > had);
                    break;
                }
                case "use":
                {
                    int id = int.Parse(arg);
                    long uid = -1;
                    for (int i = 0; i < 20 && uid < 0; i++) { uid = hud.UseItemScripted(id); if (uid < 0) await frames(15); }
                    GD.Print($"live: petui use {id}: uid {uid} ({hud.UseItemWhy})");
                    await frames(45);
                    if (hud.ShownBoxScripted() is { } box)
                        GD.Print($"live: petui use box \"{box.Msg}\" yes: {(hud.BagBoxAnswerScripted(box, 0, box.Extra) ? "answered" : "no box")}");
                    await frames(120);
                    GD.Print($"live: petui after use: summoned {live.SummonedPetUid} training {hud.PetTrainingScripted()?.ToString() ?? "closed"} "
                        + $"extraction {hud.PetExtractionScripted()?.ToString() ?? "closed"} box {hud.PetBoxScripted()?.ToString() ?? "closed"}");
                    Check($"petui: item {id} was used", uid > 0);
                    Shot($"petui_use_{id}.png");
                    break;
                }
                case "window":
                    if (hud.PetSystemScripted() == null) hud.PetSystemToggleScripted();
                    await until(() => hud.PetSystemScripted() is { Name: not null }, 60 * 10); await frames(90);
                    GD.Print($"live: petui window: {hud.PetSystemScripted()?.ToString() ?? "closed"} (summoned {live.SummonedPetUid})");
                    Check("petui: the pet window shows the summoned pet", hud.PetSystemScripted() is { } w && w.Pet == live.SummonedPetUid && w.Pet != 0);
                    Shot("petui_window.png");
                    break;
                case "rename":
                    GD.Print($"live: petui rename {arg}: {(hud.PetSystemRenameScripted(arg) ? "sent" : "not sent")}");
                    await until(() => hud.PetSystemScripted() is { } r && r.Name == arg, 60 * 10); await frames(60);
                    GD.Print($"live: petui after rename: {hud.PetSystemScripted()?.ToString() ?? "closed"}");
                    Check($"petui: the window's name is {arg}", hud.PetSystemScripted() is { } n && n.Name == arg);
                    Shot("petui_rename.png");
                    break;
                case "other":
                    GD.Print($"live: petui other: owner {live.CharacterId} pet {live.SummonedPetUid}: {(hud.OtherPetRequestScripted(live.CharacterId, live.SummonedPetUid) ? "sent" : "no session")}");
                    await until(() => hud.OtherPetScripted() != null, 60 * 10); await frames(90);
                    GD.Print($"live: petui other window: {hud.OtherPetScripted()?.ToString() ?? "closed"}");
                    Check("petui: the other pet window opened with the pet", hud.OtherPetScripted() is { Item: > 0 });
                    Shot("petui_other.png");
                    break;
                case "close":
                    if (hud.PetSystemScripted() != null) hud.PetSystemToggleScripted();
                    hud.CloseOtherPetScripted();
                    await frames(90);
                    Check("petui: the pet windows closed", hud.PetSystemScripted() == null && hud.OtherPetScripted() == null);
                    break;
                case "unsummon":
                {
                    long uid = live.SummonedPetUid;
                    live.UnsummonPet(uid);
                    await until(() => live.SummonedPetUid == 0, 60 * 10); await frames(60);
                    Check($"petui: pet {uid} unsummoned", uid != 0 && live.SummonedPetUid == 0);
                    break;
                }
                case "train":
                {
                    long uid = BagUid(int.Parse(arg));
                    long exp0 = live.Items.Get(uid)?.PetExp ?? 0;
                    Check($"petui: pet {uid} on the training slot", hud.PetTrainingDropScripted(uid));
                    await frames(30);
                    GD.Print($"live: petui training: {hud.PetTrainingScripted()?.ToString() ?? "closed"} confirm {hud.PetTrainingConfirmScripted()}");
                    await frames(30);
                    if (hud.ShownBoxScripted() is { } box)
                        GD.Print($"live: petui training box \"{box.Msg}\" yes: {(hud.BagBoxAnswerScripted(box, 0, box.Extra) ? "answered" : "no box")}");
                    await until(() => hud.PetTrainingScripted() is not { Done: false }, 60 * 10); await frames(60);
                    long exp1 = live.Items.Get(uid)?.PetExp ?? 0;
                    GD.Print($"live: petui after training: {hud.PetTrainingScripted()?.ToString() ?? "closed"} pet exp {exp0} -> {exp1}");
                    Check("petui: the training completed", hud.PetTrainingScripted() is null or { Done: true });
                    Shot("petui_trained.png");
                    hud.PetTrainingCloseScripted();
                    break;
                }
                case "extract":
                {
                    long uid = BagUid(int.Parse(arg));
                    Check($"petui: pet {uid} on the extraction slot", hud.PetExtractionDropScripted(uid));
                    await frames(30);
                    var st = hud.PetExtractionScripted();
                    GD.Print($"live: petui extraction: {st?.ToString() ?? "closed"} confirm {hud.PetExtractionConfirmScripted()}");
                    Shot("petui_extract_set.png");
                    int badge = st?.Badge ?? 0, had = live.Items.All.Count(e => e.Id == badge);
                    await until(() => hud.PetExtractionScripted() == null, 60 * 10); await frames(60);
                    GD.Print($"live: petui after extraction: {hud.PetExtractionScripted()?.ToString() ?? "closed"} badges {had} -> {live.Items.All.Count(e => e.Id == badge)}");
                    Check("petui: the extraction answered (the window closed, a badge more)", hud.PetExtractionScripted() == null && live.Items.All.Count(e => e.Id == badge) > had);
                    Shot("petui_extracted.png");
                    break;
                }
                case "tip":      // tip:bag:<pet item id> | tip:pet | tip:other: the mouse over that pet's slot, until a tooltip shows (a shot)
                {
                    var tw = arg.Split(':');
                    string slot = tw[0] switch
                    {
                        "bag" => hud.BagSlotScripted(int.Parse(tw[1]), live.Items.TabOf(int.Parse(tw[1]))),
                        "pet" => hud.PetSystemScripted() != null ? hud.PetWindowSlotScripted(false) : null,
                        "other" => hud.OtherPetScripted() != null ? hud.PetWindowSlotScripted(true) : null,
                        _ => null
                    };
                    await frames(30);
                    Vector2? at = slot == null ? null : hud.SlotScreenPointScripted(tw[0], slot);
                    Check($"petui: tip {arg}: the slot {slot} has a screen point", at != null);
                    if (at is not { } pt) break;
                    Input.WarpMouse(new Vector2(20, 20)); await frames(10);
                    Input.WarpMouse(pt);
                    Input.ParseInputEvent(new InputEventMouseMotion { Position = pt, GlobalPosition = pt });
                    await until(() => Ms2Godot.Ui.HudScene.OpenTooltipsScripted() > 0, 60 * 5); await frames(40);
                    GD.Print($"live: petui tip {arg}: slot {slot} at {pt}, tooltips open {Ms2Godot.Ui.HudScene.OpenTooltipsScripted()}");
                    Check($"petui: tip {arg}: the slot's tooltip shows", Ms2Godot.Ui.HudScene.OpenTooltipsScripted() > 0);
                    Shot($"petui_tip_{tw[0]}.png");
                    Input.WarpMouse(new Vector2(20, 20)); await frames(30);
                    break;
                }
                case "collecttip":      // collecttip:<pet item id>: the collect tab, the tooltip of that pet's card pinned (a shot)
                {
                    int itemId = int.Parse(arg);
                    uint petId = ItemDataOf(itemId) is { IsPetItem: true } d ? (uint)d.PetId : 0;
                    if (hud.PetSystemScripted() == null) hud.PetSystemToggleScripted();
                    await until(() => hud.PetSystemScripted() is { Name: not null }, 60 * 10); await frames(60);
                    string r = hud.PinPetCollectTipScripted(petId);
                    await frames(60);
                    GD.Print($"live: petui collecttip {itemId} (pet {petId}): {r}");
                    Check($"petui: collecttip {itemId}: the card's tooltip shows", Ms2Godot.Ui.HudScene.OpenTooltipsScripted() > 0);
                    Shot("petui_collecttip.png");
                    break;
                }
                default: GD.Print($"live: petui: unknown step {s}"); break;
            }
        }
        async Task EquipWeaponItem(int weapon)
        {
            GD.Print($"live: combat weapon item: {(hud.SubmitChatLine($"/item {weapon}") ? "sent" : "no chat window")}");
            bool worn() => live.Me.Equips?.Any(e => e.Id == weapon) == true;
            await until(() => worn() || live.Items.All.Any(e => e.Id == weapon), 60 * 10); await frames(60);
            if (worn()) GD.Print("live: combat equip: the weapon was worn already (put on when it was given)");     // the server can wear a given item at once
            else
            {
                Check("the weapon is in the bag", live.Items.All.Any(e => e.Id == weapon));
                GD.Print($"live: combat equip: {(hud.EquipScripted(weapon) || EquipDirect(weapon, false) ? "sent" : "not sent")}");
                await frames(30);
                if (hud.ShownBoxScripted() is { Extra: Ms2.Ui.Hud.InventoryController.BindOnEquipBox } bind)      // a bind-on-equip item asks first (inventory.cpp:1245)
                    GD.Print($"live: combat equip bind box \"{bind.Msg}\" yes: {(hud.BagBoxAnswerScripted(bind, 0, bind.Extra) ? "answered" : "no box")}");
            }
            await until(worn, 60 * 10); await frames(60);
            Check("the weapon is worn", worn());
            Shot("equipped.png");
        }
        async Task EnsureCombatWeapon()
        {
            if (live.Me.Equips?.Any(e => e.Slot == Ms2.Net.Packets.EquipSlot.RH) == true) return;
            int weapon = int.Parse(Env(Hook.LIVE_COMBAT_WEAPON, "0"));
            if (weapon <= 0) weapon = Ms2.Ui.Items.WeaponStance.StartItemIds(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), live.Me.User?.JobCode ?? 0).FirstOrDefault(IsWeaponId);
            if (weapon <= 0) { GD.Print($"live: combat: no weapon worn and none known for job {live.Me.User?.JobCode}; the hits are bare-handed"); return; }
            GD.Print($"live: combat: no weapon worn, equipping {weapon}");
            await EquipWeaponItem(weapon);
        }
        int aimMobs = 0, aimKills = 0, numbers = 0, kills = 0, npcs = 0, storeItem = int.Parse(Env(Hook.LIVE_STORE_ITEM, "0").Split(';')[0]);
        long mesoDelta = 0, lockUid = 0;
        int lockId = 0;
        var hitCount = new System.Collections.Generic.Dictionary<FieldNpcs.Placed, int>();
        Action<Ms2.Ui.Hud.DamageNumber, FieldNpcs.Placed, Ui.DamageTarget> onDamageNumbered = (n, npc, pc) => { if (npc != null) { numbers++; hitCount[npc] = hitCount.GetValueOrDefault(npc) + 1; } };
        live.DamageNumbered += onDamageNumbered;
        var expShownIds = new System.Collections.Generic.HashSet<int>();     // object ids whose exp gain showed over them
        Action<FieldNpcs.Placed, long> onNpcExpShown = (npc, exp) => { kills++; if (npc != null) expShownIds.Add(npc.ObjectId); };
        live.NpcExpShown += onNpcExpShown;
        // an ExpUp without an npc id (the Maple2 server sends none for a kill) shows over the own PC (scenestategame.cpp:4145-4152): the
        // gain comes as ExpGained, never as NpcExpShown. The attack step counts one as its kill's exp line only while its spawned mob
        // (killTarget) has a damage number on it, and never a quest exp type (0xc1f-0xc22, scenestategame.cpp:4153-4158)
        int ownKillExps = 0;
        FieldNpcs.Placed killTarget = null;
        Action<long, int> onExpGained = (gain, type) =>
        {
            if (killTarget != null && hitCount.GetValueOrDefault(killTarget) > 0 && type is not (>= 0xc1f and <= 0xc22)) ownKillExps++;
        };
        live.ExpGained += onExpGained;
        FieldNpcs.Placed lastNpc = null;
        FieldNpcs.Placed clickNpc = null;         // mclick:hold and mclick:npc's npc
        FieldNpcs.Placed talkAgainNpc = null;     // talkagain's npc, mclick:npc's
        var serverNpcs = new System.Collections.Generic.List<FieldNpcs.Placed>();
        var goneNpcs = new System.Collections.Generic.HashSet<int>();     // object ids removed by the server or counted dead by the kill step
        // object ids are per field (the next field hands out the last one's ids again): an add is a new npc, alive whatever died under its id before
        Action<FieldNpcs.Placed> onNpcAdded = npc => { npcs++; lastNpc = npc; serverNpcs.Add(npc); goneNpcs.Remove(npc.ObjectId); };
        live.NpcAdded += onNpcAdded;
        Action<int> onNpcRemoved = id => goneNpcs.Add(id);
        live.NpcRemoved += onNpcRemoved;
        int questProgress = 0;
        Action<int> onQuestProgress = id => questProgress++;
        Action<long, int> onMesoChanged = (delta, kind) => mesoDelta += delta;
        try      // the steps below keep their indent: the run's own handlers come off again when it ends, however it ends
        {
        live.Quests.ProgressUpdated += onQuestProgress;
        // what holds the own player's move (Player.Step's gates), for a log line
        static string MoveHolds(Player p) => p == null ? "no player" :
            $"state {p.State}, script driven {p.ScriptDriven}, server state hold {p.ServerStateHold?.Invoke() == true}, dead hold {p.DeathHoldsMove}, " +
            $"guide hold {Movement.MoveInput.GuideHoldsMove()}, input block {Ms2.Ui.InputBlock.Active}, move cover {Ms2.Ui.FieldMoveCover.Up}, taxi hook set {p.TaxiHold != null}";
        // the field's server npcs: the ones added while this run listened plus the ones the field already had (a field entered by an earlier move run raised NpcAdded before this run subscribed)
        System.Collections.Generic.IEnumerable<FieldNpcs.Placed> FieldServerNpcs() => serverNpcs.Concat(live.LiveNpcs).Distinct();
        // an npc the hit pick offers (an attackable one: not a talk npc or a rescue object)
        var hitIds = new System.Collections.Generic.HashSet<int>(); ulong hitIdsAt = ulong.MaxValue;
        // the object ids of the npcs the hit pick sees (attackable ones), read once per frame: a per-npc read made the target pick quadratic and stalled the step in a field with many npcs
        bool HitNpc(int objectId)
        {
            ulong now = Engine.GetProcessFrames();
            if (hitIdsAt != now) { var hc = new System.Collections.Generic.List<Ms2.Ui.Skills.HitCandidate>(); live.HitCandidates(hc); hitIds.Clear(); foreach (var h in hc) if (h.Kind == Ms2.Ui.Skills.HitKind.Npc) hitIds.Add(h.Id); hitIdsAt = now; }
            return hitIds.Contains(objectId);
        }
        bool Alive(FieldNpcs.Placed n) => n?.Root != null && GodotObject.IsInstanceValid(n.Root) && !goneNpcs.Contains(n.ObjectId);
        if (!live.combatQuestLogged) live.Quests.Changed += id => { var q = live.Quests.Get(id); GD.Print($"live: combat quest {id} state {q?.State} progress [{string.Join(" ", q?.Progress ?? System.Array.Empty<long>())}]"); };
        live.combatQuestLogged = true;     // the quest log line once, though the moves run the combat steps more than once
        live.MesoChanged += onMesoChanged;
        if (stepsOverride == null) await frames(240);     // the settle after the field entry; the moves' own combat steps come after a move that waited
        int camShots = 0, partySteps = 0;
        var walkAnchor = default(Ms2.Formats.Model.Vec3);
        string[] armedHover = null;     // a slothover step whose slot was not on screen yet: done on the next talk page that shows it
        async Task<bool> HoverSlot(string[] a)
        {
            if (hud.SlotPointScripted(a[1]) is not Vector2 at) return false;
            hud.SendMouseScripted(at - new Vector2(30, 0), null, false); await frames(4);
            hud.SendMouseScripted(at, null, false); await frames(90);
            GD.Print($"live: combat slothover {a[1]} at {at}: {hud.SlotTooltipScripted(a[1])}");
            Shot((a.Length > 2 ? a[2] : "slothover") + ".png");
            hud.SendMouseScripted(at - new Vector2(0, 200), null, false); await frames(4);
            return true;
        }
        foreach (var stepListed in steps.Split(','))
        {
            // @<map id> <step>: the step only while the pc is in that map (a dungeon chain whose next room the server picks at random)
            var step = stepListed;
            if (stepListed.StartsWith('@') && stepListed.IndexOf(' ') is > 1 and var mapEnd)
            {
                if (live.CurrentEntry?.MapId.ToString() != stepListed[1..mapEnd]) { GD.Print($"live: combat step {stepListed}: skipped in map {live.CurrentEntry?.MapId}"); continue; }
                step = stepListed[(mapEnd + 1)..];
            }
            GD.Print($"live: combat step {step}");
            StallRecorder.Step = step;     // labels the stall recorder's rows (StallRecorder.cs), when it runs
            if (await live.PartyWatchStep(step, hud, frames, until, shots, ++partySteps)) continue;     // party up and watch another player (LiveSession.PartyWatch.cs)
            if (await live.CommunityStep(step, hud, frames, until, Shot, Check)) continue;     // the friend and community steps (LiveSession.CommunityRuns.cs)
            if (await live.GameEventStep(step, hud, frames, until, Shot, Check)) continue;     // the raw game event steps (LiveSession.GameEventRuns.cs)
            if (await live.SocialStep(step, hud, frames, until, Shot, Check)) continue;     // the party, club, mail and mentoring steps (LiveSession.SocialRuns.cs)
            if (await live.PvpStep(step, hud, frames, until, Shot, Check)) continue;     // the field PvP steps (LiveSession.PvpRuns.cs)
            if (await live.MinigamesStep(step, hud, frames, until, Shot, Check)) continue;     // the minigame steps (LiveSession.MinigamesRuns.cs)
            if (await live.PetStep(step, hud, frames, until, Shot, Check)) continue;     // the own pet steps (LiveSession.PetRuns.cs)
            if (await live.SocialSessionStep(step, hud, frames, until, Shot, Check)) continue;     // the social windows with two clients (LiveSession.SocialSessionRuns.cs)
            if (await live.ClosetDollStep(step, hud, frames, until, Shot, Check)) continue;     // the closet's name and key, the fitting doll (LiveSession.ClosetDollRuns.cs)
            if (await live.BirthdayStep(step, hud, frames, until, Shot, Check)) continue;     // the birthday card and wedding billboard steps (LiveSession.BirthdayRuns.cs)
            if (await live.TalkUiStep(step, hud, frames, until, Shot, Check)) continue;     // an npc's talk ui (LiveSession.TalkUiRuns.cs)
            if (await live.ScoreStep(step, hud, frames, until, Shot, Check)) continue;     // a played score's checks (LiveSession.ScoreRuns.cs)
            if (await live.CharacterStep(step, hud, frames, until, Shot, Check)) continue;    // the title step (LiveSession.CharacterRuns.cs)
            if (await live.LinkMagicStep(step, hud, frames, until, Shot, Check)) continue;    // the injected link magics (LiveSession.LinkMagicRuns.cs)
            if (await live.HomeCameraStep(step, hud, frames, until, Shot, Check)) continue;     // the home camera steps (LiveSession.HomeCameraRuns.cs)
            if (await live.TalkWalkStep(step, frames, until, Shot, Check)) continue;     // a talk with a walking npc (LiveSession.TalkWalk.cs)
            if (await live.TalkFarStep(step, frames, until, Shot, Check)) continue;     // a talk the pc walks far from (LiveSession.TalkFar.cs)
            if (await live.TalkKeysStep(step, frames, until, Shot, Check)) continue;     // a talk's number and hold keys (LiveSession.TalkKeys.cs)
            if (await live.MouseKeyStep(step, frames, until, Shot, Check)) continue;     // a mouse button bound as a key (LiveSession.MouseKeyLive.cs)
            if (await live.BeautyShopStep(step, frames, until, Shot, Check)) continue;     // the beauty shop after a talk (LiveSession.BeautyLive.cs)
            if (await live.PartDragStep(step, frames, until, Shot, Check)) continue;     // the drags of a worn part (LiveSession.PartDragLive.cs)
            if (await live.TalkDialogStep(step, hud, frames, until, Shot, Check)) continue;     // a talk's dialog closed by the talk's end (LiveSession.TalkDialog.cs)
            if (await live.LeftoverStep(step, hud, frames, until, Shot, Check)) continue;     // the small UI leftover steps (LiveSession.LeftoverRuns.cs)
            if (await live.HomeInfoStep(step, hud, frames, until, Shot, Check)) continue;     // the home info steps (LiveSession.HomeInfoRuns.cs)
            if (await live.LinkStep(step, hud, frames, until, Shot, Check)) continue;     // the text link clicks (LiveSession.LinkRuns.cs)
            if (await live.MeratPackStep(step, hud, frames, until, Shot, Check)) continue;     // a pack of a merat product (LiveSession.MeratPackRuns.cs)
            if (await live.WebBrowserStep(step, hud, frames, until, Shot, Check)) continue;     // the web browser windows (LiveSession.WebBrowserRuns.cs)
            if (await live.HarnessStep(step, hud, frames, until, Shot, Check)) continue;     // place, sysshop, displayimage, trigger (LiveSession.HarnessRuns.cs)
            if (await live.HousingStep(step, hud, frames, until, Shot, Check)) continue;     // the housing checks (LiveSession.HousingRuns.cs)
            if (await live.UgcDesignStep(step, hud, frames, until, Shot, Check)) continue;     // the item design make (LiveSession.UgcDesignRuns.cs)
            if (await live.MeratTipStep(step, hud, frames, until, Shot, Check)) continue;     // the merat market's tooltips and icons (LiveSession.MeratRuns.cs)
            if (await live.DungeonSweepStep(step, hud, frames, until, Shot, Check, () => FieldServerNpcs().Where(x => HitNpc(x.ObjectId) && Alive(x)).Select(x => x.ObjectId))) continue;     // the dungeon room sweep and the search dialog match (LiveSession.DungeonSweep.cs)
            if (await live.DungeonMatchStep(step, hud, frames, until, Shot, Check)) continue;
            if (step.StartsWith("warp:"))
            {
                int entered = 0; void Entered(int map, long ms) => entered++;
                live.FieldEntered += Entered;
                GD.Print($"live: combat {step}: {(hud.SubmitChatLine("/warp " + step[5..]) ? "sent" : "no chat window")}");
                await until(() => entered > 0, 60 * 90); await frames(240);
                live.FieldEntered -= Entered;
                if (flow.GetTree().CurrentScene is Ui.HudScene next) hud = next;      // a warp that changes the game server builds a new hud
                Check($"the field entry after the warp (map {live.CurrentEntry?.MapId})", entered > 0);
                continue;
            }
            if (step.StartsWith("warpmovie:"))      // warpmovie:<map>: a warp whose field enter plays the map's transition movie, caught while it plays (the skipmovie step after it)
            {
                int entered = 0; void Entered(int map, long ms) => entered++;
                live.FieldEntered += Entered;
                GD.Print($"live: combat {step}: {(hud.SubmitChatLine("/warp " + step[10..]) ? "sent" : "no chat window")}");
                await until(() => entered > 0 && live.Movie.IsPlaying, 60 * 90);
                live.FieldEntered -= Entered;
                GD.Print($"live: combat {step}: field {live.CurrentEntry?.MapId}, movie {live.Movie.Path} id {live.Movie.CutSceneId}, exit button {live.Movie.ExitShown}");
                Check($"the field enter plays the transition movie (map {live.CurrentEntry?.MapId})", entered > 0 && live.Movie.IsPlaying);
                await frames(2);      // the transition movies run a few seconds: the shot and the skip come at once
                Shot($"warpmovie_{step[10..]}.png");
                continue;
            }
            if (step == "anchor")      // the own pc's map point now, for walkfrom (a field whose entry point is picked at random)
            {
                walkAnchor = FieldPortals.ToMs2(live.OwnPlayer.GlobalPosition);
                GD.Print($"live: combat anchor at {walkAnchor}");
                continue;
            }
            if (step.StartsWith("walkfrom:"))      // walkfrom:<d>[:x y]: a run to the point d from the anchor toward the map point x y (default 0 0), at the anchor's height
            {
                var a = step.Split(':');
                var toward = a.Length > 2 ? a[2].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(float.Parse).ToArray() : new float[] { 0, 0 };
                double ax = walkAnchor.X, ay = walkAnchor.Y, d = float.Parse(a[1]);
                double len = Math.Max(1e-3, Math.Sqrt((toward[0] - ax) * (toward[0] - ax) + (toward[1] - ay) * (toward[1] - ay)));
                float tx = (float)(ax + (toward[0] - ax) / len * d), ty = (float)(ay + (toward[1] - ay) / len * d);
                var at = new Vector3(tx, (float)walkAnchor.Z, -ty);
                float dist = hud.DriveTowardScripted(at, false);
                int n = 0;
                for (; n < 60 * 25 && dist > 40; n++) { dist = hud.DriveTowardScripted(at, false); await frames(1); }
                hud.DriveEnd();
                GD.Print($"live: combat {step}: distance {dist:F0} after {n} frames, at {FieldPortals.ToMs2(live.OwnPlayer.GlobalPosition)}");
                await frames(60);
                continue;
            }
            if (step.StartsWith("walkto:"))      // walkto:x y z[/x y z...]: a run through the map points in turn, to within 40 of each
            {
                // a run into a portal leaves the field: the pc is gone until the next field's; the walk ends there and the steps go on in it
                bool Gone() => !GodotObject.IsInstanceValid(live.player);
                foreach (string point in step[7..].Split('/'))
                {
                    var c = point.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    var at = new Vector3(float.Parse(c[0]), float.Parse(c[2]), -float.Parse(c[1]));
                    int entered = 0; void Entered(int map, long ms) => entered++;
                    live.FieldEntered += Entered;
                    try
                    {
                        float dist = hud.DriveTowardScripted(at, false);
                        int n = 0;
                        for (; n < 60 * 25 && dist > 40 && entered == 0 && !Gone(); n++)
                        {
                            dist = hud.DriveTowardScripted(at, false); await frames(1);
                            if (n % 120 == 119 && !Gone()) GD.Print($"live: combat walkto {point}: distance {dist:F0}, at {FieldPortals.ToMs2(live.OwnPlayer.GlobalPosition)}, {MoveHolds(live.player)}");
                        }
                        hud.DriveEnd();
                        if (entered > 0 || Gone())
                        {
                            await until(() => entered > 0 && !Gone(), 60 * 90); await frames(240);
                            if (flow.GetTree().CurrentScene is Ui.HudScene next) hud = next;
                            GD.Print($"live: combat walkto {point}: the run left the field after {n} frames, now map {live.CurrentEntry?.MapId}" +
                                     (Gone() ? ", no pc" : $" at {FieldPortals.ToMs2(live.OwnPlayer.GlobalPosition)}"));
                            break;
                        }
                        GD.Print($"live: combat walkto {point}: distance {dist:F0} after {n} frames, at {FieldPortals.ToMs2(live.OwnPlayer.GlobalPosition)}");
                    }
                    finally { live.FieldEntered -= Entered; }
                }
                await frames(60);
                continue;
            }
            if (step.StartsWith("jumpto:"))      // jumpto:x y z: a run to a map point a level up, the jump key pressed every 0.75 s on the way
            {
                var c = step[7..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var at = new Vector3(float.Parse(c[0]), float.Parse(c[2]), -float.Parse(c[1]));
                float dist = hud.DriveTowardScripted(at, false), up = at.Y - live.OwnPlayer.GlobalPosition.Y;
                int n = 0;
                for (; n < 60 * 25 && (dist > 40 || Math.Abs(up) > 60); n++)
                {
                    dist = hud.DriveTowardScripted(at, false);
                    live.OwnPlayer.JumpHeld = n % 45 < 6;
                    await frames(1);
                    up = at.Y - live.OwnPlayer.GlobalPosition.Y;
                }
                live.OwnPlayer.JumpHeld = false;
                hud.DriveEnd();
                GD.Print($"live: combat jumpto {step[7..]}: distance {dist:F0}, height left {up:F0} after {n} frames, at {FieldPortals.ToMs2(live.OwnPlayer.GlobalPosition)}");
                await frames(60);
                continue;
            }
            if (step.StartsWith("magicwatch:"))  // magicwatch:<skill id>:<secs>:<shots>: waits up to secs for an npc magic of that skill, then logs every shown one's place every 6 frames until none is left (5 s at most), with a shot at the first sighting and then every 12 frames up to <shots>
            {
                var a = step.Split(':');
                int sid = int.Parse(a[1]), secs = int.Parse(a[2]), maxShots = int.Parse(a[3]);
                var scenes = new List<Ms2.Ui.Hud.MagicSceneEffect>();
                bool Seen() { scenes.Clear(); live.remote?.AllNpcMagicScenes(scenes); return scenes.Exists(m => m.SkillId == sid); }
                int n = 0;
                for (; n < 60 * secs && !Seen(); n++) await frames(1);
                if (!Seen()) { GD.Print($"live: combat magicwatch {sid}: none in {secs} s"); continue; }
                int taken = 0;
                for (int f = 0; f < 60 * 5 && Seen(); f++)
                {
                    if (f % 6 == 0)
                        foreach (var m in scenes)
                            if (m.SkillId == sid) GD.Print($"live: combat magicwatch {sid}: frame {f} magic {m.Key} at {m.At.X:F0} {m.At.Y:F0} {m.At.Z:F0}");
                    if (f % 12 == 0 && taken < maxShots) Shot($"magic_{sid}_{taken++}.png");
                    await frames(1);
                }
                continue;
            }
            if (step.StartsWith("climbup:"))     // climbup:x y z:<frames>: a run at a wall toward a map point, the jump key pressed until the climb starts (cube wall hit in the air), then the up input held for that many frames; logs the highest feet z of the climb
            {
                var a = step.Split(':');
                var c = a[1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var at = new Vector3(float.Parse(c[0]), float.Parse(c[2]), -float.Parse(c[1]));
                int hold = a.Length > 2 ? int.Parse(a[2]) : 600;
                var pc = live.OwnPlayer;
                int n = 0;
                for (; n < 60 * 8 && pc.State != Player.MoveState.Climb; n++)
                {
                    hud.DriveTowardScripted(at, false);
                    pc.JumpHeld = n % 45 < 6;
                    await frames(1);
                }
                pc.JumpHeld = false;
                bool climbed = pc.State == Player.MoveState.Climb;
                double top = FieldPortals.ToMs2(pc.GlobalPosition).Z, start = top;
                for (int f = 0; climbed && f < hold; f++)
                {
                    hud.DriveScripted(new Vector2(0, 1), false);
                    await frames(1);
                    top = Math.Max(top, FieldPortals.ToMs2(pc.GlobalPosition).Z);
                }
                hud.DriveEnd();
                GD.Print($"live: combat climbup {a[1]}: climb {(climbed ? "taken" : "not taken")} after {n} frames from z {start:F0}, highest feet z {top:F0}, state {pc.State}, at {FieldPortals.ToMs2(pc.GlobalPosition)}");
                continue;
            }
            if (step.StartsWith("scan:"))      // scan:x0 y0 x1 y1 cell: the ground height under each cell centre (a ray down), one row per y
            {
                var c = step[5..].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(float.Parse).ToArray();
                var space = live.OwnPlayer.GetWorld3D().DirectSpaceState;
                float baseZ = (float)FieldPortals.ToMs2(live.OwnPlayer.GlobalPosition).Z;
                GD.Print($"live: combat scan {step[5..]}: one char per cell from x {c[0]}, the level above the player's ({baseZ:F0}) in cells of 150, '.' no ground");
                for (float y = c[3]; y >= c[1]; y -= c[4])
                {
                    var row = new System.Text.StringBuilder();
                    for (float x = c[0]; x <= c[2]; x += c[4])
                    {
                        using var query = PhysicsRayQueryParameters3D.Create(new Vector3(x, 6000, -y), new Vector3(x, -6000, -y));
                        using var hit = space.IntersectRay(query);
                        if (hit.Count == 0) { row.Append('.'); continue; }
                        int level = Mathf.RoundToInt((((Vector3)hit[PhysicsKeys.Position]).Y - baseZ) / 150f);
                        row.Append(level < -9 ? '_' : level < 0 ? (char)('a' - 1 - level) : level > 9 ? '^' : (char)('0' + level));
                    }
                    GD.Print($"live: scan y {y,6:F0} {row}");
                }
                continue;
            }
            // watchfx:N: N seconds of frames; with MS2_LIVE_FX_TRACE=1 each effect another PC's or the own skill state keeps
            // (a cast by a held key, say) is shot two frames later (at most 12 shots)
            if (step.StartsWith("watchfx:"))
            {
                int shotsLeft = 12, shotAt = -1, n = 0, frame = 0;
                string who = null;
                void Kept(string fx) { if (shotAt < 0) { shotAt = frame + 2; who = "remote"; } }
                void OwnKept(string fx) { if (shotAt < 0) { shotAt = frame + 2; who = "own"; } }
                RemoteLayer.RemoteEffectKept += Kept;
                Ui.HudScene.OwnEffectKept += OwnKept;
                for (int end = 60 * int.Parse(step[8..]); frame < end; frame++)
                {
                    if (frame == shotAt && shotsLeft-- > 0) { Shot($"{who}fx{++n}.png"); shotAt = -1; }
                    await frames(1);
                }
                RemoteLayer.RemoteEffectKept -= Kept;
                Ui.HudScene.OwnEffectKept -= OwnKept;
                continue;
            }
            if (step.StartsWith("guide:"))      // guide:<event id>[:clear][:<seconds>]: until the tutorial guide's event is open (or cleared); 60 s by default
            {
                var a = step.Split(':');
                int id = int.Parse(a[1]);
                bool clear = a.Contains("clear");
                int secs = a.Length > 2 && int.TryParse(a[^1], out int s) ? s : 60;
                int want = clear ? 3 : 2;
                await until(() => hud.GuideEventScripted(id) >= want, 60 * secs);
                int state = hud.GuideEventScripted(id);
                Check($"guide event {id} {(clear ? "cleared" : "open")} (state {state}, at {FieldPortals.ToMs2(live.OwnPlayer.GlobalPosition)})", state >= want);
                GD.Print($"live: combat guide state: {hud.GuideStateText()}");
                continue;
            }
            if (step.StartsWith("bagwait:"))      // bagwait:<item id>[:<count>]: until the server has put the item in the bag (no item command of our own)
            {
                var a = step.Split(':');
                int id = int.Parse(a[1]), count = a.Length > 2 ? int.Parse(a[2]) : 1;
                int Has() => (int)live.Items.All.Where(e => e.Id == id).Sum(e => Math.Max(1L, (long)e.Amount)) + (live.Me.Equips?.Count(e => e.Id == id) ?? 0);
                await until(() => Has() >= count, 60 * 30);
                Check($"the server put item {id} in the bag ({Has()} of {count})", Has() >= count);
                continue;
            }
            if (step.StartsWith("playfx:"))      // playfx:<effect xml>:<frames>[:<frame>/<frame>...[:dx dy]]: the effect played on the own pc as a hit's effectRemain is (RemoteLayer.PlayEffectOnObject), with the own pc's kind (1: no frame-rate drop of its swooshes), shots at the listed frames; with dx dy the pc runs toward its map position plus that offset meanwhile
            {
                var c = step[7..].Split(':');
                int gap = c.Length > 1 ? int.Parse(c[1]) : 120;
                var shotFrames = c.Length > 2 ? c[2].Split('/').Select(int.Parse).ToList() : new System.Collections.Generic.List<int>();
                string tag = System.IO.Path.GetFileNameWithoutExtension(c[0]);
                Vector3? runTo = null;
                if (c.Length > 3)
                {
                    var d = c[3].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    var from = FieldPortals.ToMs2(live.OwnPlayer.GlobalPosition);
                    runTo = new Vector3((float)from.X + float.Parse(d[0]), (float)from.Z, -((float)from.Y + float.Parse(d[1])));
                }
                GD.Print($"live: combat {step}: {(live.remote?.PlayEffectOnObject(c[0], live.remote.Tracker.SelfObjectId, Ms2.Audio.SoundMusicEffectState.CasterMyPc) == true ? "played" : "not played")} at {Time.GetTicksMsec()}");
                for (int frame = 0; frame < gap; frame++)
                {
                    if (runTo is { } to) hud.DriveTowardScripted(to, false);
                    if (shotFrames.Contains(frame)) Shot($"playfx_{tag}_f{frame}.png");
                    await frames(1);
                }
                if (runTo != null) hud.DriveEnd();
                continue;
            }
            if (step.StartsWith("timescale:"))      // timescale:<x>: Engine.TimeScale for the steps after it, so a short effect's first frames fall on the shots; timescale:1 restores it
            {
                Engine.TimeScale = double.Parse(step[10..], System.Globalization.CultureInfo.InvariantCulture);
                GD.Print($"live: combat {step}: time scale {Engine.TimeScale}");
                continue;
            }
            if (step.StartsWith("wait:"))      // wait:N: N seconds of frames (a trigger's timed states); N may be a fraction (wait:0.1, a shot burst)
            {
                await frames((int)Math.Round(60 * double.Parse(step[5..], System.Globalization.CultureInfo.InvariantCulture)));
                continue;
            }
            if (step.StartsWith("cinetalk:"))      // cinetalk:<secs>: each cinematic talk line a trigger sends within that time, how long it stays against its packet duration and its voice's length
            {
                var cine = live.Cinematic;
                ulong end = Time.GetTicksMsec() + (ulong)(1000 * int.Parse(step[9..]));
                int lines = 0;
                var shown = cine.CurrentTalk;      // a line already up when the step starts is not measured
                while (Time.GetTicksMsec() < end)
                {
                    await until(() => (cine.CurrentTalk != null && !ReferenceEquals(cine.CurrentTalk, shown)) || Time.GetTicksMsec() >= end, 60 * 120);
                    if (cine.CurrentTalk is not { } talk || ReferenceEquals(talk, shown)) break;
                    shown = talk;
                    ulong from = Time.GetTicksMsec();
                    lines++;
                    int voice = cine.SoundLength(talk.Script.Trim('$'));
                    GD.Print($"live: cinetalk {lines}: {talk.Script} from npc {talk.NpcId}, packet {talk.Duration} ms, voice {voice} ms");
                    Shot($"cinetalk_{lines}.png");
                    await until(() => !ReferenceEquals(cine.CurrentTalk, talk), 60 * 120);
                    long stayed = (long)(Time.GetTicksMsec() - from);
                    GD.Print($"live: cinetalk {lines}: stayed {stayed} ms");
                    Check($"cinetalk {lines}: the line stays the longer of its packet and its voice ({stayed} ms against {Math.Max(talk.Duration, voice)})",
                        Math.Abs(stayed - Math.Max(talk.Duration, voice)) < 250);
                }
                Check($"cinetalk: {lines} talk line(s) came", lines > 0);
                continue;
            }
            if (HarnessSteps.Mobs(step) is var (mobSecs, mobMin))      // mobs[:secs[:min]]: until min npcs live on the field (a trigger box's spawn), then each one listed with its class, hp, boss flag and distance
            {
                int Live() { var l = new System.Collections.Generic.List<Ms2.Ui.Skills.HitCandidate>(); live.HitCandidates(l); return l.Count(x => x.Kind == Ms2.Ui.Skills.HitKind.Npc && x.Hp > 0); }
                await until(() => Live() >= mobMin, 60 * mobSecs);
                var all = new System.Collections.Generic.List<Ms2.Ui.Skills.HitCandidate>();
                live.HitCandidates(all);
                var meAt = ClientPositionOf(live.player) ?? System.Numerics.Vector3.Zero;
                foreach (var c in all.Where(x => x.Kind == Ms2.Ui.Skills.HitKind.Npc))
                    GD.Print($"live: combat {step}: npc id {FieldServerNpcs().FirstOrDefault(x => x.ObjectId == c.Id)?.Row.Id.ToString() ?? "?"} (alive {FieldServerNpcs().Any(x => x.ObjectId == c.Id && Alive(x))}) class {c.NpcClass} object {c.Id} hp {c.Hp}/{c.HpMax} hidden {c.Hidden} {System.Numerics.Vector2.Distance(new(c.Position.X, c.Position.Y), new(meAt.X, meAt.Y)):0} away");
                int n = Live();
                GD.Print($"live: combat {step}: {n} live npc(s) on field {live.FieldId}");
                Check($"{step}: {n} live npc(s) (wanted {mobMin} within {mobSecs} s; a room's first wave comes when the pc stands in its trigger box: box:<id>)", n >= mobMin);
                Shot("mobs.png");
                continue;
            }
            if (step == "sighthides")      // the field's sight band, then each hit candidate's ground distance from the own pc, its hidden state and whether the target lock's query takes it
            {
                var band = live.FieldProperties.SightBand;
                var me = ClientPositionOf(live.player) ?? System.Numerics.Vector3.Zero;
                GD.Print($"live: combat sighthides: band {(band == null ? "none" : $"range {band.Range:0} up {band.B:0} down {band.C:0} edge {band.D:0}")} at {me.X:0} {me.Y:0} {me.Z:0}");
                var cands = new System.Collections.Generic.List<Ms2.Ui.Skills.HitCandidate>();
                live.HitCandidates(cands);
                var own = new Ms2.Ui.Skills.HitCandidate { Id = -1, IsOwner = true, Kind = Ms2.Ui.Skills.HitKind.Pc, Team = 1, Hp = 1, Position = me };
                foreach (var c in cands)
                {
                    float d = System.Numerics.Vector2.Distance(new(c.Position.X, c.Position.Y), new(me.X, me.Y));
                    bool shown = c.Kind == Ms2.Ui.Skills.HitKind.Npc ? !(live.remote?.NpcHidden(c.Id) ?? false) : !c.Hidden;
                    // the target lock's kinds (3: players and npcs, without the flag 4) and the fills' (7)
                    GD.Print($"live: combat sighthides: {c.Kind} {c.Id} {d:0} away dz {c.Position.Z - me.Z:0} hidden {c.Hidden} shown {shown}"
                        + $" lock {Ms2.Ui.Skills.SkillHit.FilterTarget(own, c, 3, 0)} fill {Ms2.Ui.Skills.SkillHit.FilterTarget(own, c, 7, 0)}");
                }
                continue;
            }
            if (step.StartsWith("playsound:"))      // playsound:<event path>:<d>[/<d>...]: the event played d units beside the own pc in turn (along +x), each held 1 s with the rolloff printed
            {
                var p = step.Split(':');
                var audio = FieldAudio.Instance;
                if (audio == null || p.Length < 3 || live.player == null) { GD.Print($"live: combat {step}: not run"); continue; }
                foreach (var ds in p[2].Split('/'))
                {
                    if (!float.TryParse(ds, System.Globalization.CultureInfo.InvariantCulture, out float d)) continue;
                    bool played = audio.PlayEventAt(p[1], live.player.GlobalPosition + new Vector3(d, 0, 0));
                    await frames(20);
                    GD.Print($"live: combat playsound {p[1]} at {d}: {(played ? "played" : "NOT played")}; {audio.DescribeRolloff()}");
                    await frames(40);
                }
                continue;
            }
            if (step.StartsWith("music:"))      // music:<cue>/<ms>/<cue>.../<ms>: cues played the way a trigger's BGM sound plays them, each followed by its wait, with the music slots' gains traced each frame of a crossfade
            {
                var audio = FieldAudio.Instance;
                if (audio == null) { GD.Print($"live: combat {step}: no field audio"); continue; }
                audio.TraceMusicGains = true;
                var parts = step[6..].Split('/');
                for (int i = 0; i < parts.Length; i++)
                {
                    int v = int.Parse(parts[i]);
                    if (i % 2 == 1)
                    {
                        ulong waitEnd = Time.GetTicksMsec() + (ulong)v;
                        while (Time.GetTicksMsec() < waitEnd) await frames(1);
                        continue;
                    }
                    bool played = audio.PlayTriggerMusic(v);
                    GD.Print($"live: combat music cue {v} at {audio.AudioClockMs:F0} ms: {(played ? "played" : "NOT played")}, {(audio.MusicCrossfading ? "fading" : "not fading")}");
                }
                audio.TraceMusicGains = false;
                continue;
            }
            if (step == "rolloff")      // the listener, the playing 3D voices and the nearest ambient players: distance, gain now and the old falloff's
            {
                GD.Print($"live: combat rolloff: {FieldAudio.Instance?.DescribeRolloff() ?? "no field audio"}");
                continue;
            }
            if (step.StartsWith("box:"))      // box:<quest id>:<0|1>: the quest log row's check box ticked or unticked in the movie (CanAdd, onRegister), then until the server's echo; boxclose shuts the log
            {
                var parts = step[4..].Split(':');
                int id = int.Parse(parts[0]);
                bool on = parts[1] == "1";
                var after = hud.QuestBoxScripted(id, on);
                await frames(20);
                Check($"quest {id} box {(on ? "ticked" : "unticked")} stays {after}", after == on);
                await until(() => live.Quests.Get(id) is { } q && q.Tracked == on, 60 * 10); await frames(30);
                Check($"quest {id} tracked {live.Quests.Get(id)?.Tracked} (wanted {on})", live.Quests.Get(id) is { } t && t.Tracked == on);
                var inTracker = hud.QuestInTrackerScripted(id);
                Check($"quest {id} in the HUD tracker: {inTracker} (wanted {on})", inTracker == on);
                continue;
            }
            if (step == "closeall") { hud.CloseAllDialogsScripted(); await frames(30); continue; }
            if (step == "boxclose") { hud.QuestLogCloseScripted(); await frames(30); continue; }
            if (step.StartsWith("star:"))      // star:<quest id>:<0|1>: the quest log's star clicked off or on (onRegister, the tracking packet), then until the server's echo
            {
                var parts = step[5..].Split(':');
                int id = int.Parse(parts[0]);
                bool on = parts[1] == "1";
                Check($"quest {id} star {(on ? "on" : "off")} was asked", hud.QuestStarScripted(id, on));
                await until(() => live.Quests.Get(id) is { } q && q.Tracked == on, 60 * 10); await frames(30);
                Check($"quest {id} tracked {live.Quests.Get(id)?.Tracked} (wanted {on})", live.Quests.Get(id) is { } t && t.Tracked == on);
                continue;
            }
            if (step.StartsWith("trace:"))      // trace:<quest id>:<0|1>: the quest guide's trace button (onTrace), which puts the quest's ring and distance at the pc
            {
                var parts = step[6..].Split(':');
                Check($"quest {parts[0]} trace {parts[1]} was asked", hud.QuestTraceScripted(int.Parse(parts[0]), parts[1] == "1"));
                await frames(60);
                continue;
            }
            if (step.StartsWith("giveup:"))      // giveup:<quest id>: the quest log's give-up as its message box sends it (Quest 6, uiquestdialog.cpp:1813 and :1826), then until the server's answer
            {
                int id = int.Parse(step[7..]);
                live.SendTalk(new Ms2.Net.Packets.QuestAbandonRequest(id));
                await until(() => live.Quests.Get(id) is not { State: 1 }, 60 * 10); await frames(60);
                Check($"quest {id} is given up (state {live.Quests.Get(id)?.State})", live.Quests.Get(id) is not { State: 1 });
                continue;
            }
            if (step.StartsWith("gmpet:"))      // gmpet:<pet id>: the server's GM field pet command (a GM account), then until its FieldAddPet's npc is drawn
            {
                int id = int.Parse(step[6..]);
                var had = new System.Collections.Generic.HashSet<int>(live.LiveNpcs.Select(x => x.ObjectId));
                hud.SubmitChatLine($"/pet {id}");
                FieldNpcs.Placed p = null;
                await until(() => (p = live.LiveNpcs.FirstOrDefault(x => !had.Contains(x.ObjectId))) != null, 60 * 10); await frames(60);
                if (p != null) GD.Print($"live: combat {step}: npc {p.Row.Id} object {p.ObjectId} model scale {p.Body?.Scale.X:F3} row scale {p.Row.Scale:F3} shown {p.Root.Visible} at {FieldPortals.ToMs2(p.Position)}");
                Check($"{step}: the pet is drawn", p != null && p.Root.Visible && GodotObject.IsInstanceValid(p.Body));
                Shot($"pet_{id}.png");
                continue;
            }
            if (step.StartsWith("gmquest:"))      // gmquest:<quest id>:<Started|Completed>[:<times>]: the server's GM quest command (a GM account), then until the quest's packet; with times, Started then Completed that many times (each completion's rewards, the fame among them)
            {
                var parts = step[8..].Split(':');
                int id = int.Parse(parts[0]);
                int times = parts.Length > 2 ? int.Parse(parts[2]) : 0;
                async Task<bool> To(string state, int want)
                {
                    // the command starts a quest the character does not hold even when asked to complete it
                    for (int tries = 0; tries < 2 && live.Quests.Get(id)?.State != want; tries++)
                    {
                        int was = live.Quests.Get(id)?.State ?? -1;
                        hud.SubmitChatLine($"/quest {id} --state {state}");
                        await until(() => (live.Quests.Get(id)?.State ?? -1) != was, 60 * 5); await frames(20);
                    }
                    return live.Quests.Get(id)?.State == want;
                }
                if (times == 0) Check($"quest {id} is {parts[1]} (state {live.Quests.Get(id)?.State})", await To(parts[1], parts[1] == "Completed" ? 2 : 1));
                else
                {
                    int done = 0;
                    for (int i = 0; i < times; i++)
                    {
                        hud.SubmitChatLine($"/quest {id} --state Started");
                        await until(() => live.Quests.Get(id)?.State == 1, 60 * 5); await frames(20);
                        if (await To("Completed", 2)) done++;
                    }
                    Check($"quest {id} started and completed {done}/{times} times", done == times);
                }
                continue;
            }
            if (step.StartsWith("loggiveup:"))      // loggiveup:<quest id>: the quest log's give-up button (its movie's onGiveUpQuest) for an untimed quest, then until the server's answer
            {
                int id = int.Parse(step[10..]);
                Check($"the quest log takes the give-up of {id}", hud.QuestLogGiveUpScripted(id));
                await until(() => live.Quests.Get(id) is not { State: 1 }, 60 * 10); await frames(60);
                Check($"quest {id} is given up from the log (state {live.Quests.Get(id)?.State})", live.Quests.Get(id) is not { State: 1 });
                continue;
            }
            if (step == "minimapforce")      // minimapforce: the minimap's forced minimize (BuildUIData's forceMinimize), as the controller and the movie hold it
            {
                GD.Print($"live: combat minimap force: {hud.MinimapForceScripted() ?? "no minimap"}");
                continue;
            }
            if (step.StartsWith("minimapmark:"))      // minimapmark:<portal id>: whether the minimap's mark of the portal shows
            {
                int id = int.Parse(step[12..]);
                GD.Print($"live: combat minimap mark of portal {id}: {hud.MinimapPortalMarkScripted(id)?.ToString() ?? "none"}");
                continue;
            }
            if (step == "minimapportals")      // minimapportals: the minimap's portal marks against the xblock's portals
            {
                GD.Print($"live: combat minimap portals in map {live.Portals?.FieldId}: {hud.MinimapPortalMarksScripted() ?? "no minimap"}");
                continue;
            }
            if (step.StartsWith("minimapnpc:"))      // minimapnpc:<npc id>: the minimap's entity of each field npc of that id (icon, frame, layer, shown)
            {
                int id = int.Parse(step[11..]);
                int found = 0;
                foreach (var n in live.LiveNpcs)
                    if (n.Row?.Id == id) { found++; GD.Print($"live: combat minimap npc {id} ({n.ObjectId}): {hud.MinimapNpcMarkScripted(n.ObjectId) ?? "no entity"}"); }
                if (found == 0) GD.Print($"live: combat minimap npc {id}: not in the field");
                continue;
            }
            if (step == "minimapnpcs")      // minimapnpcs: the minimap's npc entities counted by icon and frame
            {
                var counts = new System.Collections.Generic.SortedDictionary<string, int>();
                foreach (var n in live.LiveNpcs)
                    if (hud.MinimapNpcMarkScripted(n.ObjectId) is { } m)
                    {
                        string k = m[..m.IndexOf(", guide", System.StringComparison.Ordinal)];
                        counts[k] = counts.GetValueOrDefault(k) + 1;
                    }
                GD.Print($"live: combat minimap npcs: {string.Join("; ", counts.Select(kv => $"{kv.Key} x{kv.Value}"))}");
                continue;
            }
            if (step.StartsWith("portalstate:"))      // portalstate:<portal id>: the field's portal of that id as the masks left it (shown, glow)
            {
                int id = int.Parse(step[12..]);
                var p = live.Portals?.All.FirstOrDefault(x => x.Id == id);
                GD.Print($"live: combat portal {id} in map {live.Portals?.FieldId}: {(p == null ? "none" : $"shown {p.Shown} glow {p.Glow} target {p.TargetMap}, drawn {Field.Active?.PortalDrawn(p.Entity)?.ToString() ?? "no effect"}")}");
                continue;
            }
            if (step.StartsWith("shot:"))      // shot:<name>: a shot of the frame as it is
            {
                Shot(step[5..] + ".png");
                continue;
            }
            // slothover:<binding>[:<shot name>]: the pointer moved onto the slot bound so through Godot's input, 90 frames, the
            // tooltip it gives logged, then the shot; a slot not on screen yet is armed for the next talk step, which hovers it on
            // the first page that shows it (before that page's next: a quest complete page's reward slots)
            if (step.StartsWith("slothover:"))
            {
                var a = step.Split(':', 3);
                if (!await HoverSlot(a)) { armedHover = a; GD.Print($"live: combat {step}: no slot bound {a[1]} yet, armed for the next talk"); }
                continue;
            }
            if (step == "timerstate")      // the room timer, trigger timer, massive event and screen mask windows as the HUD holds them
            {
                GD.Print($"live: combat timerstate map {live.CurrentEntry?.MapId}: {hud.TimerStateText()}");
                continue;
            }
            if (step == "rewardstate")      // the dungeon reward window's state: open, its avatar, the render target's view and emotion
            {
                GD.Print($"live: combat rewardstate: {hud.DungeonRewardText()}");
                continue;
            }
            if (step == "closingphotostate")      // the dungeon closing photo's state: open, members, the loaded movie, the render targets' views
            {
                GD.Print($"live: combat closingphotostate: {hud.ClosingPhotoText()}");
                continue;
            }
            if (step == "waitclosingphoto")      // waitclosingphoto: until the dungeon closing photo is open (its banner passed), then 40 frames
            {
                await until(() => hud.ClosingPhotoText().StartsWith("open"), 60 * 15); await frames(40);
                continue;
            }
            if (step.StartsWith("avatarturn"))   // avatarturn[:dx]: the character window opened and its avatar right-dragged dx pixels (100) through Godot's input
            {
                int dx = step.Contains(':') ? int.Parse(step[(step.IndexOf(':') + 1)..]) : 100;
                GD.Print($"live: combat avatar window: {(hud.OpenMyInfoScripted() ? "open" : "shut")}");
                await until(() => hud.MyInfoAvatarScripted() != null, 60 * 10); await frames(60 * 2);
                var a0 = hud.MyInfoAvatarScripted();
                GD.Print($"live: combat avatar before: {a0}");
                Shot("avatar_before.png");
                if (hud.MyInfoAvatarPointScripted() is Vector2 at)
                {
                    hud.SendMouseScripted(at, null, true); await frames(2);
                    hud.SendMouseScripted(at, true, true); await frames(2);
                    for (int i = 1; i <= 10; i++) { hud.SendMouseScripted(at + new Vector2(dx * i / 10f, 0), null, true); await frames(2); }
                    hud.SendMouseScripted(at + new Vector2(dx, 0), false, true); await frames(30);
                }
                else GD.Print("live: combat avatar: no point on the mouse area");
                var a1 = hud.MyInfoAvatarScripted();
                GD.Print($"live: combat avatar after a {dx} pixel right drag: {a1}");
                float turned = a0 is { } b && a1 is { } c ? Mathf.Wrap(c.Yaw - b.Yaw, -180f, 180f) : float.NaN;
                Check($"a {dx} pixel right drag turns the front {turned:F2} toward the screen's {(dx > 0 ? "right" : "left")} (0.35 a pixel)",
                      Math.Sign(turned) == Math.Sign(dx));
                Shot("avatar_after.png");
                continue;
            }
            if (step.StartsWith("openwin:"))      // openwin:inventory|quest|sysmenu|options|achieve|fame|famemenu|ranking[:type]: the window opens (the others shut), then settles for a shot
            {
                Check($"the {step[8..]} window opens", hud.OpenWindowScripted(step[8..]));
                await frames(90);
                continue;
            }
            if (step.StartsWith("invtab:"))      // invtab:<item id>: the open bag shows the tab that holds this item, then settles for a shot
            {
                Check($"the bag shows the tab of item {step[7..]}", hud.ShowBagTabOf(int.Parse(step[7..])));
                await frames(90);
                continue;
            }
            if (step == "survskin")      // the Royale pass window, its "+" on the tail slot: the skin window lists the table's tail skins
            {
                Check("the Royale skin window opens", hud.OpenWindowScripted("survskin"));
                await frames(120);
                var sk = hud.MapleSurvivalSkin;
                GD.Print($"live: combat survskin: {(sk == null ? "closed" : $"slot {sk.Slot} category {sk.SelectedCategory()} skins [{string.Join(' ', sk.Ids)}]")}");
                Check("the skin window lists skins", sk is { Ids.Count: > 0 });
                Shot("survskin.png");
                // a row pick per category on the window's avatar: the tail, the glide (on foot), then the mount
                foreach (int c in SurvSkinOrder)
                {
                    if (hud.MapleSurvivalSkin is not { } w) break;
                    w.SetSlot(c);
                    await frames(30);
                    if (w.Ids.Count == 0) { GD.Print($"live: combat survskin: category {c} owns nothing"); continue; }
                    var list = w.Host.Child("m_items");
                    w.Host.Set(list, "selectedIndex", 0);
                    w.Host.Invoke(list, "validateNow");
                    await frames(150);
                    var av = hud.MapleSurvivalSkinView;
                    GD.Print($"live: combat survskin: category {c} skin {w.Ids[0]}: tail row {av?.TailRow} links {av?.TailLinkCount}"
                        + $" mount {(av?.MountModel == null ? "none" : av.MountModel.Name)} ride item {av?.SkinPreview?.RideItem}"
                        + $" glide {av?.SkinPreview?.Gliding?.Id} effects {av?.Effects?.Spawned}");
                    Check($"the skin window previews category {c}", c switch
                    {
                        0 => av is { TailLinkCount: > 0 },
                        1 => av?.MountModel != null,
                        _ => av?.SkinPreview?.Gliding != null,
                    });
                    Shot($"survskin_c{c}.png");
                }
                continue;
            }
            if (step == "survbundle")    // the Royale pass window's buy while a pass bundle event runs: the buy bundle window
            {
                Check("the Royale pass window opens", hud.OpenWindowScripted("survpass"));
                await frames(120);
                GD.Print($"live: combat survbundle: bundle {(live.MapleSurvivalPassBundle.Get(out long plain, out long price, out int bonus) ? $"{plain} {price} item {bonus}" : "none")}");
                hud.MapleSurvivalPass?.OnBuyPaidPass();
                await frames(150);
                Check("the buy bundle window opens", hud.MapleSurvivalBuyBundle != null);
                Shot("survbundle.png");
                continue;
            }
            if (step == "rankingboards" || step.StartsWith("rankingboard:"))
            {
                var boardTypes = new List<int>();
                if (step.StartsWith("rankingboard:"))
                {
                    foreach (var part in step[13..].Split(':', StringSplitOptions.RemoveEmptyEntries))
                        if (int.TryParse(part, out int bt)) boardTypes.Add(bt);
                }
                else
                {
                    if (hud.OpenWindowScripted("ranking"))
                    {
                        await frames(60);
                        if (hud.GameRankingDialog is { } d0)
                            boardTypes.AddRange(d0.Categories.Where(c => c.Parent == 0).Select(c => c.Type).Distinct());
                    }
                }
                foreach (int bt in boardTypes)
                {
                    if (hud.GameRankingDialog is { } prev) { prev.CloseAtOnce(); await frames(5); }
                    Check($"ranking board {bt} opens", hud.OpenWindowScripted("ranking:" + bt));
                    await frames(30);
                    if (hud.GameRankingDialog is { } dlg)
                    {
                        // If a collapsed sub-category did not trigger onSelectMainCategory from the tree, select it directly.
                        if (dlg.LastRankInfo == null || (dlg.LastRankInfo.TryGetValue("type", out var tObj) && Convert.ToInt32(tObj) != bt))
                        {
                            dlg.OnCallback("onSelectMainCategory", new object[] { dlg.CategoryId });
                            await frames(10);
                            if (dlg.LastRankInfo == null || (dlg.LastRankInfo.TryGetValue("type", out var tObj2) && Convert.ToInt32(tObj2) != bt))
                                dlg.OnCallback("onChangeTab", new object[] { 0 });
                        }
                        await until(() => dlg.LastButtonPage != null, 180);
                        await frames(90);
                        string rt = dlg.LastRankInfo != null && dlg.LastRankInfo.TryGetValue("rankText", out var rtv) ? rtv?.ToString() ?? "" : "";
                        GD.Print($"live: ranking board {bt}: cat={dlg.CategoryId} tabs={dlg.TabsOf(bt).Count} rows={dlg.Rows.Count} page={dlg.LastButtonPage} rankText='{rt}'");
                    }
                    Shot($"ranking_{bt}.png");
                }
                if (step == "rankingboards")
                {
                    hud.CloseAllDialogsScripted(); await frames(20);
                    Check("arcade main opens", hud.ArcadeMainOpenScripted());
                    await frames(180);
                    hud.ArcadeSelectGameScripted(0);
                    await frames(60);
                    GD.Print($"live: ranking arcade main: {hud.MinigameState} {hud.ArcadeBoardSummaryScripted()}");
                    Shot("ranking_arcade_main.png");
                }
                continue;
            }
            if (step == "rankingrelog")
            {
                async Task OpenBoard(int bt, string shotName)
                {
                    if (hud.GameRankingDialog is { } prev) { prev.CloseAtOnce(); await frames(5); }
                    Check($"ranking board {bt} opens ({shotName})", hud.OpenWindowScripted("ranking:" + bt));
                    await frames(30);
                    if (hud.GameRankingDialog is { } dlg)
                    {
                        if (dlg.LastRankInfo == null || (dlg.LastRankInfo.TryGetValue("type", out var tObj) && Convert.ToInt32(tObj) != bt))
                        {
                            dlg.OnCallback("onSelectMainCategory", new object[] { dlg.CategoryId });
                            await frames(10);
                            if (dlg.LastRankInfo == null || (dlg.LastRankInfo.TryGetValue("type", out var tObj2) && Convert.ToInt32(tObj2) != bt))
                                dlg.OnCallback("onChangeTab", new object[] { 0 });
                        }
                        await until(() => dlg.LastButtonPage != null, 180);
                        await frames(60);
                        string rt = dlg.LastRankInfo != null && dlg.LastRankInfo.TryGetValue("rankText", out var rtv) ? rtv?.ToString() ?? "" : "";
                        GD.Print($"live: ranking relog {shotName} board {bt}: rows={dlg.Rows.Count} page={dlg.LastButtonPage} rankText='{rt}'");
                    }
                    Shot(shotName);
                }

                // 1. Open two boards (Personal Trophies + Fortress Rumble)
                await OpenBoard(2, "ranking_relog_b2.png");
                await OpenBoard(12, "ranking_relog_b12.png");
                hud.CloseAllDialogsScripted(); await frames(15);

                // 2. Open ArcadeMainDialog, close mid-load (after 2 frames while HTTP POSTs are in flight), then reopen
                Check("arcade main opens (mid-load close test)", hud.ArcadeMainOpenScripted());
                await frames(2);
                hud.MinigameCloseAllScripted();
                await frames(60);
                Check("arcade main reopens cleanly", hud.ArcadeMainOpenScripted());
                await frames(120);
                hud.ArcadeSelectGameScripted(0);
                await frames(40);
                GD.Print($"live: ranking relog arcade before: {hud.MinigameState} {hud.ArcadeBoardSummaryScripted()}");
                Shot("ranking_relog_arcade_before.png");

                // 3. Relog once (character select -> re-enter same character on a fresh HUD)
                long id = live.Me.User?.CharacterId ?? 0;
                bool listed = false; void Listed() => listed = true;
                live.CharacterListReturned += Listed;
                live.SendRequestQuit();
                GD.Print($"live: ranking relog: quit sent for character {id}");
                await until(() => listed && flow.Current == GameFlow.State.Lobby, 60 * 60);
                live.CharacterListReturned -= Listed;
                await until(() => flow.GetTree().CurrentScene is Ui.CharacterListScene { Controller: { Host.Entity: not null } d } && d.InputOn, 60 * 30);
                Ui.UiBridge.Raise(Ui.Contracts.UICharacterListDialogContract.Movie, Ui.Contracts.UICharacterListDialogContract.ToHost.OnGameStart, id.ToString(System.Globalization.CultureInfo.InvariantCulture));
                await until(() => flow.Current == GameFlow.State.Game && flow.GetTree().CurrentScene is Ui.HudScene && live.Me.User?.CharacterId == id && live.OwnPlayer != null, 60 * 90);
                await frames(180);
                bool back = flow.GetTree().CurrentScene is Ui.HudScene next && next != hud;
                Check($"ranking relog returned to fresh HUD ({back})", back);
                if (back) hud = (Ui.HudScene)flow.GetTree().CurrentScene;

                // 4. Reopen ranking board + ArcadeMainDialog after relog
                await OpenBoard(2, "ranking_relog_after_b2.png");
                hud.CloseAllDialogsScripted(); await frames(15);
                Check("arcade main opens after relog", hud.ArcadeMainOpenScripted());
                await frames(120);
                hud.ArcadeSelectGameScripted(0);
                await frames(40);
                GD.Print($"live: ranking relog arcade after: {hud.MinigameState} {hud.ArcadeBoardSummaryScripted()}");
                Shot("ranking_relog_after_arcade.png");
                continue;
            }
            if (step == "worldchampion")      // worldchampion: the game menu's world champion entry (SendWorldChampionMode8), the server's answer waited for: a season opens the reward dialog, else the next season box or the no season notice
            {
                WorldChampionMessage got = null;
                Action<WorldChampionMessage> onWc = m => got ??= m;
                live.WorldChampionReceived += onWc;
                Check("the world champion entry sends mode 8", hud.OpenWindowScripted("worldchampion"));
                await until(() => got != null, 60 * 10); await frames(90);
                live.WorldChampionReceived -= onWc;
                GD.Print($"live: combat worldchampion: the answer {got?.GetType().Name ?? "none"}, the dialog {(hud.WorldChampionDialog is { } wc ? $"open (season {wc.Season}, step {wc.Step}/{wc.MaxStep})" : "shut")}");
                Check("the server answers the world champion open", got != null);
                if (got is WorldChampionSeason) Check("a season answer opens the world champion reward dialog", hud.WorldChampionDialog != null);
                Shot("worldchampion.png");
                continue;
            }
            if (step.StartsWith("uiclick:"))      // uiclick:<movie id part>:<name path>: the pointer moved onto the shown movie's named control, a left press and release there as a player clicks it
            {
                var a = step.Split(':', 3);
                var (at, shown) = hud.MoviePointScripted(a[1], a[2]);
                GD.Print($"live: combat {step}: {(at is { } q ? $"at {q}" : "not shown")} (shown: {shown})");
                Check($"{step}: the control is shown", at != null);
                if (at is not { } pt) continue;
                hud.MouseScripted(pt, null); await frames(6);
                hud.MouseScripted(pt, true); await frames(4);
                hud.MouseScripted(pt, false); await frames(60);
                continue;
            }
            if (step.StartsWith("uihover:"))      // uihover:<movie id part>:<name path>[:<frames>]: the pointer moved onto the shown movie's named control and left there, no press (a rollover opens a dropdown), then the frames (90)
            {
                var a = step.Split(':');
                var (at, shown) = hud.MoviePointScripted(a[1], a[2]);
                GD.Print($"live: combat {step}: {(at is { } q ? $"at {q}" : "not shown")} (shown: {shown})");
                Check($"{step}: the control is shown", at != null);
                if (at is not { } pt) continue;
                hud.MouseScripted(pt + new Vector2(-1f, 0f), null); await frames(2);
                hud.MouseScripted(pt, null); await frames(a.Length > 3 ? int.Parse(a[3]) : 90);
                continue;
            }
            if (step.StartsWith("menuhover:"))      // menuhover:<menu id>[/<menu id>...]: the pointer over the game menu's top entry holding the first id opens its dropdown; the kept states of every id, then a shot
            {
                var ids = step["menuhover:".Length..].Split('/').Select(int.Parse).ToArray();
                string group = hud.HoverGameMenuGroupScripted(ids[0]);
                await frames(30);
                Check($"{step}: the dropdown of {group ?? "no entry"} opens", group != null && hud.GameMenuGroupExpandedScripted(ids[0]));
                foreach (int id in ids) GD.Print($"live: combat {step}: menu {id}: {hud.GuideMenuState(id)}; {hud.GameMenuRendererScripted(id) ?? "no renderer"}");
                Shot($"menuhover_{ids[0]}.png");
                continue;
            }
            if (step.StartsWith("postbox:"))      // postbox:<quest id, 0 the first listed>[:<pages>[:keep]]: the game menu's quest button (shown?), the quest postbox it opens (the quest listed?), the quest's row picked (onSelectPost), then Next through the talk without an npc as talk: does; keep leaves the talk open (for escreal:)
            {
                var a = step.Split(':');
                int q = int.Parse(a[1]), pages = a.Length > 2 ? int.Parse(a[2]) : 16;
                bool keep = a.Length > 3 && a[3] == "keep";
                var button = hud.QuestMenuButtonScripted();
                GD.Print($"live: combat {step}: game menu quest button {(button is { } b ? $"shown {b.Button}, effect {b.Effect}" : "no menu")}");
                Check($"{step}: the game menu's quest button shows", button is { Button: true });
                Check($"{step}: the quest postbox opens", hud.OpenQuestPostBoxScripted());
                System.Collections.Generic.IReadOnlyList<int> rows = null;
                await until(() => (rows = hud.QuestPostBoxRows()) != null, 60 * 10);
                await frames(60);
                rows = hud.QuestPostBoxRows();
                GD.Print($"live: combat {step}: postbox rows {(rows == null ? "none" : string.Join(" ", rows))}");
                if (q == 0 && rows is { Count: > 0 }) q = rows[0];
                Shot($"postbox{q}_list.png");
                Check($"{step}: the postbox lists the quest", rows != null && rows.Contains(q));
                var ptc = flow.GetTree().GetFirstNodeInGroup(FieldContents.Group) as FieldContents;
                if (rows == null || !rows.Contains(q) || ptc?.Talk == null) continue;
                hud.QuestPostBoxSelect(q);
                await until(() => ptc.Talk.Open, 60 * 5);
                Check($"{step}: the talk without an npc opened", ptc.Talk.Open);
                Shot($"postbox{q}_talk.png");
                for (int k = 0; k < pages && ptc.Talk.Open; k++)
                {
                    GD.Print($"live: combat {step} page {k + 1}: script {ptc.Talk.ScriptId} page {ptc.Talk.Page + 1}, quest page {ptc.Talk.OnQuestPage}");
                    ptc.Talk.ActionKey();
                    await frames(90);
                }
                if (keep) continue;
                if (ptc.Talk.Open) { GD.Print($"live: combat {step}: still open after {pages} pages, ended"); ptc.Talk.End(); }
                await frames(120);
                GD.Print($"live: combat {step}: postbox open after the talk {hud.QuestPostBoxRows() != null}");
                continue;
            }
            if (step.StartsWith("escreal:"))      // escreal:<seconds>: waits up to that long for a talk (a remote quest offer's talk without an npc at a fade-in), then a real Esc key as the player presses it; a page fade keeps it open (canNext), so a second Esc follows the fade
            {
                var etc = flow.GetTree().GetFirstNodeInGroup(FieldContents.Group) as FieldContents;
                await until(() => etc?.Talk?.Open == true, 60 * int.Parse(step[8..]));
                var t = etc?.Talk;
                Check($"{step}: a talk is open", t?.Open == true);
                if (t?.Open != true) continue;
                GD.Print($"live: combat {step}: talk script {t.ScriptId} page {t.Page + 1}, without an npc {t.WithoutNpc}, shown npc {t.SpecialNpc}");
                await frames(30);
                Shot($"escreal_{t.ScriptId}_open.png");
                async Task EscKey() { foreach (bool down in new[] { true, false }) { Input.ParseInputEvent(new InputEventKey { Keycode = Key.Escape, PhysicalKeycode = Key.Escape, Pressed = down }); await frames(4); } }
                await EscKey();
                await frames(10);
                GD.Print($"live: combat {step}: open after the first Esc {t.Open}");
                if (t.Open) { await frames(90); await EscKey(); }
                await until(() => !t.Open, 60 * 3);
                GD.Print($"live: combat {step}: open after Esc {t.Open}");
                Check($"{step}: Esc closed the talk", !t.Open);
                await frames(30);
                Shot($"escreal_{t.ScriptId}_closed.png");
                continue;
            }
            if (step.StartsWith("achievetab:"))      // achievetab:<category id>: the open trophy window's category row clicked; what its page shows
            {
                GD.Print($"live: combat achieve tab {step[11..]}: {hud.AchieveTabScripted(int.Parse(step[11..])) ?? "no window or row"}");
                await frames(30);
                continue;
            }
            if (step.StartsWith("fametab:"))      // fametab:<alliance id>: the open fame point board's tab of that alliance clicked; what its page shows
            {
                GD.Print($"live: combat fame tab {step[8..]}: {hud.FameTabScripted(int.Parse(step[8..])) ?? "no board or tab"}");
                await frames(30);
                continue;
            }
            if (step.StartsWith("achievestate:"))      // achievestate:<trophy id>: the player's trophy as the book has it
            {
                GD.Print($"live: combat achieve {step[13..]}: {hud.AchieveStateScripted(int.Parse(step[13..]))}");
                continue;
            }
            if (step == "adlist")      // adlist: the ad list request (SendMeretMarketMode103, meratmarketman.cpp:420); the answer is logged
            {
                live.SendTalk(new Ms2.Net.Packets.MeretMarketModeRequest(0x67));
                await frames(120);
                continue;
            }
            if (step == "meratstate")      // meratstate: what the market's open answers left (modes kept, bookmarks, ad products, the limited tab)
            {
                var h = live.MeratHeld;
                GD.Print($"live: combat meratstate: modes kept {string.Join(" ", live.MeretMarketLast.Keys.Order().Select(k => $"0x{k:x2}"))}, " +
                         $"bookmarks {h.BookMarkCount}, ad products {h.AdProducts.Count}, limited tab {(hud.MeratMarketDialog?.LimitedShown ?? false)}");
                continue;
            }
            if (step == "meratbrowse")      // meratbrowse: the read-only merat market requests (meratmarketman.cpp:399-675); each answer's unread bytes are logged by the dispatch
            {
                foreach (byte mode in new byte[] { 0x67, 0x6b, 0x66, 0x0b, 0x0c, 0x16 }) { live.SendTalk(new Ms2.Net.Packets.MeretMarketModeRequest(mode)); await frames(60); }
                live.SendTalk(new Ms2.Net.Packets.MeretMarketTabRequest(0, 0)); await frames(90);
                // tab 1 is every tab on the Maple2 server; both genders, every job, most recent first, page 1 of 10
                var cond = new Ms2.Net.Packets.MeratSearchCond(1, 3, 0xFFF, 4, "", 1, 1, 1, 0, 10);
                live.SendTalk(new Ms2.Net.Packets.MeretMarketSearchRequest(cond)); await frames(90);
                var found = live.MeretMarketLast.GetValueOrDefault((byte) 0x1b);
                var ids = found?.Products.Where(p => p.Kind == 0).Select(p => p.Premium.Id).Take(20).ToArray() ?? System.Array.Empty<int>();
                live.SendTalk(new Ms2.Net.Packets.MeretMarketSortedSearchRequest(cond, 0)); await frames(90);
                live.SendTalk(Ms2.Net.Packets.MeretMarketSearchRequest.Blueprint(cond)); await frames(90);
                if (ids.Length > 0)
                {
                    live.SendTalk(new Ms2.Net.Packets.MeretMarketFindRequest(true, ids[0], false)); await frames(90);
                    live.SendTalk(new Ms2.Net.Packets.MeretMarketPremiumIdsRequest(ids)); await frames(90);
                }
                GD.Print($"live: combat meratbrowse: {ids.Length} premium ids searched, modes kept {string.Join(" ", live.MeretMarketLast.Keys.Order().Select(k => $"0x{k:x2}"))}");
                continue;
            }
            if (step == "shopstar" || step.StartsWith("shopstar:"))      // shopstar[:shot name]: the open shop's first star item row hovered (its merat tooltip)
            {
                await until(() => hud.ShopWindowOpen, 60 * 5);
                var (starItem, starRarity) = hud.ShopFirstItemScripted();      // an item the shop's list already shows passes its usable / job filter
                bool sentStar = hud.SubmitChatLine("/debug packet " + live.ShopStarItemBytes(990001, starItem, starRarity, 23100023, 5));
                await until(() => hud.ShopHasStarItemScripted(990001), 60 * 5);
                GD.Print($"live: combat shopstar item {starItem} rarity {starRarity}: held {hud.ShopHasStarItemScripted(990001)}");
                hud.ShopRefreshStarItemsScripted();
                await until(() => hud.ShopStarRowPointScripted() != null, 60 * 5);
                GD.Print($"live: combat shopstar rows: {hud.ShopRowKindsScripted()}");
                Check($"shopstar: the star item came in (sent {sentStar})", hud.ShopStarRowPointScripted() != null);
                if (hud.ShopStarRowPointScripted() is not Vector2 star) { Check("the open shop shows a star item row", false); continue; }
                hud.SendMouseScripted(star - new Vector2(30, 0), null, false); await frames(4);
                hud.SendMouseScripted(star, null, false); await frames(90);
                GD.Print($"live: combat shopstar at {star}: {Ui.HudScene.OpenTooltipsScripted()} tooltip(s) open");
                Shot((step.Length > 9 ? step[9..] : "shop_star_tooltip") + ".png");
                hud.SendMouseScripted(star - new Vector2(0, 200), null, false); await frames(4);
                continue;
            }
            if (step == "meratugc")      // meratugc: the merat market's UGCMapPackage row (item 59300001, a test catalog row) bought: the bill's buy question box, shot, answered no
            {
                Check("meret market opens", hud.OpenWindowScripted("meratmarket"));
                var mm = hud.MeratMarketDialog;
                await until(() => live.MeretMarketLast.ContainsKey(0x65) || live.MeretMarketLast.ContainsKey(0x16), 60 * 6);
                await frames(45);
                Ms2.Net.Packets.MeratProduct ugc = null;
                mm.ChangeTab(1); await frames(45);
                foreach (var text in new[] { "a", "e", "i", "o", "u", "n", "r", "t", "s", "l" })
                {
                    mm.SearchByText(text); await frames(15); mm.Tick();
                    await until(() => live.MeratHeld.SearchProducts.Any(p => p is { Kind: 0, Premium: { ItemId: 59300001 } }), 60 * 3);
                    await frames(15);
                    ugc = live.MeratHeld.Premium.Concat(live.MeratHeld.SearchProducts).FirstOrDefault(p => p is { Kind: 0, Premium: { ItemId: 59300001 } });
                    GD.Print($"live: combat meratugc: search '{text}' held {live.MeratHeld.Count} premium {live.MeratHeld.Premium.Count} search {live.MeratHeld.SearchProducts.Count} found {ugc != null}");
                    if (ugc != null) break;
                }
                if (ugc == null) { GD.Print($"live: combat meratugc: the UGC package row is not held (held {live.MeratHeld.Count})"); continue; }
                bool opened = mm.OpenBuyBill(new[] { (ugc, 0L, 1) }, 3, 1);
                await frames(30);
                if (!opened || hud.MarketBillDialog is not { } bill) { GD.Print("live: combat meratugc: no bill"); continue; }
                Shot("meratugc_bill.png");
                bill.ClickBuy();
                await frames(45);
                var box = hud.ShownBoxScripted();
                GD.Print($"live: combat meratugc: product {ugc.Key.PremiumId} box type {box?.Type} \"{box?.Msg}\" bill closed {bill.IsClosed}");
                Shot("meratugc_box.png");
                for (int i = 0; i < 4 && hud.ShownBoxScripted() is { } b; i++) { hud.BagBoxAnswerScripted(b, 1, b.Extra ?? ""); await frames(20); }
                if (hud.MarketBillDialog is { IsClosed: false } still) { still.Cancel(); await frames(30); }
                continue;
            }
            if (step.StartsWith("meratgift:"))      // meratgift:<blocked name>:<other name>: a cheap premium item's bill, its gift OK to each name
            {
                // the blocked name's refusal box (s_cashshop_err_fail_gift_block), then the other name's gift question, answered no
                var names = step[10..].Split(':');
                Check("meret market opens", hud.OpenWindowScripted("meratmarket"));
                var mm = hud.MeratMarketDialog;
                await until(() => live.MeretMarketLast.ContainsKey(0x65) || live.MeretMarketLast.ContainsKey(0x16), 60 * 6);
                mm.ChangeTab(1);
                await frames(45);
                mm.SearchByText("a");
                await frames(15);
                mm.Tick();
                await until(() => live.MeretMarketLast.ContainsKey(0x1b) || live.MeratHeld.SearchProducts.Count > 0, 60 * 5);
                await frames(45);
                var giftable = live.MeratHeld.Premium.Concat(live.MeratHeld.SearchProducts)
                    .FirstOrDefault(p => p is { Kind: 0, Premium: { Currency: 1, SalePrice: > 0 } m } && !Ms2.Ui.Shop.MeratProductRules.HasLimit(m));
                if (giftable == null) { GD.Print("live: combat meratgift: no unlimited premium item in the held lists"); continue; }
                foreach (var name in names)
                {
                    bool opened = mm.OpenBuyBill(new[] { (giftable, 0L, 1) }, 1, 1);
                    await frames(30);
                    if (!opened || hud.MarketBillDialog is not { } bill) { GD.Print($"live: combat meratgift {name}: no bill"); continue; }
                    bill.ClickGiftOk(name, "gift");
                    await frames(45);
                    var box = hud.ShownBoxScripted();
                    GD.Print($"live: combat meratgift {name}: product {giftable.Key.PremiumId} box \"{box?.Msg}\" notice '{hud.SystemNoticesScripted.Last}'");
                    Shot($"meratgift_{name}.png");
                    for (int i = 0; i < 4 && hud.ShownBoxScripted() is { } b; i++) { hud.BagBoxAnswerScripted(b, b.Type == 0 ? 0 : 1, b.Extra ?? ""); await frames(20); }   // OK, or no to the question
                    if (hud.MarketBillDialog is { IsClosed: false } still) { still.Cancel(); await frames(30); }
                }
                continue;
            }
            if (step == "markets" || step.StartsWith("markets:"))
            {
                string modeTag = step.StartsWith("markets:") ? step[8..] : "kms";
                bool full = modeTag == "kms";

                // 1. Meret Market open + home tab
                Check("meret market opens", hud.OpenWindowScripted("meratmarket"));
                var mm = hud.MeratMarketDialog;
                Check("meret market dialog active", mm != null && !mm.IsClosed);
                await until(() => live.MeretMarketLast.ContainsKey(0x65) || live.MeretMarketLast.ContainsKey(0x16), 60 * 6);
                await frames(45);
                Shot($"{modeTag}_merat_home.png");

                // 2. Blue Shop tab + search
                mm.ChangeTab(1);
                await frames(45);
                mm.SearchByText("a");
                await frames(15);
                mm.Tick();
                await until(() => live.MeretMarketLast.ContainsKey(0x1b) || live.MeratHeld.SearchProducts.Count > 0, 60 * 5);
                await frames(45);
                Shot($"{modeTag}_merat_search.png");

                // 3. Avatar callbacks: drag turn, wheel zoom, skin color, pose
                float zBefore = mm.Avatar?.Angle.Z ?? 0f;
                Check("avatar mouse down", mm.OnCallback("OnAvatarMouseDown", new object[] { 1 }));
                Check("avatar mouse move", mm.OnCallback("OnAvatarMouseMove", new object[] { 80, 0, 1 }));
                Check("avatar mouse wheel", mm.OnCallback("OnAvatarMouseWheel", new object[] { 1 }));
                Check("avatar mouse up dropped", !mm.OnCallback("OnAvatarMouseUp", System.Array.Empty<object>()));
                Check("avatar skin color", mm.OnCallback("OnAvatarSkinColor", new object[] { 0xFFE0B896u, 0xFFC09876u }));
                Check("avatar click pose", mm.OnCallback("OnAvatarClickPose", new object[] { 2 }));
                Check("avatar rotated", mm.Avatar != null && mm.Avatar.Angle.Z != zBefore);
                Check("avatar pose set", mm.AvatarPose == 2);
                Check("avatar skin set", mm.AvatarSkinColor == (0xFFE0B896u, 0xFFC09876u));
                await frames(45);
                Shot($"{modeTag}_merat_avatar.png");

                if (full)
                {
                    // 4. Buy a cheap premium item if available (via bill dialog confirm)
                    mm.ChangeTab(1);
                    await frames(30);
                    var buyable = live.MeratHeld.Premium.Concat(live.MeratHeld.SearchProducts)
                        .FirstOrDefault(p => p is { Kind: 0, Premium: { Currency: 1, SalePrice: > 0 and <= 5000 } m }
                            && !Ms2.Ui.Shop.MeratProductRules.HasLimit(m));
                    if (buyable != null)
                    {
                        Ms2.Net.Packets.MeretMarketPacket buyAns = null;
                        Action<Ms2.Net.Packets.MeretMarketPacket> onBuy = p => buyAns ??= p;
                        live.MeretMarketReceived += onBuy;
                        bool billOpened = mm.OpenBuyBill(new[] { (buyable, 0L, 1) }, 1, 1);
                        await frames(30);
                        Shot($"{modeTag}_merat_bill.png");
                        if (billOpened && hud.MarketBillDialog is { } bill)
                        {
                            bill.ClickBuy();
                            await until(() => buyAns != null, 60 * 5);
                            await frames(30);
                        }
                        live.MeretMarketReceived -= onBuy;
                        GD.Print($"live: combat markets buy: product={buyable.Key.PremiumId} price={buyable.Premium.SalePrice} billOpened={billOpened} answer={(buyAns != null ? $"0x{buyAns.Mode:x2}" : "none")}");
                        Shot($"{modeTag}_merat_buy.png");
                        while (hud.ShownBoxScripted() is { } b) { hud.BagBoxAnswerScripted(b, 0, b.Extra ?? ""); await frames(15); }
                    }
                    else GD.Print("live: combat markets buy: no cheap unlimited premium item found in held lists");

                    // 5. Spawn + compose a blank advanced music score (35100028, rarity 2), then register + cancel + remove
                    var blankScore = live.Items.All.FirstOrDefault(i => i.Id == 35100028 && string.IsNullOrEmpty(i.MusicWriter));
                    if (blankScore == null)
                    {
                        hud.SubmitChatLine("/item 35100028 -r 2");
                        await until(() => live.Items.All.Any(i => i.Id == 35100028 && string.IsNullOrEmpty(i.MusicWriter)), 60 * 5);
                        await frames(15);
                        blankScore = live.Items.All.FirstOrDefault(i => i.Id == 35100028 && string.IsNullOrEmpty(i.MusicWriter));
                    }
                    if (blankScore != null)
                    {
                        string mml = "t120cdefg";
                        int lengthMs = (int)Ms2.Ui.Hud.MmlScore.EndOfText(mml, 0, 0, 0);
                        var draft = new Ms2.Ui.Hud.ScoreDraft { ItemUid = blankScore.Uid, Length = lengthMs, Instrument = 1, Title = "MarketTestScore", Mml = mml };
                        live.Send(Ms2.Net.Packets.PlayInstrumentRequest.Compose(draft.ToStream()));
                        await until(() => live.Items.All.Any(i => i.Uid == blankScore.Uid && !string.IsNullOrEmpty(i.MusicWriter)), 60 * 5);
                        await frames(20);
                        GD.Print($"live: combat markets compose: uid={blankScore.Uid} lengthMs={lengthMs} composed={live.Items.All.Any(i => i.Uid == blankScore.Uid && !string.IsNullOrEmpty(i.MusicWriter))}");
                    }
                    var reg = hud.OpenMeratMarketRegister();
                    Check("meret register opens", reg != null && !reg.IsClosed);
                    await frames(30);
                    Shot($"{modeTag}_merat_register.png");
                    if (reg != null && reg.Items.Count > 0)
                    {
                        Ms2.Net.Packets.MeratProduct regProd = null;
                        Action<Ms2.Net.Packets.MeratProduct> onReg = p => regProd ??= p;
                        live.MeratHeld.Registered += onReg;
                        reg.OnCallback("OnChangeSelectedIndex", new object[] { 0, false, reg.Host.Obj() });
                        await frames(15);
                        var target = reg.Items[0];
                        reg.OnCallback("OnClickRegister", new object[] { reg.Host.Obj(("itemGUID", target.Uid.ToString())), 0, 50u, "testscore", "test market score", false });
                        await frames(20);
                        if (hud.ShownBoxScripted() is { } termsBox) hud.BagBoxAnswerScripted(termsBox, 0, termsBox.Extra ?? "");
                        await until(() => regProd != null, 60 * 5);
                        await frames(30);
                        live.MeratHeld.Registered -= onReg;
                        GD.Print($"live: combat markets register: itemUid={target.Uid} registered={(regProd?.Ugc?.Uid ?? 0)}");
                        reg.CloseAtOnce();
                        await frames(15);

                        mm.ChangeTab(4);
                        await frames(45);
                        Shot($"{modeTag}_merat_myshop.png");

                        if (regProd?.Ugc is { Uid: > 0 } listed)
                        {
                            string oid = $"U_{listed.Uid}";
                            bool stateChanged = false;
                            Action<Ms2.Net.Packets.MeratProduct> onSt = p => { if (p?.Ugc?.Uid == listed.Uid) stateChanged = true; };
                            live.MeratHeld.StateChanged += onSt;
                            mm.OnCallback("onClickStopSale", new object[] { oid, 0 });
                            await frames(15);
                            if (hud.ShownBoxScripted() is { } stopBox) hud.BagBoxAnswerScripted(stopBox, 0, stopBox.Extra ?? "");
                            await until(() => stateChanged, 60 * 5);
                            await frames(20);
                            live.MeratHeld.StateChanged -= onSt;

                            bool removed = false;
                            Action<Ms2.Net.Packets.MeratProduct> onRem = p => { if (p?.Ugc?.Uid == listed.Uid) removed = true; };
                            live.MeratHeld.Removed += onRem;
                            mm.OnCallback("onClickRemove", new object[] { oid, 0 });
                            await frames(15);
                            if (hud.ShownBoxScripted() is { } remBox) hud.BagBoxAnswerScripted(remBox, 0, remBox.Extra ?? "");
                            await until(() => removed, 60 * 5);
                            await frames(20);
                            live.MeratHeld.Removed -= onRem;
                            GD.Print($"live: combat markets myshop cleanup: uid={listed.Uid} stopped={stateChanged} removed={removed}");
                        }
                    }
                    else
                    {
                        GD.Print($"live: combat markets register: candidates={(reg?.Items.Count ?? 0)}");
                        reg?.CloseAtOnce();
                    }
                }
                else
                {
                    var reg = hud.OpenMeratMarketRegister();
                    Check("meret register opens", reg != null && !reg.IsClosed);
                    await frames(30);
                    Shot($"{modeTag}_merat_register.png");
                    reg?.CloseAtOnce();
                }

                mm.CloseAtOnce();
                await frames(20);

                // 6. Blueprint Market open + search
                var bp = hud.OpenBlueprintMarket();
                Check("blueprint market opens", bp != null && !bp.IsClosed);
                await frames(15);
                bp.Tick();
                await until(() => live.MeretMarketLast.ContainsKey(0x1c), 60 * 5);
                await frames(45);
                Shot($"{modeTag}_blueprint_market.png");
                bp.SearchText("house");
                await frames(15);
                bp.Tick();
                await frames(60);
                Shot($"{modeTag}_blueprint_search.png");
                bp.CloseAtOnce();
                await frames(15);

                GD.Print($"live: combat markets ({modeTag}): modes={string.Join(" ", live.MeretMarketLast.Keys.Order().Select(k => $"0x{k:x2}"))} faults={live.PacketFaults}");
                Check($"markets ({modeTag}) zero packet faults", live.PacketFaults == 0);
                continue;
            }
            if (step == "merat4")      // merat4: the meret market's banner link, designers' terms box, item boxes and preview panels, one shot each
            {
                Check("meret market opens", hud.OpenWindowScripted("meratmarket"));
                var mm = hud.MeratMarketDialog;
                Check("meret market dialog active", mm != null && !mm.IsClosed);
                await until(() => live.MeretMarketLast.ContainsKey(0x65) || live.MeretMarketLast.ContainsKey(0x16), 60 * 6);
                await frames(60);
                Shot("merat4_home.png");

                static int ItemOf(Ms2.Net.Packets.MeratProduct p) => p.Ugc?.ItemId ?? p.Premium?.ItemId ?? 0;

                // Banner link kind 3 to the designers' tab; the terms box only shows in region 1 data, so the proof forces it.
                var region = mm.Region;
                mm.Region = () => 1;
                mm.ResetUgcTermsAgreed();
                mm.OpenBanner(3, "designers");
                await frames(45);
                var terms = hud.ShownBoxScripted();
                GD.Print($"live: combat merat4 banner: tab designers terms box={(terms != null)} region data={region()}");
                Check("merat4 banner opens the designers' terms box", terms != null);
                Shot("merat4_banner_terms.png");
                if (terms != null) { hud.BagBoxAnswerScripted(terms, 0, terms.Extra ?? ""); await frames(30); }
                mm.Region = region;
                Check("merat4 terms agreed", mm.UgcTermsAgreed);
                await frames(45);
                Shot("merat4_designers.png");
                await until(() => live.MeratHeld.Premium.Count + live.MeratHeld.Second.Count > 0, 60 * 5);
                foreach (var p in live.MeratHeld.Premium.Concat(live.MeratHeld.Second))
                    GD.Print($"live: combat merat4 designers product: kind={p.Kind} item={ItemOf(p)} ugc={(p.Ugc?.Uid ?? 0)} blueprint={(p.Ugc?.Blueprint != null)} look={(p.Ugc?.Look?.Url ?? "")}");

                // Register a composed score: the register item box, the music preview, the remove item box.
                var blankScore = live.Items.All.FirstOrDefault(i => i.Id == 35100028 && string.IsNullOrEmpty(i.MusicWriter));
                if (blankScore == null)
                {
                    hud.SubmitChatLine("/item 35100028 -r 2");
                    await until(() => live.Items.All.Any(i => i.Id == 35100028 && string.IsNullOrEmpty(i.MusicWriter)), 60 * 5);
                    await frames(15);
                    blankScore = live.Items.All.FirstOrDefault(i => i.Id == 35100028 && string.IsNullOrEmpty(i.MusicWriter));
                }
                if (blankScore != null)
                {
                    string mml = "t120cdefg";
                    int lengthMs = (int)Ms2.Ui.Hud.MmlScore.EndOfText(mml, 0, 0, 0);
                    var draft = new Ms2.Ui.Hud.ScoreDraft { ItemUid = blankScore.Uid, Length = lengthMs, Instrument = 1, Title = "MarketTestScore", Mml = mml };
                    live.Send(Ms2.Net.Packets.PlayInstrumentRequest.Compose(draft.ToStream()));
                    await until(() => live.Items.All.Any(i => i.Uid == blankScore.Uid && !string.IsNullOrEmpty(i.MusicWriter)), 60 * 5);
                    await frames(20);
                }
                // Music scores list only with UGCMarketMusicScore (0xa9), off in KR data (level 99): the proof forces it on, labelled in the log.
                var featureByName = mm.Model.FeatureEnabledByName;
                if (featureByName != null) mm.Model.FeatureEnabledByName = n => n == "UGCMarketMusicScore" || featureByName(n);
                {
                    var sd = mm.Model.Tables.Items.Get(35100028);
                    foreach (var sc in live.Items.All.Where(i => i.Id == 35100028))
                        GD.Print($"live: combat merat4 score: uid={sc.Uid} rarity={sc.Rarity} music={sc.HasMusic} writer={sc.MusicWriter.Length > 0} state={sc.MusicState} uses={sc.RemainUses}/{sd?.MusicPlayCount} listable={sd?.EnableRegisterMeratMarket} feature 0xa9={mm.Feature(0xa9)} account={live.OwnAccountId}");
                }
                var reg = hud.OpenMeratMarketRegister();
                await until(() => reg == null || reg.Items.Count > 0, 60 * 3);
                await frames(15);
                Ms2.Net.Packets.MeratProduct regProd = null;
                int regIndex = reg == null ? -1 : reg.Items.FindIndex(i => i.Data is { IsScoreItem: true });
                if (reg != null && regIndex >= 0)
                {
                    Action<Ms2.Net.Packets.MeratProduct> onReg = p => regProd ??= p;
                    live.MeratHeld.Registered += onReg;
                    reg.OnCallback("OnChangeSelectedIndex", new object[] { regIndex, false, reg.Host.Obj() });
                    await frames(15);
                    var target = reg.Items[regIndex];
                    reg.OnCallback("OnClickRegister", new object[] { reg.Host.Obj(("itemGUID", target.Uid.ToString())), regIndex, (uint)reg.Model.Tables.UgcShopSaleDay, "testscore", "test market score", false });
                    await frames(20);
                    if (hud.ShownBoxScripted() is { } regTerms) hud.BagBoxAnswerScripted(regTerms, 0, regTerms.Extra ?? "");
                    await until(() => regProd != null, 60 * 5);
                    live.MeratHeld.Registered -= onReg;
                    await frames(45);
                    var regBox = hud.ShownBoxScripted();
                    GD.Print($"live: combat merat4 register: itemUid={target.Uid} registered={(regProd?.Ugc?.Uid ?? 0)} item box={(regBox != null)}");
                    Check("merat4 register shows the item box", regBox != null);
                    Shot("merat4_itembox_register.png");
                    if (regBox != null) { hud.BagBoxAnswerScripted(regBox, 0, regBox.Extra ?? ""); await frames(15); }
                }
                else GD.Print($"live: combat merat4 register: candidates={(reg?.Items.Count ?? 0)} scores=0");
                reg?.CloseAtOnce();
                await frames(15);

                if (regProd?.Ugc is { Uid: > 0 } listed)
                {
                    mm.ChangeTab(4);
                    await frames(45);
                    mm.PreviewProduct(regProd);
                    await frames(60);
                    GD.Print($"live: combat merat4 preview music: uid={listed.Uid} index={mm.PreviewIndex} kind={mm.PreviewKind}");
                    Check("merat4 music preview kind 5", mm.PreviewKind == 5);
                    Shot("merat4_preview_music.png");

                    string oid = $"U_{listed.Uid}";
                    bool stateChanged = false;
                    Action<Ms2.Net.Packets.MeratProduct> onSt = p => { if (p?.Ugc?.Uid == listed.Uid) stateChanged = true; };
                    live.MeratHeld.StateChanged += onSt;
                    mm.OnCallback("onClickStopSale", new object[] { oid, 0 });
                    await frames(15);
                    if (hud.ShownBoxScripted() is { } stopBox) hud.BagBoxAnswerScripted(stopBox, 0, stopBox.Extra ?? "");
                    await until(() => stateChanged, 60 * 5);
                    live.MeratHeld.StateChanged -= onSt;
                    await frames(30);
                    while (hud.ShownBoxScripted() is { } b) { hud.BagBoxAnswerScripted(b, 0, b.Extra ?? ""); await frames(15); }

                    bool removed = false;
                    Action<Ms2.Net.Packets.MeratProduct> onRem = p => { if (p?.Ugc?.Uid == listed.Uid) removed = true; };
                    live.MeratHeld.Removed += onRem;
                    mm.OnCallback("onClickRemove", new object[] { oid, 0 });
                    await frames(15);
                    if (hud.ShownBoxScripted() is { } remAsk) hud.BagBoxAnswerScripted(remAsk, 0, remAsk.Extra ?? "");
                    await until(() => removed, 60 * 5);
                    live.MeratHeld.Removed -= onRem;
                    await frames(45);
                    var remBox = hud.ShownBoxScripted();
                    GD.Print($"live: combat merat4 remove: uid={listed.Uid} stopped={stateChanged} removed={removed} item box={(remBox != null)}");
                    Check("merat4 remove shows the item box", remBox != null);
                    Shot("merat4_itembox_remove.png");
                    if (remBox != null) { hud.BagBoxAnswerScripted(remBox, 0, remBox.Extra ?? ""); await frames(15); }
                }

                mm.Model.FeatureEnabledByName = featureByName;

                // The blueprint preview: a listed blueprint product (the designers' tab), else a synthetic one on the equip item (labelled in the log).
                var bpProd = live.MeratHeld.Premium.Concat(live.MeratHeld.Second).Concat(live.MeratHeld.BlueprintProducts).Concat(live.MeratHeld.SearchProducts).FirstOrDefault(p => p is { Kind: 1, Ugc.Blueprint: not null });
                bool synthetic = bpProd == null;
                bpProd ??= new Ms2.Net.Packets.MeratProduct
                {
                    Kind = 1,
                    Key = new Ms2.Net.Packets.MeratKey(0, 9_000_001),
                    Ugc = new Ms2.Net.Packets.MeratUgcProduct
                    {
                        Uid = 9_000_001, ItemId = live.MeratHeld.Second.Select(ItemOf).FirstOrDefault(), Price = 100, Title = "blueprint", SellerName = "designer",
                        User = new Ms2.Net.Packets.MeratUgcUser(0, 1, 2, "", "designer"),
                        Look = new Ms2.Net.Packets.UgcLook { Url = "/blueprint/2025/0101/proof.png" },
                        Blueprint = new Ms2.Net.Packets.MeratBlueprint(9_001_001, 4, 4, 4, 0, 0, 1, 2, "blueprint"),
                    },
                };
                mm.PreviewProduct(bpProd);
                await frames(60);
                GD.Print($"live: combat merat4 preview blueprint: synthetic={synthetic} uid={bpProd.Ugc.Uid} feature 0xec={mm.Feature(0xec)} index={mm.PreviewIndex} kind={mm.PreviewKind}");
                Shot("merat4_preview_blueprint.png");

                // The equip preview: banner kind 3 to the premium tab, then the first premium product the player can wear.
                mm.OpenBanner(3, "premium");
                await until(() => live.MeratHeld.Premium.Any(p => p.Kind == 0), 60 * 5);
                await frames(45);
                var equip = live.MeratHeld.Premium.FirstOrDefault(p => p.Kind == 0 && mm.Model.Tables.Items.Get(ItemOf(p)) is { IsScoreItem: false, IsEquipItem: true });
                // The fork seed lists no wearable premium product: fall back to a designer's equip item as a plain UGC product (labelled in the log).
                bool equipSynthetic = equip == null;
                int equipItem = live.MeratHeld.Second.Concat(live.MeratHeld.Premium).Select(ItemOf)
                    .Where(i => mm.Model.Tables.Items.Get(i) is { IsScoreItem: false, IsEquipItem: true })
                    .OrderBy(i => i / 1_000_000 == 13 ? 1 : 0).FirstOrDefault();
                if (equip == null && equipItem != 0)
                    equip = new Ms2.Net.Packets.MeratProduct
                    {
                        Kind = 1,
                        Key = new Ms2.Net.Packets.MeratKey(0, 9_000_002),
                        Ugc = new Ms2.Net.Packets.MeratUgcProduct
                        {
                            Uid = 9_000_002, ItemId = equipItem, Price = 100, Title = "outfit", SellerName = "designer",
                            User = new Ms2.Net.Packets.MeratUgcUser(0, 1, 2, "", "designer"),
                        },
                    };
                if (equip != null) { mm.PreviewProduct(equip); await frames(60); }
                GD.Print($"live: combat merat4 preview equip: synthetic={equipSynthetic} tab={mm.Tab} premium products={live.MeratHeld.Premium.Count} item={(equip == null ? 0 : ItemOf(equip))} index={mm.PreviewIndex} kind={mm.PreviewKind}");
                Check("merat4 equip preview on a model", equip != null && mm.PreviewKind is 0 or 1);
                Shot("merat4_preview_equip.png");

                mm.CloseAtOnce();
                await frames(20);
                GD.Print($"live: combat merat4: modes={string.Join(" ", live.MeretMarketLast.Keys.Order().Select(k => $"0x{k:x2}"))} faults={live.PacketFaults}");
                Check("merat4 zero packet faults", live.PacketFaults == 0);
                continue;
            }
            if (step == "meratav")      // meratav: the meret market preview's five avatars (the player, the other gender's body, the cube, the ridee, the pet), one shot each, the switch cost and the per-frame allocation while the preview is open
            {
                Check("meret market opens", hud.OpenWindowScripted("meratmarket"));
                var mm = hud.MeratMarketDialog;
                Check("meret market dialog active", mm != null && !mm.IsClosed);
                await until(() => live.MeretMarketLast.ContainsKey(0x65) || live.MeretMarketLast.ContainsKey(0x16), 60 * 6);
                await frames(60);
                var t = mm.Model.Tables;
                int gender = mm.Model.Player.Gender, job = mm.Model.Player.JobGroup;
                // the item ids of the data's item files (the list, no file read), each path's first previewable item
                var ids = MeratAvatarItemIds(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir));
                int Pick(Func<Ms2.Ui.Items.ItemData, bool> want) =>
                    ids.FirstOrDefault(i => t.Items.Get(i) is { DoNotPreview: 0 } d && want(d));
                static bool Cloth(int id) => id / 100000 is 113 or 114 or 115 or 116 or 112;
                int own = Pick(d => d.IsEquipItem && Cloth(d.Id) && d.GenderLimit == gender && d.RecommendJobs.Count == 0);
                int other = Pick(d => d.IsEquipItem && Cloth(d.Id) && d.GenderLimit == 1 - gender && d.RecommendJobs.Count == 0);
                int install = Pick(d => d.IsInstallItem);
                int ride = Pick(d => d.IsRideItem && d.RideeId > 0);
                int pet = Pick(d => d.IsPetItem && t.Pets.Find((uint)d.PetId) != null);
                GD.Print($"live: combat meratav picks: gender={gender} job={job} own={own} other={other} install={install} ride={ride} pet={pet} (stand-in products, the fork seed lists none of these)");
                static MeratProduct Premium(int item) => new()
                {
                    Kind = 0, Key = new MeratKey(90_000_101, 0),
                    Premium = new MeratPremiumProduct { Id = 90_000_101, Type = 8, ItemId = item, Grade = 1, Currency = 1, Price = 100, SalePrice = 100, JobFlags = 0xfff },
                };
                static MeratProduct Set(int item)
                {
                    var p = new MeratPremiumProduct { Id = 90_000_102, Type = 3, JobFlags = 0xfff };
                    p.LimitProducts.Add(new MeratPremiumProduct { ItemId = item });
                    return new MeratProduct { Kind = 0, Key = new MeratKey(90_000_102, 0), Premium = p };
                }
                // the main thread's allocation per frame over n frames
                async Task<long> PerFrame(int n)
                {
                    await frames(5);
                    long a0 = GC.GetAllocatedBytesForCurrentThread();
                    await frames(n);
                    return (GC.GetAllocatedBytesForCurrentThread() - a0) / n;
                }
                string State(string what)
                {
                    var v = hud.MeratPreviewViewsScripted;
                    var cam = mm.Camera;
                    string s = $"live: combat meratav {what}: preview={mm.PreviewIndex} kind={mm.PreviewKind} model={mm.ModelIndex} shown={(v?.Shown ?? -2)} "
                        + $"node={(v?.ViewOf(mm.ModelIndex)?.GetType().Name ?? "none")} camera={(cam == null ? "none" : $"kind {cam.AvatarKind} far {cam.Farthest} near {cam.Closest} steps {cam.StepsDone}/{cam.Steps} angle {cam.Angle} scale {cam.Scale:F3}")} "
                        + $"angle={mm.ControlOf(mm.ModelIndex)?.Angle.Z}";
                    GD.Print(s);
                    return v?.ViewOf(mm.ModelIndex)?.GetType().Name ?? "none";
                }

                Check("meratav player's equip picked", own != 0);
                if (own != 0) { mm.PreviewProduct(Premium(own)); await frames(60); }
                Check("meratav player: an AvatarView on index 0", State("player") == "AvatarView" && mm.ModelIndex == 0);
                Shot("meratav_player.png");
                long shownAlloc = await PerFrame(120);

                if (other != 0) { mm.PreviewProduct(Premium(other)); await frames(60); }
                Check("meratav other gender: the other body on index 1", State("other gender") == "AvatarView" && mm.ModelIndex == 1
                    && mm.MyAvatarPreview?.Items.Any(i => i.ItemId == other) == true && mm.AvatarPreview?.Items.Any(i => i.ItemId == other) != true);
                {
                    // CreatePreviewAvatar(nGender, 10000): the constants' default items alone (no starter clothes, no weapons),
                    // the char camera 220 from a target 70 up
                    var body = hud.MeratPreviewViewsScripted?.ViewOf(1) as Ms2Godot.Ui.AvatarView;
                    var defaults = mm.OtherBodyItemIds();
                    GD.Print($"live: combat meratav other body: defaults=[{string.Join(",", defaults)}] hair={body?.BuiltItemIn(Ms2.Net.Packets.EquipSlot.HR)} "
                        + $"face={body?.BuiltItemIn(Ms2.Net.Packets.EquipSlot.FA)} rh={body?.RightHandItem} distance={body?.CameraDistance:F1} target={body?.CameraTargetHeight:F1}");
                    Check("meratav other body: the constants' hair, no weapon", body != null && defaults.Count > 0
                        && body.BuiltItemIn(Ms2.Net.Packets.EquipSlot.HR) == defaults[0] && body.RightHandItem == 0);
                    Check("meratav other body: the char camera (220 out, 70 up)", body != null
                        && Math.Abs(body.CameraDistance - 220f) < 1f && Math.Abs(body.CameraTargetHeight - 70f) < 0.01f);
                }
                Shot("meratav_other_gender.png");

                if (install != 0) { mm.PreviewProduct(Premium(install)); await frames(60); }
                Check("meratav install: the cube on index 2", State("install") == "CubeAvatarView" && mm.ModelIndex == 2 && mm.CubeItem?.Id == install);
                {
                    // m_camCube: the eye UgcshopCubeCameraPos (420, 0, 350) from the target, about 547 out
                    var cube = hud.MeratPreviewViewsScripted?.ViewOf(2) as Ms2Godot.Ui.CubeAvatarView;
                    GD.Print($"live: combat meratav cube camera: distance={cube?.CameraDistance:F1} preset={mm.Camera?.EyeDistance:F1}");
                    Check("meratav cube: the cube camera preset's distance", cube != null && mm.Camera is { AvatarKind: 2 } cc
                        && Math.Abs(cube.CameraDistance - cc.EyeDistance) < 1f);
                }
                Shot("meratav_cube.png");

                if (ride != 0) { mm.PreviewProduct(Premium(ride)); await frames(90); }
                Check("meratav ride: the player rides on index 0, two steps in", State("ride") == "AvatarView" && mm.ModelIndex == 0 && mm.Camera?.StepsDone == 2);
                Shot("meratav_ride.png");

                if (pet != 0) { mm.PreviewBundle(Set(pet)); await frames(60); }
                Check("meratav pet in a set: the pet on index 4", State("pet") == "PetAvatarView" && mm.ModelIndex == 4 && mm.PetItem?.Id == pet);
                Shot("meratav_pet.png");

                // the radio to the ridee: nothing in this path gives it an object (the model view shows nothing)
                mm.OnCallback("OnChangeModel", new object[] { 3 });
                await frames(30);
                Check("meratav ridee: no object, no view", State("ridee") == "none" && hud.MeratPreviewViewsScripted?.Shown == -1);
                Shot("meratav_ridee.png");
                long emptyAlloc = await PerFrame(120);

                // back through the radio: each kept view attaches again, none is built again
                foreach (int i in new[] { 0, 1, 2, 4 })
                {
                    mm.OnCallback("OnChangeModel", new object[] { i });
                    await frames(20);
                    State($"radio {i}");
                }
                mm.OnCallback("OnChangeModel", new object[] { 0 });
                await frames(20);
                long shownAgain = await PerFrame(120);
                GD.Print($"live: combat meratav alloc per frame: player shown={shownAlloc} again={shownAgain} none shown={emptyAlloc} bytes (whole main thread)");

                mm.CloseAtOnce();
                await frames(20);
                Check("meratav close drops the views", hud.MeratPreviewViewsScripted == null);
                GD.Print($"live: combat meratav: modes={string.Join(" ", live.MeretMarketLast.Keys.Order().Select(k => $"0x{k:x2}"))} faults={live.PacketFaults}");
                Check("meratav zero packet faults", live.PacketFaults == 0);
                continue;
            }
            if (step.StartsWith("achievelink:"))      // achievelink:<trophy id>:<grade>: a click on the trophy's chat link and the window's tooltip (0:1 a complete grade, 0:-1 one in progress)
            {
                var a = step[12..].Split(':');
                GD.Print($"live: combat achieve link {hud.AchieveLinkScripted(int.Parse(a[0]), int.Parse(a[1]))}");
                await frames(30);
                continue;
            }
            if (step.StartsWith("achievereward:"))      // achievereward:<trophy id>: the trophy window's reward button; waits for the start grade to move
            {
                int id = int.Parse(step[14..]);
                int before = live.Achieves.Find(id)?.StartGrade ?? -1;
                Check($"trophy {id}'s reward is asked ({hud.AchieveStateScripted(id)})", hud.AchieveRewardScripted(id));
                await until(() => (live.Achieves.Find(id)?.StartGrade ?? -1) != before, 60 * 10); await frames(60);
                Check($"trophy {id}'s reward is taken ({hud.AchieveStateScripted(id)})", (live.Achieves.Find(id)?.StartGrade ?? -1) != before);
                continue;
            }
            if (step.StartsWith("achieverewards:"))      // achieverewards:<id>+<id>+...+<last id> or achieverewards:auto:<n>: the reward buttons of all but the last pressed in one frame (a spam of claims), then, after the voice line has ended, the last one
            {
                // achieverewards:auto:<n>: the first n+1 trophies of the book whose reward waits
                bool auto = step[15..].StartsWith("auto:");
                int[] ids = null;
                if (auto)
                {
                    if (int.TryParse(step[20..], out int count) && count >= 0)
                        ids = live.Achieves.GetList(0, 0, false, true).Where(t => t.RewardCount > 0).Select(t => t.Id).Take(count + 1).ToArray();
                }
                else
                {
                    var parts = step[15..].Split('+');
                    var parsed = new int[parts.Length];
                    bool ok = true;
                    for (int i = 0; i < parts.Length && ok; i++) ok = int.TryParse(parts[i], out parsed[i]);
                    if (ok) ids = parsed;
                }
                if (ids == null) { Check($"{step}: a trophy id or a count is not a number", false); continue; }
                GD.Print($"live: combat {step}: trophies {string.Join(" ", ids)}");
                if (ids.Length < 2) { Check("two trophies with a reward waiting", false); continue; }
                var burst = ids[..^1]; int last = ids[^1];
                var before = burst.ToDictionary(i => i, i => live.Achieves.Find(i)?.StartGrade ?? -1);
                int asked = 0;
                foreach (int id in burst) if (hud.AchieveRewardScripted(id)) asked++;
                Check($"{burst.Length} trophy rewards asked in one frame ({asked} accepted)", asked == burst.Length);
                // Only a trophy whose reward is a title plays the character's PC_TitleGet line (the title toast); the claim's own
                // System_TrophyReward_Get has its own event. A live run of 6 claims showed 4 title toasts and so 4 voice
                // admissions (1 plays, 3 fail on the event's one instance); the other 2 trophies carry no title.
                await until(() => burst.All(i => (live.Achieves.Find(i)?.StartGrade ?? -1) != before[i]), 60 * 10);
                Check("the burst's rewards are taken", burst.All(i => (live.Achieves.Find(i)?.StartGrade ?? -1) != before[i]));
                await frames(60 * 6);   // the voice line is over (a few seconds)
                int lastBefore = live.Achieves.Find(last)?.StartGrade ?? -1;
                Check($"trophy {last}'s reward is asked after the line ended ({hud.AchieveStateScripted(last)})", hud.AchieveRewardScripted(last));
                await until(() => (live.Achieves.Find(last)?.StartGrade ?? -1) != lastBefore, 60 * 10); await frames(60);
                Check($"trophy {last}'s reward is taken", (live.Achieves.Find(last)?.StartGrade ?? -1) != lastBefore);
                continue;
            }
            if (HarnessSteps.SkipScene(step) is var (maxChapters, nextWait))      // skipscene[:chapters[:wait secs]]: every cut scene chapter skipped as a player does: Esc, the box that asks, its Yes clicked; until none plays
            {
                var cine = live.Cinematic;
                bool Playing() => cine.KeyMode || cine.IsShowing || live.Movie.IsPlaying;
                int skipped = 0; bool clickWorks = true;
                for (int chapter = 0; chapter < maxChapters; chapter++)
                {
                    // the next chapter starts a moment after the answer: wait for it up to the limit, then the scene is over
                    await until(Playing, 60 * (chapter == 0 ? Math.Max(nextWait, 5) : nextWait));
                    if (!Playing()) break;
                    GD.Print($"live: combat {step}: chapter {chapter + 1} plays (cinematic key mode {cine.KeyMode} mode {cine.Mode} id {cine.Id} skip state {cine.SkipState}, movie {live.Movie.IsPlaying})");
                    // a box needs the scene's skip prompt up and fades in over a few seconds: Esc again every 3 s until one is shown, a click earlier is lost
                    for (int tries = 0; tries < 6 && hud.ShownBoxScripted() == null && Playing(); tries++)
                    {
                        hud.Escape();
                        await until(() => hud.ShownBoxScripted() != null, 60 * 3);
                    }
                    var ask = hud.ShownBoxScripted();
                    if (ask == null && !Playing()) { GD.Print($"live: combat {step}: chapter {chapter + 1} ended before its skip box"); continue; }
                    if (ask == null) { Check($"{step}: chapter {chapter + 1} asked the skip box", false); break; }
                    await frames(60);      // the box fades in; its button takes a click only when it is drawn
                    GD.Print($"live: combat {step}: box \"{ask.Msg}\" answered Yes ({(clickWorks ? "click" : "callback")})");
                    bool wasMovie = live.Movie.IsPlaying; int sends = live.Movie.Sends;
                    if (clickWorks) Ms2Godot.Ui.MessageBoxLayer.Instance?.Click(0);
                    else hud.BagBoxAnswerScripted(ask, 0, ask.Extra ?? "");
                    await until(() => hud.ShownBoxScripted() == null, 60 * 3);
                    if (hud.ShownBoxScripted() != null) { GD.Print($"live: combat {step}: the click left the box up, answered through its callback"); hud.BagBoxAnswerScripted(hud.ShownBoxScripted(), 0, ask.Extra ?? ""); await frames(30); }
                    if (wasMovie)
                    {
                        // a cut scene movie stops when the server answers the stop request the Yes sends; none sent = the click did not run the box's answer
                        await frames(30);
                        if (live.Movie.Sends == sends && live.Movie.IsPlaying && clickWorks)
                        {
                            GD.Print($"live: combat {step}: the click sent no stop request, the next chapter answers through the box's callback");
                            clickWorks = false;
                        }
                        await until(() => !live.Movie.IsPlaying, 60 * 15);
                    }
                    skipped++;
                    await frames(30);
                }
                GD.Print($"live: combat {step}: {skipped} chapter(s) skipped, a scene plays now: {Playing()}");
                Check($"{step}: {skipped} chapter(s) skipped and no cut scene plays", !Playing());
                Shot("skipscene_done.png");
                continue;
            }
            if (step.StartsWith("esc:"))      // esc:N: Esc pressed N times, a third of a second apart (the windows a level up opens)
            {
                for (int i = int.Parse(step[4..]); i > 0; i--) { hud.Escape(); await frames(20); }
                continue;
            }
            if (step.StartsWith("keys:"))      // keys:N: the action key pressed N times, a second apart (a talk's Next pages)
            {
                for (int i = int.Parse(step[5..]); i > 0; i--) { await PressActionKey(frames); await frames(60); }
                continue;
            }
            if (step == "esc")      // one Escape press (a talk's Close ESC, as the home entry's realtor talk)
            {
                foreach (bool down in new[] { true, false })
                {
                    Godot.Input.ParseInputEvent(new InputEventKey { Keycode = Godot.Key.Escape, PhysicalKeycode = Godot.Key.Escape, Pressed = down });
                    await frames(2);
                }
                await frames(60);
                continue;
            }
            if (step.StartsWith("aimcell:"))      // aimcell:x y z: the craft's cell made the cell of a target box at the map point
            {
                // PutDownLiftableAction takes the box's cell as GetCellPosition gives it (cut toward zero), which for a box at
                // a negative point is not always the cell the box is drawn in: the player tries the four sides of that cell.
                var c = step[8..].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(float.Parse).ToArray();
                var cell = Ms2.Ui.CubeCell.Position(new System.Numerics.Vector3(c[0], c[1], c[2]));
                var me = FieldPortals.ToMs2(live.OwnPlayer.GlobalPosition);
                var sides = new[] { (150f, 0f), (-150f, 0f), (0f, 150f), (0f, -150f) }
                    .OrderBy(s => new Vector2(cell.X + s.Item1 - (float)me.X, cell.Y + s.Item2 - (float)me.Y).Length());
                bool hit = false;
                foreach (var (sx, sy) in sides)
                {
                    var stand = new Vector3(cell.X + sx, live.OwnPlayer.GlobalPosition.Y, -(cell.Y + sy));
                    float dist = hud.DriveTowardScripted(stand, false);
                    for (int n = 0; n < 60 * 8 && dist > 30; n++) { dist = hud.DriveTowardScripted(stand, false); await frames(1); }
                    hud.DriveEnd();
                    hud.FaceScripted(new Vector3(cell.X, live.OwnPlayer.GlobalPosition.Y, -cell.Y));
                    await frames(30);
                    var got = live.CubeCraft.Current?.Cell;
                    for (int w = 0; w < 3 && got is { } g && g.X == cell.X && g.Y == cell.Y && g.Z != cell.Z; w++)
                    {      // the box a level off the ground: the wheel lifts or lowers the craft, as the player turns it
                        var wheel = new InputEventMouseButton { ButtonIndex = g.Z < cell.Z ? MouseButton.WheelUp : MouseButton.WheelDown, Pressed = true, Position = new Vector2(640, 360) };
                        Input.ParseInputEvent(wheel);
                        await frames(2);
                        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = wheel.ButtonIndex, Pressed = false, Position = wheel.Position });
                        await frames(20);
                        got = live.CubeCraft.Current?.Cell;
                    }
                    GD.Print($"live: combat aimcell {step[8..]}: box cell {cell}, from side {sx} {sy} (distance {dist:F0}, at {FieldPortals.ToMs2(live.OwnPlayer.GlobalPosition)}) the craft's cell {got}");
                    if (got == cell) { hit = true; break; }
                }
                Check($"the craft's cell is the box cell {cell}", hit);
                continue;
            }
            if (step.StartsWith("tombhit:"))      // tombhit:N: a run to another player's standing tomb, the player turned to it, then the attack key N times a second apart
            {
                var tomb = live.remote?.StandingTomb();
                Check("another player's tomb stands in the field", tomb != null);
                if (tomb == null) continue;
                float dist = hud.DriveTowardScripted(tomb.GlobalPosition, false);
                for (int n = 0; n < 60 * 25 && dist > 80 && GodotObject.IsInstanceValid(tomb); n++) { dist = hud.DriveTowardScripted(tomb.GlobalPosition, false); await frames(1); }
                hud.DriveEnd(); await frames(20);
                for (int i = int.Parse(step[8..]); i > 0 && GodotObject.IsInstanceValid(tomb) && tomb.IsInsideTree(); i--)
                {
                    dist = hud.FaceScripted(tomb.GlobalPosition);
                    GD.Print($"live: combat {step}: distance {dist:F0}: {(hud.AttackScripted() ? "cast" : "refused")}");
                    await frames(60);
                }
                Shot("tombhit.png");
                continue;
            }
            if (step.StartsWith("breakhit:"))      // breakhit:N[:secs]: a run to the nearest standing breakable the tag pass hits, faced, the attack key N times a second apart; its states printed as they change for secs (60)
            {
                var arg = step[9..].Split(':');
                var own = FieldPortals.ToMs2(live.OwnPlayer.GlobalPosition);
                Ms2.Ui.BreakableObjects.Marker target = null;
                double best = double.MaxValue;
                foreach (var m in live.Breakables.Sorted)
                {
                    if (!m.Hittable || !m.ReactionArrow || m.State != 2) continue;
                    double dx = m.Position.X - own.X, dy = m.Position.Y - own.Y, dz = m.Position.Z - own.Z, d = dx * dx + dy * dy + dz * dz;
                    if (d < best) { best = d; target = m; }
                }
                Check($"a standing breakable the tag pass hits is in the field ({live.Breakables.Count} breakables)", target != null);
                if (target == null) continue;
                var at = new Vector3((float)target.Position.X, (float)target.Position.Z, -(float)target.Position.Y);
                GD.Print($"live: combat {step}: breakable {target.Name} at {target.Position} size {target.Size} state {target.State}, {System.Math.Sqrt(best):F0} away");
                int lastState = target.State;
                var seen = new System.Collections.Generic.List<int> { lastState };
                void Track()
                {
                    if (target.State == lastState) return;
                    lastState = target.State; seen.Add(lastState);
                    GD.Print($"live: combat {step}: breakable {target.Name} state {lastState} shown {target.Shown} visible {target.Visible}");
                    Shot($"breakhit_state{seen.Count - 1}_{lastState}.png");
                }
                // the run ends at the breakable's side facing the pc's start (half its side + 80 out), not at its centre: a
                // breakable with NxCollision stands in its box (MakeNxBoxController), which the pc walks against or stands on
                double side = System.Math.Min(target.Size.X, target.Size.Y) * 0.5, top = target.Position.Z + target.Size.Z;
                double ox = own.X - target.Position.X, oy = own.Y - target.Position.Y, olen = System.Math.Sqrt(ox * ox + oy * oy);
                if (olen < 1) { ox = 1; oy = 0; olen = 1; }
                double reach = side + 80;
                var stand = new Vector3((float)(target.Position.X + ox / olen * reach), (float)target.Position.Z, -(float)(target.Position.Y + oy / olen * reach));
                float dist = hud.DriveTowardScripted(stand, false);
                for (int n = 0; n < 60 * 25 && dist > 40; n++) { dist = hud.DriveTowardScripted(stand, false); await frames(1); }
                hud.DriveEnd(); await frames(20);
                Shot("breakhit_before.png");
                (double Flat, double Z) Stood()
                {
                    var p = FieldPortals.ToMs2(live.OwnPlayer.GlobalPosition);
                    double sx = p.X - target.Position.X, sy = p.Y - target.Position.Y;
                    return (System.Math.Sqrt(sx * sx + sy * sy), p.Z);
                }
                // a dead pc (a mob on the way) can neither push nor attack: the rest of the step would prove nothing
                Check("the pc is alive at the breakable's side", !live.Me.Dead);
                if (live.Me.Dead) continue;
                var before = Stood();
                GD.Print($"live: combat {step}: at its side {before.Flat:F0} from its centre, z {before.Z:F0} (box {(target.HasBox ? "up" : "none")}, half side {side:F0}, top {top:F0})");
                if (target.HasBox)
                {
                    // a push toward the centre for 1.5 s: the box keeps the pc out (at its side, or on its top)
                    for (int n = 0; n < 90; n++) { hud.DriveTowardScripted(at, false); await frames(1); }
                    hud.DriveEnd(); await frames(20);
                    var pushed = Stood();
                    bool outside = pushed.Flat >= side - 5 || pushed.Z >= top - 5;
                    GD.Print($"live: combat {step}: pushed toward the centre: {pushed.Flat:F0} from it, z {pushed.Z:F0}");
                    Shot("breakhit_pushed.png");
                    Check($"the box keeps the pc out ({pushed.Flat:F0} from the centre, half side {side:F0}, z {pushed.Z:F0}, top {top:F0})", outside);
                }
                for (int i = int.Parse(arg[0]); i > 0 && target.State == 2; i--)
                {
                    dist = hud.FaceScripted(at);
                    GD.Print($"live: combat {step}: distance {dist:F0}: {(hud.AttackScripted() ? "cast" : "refused")}");
                    for (int f = 0; f < 60; f++) { await frames(1); Track(); }
                }
                for (int s = 0, secs = arg.Length > 1 ? int.Parse(arg[1]) : 60; s < 60 * secs; s++) { await frames(1); Track(); }
                Check($"the server broke it (states {string.Join(" ", seen)})", seen.Contains(3) || seen.Contains(4));
                Shot("breakhit_end.png");
                continue;
            }
            // shore:x y z: a run from where the pc stands toward the map point until the body is on water, then back toward the
            // start until it is off the water and 10 frames more: the pc stands on the shore facing away from the water (a
            // faceto: and a move skill's cast after it carry the body onto the water, Player.SkillLeavesForWater)
            if (step.StartsWith("shore:"))
            {
                var c = step[6..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var to = new Vector3(float.Parse(c[0]), float.Parse(c[2]), -float.Parse(c[1]));
                var pc = live.player;
                var back = pc.GlobalPosition;
                string At() => $"{FieldPortals.ToMs2(pc.GlobalPosition)}, state 0x{live.OwnCurStateIdNow:x}, water {pc.OnWater}";
                int n = 0;
                for (; n < 60 * 15 && !pc.OnWater; n++) { hud.DriveTowardScripted(to, false); await frames(1); }
                Check($"shore: on water after {n} frames, at {At()}", pc.OnWater);
                for (n = 0; n < 60 * 10 && pc.OnWater; n++) { hud.DriveTowardScripted(back, false); await frames(1); }
                for (int i = 0; i < 10; i++) { hud.DriveTowardScripted(back, false); await frames(1); }
                hud.DriveEnd();
                await frames(30);
                Check($"shore: off the water after {n} frames, at {At()}", !pc.OnWater && live.OwnCurStateIdNow is not (0x1b or 0x1c));
                continue;
            }
            if (step.StartsWith("faceto:"))      // faceto:x y z: the player turned to the map point where it stands
            {
                var c = step[7..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                hud.FaceScripted(new Vector3(float.Parse(c[0]), float.Parse(c[2]), -float.Parse(c[1])));
                await frames(30);
                continue;
            }
            if (step == "facing")      // the own pc's facing, its target yaw and the own buff list's fixed Z rotation (PCBase::vfunc_21)
            {
                if (live.player != null && GodotObject.IsInstanceValid(live.player))
                    GD.Print($"live: combat facing: rotation z {live.player.FacingRotZ:F1}, target yaw {live.player.TargetRotZ:F1}, fixed z {Player.OwnFixedZRotation():F1}");
                continue;
            }
            if (step.StartsWith('~') && int.TryParse(step.AsSpan(1), out int waitSecs))      // ~N: N seconds
            {
                await frames(60 * waitSecs);
                continue;
            }
            if (step == "quests")      // the quest records not yet rewarded, the talkable npcs and the server npcs of the field
            {
                foreach (var q in live.Quests.All.Where(q => q.State != 2).OrderBy(q => q.Id))
                    GD.Print($"live: combat quests: {q.Id} state {q.State} tracked {q.Tracked} progress [{string.Join(" ", q.Progress ?? System.Array.Empty<long>())}]");
                GD.Print($"live: combat quests: field {live.FieldId}, talk npcs {string.Join(" ", live.TalkNpcs.Select(x => x.Row.Id).Distinct().OrderBy(x => x))}, server npcs {string.Join(" ", FieldServerNpcs().Where(Alive).Select(x => x.Row.Id).Distinct().OrderBy(x => x))}, interact objects {string.Join(" ", live.InteractObjects?.All.Select(x => $"{x.RowId}/{x.State}").Distinct() ?? Enumerable.Empty<string>())}");
                continue;
            }
            if (step.StartsWith("interact:"))      // interact:<interact id>: the own pc put at the nearest ready field interact object of that id (no walk), then the action key; the cast and its end are waited for
            {
                int id = int.Parse(step[9..]);
                Ms2.Ui.LiveInteractObject o = null;
                // ready: a used object is Normal (0) for its row's Time.Reset, then Reactable (1) again (the server's React), so the
                // step repeated walks a field's set for a count condition; a gathering object keeps its state (each character is
                // timed apart), so for it the step's own 32 s list of its uses stands in
                bool Ready(Ms2.Ui.LiveInteractObject x) => x.Kind == Ms2.Net.Packets.InteractObjectMessage.KindGathering
                    ? !(interactUsedAt.TryGetValue(x, out long at) && (long)Time.GetTicksMsec() - at < 32000)
                    : x.State == 1;
                // the field's objects read on each try: a field move during the wait makes new ones
                await until(() => live.player != null && GodotObject.IsInstanceValid(live.player) && (o = live.InteractObjects?.All.Where(x => x.RowId == id && Ready(x))
                    .OrderBy(x => FieldBuilder.ToGodotPoint(x.Position).DistanceSquaredTo(live.player.GlobalPosition)).FirstOrDefault()) != null, 60 * 20);
                var io = live.InteractObjects;
                Check($"{step}: a ready object of the row in the field ({o?.Name}, state {o?.State}; {io?.All.Count(x => x.RowId == id) ?? 0} of the row, {io?.All.Count(x => x.RowId == id && !Ready(x)) ?? 0} on their reset)", o != null);
                if (o == null || io == null) continue;
                live.player.GlobalPosition = FieldBuilder.ToGodotPoint(o.Position) + new Vector3(0, 5, 0);
                live.player.Velocity = Vector3.Zero;
                await frames(90);
                int sends = live.InteractSends;
                await PressActionKey(frames);
                await until(() => io.IsCasting || live.InteractSends > sends, 60 * 3);
                bool started = io.IsCasting || live.InteractSends > sends;
                if (started && o.Kind == Ms2.Net.Packets.InteractObjectMessage.KindGathering)
                {
                    long used = (long)Time.GetTicksMsec();
                    foreach (var old in interactUsedAt.Where(kv => used - kv.Value >= 32000).Select(kv => kv.Key).ToList()) interactUsedAt.Remove(old);
                    interactUsedAt[o] = used;
                }
                // the body's animation is sampled every 15 frames while the bar runs: it must not fall back to the idle one before the end
                // (GitHub issue #76); a shot at the first sample, then every 60 frames
                int bar = 0, idleInBar = 0;
                var anims = new System.Collections.Generic.List<string>();
                while (io.IsCasting && bar < 60 * 15)
                {
                    await frames(15);
                    bar += 15;
                    string cur = live.player.CurrentAnim;
                    if (io.IsCasting)
                    {
                        if (!anims.Contains(cur)) anims.Add(cur);
                        if (cur != null && cur.StartsWith("Idle", StringComparison.OrdinalIgnoreCase)) idleInBar++;
                        if (bar == 15 || bar % 60 == 0) Shot($"interact_{id}_bar{bar}.png");
                    }
                }
                GD.Print($"live: combat {step}: the bar ran {bar} frames, animations {string.Join(" ", anims)}, idle samples {idleInBar}");
                Check($"{step}: no idle animation while the bar runs ({idleInBar} idle samples of {bar / 15})", idleInBar == 0);
                await frames(120);
                Check($"{step}: the action key used it ({live.InteractSends - sends} send(s))", started);
                LogInteract(step, o);
                Shot($"interact_{id}.png");
                continue;
            }
            if (step.StartsWith("reactable:"))      // reactable:<interact id>[:<name prefix>]: the own pc put at the nearest field interact mesh of that id (and name) whose reactable model draws apart (no use); the server's state and the model drawn checked, with a shot
            {
                var rargs = step[10..].Split(':');
                int id = int.Parse(rargs[0]);
                string prefix = rargs.Length > 1 ? rargs[1] : "";
                var io = live.InteractObjects;
                Ms2.Ui.LiveInteractObject o = null;
                await until(() => live.player != null && Field.Active?.Interacts is { } d && (o = io?.All.Where(x => x.RowId == id && x.Name.StartsWith(prefix, StringComparison.Ordinal) && d.ShownReactable(x.Entity) != null)
                    .OrderBy(x => FieldBuilder.ToGodotPoint(x.Position).DistanceSquaredTo(live.player.GlobalPosition)).FirstOrDefault()) != null, 60 * 20);
                Check($"{step}: an object of the row with a reactable model ({o?.Name}, state {o?.State})", o != null);
                if (o == null) continue;
                live.player.GlobalPosition = FieldBuilder.ToGodotPoint(o.Position) + new Vector3(0, 5, 0);
                live.player.Velocity = Vector3.Zero;
                await frames(120);
                var draws = Field.Active?.Interacts;
                LogInteract(step, o);
                bool reactable = draws?.ShownReactable(o.Entity) == true;
                Check($"{step}: state {o.State} draws the {(o.State == 1 ? "reactable" : "own")} model (reactable drawn {reactable}, asset B set {o.ShowsAssetB})",
                      o.State == 2 ? draws?.Drawn(o) == false : reactable == (o.State == 1));
                if (draws?.Collision(o.Entity) is { } col)
                    Check($"{step}: the NIF collision is the {(o.ShowsAssetB ? "reactable" : "own")} model's (own shapes in the world {col.A?.Body.CollisionLayer > 0}, reactable {col.B?.Body.CollisionLayer > 0})",
                          col.OnB == o.ShowsAssetB && (col.A == null || col.A.Body.CollisionLayer > 0 != o.ShowsAssetB) && (col.B == null || col.B.Body.CollisionLayer > 0 == o.ShowsAssetB));
                else GD.Print($"live: combat {step}: no swapped NIF collision (neither model has PhysX shapes)");
                Shot($"reactable_{id}_state{o.State}.png");
                continue;
            }
            if (step.StartsWith("telescope:"))      // telescope:<interact id>: the own pc put at the nearest telescope of that id, the action key; its view checked, then Esc skips it
            {
                int id = int.Parse(step[10..]);
                var io = live.InteractObjects;
                Ms2.Ui.LiveInteractObject o = null;
                await until(() => live.player != null && (o = io?.All.Where(x => x.RowId == id && x.Kind == Ms2.Net.Packets.InteractObjectMessage.KindTelescope)
                    .OrderBy(x => FieldBuilder.ToGodotPoint(x.Position).DistanceSquaredTo(live.player.GlobalPosition)).FirstOrDefault()) != null, 60 * 20);
                Check($"{step}: the telescope in the field ({o?.Name})", o != null);
                if (o == null) continue;
                live.player.GlobalPosition = FieldBuilder.ToGodotPoint(o.Position) + new Vector3(0, 5, 0);
                live.player.Velocity = Vector3.Zero;
                await frames(90);
                Shot("telescope_before.png");
                // the field's fog as the load set it (ms2_fog's z, the camera bias, moves with the camera)
                string FogNow() => triggerFieldOf(live)?.FogShown ?? "no field";
                string fogBefore = FogNow();
                await PressActionKey(frames);
                await until(() => o.TelescopeActive, 60 * 5);
                var cine = live.Cinematic;
                var cams = o.TelescopeEntity != null ? string.Join(",", Ms2.Ui.LiveInteractObjects.TelescopeCameraIds(o.TelescopeEntity)) : "none";
                GD.Print($"live: combat {step}: found {o.TelescopeEntity?.Raw?.Id ?? "none"} cameras {cams}, key mode {cine.KeyMode}, cinematic {cine.Mode}/{cine.Id}, skip state {cine.SkipState}");
                Check($"{step}: the server's message entered the view (cameras {cams})", o.TelescopeActive);
                Check($"{step}: the cinematic sub scene with cinematic 9 and skip state 3", cine.KeyMode && cine.Mode == 1 && cine.Id == 9 && cine.SkipState == 3);
                await frames(60 * 3);
                var viewLayers = Ms2Godot.Ui.MovieLayerHost.Layers;
                Check($"{step}: the HUD is hidden in the view (hp bar layer {viewLayers.IsVisible(Ms2.Ui.CommonDepth.HpBar)}, dialog layer {viewLayers.IsVisible(Ms2.Ui.CommonDepth.Dialog)}, cinematic layer {viewLayers.IsVisible(Ms2.Ui.CommonDepth.Cinematic)})",
                    !viewLayers.IsVisible(Ms2.Ui.CommonDepth.HpBar) && !viewLayers.IsVisible(Ms2.Ui.CommonDepth.Dialog) && viewLayers.IsVisible(Ms2.Ui.CommonDepth.Cinematic));
                Shot("telescope_view.png");
                hud.Escape();
                await frames(60 * 2);
                Check($"{step}: Esc skipped the view (inactive, key mode {cine.KeyMode})", !o.TelescopeActive && !cine.KeyMode);
                Check($"{step}: the HUD is back after the view", viewLayers.IsVisible(Ms2.Ui.CommonDepth.HpBar) && viewLayers.IsVisible(Ms2.Ui.CommonDepth.Dialog));
                string fogAfter = FogNow();
                Check($"{step}: the skip put the field's fog back ({fogBefore} -> {fogAfter})", fogAfter == fogBefore);
                await frames(60);
                Shot("telescope_after.png");
                continue;
            }
            if (step.StartsWith("levelguide"))      // levelguide[:level]: the character set to the level, the level-up guide opened, its quests logged, the first claimable one claimed through onReceiveItem
            {
                if (step.Contains(':'))
                {
                    int lv = int.Parse(step[(step.IndexOf(':') + 1)..]);
                    hud.SubmitChatLine("/player level " + lv);
                    await until(() => live.Me?.User?.Level == lv, 60 * 20); await frames(60);
                }
                Check($"{step}: the level-up guide opens", hud.OpenWindowScripted("levelupguide"));
                await frames(90);
                GD.Print($"live: combat {step}: {hud.LevelGuideStateScripted()}");
                Shot("levelguide.png");
                int claimed = hud.LevelGuideClaimScripted(0);
                GD.Print($"live: combat {step}: claim quest {claimed}");
                await frames(120);
                GD.Print($"live: combat {step}: after the claim {hud.LevelGuideStateScripted()}");
                Shot("levelguide_claimed.png");
                continue;
            }
            if (step.StartsWith("helpopen:"))      // helpopen:<window name>: whether the help window openwin: opened is still open
            {
                Check($"{step}: the window is open", hud.WindowOpenScripted(step[9..]));
                continue;
            }
            if (step.StartsWith("autoequip:"))      // autoequip:<item id>:<level>: the item given at the level below, the level reached, the level's auto-equip puts it on (its log lines)
            {
                var parts = step[10..].Split(':');
                int gear = int.Parse(parts[0]), lv = int.Parse(parts[1]);
                hud.SubmitChatLine("/player level " + (lv - 1));
                await until(() => live.Me?.User?.Level == lv - 1, 60 * 20); await frames(60);
                hud.SubmitChatLine($"/item {gear}");
                await until(() => live.Items.All.Any(e => e.Id == gear), 60 * 10); await frames(30);
                Check($"{step}: the item {gear} is in the bag", live.Items.All.Any(e => e.Id == gear));
                hud.SubmitChatLine("/player level " + lv);
                await until(() => live.Me?.User?.Level == lv, 60 * 20);
                await until(() => live.Me.Equips?.Any(e => e.Id == gear) == true, 60 * 10); await frames(60);
                GD.Print($"live: combat {step}: pending {live.AutoEquip.PendingItem}, queued {live.AutoEquip.QueuedCount}, worn {string.Join(' ', live.Me.Equips?.Where(e => e.Id == gear).Select(e => e.Slot.ToString()) ?? new string[0])}");
                if (live.Items.All.FirstOrDefault(e => e.Id == gear) is { } bagItem && live.AutoEquip.FindItemByUid?.Invoke(bagItem.Uid) is { } why)
                {
                    int whySlot = live.AutoEquip.SlotKind(why);
                    GD.Print($"live: combat {step}: can {live.AutoEquip.CanAutoEquip(why)}, type {why.Data?.Type}, level limit {why.Data?.LevelLimit}, slot kind {whySlot}, worn there {live.AutoEquip.WornAt?.Invoke(whySlot, 0)?.ItemId}, use error {live.AutoEquip.ItemUseError?.Invoke(why)}, excluded {live.AutoEquip.IsExcluded(why.Uid)}");
                }
                Check($"{step}: the level's auto-equip put the item on", live.Me.Equips?.Any(e => e.Id == gear) == true);
                Shot("autoequip.png");
                continue;
            }
            if (step == "guidecamera")      // after a warp: the map's field entry starts the guide's camera sequence with the cut scene: the cinematic scene entered, the HUD hidden, Esc skips it and the HUD returns
            {
                var cine = live.Cinematic;
                var viewLayers = Ms2Godot.Ui.MovieLayerHost.Layers;
                await until(() => cine.KeyMode, 60 * 60);
                GD.Print($"live: combat {step}: key mode {cine.KeyMode}, cinematic {cine.Mode}/{cine.Id}, skip state {cine.SkipState}");
                Check($"{step}: the guide's camera step entered the cinematic sub scene with cinematic 3 and skip state 3", cine.KeyMode && cine.Mode == 1 && cine.Id == 3 && cine.SkipState == 3);
                await frames(60);
                Check($"{step}: the HUD is hidden (hp bar layer {viewLayers.IsVisible(Ms2.Ui.CommonDepth.HpBar)}, dialog layer {viewLayers.IsVisible(Ms2.Ui.CommonDepth.Dialog)}, cinematic layer {viewLayers.IsVisible(Ms2.Ui.CommonDepth.Cinematic)})",
                    !viewLayers.IsVisible(Ms2.Ui.CommonDepth.HpBar) && !viewLayers.IsVisible(Ms2.Ui.CommonDepth.Dialog) && viewLayers.IsVisible(Ms2.Ui.CommonDepth.Cinematic));
                Shot("guidecamera_view.png");
                hud.Escape();
                await frames(60 * 2);
                Check($"{step}: Esc skipped the step (key mode {cine.KeyMode})", !cine.KeyMode);
                Check($"{step}: the HUD is back", viewLayers.IsVisible(Ms2.Ui.CommonDepth.HpBar) && viewLayers.IsVisible(Ms2.Ui.CommonDepth.Dialog));
                await frames(60);
                Shot("guidecamera_after.png");
                continue;
            }
            if (step == "cineskip")      // the cinematic sub scene entered with a skip question (SetSkip kind 2 with a message), as a server's Cinematic packets do: Esc asks, the question is drawn over the sub scene, a no closes it, a yes skips
            {
                var cine = live.Cinematic;
                var viewLayers = Ms2Godot.Ui.MovieLayerHost.Layers;
                cine.Apply(new Ms2.Net.Packets.CinematicPacket.KeyMode(true));
                cine.Apply(new Ms2.Net.Packets.CinematicPacket.SetSkip(2, TestHooks.Env(Hook.LIVE_SKIP_MSG) ?? "1"));
                await frames(60);
                Check($"{step}: the sub scene is up with a skip question to ask (key mode {cine.KeyMode}, skip state {cine.SkipState})", cine.KeyMode && cine.SkipState == 2);
                Check($"{step}: the box's own layer is hidden in the sub scene", !viewLayers.IsVisible(Ms2.Ui.CommonDepth.Dialog));
                Shot("cineskip_view.png");
                hud.Escape();
                await until(() => hud.ShownBoxScripted() != null, 60 * 3);
                await frames(30);
                var skip = hud.ShownBoxScripted();
                GD.Print($"live: combat {step}: the question \"{skip?.Msg}\" drawn {Ms2Godot.Ui.MessageBoxLayer.Instance?.Drawn}");
                Check($"{step}: Esc asked the skip question", skip != null);
                Check($"{step}: the question is drawn over the sub scene", Ms2Godot.Ui.MessageBoxLayer.Instance?.Drawn == true);
                Shot("cineskip_question.png");
                hud.BagBoxAnswerScripted(skip, 1, skip?.Extra ?? "");      // no
                await frames(30);
                Check($"{step}: a no closed the question and skipped nothing (key mode {cine.KeyMode})", hud.ShownBoxScripted() == null && cine.KeyMode);
                hud.Escape();
                await until(() => hud.ShownBoxScripted() != null, 60 * 3);
                await frames(30);
                skip = hud.ShownBoxScripted();
                Check($"{step}: asked again, drawn again", skip != null && Ms2Godot.Ui.MessageBoxLayer.Instance?.Drawn == true);
                hud.BagBoxAnswerScripted(skip, 0, skip?.Extra ?? "");      // yes
                await frames(60);
                Check($"{step}: a yes closed the question", hud.ShownBoxScripted() == null);
                if (cine.KeyMode) cine.Apply(new Ms2.Net.Packets.CinematicPacket.KeyMode(false));
                await frames(60);
                Shot("cineskip_after.png");
                continue;
            }
            if (step.StartsWith("dialogclosed:"))      // dialogclosed:<interact id>: the UI object's dialog let go (the walk took the pc away, or it was closed)
            {
                int id = int.Parse(step[13..]);
                var o = live.InteractObjects?.All.FirstOrDefault(x => x.RowId == id);
                await until(() => o == null || o.DialogId == 0, 60 * 5);
                LogInteract(step, o);
                Check($"{step}: the object's dialog is closed (id 0x{o?.DialogId ?? -1:x})", o != null && o.DialogId == 0);
                Shot($"dialogclosed_{id}.png");
                continue;
            }
            if (step.StartsWith("questgo:"))      // questgo:<callback>:<quest id>: a goto button of the quest guide (onMoveDungeon, onMoveField, ...), the request it sends logged with MS2_LIVE_PACKETS
            {
                var qa = step.Split(':');
                string res = qa.Length == 3 && int.TryParse(qa[2], out int qid) ? hud.QuestGuideGotoScripted(qa[1], qid) : null;
                GD.Print($"live: combat {step}: {res ?? "no guide or no quest record"}");
                Check($"{step}: the guide button is raised", res != null);
                continue;
            }
            if (step == "alive")      // a pc the mobs killed between steps revived for free (the revival dialog), so the walk picks up and talks again
            {
                if (live.Me.Dead)
                {
                    await until(() => hud.RevivalUiUp(), 60 * 10);
                    GD.Print($"live: combat alive: dead, free revive {(hud.ReviveScripted(1) ? "sent" : "no dialog")}");
                    await until(() => !live.Me.Dead, 60 * 15);
                    await frames(30);
                }
                GD.Print($"live: combat alive: dead {live.Me.Dead}");
                continue;
            }
            if (step.StartsWith("pickupnear:"))      // pickupnear:<radius>: a walk to each resting drop within the radius of the pc (a picked one flies or fades, and stays listed until it is gone), the pickup key held there; the bag count before and after
            {
                float radius = float.Parse(step[11..], System.Globalization.CultureInfo.InvariantCulture);
                long bag = BagSum(live);
                int walked = 0;
                foreach (int id in live.DropIds())
                {
                    if (live.player == null || !GodotObject.IsInstanceValid(live.player)) break;
                    var shown = live.DropShown(id);
                    float flat = shown is { } sh ? new Vector2(sh.At.X - live.player.GlobalPosition.X, sh.At.Z - live.player.GlobalPosition.Z).Length() : -1;
                    GD.Print($"live: combat {step}: drop {id} {live.DropProbe(id)} state {shown?.State} at {shown?.At} flat {flat:0} pc {live.player.GlobalPosition}");
                    if (shown is not { State: Ms2.Formats.World.DropMotion.Rest } || flat > radius) continue;
                    walked++;
                    for (int f = 0; f < 60 * 4 && live.DropShown(id) is { State: Ms2.Formats.World.DropMotion.Rest } s && hud.DriveTowardScripted(s.At, false) > 40; f++) await frames(1);
                    hud.DriveScripted(Vector2.Zero, false);
                    live.PickupKeyHeld = true;
                    await frames(45);
                    live.PickupKeyHeld = false;
                    GD.Print($"live: combat {step}: drop {id} after the walk {live.DropProbe(id)} state {live.DropShown(id)?.State} pc {live.player.GlobalPosition}");
                }
                await frames(60);
                GD.Print($"live: combat {step}: {walked} drop(s) walked to, bag {bag} -> {BagSum(live)}");
                continue;
            }
            if (step == "pickup")      // the pickup key held 4 s where the pc stands (a drop at its feet); the bag count before and after
            {
                long bag = BagSum(live);
                live.PickupKeyHeld = true;
                await frames(60 * 4);
                live.PickupKeyHeld = false;
                await frames(60);
                GD.Print($"live: combat pickup: bag {bag} -> {BagSum(live)}");
                continue;
            }
            if (step.StartsWith("talk:"))      // talk:<npc id | kind<k>>[:<pages>[:list]]: with list, the first page waits for the window's choice list (the movie loads first) and the choices are logged; the own pc put in front of the field's npc of that id (no walk), the action key, then Next through the pages, the quest pages too (their accept and complete go out); the quest changes print as they come; talk:<id>:<pages>:<list|->:<n>:<page>=<downs>[,...]: before the next on that logged page the focus moves down that many choices (a quest script's later distractor page)
            {
                var a = step.Split(':');
                // kind<k> in place of the id: the field's first shown npc of that npc kind (the id it found is used from here on)
                int kindWanted = a[1].StartsWith("kind") ? int.Parse(a[1][4..]) : -1;
                int id = kindWanted >= 0 ? 0 : int.Parse(a[1]), pages = a.Length > 2 ? int.Parse(a[2]) : 16;
                bool waitList = a.Length > 3 && a[3] == "list";
                int focusDown = a.Length > 4 ? int.Parse(a[4]) : 0;     // talk:<id>:<pages>:list:<n>: the focus moved down n choices before the pages
                var pageDowns = new Dictionary<int, int>();             // logged page -> downs before its next
                if (a.Length > 5)
                    foreach (var pd in a[5].Split(','))
                    {
                        var kv = pd.Split('=');
                        pageDowns[int.Parse(kv[0])] = int.Parse(kv[1]);
                    }
                FieldNpcs.Placed n = null;
                await until(() => (n = live.TalkNpcs.FirstOrDefault(x => (kindWanted >= 0 ? x.Row.Kind == kindWanted && x.Root.Visible : x.Row.Id == id) && Alive(x))) != null, 60 * 30);
                // the field's contents after the npc wait: a field move during it (a story map's move back) frees the old ones
                var tfc = flow.GetTree().GetFirstNodeInGroup(FieldContents.Group) as FieldContents;
                if (n != null) id = n.Row.Id;
                else if (kindWanted >= 0) GD.Print($"live: combat {step}: the field's npcs (id:kind) {string.Join(" ", live.TalkNpcs.Where(x => x.Root.Visible).Select(x => $"{x.Row.Id}:{x.Row.Kind}"))}");
                Check($"{step}: the npc in the field", n != null);
                if (n == null || tfc?.Talk == null || live.player == null || !GodotObject.IsInstanceValid(live.player)) continue;
                // a field move later in the step (a story map's trigger) frees this field's contents, its npc and the pc: the step
                // ends there and the walk goes on in the new field
                var talkPc = live.player;
                bool Gone() => !GodotObject.IsInstanceValid(tfc) || !GodotObject.IsInstanceValid(n.Root) || !GodotObject.IsInstanceValid(talkPc) || live.player != talkPc;
                double yaw = n.Root.Rotation.Y;
                // the spot: 120 in front of the npc first, then the other seven sides and nearer (an npc on a ledge or a tower
                // top drops a pc put off its edge out of the talk range); the first spot where the talk key finds this npc
                // after the pc settled is kept, and every try logs the pc's distance
                bool found = false;
                for (int t = 0; t < 16 && !found; t++)
                {
                    if (Gone()) { Check($"{step}: the field stayed while the pc was placed", false); break; }
                    double y = yaw + t % 8 * Math.PI / 4;
                    var side = new Vector3((float)Math.Sin(y), 0, (float)Math.Cos(y));
                    live.player.GlobalPosition = n.Position + side * (t < 8 ? 120 : 60) + new Vector3(0, 20, 0);
                    live.player.Velocity = Vector3.Zero;
                    live.player.Face(-side);
                    await frames(90);
                    if (Gone()) { Check($"{step}: the field stayed while the pc was placed", false); break; }
                    var at = live.player.GlobalPosition;
                    var face = n.Position - at; face.Y = 0;
                    if (face.LengthSquared() > 1) live.player.Face(face.Normalized());
                    await frames(2);
                    if (Gone()) { Check($"{step}: the field stayed while the pc was placed", false); break; }
                    found = tfc.Talk.FindTalkable() == n;
                    GD.Print($"live: combat {step}: spot {t}: pc {at.DistanceTo(n.Position):0} from the npc (capsule radius {n.Row.CapsuleRadius:0}, height {at.Y - n.Position.Y:0}), npc {(n.Root.Visible ? "shown" : "hidden")}, talk key finds it {found}");
                    if (!n.Root.Visible) break;    // hidden (its quest mask): no spot helps
                }
                if (Gone()) continue;
                // the put is no move: an idle rider makes no record by itself, so the server would range the talk from the old point
                if (found) { live.player.ForceSyncStep(); live.player.FlushStateSync(); await frames(10); }
                // a page with a screen effect (screenEffectMovie): its name logged, shots a third into the fade and a second after it
                async System.Threading.Tasks.Task FxShots(Ms2.Formats.World.NpcScriptTable.Content fx, string fxName)
                {
                    int ms = Math.Max(fx.ScreenEffectValue, 10);
                    GD.Print($"live: combat {step}: screen effect {fx.ScreenEffectMovie} {fx.ScreenEffectAction} {fx.ScreenEffectValue} on script {tfc.Talk.ScriptId} page {tfc.Talk.Page + 1} (shown {tfc.Talk.ContentAt(0) == fx})");
                    await frames(Math.Max(1, ms * 60 / 1000 / 3));
                    Shot(fxName + "_during.png");
                    await frames(ms * 60 / 1000 + 60);
                    Shot(fxName + "_after.png");
                }
                string FxName(Ms2.Formats.World.NpcScriptTable.Content fx, int pageNo) => $"talk{id}_s{tfc.Talk.ScriptId}_p{pageNo}_{fx.ScreenEffectMovie}_{fx.ScreenEffectAction}{fx.ScreenEffectValue}";
                Shot($"talk{id}_{Math.Abs(step.GetHashCode()) % 1000}_before.png");   // the field before the action key
                tfc.Talk.ActionKey();
                await until(() => Gone() || tfc.Talk.Open, 60 * 5);
                if (Gone()) { GD.Print($"live: combat {step}: the field changed as the talk opened"); await frames(120); continue; }
                Check($"{step}: the talk opened", tfc.Talk.Open);
                if (tfc.Talk.Open && tfc.Talk.ContentAt(0) is { ScreenEffectMovie: { Length: > 0 } } first)
                    await FxShots(first, FxName(first, tfc.Talk.Page + 1));
                Shot($"talk{id}_{Math.Abs(step.GetHashCode()) % 1000}_open.png");
                if (waitList) await until(() => tfc.Talk.ShownChoices.Count > 0 || !tfc.Talk.Open, 60 * 20);
                if (waitList) { await frames(30); Shot($"talk{id}_list.png"); }
                for (int k = 0; k < focusDown && tfc.Talk.Open; k++) { tfc.Talk.FocusDown(); await frames(10); }
                for (int k = 0; k < pages && !Gone() && tfc.Talk.Open; k++)
                {
                    if (armedHover != null && await HoverSlot(armedHover)) armedHover = null;
                    GD.Print($"live: combat {step} page {k + 1}: script {tfc.Talk.ScriptId} page {tfc.Talk.Page + 1}, quest page {tfc.Talk.OnQuestPage}, choices [{string.Join(" | ", tfc.Talk.ShownChoices)}], shop window {hud.ShopWindowOpen}");
                    // a next page with a screen effect: a shot before it, then the fade's
                    if (pageDowns.TryGetValue(k + 1, out int downs))
                    {
                        for (int d = 0; d < downs && tfc.Talk.Open; d++) { tfc.Talk.FocusDown(); await frames(10); }
                        GD.Print($"live: combat {step} page {k + 1}: focus down {downs}");
                    }
                    var fx = tfc.Talk.ContentAt(1) is { ScreenEffectMovie: { Length: > 0 } } next ? next : null;
                    string fxName = fx == null ? null : FxName(fx, tfc.Talk.Page + 2);
                    if (fx != null) Shot(fxName + "_before.png");
                    tfc.Talk.ActionKey();
                    if (fx != null)
                    {
                        await until(() => Gone() || tfc.Talk.ScriptId != 0 && tfc.Talk.ContentAt(0) == fx, 60 * 5);
                        if (!Gone()) await FxShots(fx, fxName);
                    }
                    else await frames(90);
                    if (tfc.Talk.Open) Shot($"talk{id}_{Math.Abs(step.GetHashCode()) % 1000}_k{k + 1}.png");   // each page as it stands, for the pages' speakers and reward block
                    if (k == 0 && tfc.Talk.Open) Shot($"talk{id}_{Math.Abs(step.GetHashCode()) % 1000}_page2.png");   // the window drawn, its second page
                }
                if (Gone()) { GD.Print($"live: combat {step}: the field changed during the talk"); await frames(120); continue; }
                if (waitList) await until(() => hud.ShopWindowOpen, 60 * 8);
                if (focusDown > 0) Shot($"talk{id}_picked.png");     // the picked choice's answer (a talk ui opened by it) before the talk ends
                GD.Print($"live: combat {step}: after the pages: talk open {tfc.Talk.Open}, shop window {hud.ShopWindowOpen}");
                if (hud.ShopWindowOpen) Shot($"talk{id}_{Math.Abs(step.GetHashCode()) % 1000}_shop.png");
                if (hud.AllianceQuestIsOpen)    // an officer: the listed quests and the window
                {
                    GD.Print($"live: combat {step}: alliance quest {hud.AllianceQuestState}");
                    await frames(60);
                    Shot($"talk{id}_alliance.png");
                }
                if (armedHover != null && !Gone() && tfc.Talk.Open && await HoverSlot(armedHover)) armedHover = null;
                if (armedHover != null) { Check($"slothover:{armedHover[1]}: a slot bound so on a talk page", false); armedHover = null; }
                if (tfc.Talk.Open) { GD.Print($"live: combat {step}: still open after {pages} pages, ended"); tfc.Talk.End(); }
                await frames(120);
                continue;
            }
            if (step == "movefeel")   // movefeel: the movement feel options, each off (the default) then on, through the keys and the pad's stick as a player presses them, with the player's moves and facing in the field (Interface -> Movement)
            {
                if (live.player == null || !GodotObject.IsInstanceValid(live.player)) continue;
                hud.DriveEnd();
                var pc = live.player;
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                var diagHoldField = typeof(Player).GetField("diagHold", flags);
                void Key1(Key k, bool down) => Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = down });
                void Stick(float h, float v)
                {
                    Input.ParseInputEvent(new InputEventJoypadMotion { Device = 0, Axis = JoyAxis.LeftX, AxisValue = h });
                    Input.ParseInputEvent(new InputEventJoypadMotion { Device = 0, Axis = JoyAxis.LeftY, AxisValue = v });
                }
                Vector2 Flat() => new(pc.GlobalPosition.X, pc.GlobalPosition.Z);
                static float Turn(float a, float b) => Mathf.Abs(Mathf.Wrap(a - b, -180f, 180f));
                bool prevOpp = Settings.OppositeKeysLastWins, prevCrisp = Settings.CrispDiagonalRelease, prevStick = Settings.OriginalStickDeadzone;
                bool prevUse = GameOptions.GamePad.Use;
                try
                {
                    foreach (bool on in new[] { false, true })
                    {
                        // opposite keys: left alone, then right pressed too, then right let go
                        Settings.OppositeKeysLastWins = on;
                        var p0 = Flat();
                        Key1(Key.Left, true); await frames(30);
                        var p1 = Flat();
                        float yawLeft = pc.FacingRotZ;
                        Key1(Key.Right, true); await frames(15);
                        var both = Movement.MoveInput.Read().Move; await frames(15);
                        var p2 = Flat();
                        float yawBoth = pc.FacingRotZ;
                        Key1(Key.Right, false); await frames(30);
                        var p3 = Flat();
                        float yawBack = pc.FacingRotZ;
                        Key1(Key.Left, false); await frames(20);
                        GD.Print($"live: combat movefeel: opposite keys last wins {on}: left then right held: move {both}, facing turned {Turn(yawBoth, yawLeft):0} deg ({(p1 - p0).Length():0} then {(p2 - p1).Length():0} moved); right let go: facing {Turn(yawBack, yawLeft):0} deg off left ({(p3 - p2).Length():0} moved)");
                        Settings.OppositeKeysLastWins = prevOpp;

                        // diagonal release: right, up and right, up let go (right held), then both let go a frame apart
                        Settings.CrispDiagonalRelease = on;
                        Key1(Key.Right, true); await frames(20);
                        float yawRight = pc.FacingRotZ;
                        Key1(Key.Up, true); await frames(30);
                        float yawDiag = pc.FacingRotZ;
                        Key1(Key.Up, false);
                        int held = 0;
                        for (int f = 0; f < 20; f++) { await frames(1); if (diagHoldField?.GetValue(pc) is float h && h > 0) held++; }
                        Key1(Key.Up, true); await frames(30);
                        Key1(Key.Up, false); await frames(1);
                        Key1(Key.Right, false); await frames(20);
                        float yawEnd = pc.FacingRotZ;
                        GD.Print($"live: combat movefeel: crisp diagonal release {on}: diagonal {Turn(yawDiag, yawRight):0} deg off right; up let go: diagonal hold {held} frames ({held * 1000.0 / Engine.GetFramesPerSecond():0} ms at {Engine.GetFramesPerSecond():0} fps); both let go a frame apart: ends {Turn(yawEnd, yawRight):0} deg off right");
                        Settings.CrispDiagonalRelease = prevCrisp;

                        // the stick: straight up, then up a little right, back down to about the start, then a corner just past the
                        // dead zone from a standstill
                        Settings.OriginalStickDeadzone = !on;
                        GameOptions.GamePad.Use = true;
                        var s0 = Flat();
                        Stick(0f, -0.9f); await frames(20);
                        var s1 = Flat();
                        float yawUp = pc.FacingRotZ;
                        Stick(0.15f, -0.9f); await frames(10);
                        var near = Movement.MoveInput.Read().Move; await frames(10);
                        var s2 = Flat();
                        float yawNear = pc.FacingRotZ;
                        Stick(0f, 0.9f); await frames(40);
                        Stick(0f, 0f); await frames(20);
                        var s3 = Flat();
                        Stick(0.16f, 0.16f); await frames(15);
                        var corner = Movement.MoveInput.Read().Move; await frames(15);
                        var s4 = Flat();
                        Stick(0f, 0f); await frames(20);
                        GameOptions.GamePad.Use = prevUse;
                        GD.Print($"live: combat movefeel: round stick dead zone {on}: (0.15, -0.9): move {near}, facing {Turn(yawNear, yawUp):0.0} deg off straight up ({(s1 - s0).Length():0} then {(s2 - s1).Length():0} moved); (0.16, 0.16) from a standstill: move {corner}, moves {(s4 - s3).Length():0}");
                        Settings.OriginalStickDeadzone = prevStick;
                    }
                    GD.Print($"live: combat movefeel: done, at {FieldPortals.ToMs2(pc.GlobalPosition)}");
                }
                finally
                {
                    Key1(Key.Left, false);
                    Key1(Key.Right, false);
                    Key1(Key.Up, false);
                    Stick(0f, 0f);
                    Settings.OppositeKeysLastWins = prevOpp;
                    Settings.CrispDiagonalRelease = prevCrisp;
                    Settings.OriginalStickDeadzone = prevStick;
                    GameOptions.GamePad.Use = prevUse;
                }
                continue;
            }
            if (step.StartsWith("keymove:"))   // keymove:<left|right|up|down>:<frames>: a physical arrow key held for that many frames, as a player presses it (MoveInput reads the key), then released; logs the move and the holds
            {
                var a = step.Split(':');
                var key = a[1] switch { "left" => Key.Left, "right" => Key.Right, "down" => Key.Down, _ => Key.Up };
                int hold = a.Length > 2 ? int.Parse(a[2]) : 120;
                if (live.player == null || !GodotObject.IsInstanceValid(live.player)) continue;
                hud.DriveEnd();     // the keyboard reads the key only while no earlier step's script drive holds the player
                var from = live.player.GlobalPosition;
                GD.Print($"live: combat {step}: before, {MoveHolds(live.player)}");
                Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
                for (int f = 0; f < hold; f++) { await frames(1); if (f == hold / 2) GD.Print($"live: combat {step}: held, {MoveHolds(live.player)}"); }
                Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
                await frames(10);
                float moved = new Vector2(live.player.GlobalPosition.X - from.X, live.player.GlobalPosition.Z - from.Z).Length();
                Check($"{step}: the key moved the player", moved > 50);
                GD.Print($"live: combat {step}: moved {moved:F0}, at {FieldPortals.ToMs2(live.player.GlobalPosition)}");
                continue;
            }
            if (step.StartsWith("click:"))     // click:<npc id>: mouse control on, the own pc put 600 in front of the field's npc of that id facing it, a left click at the npc's middle on screen (CMouseController: the npc pick, the walk, the talk when in reach), then the talk ended
            {
                int id = int.Parse(step.Split(':')[1]);
                FieldNpcs.Placed n = null;
                await until(() => (n = live.TalkNpcs.FirstOrDefault(x => x.Row.Id == id && Alive(x))) != null, 60 * 30);
                // the field's contents after the npc wait, as in talk:
                var tfc = flow.GetTree().GetFirstNodeInGroup(FieldContents.Group) as FieldContents;
                Check($"{step}: the npc in the field", n != null);
                if (n == null || tfc?.Talk == null || live.player == null || !GodotObject.IsInstanceValid(live.player)) continue;
                bool feature = GameOptions.FeatureEnabled(0xe2);
                GD.Print($"live: combat {step}: feature 0xe2 MouseInteract {feature}, 0xaf {GameOptions.FeatureEnabled(0xaf)}");
                (live.player.GetParent() as Field)?.SetMouseControl(true);
                double yaw = n.Root.Rotation.Y;
                var front = new Vector3((float)Math.Sin(yaw), 0, (float)Math.Cos(yaw));
                live.player.GlobalPosition = n.Position + front * 600 + new Vector3(0, 20, 0);
                live.player.Velocity = Vector3.Zero;
                live.player.Face(-front);
                await frames(90);
                var cam = flow.GetViewport().GetCamera3D();
                var at = n.Position + new Vector3(0, n.Row.CapsuleHeight * 0.5f, 0);
                bool shown = cam != null && !cam.IsPositionBehind(at);
                var screen = shown ? cam.UnprojectPosition(at) : Vector2.Zero;
                GD.Print($"live: combat {step}: npc {n.ObjectId} at screen {screen} (in view {shown}), player {live.player.GlobalPosition.DistanceTo(n.Position):0} away, key talks to it {tfc.Talk.FindTalkable() == n}");
                Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = screen, GlobalPosition = screen });
                await frames(2);
                Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = screen, GlobalPosition = screen });
                await until(() => tfc.Talk.Open, 60 * 10);
                Check($"{step}: the talk opened", tfc.Talk.Open);
                GD.Print($"live: combat {step}: player {live.player.GlobalPosition.DistanceTo(n.Position):0} from the npc at the talk");
                await frames(90);
                Shot($"click{id}_open.png");
                if (tfc.Talk.Open) tfc.Talk.End();
                (live.player.GetParent() as Field)?.SetMouseControl(GameOptions.MouseControl.Value);
                await frames(120);
                continue;
            }
            if (step.StartsWith("mclick:"))    // mclick:<portal|taxi|object|banner|talkend|hold|npc>[:<portal id>]: mouse control on, the own pc put 500 from the nearest such target (or the portal of that id) facing it, a left click at the target's middle on screen; checks the hover cursor and hint first (a shot), then that the pick is kept and (UgcBanner checks pick only) that it runs. talkend[:<npc id>|any|plain] opens the talk with that npc by the action key, then clicks the screen while the talk shows. hold: the nearest npc with hold nodes (hold:<npc id> spawns one); its hint is s_mouse_interact_hold and the run holds on to it. npc: talkagain's npc (or the nearest plain one); its hint is s_mouse_interact_talk and the run opens its talk
            {
                var a = step.Split(':');
                string kind = a[1];
                var fld = live.player?.GetParent() as Field;
                if (fld == null || !GodotObject.IsInstanceValid(live.player)) { Check($"{step}: the own pc", false); continue; }
                fld.SetMouseControl(true);
                if (!Ms2.Ui.Hud.MessageBoxQueue.IsIdle)       // a box an earlier step left (a refused field entry) would cover the hover
                {
                    GD.Print($"live: combat {step}: a message box left open is closed (\"{Ms2.Ui.Hud.MessageBoxQueue.Current()?.Msg}\")");
                    Ms2.Ui.Hud.MessageBoxQueue.Clear(0);
                    await frames(10);
                }
                Movement.MouseMove.LastKept = Movement.MouseMove.LastRan = Ms2.Ui.MousePick.None;
                Movement.MouseMove.LastHoverKind = -1;
                var me = FieldPortals.ToMs2(live.player.GlobalPosition);
                static double D2(Ms2.Formats.Model.Vec3 x, Ms2.Formats.Model.Vec3 y) { var d = x - y; return d.X * d.X + d.Y * d.Y + d.Z * d.Z; }
                Ms2.Formats.Model.Vec3? target = null;
                double height = 0;
                var want = Ms2.Ui.MousePick.None;
                switch (kind)
                {
                    case "portal":
                        var portals = live.Portals?.All.Where(x => x.HasEntity && x.Glow && x.Kind != 1 && x.Dimension.Z > 0).ToList();
                        var portal = a.Length > 2 ? portals?.FirstOrDefault(x => x.Id == int.Parse(a[2])) : portals?.OrderBy(x => D2(x.Position, me)).FirstOrDefault();
                        if (portal != null) { target = portal.Position; height = portal.Dimension.Z; GD.Print($"live: combat {step}: portal {portal.Id} target map {portal.TargetMap}"); }
                        want = Ms2.Ui.MousePick.Portal;
                        break;
                    case "taxi":
                        if (live.TaxiAction.Stations.Count > 0) { target = live.TaxiAction.Stations.OrderBy(x => D2(x, me)).First(); height = Ms2.Ui.MouseInteract.TaxiPickSize; }
                        want = Ms2.Ui.MousePick.Taxi;
                        break;
                    case "banner":
                        if (live.UgcBanners.Count > 0) { target = live.UgcBanners.OrderBy(x => D2(x, me)).First(); height = Ms2.Ui.MouseInteract.UgcBannerPickSize; }
                        want = Ms2.Ui.MousePick.UgcBanner;
                        break;
                    case "object":
                        // one standing about level with the pc: the pick runs only once the action key reaches it (the row's
                        // interactionDistance, 3D), so one up on a pedestal is walked to but never runs, in the client too
                        var obj = live.InteractObjects?.All.Where(x => x.Row != null && x.Row.ShapeDimension.Z > 0 && live.InteractObjects.CanUse(x)
                                && Math.Abs(x.Position.Z - me.Z) < x.Row.InteractionDistance
                                // and alone: with another object nearer the pc than it the action key takes that one, and the
                                // pick (whose vfunc_3 wants its own object current) never runs, in the client too
                                && !live.InteractObjects.All.Any(y => y != x && y.Row != null && D2(y.Position, x.Position) < 4.0 * x.Row.InteractionDistance * x.Row.InteractionDistance))
                            .OrderBy(x => D2(x.Position, me)).FirstOrDefault();
                        if (obj != null) { target = obj.Position; height = obj.Row.ShapeDimension.Z; GD.Print($"live: combat {step}: object {obj.Name} row {obj.RowId} kind {obj.Kind}"); }
                        want = Ms2.Ui.MousePick.Object;
                        break;
                    case "talkend":
                        want = Ms2.Ui.MousePick.TalkCancel;
                        break;
                    case "npc":
                        // talkagain's npc (one that talks), else the nearest plain shown npc; the pick takes it only once the
                        // talk interval has passed (mouseinteract.cpp:316)
                        var tnpc = talkAgainNpc != null && GodotObject.IsInstanceValid(talkAgainNpc.Root) ? talkAgainNpc
                            : live.TalkNpcs.Where(x => x.Row.Kind == 0 && x.Root.Visible && Alive(x)).OrderBy(x => D2(FieldPortals.ToMs2(x.Position), me)).FirstOrDefault();
                        if ((flow.GetTree().GetFirstNodeInGroup(FieldContents.Group) as FieldContents)?.Talk is { } ntalk) await until(() => ntalk.TalkIntervalElapsed, 60 * 3);
                        if (tnpc != null) { clickNpc = tnpc; target = FieldPortals.ToMs2(tnpc.Position); height = tnpc.Row.CapsuleHeight; GD.Print($"live: combat {step}: npc {tnpc.Row.Id} object {tnpc.ObjectId}"); }
                        want = Ms2.Ui.MousePick.Npc;
                        break;
                    case "hold":
                        clickNpc = live.TalkNpcs.Where(x => x.Root.Visible && Alive(x) && live.NpcHoldable(x.ObjectId))
                            .OrderBy(x => D2(FieldPortals.ToMs2(x.Position), me)).FirstOrDefault();
                        if (clickNpc != null) { target = FieldPortals.ToMs2(clickNpc.Position); height = clickNpc.Row.CapsuleHeight; GD.Print($"live: combat {step}: npc {clickNpc.Row.Id} object {clickNpc.ObjectId}"); }
                        want = Ms2.Ui.MousePick.Npc;
                        break;
                }
                var cam = flow.GetViewport().GetCamera3D();
                Vector2 screen;
                if (want == Ms2.Ui.MousePick.TalkCancel)
                {
                    var tfc2 = flow.GetTree().GetFirstNodeInGroup(FieldContents.Group) as FieldContents;
                    if (a.Length > 2 && tfc2?.Talk != null && !tfc2.Talk.Open)
                    {
                        // talkend:<npc id>: the talk opened first with the action key, the own pc 100 in front of the npc facing it
                        // any: the field's first npc with a function kind; plain: the first with none (no shop or other window
                        // opens over the click)
                        int nid = a[2] is "any" or "plain" ? 0 : int.Parse(a[2]);
                        bool plain = a[2] == "plain";
                        // the candidates in turn until one opens a talk (not every npc without a function has one)
                        await until(() => live.TalkNpcs.Any(x => (nid == 0 ? (plain ? x.Row.Kind == 0 : x.Row.Kind != 0) && x.Root.Visible : x.Row.Id == nid) && Alive(x)), 60 * 30);
                        var cands = live.TalkNpcs.Where(x => (nid == 0 ? (plain ? x.Row.Kind == 0 : x.Row.Kind != 0) && x.Root.Visible : x.Row.Id == nid) && Alive(x)).Take(5).ToList();
                        foreach (var tn in cands)
                        {
                            GD.Print($"live: combat {step}: talk npc {tn.Row.Id}");
                            if (!GodotObject.IsInstanceValid(tn.Root)) continue;
                            double yaw = tn.Root.Rotation.Y;
                            var front = new Vector3((float)Math.Sin(yaw), 0, (float)Math.Cos(yaw));
                            live.player.GlobalPosition = tn.Position + front * 100 + new Vector3(0, 20, 0);
                            live.player.Velocity = Vector3.Zero;
                            live.player.Face(-front);
                            await frames(30);
                            tfc2.Talk.ActionKey();
                            await until(() => tfc2.Talk.CinematicLoaded, 60 * 5);
                            if (tfc2.Talk.CinematicLoaded) break;
                        }
                        await frames(60);
                    }
                    Check($"{step}: the talk is open", tfc2?.Talk?.CinematicLoaded == true);
                    screen = flow.GetViewport().GetVisibleRect().Size * new Vector2(0.5f, 0.35f);
                }
                else
                {
                    Check($"{step}: a target in the field", target != null);
                    if (target == null || cam == null) { fld.SetMouseControl(GameOptions.MouseControl.Value); continue; }
                    var tg = FieldBuilder.ToGodotPoint(target.Value);
                    // a held npc's pc comes from the camera's side, which sees the npc, so the walk to it is in view
                    var away = (kind == "hold" ? cam.GlobalPosition : live.player.GlobalPosition) - tg; away.Y = 0;
                    away = away.LengthSquared() < 1 ? new Vector3(1, 0, 0) : away.Normalized();
                    // a portal's or a held npc's pc goes nearer: from 500 off the straight line to it can be behind scenery or in
                    // water in a town (the cart spawns at the pc, next to the canal in Tria)
                    live.player.GlobalPosition = tg + away * (want == Ms2.Ui.MousePick.Portal || kind == "hold" ? 250 : 500) + new Vector3(0, 20, 0);
                    live.player.Velocity = Vector3.Zero;
                    live.player.Face(-away);
                    await frames(90);
                    var mid = tg + new Vector3(0, (float)height * 0.5f, 0);
                    screen = cam.IsPositionBehind(mid) ? Vector2.Zero : cam.UnprojectPosition(mid);
                }
                // the hover first (UpdateHover every 100 ms): the mouse on the target sets the interact cursor and the pick's
                // hint; over the UI (the talk window) the hand stays (GFxManager::FUN_1422aeed0(2))
                flow.GetViewport().WarpMouse(screen);
                Input.ParseInputEvent(new InputEventMouseMotion { Position = screen, GlobalPosition = screen });
                await frames(30);
                bool overUi = Ui.As3View.AnyMouseOverUi(flow.GetViewport());
                int wantKind = overUi ? 0 : Ms2.Ui.MouseInteract.CursorKind(want);
                int wantType = overUi ? Ms2.Ui.MouseCursorController.Hand : Ms2.Ui.MouseCursorController.Interact;
                await until(() => Movement.MouseMove.LastHoverKind == wantKind, 60);
                int cursorType = Ui.MouseCursorLayer.Cursor?.GetCursorType() ?? -1;
                Check($"{step}: the hover cursor kind {Movement.MouseMove.LastHoverKind} (want {wantKind}{(overUi ? ", over the UI" : "")}), cursor type {cursorType}",
                    Movement.MouseMove.LastHoverKind == wantKind && cursorType == wantType);
                Shot($"mhover_{kind}.png");
                if (kind is "hold" or "npc" && clickNpc != null)
                {
                    // CMouseInteractNpc::vfunc_1 (mouseinteract.cpp:252-259): s_mouse_interact_hold with the npc's name, or
                    // s_mouse_interact_talk with its action name and name
                    var ht = Ms2.Ui.GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage);
                    string wantHint = Ms2.Ui.MouseInteract.NpcHint(ht, clickNpc.Row.Id, kind == "hold",
                        clickNpc.MaidUid != 0 ? live.Maids.Find(clickNpc.MaidUid) : null);
                    GD.Print($"live: combat {step}: hint \"{Movement.MouseMove.LastHint}\" (want \"{wantHint}\")");
                    Check($"{step}: the hover hint is the {kind} hint", wantHint.Length > 0 && Movement.MouseMove.LastHint == wantHint);
                }
                GD.Print($"live: combat {step}: click at screen {screen}");
                Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = screen, GlobalPosition = screen });
                await frames(2);
                Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = screen, GlobalPosition = screen });
                await until(() => Movement.MouseMove.LastKept == want, 30);
                Check($"{step}: the {want} pick kept", Movement.MouseMove.LastKept == want);
                if (want != Ms2.Ui.MousePick.UgcBanner)
                {
                    await until(() => Movement.MouseMove.LastRan == want, 60 * 15);
                    if (Movement.MouseMove.LastRan != want && target != null)
                    {
                        // why not: how far the pc stopped and what the action key holds
                        var stopAt = FieldPortals.ToMs2(live.player.GlobalPosition);
                        var gap = stopAt - target.Value;
                        var afc = flow.GetTree().GetFirstNodeInGroup(FieldContents.Group) as FieldContents;
                        GD.Print($"live: combat {step}: not run; the pc at {stopAt}, {Math.Sqrt(gap.X * gap.X + gap.Y * gap.Y + gap.Z * gap.Z):F0} from the target, "
                            + $"action {afc?.CurrentAction}, object {live.InteractObjects?.Current?.Name ?? "none"}, state {live.OwnCurStateIdNow}");
                    }
                    Check($"{step}: the {want} pick ran", Movement.MouseMove.LastRan == want);
                    if (kind == "npc" && clickNpc != null
                        && (flow.GetTree().GetFirstNodeInGroup(FieldContents.Group) as FieldContents)?.Talk is { } ctalk)
                    {
                        // the pick ran only with the talk the current action on that npc id (CMouseInteractNpc::vfunc_3)
                        await until(() => ctalk.Open, 60 * 5);
                        Check($"{step}: the run opens the talk with the npc (npc {ctalk.TalkActionNpcId})", ctalk.Open && ctalk.TalkActionNpcId == clickNpc.Row.Id);
                        await frames(30);                    // the talk window draws in after the open
                        Shot($"mclick_{kind}_talk.png");
                        ctalk.End();
                        await until(() => !ctalk.Open, 60 * 5);
                    }
                    if (kind == "hold" && clickNpc != null)
                    {
                        await until(() => live.player.State == Player.MoveState.Hold, 60 * 3);
                        Check($"{step}: the run holds on to the npc (state {live.player.State}, target {live.player.HoldTargetId})",
                            live.player.State == Player.MoveState.Hold && live.player.HoldTargetId == clickNpc.ObjectId);
                    }
                }
                await frames(120);
                Shot($"mclick_{kind}.png");
                fld = live.player?.GetParent() as Field;
                fld?.SetMouseControl(GameOptions.MouseControl.Value);
                continue;
            }
            if (step == "tooltip:talk")      // tooltip:talk: the own pc put in front of a talkable npc with an actionName entry and one without, until the talk (0x14) is the current action; the action tooltip shows TalkAction::vfunc_6's caption (a shot each); then the key opens the talk with the second and the tooltip hides while it is open
            {
                var tfc = flow.GetTree().GetFirstNodeInGroup(FieldContents.Group) as FieldContents;
                var talk = tfc?.Talk;
                var tip = hud.ActionTooltip;
                if (talk == null || tip == null || !GodotObject.IsInstanceValid(live.player)) { Check($"{step}: the field's talk and the tooltip", false); continue; }
                var tt = Ms2.Ui.GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage);
                await until(() => live.TalkNpcs.Any(x => x.Root.Visible && Alive(x)), 60 * 30);
                var cands = live.TalkNpcs.Where(x => x.Root.Visible && Alive(x)).ToList();
                FieldNpcs.Placed last = null;
                foreach (bool named in new[] { true, false })
                {
                    bool shown = false;
                    foreach (var tn in cands.Where(x => (tt.StringTableText(0xe, x.Row.Id).Length > 0) == named).Take(6))
                    {
                        double yaw = tn.Root.Rotation.Y;
                        var front = new Vector3((float)Math.Sin(yaw), 0, (float)Math.Cos(yaw));
                        live.player.GlobalPosition = tn.Position + front * 100 + new Vector3(0, 20, 0);
                        live.player.Velocity = Vector3.Zero;
                        live.player.Face(-front);
                        await frames(30);
                        await until(() => tfc.CurrentAction == Ms2.Ui.ActionKeyTarget.Talk && talk.TalkActionNpcId == tn.Row.Id && tip.ShownAction == 0x14, 30);
                        if (tfc.CurrentAction != Ms2.Ui.ActionKeyTarget.Talk || talk.TalkActionNpcId != tn.Row.Id) continue;
                        string want = Ms2.Ui.ActionCaption.Talk(tt, tn.Row.Id, tn.Row.Name);
                        GD.Print($"live: combat {step}: npc {tn.Row.Id} (action name \"{tt.StringTableText(0xe, tn.Row.Id)}\"): tooltip action {tip.ShownAction}, "
                            + $"key \"{tip.ShownKeyText}\", caption \"{tip.ShownText}\", want \"{want}\"");
                        Check($"{step}: an npc {(named ? "with" : "without")} an action name: the tooltip shows the talk caption (\"{want}\")",
                            tip.ShownAction == 0x14 && want.Length > 0 && tip.ShownText == want);
                        Shot($"tooltip_talk_{(named ? "named" : "plain")}.png");
                        shown = true; last = tn;
                        break;
                    }
                    if (!shown) Check($"{step}: an npc {(named ? "with" : "without")} an action name takes the talk", false);
                }
                if (last == null) continue;
                tfc.ActivateCurrentAction();
                await until(() => talk.Open, 60 * 5);
                await until(() => tip.ShownAction < 0, 30);
                Check($"{step}: the tooltip hides while the talk is open (talk {talk.Open}, tooltip action {tip.ShownAction})", talk.Open && tip.ShownAction < 0);
                talk.End();
                await until(() => !talk.Open, 60 * 5);
                await frames(60);
                continue;
            }
            if (step == "tooltip:object" || step == "tooltip:board" || step == "tooltip:npc")      // tooltip:object|board|npc: the own pc put at the nearest usable interact object (InteractAction 0x12), billboard (0x18) or talkable interact npc with an interact function (0x11, the pc turned to it) in turn until that is the current action; the action tooltip shows its vfunc_6 caption at its vfunc_12 point lifted 75 (a shot); none in the field is logged as not run
            {
                var tfc = flow.GetTree().GetFirstNodeInGroup(FieldContents.Group) as FieldContents;
                var tip = hud.ActionTooltip;
                if (tfc == null || tip == null || !GodotObject.IsInstanceValid(live.player)) { Check($"{step}: the field and the tooltip", false); continue; }
                var tt = Ms2.Ui.GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage);
                var me = FieldPortals.ToMs2(live.player.GlobalPosition);
                static double Dt2(Ms2.Formats.Model.Vec3 a, Ms2.Formats.Model.Vec3 b) => (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) + (a.Z - b.Z) * (a.Z - b.Z);
                int code = step == "tooltip:npc" ? 0x11 : step == "tooltip:board" ? 0x18 : 0x12;
                var spots = new List<(string Name, Ms2.Formats.Model.Vec3 At, Func<string> Want)>();
                if (code == 0x11)
                    foreach (var n in (live.InteractNpcs?.All ?? new List<Ms2.Ui.InteractNpcEntry>()).Where(x => !x.Dead && x.Talkable && x.Row != null && !string.IsNullOrEmpty(x.Row.InteractFunction)).OrderBy(x => Dt2(x.Position, me)).Take(6))
                        spots.Add(($"npc {n.ObjectId} ({n.Row?.Id})", n.Position, () => Ms2.Ui.ActionCaption.Interact(tt.Common(0x634) ?? "", n.Row?.Name ?? "")));
                else
                    foreach (var o in (live.InteractObjects?.All ?? new List<Ms2.Ui.LiveInteractObject>()).Where(x => x.Row != null && live.InteractObjects.CanUse(x)
                                 && (code == 0x18 ? x.Kind == 8 : x.Kind != 8 && x.Kind != Ms2.Net.Packets.InteractObjectMessage.KindGathering))
                             .OrderBy(x => Dt2(x.Position, me)).Take(6))
                    {
                        string an = tt.StringTableText(0xb, o.RowId);
                        spots.Add(($"object {o.Name} row {o.RowId} kind {o.Kind}", o.Position,
                            () => code == 0x18 ? Ms2.Ui.ActionCaption.BillBoard(an, o.BoardText) : Ms2.Ui.ActionCaption.Interact(tt.Common(0x634) ?? "", an)));
                    }
                if (spots.Count == 0)
                {
                    var all = live.InteractNpcs?.All ?? new List<Ms2.Ui.InteractNpcEntry>();
                    string npcNote = code != 0x11 ? "" : $" ({all.Count} npcs, {all.Count(x => x.Row != null && !string.IsNullOrEmpty(x.Row.InteractFunction))} with an interact function, "
                        + $"{all.Count(x => x.Row != null && !string.IsNullOrEmpty(x.Row.InteractFunction) && x.Talkable)} of them talkable)";
                    GD.Print($"live: combat {step}: not run; none in the field{npcNote}");
                    continue;
                }
                bool shown = false;
                foreach (var sp in spots)
                {
                    live.player.GlobalPosition = FieldBuilder.ToGodotPoint(sp.At) + new Vector3(30, 5, 0);
                    live.player.Velocity = Vector3.Zero;
                    live.player.Face(new Vector3(-1, 0, 0));      // FindNearestNpc's useFront: the npc ahead of the own pc
                    await frames(20);
                    await until(() => live.ActionKeyCode(tfc.CurrentAction) == code && tip.ShownAction == code, 60);
                    GD.Print($"live: combat {step}: {sp.Name}: action {tfc.CurrentAction} (key {live.ActionKeyCode(tfc.CurrentAction)}), tooltip action {tip.ShownAction}, "
                        + $"caption \"{tip.ShownText}\", target {tip.ShownTarget}, at {tip.Place}");
                    if (tip.ShownAction != code) continue;
                    await frames(20);
                    string want = sp.Want();
                    var t = tip.ShownTarget;
                    Check($"{step}: {sp.Name}: the tooltip shows the caption (\"{want}\") at the target lifted 75",
                        want.Length > 0 && tip.ShownText == want && t is { } tv && Math.Abs(tv.X - sp.At.X) < 1 && Math.Abs(tv.Y - sp.At.Y) < 1 && Math.Abs(tv.Z - sp.At.Z - 75) < 1);
                    Shot($"tooltip_{step[8..]}.png");
                    shown = true;
                    break;
                }
                if (!shown) Check($"{step}: one of {spots.Count} takes the action key with the tooltip", false);
                continue;
            }
            if (step.StartsWith("tooltip:lift:"))      // tooltip:lift:x y z (a liftable's map point): the own pc put beside it until the lift (LiftCubeAction 0x15) is the current action; the tooltip shows GetActionCaption(0x63a, the lift item's name) at the centre (a shot); the action key lifts it (cube mode), then the put-down (PutDownLiftableAction 0xc, cube-mode map) shows common 0x63d (a shot) and the key puts it down
            {
                var tfc = flow.GetTree().GetFirstNodeInGroup(FieldContents.Group) as FieldContents;
                var tip = hud.ActionTooltip;
                if (tfc == null || tip == null || !GodotObject.IsInstanceValid(live.player)) { Check($"{step}: the field and the tooltip", false); continue; }
                var tt = Ms2.Ui.GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage);
                var lp = step[13..].Split(' ');
                var liftAt = new Ms2.Formats.Model.Vec3(float.Parse(lp[0]), float.Parse(lp[1]), float.Parse(lp[2]));
                live.player.GlobalPosition = FieldBuilder.ToGodotPoint(liftAt) + new Vector3(60, 40, 0);
                live.player.Velocity = Vector3.Zero;
                live.player.Face(new Vector3(-1, 0, 0));
                await frames(30);
                await until(() => live.ActionKeyCode(tfc.CurrentAction) == 0x15 && tip.ShownAction == 0x15, 60 * 3);
                await frames(20);
                var lift = live.Liftables.Find(live.Liftables.Polled);
                string want = lift == null ? "" : Ms2.Ui.ActionCaption.Lift(tt, true, lift.ItemId);
                GD.Print($"live: combat {step}: lift '{live.Liftables.Polled}' item {lift?.ItemId}: action {tfc.CurrentAction}, tooltip action {tip.ShownAction}, "
                    + $"caption \"{tip.ShownText}\", want \"{want}\", target {tip.ShownTarget}, at {tip.Place}");
                Check($"{step}: the tooltip shows the lift caption (\"{want}\") at the centre",
                    tip.ShownAction == 0x15 && want.Length > 0 && tip.ShownText == want && tip.ShownTarget == null);
                Shot("tooltip_lift.png");
                if (tip.ShownAction != 0x15) continue;
                await PressActionKey(frames);
                await until(() => live.CubeCraft.InCubeMode, 60 * 5);
                await frames(30);
                await until(() => live.ActionKeyCode(tfc.CurrentAction) == 0xc && tip.ShownAction == 0xc, 60 * 3);
                await frames(20);
                string wantDown = tt.Common(0x63d) ?? "";
                GD.Print($"live: combat {step}: cube mode {live.CubeCraft.InCubeMode}: action {tfc.CurrentAction}, tooltip action {tip.ShownAction}, "
                    + $"caption \"{tip.ShownText}\", want \"{wantDown}\"");
                Check($"{step}: carrying, the tooltip shows the put-down caption (\"{wantDown}\")",
                    live.CubeCraft.InCubeMode && tip.ShownAction == 0xc && wantDown.Length > 0 && tip.ShownText == wantDown);
                Shot("tooltip_putdown.png");
                if (!live.CubeCraft.InCubeMode) continue;
                var guideAt = live.CubeCraft.Current?.Cell;
                await PressActionKey(frames);
                await until(() => !live.CubeCraft.InCubeMode, 60 * 5);
                await frames(30);
                Check($"{step}: the put-down ended the carry and the put-down tooltip is gone", !live.CubeCraft.InCubeMode && tip.ShownAction != 0xc);
                // the cube it stands as is the lift again (CubeLifts)
                // it may stand a cell lower than the first, in reach from one side only
                for (int side = 0; side < 4 && guideAt is { } ga && live.Liftables.Find(live.Liftables.Polled)?.CubeKey == null; side++)
                {
                    var off = new Vector3(side == 0 ? 100 : side == 1 ? -100 : 0, 10, side == 2 ? 100 : side == 3 ? -100 : 0);
                    live.player.GlobalPosition = FieldBuilder.ToGodotPoint(new Ms2.Formats.Model.Vec3(ga.X, ga.Y, ga.Z)) + off;
                    live.player.Velocity = Vector3.Zero;
                    live.player.Face(new Vector3(-off.X, 0, -off.Z));
                    await frames(40);
                    GD.Print($"live: combat {step}: beside the cube at {ga}, side {side}: pc {live.OwnPoint}, lift '{live.Liftables.Polled}'");
                }
                await until(() => live.Liftables.Find(live.Liftables.Polled)?.CubeKey != null && live.ActionKeyCode(tfc.CurrentAction) == 0x15, 60 * 5);
                await frames(20);
                var down = live.Liftables.Find(live.Liftables.Polled);
                GD.Print($"live: combat {step}: put down: lift '{live.Liftables.Polled}' item {down?.ItemId} cube {down?.CubeKey}, action {tfc.CurrentAction}");
                Shot("lift_down.png");
                Check($"{step}: the thing put down is the current lift, a cube's", down?.CubeKey != null && live.ActionKeyCode(tfc.CurrentAction) == 0x15);
                if (down?.CubeKey is not { } cube) continue;
                await PressActionKey(frames);
                await until(() => live.CubeCraft.InCubeMode, 60 * 5);
                await frames(60);
                var cubes = triggerFieldOf(live)?.PlacedCubes;
                GD.Print($"live: combat {step}: lifted again: cube mode {live.CubeCraft.InCubeMode}, state {down.State}, shown {cubes?.LiftShown(cube)}");
                Shot("lift_again.png");
                Check($"{step}: it is lifted again and gone from its cell", live.CubeCraft.InCubeMode && cubes?.LiftShown(cube) != true);
                if (!live.CubeCraft.InCubeMode) continue;
                await PressActionKey(frames);
                await until(() => !live.CubeCraft.InCubeMode, 60 * 5);
                continue;
            }
            if (step == "tooltip:taxi" || step == "tooltip:portal")      // tooltip:taxi|portal: the own pc put at the nearest taxi station (TaxiStationAction 8) or in the nearest shown portal with a box and a target (PortalAction 0x13; not a kind 1 portal, which moves at once) until that is the current action; the action tooltip shows its vfunc_6 caption (the portal's at its point lifted 75), a shot
            {
                var tfc = flow.GetTree().GetFirstNodeInGroup(FieldContents.Group) as FieldContents;
                var tip = hud.ActionTooltip;
                if (tfc == null || tip == null || !GodotObject.IsInstanceValid(live.player)) { Check($"{step}: the field and the tooltip", false); continue; }
                var tt = Ms2.Ui.GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage);
                var me = FieldPortals.ToMs2(live.player.GlobalPosition);
                bool taxi = step == "tooltip:taxi";
                int code = taxi ? 8 : 0x13;
                string want = "", what = "";
                Ms2.Formats.Model.Vec3? wantTarget = null;
                if (taxi)
                {
                    if (live.TaxiAction.Stations.Count == 0) { GD.Print($"live: combat {step}: not run; no taxi station in the field"); continue; }
                    var st = live.TaxiAction.Stations.OrderBy(x => (x - me).X * (x - me).X + (x - me).Y * (x - me).Y).First();
                    live.player.GlobalPosition = FieldBuilder.ToGodotPoint(st) + new Vector3(40, 5, 0);
                    live.player.Velocity = Vector3.Zero;
                    want = tt.Common(0x64a) ?? "";
                    what = $"station at {st}";
                }
                else
                {
                    var pt = live.Portals?.All.Where(x => x.HasEntity && x.HasBox && x.Glow && x.Shown && x.Kind != 1 && x.TargetMap != 0)
                        .OrderBy(x => (x.Center - me).X * (x.Center - me).X + (x.Center - me).Y * (x.Center - me).Y).FirstOrDefault();
                    if (pt == null || !tfc.StandInPortal(pt.Id)) { GD.Print($"live: combat {step}: not run; no shown portal with a box and a target"); continue; }
                    want = Ms2.Ui.ActionCaption.Portal(tt, true, pt.Type, pt.TargetMap,
                        id => Ms2.Formats.World.FieldData.FindById(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), id));
                    wantTarget = pt.Type == 5 ? pt.Position with { Z = pt.Position.Z + 75 } : pt.Position;
                    wantTarget = wantTarget.Value with { Z = wantTarget.Value.Z + 75 };
                    what = $"portal {pt.Id} type {pt.Type} to {pt.TargetMap}";
                }
                await frames(20);
                await until(() => live.ActionKeyCode(tfc.CurrentAction) == code && tip.ShownAction == code, 60 * 2);
                await frames(20);
                GD.Print($"live: combat {step}: {what}: action {tfc.CurrentAction}, tooltip action {tip.ShownAction}, caption \"{tip.ShownText}\", want \"{want}\", "
                    + $"target {tip.ShownTarget}, at {tip.Place}");
                var tv = tip.ShownTarget;
                Check($"{step}: {what}: the tooltip shows the caption (\"{want}\"){(taxi ? " at the centre" : " at the portal lifted 75")}",
                    tip.ShownAction == code && want.Length > 0 && tip.ShownText == want
                    && (taxi ? tv == null : tv is { } v && wantTarget is { } w && Math.Abs(v.X - w.X) < 1 && Math.Abs(v.Y - w.Y) < 1 && Math.Abs(v.Z - w.Z) < 1));
                Shot($"tooltip_{step[8..]}.png");
                if (!taxi) { live.player.GlobalPosition += new Vector3(0, 0, 600); await frames(30); }
                continue;
            }
            if (step.StartsWith("tooltip:gather:"))      // tooltip:gather:<interact id>: the own pc put at that gathering object (no walk) until the action key's current action is gathering (4); the action tooltip (UIActionTooltip 0x4e5c) shows the gathering caption with the key, a shot; then the key starts the gathering and the tooltip hides while it runs (StateInteraction 0x19) and is back after it
            {
                bool byRecipe = step[15..].StartsWith('r');      // tooltip:gather:r<recipe id>: the nearest object of that gathering recipe
                int id = int.Parse(byRecipe ? step[16..] : step[15..]);
                var tfc = flow.GetTree().GetFirstNodeInGroup(FieldContents.Group) as FieldContents;
                var tip = hud.ActionTooltip;
                var io = live.InteractObjects;
                Ms2.Ui.LiveInteractObject o = null;
                await until(() => live.player != null && (o = io?.All.FirstOrDefault(x => byRecipe ? x.Row?.GatheringRecipeId == id && x.State != 2 : x.RowId == id)) != null, 60 * 20);
                Check($"{step}: the gathering object in the field ({o?.Name}, state {o?.State})", o != null && tfc != null && tip != null);
                if (o == null || tfc == null || tip == null) continue;
                live.player.GlobalPosition = FieldBuilder.ToGodotPoint(o.Position) + new Vector3(40, 5, 0);
                live.player.Velocity = Vector3.Zero;
                await until(() => live.ActionKeyCode(tfc.CurrentAction) == 4 && tip.ShownAction == 4, 60 * 5);
                await frames(30);
                string cap = live.ActionKeyCaption(4);
                GD.Print($"live: combat {step}: action {tfc.CurrentAction} (key {live.ActionKeyCode(tfc.CurrentAction)}), tooltip action {tip.ShownAction}, "
                    + $"key \"{tip.ShownKeyText}\", kind {tip.ShownKind}, caption \"{tip.ShownText}\", at {tip.Place}");
                Check($"{step}: the tooltip shows the gathering caption with the key (\"{cap}\")",
                    tip.ShownAction == 4 && cap.Length > 0 && tip.ShownText == cap && tip.ShownKeyText.Length > 0 && tip.ShownKind == "key");
                Shot($"tooltip_gather_{id}.png");
                await PressActionKey(frames);
                bool running = false, hidden = false;
                await until(() => (running = live.OwnCurStateIdNow == 0x19) && (hidden = tip.ShownAction < 0), 60 * 3);
                GD.Print($"live: combat {step}: after the key: state {live.OwnCurStateIdNow}, casting {io.IsCasting}, tooltip action {tip.ShownAction}");
                if (running) Shot($"tooltip_gather_{id}_busy.png");
                Check($"{step}: the tooltip hides while the gathering runs (state 0x19)", running && hidden);
                await until(() => live.OwnCurStateIdNow != 0x19, 60 * 15);
                await until(() => tip.ShownAction == 4, 60 * 3);
                GD.Print($"live: combat {step}: after the gathering: tooltip action {tip.ShownAction}, caption \"{tip.ShownText}\"");
                Check($"{step}: the tooltip is back after the gathering", tip.ShownAction == 4 || live.ActionKeyCode(tfc.CurrentAction) != 4);
                continue;
            }
            if (step.StartsWith("at:"))      // at:x y z: the own pc put at that map point (no walk), a sync record forced for it, then 1 s
            {
                var ap = step[3..].Split(' ').Select(float.Parse).ToArray();
                if (GodotObject.IsInstanceValid(live.player))
                {
                    live.player.GlobalPosition = FieldBuilder.ToGodotPoint(new Ms2.Formats.Model.Vec3(ap[0], ap[1], ap[2]));
                    live.player.Velocity = Vector3.Zero;
                    // a put is no move: an idle rider makes no record by itself (no one-second term on the mount), so the
                    // server would keep the old point and its trigger boxes would never see the new one
                    live.player.ForceSyncStep();
                }
                await frames(60);
                continue;
            }
            if (step.StartsWith("fish:"))      // fish:<rod item id>[:<secs>]: the rod given when missing, the pc faced to each side in turn and the rod used from the bag until the server prepares the cast (Fishing 0), the float and its cubes, the action key's cast (Fishing 9) once the fish line allows it, the bite, the float game (the action key tapped), the result (Fishing 8 sent, the result packet)
            {
                var fp = step[5..].Split(':');
                int rodId = int.Parse(fp[0]);
                int fishSecs = fp.Length > 1 ? int.Parse(fp[1]) : 120;
                var me = live.player;
                var ffc = flow.GetTree().GetFirstNodeInGroup(FieldContents.Group) as FieldContents;
                if (!GodotObject.IsInstanceValid(me) || ffc == null) { Check($"{step}: the player and the field", false); continue; }
                Ms2.Net.Packets.FishingMessage.Result got = null;
                var errors = new List<string>();
                int cubeMsgs = 0;
                Action<Ms2.Net.Packets.FishingMessage> onFish = m =>
                {
                    if (m is Ms2.Net.Packets.FishingMessage.Result r) got = r;
                    else if (m is Ms2.Net.Packets.FishingMessage.Error e) errors.Add($"error {e.Code}");
                    else if (m is Ms2.Net.Packets.FishingMessage.Cubes) cubeMsgs++;
                };
                live.FishingMessageReceived += onFish;
                if (!live.Items.All.Any(e => e.Id == rodId)) { hud.SubmitChatLine($"/item {rodId}"); await until(() => live.Items.All.Any(e => e.Id == rodId), 60 * 5); await frames(30); }
                Check($"{step}: rod {rodId} in the bag", live.Items.All.Any(e => e.Id == rodId));
                // the server fishes the blocks ahead and below (FishingManager.GetFishingBlocks): the four faces are tried
                var faces = new[] { new Vector3(1, 0, 0), new Vector3(-1, 0, 0), new Vector3(0, 0, 1), new Vector3(0, 0, -1) };
                foreach (var face in faces)
                {
                    me.Face(face);
                    await frames(20);
                    long uid = 0;
                    for (int t = 0; t < 20 && (uid = hud.UseItemScripted(rodId)) < 0; t++) await frames(10);
                    await frames(10);
                    GD.Print($"live: combat {step}: rod used {uid} ({hud.UseItemWhy}) facing {face} at {me.GlobalPosition}");
                    await until(() => live.Fishing.Fishing || errors.Count > 0, 60 * 4);
                    if (live.Fishing.Fishing) break;
                    GD.Print($"live: combat {step}: not fishing facing {face}: {string.Join(" ", errors)}");
                    errors.Clear();
                }
                bool started = live.Fishing.Fishing;
                Check($"{step}: the server prepared the cast (rod uid {live.Fishing.RodUid})", started);
                if (!started) { live.FishingMessageReceived -= onFish; continue; }
                await until(() => live.Fishing.FloatPosition != null && live.Fishing.Cubes.Count > 0, 60 * 10);
                GD.Print($"live: combat {step}: float {live.Fishing.FloatPosition} cell {live.Fishing.FloatCell}, cubes {live.Fishing.Cubes.Count}, fish at the float {(live.Fishing.Cubes.TryGetValue(live.Fishing.FloatCell, out var fc) ? fc.FishId : 0)}");
                Check($"{step}: the float and the fish cubes arrived", live.Fishing.FloatPosition != null && live.Fishing.Cubes.Count > 0);
                Shot("fishing_float.png");
                // the action key casts once the fish line's wait timer is over and a fish is at the float's cell
                await until(() => live.PollFishingCast() && ffc.CurrentAction == Ms2.Ui.ActionKeyTarget.Fishing, 60 * 20);
                Check($"{step}: the fishing key is the current action and the poll allows the cast (action {ffc.CurrentAction})", ffc.CurrentAction == Ms2.Ui.ActionKeyTarget.Fishing && live.PollFishingCast());
                Shot("fishing_cast_tooltip.png");
                bool shot = false;
                int casts = 0, misses = 0;
                for (int f = 0, last = -9999; f < 60 * fishSecs && !(shot && got != null); f++)
                {
                    await frames(1);
                    if (got != null && !shot)      // a bite the server made a plain one (no fight game): Fishing 8 went out, the next cast follows
                    {
                        misses++;
                        GD.Print($"live: combat {step}: cast {casts} result without a float game: fish {got.FishId} size {got.Size} success {got.Success}");
                        got = null;
                    }
                    if (f - last > 60 * 6 && live.Fishing.BiteEnd == 0 && !hud.FishingFloatOpenScripted && live.PollFishingCast())
                    {
                        last = f;
                        casts++;
                        await PressActionKey(frames);       // FishingAction::vfunc_2: Fishing mode 9 with the float's cell
                        GD.Print($"live: combat {step}: cast {casts} sent (bite end {live.Fishing.BiteEnd})");
                    }
                    if (hud.FishingFloatOpenScripted)
                    {
                        if (!shot) { shot = true; GD.Print($"live: combat {step}: float game {hud.FishingFloatText()}"); Shot("fishing_float_game.png"); }
                        if (f % 20 == 0) { hud.FishingFloatKeyScripted(true); await frames(8); hud.FishingFloatKeyScripted(false); }
                    }
                }
                Check($"{step}: the float game opened on a bite ({casts} casts, {misses} plain bites)", shot);
                await until(() => got != null, 60 * 10);
                Check($"{step}: the result arrived ({(got == null ? "none" : $"fish {got.FishId} size {got.Size} success {got.Success}")})", got != null);
                await frames(30);
                Shot("fishing_result.png");
                GD.Print($"live: combat {step}: result {(got == null ? "none" : $"fish {got.FishId} size {got.Size} success {got.Success}")}, mastery {live.Mastery.Get(1)}");
                live.FishingMessageReceived -= onFish;
                hud.SubmitChatLine("/fishstop");
                if (live.Fishing.Fishing) live.FishingStop();
                await frames(60);
                continue;
            }
            if (step.StartsWith("fishexit:"))      // fishexit:<rod>:<how>[:<args>]: the rod used until the server prepares the cast and the float arrives, then one StateFishing (0x2d) exit, checked as the client leaves it (the own state back to Idle, fishing over, the rod off, the float dialog shut); the stop is Esc's / the rod's second use (FishingStop, SendFishingMode1): move (the four arrow keys keep the state and steer the float, StateFishingFloat::vfunc_8 :597-607, then the stop), jump (the jump key keeps the state and the float, then the stop), skill:<skill id>|key (the skill cast, or the first skill key pressed: StateFishing::vfunc_8's FUN_1417b9460), hit:<npc id>:<skill id> (the npc spawned and made to cast the skill on the pc, StateFishing::vfunc_6), float[:<secs>] (casts until the float game opens, then the stop: the float dialog closes with the state), warp:<map id> (the field left), logout (the forced quit's return to the login scene; ends the run), loop:<n> (n casts each left with the stop, the object count after a GC printed after the first and the last)
            {
                var xp = step[9..].Split(':');
                int rodId = int.Parse(xp[0]);
                string how = xp[1];
                int reps = how == "loop" ? int.Parse(xp[2]) : 1;
                var xfc = flow.GetTree().GetFirstNodeInGroup(FieldContents.Group) as FieldContents;
                if (!GodotObject.IsInstanceValid(live.player) || xfc == null) { Check($"{step}: the player and the field", false); continue; }
                if (!live.Items.All.Any(e => e.Id == rodId)) { hud.SubmitChatLine($"/item {rodId}"); await until(() => live.Items.All.Any(e => e.Id == rodId), 60 * 5); await frames(30); }
                async Task<bool> Prepare()
                {
                    foreach (var face in new[] { new Vector3(1, 0, 0), new Vector3(-1, 0, 0), new Vector3(0, 0, 1), new Vector3(0, 0, -1) })
                    {
                        live.player.Face(face);
                        await frames(20);
                        for (int t = 0; t < 20 && hud.UseItemScripted(rodId) < 0; t++) await frames(10);
                        await until(() => live.Fishing.Fishing, 60 * 4);
                        if (live.Fishing.Fishing) break;
                    }
                    if (!live.Fishing.Fishing) return false;
                    await until(() => live.Fishing.FloatPosition != null && live.Fishing.Cubes.Count > 0 && live.player.State == Player.MoveState.Fishing, 60 * 10);
                    await frames(30);
                    return live.player.State == Player.MoveState.Fishing;
                }
                async Task ArrowKey(Key key, int hold)
                {
                    Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
                    await frames(hold);
                    Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
                }
                long ObjectsAfterGc() { System.GC.Collect(); System.GC.WaitForPendingFinalizers(); System.GC.Collect(); return (long)Performance.GetMonitor(Performance.Monitor.ObjectCount); }
                bool Left() => !live.Fishing.Fishing && GodotObject.IsInstanceValid(live.player) && live.player.State != Player.MoveState.Fishing && live.player.FishingRodId == 0 && !hud.FishingFloatOpenScripted;
                string Where() => GodotObject.IsInstanceValid(live.player) ? $"state {live.player.State}, fishing {live.Fishing.Fishing}, rod {live.player.FishingRodId}, float dialog {(hud.FishingFloatOpenScripted ? "open" : "shut")}" : "no player";
                long objects0 = 0, objects1 = 0;
                int BagCount(int id) => (int)live.Items.All.Where(e => e.Id == id).Sum(e => Math.Max(1L, (long)e.Amount));
                if (how == "bait")     // bait:<bait item>:<auto fishing buff>[:<secs>]: the bait given and picked, the auto fishing buff put on
                {
                    int baitId = int.Parse(xp[2]);
                    if (BagCount(baitId) == 0) { hud.SubmitChatLine($"/item {baitId} -a 3"); await until(() => BagCount(baitId) > 0, 60 * 5); await frames(30); }
                    live.Fishing.BaitId = baitId;
                    hud.SubmitChatLine($"/buff {xp[3]} -d 900");
                    await frames(60);
                }
                for (int rep = 0; rep < reps; rep++)
                {
                    if (rep == 0 && how == "loop") { await frames(30); objects0 = ObjectsAfterGc(); }
                    bool ready = await Prepare();
                    if (!ready) { Check($"{step}: cast {rep + 1}: the server prepared the cast ({Where()})", false); break; }
                    if (reps == 1) Shot($"fishexit_{how}_0.png");
                    string why = how;
                    switch (how)
                    {
                        case "move":     // StateFishing::vfunc_8 (:360-382) has no move exit; the keys are the float's move target in 0x7a
                        {
                            var f0 = live.Fishing.FloatPosition;
                            float most = 0f;
                            Key mostKey = Key.None;
                            foreach (var key in new[] { Key.Up, Key.Left, Key.Down, Key.Right })
                            {
                                var a = live.Fishing.FloatPosition;
                                await ArrowKey(key, 30);
                                await frames(10);
                                float d = a is { } p0 && live.Fishing.FloatPosition is { } p1 ? System.Numerics.Vector3.Distance(p0, p1) : 0f;
                                GD.Print($"live: combat {step}: {key} moved the float {d:0} to {live.Fishing.FloatPosition} (cell {live.Fishing.FloatCell}), {Where()}");
                                if (d > most) { most = d; mostKey = key; }
                                if (!live.Fishing.Fishing || live.player.State != Player.MoveState.Fishing) break;
                            }
                            Check($"{step}: the move keys kept StateFishing ({Where()})", live.Fishing.Fishing && live.player.State == Player.MoveState.Fishing);
                            Check($"{step}: the move keys steered the float (most {most:0} by {mostKey}, {f0} -> {live.Fishing.FloatPosition})", most > 0f);
                            Shot("fishexit_move_steered.png");
                            why += $" (steered {most:0} by {mostKey}), then the stop";
                            live.FishingStop();
                            break;
                        }
                        case "jump":     // the jump key through the engine input (MoveInput reads C / Alt each frame); StateFishing has no jump exit
                        {
                            var f0 = live.Fishing.FloatPosition;
                            await ArrowKey(Key.C, 6);
                            await frames(60);
                            Check($"{step}: the jump key kept StateFishing and the float ({Where()}, float {f0} -> {live.Fishing.FloatPosition})",
                                live.Fishing.Fishing && live.player.State == Player.MoveState.Fishing && live.Fishing.FloatPosition == f0);
                            why += ", then the stop";
                            live.FishingStop();
                            break;
                        }
                        case "loop": live.FishingStop(); break;
                        case "skill" when xp[2] == "key":     // the first skill key a press casts from (the number row, then QWER / ASDF key ids)
                        {
                            // a key whose skill is not learnt is refused before any cast (FUN_141764e30, skillslot.cpp:2084) and keeps
                            // the state: the next key is pressed until one casts and fishing ends
                            int used = 0;
                            var refused = new List<int>();
                            foreach (int dik in new[] { 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 16, 17, 18, 19, 30, 31, 32, 33 })
                            {
                                if (!hud.CastKeyPressScripted(dik)) continue;
                                await frames(20);
                                if (!live.Fishing.Fishing) { used = dik; break; }
                                refused.Add(dik);
                            }
                            why += $" key id {used} (still fishing after keys [{string.Join(' ', refused)}])";
                            break;
                        }
                        case "skill": why += $" {(hud.CastSkillScripted(uint.Parse(xp[2])) ? "cast" : "refused")}"; break;
                        case "hit":
                        {
                            int nid = int.Parse(xp[2]), added = npcs;
                            hud.SubmitChatLine("/npc " + nid);
                            await until(() => npcs > added && lastNpc?.Row?.Id == nid, 60 * 5);
                            var hn = lastNpc;
                            await frames(60);
                            int hits0 = live.LiveOwnHits;
                            why += $" npc {hn?.ObjectId} {(hud.SubmitChatLine($"/mob-attack {xp[3]} -o {hn?.ObjectId}") ? "attack sent" : "no chat window")}";
                            // a record of no damage keeps the state (PC::vfunc_33 runs vfunc_6 only for a total below 0 or a push,
                            // pc.cpp:921); the skill's points land one after another, so the first one of damage is waited for
                            await until(() => !live.Fishing.Fishing, 60 * 15);
                            why += $", {live.LiveOwnHits - hits0} record(s) on the own player";
                            break;
                        }
                        case "float":
                        {
                            int secs = xp.Length > 2 ? int.Parse(xp[2]) : 90;
                            await until(() => live.PollFishingCast() && xfc.CurrentAction == Ms2.Ui.ActionKeyTarget.Fishing, 60 * 20);
                            for (int f = 0, last = -9999; f < 60 * secs && !hud.FishingFloatOpenScripted; f++)
                            {
                                await frames(1);
                                if (f - last > 60 * 6 && live.Fishing.BiteEnd == 0 && live.PollFishingCast()) { last = f; await PressActionKey(frames); }
                            }
                            Check($"{step}: the float game opened ({Where()})", hud.FishingFloatOpenScripted);
                            Shot("fishexit_float_open.png");
                            live.FishingStop();
                            break;
                        }
                        case "bait":     // a catch with the auto buff on turns auto fishing on (the result's flag); then CFishingManager::Update's 1000 ms bait tick is watched
                        {
                            int baitId = int.Parse(xp[2]), secs = xp.Length > 4 ? int.Parse(xp[4]) : 20;
                            // taken before the catch: the first 1000 ms tick after auto turns on already uses the bait
                            var before = new HashSet<uint>(live.OwnBuffList?.Buffs.Select(b => b.Id) ?? Enumerable.Empty<uint>());
                            int count0 = BagCount(baitId);
                            await until(() => live.PollFishingCast() && xfc.CurrentAction == Ms2.Ui.ActionKeyTarget.Fishing, 60 * 20);
                            for (int f = 0, last = -9999; f < 60 * 120 && !live.Fishing.AutoFishing && live.Fishing.Fishing; f++)
                            {
                                await frames(1);
                                if (f - last > 60 * 6 && live.Fishing.BiteEnd == 0 && live.PollFishingCast()) { last = f; await PressActionKey(frames); }
                            }
                            Check($"{step}: a catch with the auto fishing buff on turned auto fishing on (auto {live.Fishing.AutoFishing}, {Where()})", live.Fishing.AutoFishing && live.Fishing.Fishing);
                            int uses = Math.Max(0, count0 - BagCount(baitId)), prev = BagCount(baitId);
                            GD.Print($"live: combat {step}: auto on: bait {count0} -> {prev} in the bag");
                            string added = "";
                            for (int sec = 0; sec < secs && live.Fishing.Fishing; sec++)
                            {
                                await frames(60);
                                int now = BagCount(baitId);
                                if (now < prev) uses += prev - now;
                                prev = now;
                                added = string.Join(" ", live.OwnBuffList?.Buffs.Where(b => !before.Contains(b.Id)).Select(b => b.Id) ?? Enumerable.Empty<uint>());
                                GD.Print($"live: combat {step}: second {sec + 1}: bait {now} in the bag, uses {uses}, new buffs [{added}], auto {live.Fishing.AutoFishing}, fishing {live.Fishing.Fishing}");
                            }
                            Check($"{step}: the bait was used once with its buff off and not again while the buff stayed on ({count0} -> {prev}, new buffs [{added}])", uses == 1 && added.Length > 0);
                            Shot("fishexit_bait_on.png");
                            live.FishingStop();
                            break;
                        }
                        case "warp": hud.SubmitChatLine("/warp " + xp[2]); break;
                        case "logout":
                            GD.Print($"live: combat {step}: before the quit, {Where()}");
                            _ = live.SendRequestQuitAndDisconnect();
                            live.ReturnToLoginScene();
                            await frames(30);
                            Check($"{step}: the return to the login scene ended fishing (fishing {live.Fishing.Fishing}, float {live.Fishing.FloatPosition?.ToString() ?? "none"}, guides cleared, own pc {(GodotObject.IsInstanceValid(live.player) ? "kept" : "dropped")})",
                                !live.Fishing.Fishing && live.Fishing.FloatPosition == null && !GodotObject.IsInstanceValid(live.player));
                            flow.GetTree().Quit(0);
                            return;
                    }
                    await until(Left, 60 * (how == "warp" ? 30 : 6));
                    bool left = Left();
                    GD.Print($"live: combat {step}: cast {rep + 1}: {why}: {Where()}");
                    if (reps == 1 || !left) { Check($"{step}: the {how} exit left StateFishing ({Where()})", left); Shot($"fishexit_{how}_1.png"); }
                    if (!left) break;
                    await frames(60);
                    if (rep == 0 && how == "loop") objects1 = ObjectsAfterGc();
                }
                if (how == "loop")
                {
                    long objects2 = ObjectsAfterGc();
                    GD.Print($"live: combat {step}: objects before {objects0}, after the first cast {objects1}, after cast {reps} {objects2}");
                    Check($"{step}: {reps} casts left the object count where the first one did ({objects1} -> {objects2})", objects1 > 0 && objects2 <= objects1);
                }
                continue;
            }
            if (step.StartsWith("mastery:housing:"))      // mastery:housing:<furniture item>: the mastery dialog's housing tab shows the item's category page; an unpriced item is listed only while the furnishing storage holds it
            {
                int fid = int.Parse(step[16..]);
                string page = "";
                bool listed = false;
                for (int t = 0; t < 40 && (page = hud.MasteryHousingPageScripted(fid, out listed)) == "not loaded"; t++) await frames(10);
                await frames(30);
                bool stored = live.StoredFurnishing.ContainsValue(fid);
                GD.Print($"live: combat {step}: stored {stored} ({live.StoredFurnishing.Count} stacks), in the bag {live.Items.All.Any(e => e.Id == fid)}, {page}, listed {listed}");
                Check($"{step}: the furniture page lists the item exactly when it is priced or stored ({page}, stored {stored}, listed {listed})", page.StartsWith("category") && listed == (page.Contains("priced True") || stored));
                Shot($"mastery_housing_{fid}.png");
                continue;
            }
            if (step.StartsWith("mastery:states:"))      // mastery:states:<sub-tab>:<type>: the gathering tab's sub-tab and the type's first recipes' state texts (in a house field after the home word)
            {
                var a = step[15..].Split(':');
                int sub = int.Parse(a[0]), type = int.Parse(a[1]);
                string states = "";
                for (int t = 0; t < 40 && (states = hud.MasteryRecipeStatesScripted(sub, type)) == "not loaded"; t++) await frames(10);
                await frames(60);
                GD.Print($"live: combat {step}: map {live.CurrentEntry?.MapId}, plot mode {live.CubeMap.PlotMode}, owner {(live.CubeMap.Owner == live.OwnAccountId ? "own" : "other")}: {states}");
                Check($"{step}: the recipe state texts ({states})", states != "not loaded" && states.Length > 0);
                Shot($"mastery_states_{type}.png");
                continue;
            }
            if (step.StartsWith("mastery:craft:") || step.StartsWith("mastery:scroll:"))      // mastery:craft:<recipe id> / mastery:scroll:<recipe id>: the mastery dialog's craft box for the recipe answered (the count it holds, 1), the cast, the craft sent (Mastery 2 / EnchantScroll 4) and the answer
            {
                bool scroll = step.StartsWith("mastery:scroll:");
                int rid = int.Parse(step[(scroll ? 15 : 14)..]);
                var bagBefore = live.Items.All.GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.Sum(e => e.Amount));
                int before = bagBefore.Values.Sum();
                string pre = "";
                for (int t = 0; t < 40 && (pre = hud.MasteryCraftBlockedScripted(rid)) == "not loaded"; t++) await frames(10);
                GD.Print($"live: combat {step}: precheck {pre}, items {before}, ingredients {hud.MasteryRecipeIngredientsScripted(rid)}, bag [{string.Join(" ", bagBefore.Where(kv => kv.Key >= 33000000 && kv.Key < 34000000).Select(kv => $"{kv.Key}x{kv.Value}"))}]");
                bool opened = false;
                for (int t = 0; t < 20 && !(opened = hud.MasteryCraftBoxScripted(rid, scroll)); t++) await frames(10);
                await frames(15);
                var box = hud.ShownBoxScripted();
                GD.Print($"live: combat {step}: box {(box == null ? "none" : $"type 0x{box.Type:x} \"{box.Msg}\"")}");
                Check($"{step}: the craft box opened", opened && box != null);
                Shot(scroll ? "mastery_scroll_box.png" : "mastery_craft_box.png");
                if (box == null) continue;
                Check($"{step}: the count typed into the box's input", hud.BoxTypeScripted(box, "1"));
                hud.BagBoxAnswerScripted(box, 0, box.Extra);
                await frames(10);
                var st = hud.MasteryCraftStateScripted();
                GD.Print($"live: combat {step}: craft state type {st.Type} total {st.Total} done {st.Done} pending {st.Pending}");
                Check($"{step}: the craft started (total {st.Total})", st.Total >= 1);
                await frames(90);
                Shot(scroll ? "mastery_scroll_cast.png" : "mastery_craft_cast.png");
                await until(() => hud.MasteryCraftStateScripted().Total == 0, 60 * 15);
                await frames(60);
                var bagAfter = live.Items.All.GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.Sum(e => e.Amount));
                int after = bagAfter.Values.Sum();
                var changed = bagAfter.Keys.Union(bagBefore.Keys).Where(k => bagBefore.GetValueOrDefault(k) != bagAfter.GetValueOrDefault(k)).Select(k => $"{k}:{bagBefore.GetValueOrDefault(k)}->{bagAfter.GetValueOrDefault(k)}").ToList();
                GD.Print($"live: combat {step}: craft done: state {hud.MasteryCraftStateScripted()}, item amounts {before} -> {after}, changed [{string.Join(" ", changed)}]");
                Check($"{step}: the craft ran out and the bag changed ({string.Join(" ", changed)})", hud.MasteryCraftStateScripted().Total == 0 && changed.Count > 0);
                Shot(scroll ? "mastery_scroll_done.png" : "mastery_craft_done.png");
                continue;
            }
            if (step == "dswatch")      // dswatch: every DarkStream packet (0xC5) from here on logged with the time, the score dialog and the result window state
            {
                if (!live.darkStreamWatched) live.DarkStreamReceived += p => GD.Print($"live: dark stream packet mode {p.Mode} score {p.Score} at {Time.GetTicksMsec()}: score dialog {hud.DarkStreamScoreOpenScripted}, result {hud.DarkStreamResultScripted}");
                live.darkStreamWatched = true;
                continue;
            }
            if (step.StartsWith("dsshot:"))      // dsshot:<name>: the dark stream state logged and a shot
            {
                GD.Print($"live: combat {step}: field {live.FieldId}, score dialog {hud.DarkStreamScoreOpenScripted}, result {hud.DarkStreamResultScripted}");
                Shot(step[7..] + ".png");
                continue;
            }
            if (step.StartsWith("darkstream:"))      // darkstream:<dungeon room id>[:<secs>]: the room made through the GM dungeon command (the client's create request path), the DarkStream packets the field sends counted (Open 0, score 1, result 2), the score dialog (0x4ee4) and the result window shot
            {
                var dp = step[11..].Split(':');
                int room = int.Parse(dp[0]);
                int dsecs = dp.Length > 1 ? int.Parse(dp[1]) : 90;
                var modes = new List<string>();
                Action<Ms2.Net.Packets.DarkStreamPacket> onDs = p => modes.Add($"{p.Mode}");
                live.DarkStreamReceived += onDs;
                hud.SubmitChatLine($"/dungeon {room}");
                int? lobbyField = live.FieldId;
                await until(() => live.FieldId != lobbyField, 60 * 30);                              // the command puts the player in the room's lobby
                await frames(120);
                GD.Print($"live: combat {step}: in the lobby, field {live.FieldId}; the type 9 portal's request enters the first field");
                live.SendParty(new Ms2.Net.Packets.RoomDungeonPortalRequest());                     // PortalAction::SendRoomDungeon: lobby -> the room's first field
                await until(() => modes.Count > 0, 60 * dsecs);
                GD.Print($"live: combat {step}: field {live.FieldId}, DarkStream modes [{string.Join(" ", modes)}], score dialog {hud.DarkStreamScoreOpenScripted}");
                Check($"{step}: the field sent DarkStream (field {live.FieldId})", modes.Count > 0);
                await frames(60);
                Shot("darkstream_open.png");
                await until(() => modes.Contains("2"), 60 * 30);
                GD.Print($"live: combat {step}: DarkStream modes [{string.Join(" ", modes)}], result {hud.DarkStreamResultScripted}");
                if (modes.Contains("2")) { await frames(60); Shot("darkstream_result.png"); }
                live.DarkStreamReceived -= onDs;
                continue;
            }
            if (step.StartsWith("holdattack:"))      // holdattack:<npc id>:<frames>[:<skill id>]: spawns the npc, holds on to it by the action key (as hold:; with a skill id 6 frames into its cast), then the attack key held down for that many frames through the input path (a player's press), the own state, skill and target each 10 frames with shots, released, and the state 2 s later
            {
                var hap = step[11..].Split(':');
                int nid = int.Parse(hap[0]);
                int held = hap.Length > 1 ? int.Parse(hap[1]) : 120;
                var hfc = flow.GetTree().GetFirstNodeInGroup(FieldContents.Group) as FieldContents;
                if (hfc == null || !GodotObject.IsInstanceValid(live.player)) { Check($"{step}: the field", false); continue; }
                int added = npcs;
                hud.SubmitChatLine("/npc " + nid);
                await until(() => npcs > added && lastNpc?.Row?.Id == nid, 60 * 5);
                var hn = lastNpc;
                bool spawned = hn?.Row?.Id == nid && hn.ObjectId != 0;
                if (spawned) await until(() => live.NpcHoldable(hn.ObjectId), 60 * 10);
                Check($"{step}: the npc spawned with hold nodes", spawned && live.NpcHoldable(hn.ObjectId));
                if (!spawned) continue;
                foreach (var side in new[] { new Vector3(1, 0, 0), new Vector3(-1, 0, 0), new Vector3(0, 0, 1), new Vector3(0, 0, -1) })
                {
                    live.player.GlobalPosition = hn.Position + side * 120 + new Vector3(0, 20, 0);
                    live.player.Velocity = Vector3.Zero;
                    live.player.Face(-side);
                    await frames(30);
                    if (hfc.CurrentAction == Ms2.Ui.ActionKeyTarget.Hold) break;
                }
                if (hfc.CurrentAction != Ms2.Ui.ActionKeyTarget.Hold) { Check($"{step}: the hold is the current action", false); continue; }
                var me = live.player;
                if (hap.Length > 2)      // the third part: a skill cast first, the action key 6 frames into it
                {
                    bool cast = hud.CastSkillScripted(uint.Parse(hap[2]));
                    await frames(6);
                    Check($"{step}: skill {hap[2]} runs (sequence {me.SkillSequence}, state {me.State})", cast && me.SkillSequence != null);
                }
                hfc.ActivateCurrentAction();
                await until(() => live.player.State == Player.MoveState.Hold, 60 * 3);
                if (hap.Length > 2) Check($"{step}: the hold ended the cast (sequence {me.SkillSequence}, state {me.State} {me.ClientStateId:x})", me.State == Player.MoveState.Hold && me.SkillSequence == null);
                await frames(30);
                Check($"{step}: held on (state {me.State}, target {me.HoldTargetId}, job {live.Me.User?.JobCode})", me.State == Player.MoveState.Hold && me.HoldTargetId == hn.ObjectId);
                Shot($"holdattack_{nid}_0.png");
                if (hud.AttackKeyScripted() is not { } ak) { Check($"{step}: a key is bound to the attack", false); continue; }
                void Line(string at) => GD.Print($"live: combat {step}: {at}: state {me.State} ({me.ClientStateId:x}) skill {me.SkillSequence} hold target {me.HoldTargetId}, "
                    + $"{me.GlobalPosition.DistanceTo(hn.Position):0} from the npc, npc hp {live.NpcHp(hn.ObjectId)?.Hp}");
                Input.ParseInputEvent(new InputEventKey { Keycode = ak, PhysicalKeycode = ak, Pressed = true });
                for (int f = 1; f <= held; f++)
                {
                    await frames(1);
                    if (f % 10 == 0) Line($"frame {f}");
                    if (f is 8 or 30 or 60 or 100) Shot($"holdattack_{nid}_f{f}.png");
                }
                Input.ParseInputEvent(new InputEventKey { Keycode = ak, PhysicalKeycode = ak, Pressed = false });
                await frames(120);
                Line("2 s after the release");
                Shot($"holdattack_{nid}_end.png");
                if (me.State == Player.MoveState.Hold) { hfc.ActivateCurrentAction(); await frames(60); }
                continue;
            }
            if (step.StartsWith("glideitem:") || step.StartsWith("glideskill:"))      // glideitem:<item id>:<frames>[:<lift>[:<rank>]], or glideskill:<skill id>:<frames>[:<lift>] for the skill cast without an item: the item given when missing, the pc lifted <lift> (600) over where it stands, the item used from the bag (a box asked answered yes), the glide's state, height and start z each 15 frames with shots, then the item used again (the toggle) and the state after
            {
                bool bySkill = step.StartsWith("glideskill:");
                var gp = step[(bySkill ? 11 : 10)..].Split(':');
                int gid = int.Parse(gp[0]);
                int gfr = gp.Length > 1 ? int.Parse(gp[1]) : 180;
                int glift = gp.Length > 2 ? int.Parse(gp[2]) : 600;      // optional third field: the lift (0 = from the ground)
                var me = live.player;
                if (!GodotObject.IsInstanceValid(me)) { Check($"{step}: the player", false); continue; }
                int grank = gp.Length > 3 ? int.Parse(gp[3]) : 0;        // optional fourth field: the item's rank (0 = any); a glide skill's needed item has one (3 in the global data)
                bool InBag() => live.Items.CountById(gid, grank) > 0;
                if (!bySkill && !InBag()) { hud.SubmitChatLine($"/item {gid}{(grank > 0 ? $" -r {grank}" : "")}"); await until(InBag, 60 * 5); await frames(30); }
                if (!bySkill) Check($"{step}: item {gid} of rank {grank} in the bag", InBag());
                // a stand-in for the server's skill book after a skill lesson item: an extra skill (JobSkill.Extra) the character has learnt.
                // Only the client's book changes, so the cast itself goes to the server as any other
                if (bySkill && live.SkillBook is { } book && !book.TryGet(gid, out _))
                {
                    live.SkillBook = new SkillBook { Rank = book.Rank, JobGroup = book.JobGroup, Skills = [.. book.Skills, new BookSkill(gid, 1, false, true, true)] };
                    GD.Print($"live: combat {step}: skill {gid} put in the client's book");
                }
                async System.Threading.Tasks.Task<long> Use()
                {
                    if (bySkill)
                    {
                        GD.Print($"live: combat {step}: {(hud.CastSkillScripted((uint)gid) ? "cast" : "refused")}, stamina {Ui.StubHudData.Instance.EpCurrent}");
                        return 0;
                    }
                    long uid = 0;
                    for (int t = 0; t < 20 && (uid = hud.UseItemScripted(gid)) < 0; t++) await frames(10);
                    await frames(10);
                    if (hud.ShownBoxScripted() is { } box) { GD.Print($"live: combat {step}: box \"{box.Msg}\""); hud.BagBoxAnswerScripted(box, 0, box.Extra); }
                    GD.Print($"live: combat {step}: used {uid} ({hud.UseItemWhy})");
                    return uid;
                }
                float groundY = me.GlobalPosition.Y;
                Shot($"glide_{gid}_0.png");
                me.GlobalPosition += new Vector3(0, glift, 0);
                me.Velocity = Vector3.Zero;
                await frames(6);
                await Use();
                hud.CloseInventoryScripted();       // the bag window would cover the pc in the glide shots
                await until(() => me.IsGliding, 60 * 2);
                Check($"{step}: the glide runs (state {me.State}, start z {me.Glide.StartZ}, {me.GlobalPosition.Y - groundY:0} over the ground)", me.IsGliding);
                for (int f = 1; f <= gfr && me.IsGliding; f++)
                {
                    await frames(1);
                    if (f % 15 == 0) GD.Print($"live: combat {step}: frame {f}: state {me.State} z {me.GlobalPosition.Y:0} ({me.GlobalPosition.Y - groundY:0} over the start ground), start z {me.Glide.StartZ}, too high {me.Glide.TooHigh}, stamina {Ui.StubHudData.Instance.EpCurrent}");
                    if (f is 10 or 60 or 150) Shot($"glide_{gid}_f{f}.png");
                }
                if (me.IsGliding) await Use();
                await frames(30);
                GD.Print($"live: combat {step}: after the second use: state {me.State}, gliding {me.IsGliding}");
                Shot($"glide_{gid}_end.png");
                await frames(120);
                continue;
            }
            if (step.StartsWith("hold:"))      // hold:<npc id>[:<s>[:<skill id>]]: spawns the npc, checks it has hold nodes (PCBase::vfunc_117), puts the own pc beside it until the action key's current action is the hold (6) with its caption, then the key holds on (StateHold 0x20 on that npc, the let-go caption) and the key again lets go; with <s> the hold is kept that long first (the own state, target and distance each half second, a shot each 2 s), and with a skill id the npc is made to cast it (the server's mob-attack GM command) a second in
            {
                var holdParts = step[5..].Split(':');
                int nid = int.Parse(holdParts[0]);
                int staySecs = holdParts.Length > 1 && int.TryParse(holdParts[1], out int hs) ? hs : 0;
                string staySkill = holdParts.Length > 2 ? holdParts[2] : null;
                var hfc = flow.GetTree().GetFirstNodeInGroup(FieldContents.Group) as FieldContents;
                if (hfc == null || !GodotObject.IsInstanceValid(live.player)) { Check($"{step}: the field", false); continue; }
                int added = npcs;
                hud.SubmitChatLine("/npc " + nid);
                await until(() => npcs > added && lastNpc?.Row?.Id == nid, 60 * 5);
                var hn = lastNpc;
                bool spawned = hn?.Row?.Id == nid && hn.ObjectId != 0;
                if (spawned) await until(() => live.NpcHoldable(hn.ObjectId), 60 * 10);
                Check($"{step}: the npc spawned with hold nodes", spawned && live.NpcHoldable(hn.ObjectId));
                if (!spawned) continue;
                var ht = Ms2.Ui.GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage);
                // beside it on each side in turn until the poll (every 100 ms) makes the hold current
                bool current = false;
                foreach (var side in new[] { new Vector3(1, 0, 0), new Vector3(-1, 0, 0), new Vector3(0, 0, 1), new Vector3(0, 0, -1) })
                {
                    live.player.GlobalPosition = hn.Position + side * 120 + new Vector3(0, 20, 0);
                    live.player.Velocity = Vector3.Zero;
                    live.player.Face(-side);
                    await frames(30);
                    int found = live.FindHoldTarget(live.HoldRange, out string fnode);
                    GD.Print($"live: combat {step}: side {side}: hold target {found} '{fnode}', action {hfc.CurrentAction}");
                    if (current = hfc.CurrentAction == Ms2.Ui.ActionKeyTarget.Hold) break;
                }
                string capHold = live.HoldCaption(ht);
                GD.Print($"live: combat {step}: action {hfc.CurrentAction}, npc {live.Hold.NpcId}, caption \"{capHold}\"");
                string wantCap = nid == Ms2.Ui.HoldAction.CartNpcId ? ht.Common(Ms2.Ui.HoldAction.CaptionCartKey) ?? "" : ht.Common(Ms2.Ui.HoldAction.CaptionHold);
                Check($"{step}: the hold is the current action on the npc with the hold caption (want \"{wantCap}\")",
                    current && live.Hold.NpcId == nid && capHold.Length > 0 && capHold == wantCap);
                await until(() => hud.ActionTooltip?.ShownAction == 6, 60);
                Check($"{step}: the action tooltip shows the hold caption (\"{hud.ActionTooltip?.ShownText}\")",
                    hud.ActionTooltip is { ShownAction: 6 } ht6 && ht6.ShownText == capHold);
                Shot($"tooltip_hold_{nid}.png");
                if (!current) continue;
                // the move gate (Unk_PCMove::FUN_141683ef0): a held state flag (vfunc_63 0) closes it, and the poll drops the hold
                live.player.AddStateFlags(Ms2.Ui.AutoFindTaxiStation.StateFlag);
                await until(() => hfc.CurrentAction != Ms2.Ui.ActionKeyTarget.Hold, 30);
                bool gateShut = !live.MoveGatePasses() && hfc.CurrentAction != Ms2.Ui.ActionKeyTarget.Hold;
                live.player.RemoveStateFlags(Ms2.Ui.AutoFindTaxiStation.StateFlag);
                await until(() => hfc.CurrentAction == Ms2.Ui.ActionKeyTarget.Hold, 30);
                bool gateOpen = live.MoveGatePasses() && hfc.CurrentAction == Ms2.Ui.ActionKeyTarget.Hold;
                GD.Print($"live: combat {step}: move gate with a state flag: shut {gateShut}; cleared: open {gateOpen}");
                Check($"{step}: a state flag closes the move gate and the hold leaves the action key, and clearing it brings the hold back", gateShut && gateOpen);
                if (!gateOpen) continue;
                hfc.ActivateCurrentAction();
                await until(() => live.player.State == Player.MoveState.Hold, 60 * 3);
                await frames(60);
                Check($"{step}: the key holds on to the npc (state {live.player.State}, target {live.player.HoldTargetId}, {live.player.GlobalPosition.DistanceTo(hn.Position):0} from it)",
                    live.player.State == Player.MoveState.Hold && live.player.HoldTargetId == hn.ObjectId);
                Shot($"hold_{nid}.png");
                if (staySecs > 0 && live.player.State == Player.MoveState.Hold)
                {
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    bool cast = staySkill == null;
                    string left = null;
                    for (int half = 1; half <= staySecs * 2; half++)
                    {
                        while (clock.ElapsedMilliseconds < half * 500) await frames(1);
                        if (!cast && half >= 2)
                        {
                            cast = true;
                            GD.Print($"live: combat {step}: mob-attack {staySkill} {(hud.SubmitChatLine($"/mob-attack {staySkill} -o {hn.ObjectId}") ? "sent" : "no chat window")}");
                        }
                        var me = live.player;
                        if (me == null || !GodotObject.IsInstanceValid(me) || !GodotObject.IsInstanceValid(hn.Root)) { left ??= $"{half * 0.5:0.0}s (the pc or the npc is gone)"; break; }
                        GD.Print($"live: combat {step}: {half * 0.5:0.0}s: state {me.State} target {me.HoldTargetId} at {FieldPortals.ToMs2(me.GlobalPosition)}, " +
                                 $"npc at {FieldPortals.ToMs2(hn.Position)} hp {live.NpcHp(hn.ObjectId)?.Hp}, {me.GlobalPosition.DistanceTo(hn.Position):0} from it");
                        if (left == null && me.State != Player.MoveState.Hold) { left = $"{half * 0.5:0.0}s ({me.State})"; Shot($"hold_{nid}_left.png"); }
                        if (half % 4 == 0) Shot($"hold_{nid}_{half / 2:000}s.png");
                    }
                    GD.Print($"live: combat {step}: after {staySecs} s held: {(left == null ? "still in the hold" : "left the hold at " + left)}");
                    if (live.player == null || !GodotObject.IsInstanceValid(live.player) || live.player.State != Player.MoveState.Hold) continue;
                }
                await frames(10);
                string capEnd = live.HoldCaption(ht);
                GD.Print($"live: combat {step}: in the hold: action {hfc.CurrentAction}, caption \"{capEnd}\"");
                Check($"{step}: in the hold the action is the hold with the let-go caption",
                    hfc.CurrentAction == Ms2.Ui.ActionKeyTarget.Hold && capEnd.Length > 0 && capEnd != capHold);
                await until(() => hud.ActionTooltip?.ShownText == capEnd, 60);
                Check($"{step}: the action tooltip changes to the let-go caption (\"{hud.ActionTooltip?.ShownText}\")",
                    hud.ActionTooltip is { ShownAction: 6 } hte && hte.ShownText == capEnd);
                hfc.ActivateCurrentAction();
                await until(() => live.player.State != Player.MoveState.Hold, 60 * 3);
                await frames(60);
                Check($"{step}: the key again lets go (state {live.player.State})", live.player.State != Player.MoveState.Hold);
                continue;
            }
            if (step == "talkagain")   // talkagain: a talk with a plain npc (no function) by the action key (the poll's current action is the talk with that npc, then ActivateCurrentAction), ended; at once the key and the mouse pick refuse a new talk (UITalkManager::IsTalkIntervalElapsed, TalkCooldown), and once it has passed the pick finds the npc and the key talks again
            {
                var tfc = flow.GetTree().GetFirstNodeInGroup(FieldContents.Group) as FieldContents;
                var talk = tfc?.Talk;
                if (talk == null || !GodotObject.IsInstanceValid(live.player)) { Check($"{step}: the field's talk", false); continue; }
                await until(() => live.TalkNpcs.Any(x => x.Row.Kind == 0 && x.Root.Visible && Alive(x)), 60 * 30);
                FieldNpcs.Placed npc = null;
                foreach (var tn in live.TalkNpcs.Where(x => x.Row.Kind == 0 && x.Root.Visible && Alive(x)).Take(5).ToList())
                {
                    double yaw = tn.Root.Rotation.Y;
                    var front = new Vector3((float)Math.Sin(yaw), 0, (float)Math.Cos(yaw));
                    live.player.GlobalPosition = tn.Position + front * 100 + new Vector3(0, 20, 0);
                    live.player.Velocity = Vector3.Zero;
                    live.player.Face(-front);
                    await frames(30);
                    await until(() => tfc.CurrentAction == Ms2.Ui.ActionKeyTarget.Talk && talk.TalkActionNpcId == tn.Row.Id, 30);
                    GD.Print($"live: combat {step}: npc {tn.Row.Id}: action {tfc.CurrentAction}, talk npc {talk.TalkActionNpcId}");
                    if (tfc.CurrentAction != Ms2.Ui.ActionKeyTarget.Talk || talk.TalkActionNpcId != tn.Row.Id) continue;
                    tfc.ActivateCurrentAction();
                    await until(() => talk.Open, 60 * 5);
                    if (talk.Open) { npc = tn; break; }
                }
                Check($"{step}: the talk is the current action and the key opens it (npc {npc?.Row.Id})", npc != null);
                talkAgainNpc = npc;
                if (npc == null) continue;
                await frames(30);
                talk.End();
                await until(() => !talk.Open, 60 * 5);
                Check($"{step}: the talk ended", !talk.Open);
                var cam = flow.GetViewport().GetCamera3D();
                var mid = npc.Position + new Vector3(0, npc.Row.CapsuleHeight * 0.5f, 0);
                Godot.Vector3 rayDir = cam == null ? Vector3.Zero : (mid - cam.GlobalPosition).Normalized();
                // at once: the interval has not passed
                ulong endMs = Time.GetTicksMsec();
                bool elapsedNow = talk.TalkIntervalElapsed;
                bool pickNow = cam != null && talk.FindClickTarget(cam.GlobalPosition, rayDir) == npc;
                // a poll (every 100 ms) after the end, timed by the clock: slow frames would let the interval pass
                await until(() => Time.GetTicksMsec() - endMs >= 250, 60 * 2);
                bool keyNow = tfc.CurrentAction == Ms2.Ui.ActionKeyTarget.Talk;
                ulong pressMs = Time.GetTicksMsec() - endMs;
                tfc.ActivateCurrentAction();
                await until(() => talk.Open || Time.GetTicksMsec() - endMs >= 600, 60 * 2);
                bool openNow = talk.Open;
                GD.Print($"live: combat {step}: right after the end: interval elapsed {elapsedNow}, pick finds the npc {pickNow}, key took it {keyNow} ({pressMs} ms after the end), open {openNow}");
                Check($"{step}: right after the end the key and the pick refuse a talk", !elapsedNow && !pickNow && !keyNow && !openNow && pressMs < 1000);
                if (openNow) { talk.End(); await until(() => !talk.Open, 60 * 5); }
                await until(() => talk.TalkIntervalElapsed, 60 * 3);
                await frames(10);
                bool pickLater = cam != null && talk.FindClickTarget(cam.GlobalPosition, rayDir) == npc;
                await until(() => tfc.CurrentAction == Ms2.Ui.ActionKeyTarget.Talk, 30);
                bool keyLater = tfc.CurrentAction == Ms2.Ui.ActionKeyTarget.Talk && talk.TalkActionNpcId == npc.Row.Id;
                tfc.ActivateCurrentAction();
                await until(() => talk.Open, 60 * 5);
                GD.Print($"live: combat {step}: after the interval: pick finds the npc {pickLater}, key took it {keyLater}, open {talk.Open}");
                Check($"{step}: after the interval the pick finds the npc and the key talks again", pickLater && keyLater && talk.Open);
                await frames(30);                            // the talk window draws in after the open
                Shot("talkagain.png");
                talk.End();
                await until(() => !talk.Open, 60 * 5);
                continue;
            }
            if (step.StartsWith("talkpace:"))      // talkpace:<masher|reader>[:<npc id>]: a long plain talk (the field's plain npc whose one talk script has the most pages, or that npc) gone through by the action key: masher presses every 4th frame, reader presses a second after each page shows; the presses, the pages shown and the milliseconds from the first press to the close print (MS2_LIVE_NET_DELAY_MS adds the latency)
            {
                var a = step.Split(':');
                bool reader = a[1] == "reader";
                int paceWant = a.Length > 2 ? int.Parse(a[2]) : 0;
                var paceFc = flow.GetTree().GetFirstNodeInGroup(FieldContents.Group) as FieldContents;
                var paceTalk = paceFc?.Talk;
                if (paceTalk == null || !GodotObject.IsInstanceValid(live.player)) { Check($"{step}: the field's talk", false); continue; }
                await until(() => live.TalkNpcs.Any(x => x.Row.Kind == 0 && x.Root.Visible && Alive(x)), 60 * 30);
                // the npc's one talk script (no job or second script: with no quest for the pc the server answers the talk with
                // it, flag 2; its select page counts only beside a second option)
                Ms2.Formats.World.NpcScriptTable.Script PaceScript(FieldNpcs.Placed n)
                {
                    var def = paceTalk.ScriptTable.Find(n.Row.Id);
                    if (def == null || def.Scripts.Any(sc => sc.Kind == "job")) return null;
                    var talks = def.Scripts.Where(sc => sc.Kind == "script").OrderByDescending(sc => sc.Contents.Count).ToList();
                    return talks.Count == 1 || paceWant != 0 && talks.Count > 0 ? talks[0] : null;   // a named npc: its longest
                }
                var paceCands = live.TalkNpcs.Where(x => x.Row.Kind == 0 && x.Root.Visible && Alive(x) && (paceWant == 0 || x.Row.Id == paceWant) && PaceScript(x) != null)
                    .OrderByDescending(x => PaceScript(x).Contents.Count).ThenBy(x => x.Row.Id).Take(6).ToList();
                GD.Print($"live: combat {step}: field {live.FieldId}, candidates {string.Join(" ", paceCands.Select(x => $"{x.Row.Id}/{PaceScript(x).Id}/{PaceScript(x).Contents.Count}"))}");
                if (paceCands.Count == 0)
                    GD.Print($"live: combat {step}: the field's plain npcs (id: script kinds/pages) {string.Join(" ", live.TalkNpcs.Where(x => x.Row.Kind == 0 && x.Root.Visible).Take(30).Select(x => $"{x.Row.Id}:{string.Join("+", paceTalk.ScriptTable.Find(x.Row.Id)?.Scripts.Select(sc => $"{sc.Kind}/{sc.Contents.Count}") ?? Enumerable.Empty<string>())}"))}");
                FieldNpcs.Placed paceNpc = null;
                foreach (var tn in paceCands)
                {
                    double yaw = tn.Root.Rotation.Y;
                    var front = new Vector3((float)Math.Sin(yaw), 0, (float)Math.Cos(yaw));
                    live.player.GlobalPosition = tn.Position + front * 100 + new Vector3(0, 20, 0);
                    live.player.Velocity = Vector3.Zero;
                    live.player.Face(-front);
                    await frames(30);
                    live.player.ForceSyncStep(); live.player.FlushStateSync();
                    await frames(10);
                    await until(() => paceFc.CurrentAction == Ms2.Ui.ActionKeyTarget.Talk && paceTalk.TalkActionNpcId == tn.Row.Id, 30);
                    if (paceFc.CurrentAction != Ms2.Ui.ActionKeyTarget.Talk || paceTalk.TalkActionNpcId != tn.Row.Id) continue;
                    paceFc.ActivateCurrentAction();
                    await until(() => paceTalk.Open, 60 * 5);
                    if (paceTalk.Open) { paceNpc = tn; break; }
                }
                Check($"{step}: the long talk opened (npc {paceNpc?.Row.Id}, script {paceTalk.ScriptId}, {(paceNpc == null ? 0 : PaceScript(paceNpc).Contents.Count)} pages, field {live.FieldId})", paceNpc != null);
                if (paceNpc == null) continue;
                int paceShown = 0;
                void OnPaceShown(FieldNpcs.Placed _, int __) => paceShown++;
                paceTalk.TalkPageShown += OnPaceShown;
                await frames(60);
                GD.Print($"live: combat {step}: start");
                var paceClock = System.Diagnostics.Stopwatch.StartNew();
                int pacePressed = 0;
                while (paceTalk.Open && pacePressed < 40 && paceClock.ElapsedMilliseconds < 30000)
                {
                    int seen = paceShown;
                    paceTalk.ActionKey();
                    pacePressed++;
                    if (!reader) { await frames(4); continue; }
                    // the reader: the next page on screen, then a second to read it
                    await until(() => !paceTalk.Open || paceShown != seen, 60 * 5);
                    if (paceTalk.Open) await frames(60);
                }
                long ms = paceClock.ElapsedMilliseconds;
                paceTalk.TalkPageShown -= OnPaceShown;
                GD.Print($"live: combat {step}: {pacePressed} presses, {paceShown} pages shown, {ms} ms to the close, talk open {paceTalk.Open}, added latency {NetDelayMs} ms");
                Check($"{step}: the talk closed by the presses", !paceTalk.Open);
                if (paceTalk.Open) { paceTalk.End(); await until(() => !paceTalk.Open, 60 * 5); }
                await frames(30);
                continue;
            }
            if (step == "talkskip")      // talkskip: a talk with the plain npc that has the most voiced pages, skipped quickly by the action key (every 4th frame); the voice and UI sound log lines of the run print, and the voices still sounding are counted
            {
                var sfc = flow.GetTree().GetFirstNodeInGroup(FieldContents.Group) as FieldContents;
                var stalk = sfc?.Talk;
                if (stalk == null || !GodotObject.IsInstanceValid(live.player)) { Check($"{step}: the field's talk", false); continue; }
                await until(() => live.TalkNpcs.Any(x => x.Row.Kind == 0 && x.Root.Visible && Alive(x)), 60 * 30);
                int VoicedPages(FieldNpcs.Placed n)
                {
                    var def = stalk.ScriptTable.Find(n.Row.Id);
                    return def == null ? 0 : def.Scripts.Where(sc => sc.Kind != "monologue").Select(sc => sc.Contents.Count(c => !string.IsNullOrEmpty(c.VoiceId))).DefaultIfEmpty(0).Max();
                }
                var cands = live.TalkNpcs.Where(x => x.Row.Kind == 0 && x.Root.Visible && Alive(x)).OrderByDescending(VoicedPages).Take(8).ToList();
                GD.Print($"live: combat {step}: field {live.FieldId}, candidates {string.Join(" ", cands.Select(x => $"{x.Row.Id}/{VoicedPages(x)}"))}");
                FieldNpcs.Placed snpc = null;
                foreach (var tn in cands)
                {
                    double yaw = tn.Root.Rotation.Y;
                    var front = new Vector3((float)Math.Sin(yaw), 0, (float)Math.Cos(yaw));
                    live.player.GlobalPosition = tn.Position + front * 100 + new Vector3(0, 20, 0);
                    live.player.Velocity = Vector3.Zero;
                    live.player.Face(-front);
                    await frames(30);
                    await until(() => sfc.CurrentAction == Ms2.Ui.ActionKeyTarget.Talk && stalk.TalkActionNpcId == tn.Row.Id, 30);
                    if (sfc.CurrentAction != Ms2.Ui.ActionKeyTarget.Talk || stalk.TalkActionNpcId != tn.Row.Id) continue;
                    sfc.ActivateCurrentAction();
                    await until(() => stalk.Open, 60 * 5);
                    if (stalk.Open) { snpc = tn; break; }
                }
                Check($"{step}: the voiced npc's talk opened (npc {snpc?.Row.Id}, {(snpc == null ? 0 : VoicedPages(snpc))} voiced pages, field {live.FieldId})", snpc != null);
                if (snpc == null) continue;
                await frames(40);
                int presses = 0;
                for (; presses < 12 && stalk.Open; presses++)
                {
                    GD.Print($"live: combat {step}: press {presses + 1}");
                    stalk.ActionKey();
                    await frames(4);
                }
                await frames(30);
                GD.Print($"live: combat {step}: {presses} quick presses, talk open {stalk.Open}");
                Shot("talkskip.png");
                if (stalk.Open) { stalk.End(); await until(() => !stalk.Open, 60 * 5); }
                continue;
            }
            if (step == "talkkeys")      // talkkeys: a talk with a plain npc by the action key; during it the inventory key (I) and the skill key (K) are pressed: no window opens (the field scene's keys stand while the talk scene is the sub scene); once it ended the inventory key opens the bag and closes it again
            {
                var kfc = flow.GetTree().GetFirstNodeInGroup(FieldContents.Group) as FieldContents;
                var ktalk = kfc?.Talk;
                if (ktalk == null || !GodotObject.IsInstanceValid(live.player)) { Check($"{step}: the field's talk", false); continue; }
                await until(() => live.TalkNpcs.Any(x => x.Row.Kind == 0 && x.Root.Visible && Alive(x)), 60 * 30);
                bool opened = false;
                foreach (var tn in live.TalkNpcs.Where(x => x.Row.Kind == 0 && x.Root.Visible && Alive(x)).Take(5).ToList())
                {
                    double yaw = tn.Root.Rotation.Y;
                    var front = new Vector3((float)Math.Sin(yaw), 0, (float)Math.Cos(yaw));
                    live.player.GlobalPosition = tn.Position + front * 100 + new Vector3(0, 20, 0);
                    live.player.Velocity = Vector3.Zero;
                    live.player.Face(-front);
                    await frames(30);
                    await until(() => kfc.CurrentAction == Ms2.Ui.ActionKeyTarget.Talk && ktalk.TalkActionNpcId == tn.Row.Id, 30);
                    if (kfc.CurrentAction != Ms2.Ui.ActionKeyTarget.Talk || ktalk.TalkActionNpcId != tn.Row.Id) continue;
                    kfc.ActivateCurrentAction();
                    await until(() => ktalk.Open, 60 * 5);
                    if (opened = ktalk.Open) break;
                }
                Check($"{step}: the talk opened", opened);
                if (!opened) continue;
                await frames(60);
                int OpenWindows()
                {
                    int n = 0;
                    var stack = new System.Collections.Generic.Stack<Node>();
                    stack.Push(flow.GetTree().Root);
                    while (stack.Count > 0)
                    {
                        var node = stack.Pop();
                        if (node is Ui.MovieDialog md && md.Host?.Controller is { IsClosed: false }) n++;
                        foreach (var child in node.GetChildren()) stack.Push(child);
                    }
                    return n;
                }
                async Task KeyTap(Key key)
                {
                    Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
                    await frames(1);
                    Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
                    await frames(2);
                }
                int during = OpenWindows();
                await KeyTap(Key.I);
                await KeyTap(Key.K);
                await frames(90);
                int duringAfter = OpenWindows();
                GD.Print($"live: combat {step}: open windows during the talk {during} -> {duringAfter} after I and K");
                Check($"{step}: I and K open no window during the talk ({during} -> {duringAfter})", duringAfter == during);
                Shot("talkkeys_during.png");
                ktalk.End();
                await until(() => !ktalk.Open, 60 * 5);
                await frames(60);
                int closedTalk = OpenWindows();
                await KeyTap(Key.I);
                await until(() => OpenWindows() > closedTalk, 60 * 10);
                int afterKey = OpenWindows();
                GD.Print($"live: combat {step}: open windows after the talk {closedTalk} -> {afterKey} after I");
                Check($"{step}: after the talk the inventory key opens the bag ({closedTalk} -> {afterKey})", afterKey > closedTalk);
                await frames(30);
                Shot("talkkeys_after.png");
                await KeyTap(Key.I);
                await frames(30);
                continue;
            }
            if (step.StartsWith("exporb:"))      // exporb:<npc id>: that mob spawned and killed; at the death sequence's end the exp orb's flight is shot at 10/40/70 % of its time (MS2_LIVE_ORB_SCALE slows time, default 0.2), at the arrival and after it, and the drop's launch height is read per frame
            {
                int mob = int.Parse(step[7..]);
                string tag = $"exporb{mob}";
                double slow = double.Parse(Env(Hook.LIVE_ORB_SCALE, "0.2"), System.Globalization.CultureInfo.InvariantCulture);
                int added = npcs, expSeen = 0, dropFrame = -1, frame = 0;
                var orbLayer = live.ExpOrbs;
                Check($"{step}: the field has an exp orb layer", orbLayer != null);
                if (orbLayer == null) continue;
                int startedBefore = orbLayer.Started, arrivalsBefore = orbLayer.Arrivals;
                int targetId = 0;
                var peak = new System.Collections.Generic.Dictionary<int, float>();
                var dropIds = new System.Collections.Generic.List<int>();
                void OnExp(FieldNpcs.Placed n, long exp) { if (n.ObjectId == targetId && expSeen == 0) { expSeen = 1; Engine.TimeScale = slow; GD.Print($"live: combat {step}: exp {exp} shown for npc {n.ObjectId} at {Time.GetTicksMsec()}"); } }
                void OnDrop(Ms2.Net.Packets.FieldAddItem d, bool shown) { if (shown && d.SourceObjectId == targetId) { dropIds.Add(d.ObjectId); if (dropFrame < 0) dropFrame = frame; } }
                live.NpcExpShown += OnExp;
                live.DropAdded += OnDrop;
                hud.SubmitChatLine("/npc " + mob);
                await until(() => npcs > added, 60 * 15); await frames(60);
                var target = lastNpc;
                if (target == null || npcs == added) { live.NpcExpShown -= OnExp; live.DropAdded -= OnDrop; Check($"{step}: the mob is in the field", false); continue; }
                targetId = target.ObjectId;
                int presses = int.Parse(Env(Hook.LIVE_COMBAT_PRESSES, "30"));
                for (int f = 0; f < presses * 80 && expSeen == 0; f++)
                {
                    if (!GodotObject.IsInstanceValid(target.Root)) break;   // the mob died and was freed before its exp showed
                    if (f % 80 == 0) hud.FaceScripted(target.Position);
                    if (f % 80 == 20) hud.AttackScripted();
                    await frames(1);
                }
                if (expSeen == 0 && Env(Hook.LIVE_LOOT_FINISH, "0") == "1") { hud.SubmitChatLine("/kill near --distance 600"); await until(() => expSeen != 0, 60 * 8); }
                Check($"{step}: the death sequence ended with an exp", expSeen != 0);
                var marks = new[] { 0.1f, 0.4f, 0.7f };
                int mi = 0, afterArrival = -1;
                bool arrived = false;
                var popShots = new[] { 4, 10, 18, 30 };
                int pi = 0;
                for (frame = 0; frame < 3000 && expSeen != 0; frame++)
                {
                    await frames(1);
                    foreach (int id in dropIds) if (live.DropShown(id) is { } sh) peak[id] = Math.Max(peak.GetValueOrDefault(id), sh.At.Y);
                    Ms2.Formats.World.ExpOrb orb = orbLayer.Live.Count > 0 ? orbLayer.Live[0] : null;
                    if (orb != null && orb.State == 0 && mi < marks.Length && orb.Progress > 0f && orb.Elapsed / orb.Progress >= marks[mi])
                    {
                        Shot($"{tag}_orb{mi}.png");
                        GD.Print($"live: combat {step}: orb at {marks[mi]:P0} of its time: position {orb.Position} source {orb.Source} target {orb.Target} control {orb.Control} progress {orb.Progress:F3}s");
                        mi++;
                    }
                    if (!arrived && orbLayer.Arrivals > arrivalsBefore)
                    {
                        arrived = true; afterArrival = 0;
                        Shot($"{tag}_arrive.png");
                        GD.Print($"live: combat {step}: orb arrived at frame {frame}, colour boost scale {orbLayer.BoostScale}");
                    }
                    if (arrived) { afterArrival++; if (afterArrival is 6 or 24) Shot($"{tag}_after{afterArrival}.png"); }
                    if (dropFrame >= 0 && pi < popShots.Length && frame - dropFrame >= popShots[pi]) { Shot($"{tag}_pop{popShots[pi]}.png"); pi++; }
                    if (arrived && afterArrival > 60 && pi >= popShots.Length) break;
                }
                Engine.TimeScale = 1.0;
                live.NpcExpShown -= OnExp;
                live.DropAdded -= OnDrop;
                GD.Print($"live: combat {step}: orbs started {orbLayer.Started - startedBefore}, arrived {orbLayer.Arrivals - arrivalsBefore}, left {orbLayer.Live.Count}, boost scale after {orbLayer.BoostScale}; orb effects {orbLayer.EffectsSpawned}, end effects {orbLayer.EndEffectsSpawned} ({orbLayer.EffectPath()}); drops {dropIds.Count}, peak height {string.Join(" ", peak.Values.Select(v => v.ToString("F1")))}");
                Check($"{step}: one orb started and arrived", orbLayer.Started - startedBefore == 1 && orbLayer.Arrivals - arrivalsBefore == 1);
                Check($"{step}: the orb is gone after it arrived", orbLayer.Live.Count == 0);
                Check($"{step}: the orb's effect and the end effect spawned", orbLayer.EffectsSpawned > 0 && orbLayer.EndEffectsSpawned > 0);
                continue;
            }
            if (step.StartsWith("box:all", StringComparison.Ordinal) && (step.Length == 7 || step[7] == ':'))      // box:all[:secs per box]: the own pc put in each trigger box of the field in id order (a room's waves start from a box) until an attackable npc is on the field; the box that started it is logged
            {
                if (HarnessSteps.BoxAll(step) is not int per) { Check($"{step}: box:all[:secs per box]", false); continue; }
                var bt = triggerFieldOf(live)?.Triggers; int first = -1, visited = 0; int? boxField = live.FieldId;
                foreach (int bid in bt?.BoxIds ?? System.Array.Empty<int>())
                {
                    if (bt.BoxCenter(bid) is not { } bc || live.player == null || !GodotObject.IsInstanceValid(live.player)) continue;
                    live.player.GlobalPosition = FieldBuilder.ToGodotPoint(bc) + new Vector3(0, 5, 0); live.player.Velocity = Vector3.Zero; visited++;
                    await until(() => live.FieldId != boxField || FieldServerNpcs().Any(x => HitNpc(x.ObjectId) && Alive(x)), 60 * per);
                    if (live.FieldId != boxField) break;      // the box moved the pc to another field: its npcs are no wave of this room, the rest are the old field's points
                    if (FieldServerNpcs().Any(x => HitNpc(x.ObjectId) && Alive(x))) { first = bid; break; }
                }
                Check($"{step}: an attackable npc on the field after {visited} box(es){(live.FieldId != boxField ? $", the field changed to {live.FieldId}" : "")} (the box that started it: {first}; boxes {string.Join(' ', bt?.BoxIds ?? System.Array.Empty<int>())})", first >= 0);
                continue;
            }
            // tame:<item id>[:<pet npc id|any|tamed>[:uses]]: the nearest wild field pet (below the maximum taming point, or at it with
            // tamed), faced from near it (a candy) or from past its trap area (a trap, tamed), then the bag item used as a double-clicked bag item (HudScene.CastItemSkill: Unk_Inventory::FUN_140a635f0,
            // inventory.cpp:1379-1400, casts the item's skill at level 1 through SkillCast.ItemRequest), once per use, until the
            // pet's synced taming point is at the maximum (a candy's pacify) or the pet leaves the field (a trap's catch)
            if (step.StartsWith("tame:"))
            {
                if (HarnessSteps.Tame(step) is not { } ts) { Check($"{step}: tame:<item id>[:<pet npc id|any|tamed>[:uses]]", false); continue; }
                int Owner(FieldNpcs.Placed x) => live.remote?.PetOwnerOrNone(x.ObjectId) ?? -1;
                long max = LiveTamingBars.Live?.Controller?.MaxPoint ?? 10000;
                long PointOf(FieldNpcs.Placed x) => LiveTamingBars.Live?.PointOf(x.ObjectId) ?? 0;
                FieldNpcs.Placed pet = null;
                await until(() => (pet = HarnessSteps.TameTarget(ts, FieldServerNpcs().Where(Alive), x => x.Row?.Id ?? 0, Owner,
                    x => PointOf(x) >= max, x => live.player.GlobalPosition.DistanceSquaredTo(x.Position))) != null, 60 * 60);
                if (pet == null)
                {
                    string pets = string.Join(' ', FieldServerNpcs().Where(x => Owner(x) >= 0).Select(x => $"{x.Row?.Id}(owner {Owner(x)}, alive {Alive(x)})"));
                    Check($"{step}: no wild pet on the field within 60 s; pets seen: {(pets.Length == 0 ? "none" : pets)}", false);
                    continue;
                }
                GD.Print($"live: combat {step}: wild pet {pet.ObjectId} (row {pet.Row?.Id}) at {FieldPortals.ToMs2(pet.Position)}, pc at {FieldPortals.ToMs2(live.player.GlobalPosition)}");
                long Point() => PointOf(pet);
                int petId = pet.ObjectId, used = 0, refused = 0, uses = 0;
                var petAt = pet.Position;
                long first = Point();
                for (; uses < ts.Uses && Alive(pet) && ts.Tamed; uses++)
                {
                    // a trap: thrown from past the pet's trap area (the slot refuses it within, HarnessSteps.TrapStandoff), it lies at
                    // the thrower's feet and the pacified pet, which follows its tamer, walks into it; the pc stands still after the throw
                    float area = LiveTamingBars.Live?.TrapAreaOf(petId) ?? 150;
                    var pc = live.player.GlobalPosition;
                    var (sx, sz) = HarnessSteps.TrapStandoff(pet.Position.X, pet.Position.Z, pc.X, pc.Z, area, 150);
                    if (Env(Hook.LIVE_WALK_ONLY, "0") == "1")
                    {      // as a player: walk to the standoff (no path finding, as kill:; a wall between stops the walk, the throw goes from there)
                        float left = float.MaxValue;
                        for (int walk = 0; walk < 60 * 10 && left > 30 && Alive(pet); walk++) { left = hud.DriveTowardScripted(new Vector3(sx, pc.Y, sz), false); await frames(1); }
                        hud.DriveEnd();
                        GD.Print($"live: combat {step}: walk-only: trap standoff by walk, {left:F0} short of it");
                    }
                    else
                    {
                        live.player.GlobalPosition = new Vector3(sx, pc.Y + 20, sz);
                        live.player.Velocity = Vector3.Zero;
                    }
                    await frames(20);
                    if (!Alive(pet)) break;
                    float dist = hud.FaceScripted(petAt = pet.Position);
                    long uid = -1;
                    for (int i = 0; i < 4 && uid < 0; i++) { uid = hud.UseItemScripted(ts.Item); if (uid < 0) await frames(5); }
                    if (uid > 0) used++; else refused++;
                    GD.Print($"live: combat {step}: use {uses + 1}: {(uid > 0 ? $"item {uid} used" : $"refused ({hud.UseItemWhy})")} at distance {dist:F0} (trap area {area:F0}), taming point {Point()}/{max}");
                    if (uses == 0) Shot($"tame_{ts.Item}_first.png");
                    // the trap's sensor wakes 1 s after it lands and lies 30 s (skill 93000002): wait for the pet to come in
                    for (int w = 0; w < 60 * 15 && Alive(pet); w++) await frames(1);
                }
                for (; uses < ts.Uses && Alive(pet) && !ts.Tamed && Point() < max; uses++)
                {
                    // a candy: its splash reaches 150 around where its arrow lands, so the pc closes to 120 before each use, as the pet wanders
                    float dist = hud.FaceScripted(petAt = pet.Position);
                    for (int walk = 0; walk < 60 * 10 && dist > 120 && Alive(pet); walk++) { hud.FaceScripted(petAt = pet.Position); dist = hud.DriveTowardScripted(pet.Position, false); await frames(1); }
                    hud.DriveEnd(); await frames(15);
                    if (!Alive(pet)) break;
                    dist = hud.FaceScripted(petAt = pet.Position);
                    if (dist > 250 && Env(Hook.LIVE_WALK_ONLY, "0") != "1")
                    {      // no path finding (as kill:): a wall between stops the straight walk, so the pc is put 120 from the pet on the line to it
                        var away = live.player.GlobalPosition - petAt; away.Y = 0;
                        live.player.GlobalPosition = petAt + (away.LengthSquared() > 1e-6f ? away.Normalized() : Vector3.Forward) * 120 + new Vector3(0, 20, 0);
                        live.player.Velocity = Vector3.Zero;
                        await frames(60);
                        if (!Alive(pet)) break;
                        GD.Print($"live: combat {step}: the walk stopped {dist:F0} from the pet, put {hud.FaceScripted(petAt = pet.Position):F0} from it");
                        dist = hud.FaceScripted(petAt);
                    }
                    long uid = -1;
                    for (int i = 0; i < 20 && uid < 0; i++) { uid = hud.UseItemScripted(ts.Item); if (uid < 0) await frames(15); }
                    if (uid > 0) used++; else refused++;
                    // the item's cooldown and the throw's flight: the next use waits for the cast and its sync
                    await frames(60 * 3);
                    GD.Print($"live: combat {step}: use {uses + 1}: {(uid > 0 ? $"item {uid} used" : $"refused ({hud.UseItemWhy})")} at distance {dist:F0}, taming point {Point()}/{max}, pet alive {Alive(pet)}");
                    if (uses == 0) Shot($"tame_{ts.Item}_first.png");
                }
                await frames(60 * 2);
                bool tamed = !ts.Tamed && Alive(pet) && Point() >= max, gone = !Alive(pet);
                GD.Print($"live: combat {step}: {uses} use(s) ({used} sent, {refused} refused) on pet {petId}: taming point {first} to {Point()}/{max}, tamed {tamed}, left the field {gone}, last at {FieldPortals.ToMs2(petAt)}");
                Shot($"tame_{ts.Item}.png");
                Check($"{step}: pet {petId} {(tamed ? "pacified (taming point at the maximum)" : gone ? "left the field (caught)" : $"neither pacified nor caught after {uses} use(s), taming point {Point()}/{max}")}", tamed || gone);
                continue;
            }
            if (step.StartsWith("kill:"))      // kill:<npc id>[:<count>]: the field's server npcs of that id, nearest first, each walked to, faced and attacked until it dies (up to MS2_LIVE_COMBAT_PRESSES presses each; the step ends when the own pc dies)
            {
                if (HarnessSteps.Kill(step) is not { } ks) { Check($"{step}: kill:<npc id|any|boss>[:count]", false); continue; }
                int id = ks.Id, count = ks.Count;
                int need = int.Parse(Env(Hook.LIVE_COMBAT_PRESSES, "20")), dead = 0;
                string failWhy = null;
                int? field = live.FieldId;
                for (int i = 0; i < count && live.FieldId == field; i++)
                try {      // an exception in the step (a boss root freed while it is read) would end the whole run without a word: it is logged and the step fails
                {
                    FieldNpcs.Placed target = null;
                    // "any" goes for a non-boss first (the room's boss one-shot the test pc as the nearest npc), "boss" for a boss only
                    await until(() => (target = HarnessSteps.KillTarget(ks, FieldServerNpcs().Where(Alive), x => x.Row?.Id ?? 0, x => HitNpc(x.ObjectId),
                        x => x.Row?.IsBoss == true, x => live.player.GlobalPosition.DistanceSquaredTo(x.Position))) != null, 60 * 30);
                    if (target == null) { failWhy = $"no npc {(ks.Pick == HarnessSteps.KillPick.Id ? id.ToString() : ks.Pick.ToString().ToLowerInvariant())} on the field within 30 s (not spawned yet, or already dead); alive npc ids: {string.Join(' ', FieldServerNpcs().Where(Alive).GroupBy(x => x.Row.Id).Select(g => $"{g.Key}x{g.Count()}"))}; ever added: {string.Join(' ', FieldServerNpcs().Where(x => x.Row.Id == id).Select(x => $"{x.ObjectId}(root {x.Root != null}, gone {goneNpcs.Contains(x.ObjectId)})"))}"; break; }
                    GD.Print($"live: combat {step}: target npc {target.ObjectId} (row {target.Row?.Id}, boss {target.Row?.IsBoss == true}) at {target.Position}, pc at {live.player.GlobalPosition}");
                    float dist = hud.FaceScripted(target.Position);
                    // the move input is camera relative (Player.WorldDir), so the walk input is the one toward the npc; a plain forward
                    // input ran the pc along the camera's diagonal, off ledges, whatever side the npc stood on
                    for (int walk = 0; walk < 60 * 25 && dist > 200 && Alive(target); walk++)
                    {
                        hud.FaceScripted(target.Position); dist = hud.DriveTowardScripted(target.Position, false); await frames(1);
                    }
                    hud.DriveEnd(); await frames(20);
                    if (dist > 250 && Alive(target) && Env(Hook.LIVE_WALK_ONLY, "0") == "1")      // as a player: attack from where the walk stopped
                        GD.Print($"live: combat {step}: the walk stopped at distance {dist:F0} (blocked; MS2_LIVE_WALK_ONLY puts nobody), at {live.player.GlobalPosition}");
                    else if (dist > 250 && Alive(target))
                    {      // no path finding: a wall between stops the straight walk, so the pc is put 150 from the npc on the line to it
                        var away = live.player.GlobalPosition - target.Position; away.Y = 0;
                        live.player.GlobalPosition = target.Position + (away.LengthSquared() > 1e-6f ? away.Normalized() : Vector3.Forward) * 150 + new Vector3(0, 20, 0);
                        live.player.Velocity = Vector3.Zero;
                        await frames(90);
                        dist = hud.FaceScripted(target.Position);
                        GD.Print($"live: combat {step}: the walk was blocked, put {dist:F0} from the npc (pc {live.player.GlobalPosition}, npc {target.Position})");
                    }
                    int before = kills, progressBefore = questProgress, press = 0, casts = 0, disabled = 0, invuln = 0, far = 0, numbers0 = hitCount.GetValueOrDefault(target);
                    // the target's hp and invincible flag as the hit pick sees them (the id is its object id)
                    (long Hp, bool Invincible) Probe()
                    {
                        var cands = new System.Collections.Generic.List<Ms2.Ui.Skills.HitCandidate>();
                        live.HitCandidates(cands);
                        foreach (var h in cands) if (h.Kind == Ms2.Ui.Skills.HitKind.Npc && h.Id == target.ObjectId) return (h.Hp, h.Invincible != 0 || (h.Buffs?.Invincible ?? 0) != 0);
                        return (-1, false);
                    }
                    bool PcDisabled() => live.Me.Dead || (live.OwnBuffList?.IsStunned ?? false);
                    // a boss takes many more presses than a mob (MS2_LIVE_COMBAT_PRESSES sets either) and a time limit ends a press run
                    // that no hit moves (MS2_LIVE_KILL_SECS, 240)
                    int cap = Env(Hook.LIVE_COMBAT_PRESSES, "") != "" ? need : (target.Row?.IsBoss == true ? Math.Max(need, 150) : need);
                    int limitFrames = 60 * int.Parse(Env(Hook.LIVE_KILL_SECS, "240"));
                    long hpFirst = Probe().Hp, hpLast = hpFirst;
                    int frameBudget = limitFrames; bool timedOut = false; var killClock = System.Diagnostics.Stopwatch.StartNew(); int killSecs = int.Parse(Env(Hook.LIVE_KILL_SECS, "240"));      // wall clock too: a run at a few frames a second would take minutes of real time for the frame count
                    var lastNpcAt = target.Position; int reput = 0;
                    // a dead pc's press is refused by the client's own cast gate (hp < 1), so pressing on would only pad the count
                    for (; press < cap && Alive(target) && kills == before && questProgress == progressBefore && live.FieldId == field && !live.Me.Dead; press++)
                    {
                        if (frameBudget <= 0 || killClock.Elapsed.TotalSeconds > killSecs) { timedOut = true; break; }
                        if (press % 5 == 0) GD.Print($"live: combat {step}: press {press}: {killClock.Elapsed.TotalSeconds:F0} s, npc hp {Probe().Hp}, pc dead {live.Me.Dead}, casts {casts}");
                        if (PcDisabled()) { disabled++; await until(() => !PcDisabled(), 60 * 5); frameBudget -= 60; }     // stunned or knocked: wait it out rather than pad the count
                        if (!Alive(target)) break;      // it died while the pc waited out a stun
                        lastNpcAt = target.Position;
                        dist = hud.FaceScripted(lastNpcAt);
                        if (Math.Abs(live.player.GlobalPosition.Y - lastNpcAt.Y) > 150 && reput < 4 && Alive(target) && Env(Hook.LIVE_WALK_ONLY, "0") != "1")
                        {      // the pc fell to another floor than the boss's: put it beside the boss again at the boss's own height
                            reput++;
                            var aw = live.player.GlobalPosition - lastNpcAt; aw.Y = 0;
                            live.player.GlobalPosition = lastNpcAt + (aw.LengthSquared() > 1e-6f ? aw.Normalized() : Vector3.Forward) * 150 + new Vector3(0, 20, 0);
                            live.player.Velocity = Vector3.Zero;
                            await frames(60); frameBudget -= 60;
                            if (!Alive(target)) break;      // it died during the wait: its root is freed and a read of it throws
                            dist = hud.FaceScripted(lastNpcAt = target.Position);
                            GD.Print($"live: combat {step}: the pc stood {live.player.GlobalPosition.Y - lastNpcAt.Y:F0} off the boss's height, put again beside it ({reput}): pc {live.player.GlobalPosition}, npc {lastNpcAt}");
                        }
                        if (dist > 300 && Alive(target) && Env(Hook.LIVE_WALK_ONLY, "0") != "1")      // the boss moved off: walk to it again
                        {
                            far++;
                            for (int walk = 0; walk < 60 * 4 && dist > 200 && Alive(target); walk++) { hud.FaceScripted(lastNpcAt = target.Position); dist = hud.DriveTowardScripted(target.Position, false); await frames(1); frameBudget--; }
                            hud.DriveEnd();
                        }
                        var pr = Probe(); if (pr.Invincible) invuln++; if (pr.Hp >= 0) hpLast = pr.Hp;
                        await frames(20);
                        if (hud.AttackScripted()) casts++;
                        await frames(90);
                        frameBudget -= 110;
                    }
                    // a dead npc's root is freed: its position is read while it stands (a freed node throws on the read)
                    var npcAt = Alive(target) ? target.Position : lastNpcAt;
                    GD.Print($"live: combat {step}: press loop ended after {press} press(es): alive {Alive(target)}, kills {kills - before}, quest progress {questProgress - progressBefore}, field changed {live.FieldId != field}, pc dead {live.Me.Dead}, time out {timedOut}");
                    await frames(60 * 3);
                    GD.Print($"live: combat {step}: waited after the loop");
                    bool died = kills > before || questProgress > progressBefore || !Alive(target);
                    if (died) goneNpcs.Add(target.ObjectId);     // a corpse stays a while: the next pick skips it
                    hpLast = Probe().Hp is var lastHp and >= 0 ? lastHp : hpLast;
                    int numbersOn = hitCount.GetValueOrDefault(target);
                    string why = HarnessSteps.KillWhy(new HarnessSteps.KillFacts(died, live.FieldId != field, live.Me.Dead, press, casts, disabled, invuln, far, numbersOn - numbers0, hpFirst, hpLast, timedOut));
                    GD.Print($"live: combat {step}: pc at {live.player.GlobalPosition}, npc at {npcAt} (height apart {live.player.GlobalPosition.Y - npcAt.Y:F0}); npc {i + 1} at distance {dist:F0}, {press} press(es), {casts} cast(s), {numbersOn} number(s) on it, died {died}, own hp {live.Me.Dead switch { true => "dead", _ => "alive" }}: {why}");
                    if (died) dead++;
                    else failWhy = why;
                    if (live.Me.Dead)      // the step ends with the pc; the step list revives it (revive) or ends
                    {
                        GD.Print($"live: combat {step}: own pc dead after npc {i + 1}, step ended");
                        break;
                    }
                }
                } catch (Exception ex) { failWhy = $"the step threw {ex.GetType().Name}: {ex.Message}"; GD.Print($"live: combat {step}: {ex}"); break; }
                Check($"{step}: {dead} of {count} died{(dead == count || failWhy == null ? "" : $": {failWhy}")}", dead == count);
                continue;
            }
            if (step.StartsWith("box:"))      // box:<id>: the own pc put at the trigger box's centre (no walk; the position goes out with the next sync)
            {
                var at = triggerFieldOf(live)?.Triggers?.BoxCenter(int.Parse(step[4..]));
                if (at is { } c && live.player != null && GodotObject.IsInstanceValid(live.player))
                {
                    live.player.GlobalPosition = FieldBuilder.ToGodotPoint(c) + new Vector3(0, 5, 0);
                    live.player.Velocity = Vector3.Zero;
                    live.player.ForceSyncStep();    // a put is no move: an idle rider makes no record by itself
                }
                Check($"{step}: the own pc in the box ({at})", at != null);
                await frames(120);
                continue;
            }
            if (step.StartsWith("portal:") && flow.GetTree().GetFirstNodeInGroup(FieldContents.Group) is FieldContents pfc)      // portal:<id|any|map:<map id>|type:<portal type>|wait<s>:<map>/<map>>: into a server-listed open portal (map: the last listed one to that map, as a portal the server adds at runtime is listed after the field's), then the action key
            {
                string pid = step[7..];
                System.Collections.Generic.IReadOnlyList<Ms2.Ui.LivePortal> Listed() => live.Portals?.All ?? (System.Collections.Generic.IReadOnlyList<Ms2.Ui.LivePortal>)Array.Empty<Ms2.Ui.LivePortal>();
                // portal:wait<s>:<map>/<map>/...: the first portal the server opens to one of the maps within s seconds (a timed event portal)
                if (pid.StartsWith("wait"))
                {
                    var w = pid[4..].Split(':', 2);
                    var maps = w[1].Split('/');
                    await until(() => Listed().Any(x => maps.Contains(x.TargetMap.ToString())), 60 * int.Parse(w[0]));
                    pid = "map:" + (Listed().LastOrDefault(x => maps.Contains(x.TargetMap.ToString()))?.TargetMap.ToString() ?? "-");
                }
                var list = Listed();
                var p = pid == "any" ? list.FirstOrDefault(x => x.HasBox && x.Glow && x.TargetMap != 0)
                    : pid.StartsWith("map:") ? list.LastOrDefault(x => x.TargetMap.ToString() == pid[4..])
                    : pid.StartsWith("type:") ? list.FirstOrDefault(x => x.Type.ToString() == pid[5..])
                    : list.FirstOrDefault(x => x.Id.ToString() == pid);
                int entered = 0; void Entered(int map, long ms) => entered++;
                live.FieldEntered += Entered;
                int sends = live.PortalSends, moves = live.ServerMoves;
                // a portal into the field the pc stands in arrives by UserMoveByPortal of the own object, not a field entry
                bool sameMap = p != null && (p.TargetMap == (live.CurrentEntry?.MapId ?? -1) || p.TargetMap == 0 && p.Type == 3);      // type 3 with no target map: a runtime portal inside the room (design lab)
                if (p != null && pfc.StandInPortal(p.Id))
                {
                    // the put's record goes out before any frame passes: the put clears the last-used latch, so the field's own portal
                    // poll can send the request on the next frame, and the server checks the box against the last record it has
                    if (GodotObject.IsInstanceValid(live.player)) { live.player.ForceSyncStep(); live.player.FlushStateSync(); }
                    await frames(60);
                    // the server checks the pc against the portal box: an idle rider put there made no record by itself
                    // the record is sent now, not left to the traffic window: a run had the portal request out before the record, so the
                    // server checked the box against the old point
                    if (GodotObject.IsInstanceValid(live.player)) { live.player.ForceSyncStep(); live.player.FlushStateSync(); await frames(10); }
                    if (pfc.LivePortalPoll()) pfc.LivePortalUse();
                    await frames(10);
                }
                bool sent = live.PortalSends > sends;
                GD.Print($"live: combat {step}: {(p == null ? "not listed here" : $"{p.Id} type {p.Type} shown {p.Shown} glow {p.Glow} -> field {p.TargetMap}")}, {(sent ? "sent" : "not sent")}");
                if (sent) { await until(() => entered > 0 || sameMap && live.ServerMoves > moves, 60 * 90); await frames(240); }
                live.FieldEntered -= Entered;
                if (sameMap) Check($"the move through {step} in map {live.CurrentEntry?.MapId} (server moves {live.ServerMoves - moves})", live.ServerMoves > moves);
                else Check($"the field entry through {step} (map {live.CurrentEntry?.MapId})", entered > 0);
                continue;
            }
            if (step == "watchmovie")      // a cut scene movie, not skipped: until it ends (the usm's end stops the pane) or the server stops it
            {
                await until(() => live.Movie.IsPlaying, 60 * 60);
                Check($"a cut scene movie plays ({live.Movie.Path})", live.Movie.IsPlaying);
                Shot("watchmovie_playing.png");
                await until(() => !live.Movie.IsPlaying, 60 * 240);
                Check("the movie stopped", !live.Movie.IsPlaying);
                await frames(30);
                Shot("watchmovie_after.png");
                Shows("after the movie");
                continue;
            }
            if (step.StartsWith("moviereal:"))      // moviereal:<end|yes|yesclick|no|button>: a cut scene movie stopped through the window's own input (Esc or the mouse on m_exit, the box answered with Enter, a mouse click on its first button, or Esc), then the guide's next prompt
            {
                string how = step[10..];
                var layers = Ui.MovieLayerHost.Layers;
                void MovieLog(string at) => GD.Print($"live: moviereal {how} {at}: playing {live.Movie.IsPlaying}, path {live.Movie.Path ?? "-"}, id {live.Movie.CutSceneId}, sends {live.Movie.Sends}, exit shown {live.Movie.ExitShown}; " +
                    $"{hud.CutSceneSwfPaneScripted()}; usm layer {hud.CutSceneVideoShown}; layer 35 {layers?.IsVisible(Ms2.Ui.CommonDepth.GuideEvent)}, 36 {layers?.IsVisible(Ms2.Ui.CommonDepth.SystemText)}; " +
                    $"guide loaded {hud.GuideEvent?.Loaded}, tutorial {hud.GuideEvent?.TutorialShowing}, summary {hud.GuideEvent?.SummaryShowing}, text tip {hud.GuideEvent?.IsTextTipShowing}, {Ms2.Ui.Guide.GuideManager.Current?.DescribeState() ?? "no guide"}; box {hud.ShownBoxScripted()?.Msg ?? "-"}; move held {Ms2.Ui.KeyInput.Shared.MoveHeld}");
                async Task Key(Key k)
                {
                    foreach (bool down in new[] { true, false })
                    {
                        Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = down });
                        await frames(4);
                    }
                }
                await until(() => live.Movie.IsPlaying, 60 * 60);
                Check($"moviereal {how}: a cut scene movie plays ({live.Movie.Path})", live.Movie.IsPlaying);
                if (!live.Movie.IsPlaying) continue;
                int id = live.Movie.CutSceneId, sends = live.Movie.Sends;
                await frames(60 * int.Parse(Env(Hook.LIVE_MOVIE_INTO, "6")));
                MovieLog("playing");
                Shot($"moviereal_{how}_playing.png");
                if (how != "end")
                {
                    if (how == "button")
                    {
                        var at = hud.CutSceneSwfExitPointScripted();
                        Check($"moviereal {how}: the skip button shows ({at})", at != null);
                        if (at is Vector2 p)
                        {
                            Input.ParseInputEvent(new InputEventMouseMotion { Position = p, GlobalPosition = p });
                            await frames(4);
                            Input.ParseInputEvent(new InputEventMouseButton { Position = p, GlobalPosition = p, ButtonIndex = MouseButton.Left, Pressed = true, ButtonMask = MouseButtonMask.Left });
                            await frames(4);
                            Input.ParseInputEvent(new InputEventMouseButton { Position = p, GlobalPosition = p, ButtonIndex = MouseButton.Left, Pressed = false });
                        }
                    }
                    else await Key(Godot.Key.Escape);
                    await until(() => hud.ShownBoxScripted() != null, 60 * 3); await frames(45);
                    var ask = hud.ShownBoxScripted();
                    MovieLog("asked");
                    Check($"moviereal {how}: the skip confirm shows ({ask?.Msg})", ask != null);
                    Check($"moviereal {how}: nothing sent before the answer", live.Movie.Sends == sends);
                    Shot($"moviereal_{how}_box.png");
                    if (how == "yesclick")      // the user's path: a real mouse press and release on the box's first button (m_button0)
                    {
                        var at = Ui.MessageBoxLayer.Instance?.ButtonPoint(0);
                        Check($"moviereal {how}: the box's first button shows ({at})", at != null);
                        if (at is Vector2 p)
                        {
                            Input.ParseInputEvent(new InputEventMouseMotion { Position = p, GlobalPosition = p });
                            await frames(4);
                            Input.ParseInputEvent(new InputEventMouseButton { Position = p, GlobalPosition = p, ButtonIndex = MouseButton.Left, Pressed = true, ButtonMask = MouseButtonMask.Left });
                            await frames(4);
                            Input.ParseInputEvent(new InputEventMouseButton { Position = p, GlobalPosition = p, ButtonIndex = MouseButton.Left, Pressed = false });
                        }
                    }
                    else await Key(how == "no" ? Godot.Key.Escape : Godot.Key.Enter);
                    await frames(30);
                    MovieLog("answered");
                    Check($"moviereal {how}: the box closed", hud.ShownBoxScripted() == null);
                    Check($"moviereal {how}: the stop request {(how == "no" ? "not sent" : "sent")} ({live.Movie.Sends - sends})", live.Movie.Sends == sends + (how == "no" || id == 0 ? 0 : 1));
                    // No: the movie plays on and the next step (another moviereal) answers it
                    if (how == "no") { await frames(60 * 2); Check($"moviereal {how}: the movie plays on", live.Movie.IsPlaying); Shot($"moviereal_{how}_after_no.png"); continue; }
                }
                await until(() => !live.Movie.IsPlaying, 60 * 240);
                Check($"moviereal {how}: the movie stopped", !live.Movie.IsPlaying);
                MovieLog("stopped");
                await until(() => (hud.GuideEvent?.TutorialShowing == true || hud.GuideEvent?.SummaryShowing == true || hud.GuideEvent?.IsTextTipShowing == true || Ms2.Ui.Guide.GuideManager.Current?.Entities.Any(e => e.State != 0) == true), 60 * 30);
                await frames(60);
                MovieLog("after");
                Shot($"moviereal_{how}_after.png");
                Check($"moviereal {how}: layers 35 and 36 shown again", layers == null || layers.IsVisible(Ms2.Ui.CommonDepth.GuideEvent) && layers.IsVisible(Ms2.Ui.CommonDepth.SystemText));
                Check($"moviereal {how}: the guide's next prompt shows", (hud.GuideEvent?.TutorialShowing == true || hud.GuideEvent?.SummaryShowing == true || hud.GuideEvent?.IsTextTipShowing == true || Ms2.Ui.Guide.GuideManager.Current?.Entities.Any(e => e.State != 0) == true));
                continue;
            }
            if (step == "appfocus:0" || step == "appfocus:1")      // the window loses (0) or gets (1) the focus (WM_ACTIVATEAPP, windowservice.cpp:801-831): the sound categories mute or come back, the hud video's mute stays after the focus is back
            {
                SoundBuses.AppFocus(step == "appfocus:1");
                var mix = Ms2.Formats.Options.SoundMix.Shared;
                GD.Print($"live: app focus {(mix.AppActive ? "back" : "lost")}: hud video muted {mix.MovieMuted}, movie bus {SoundBuses.BusGain(SoundBuses.Movie):F2}");
                continue;
            }
            if (step.StartsWith("movieframe:"))      // movieframe:<n>: a shot of the playing swf cut scene when its timeline reaches frame n (the same frame in two runs)
            {
                int want = int.Parse(step[11..]);
                await until(() => hud.CutSceneSwfFrame() >= want, 60 * 60);
                int got = hud.CutSceneSwfFrame();
                Check($"the cut scene swf reached frame {want} (at {got})", got >= want);
                Shot($"movieframe_{want}.png");
                continue;
            }
            if (step == "moviestate")      // what the cut scene pane holds now (the pane, the usm layer, the exit button), to compare before and after a field change
            {
                GD.Print($"live: movie state: playing {live.Movie.IsPlaying}, path {live.Movie.Path}, id {live.Movie.CutSceneId}, exit button {live.Movie.ExitShown}, usm layer shown {hud.CutSceneVideoShown}, field {live.CurrentEntry?.MapId}");
                Shot($"moviestate_{live.CurrentEntry?.MapId}.png");
                continue;
            }
            if (step == "camfree")      // the trigger camera is back in the follow mode
            {
                var cam = triggerFieldOf(live)?.TriggerCamera;
                Check($"the camera follows the pc (mode {cam?.ModeType})", cam?.ModeType == TriggerCamera.Target);
                Shot($"camfree_{live.CurrentEntry?.MapId}_{++camShots}.png");
                Shows("the follow camera");
                continue;
            }
            if (step.StartsWith("ridewarp:"))      // ridewarp:<ride id>:<map>: rides the row as rideraw does, then /warp while riding: the next field's quick slots come back unlocked, as before the ride
            {
                var a = step.Split(':');
                int rideId = int.Parse(a[1]);
                if (hud.ClearShotScripted()) GD.Print("live: combat level-up guide closed for the shots");
                int before = hud.ShownQuickSlotsScripted();
                hud.SubmitChatLine("/debug packet " + live.OwnRideBytes(true, rideId, 0x7e000100 + (rideId & 0xff)));
                await until(() => live.OwnRidee?.Id == rideId, 60 * 8);
                await frames(90);
                var on = hud.SkillSetScripted();
                Check($"ridewarp {rideId}: riding {live.OwnRidee?.Id}; {on.Text}", live.OwnRidee?.Id == rideId && on.Ok);
                int entered = 0; void Entered(int map, long ms) => entered++;
                live.FieldEntered += Entered;
                hud.SubmitChatLine("/warp " + a[2]);
                await until(() => entered > 0, 60 * 90); await frames(240);
                live.FieldEntered -= Entered;
                if (flow.GetTree().CurrentScene is Ui.HudScene next) hud = next;
                var after = hud.SkillSetScripted();
                int shown = hud.ShownQuickSlotsScripted();
                Check($"ridewarp {rideId}: map {live.CurrentEntry?.MapId} (entered {entered}), riding {live.OwnRidee?.Id.ToString() ?? "none"}; "
                    + $"{after.Text}; key table locked {live.KeyTable.Locked}; quick slots shown {shown}, {before} before the ride",
                    entered > 0 && live.OwnRidee == null && after.Ok && !live.KeyTable.Locked && shown == before && before > 0);
                Shot($"ridewarp_{rideId}.png");
                continue;
            }
            if (step.StartsWith("attendraw:"))      // attendraw:<event id>: a raw AttendGift event and an Attendance kind 7 the server's debug packet command sends (no test server holds a running one); the window opens on it
            {
                int eventId = int.Parse(step[10..]);
                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                bool sentEvent = hud.SubmitChatLine("/debug packet " + live.AttendEventBytes(eventId, now - 86400, now + 7 * 86400, 20302686, 20302775));
                await until(() => live.AttendDialog.Events.Any(e => e.Id == eventId), 60 * 8);
                Check($"attendraw {eventId}: the dialog holds the event (sent {sentEvent})", live.AttendDialog.Events.Any(e => e.Id == eventId));
                bool sentSelect = hud.SubmitChatLine("/debug packet " + live.AttendSelectBytes(eventId));
                await until(() => hud.AttendGiftOpenScripted, 60 * 8);
                await frames(90);
                Check($"attendraw {eventId}: the window opened (sent {sentSelect})", hud.AttendGiftOpenScripted);
                Shot($"attend_{eventId}.png");
                continue;
            }
            if (step.StartsWith("rideraw:"))      // rideraw:<ride id>: the own pc rides the row by a ResponseRide mode 0 the server's debug packet command sends, then rides off (mode 1)
            {
                int rideId = int.Parse(step[8..]);
                if (hud.ClearShotScripted()) GD.Print("live: combat level-up guide closed for the shots");
                bool sent = hud.SubmitChatLine("/debug packet " + live.OwnRideBytes(true, rideId, 0x7e000100 + (rideId & 0xff)));
                await until(() => live.OwnRidee?.Id == rideId, 60 * 8);
                await frames(90);
                Check($"rideraw {rideId}: riding (sent {sent}); {hud.RideHudScripted()}", live.OwnRidee?.Id == rideId);
                Shot($"ride_{rideId}_on.png");
                int loopFx = RideLoopScripted(live, "rideraw " + rideId, true, 0);
                var setOn = hud.SkillSetScripted();
                Check($"rideraw {rideId}: skillSetID {live.OwnPlayer?.Mount?.Data.SkillSetId}: {setOn.Text}", setOn.Ok);
                var avOn = hud.RideeAvatarScripted(string.IsNullOrEmpty(shots) ? null : System.IO.Path.Combine(shots, $"ride_{rideId}_portrait.png"));
                Check($"rideraw {rideId}: {avOn.Text}", avOn.Ok);
                hud.DriveTowardScripted(live.OwnPlayer.GlobalPosition + new Vector3(400, 0, 0), false);
                await frames(60);
                Shot($"ride_{rideId}_run.png");
                hud.DriveEnd();
                await frames(30);
                hud.SubmitChatLine("/debug packet " + live.OwnRideBytes(false, rideId, 0));
                await until(() => live.OwnRidee == null, 60 * 8);
                await frames(60);
                Check($"rideraw {rideId}: off; {hud.RideHudScripted()}", live.OwnRidee == null);
                RideLoopScripted(live, "rideraw " + rideId, false, loopFx);
                var setOff = hud.SkillSetScripted();
                Check($"rideraw {rideId}: after the ride off: {setOff.Text}", setOff.Ok);
                var avOff = hud.RideeAvatarScripted();
                Check($"rideraw {rideId}: after the ride off: {avOff.Text}", avOff.Ok);
                Shot($"ride_{rideId}_off.png");
                continue;
            }
            // ridestate:<ride id>:<stun effect>:<level>:<ms>: rides the row as rideraw does, then gives the riding pc the server's
            // UserState ladder 8, hit 0xd, dash 0x14, climb 0x1d and stun 0x12, a raw stun buff, and trigger emotions (sub 7: a
            // name the mount's kfm has, then one it lacks). PCBase::vfunc_59 hands each to the ridee (pcbase.cpp:1107-1110), which
            // takes only its own ids (ridee.cpp:365-374): the refused ones leave the mount and the rider as they were, the
            // emotion plays on the mount. A shot after each, the camera unmoved; then rides off.
            if (step.StartsWith("ridestate:"))
            {
                var c = step[10..].Split(':');
                int rideId = int.Parse(c[0]); uint sid = uint.Parse(c[1]); ushort lv = ushort.Parse(c[2]); uint ms = uint.Parse(c[3]);
                if (hud.ClearShotScripted()) GD.Print("live: combat level-up guide closed for the shots");
                hud.SubmitChatLine("/debug packet " + live.OwnRideBytes(true, rideId, 0x7e000100 + (rideId & 0xff)));
                await until(() => live.OwnRidee?.Id == rideId, 60 * 8);
                await frames(90);
                var me = live.OwnPlayer;
                string Pose() => $"body {me?.State}, mount {me?.Mount?.Current}, rider {me?.CurrentAnim}, ridee state {me?.RideeStateIds.State:x}, own state {live.Me.State:x}";
                string mount0 = me?.Mount?.Current, rider0 = me?.CurrentAnim;
                bool Kept() => live.OwnRidee?.Id == rideId && me.State == Player.MoveState.Idle && me.Mount?.Current == mount0 && me.CurrentAnim == rider0;
                Check($"ridestate {rideId}: riding; {Pose()}", live.OwnRidee?.Id == rideId);
                Shot($"ridestate_{rideId}_0.png");
                foreach (int st in new[] { 8, 0xd, 0x14, 0x1d, 0x12 })
                {
                    hud.SubmitChatLine("/debug packet " + live.OwnUserStateBytes(st));
                    await frames(45);
                    Check($"ridestate {rideId}: the server's state 0x{st:x} leaves the mount and the rider as they were; {Pose()}", Kept() && live.Me.State != st);
                    Shot($"ridestate_{rideId}_s{st:x}.png");
                    hud.SubmitChatLine("/debug packet " + live.OwnUserStateBytes(1));
                    await frames(45);
                }
                const int key = 0x7e000002;
                int entered0 = live.BuffStunsEntered;
                hud.SubmitChatLine("/debug packet " + live.OwnBuffBytes(0, key, sid, lv, ms + 10000));
                await frames(60);
                Check($"ridestate {rideId}: the stun buff {sid} enters no StateStun ({live.BuffStunsEntered - entered0} entries); {Pose()}",
                    live.BuffStunsEntered == entered0 && Kept() && live.Me.State != 0x12);
                Shot($"ridestate_{rideId}_buffstun.png");
                hud.SubmitChatLine("/debug packet " + live.OwnBuffBytes(1, key, 0, 0, 0));
                await until(() => live.Me.State != 0x12, 60 * 8);
                hud.SubmitChatLine("/debug packet " + live.OwnUserStateBytes(1));
                await frames(60);
                // a name on the mount's kfm: one of the npc action names the trigger data gives, else its land
                string name = new[] { "Bore_A", "Stun_A", "Attack_Idle_A" }.FirstOrDefault(n => me.Mount?.SequenceKey(n) != null)
                    ?? me.Mount?.Key("JUMP_LAND");
                string emoKey = name == null ? null : me.Mount?.SequenceKey(name);
                hud.SubmitChatLine("/debug packet " + live.OwnTriggerEmotionBytes(new[] { name ?? "" }));
                await frames(10);
                string pose35 = Pose();
                Check($"ridestate {rideId}: the trigger emotion {name} plays on the mount, the rider rides on; {pose35}",
                    me.State == Player.MoveState.TriggerEmotion && me.Mount?.Current == emoKey && me.CurrentAnim != emoKey && live.OwnRidee?.Id == rideId);
                Shot($"ridestate_{rideId}_emotion.png");
                await until(() => me.State != Player.MoveState.TriggerEmotion, 60 * 10);
                await frames(30);
                Check($"ridestate {rideId}: the emotion's end goes back to idle; {Pose()}", Kept());
                hud.SubmitChatLine("/debug packet " + live.OwnTriggerEmotionBytes(new[] { "Emotion_Hello_A" }));
                await frames(120);
                Check($"ridestate {rideId}: a name the mount lacks plays nothing and holds; {Pose()}",
                    me.State == Player.MoveState.TriggerEmotion && me.Mount?.Current == mount0 && live.OwnRidee?.Id == rideId);
                Shot($"ridestate_{rideId}_emotion_none.png");
                hud.SubmitChatLine("/debug packet " + live.OwnUserStateBytes(1));
                await frames(30);
                GD.Print($"live: combat {step}: after the idle state: {Pose()}");
                hud.SubmitChatLine("/debug packet " + live.OwnRideBytes(false, rideId, 0));
                await until(() => live.OwnRidee == null, 60 * 8);
                await frames(30);
                continue;
            }
            // ridestunmount:<ride id>:<stun effect>:<level>:<ms>: rides the row as rideraw does, then a raw OnBuff whose owner is
            // the mount's object id: the buff goes to the mount's own AdditionalCliList (scenestategame.cpp:7591-7603), whose
            // stun latch (additionalcli_2.cpp:786-835) shuts the mount's move gate (unit_141682f80.cpp:509-511), which the
            // riding move keys read (mypc.cpp:2941-2946): a held move key leaves the mount in place, the rider's own list enters no
            // StateStun. The removal opens the gate again and the same move carries the mount off. Then rides off.
            if (step.StartsWith("ridestunmount:"))
            {
                var c = step[14..].Split(':');
                int rideId = int.Parse(c[0]); uint sid = uint.Parse(c[1]); ushort lv = ushort.Parse(c[2]); uint ms = uint.Parse(c[3]);
                int rideeObject = 0x7e000100 + (rideId & 0xff);
                if (hud.ClearShotScripted()) GD.Print("live: combat level-up guide closed for the shots");
                hud.SubmitChatLine("/debug packet " + live.OwnRideBytes(true, rideId, rideeObject));
                await until(() => live.OwnRidee?.Id == rideId, 60 * 8);
                await frames(90);
                var me = live.OwnPlayer;
                Check($"ridestunmount {rideId}: riding", live.OwnRidee?.Id == rideId);
                bool open0 = !Ms2.Ui.InputBlock.RideeKeysBlocked && !live.OwnRideeStunned;
                const int key = 0x7e000003;
                int entered0 = live.BuffStunsEntered;
                bool sent = hud.SubmitChatLine("/debug packet " + live.OwnBuffBytes(0, key, sid, lv, ms + 10000, rideeObject));
                await until(() => live.OwnRideeStunned, 60 * 5);
                bool stunned = live.OwnRideeStunned, shut = Ms2.Ui.InputBlock.RideeKeysBlocked, clickShut = Ms2.Ui.InputBlock.ClickedMoveBlocked;
                // the move key itself through the engine's input: the scripted drive sets the move past the key read
                static void UpKey(bool down) => Input.ParseInputEvent(new InputEventKey { Keycode = Key.Up, PhysicalKeycode = Key.Up, Pressed = down });
                var at = me.GlobalPosition;
                UpKey(true);
                await frames(60);
                Shot($"ridestunmount_{rideId}_stunned.png");
                UpKey(false);
                var held = me.GlobalPosition - at; held.Y = 0;
                int riderEntries = live.BuffStunsEntered - entered0;
                hud.SubmitChatLine("/debug packet " + live.OwnBuffBytes(1, key, 0, 0, 0, rideeObject));
                await until(() => !live.OwnRideeStunned, 60 * 8);
                await frames(30);
                bool open1 = !Ms2.Ui.InputBlock.RideeKeysBlocked && !live.OwnRideeStunned;
                var at2 = me.GlobalPosition;
                UpKey(true);
                await frames(60);
                Shot($"ridestunmount_{rideId}_free.png");
                UpKey(false);
                var moved = me.GlobalPosition - at2; moved.Y = 0;
                GD.Print($"live: combat {step}: sent {sent}, open before {open0}, mount list stunned {stunned}, keys shut {shut}, click shut {clickShut}, " +
                    $"moved while stunned {held.Length():0.##}, rider stun entries {riderEntries}, open after {open1}, moved after {moved.Length():0.##}");
                Check($"ridestunmount {rideId}: a stun buff {sid} on the mount holds the mount against a held move and the rider's list enters no stun",
                    sent && open0 && stunned && shut && clickShut && held.Length() < 0.05f && riderEntries == 0);
                Check($"ridestunmount {rideId}: the buff's removal lets the mount move again", open1 && moved.Length() > 1f);
                hud.SubmitChatLine("/debug packet " + live.OwnRideBytes(false, rideId, 0));
                await until(() => live.OwnRidee == null, 60 * 8);
                await frames(30);
                continue;
            }
            if (step.StartsWith("ridecast:"))      // ridecast:<ride id>:<skill id>[:<frame>/<frame>...]: rides the row as rideraw does, casts the skill while riding (shots before, at the listed frames and after its end), then rides off
            {
                var rc = step[9..].Split(':');
                int rideId = int.Parse(rc[0]);
                uint sid = uint.Parse(rc[1]);
                var at = rc.Length > 2 ? rc[2].Split('/').Select(int.Parse).ToList() : new List<int> { 10, 20, 30 };
                if (hud.ClearShotScripted()) GD.Print("live: combat level-up guide closed for the shots");
                hud.SubmitChatLine("/debug packet " + live.OwnRideBytes(true, rideId, 0x7e000100 + (rideId & 0xff)));
                await until(() => live.OwnRidee?.Id == rideId, 60 * 8);
                await frames(90);
                var me = live.OwnPlayer;
                string Pose() => $"mount {me?.Mount?.Current}, rider {me?.CurrentAnim}, ridee state {me?.RideeStateIds.State:x}, skill {me?.SkillSequence}";
                Check($"ridecast {rideId}: riding; {Pose()}", live.OwnRidee?.Id == rideId);
                Shot($"ridecast_{rideId}_{sid}_0.png");
                GD.Print($"live: combat {step}: {(hud.CastSkillScripted(sid) ? "cast" : "refused")}; {Pose()}");
                int last = at.Count > 0 ? at.Max() : 0;
                for (int f = 1; f <= last; f++)
                {
                    await frames(1);
                    if (at.Contains(f)) { Shot($"ridecast_{rideId}_{sid}_f{f}.png"); GD.Print($"live: combat {step}: frame {f}: {Pose()}"); }
                }
                await until(() => me?.SkillSequence == null, 60 * 10);
                await frames(30);
                Check($"ridecast {rideId}: after the cast, still riding; {Pose()}", live.OwnRidee?.Id == rideId && me?.SkillSequence == null);
                Shot($"ridecast_{rideId}_{sid}_end.png");
                hud.SubmitChatLine("/debug packet " + live.OwnRideBytes(false, rideId, 0));
                await until(() => live.OwnRidee == null, 60 * 8);
                await frames(30);
                continue;
            }
            // ridereturn:<item id>:<ladder|rope|wall|water>[:x y z[/x y z]]: rides the item (as rideitem does), then goes at the
            // field's nearest ladder or rope, at a wall toward the first point (the jump key pressed until the climb starts), or
            // into water at the first point; then off it again (up to the top, a rope down again, or toward the second point). With a second point the
            // run starts there. One ride off and one ride on are sent, and the same mount is back.
            if (step.StartsWith("ridereturn:"))
            {
                var a = step.Split(':');
                int itemId = int.Parse(a[1]); string kind = a[2];
                var pts = a.Length > 3 ? a[3].Split('/').Select(p => p.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(float.Parse).ToArray())
                    .Select(c => new Vector3(c[0], c[2], -c[1])).ToList() : new List<Vector3>();
                var pc = live.OwnPlayer;
                string At() => $"{FieldPortals.ToMs2(pc.GlobalPosition)}, state 0x{live.OwnCurStateIdNow:x}/{live.OwnCurSubStateNow}, move {pc.State}";
                bool OnIt() => pc.State is Player.MoveState.Ladder or Player.MoveState.Rope or Player.MoveState.Climb;
                long Uid() { foreach (var e in live.Items.All) if (e.Id == itemId) return e.Uid; return 0; }
                async Task Goto(Vector3 at)
                {
                    var m = FieldPortals.ToMs2(at);
                    hud.SubmitChatLine($"/coord {m.X:0} {m.Y:0} {m.Z + 30:0} -f");
                    await until(() => new Vector2(pc.GlobalPosition.X - at.X, pc.GlobalPosition.Z - at.Z).Length() < 40, 60 * 4);
                    await frames(60);
                }
                async Task<bool> Ride()
                {
                    if (live.OwnRidee != null) return true;
                    live.UseRideeItem(Uid());
                    await until(() => live.OwnRidee != null, 60 * 12);
                    await frames(60);
                    return live.OwnRidee != null;
                }
                if (Uid() == 0) { hud.SubmitChatLine($"/item {itemId}"); await until(() => Uid() != 0, 60 * 5); }
                if (pts.Count > 1) await Goto(pts[1]);
                bool rode = await Ride();
                int ridee = live.OwnRidee?.Id ?? 0;
                Check($"ridereturn {kind}: riding {ridee}, at {At()}", rode);
                if (!rode) continue;
                int offs = live.ForcedRideOffsSent, backs = live.RideReturnsSent;
                bool reached = false;
                if (kind is "ladder" or "rope")
                {
                    bool rope = kind == "rope";
                    var here = pc.GlobalPosition;
                    var all = pc.Climbs.All.Where(c => c.Usable && c.IsRope == rope).ToList();
                    bool Bottom(Movement.Climbables.Climb c) => !all.Any(d => d != c && d.Base.Y < c.Base.Y - 1 &&
                        d.Base.Y > c.Base.Y - Movement.MoveConfig.LadderSpan - 10 && new Vector2(d.Base.X - c.Base.X, d.Base.Z - c.Base.Z).Length() < 10);
                    foreach (var c in all.Where(Bottom).OrderBy(c => (c.Base - here).Length()).Take(8).ToList())
                    {
                        if (!await Ride()) break;
                        offs = live.ForcedRideOffsSent; backs = live.RideReturnsSent;
                        await Goto(c.Base);
                        // touching down beside a ladder already asks for it (statefall.cpp:196-215); else walk into it, and let
                        // go once it is asked for: a late answer finds a pc that walked on out of reach of it
                        if (live.ForcedRideOffsSent == offs)
                        {
                            hud.DriveScripted(new Vector2(0, 1), false);
                            await until(() => live.ForcedRideOffsSent != offs, 120);
                            hud.DriveScripted(Vector2.Zero, false);
                        }
                        if (live.ForcedRideOffsSent != offs) await until(OnIt, 60 * 4);
                        if (reached = OnIt()) { hud.DriveScripted(new Vector2(0, 1), false); break; }
                        await until(() => live.OwnRidee != null, 60 * 4);
                    }
                    if (reached)
                    {
                        Shot($"ridereturn_{kind}_on.png");
                        // a rope's upper end holds the pc, only climbing down past its lower end lets go (statemanager.cpp:1441-1482)
                        if (rope) { await frames(60); hud.DriveScripted(new Vector2(0, -1), false); }
                        await until(() => !OnIt(), 60 * 20);
                    }
                }
                else if (kind == "wall")
                {
                    for (int n = 0; n < 60 * 8 && !OnIt(); n++) { hud.DriveTowardScripted(pts[0], false); pc.JumpHeld = n % 45 < 6; await frames(1); }
                    pc.JumpHeld = false;
                    if (reached = OnIt()) { hud.DriveScripted(new Vector2(0, 1), false); await frames(20); Shot($"ridereturn_{kind}_on.png"); await until(() => !OnIt(), 60 * 20); }
                }
                else
                {
                    for (int n = 0; n < 60 * 20 && live.OwnRidee != null && hud.DriveTowardScripted(pts[0], false) > 40; n++) await frames(1);
                    await until(() => live.OwnRidee == null, 60 * 3);
                    hud.DriveScripted(Vector2.Zero, false);
                    await frames(60);
                    reached = live.OwnRidee == null;
                    Shot($"ridereturn_{kind}_on.png");
                    Check($"ridereturn {kind}: off on the water, no ride on asked for there, at {At()}", reached && live.RideReturnsSent == backs);
                    for (int n = 0; n < 60 * 20 && live.OwnRidee == null && hud.DriveTowardScripted(pts[1], false) > 40; n++) await frames(1);
                }
                hud.DriveScripted(Vector2.Zero, false);
                string left = At();
                await until(() => live.OwnRidee != null, 60 * 5);
                await frames(60);
                hud.DriveEnd();
                Shot($"ridereturn_{kind}_back.png");
                Check($"ridereturn {kind}: reached {reached}, left it at {left}; ride offs sent {live.ForcedRideOffsSent - offs}, ride ons {live.RideReturnsSent - backs}, riding {live.OwnRidee?.Id ?? 0}, at {At()}",
                    reached && live.ForcedRideOffsSent == offs + 1 && live.RideReturnsSent == backs + 1 && live.OwnRidee?.Id == ridee && !live.RideReturnPending);
                continue;
            }
            if (step.StartsWith("rideitem:"))      // rideitem:<item id>[:stay]: the item into the bag (the server's GM item command), used as from a quickslot (the summon cast, then RequestRide), then used again to ride off; with stay the pc stays on the mount for the next steps
            {
                var ra = step[9..].Split(':');
                int itemId = int.Parse(ra[0]);
                bool stay = ra.Length > 1 && ra[1] == "stay";
                if (hud.ClearShotScripted()) GD.Print("live: combat level-up guide closed for the shots");
                long Uid() { foreach (var e in live.Items.All) if (e.Id == itemId) return e.Uid; return 0; }
                if (Uid() == 0) { hud.SubmitChatLine($"/item {itemId}"); await until(() => Uid() != 0, 60 * 5); }
                long uid = Uid();
                int ridee = hud.ItemRideeScripted(itemId);
                live.UseRideeItem(uid);
                await until(() => live.OwnRidee != null, 60 * 12);
                await frames(90);
                Check($"rideitem {itemId} (uid {uid}, ridee {ridee}): riding {live.OwnRidee?.Id}; {hud.RideHudScripted()}", live.OwnRidee?.Id == ridee && ridee != 0);
                Shot($"rideitem_{itemId}_on.png");
                int loopFx = RideLoopScripted(live, "rideitem " + itemId, true, 0);
                hud.DriveTowardScripted(live.OwnPlayer.GlobalPosition + new Vector3(400, 0, 0), false);
                await frames(60);
                Shot($"rideitem_{itemId}_run.png");
                hud.DriveEnd();
                await frames(30);
                if (stay) continue;
                live.UseRideeItem(uid);
                await until(() => live.OwnRidee == null, 60 * 8);
                await frames(60);
                Check($"rideitem {itemId}: off; {hud.RideHudScripted()}", live.OwnRidee == null);
                RideLoopScripted(live, "rideitem " + itemId, false, loopFx);
                Shot($"rideitem_{itemId}_off.png");
                continue;
            }
            if (step.StartsWith("npcnotice:"))      // npcnotice:<announce|popup>[:<key>[:<ms>]]: a raw NpcNotice the server's debug packet command sends (no AI of the server's data sends one); what the HUD showed, with a shot
            {
                var c = step[10..].Split(':');
                bool popup = c[0] == "popup";
                string before = hud.LastNpcNoticeShown;
                // the texts and illustration of npc AI nodes in the server data (AI_BullArmorRed's announce, AI_Conder_FR_Lv1's sidePopup),
                // or the given AI string key (with or without its $ marks) and duration, 6 s when none is given (a boss's own announce)
                string key = c.Length > 1 ? (c[1].StartsWith('$') ? c[1] : $"${c[1]}$") : null;
                bool sent = hud.SubmitChatLine("/debug packet " + (key != null
                    ? live.NpcNoticeBytes((byte)(popup ? 3 : 0), key, c.Length > 2 ? int.Parse(c[2]) : 6000, popup ? "Conder_smile" : "")
                    : popup ? live.NpcNoticeBytes(3, "$AI__AI_CONDER_FR_LV1__0$", 4000, "Conder_smile")
                            : live.NpcNoticeBytes(0, "$BullArmorRed_DashAttack$", 10000)));
                await until(() => hud.LastNpcNoticeShown != before, 60 * 5);
                await frames(30);
                Check($"npcnotice {step[10..]}: {hud.LastNpcNoticeShown} (sent {sent})", hud.LastNpcNoticeShown != before);
                Shot($"npcnotice_{c[0]}{(key != null ? "_" + key.Trim('$') : "")}.png");
                continue;
            }
            if (step.StartsWith("npcride:"))      // npcride:<owner npc>:<rider npc>: two spawned npcs and raw NpcRide packets (debug packet command; neither server sends one): the rider bound to the owner's Ride_A node, mode 0's damage, mode 2's end, then the own pc as the owner (no Ride_A: the rider is not moved)
            {
                var c = step[8..].Split(':');
                int ownerNid = int.Parse(c[0]), riderNid = int.Parse(c[1]);
                async System.Threading.Tasks.Task<FieldNpcs.Placed> SpawnNpc(int nid)
                {
                    int added = npcs;
                    hud.SubmitChatLine("/npc " + nid);
                    await until(() => npcs > added && lastNpc?.Row?.Id == nid, 60 * 5);
                    await frames(30);
                    return lastNpc?.Row?.Id == nid ? lastNpc : null;
                }
                var owner = await SpawnNpc(ownerNid);
                var rider = await SpawnNpc(riderNid);
                var r = live.remote;
                if (owner == null || rider == null || r == null)
                {
                    Check($"npcride {ownerNid}:{riderNid}: spawned owner {owner?.ObjectId} rider {rider?.ObjectId}", false);
                    continue;
                }
                int oid = owner.ObjectId, rid = rider.ObjectId;
                var was = r.NpcRideOf(rid);
                bool sent = hud.SubmitChatLine("/debug packet " + live.NpcRideBytes(rid, 1, oid));
                await until(() => r.NpcRideOf(rid)?.Owner == oid, 60 * 5);
                await frames(30);
                var on = r.NpcRideOf(rid);
                var node = r.RideNodeOf(oid);
                float off = on is { } o && node is { } n ? o.At.DistanceTo(n) : -1f;
                Check($"npcride {ownerNid}:{riderNid}: rider {rid} owner {on?.Owner} (sent {sent}); owner {oid} Ride_A {(node is { } nn ? $"{nn.X:0},{nn.Y:0},{nn.Z:0}" : "none")}, " +
                    $"rider at {(on is { } a ? $"{a.At.X:0},{a.At.Y:0},{a.At.Z:0}" : "-")} ({off:0.00} off), before {(was is { } w ? $"{w.At.X:0},{w.At.Y:0},{w.At.Z:0}" : "-")}",
                    // the rider is placed in the npc update, before the owner's animation moves its Ride_A bone in the same frame,
                    // so an animated node is a frame ahead of the rider (the client reads the node's last world transform too)
                    on?.Owner == oid && node != null && off >= 0 && off < 10f);
                Shot("npcride_on.png");
                const long damage = 123456789012;
                hud.SubmitChatLine("/debug packet " + live.NpcRideBytes(rid, 0, damage));
                await until(() => r.NpcRideOf(rid)?.AccumDamage == damage, 60 * 5);
                Check($"npcride {riderNid}: mode 0 accumulated damage {r.NpcRideOf(rid)?.AccumDamage}, owner kept {r.NpcRideOf(rid)?.Owner}",
                    r.NpcRideOf(rid)?.AccumDamage == damage && r.NpcRideOf(rid)?.Owner == oid);
                hud.SubmitChatLine("/debug packet " + live.NpcRideBytes(rid, 2));
                await until(() => r.NpcRideOf(rid)?.Owner == 0, 60 * 5);
                await frames(30);
                Check($"npcride {riderNid}: mode 2 owner {r.NpcRideOf(rid)?.Owner}", r.NpcRideOf(rid)?.Owner == 0);
                Shot("npcride_off.png");
                int self = r.Tracker.SelfObjectId;
                var before = r.NpcRideOf(rid)?.At;
                hud.SubmitChatLine("/debug packet " + live.NpcRideBytes(rid, 1, self));
                await until(() => r.NpcRideOf(rid)?.Owner == self, 60 * 5);
                await frames(30);
                var still = r.NpcRideOf(rid);
                var pcPos = live.OwnPlayer?.GlobalPosition;
                Check($"npcride {riderNid}: the own pc {self} as the owner: owner {still?.Owner}, pc Ride_A {(r.RideNodeOf(self) is { } pn ? $"{pn}" : "none")}, " +
                    $"rider moved {(still is { } s2 && before is { } b0 ? s2.At.DistanceTo(b0) : -1):0.0}, {(still is { } s3 && pcPos is { } pp ? s3.At.DistanceTo(pp) : -1):0} from the pc",
                    still?.Owner == self && r.RideNodeOf(self) == null);
                hud.SubmitChatLine("/debug packet " + live.NpcRideBytes(rid, 2));
                await until(() => r.NpcRideOf(rid)?.Owner == 0, 60 * 5);
                hud.SubmitChatLine("/debug packet " + live.NpcRideBytes(987654321, 1, oid));     // no such npc: OnNpcRide's FindNpcById fails, nothing read
                await frames(30);
                continue;
            }
            if (step.StartsWith("insignia:"))      // insignia:<symbol>: a raw Insignia for the own pc (debug packet command); the own record and name tag
            {
                ushort sym = ushort.Parse(step[9..]);
                bool sent = hud.SubmitChatLine("/debug packet " + live.OwnInsigniaBytes(sym, true));
                await until(() => live.Me.Insignia == sym && live.Me.InsigniaShown, 60 * 5);
                await frames(30);
                Check($"insignia {sym}: own record {live.Me.Insignia} shown {live.Me.InsigniaShown}, own tag shows {hud.OwnTagSymbolScripted()} (sent {sent})",
                    live.Me.Insignia == sym && hud.OwnTagSymbolScripted() == sym);
                Shot($"insignia_{sym}.png");
                continue;
            }
            if (step.StartsWith("follownpc:"))      // follownpc:<trigger>:<state index>: the GM trigger reset into the state that moves the user along a path (FollowNpc); the follow and its end
            {
                string[] parts = step[10..].Split(':');
                var pc = live.OwnPlayer;
                var at0 = pc.GlobalPosition;
                bool sent = hud.SubmitChatLine($"/trigger reset {parts[0]} --state {parts[1]}");
                await until(() => pc.State == Player.MoveState.TriggerFollowNpc, 60 * 15);
                bool followed = pc.State == Player.MoveState.TriggerFollowNpc;
                int npc = pc.FollowedNpc;
                // the walk along the path: every 15 frames the npc's sync key, the pc's sequence and where it stands; shots mid-path
                var mid = pc.GlobalPosition;
                var seen = new System.Collections.Generic.HashSet<string>();
                for (int f = 0; f < 60 * 60 && pc.State == Player.MoveState.TriggerFollowNpc; f += 15)
                {
                    var pose = pc.FindNpc?.Invoke(npc);
                    if (f <= 90) mid = pc.GlobalPosition;
                    if (f is 45 or 90 or 135) Shot($"follownpc_mid{f}.png");
                    GD.Print($"live: follownpc frame {f}: npc key {pose?.AnimKey}, pc plays {pc.CurrentAnim}, at {pc.GlobalPosition:F0}");
                    if (pc.CurrentAnim != null) seen.Add(pc.CurrentAnim);
                    await frames(15);
                }
                await frames(30);
                GD.Print($"live: follownpc sequences while following: {string.Join(",", seen)}; 0.5 s after: {pc.CurrentAnim} (state {pc.State})");
                Check($"follownpc {step[10..]}: followed npc {npc} ({followed}, sent {sent}); moved {at0.DistanceTo(mid):F0} in 1.5 s, {at0.DistanceTo(pc.GlobalPosition):F0} in all; state now {pc.State}",
                    followed && at0.DistanceTo(pc.GlobalPosition) > 50 && pc.State != Player.MoveState.TriggerFollowNpc);
                // the pc takes the followed dummy's sequences (StateTriggerFollowNpc): a path walked in the idle pose is the slide
                Check($"follownpc {step[10..]} pose: played {string.Join(",", seen)} while following", seen.Any(x => !x.StartsWith("idle", StringComparison.OrdinalIgnoreCase)));
                Shot("follownpc_off.png");
                continue;
            }
            if (step.StartsWith("balloonopens:"))      // balloonopens:<seconds>[:<every>]: the first open of each npc's balloon in the field, in ms from the step's start; shots at 1/2, 3/4 and the end, with <every> also one each <every> seconds (balloonopens_t<s>.png)
            {
                var parts = step[13..].Split(':');
                int secs = int.Parse(parts[0]);
                int every = parts.Length > 1 ? int.Parse(parts[1]) : 0;
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var opened = new System.Collections.Generic.Dictionary<int, long>();
                int shotAt = 0, nextEvery = every;
                while (clock.ElapsedMilliseconds < secs * 1000L)
                {
                    if (World.NpcEmoticons.Live?.Balloons?.Entities is { } ents)
                        foreach (var (id, e) in ents)
                            if (e.Active && !opened.ContainsKey(id)) opened[id] = clock.ElapsedMilliseconds;
                    long ms = clock.ElapsedMilliseconds;
                    if (shotAt == 0 && ms >= secs * 500L) { Shot("balloonopens_half.png"); shotAt = 1; }
                    else if (shotAt == 1 && ms >= secs * 750L) { Shot("balloonopens_3q.png"); shotAt = 2; }
                    else if (every > 0 && ms >= nextEvery * 1000L) { Shot($"balloonopens_t{nextEvery}.png"); nextEvery += every; }
                    await frames(1);
                }
                Shot("balloonopens_end.png");
                var times = opened.Values.OrderBy(x => x).ToList();
                // opens within one 100 ms window count as at once; the bug opened most of the field's balloons in one window,
                // each npc's own head start leaves a few per window, so more than a quarter (at least 3) at once fails
                int distinct = times.Select(x => x / 100).Distinct().Count();
                int most = times.Count == 0 ? 0 : times.GroupBy(x => x / 100).Max(g => g.Count());
                Check($"balloonopens {secs} s: {times.Count} npc balloons opened at ms [{string.Join(",", times)}], {distinct} distinct 100 ms windows, at most {most} in one",
                    times.Count < 3 || most <= Math.Max(2, times.Count / 4));
                continue;
            }
            if (step.StartsWith("ownstate:"))      // ownstate:<hex id>[:move]: the server's raw UserState for the own pc (its debug packet command), the exit timed
            {
                string[] parts = step[9..].Split(':');
                int st = Convert.ToInt32(parts[0], 16);
                bool moveOut = parts.Length > 1 && parts[1] == "move";   // a casting-bar state left by walking (its vfunc_8)
                var row = Ms2.Ui.OwnStateExit.OfOwnState(st);
                int before = live.ServerStatesEntered, castsBefore = live.ownStateCasts;
                int faces0 = live.OwnStateFaces, dash0 = live.SwimDashEffects, dashStops0 = live.SwimDashEffectsStopped;
                string face0 = live.OwnPlayer.FaceEmotion?.Current;
                bool castState = row?.Cause == Ms2.Ui.StateExitCause.CastingBar;
                bool sent = hud.SubmitChatLine("/debug packet " + live.OwnUserStateBytes(st));
                await until(() => live.ServerStatesEntered > before, 60 * 5);
                bool entered = live.ServerStatesEntered > before;
                bool cast = live.ownStateCasts > castsBefore;
                var castReq = cast ? live.LastOwnStateCast : null;
                double expect = castState ? (castReq?.DurationMs ?? -1000) / 1000.0 : live.ServerStateExitLeft;
                bool barRan = live.CastingBarRuns;
                string enterPlayed = live.OwnStateEnterPlayed;
                ulong w0 = Time.GetTicksMsec();   // the casting bar's timer runs on the real clock (Timer::FUN_1408688e0)
                ulong f0 = Engine.GetProcessFrames();   // game time: the runs step a fixed 1/60 s a frame (--fixed-fps 60)
                var at = live.OwnPlayer.GlobalPosition;
                // a move held through the state: a held body stays put; a casting-bar state is left by it (its vfunc_8), so
                // only the :move form holds one
                if (!castState || moveOut) hud.DriveTowardScripted(at + new Vector3(600, 0, 0), false);
                // what the state plays on the body (Ms2.Ui.OwnStateExit.Enters): the model's sequences, the body's sequences
                // and its hide, frame by frame, and a shot halfway through
                var asked = new List<string>(); var shown = new List<string>(); bool wasHidden = false, shotTaken = false;
                ulong half = (ulong)(expect > 0 && !castState ? expect * 30 : 20);
                await until(() =>
                {
                    if (live.OwnStatePlayed is { } pl && (asked.Count == 0 || asked[^1] != pl)) asked.Add(pl);
                    string cur = live.OwnPlayer.CurrentAnim;
                    if (shown.Count == 0 || shown[^1] != cur) shown.Add(cur);
                    wasHidden |= live.OwnPlayer.IsHidden;
                    barRan |= live.CastingBarRuns;
                    bool shotDue = castState ? expect > 0 && Time.GetTicksMsec() - w0 >= (ulong)(expect * 500) : Engine.GetProcessFrames() - f0 >= half;
                    if (!shotTaken && shotDue) { Shot($"ownstate-{st:x}{(moveOut ? "-move" : "")}.png"); shotTaken = true; }
                    return live.Me.State != st;
                }, 60 * 12);
                double took = castState ? (Time.GetTicksMsec() - w0) / 1000.0 : (Engine.GetProcessFrames() - f0) / 60.0;
                if (moveOut)   // the walk goes on past the leave
                {
                    ulong m0 = Engine.GetProcessFrames();
                    await until(() =>
                    {
                        string cur = live.OwnPlayer.CurrentAnim;
                        if (shown.Count == 0 || shown[^1] != cur) shown.Add(cur);
                        return Engine.GetProcessFrames() - m0 >= 20;
                    }, 60);
                }
                hud.DriveEnd();
                var shift = live.OwnPlayer.GlobalPosition - at; shift.Y = 0;
                float moved = shift.Length();   // on the flat: a fall or a landing is not a move
                await frames(2);
                bool barAfter = live.CastingBarRuns;
                if (castState)
                    GD.Print($"live: combat ownstate 0x{st:x} casts: started {cast} ({castReq?.StringCommonId ?? 0:x} {castReq?.DurationMs ?? 0} ms \"{(castReq == null || castReq.StringCommonId < 0 ? "" : Ms2.Ui.Hud.MessageBoxData.Common(castReq.StringCommonId))}\"), the bar ran {barRan}, runs after {barAfter}, moved out {moveOut}");
                GD.Print($"live: combat ownstate 0x{st:x} ({row?.Class} {row?.Cause}): sent {sent}, entered {entered}, expected exit {expect:0.###} s, state now {live.Me.State} after {took:0.###} s, moved {moved:0.##}");
                var enterRow = Ms2.Ui.OwnStateExit.EnterOfOwnState(st);
                GD.Print($"live: combat ownstate 0x{st:x} plays ({enterRow?.Play} {enterRow?.What}): asked [{string.Join(", ", asked)}], body [{string.Join(", ", shown)}], hidden {wasHidden}, now hidden {live.OwnPlayer.IsHidden}");
                if (enterRow?.Play == Ms2.Ui.StateEnterPlay.Sequence && castState && expect == 0)
                    // a 0 ms cast completes in the enter and the state's first update leaves: the sequence is asked for and
                    // shown for no frame, as the client's
                    Check($"server state 0x{st:x} asks for its sequence and leaves on its first update ({enterPlayed})",
                        enterPlayed == Ms2.Ui.OwnStateExit.AutoInteractionSequence && took < 0.1);
                else if (enterRow?.Play == Ms2.Ui.StateEnterPlay.Sequence)
                    Check($"the body plays server state 0x{st:x}'s sequences as the client ({string.Join(", ", asked)})",
                        asked.Count > 0 && asked.Where(n => n != Ms2.Ui.OwnStateExit.TalkAction).All(n => shown.Contains(n.ToLowerInvariant())));
                else if (enterRow?.Play == Ms2.Ui.StateEnterPlay.Hide)
                    Check($"the body is hidden for server state 0x{st:x} and shown after it", wasHidden && !live.OwnPlayer.IsHidden);
                bool ok = entered && row?.Cause switch
                {
                    Ms2.Ui.StateExitCause.AtOnce or Ms2.Ui.StateExitCause.Fallback => live.Me.State != st && took < 0.1,
                    // StateLadder / StateRope with nothing in reach: StateIdle at once
                    Ms2.Ui.StateExitCause.Body when st is 8 or 9 => live.Me.State != st && took < 0.1,
                    Ms2.Ui.StateExitCause.Timer or Ms2.Ui.StateExitCause.SequenceEnd =>
                        expect > 0 && live.Me.State != st && System.Math.Abs(took - expect) < 0.15 && moved < 0.05f,
                    Ms2.Ui.StateExitCause.NoSelfExit => live.Me.State == st && moved < 0.05f,
                    // the bar shows for the cast's time (a 0 ms cast the movie completes at once) and its finish leaves; a
                    // walk leaves at once and stops the bar
                    Ms2.Ui.StateExitCause.CastingBar when moveOut => cast && live.Me.State != st && took < 0.5 && !barAfter && moved > 0.05f
                        && shown.Any(n => n.StartsWith("run", StringComparison.Ordinal) || n.StartsWith("walk", StringComparison.Ordinal)),
                    Ms2.Ui.StateExitCause.CastingBar => cast && live.Me.State != st && !barAfter && moved < 0.05f
                        && (expect > 0 ? barRan && System.Math.Abs(took - expect) < 0.15 : took < 0.1),
                    _ => false,
                } == true;
                Check($"the own pc leaves server state 0x{st:x} as the client ({row?.Cause})", ok);
                if (st == 0x12)   // StateStun::vfunc_4's face (statestun.cpp:112)
                    Check($"server state 0x12 plays the Stun face ({live.OwnStateFaces - faces0} play(s), last {live.LastOwnStateFace}, played {live.LastOwnStateFacePlayed}, face now {live.OwnPlayer.FaceEmotion?.Current ?? "none"})",
                        live.OwnStateFaces == faces0 + 1 && live.LastOwnStateFace == Ms2.Net.Replay.StunState.Face && (live.LastOwnStateFacePlayed || face0 == Ms2.Net.Replay.StunState.Face));
                if (st == 0x1c)   // StateSwimDash's dash effect at the pc after its fallback, each entry stopping the last (stateswimdash.cpp:92-108, 221-233)
                {
                    int entries = live.ServerStatesEntered - before, started = live.SwimDashEffects - dash0, stopped = live.SwimDashEffectsStopped - dashStops0;
                    Check($"server state 0x1c starts its kept dash effect at the pc on each of its {entries} entries, the last stopped first ({live.LastSwimDashEffect}, id {live.SwimDashEffectId}, started {started}, stopped {stopped})",
                        entries > 0 && started == entries && stopped == started - (dash0 == 0 ? 1 : 0)
                        && live.SwimDashEffectId != 0 && live.LastSwimDashEffect == live.SwimDashEffectName());
                }
                if (st is 0x1d or 8 or 9)   // SetShadowVisible(false) after the fallback to StateIdle (state.cpp:1038, stateladder.cpp:202, statemanager.cpp:1262)
                {
                    bool has = live.OwnPlayer.HasSimpleShadow;
                    Check($"server state 0x{st:x} leaves the own shadow off ({(has ? $"simple shadow shown {live.OwnPlayer.ShadowShown}" : "no simple shadow at this level")})",
                        !has || !live.OwnPlayer.ShadowShown);
                }
                await frames(30);
                continue;
            }
            if (step.StartsWith("talkstate:"))      // talkstate:<npc id>: a spawned npc's talk opened (NpcTalk 1), then the server's StateTalk 0x16
            {
                int nid = int.Parse(step[10..]);
                int added = npcs;
                hud.SubmitChatLine("/npc " + nid);
                await until(() => npcs > added && lastNpc?.Row?.Id == nid, 60 * 5); await frames(60);
                var npc = lastNpc;
                bool spawned = npc?.Row?.Id == nid && npc.ObjectId != 0;
                // MyPC::vfunc_94 (mypc.cpp:2908-2930): the talk's own start turns the player to the npc (LookAtPoint) and enters StateTalk
                // itself; no server state and no scripted facing here. The player starts turned away so the turn is the talk's.
                int before = live.ServerStatesEntered;
                float aimed = 0;
                bool turnedAway = false;
                if (spawned)
                {
                    var me = live.OwnPlayer.GlobalPosition;
                    aimed = Ms2.Ui.Guide.TriggerGuide.LookAtYawDeg(new System.Numerics.Vector3(me.X, -me.Z, me.Y),
                        new System.Numerics.Vector3(npc.Position.X, -npc.Position.Z, npc.Position.Y)) ?? 0;
                    live.OwnPlayer.FaceRotZ(aimed + 180f);
                    turnedAway = MathF.Abs(Mathf.Wrap(live.OwnPlayer.FacingRotZ - aimed, -180f, 180f)) > 90f;
                    live.SendTalk(new Ms2.Net.Packets.NpcTalkBeginRequest(npc.ObjectId));
                }
                await until(() => live.TalkNpcId != 0 || live.ServerStatesEntered > before, 60 * 5);
                await until(() => live.ServerStatesEntered > before, 60 * 5); await frames(10);
                // an npc with no talk script in this data closes the talk at once (FUN_141b1ff80): no talk npc, IDLE
                bool open = spawned && live.TalkNpcId == npc.ObjectId && live.IsTalking();
                bool entered = live.ServerStatesEntered > before;
                bool sent = entered;
                var shown = new System.Collections.Generic.List<string>();
                ulong f0 = Engine.GetProcessFrames();
                bool upShot = false, idleShot = false;
                bool left = false;
                await until(() =>
                {
                    string cur = live.OwnPlayer.CurrentAnim;
                    if (shown.Count == 0 || shown[^1] != cur) shown.Add(cur);
                    ulong n = Engine.GetProcessFrames() - f0;
                    if (live.Me.State != 0x16) left = true;
                    if (!upShot && n >= 20) { Shot($"talkstate-{nid}-up.png"); upShot = true; }
                    if (!idleShot && n >= 150) { Shot($"talkstate-{nid}-idle.png"); idleShot = true; }
                    return n >= 180;
                }, 300);
                // statetalk.cpp:101-137: the talk npc's talkAni and the own TALK_UP and TALK_IDLE -> TALK_UP forced (ChatUp_A clamps),
                // its end -> phase 0x48: TALK_IDLE with the own chat balloon active, else LISTEN_IDLE (162-178, 215-222); else IDLE.
                // vfunc_8 is empty (209-211): the body stays in StateTalk.
                float facingErr = spawned ? MathF.Abs(Mathf.Wrap(live.OwnPlayer.FacingRotZ - aimed, -180f, 180f)) : 180f;
                bool up = open && npc.Row.TalkAni && live.OwnPlayer.HasTalkUp && live.OwnPlayer.HasTalkIdle;
                string played = live.OwnStatePlayed;
                bool loops = live.OwnStatePlayedLoops;
                bool balloon = live.OwnBalloonActive();
                string idle = Ms2.Ui.OwnStateExit.TalkIdleOf(balloon);
                int phase = live.OwnTalkPhase;
                GD.Print($"live: combat talkstate {nid}: spawned {spawned}, talk open {open} (npc {live.TalkNpcId}), talkAni {npc?.Row?.TalkAni}, TALK_UP {live.OwnPlayer.TalkUpSequence ?? "none"}, sent {sent}, state {live.Me.State} (left {left}), phase 0x{phase:x}, plays {played} loops {loops}, own balloon {balloon}, body [{string.Join(", ", shown)}]");
                Check($"the talk's own start entered StateTalk (no server state) and turned the player from {(turnedAway ? "away" : "?")} to npc {nid} (off by {facingErr:0.#} deg)",
                    spawned && entered && turnedAway && (!open || facingErr < 15f));
                if (!open)
                {
                    // the talk closed at once (no script): ResetTalk leaves the state it entered (uitalkcinematic.cpp:1507-1519)
                    Check($"npc {nid}'s talk closed at once leaves the state the talk entered", spawned && entered && live.Me.State == 0);
                    await frames(30);
                    continue;
                }
                Check($"StateTalk with npc {nid}'s talk open (talkAni {npc?.Row?.TalkAni}) plays {(up ? $"TALK_UP once, then {idle}" : "IDLE")} and holds the body as the client",
                    spawned && live.Me.State == 0x16 && !left
                    && (up ? phase == Ms2.Ui.OwnStateExit.TalkPhaseIdle && played == idle && loops
                             && shown.IndexOf(live.OwnPlayer.TalkUpSequence) is >= 0 and var ui && ui < shown.Count - 1
                           : phase == Ms2.Ui.OwnStateExit.TalkPhaseNone && played == Ms2.Ui.OwnStateExit.TalkAction));
                // StateTalk::vfunc_5 (statetalk.cpp:142-150): the state left with the talk open sends NpcTalk 0
                int ends0 = live.OwnTalkEnds;
                bool wasTalking = live.IsTalking();
                hud.SubmitChatLine("/debug packet " + live.OwnUserStateBytes(1));
                await until(() => live.Me.State != 0x16, 60 * 5);
                await frames(10);
                Check(wasTalking ? $"StateTalk left with npc {nid}'s talk open ends the talk (NpcTalk 0)" : $"StateTalk left with no talk open sends nothing (npc {nid})",
                    wasTalking ? live.OwnTalkEnds == ends0 + 1 && !live.IsTalking() : live.OwnTalkEnds == ends0);
                if (live.IsTalking()) live.EndTalk();
                await frames(60);
                continue;
            }
            // castpair:<skill id>:<frames between>[:<frames after>]: the own cast twice, the second the given frames after the
            // first; each own region hit send (1/1) is logged with MS2_LIVE_PACKETS=1, and the counts here
            if (step.StartsWith("castpair:"))
            {
                var c = step[9..].Split(':');
                uint sid = uint.Parse(c[0]);
                int between = int.Parse(c[1]), after = c.Length > 2 ? int.Parse(c[2]) : 240;
                int d0 = live.DamagesSent, h0 = live.HitsSent;
                bool first = hud.CastSkillScripted(sid);
                await frames(between);
                int h1 = live.HitsSent;
                bool second = hud.CastSkillScripted(sid);
                await frames(after);
                GD.Print($"live: combat {step}: first {(first ? "cast" : "refused")}, second {(second ? "cast" : "refused")}, " +
                    $"1/0 sent {live.DamagesSent - d0}, 1/1 sent {h1 - h0} before the second cast and {live.HitsSent - h1} after");
                continue;
            }
            // stunswing:<skill id>:<effect id>:<level>:<ms>: the own cast; at its first attack send (1/0) a raw OnBuff adds the stun
            // effect; the region hit sends (1/1) counted after it, a second swing tried while stunned, then the effect removed.
            // The second swing goes by the skill's key first (the key read and its gate, Unk_PCMove::FUN_141683ef0), then by a
            // slot click with no key (FUN_14092f4e0 -> MyPC::vfunc_102, which the client does not gate on the stun)
            if (step.StartsWith("stunswing:"))
            {
                var c = step[10..].Split(':');
                uint sid = uint.Parse(c[0]), id = uint.Parse(c[1]); ushort lv = ushort.Parse(c[2]); uint ms = uint.Parse(c[3]);
                const int key = 0x7e000002;
                int dik = hud.SkillKeyScripted(sid);
                if (dik == 0)
                {
                    hud.SkillBookOpenScripted();
                    await until(() => hud.SkillBookTreeShown, 60 * 10); await frames(30);
                    for (int s = 0; s < 8 && dik == 0; s++)
                    {
                        hud.SkillBookDragScripted(sid, s);
                        await until(() => hud.QuickSlotOfSkill(sid) == s, 60 * 5); await frames(10);
                        dik = hud.SkillKeyScripted(sid);
                    }
                    for (int e = 0; e < 3 && hud.SkillBookShown; e++) { hud.EscScripted(); await frames(60); }
                }
                GD.Print($"live: combat {step}: skill {sid} on key 0x{dik:x}");
                await frames(240);      // past the cooldown of an earlier cast
                int d0 = live.DamagesSent, h0 = live.HitsSent, stuns0 = live.BuffStunsEntered;
                bool cast = hud.CastSkillScripted(sid);
                await until(() => live.DamagesSent > d0, 60 * 3);
                int h1 = live.HitsSent;
                bool sent = hud.SubmitChatLine("/debug packet " + live.OwnBuffBytes(0, key, id, lv, ms + 10000));
                await until(() => live.BuffStunsEntered > stuns0, 60 * 3);
                int h2 = live.HitsSent;
                bool stunned = live.OwnBuffList?.IsStunned ?? false;
                await frames(270);      // past the skill's cooldown, inside the stun
                int k3 = live.CastsSent, kd3 = live.DamagesSent;
                bool keyed = dik != 0 && hud.CastKeyPressScripted(dik);
                await frames(30);
                GD.Print($"live: combat {step}: the key 0x{dik:x} pressed while stunned (latched {live.OwnBuffList?.IsStunned ?? false}, " +
                    $"state {live.Me.State}): {(keyed ? "gave a skill" : "read nothing")}, skill state {(hud.OwnSkillStateRunsScripted ? "entered" : "not entered")}, " +
                    $"casts sent {live.CastsSent - k3}, 1/0 {live.DamagesSent - kd3}");
                int d3 = live.DamagesSent, c3 = live.CastsSent;
                bool again = hud.CastSkillScripted(sid);
                await frames(2);
                bool clickState = hud.OwnSkillStateRunsScripted;
                await frames(118);
                GD.Print($"live: combat {step}: the slot click with no key while stunned: {(again ? "cast" : "refused")}, skill state " +
                    $"{(clickState ? "entered" : "not entered")}, casts sent {live.CastsSent - c3}, state now {live.Me.State}");
                GD.Print($"live: combat {step}: {(cast ? "cast" : "refused")}, 1/0 sent {d3 - d0}, 1/1 sent {h1 - h0} before the stun, " +
                    $"{h2 - h1} before it was seen, {live.HitsSent - h2} while stunned (stun sent {sent}, entered {live.BuffStunsEntered > stuns0}, " +
                    $"latched {stunned}); the swing while stunned {(again ? "cast" : "refused")}, its 1/0 {live.DamagesSent - d3}");
                hud.SubmitChatLine("/debug packet " + live.OwnBuffBytes(1, key, 0, 0, 0));
                await until(() => live.Me.State != 0x12, 60 * 8);
                await frames(60);
                continue;
            }
            // npcstun:<skill id>[+<skill id>][:<tries>]: a mob (MS2_LIVE_COMBAT_MOB) spawned, run to and the skill cast at it (with a
            // second skill, that one cast at it a second later: the first's buff stuns the next hit's target) until the server's stun buff on it puts
            // it in StateStun (at most tries casts, past the cooldown); its state, sequence and place are logged as
            // they change, with a shot in the stun, until it leaves StateStun and 3 s after; the sync blocks it did not take counted.
            // npcstun:raw:<effect id>:<ms>: the same mob hit once by the attack key, then a raw OnBuff (debug packet command) puts
            // the stun effect on it for ms and removes it: the server does not know, so its blocks keep the mob's own moves and casts
            if (step.StartsWith("npcstun:"))
            {
                var c = step[8..].Split(':');
                bool raw = c[0] == "raw";
                var pair = c[0].Split('+');
                uint then = !raw && pair.Length > 1 ? uint.Parse(pair[1]) : 0;
                uint sid = raw ? 0 : uint.Parse(pair[0]), rawEffect = raw ? uint.Parse(c[1]) : 0, rawMs = raw ? uint.Parse(c[2]) : 0;
                int tries = raw ? 1 : c.Length > 1 ? int.Parse(c[1]) : 4;
                const int rawKey = 0x7e000003;
                bool rawRemoved = false;
                int mob = int.Parse(Env(Hook.LIVE_COMBAT_MOB, "0")), added = npcs;
                for (int e = 0; e < 3 && hud.EscScripted(); e++) await frames(30);      // the windows a login opens, off the shots
                hud.SubmitChatLine("/npc " + mob);
                await until(() => npcs > added, 60 * 5); await frames(120);
                var target = lastNpc;
                bool Stunned() => live.NpcStunView(target.ObjectId)?.State == 0x12;
                bool entered = false; int casts = 0;
                for (; casts < tries && !entered; )
                {
                    if (!Alive(target))      // the last hit killed it: another one
                    {
                        added = npcs;
                        hud.SubmitChatLine("/npc " + mob);
                        await until(() => npcs > added, 60 * 5); await frames(120);
                        if (!Alive(lastNpc)) break;
                        target = lastNpc;
                    }
                    float dist = hud.FaceScripted(target.Position);
                    for (int walk = 0; walk < 60 * 10 && dist > 120 && Alive(target); walk++) { dist = hud.DriveTowardScripted(target.Position, false); await frames(1); }
                    hud.DriveEnd(); await frames(5);
                    dist = hud.FaceScripted(target.Position);
                    casts++;
                    if (raw)
                    {
                        hud.AttackScripted(); await frames(90);
                        bool sent = hud.SubmitChatLine("/debug packet " + live.OwnBuffBytes(0, rawKey, rawEffect, 1, rawMs + 10000, target.ObjectId));
                        GD.Print($"live: combat {step}: the raw stun buff on npc {target.ObjectId} at distance {dist:F0}: {(sent ? "sent" : "no chat window")}");
                    }
                    else
                    {
                        bool cast = hud.CastSkillScripted(sid);
                        GD.Print($"live: combat {step}: cast {casts} at distance {dist:F0}: {(cast ? "cast" : "refused")}");
                        if (then != 0)
                        {
                            await frames(60);
                            hud.FaceScripted(target.Position);
                            GD.Print($"live: combat {step}: skill {then} after it: {(hud.CastSkillScripted(then) ? "cast" : "refused")}");
                        }
                    }
                    await until(Stunned, 60 * 3);
                    entered = Stunned();
                    if (!entered && !raw) await frames(60 * 8);      // past the cooldown
                }
                var seen = new List<string>();
                float moved = 0;
                var b0 = live.NpcStunCounts;
                int stunFrames = 0;
                bool left = false;
                if (entered && live.NpcStunView(target.ObjectId) is { } v0)
                {
                    var at = v0.At; ulong f0 = Engine.GetProcessFrames(); bool shot = false;
                    string lastSeq = null; byte lastState = 0; ulong leftAt = 0;
                    ulong latchClearAt = 0;   // the frame its list let go of the stun; the state leaves the next one (PCBase::vfunc_53's order)
                    await until(() =>
                    {
                        if (live.NpcStunView(target.ObjectId) is not { } v) return true;
                        ulong f = Engine.GetProcessFrames() - f0;
                        if (v.State != lastState || v.Playing != lastSeq)
                        {
                            lastState = v.State; lastSeq = v.Playing;
                            seen.Add($"0x{v.State:x}/{v.Playing}");
                            var nc = live.NpcStunCounts;
                            GD.Print($"live: combat {step}: frame {f}: npc {target.ObjectId} state 0x{v.State:x}, sub 0x{v.Sub:x}, sequence {v.Playing}, " +
                                $"blocks not taken: sequences {nc.Plays - b0.Plays}, states {nc.States - b0.States}");
                        }
                        if (raw && !rawRemoved && f >= rawMs * 60 / 1000)
                        {
                            rawRemoved = true;
                            hud.SubmitChatLine("/debug packet " + live.OwnBuffBytes(1, rawKey, 0, 0, 0, target.ObjectId));
                            GD.Print($"live: combat {step}: frame {f}: the raw stun buff removed");
                        }
                        if (latchClearAt == 0 && f > 0 && !live.NpcBuffStunned(target.ObjectId))
                        {
                            latchClearAt = f;
                            GD.Print($"live: combat {step}: frame {f}: npc {target.ObjectId}'s list let go of the stun, state 0x{v.State:x}");
                        }
                        if (v.State != 0x12 && !left && latchClearAt != 0)
                            GD.Print($"live: combat {step}: stun end: list let go at frame {latchClearAt}, StateStun left at frame {f} " +
                                $"({f - latchClearAt} frame(s) later)");
                        if (v.State == 0x12)
                        {
                            stunFrames++;
                            var d = v.At - at; d.Y = 0;
                            moved = Math.Max(moved, d.Length());
                            if (!shot && f >= 15) { Shot($"npcstun-{mob}-in.png"); shot = true; }
                        }
                        else if (!left) { left = true; leftAt = f; }
                        return left && f >= leftAt + 180;
                    }, 60 * 15);
                    Shot($"npcstun-{mob}-after.png");
                }
                var b1 = live.NpcStunCounts;
                GD.Print($"live: combat {step}: mob {mob} object {target?.ObjectId}: {casts} cast(s), entered {entered}, {stunFrames} frame(s) in StateStun, " +
                    $"moved {moved:0.##} while stunned, left {left}; sync blocks not taken while watched: sequences {b1.Plays - b0.Plays}, states {b1.States - b0.States}; " +
                    $"seen [{string.Join(", ", seen)}]");
                if (raw && entered && !rawRemoved) hud.SubmitChatLine("/debug packet " + live.OwnBuffBytes(1, rawKey, 0, 0, 0, target.ObjectId));
                Check($"a mob stunned by {(raw ? $"a raw effect {rawEffect}" : $"skill {sid}")} enters StateStun, plays a stun sequence and leaves it when the stun ends",
                    entered && left && seen.Any(s => s.StartsWith("0x12/", StringComparison.Ordinal) && Ms2.Net.Replay.StunState.IsSetSequence(s[5..])));
                continue;
            }
            if (step.StartsWith("buffstun:"))      // buffstun:<effect id>:<level>:<ms>: a raw OnBuff adding a stun effect to the own pc, then its removal
            {
                var c = step[9..].Split(':');
                uint id = uint.Parse(c[0]); ushort lv = ushort.Parse(c[1]); uint ms = uint.Parse(c[2]);
                const int key = 0x7e000001;
                int before = live.BuffStunsEntered, faces0 = live.OwnStateFaces;
                bool sent = hud.SubmitChatLine("/debug packet " + live.OwnBuffBytes(0, key, id, lv, ms + 10000));
                await until(() => live.BuffStunsEntered > before, 60 * 5);
                bool entered = live.BuffStunsEntered > before;
                var got = live.LastOwnBuff;
                GD.Print($"live: combat buffstun {id}: own buff seen {(got == null ? "none" : $"mode {got.Mode} key {got.Key:x} effect {got.State?.Id} level {got.State?.Level}")}, stun entry {live.OwnBuffStun()?.ToString() ?? "none"}");
                var asked = new List<string>(); var shown = new List<string>();
                void Watch()
                {
                    if (live.OwnStatePlayed is { } pl && (asked.Count == 0 || asked[^1] != pl)) asked.Add(pl);
                    string cur = live.OwnPlayer.CurrentAnim;
                    if (shown.Count == 0 || shown[^1] != cur) shown.Add(cur);
                }
                ulong f0 = Engine.GetProcessFrames();
                var at = live.OwnPlayer.GlobalPosition;
                hud.DriveTowardScripted(at + new Vector3(600, 0, 0), false);   // the stun holds the body against a held move
                bool shotTaken = false;
                await until(() =>
                {
                    Watch();
                    if (!shotTaken && Engine.GetProcessFrames() - f0 >= (ulong)(ms * 60 / 2000)) { Shot($"buffstun-{id}.png"); shotTaken = true; }
                    return Engine.GetProcessFrames() - f0 >= (ulong)(ms * 60 / 1000);
                }, (int)(ms * 60 / 1000) + 60);
                bool held = live.Me.State == 0x12;
                hud.DriveEnd();
                var shift = live.OwnPlayer.GlobalPosition - at; shift.Y = 0;
                hud.SubmitChatLine("/debug packet " + live.OwnBuffBytes(1, key, 0, 0, 0));
                ulong r0 = Engine.GetProcessFrames(), latchClearAt = 0, leftAt = 0;
                await until(() =>
                {
                    Watch();
                    ulong f = Engine.GetProcessFrames() - r0;
                    if (latchClearAt == 0 && !(live.OwnBuffList?.IsStunned ?? false)) latchClearAt = f;
                    if (live.Me.State != 0x12) leftAt = f;
                    return live.Me.State != 0x12;
                }, 60 * 8);
                GD.Print($"live: combat buffstun {id}: stun end: list let go at frame {latchClearAt}, StateStun left at frame {leftAt} " +
                    $"({(long)leftAt - (long)latchClearAt} frame(s) later)");
                GD.Print($"live: combat buffstun {id} level {lv}: sent {sent}, entered {entered}, held {held}, moved {shift.Length():0.##}, state now {live.Me.State}, asked [{string.Join(", ", asked)}], body [{string.Join(", ", shown)}]");
                bool lies = asked.Count > 0 && asked[0].StartsWith("Down_", StringComparison.Ordinal);
                if (lies)
                    Check($"a stun effect {id} holds the own pc in StateStun, lying and standing up as the client",
                        entered && held && shift.Length() < 0.05f && live.Me.State != 0x12 && asked.Count >= 2
                        && asked.All(n => shown.Contains(n.ToLowerInvariant())) && asked[^1].StartsWith("Stnd_Up_", StringComparison.Ordinal));
                else      // a plain stun (Stun_A) leaves in the state frame after the list lets go of it
                    Check($"a stun effect {id} holds the own pc in StateStun and leaves it the frame after its list lets go",
                        entered && held && shift.Length() < 0.05f && live.Me.State != 0x12 && leftAt == latchClearAt + 1);
                Check($"the stun buff's StateStun plays the Stun face once ({live.OwnStateFaces - faces0} play(s), last {live.LastOwnStateFace}, played {live.LastOwnStateFacePlayed})",
                    live.OwnStateFaces == faces0 + 1 && live.LastOwnStateFace == Ms2.Net.Replay.StunState.Face);
                await frames(30);
                continue;
            }
            // facerest:<ride id>:<stun effect id>:<level>:<ms>: the own face's forced rests (StateIdle::vfunc_4's FUN_14166f8f0(0, 1),
            // stateidle.cpp:190). Rides the row as rideraw does, drives and stops: the mount's stop rests nothing (the rider
            // stays in StateRide); the ride off on the ground enters StateIdle and rests once. Then a jump and a raw stun buff
            // in the air: StateStun plays "Stun", the body's land and idle inside it rest nothing, and the stun's own exit
            // into StateIdle rests once.
            if (step.StartsWith("facerest:"))
            {
                var c = step[9..].Split(':');
                int rideId = int.Parse(c[0]); uint id = uint.Parse(c[1]); ushort lv = ushort.Parse(c[2]); uint ms = uint.Parse(c[3]);
                var pc = live.OwnPlayer;
                if (hud.ClearShotScripted()) GD.Print("live: combat level-up guide closed for the shots");
                hud.SubmitChatLine("/debug packet " + live.OwnRideBytes(true, rideId, 0x7e000100 + (rideId & 0xff)));
                await until(() => live.OwnRidee?.Id == rideId, 60 * 8);
                await frames(60);
                bool riding = live.OwnRidee?.Id == rideId;
                int r0 = pc.FaceRests;
                var at = pc.GlobalPosition;
                hud.DriveTowardScripted(at + new Vector3(400, 0, 0), false);
                await frames(60);
                var moved = pc.GlobalPosition - at; moved.Y = 0;
                hud.DriveEnd();
                await frames(90);
                var still = pc.GlobalPosition;
                await frames(10);
                var drift = pc.GlobalPosition - still; drift.Y = 0;
                Shot("facerest-ride-stopped.png");
                int stopRests = pc.FaceRests - r0;
                GD.Print($"live: combat {step}: riding {riding}, moved {moved.Length():0.##}, drift after the stop {drift.Length():0.###}, rests {stopRests}, face {pc.FaceEmotion?.Current}");
                Check($"facerest: the mount's run and stop rest the rider's face 0 times (rests {stopRests}, moved {moved.Length():0.##})",
                    riding && moved.Length() > 0.5f && drift.Length() < 0.01f && stopRests == 0);
                int r1 = pc.FaceRests;
                hud.SubmitChatLine("/debug packet " + live.OwnRideBytes(false, rideId, 0));
                await until(() => live.OwnRidee == null, 60 * 8);
                await frames(30);
                Check($"facerest: the ride off on the ground rests the face once (rests {pc.FaceRests - r1}, face {pc.FaceEmotion?.Current})",
                    live.OwnRidee == null && pc.FaceRests - r1 == 1);
                Shot("facerest-ride-off.png");
                await frames(30);

                const int key = 0x7e000002;
                int before = live.BuffStunsEntered;
                int r2 = pc.FaceRests;
                static void KeyEv(Key k, bool down) => Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = down });
                KeyEv(Key.C, true); await frames(2); KeyEv(Key.C, false);   // the jump first: the chat line below takes the keys
                hud.SubmitChatLine("/debug packet " + live.OwnBuffBytes(0, key, id, lv, ms + 10000));
                var bodyAtEntry = Player.MoveState.Idle;
                await until(() => { if (live.BuffStunsEntered > before) return true; bodyAtEntry = pc.State; return false; }, 60 * 5);
                bool entered = live.BuffStunsEntered > before;
                bool inAir = bodyAtEntry is Player.MoveState.Jump or Player.MoveState.Fall;
                int restsAtEntry = pc.FaceRests - r2;   // with the body in the air, nothing before the entry rests either
                int rEntry = pc.FaceRests;
                var bodies = new List<string>();
                var faces = new List<string>();   // the stun sequences' emo_ text keys play their faces (PCBase::TextKeyEvent)
                string lastFace = null;
                bool stunFaceKept = true;
                ulong f0 = Engine.GetProcessFrames();
                bool shotTaken = false;
                await until(() =>
                {
                    string b = pc.State.ToString();
                    if (bodies.Count == 0 || bodies[^1] != b) bodies.Add(b);
                    string f = pc.FaceEmotion?.Current;
                    if (f != lastFace) { faces.Add($"{f}@{Engine.GetProcessFrames() - f0}"); lastFace = f; }
                    if (f == pc.FaceEmotion?.Rest) stunFaceKept = false;
                    if (!shotTaken && Engine.GetProcessFrames() - f0 >= (ulong)(ms * 60 / 2000)) { Shot("facerest-stun-mid.png"); shotTaken = true; }
                    return Engine.GetProcessFrames() - f0 >= (ulong)(ms * 60 / 1000);
                }, (int)(ms * 60 / 1000) + 60);
                int stunRests = pc.FaceRests - rEntry;
                bool held = live.Me.State == 0x12;
                hud.SubmitChatLine("/debug packet " + live.OwnBuffBytes(1, key, 0, 0, 0));
                await until(() => live.Me.State != 0x12, 60 * 8);
                await frames(10);
                int exitRests = pc.FaceRests - rEntry - stunRests;
                Shot("facerest-stun-left.png");
                GD.Print($"live: combat {step}: stun entered {entered} with the body in {bodyAtEntry}, held {held}, body [{string.Join(", ", bodies)}], rests at the entry {restsAtEntry}, during {stunRests}, at the exit {exitRests}, face kept {stunFaceKept} [{string.Join(", ", faces)}], now {pc.FaceEmotion?.Current}, state {live.Me.State}");
                Check($"facerest: the face does not rest during the stun ({string.Join(", ", faces)}), through the body's {(bodies.Contains(nameof(Player.MoveState.Land)) ? "land and " : "")}idle inside it (rests {stunRests}, body [{string.Join(", ", bodies)}])",
                    entered && held && stunRests == 0 && stunFaceKept && (!inAir || restsAtEntry == 0));
                Check($"facerest: the stun's own exit rests the face once (rests {exitRests}, face {pc.FaceEmotion?.Current})",
                    live.Me.State != 0x12 && exitRests == 1 && pc.FaceEmotion?.Current == pc.FaceEmotion?.Rest);
                continue;
            }
            if (step.StartsWith("awaken:"))      // awaken:<job code name>: the GM job change (Job mode 2), the effect on the PC and UIChangeJobEffect
            {
                int effects0 = live.JobChangeEffects;
                ulong sentAt = Time.GetTicksMsec();
                GD.Print($"live: combat {step}: {(hud.SubmitChatLine("/player job " + step[7..] + " awakening") ? "sent" : "no chat window")}");
                // the server sends the Job answer after its own quest and achievement packets, about 8 s after the command in the
                // runs seen, and the frames that handle them all (quest list, achievements, the effect) took about 8 s more; this
                // wait is wall-clock time, so the 10 s it had ran out before the window came up (it showed and hid later)
                await until(() => hud.ChangeJobEffectUp, 60 * 45);
                bool up = hud.ChangeJobEffectUp;
                GD.Print($"live: combat {step}: window up {up} {Time.GetTicksMsec() - sentAt} ms after the command");
                await frames(60); Shot("jobchange-effect.png");
                await until(() => !hud.ChangeJobEffectUp, 60 * 20);
                GD.Print($"live: combat {step}: pc effects {live.JobChangeEffects - effects0}, window up {up}, hidden {!hud.ChangeJobEffectUp}");
                Check("the job change plays the changeJobs effect on the own pc", live.JobChangeEffects > effects0);
                Check("the job change shows UIChangeJobEffect and it hides at its end", up && !hud.ChangeJobEffectUp);
                continue;
            }
            // bufftrace:<effect id>: from here to the run's end, every own buff packet (add, remove, modify) of that effect id, or of
            // a key an add of it used, is printed with the own list's entry after it; buffkept:<effect id> prints that entry now
            // (whether a kept own effect survives a job change: the client drops an own buff only on a remove, an own
            // FieldAddUser, or the list's teardown, AdditionalBuffs.cs)
            if (step.StartsWith("bufftrace:") || step.StartsWith("buffkept:"))
            {
                uint id = uint.Parse(step[(step.IndexOf(':') + 1)..]);
                string Kept() => live.OwnBuffList?.Buffs.FirstOrDefault(b => b.Id == id) is { } k
                    ? $"kept key {k.Key} caster {k.CasterId} level {k.Level} enabled {k.Enabled} valid {k.IsValid} ends in {(long)k.EndTick - live.OwnBuffList.ServerTick()} ms"
                    : "not kept";
                if (step.StartsWith("bufftrace:"))
                {
                    var keys = new System.Collections.Generic.HashSet<int>();
                    live.BuffReceived += b =>
                    {
                        if (b == null) { GD.Print($"live: combat bufftrace {id}: own list replaced"); return; }
                        if (b.State is { } st && st.Id == id) keys.Add(b.Key);
                        else if (!keys.Contains(b.Key)) return;
                        string mode = b.Mode == Ms2.Net.Packets.BuffPacket.Add ? "add" : b.Mode == Ms2.Net.Packets.BuffPacket.Remove ? "remove" : "modify";
                        Callable.From(() => GD.Print($"live: combat bufftrace {id}: {mode} key {b.Key} owner {b.OwnerObjectId} caster {b.CasterObjectId} flags {b.Flags} " +
                            (b.State is { } s ? $"level {s.Level} enabled {s.Enabled} ticks {s.StartTick}-{s.EndTick}" : "no state") + $"; then {Kept()}")).CallDeferred();
                    };
                }
                GD.Print($"live: combat {step}: {Kept()}");
                continue;
            }
            if (step.StartsWith("idle:"))      // idle:<ms>: WorldTimeSync's SetIdleInterval with a short interval (the Maple2 fork sends none)
            {
                live.IdleTimer.SetIdleInterval(int.Parse(step[5..]));
                GD.Print($"live: combat {step}: idle interval {live.IdleTimer.IntervalMs} ms, deadline {live.IdleTimer.DeadlineTick}, idle {live.IdleTimer.Idle}");
                continue;
            }
            // fadeaway:<skill id>:<walk frames>:<air frames>[:<cast offset>]: walk left, jump (C) still holding left, let go of
            // left in the air, then tap right and cast. Offset 0 casts from the right key's own press (the scene's key
            // dispatch, before the frame's physics step: the same frame), -1 one frame before the press, 1 one frame after.
            // With MS2_LIVE_SYNC_TRACE=1 the sync records sent are logged.
            if (step.StartsWith("fadeaway:"))
            {
                var fp = step[9..].Split(':');
                uint sid = uint.Parse(fp[0]);
                int walk = int.Parse(fp[1]), air = int.Parse(fp[2]), off = fp.Length > 3 ? int.Parse(fp[3]) : 0;
                static void KeyEv(Key k, bool down) => Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = down });
                ulong castFrame = 0, rightFrame = 0;
                bool cast = false;
                void Cast() { castFrame = Engine.GetProcessFrames(); cast = hud.CastSkillScripted(sid); }
                GD.Print($"live: combat {step}: start at {FieldPortals.ToMs2(live.OwnPlayer.GlobalPosition)}");
                KeyEv(Key.Left, true); await frames(walk);
                KeyEv(Key.C, true); await frames(2); KeyEv(Key.C, false);
                await frames(air); KeyEv(Key.Left, false); await frames(2);
                if (off < 0) { Cast(); await frames(1); }
                Ui.HudScene.ScriptedInput = e =>
                {
                    if (e is not InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.Right }) return;
                    rightFrame = Engine.GetProcessFrames();
                    Ui.HudScene.ScriptedInput = null;
                    if (off == 0) Cast();
                };
                KeyEv(Key.Right, true); await frames(1);
                Ui.HudScene.ScriptedInput = null;
                if (off > 0) Cast();
                var at = FieldPortals.ToMs2(live.OwnPlayer.GlobalPosition);
                await frames(1); KeyEv(Key.Right, false);   // a tap, as the retail capture: the skill's records and the idle after it read 9
                Shot($"fadeaway{off}_0.png");
                await frames(6); Shot($"fadeaway{off}_1.png");
                await frames(60);
                var end = FieldPortals.ToMs2(live.OwnPlayer.GlobalPosition);
                GD.Print($"live: combat {step}: {(cast ? "cast" : "refused")} at frame {castFrame}, right pressed at frame {rightFrame}, cast at {at}, end {end}");
                continue;
            }
            // state:<body entry>: the body's state as the server's user state packet sets it (Dash, Hit: no key starts the dash)
            if (step.StartsWith("state:"))
            {
                live.player.EnterServerState(System.Enum.Parse<Ms2.Ui.BodyEntry>(step[6..]));
                GD.Print($"live: combat {step}: at {FieldPortals.ToMs2(live.player.GlobalPosition)}, {live.player.State}");
                continue;
            }
            // ladder:<ms>: put (/coord) in front of the nearest usable ladder and driven at it that long
            if (step.StartsWith("ladder:"))
            {
                Movement.Climbables.Climb near = null;
                foreach (var c in live.player.Climbs.All)
                    if (!c.IsRope && c.Usable && (near == null || c.Base.DistanceSquaredTo(live.player.GlobalPosition) < near.Base.DistanceSquaredTo(live.player.GlobalPosition))) near = c;
                if (near == null) { GD.Print($"live: combat {step}: none on this field"); continue; }
                var front = Movement.Climbables.Direction(near.YawDeg);
                bool put = await live.PlaceAt(near.Base + front * 60f + new Vector3(0, 30, 0), hud, until);
                await live.Settle(until);
                GD.Print($"live: combat {step}: {near.Name} at {FieldPortals.ToMs2(near.Base)}, placed {put}");
                step = System.FormattableString.Invariant($"axis:{-front.X:0.###}:{front.Z:0.###}:{step[7..]}");
            }
            // axis:<x>:<y>:<ms>[:<jump ms>]: drive along a direction of the map's axes whatever way the camera looks
            if (step.StartsWith("axis:"))
            {
                var gp = step[5..].Split(':');
                float gx = float.Parse(gp[0], System.Globalization.CultureInfo.InvariantCulture), gz = -float.Parse(gp[1], System.Globalization.CultureInfo.InvariantCulture);
                float sin = Mathf.Sin(live.player.CameraYaw), cos = Mathf.Cos(live.player.CameraYaw);
                GD.Print($"live: combat {step}: from {FieldPortals.ToMs2(live.player.GlobalPosition)}, {live.player.State}");
                step = System.FormattableString.Invariant($"drive:{gx * cos - gz * sin:0.###}:{-gx * sin - gz * cos:0.###}:{string.Join(':', gp[2..])}");
            }
            if (step.StartsWith("drive:"))      // drive:<x>:<y>:<ms>[:<jump ms>]: the move input held that long (wall clock), the jump pressed each <jump ms>; the next step follows at once, so a list of them is one route without stops (0:0 stands)
            {
                var dp = step[6..].Split(':');
                var input = new Vector2(float.Parse(dp[0], System.Globalization.CultureInfo.InvariantCulture), float.Parse(dp[1], System.Globalization.CultureInfo.InvariantCulture));
                int driveMs = int.Parse(dp[2]), jumpMs = dp.Length > 3 ? int.Parse(dp[3]) : 0;
                if (GodotObject.IsInstanceValid(live.player)) GD.Print($"live: combat {step}: from {FieldPortals.ToMs2(live.player.GlobalPosition)}, state 0x{live.OwnCurStateIdNow:x}");
                var held = System.Diagnostics.Stopwatch.StartNew();
                while (held.ElapsedMilliseconds < driveMs && GodotObject.IsInstanceValid(live.player))
                {
                    hud.DriveScripted(input, false);
                    if (jumpMs > 0) live.player.JumpHeld = held.ElapsedMilliseconds % jumpMs < 100;
                    await frames(1);
                }
                if (GodotObject.IsInstanceValid(live.player)) live.player.JumpHeld = false;
                if (input == Vector2.Zero) hud.DriveEnd();
                continue;
            }
            if (step.StartsWith("holdkey:"))      // holdkey:<Left|Right|Up|Down|C>:<frames>: the key held down for N frames, as the player's
            {
                var kp = step[8..].Split(':');
                var key = System.Enum.Parse<Key>(kp[0]);
                Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
                await frames(int.Parse(kp[1]));
                Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
                await frames(2);
                continue;
            }
            // holdskill:<skill id>:<frames>[:pc]: (with pc: first up to 3 min until another player is in the field) the skill put on a quick slot (the skill book drag when no key gives it), past its
            // cooldown, then its key held down for N frames as the player's (the input event, so the key poll reads it held) and let
            // go; each own cast the state starts (a new cast id) is logged with its frame, skill and the casts sent, shots every 20
            // frames while held and after; the summary counts the casts while held and after the key went up
            if (step.StartsWith("holdskill:"))
            {
                var hp = step[10..].Split(':');
                uint sid = uint.Parse(hp[0]); int hold = int.Parse(hp[1]);
                int dik = hud.SkillKeyScripted(sid);
                if (dik == 0)
                {
                    hud.SkillBookOpenScripted();
                    await until(() => hud.SkillBookTreeShown, 60 * 10); await frames(30);
                    for (int s = 0; s < 8 && dik == 0; s++)
                    {
                        hud.SkillBookDragScripted(sid, s);
                        await until(() => hud.QuickSlotOfSkill(sid) == s, 60 * 5); await frames(10);
                        dik = hud.SkillKeyScripted(sid);
                    }
                    for (int e = 0; e < 3 && hud.SkillBookShown; e++) { hud.EscScripted(); await frames(60); }
                }
                if (hp.Length > 2 && hp[2] == "pc")
                {
                    await until(() => live.FieldPcs.Any(), 60 * 180);
                    GD.Print($"live: combat {step}: {live.FieldPcs.Count()} other players in the field");
                    await frames(180);
                }
                var gk = dik == 0 ? null : hud.GodotKeyScripted(dik);
                GD.Print($"live: combat {step}: skill {sid} on key 0x{dik:x} ({gk?.ToString() ?? "none"})");
                if (gk is not { } hk) { Check($"{step}: a key gives skill {sid}", false); continue; }
                await frames(60);
                int c0 = live.CastsSent, during = 0, after = 0, frame = 0;
                long lastCast = hud.OwnCastIdScripted.Cast;
                var seq = new List<string>();
                string lastChain = null; int chainLines = 0;
                void Watch(bool held)
                {
                    string ch = hud.OwnChainScripted;
                    if (ch != lastChain && chainLines++ < 400) { lastChain = ch; GD.Print($"live: combat {step}: frame {frame} chain {ch} body {live.OwnPlayer.CurrentAnim}"); }
                    var (cid, csk) = hud.OwnCastIdScripted;
                    if (cid == 0 || cid == lastCast) return;
                    lastCast = cid;
                    if (held) during++; else after++;
                    seq.Add($"{csk}@{frame}{(held ? "" : "u")}");
                    GD.Print($"live: combat {step}: cast {csk} id {cid} at frame {frame} {(held ? "held" : "after release")}, sent {live.CastsSent - c0}, sp {Ms2Godot.Ui.StubHudData.Instance.SpCurrent}");
                }
                Input.ParseInputEvent(new InputEventKey { Keycode = hk, PhysicalKeycode = hk, Pressed = true });
                for (; frame < hold; frame++)
                {
                    await frames(1);
                    Watch(true);
                    if (frame % 20 == 0) Shot($"hold{sid}_{frame:D4}.png");
                }
                int sentHeld = live.CastsSent - c0;
                Input.ParseInputEvent(new InputEventKey { Keycode = hk, PhysicalKeycode = hk, Pressed = false });
                for (int f = 0; f < 150; f++, frame++)
                {
                    await frames(1);
                    Watch(false);
                    if (f % 20 == 0) Shot($"hold{sid}_{frame:D4}u.png");
                }
                GD.Print($"live: combat {step}: held {hold} frames: {during} casts while held (sent {sentHeld}), {after} after release " +
                    $"(sent {live.CastsSent - c0 - sentHeld}), failures {live.SkillUseFailures}, casts {string.Join(' ', seq)}");
                continue;
            }
            // watchcasts:<frames>: the other actors' SkillUse packets and the casts their PCs play, counted for N frames and logged
            // as they come (actor, skill, frame), with shots every 20 frames; for a second client that watches the first one's chain
            if (step.StartsWith("watchcasts:"))
            {
                int n = int.Parse(step[11..]), frame = 0, packets = 0;
                var seen = new List<string>();
                var plays0 = new Dictionary<int, int>();
                live.OtherSkillUseSeen = u =>
                {
                    packets++;
                    var pc = live.remote?.PcOf(u.ActorId);
                    if (pc != null && !plays0.ContainsKey(u.ActorId)) plays0[u.ActorId] = pc.SkillPlays;
                    seen.Add($"{u.SkillId}@{frame}");
                    GD.Print($"live: combat {step}: actor {u.ActorId} skill {u.SkillId} motion {u.Motion} at frame {frame}");
                };
                for (; frame < n; frame++)
                {
                    await frames(1);
                    if (frame % 20 == 0) Shot($"watch_{frame:D4}.png");
                }
                live.OtherSkillUseSeen = null;
                int played = 0;
                foreach (var (id, p0) in plays0) played += (live.remote?.PcOf(id)?.SkillPlays ?? p0) - p0;
                GD.Print($"live: combat {step}: {packets} SkillUse packets of others, {played} casts played by their PCs (from the first packet on), " +
                    $"skills {string.Join(' ', seen)}");
                continue;
            }
            if (step.StartsWith("notice:"))      // notice:<StringCode>:<flags>[:raw]: the GM /notice, or the whole packet through /debug packet
            {
                var np = step[7..].Split(':');
                int code = int.Parse(np[0]);
                ushort nflags = (ushort)int.Parse(np[1]);
                bool raw = np.Length > 2 && np[2] == "raw";
                var nc = hud.Notices;
                if (nc == null) { Check($"{step}: the notice routing is set up", false); continue; }
                // the server enum is the GMS2 client's table; the fork sends the KMS id of the same key
                string nkey = Ms2.Formats.Text.Gms2CommonStringIds.Key(code);
                int clientId = live.GameProfile.IsGms2 ? code : Enumerable.Range(0, 5000).FirstOrDefault(i => Ms2.Formats.Text.CommonStringIds.Key(i) == nkey);
                string want = nc.Tables.ReservedWords.ReplaceObjectWords(Ms2.Formats.Text.ArgumentFormat.Format(nc.Tables.Common(nkey ?? ""), Array.Empty<string>()));
                var route = new List<string>();
                var (sm, cl, mb, tl) = (nc.ShowMessage, nc.ChatLine, nc.MessageBox, nc.TopLayerNotify);
                nc.ShowMessage = (t, type, o) => { route.Add($"text {type} {(t == want ? "ok" : "other: " + t)}"); sm?.Invoke(t, type, o); };
                nc.ChatLine = (t, k) =>
                {
                    // the GM command's console reply comes as its own notice line; not part of the route
                    if (!t.StartsWith("Sent StringCode", StringComparison.Ordinal)) route.Add($"chat 0x{k:x} {(t == want || t.EndsWith(want) ? "ok" : "other: " + t)}");
                    cl?.Invoke(t, k);
                };
                nc.MessageBox = (t, tag) => { route.Add($"box '{tag}' {(t == want ? "ok" : "other: " + t)}"); mb?.Invoke(t, tag); };
                nc.TopLayerNotify = (t, v) => { route.Add($"top {(t == want ? "ok" : "other: " + t)}"); tl?.Invoke(t, v); };
                Ms2.Net.Packets.NoticeMessage got = null;
                Action<Ms2.Net.Packets.NoticeMessage> onN = n => { if (n.Text.Formatted && n.Text.Id == clientId) got ??= n; };
                live.Notice += onN;
                bool sentOk = hud.SubmitChatLine(raw ? "/debug packet " + live.NoticeBytes(nflags, clientId, (nflags & 0x10) != 0 ? 3000 : 5000)
                                                     : $"/notice {code} -f {nflags}");
                await until(() => got != null, 60 * 5);
                bool topUp = false;
                if ((nflags & 0x200) != 0) { await until(() => hud.TopLayerUp, 60 * 3); topUp = hud.TopLayerUp; }
                await frames(20);
                Shot($"notice-{code}-{nflags:x}{(raw ? "-raw" : "")}.png");
                live.Notice -= onN;
                (nc.ShowMessage, nc.ChatLine, nc.MessageBox, nc.TopLayerNotify) = (sm, cl, mb, tl);
                GD.Print($"live: combat {step}: sent {sentOk}, key {nkey}, client id {clientId}, packet {(got == null ? "none" : $"flags 0x{got.Flags:x} id {got.Text.Id} arg {got.Arg} top {got.TopLayerArg}")}, route [{string.Join(", ", route)}], text \"{want}\"");
                string[] expect = nflags switch
                {
                    1 => new[] { "chat 0x14 ok" },
                    4 => new[] { "text 6 ok" },
                    5 => new[] { "text 6 ok", "chat 0x14 ok" },
                    0x10 => new[] { "text 9 ok" },
                    0x40 => new[] { "box '' ok" },
                    0x200 => new[] { "top ok", "chat 0x1d ok" },
                    0x400 => new[] { "text 2 ok", "chat 0x14 ok" },
                    _ => null,
                };
                if (expect == null) { GD.Print($"live: combat {step}: no expected route for these flags"); continue; }
                Check($"notice {code} ({nkey}) flags 0x{nflags:x}{(raw ? " (raw)" : "")} shows its text where the flags say",
                    got != null && want.Length > 0 && route.SequenceEqual(expect));
                if ((nflags & 0x200) != 0)
                {
                    await until(() => !hud.TopLayerUp, 60 * 20);
                    Check($"the top layer announce loads for notice {code} and unloads at its onHideMessage", topUp && !hud.TopLayerUp);
                }
                if ((nflags & 0x40) != 0) { Ms2.Ui.Hud.MessageBoxQueue.Next(); await frames(10); }
                continue;
            }
            if (step.StartsWith("killcount:"))      // killcount:<mobs>[:<npc id>[:noai]]: that many mobs (MS2_LIVE_COMBAT_MOB without an id; noai: spawned without their AI, so they stand and never hit back) spawned beside the player, the first one's level checked against the own (calcKillCount counts a mob of level 50 or more, or one at most 5 levels off; the step never changes the character's level: pick a mob within the gap or use a new character), then each faced and attacked in turn; checks: the kill counter shows a count of 3 or more with the movie up, then hides once 5 s pass with no kill
            {
                var a = step.Split(':');
                int count = int.Parse(a[1]), mob = a.Length > 2 ? int.Parse(a[2]) : int.Parse(Env(Hook.LIVE_COMBAT_MOB, "0"));
                var kc = live.KillCount;
                Check("the HUD has the kill counter", kc != null);
                if (kc == null) continue;
                Shot("killcount_before.png");
                var mine = new System.Collections.Generic.List<FieldNpcs.Placed>();
                void Mine(FieldNpcs.Placed n) => mine.Add(n);
                live.NpcAdded += Mine;
                string spawn = "/npc " + mob + (a.Length > 3 && a[3] == "noai" ? " --no-ai" : "");
                for (int i = 0; i < count; i++) { hud.SubmitChatLine(spawn); await frames(15); }
                await until(() => mine.Count >= count, 60 * 10); await frames(60);
                live.NpcAdded -= Mine;
                Check($"the mobs are in the field ({mine.Count} of {count})", mine.Count >= count);
                int mobLevel = mine.Count > 0 ? live.remote?.NpcLevel(mine[0].ObjectId) ?? 0 : 0, own = live.Me.User?.Level ?? 0;
                GD.Print($"live: combat {step}: mob level {mobLevel}, own level {own}");
                // calcKillCount: a mob under 50 more than 5 levels from the own level never adds to the combo. The step leaves the
                // level alone: the server's level command also fires the level and level_up conditions, which a restore
                // does not undo on a shared character
                bool counts = mobLevel > 0 && own > 0 && Ms2.Ui.Hud.KillCount.Calc(own, mobLevel, 0, 1) > 1;
                Check($"the mob counts at the own level (mob {mobLevel}, own {own}: level {Ms2.Ui.Hud.KillCount.AnyGapLevel}+ or at most {Ms2.Ui.Hud.KillCount.LevelGap} apart)", counts);
                if (!counts) continue;
                int deadBefore = kills, press = 0, maxShown = 0; bool shotShown = false;
                for (; press < 60 && mine.Any(Alive) && !live.Me.Dead; press++)
                {
                    // the most hurt mob first, then the nearest: the kills land close together, inside calcKillCount's
                    // 5 s window, also for a job that needs several hits per mob
                    var target = mine.Where(Alive).OrderBy(x => live.remote?.NpcHp(x.ObjectId)?.Hp ?? long.MaxValue)
                        .ThenBy(x => live.player.GlobalPosition.DistanceSquaredTo(x.Position)).First();
                    hud.FaceScripted(target.Position); await frames(8);
                    hud.AttackScripted(); await frames(30);
                    if (kc.Shown > maxShown) maxShown = kc.Shown;
                    if (kc.Shown >= kc.MinShow && !shotShown)
                    {
                        await frames(20); shotShown = true;
                        GD.Print($"live: combat {step}: the counter shows {kc.Shown} (combo {kc.Kill.Count}, grade {kc.Kill.CurrentGrade}, bonus {kc.Kill.CurrentBonusExpRate}) at {Time.GetTicksMsec()}");
                        Shot("killcount_shown.png");
                    }
                }
                await frames(30);
                if (kc.Shown > maxShown) maxShown = kc.Shown;
                GD.Print($"live: combat {step}: {kills - deadBefore} exp line(s), {press} press(es), combo {kc.Kill.Count}, shown {kc.Shown}, most shown {maxShown}");
                if (!shotShown && kc.Shown > 0) Shot("killcount_shown.png");
                Check($"the kill counter showed {maxShown} (at least {kc.MinShow})", maxShown >= kc.MinShow);
                Shot("killcount_end.png");
                await until(() => kc.Shown == 0, 60 * 10);
                GD.Print($"live: combat {step}: hidden {kc.Shown == 0}, {(kc.HiddenAt != 0 ? unchecked((int)(kc.HiddenAt - kc.Kill.LastKillTick)) : -1)} ms after the last kill (window {Ms2.Ui.Hud.KillCount.WindowMs} ms), checked at {Time.GetTicksMsec()}");
                await frames(90);
                Check($"the kill counter hid once the combo window passed (shown {kc.Shown})", kc.Shown == 0);
                Shot("killcount_hidden.png");
                continue;
            }
            if (step == "msgyes" || step.StartsWith("msgyes:"))      // msgyes[:<text>]: the shown message box (one whose text has <text>) answered with its first button by a click as a player does (a quest dispatch box's go, for one), through its callback if the click left it up; FAIL when no such box shows or it stays up; then 2 s
            {
                string want = step.Length > 7 ? step[7..] : null;
                bool Wanted(Ms2.Ui.Hud.MessageBoxData b) => b != null && (want == null || (b.Msg ?? "").Contains(want, StringComparison.Ordinal));
                await until(() => Wanted(hud.ShownBoxScripted()), 60 * 5);
                var shownBox = hud.ShownBoxScripted();
                Check($"{step}: a box{(want != null ? $" with \"{want}\"" : "")} is shown (\"{shownBox?.Msg}\")", Wanted(shownBox));
                if (!Wanted(shownBox)) continue;
                await frames(60);      // the box fades in; a click before it is drawn is lost
                bool same = ReferenceEquals(hud.ShownBoxScripted(), shownBox);
                Check($"{step}: the same box is shown after its fade (\"{hud.ShownBoxScripted()?.Msg}\")", same);
                if (!same) continue;
                Ms2Godot.Ui.MessageBoxLayer.Instance?.Click(0);
                await until(() => !ReferenceEquals(hud.ShownBoxScripted(), shownBox), 60 * 3);
                bool clicked = !ReferenceEquals(hud.ShownBoxScripted(), shownBox);
                if (!clicked) { GD.Print($"live: combat {step}: the click left the box up, answered through its callback"); hud.BagBoxAnswerScripted(shownBox, 0, shownBox.Extra ?? ""); await frames(30); }
                Check($"{step}: box \"{shownBox.Msg}\" answered with its first button ({(clicked ? "click" : "callback")})", !ReferenceEquals(hud.ShownBoxScripted(), shownBox));
                await frames(120);
                continue;
            }
            if (step.StartsWith("chat:"))      // chat:<line>: one line (no comma in it) submitted through the chat window as a player types it, then 2 s; a GM account's server commands take their bool options as bare names ("/kill all mob")
            {
                GD.Print($"live: combat {step}: {(hud.SubmitChatLine(step[5..]) ? "sent" : "no chat window")}");
                await frames(120);
                continue;
            }
            if (step.StartsWith("chatw:"))      // chatw:<frames>:<line>: the same, then that many frames (a cast timed against a moving platform)
            {
                int at = step.IndexOf(':', 6);
                GD.Print($"live: combat {step}: {(hud.SubmitChatLine(step[(at + 1)..]) ? "sent" : "no chat window")}");
                await frames(int.Parse(step[6..at]));
                continue;
            }
            if (step.StartsWith("plotmarks:"))      // plotmarks:<0|1>[:<name>]: waits up to 3 s for the own plot boundary marks to be up (1) or down (0), prints each group's marks and the pc's cell, checks it and shoots <name> (plotmarks)
            {
                var pm = step[10..].Split(':');
                bool want = pm[0] == "1";
                var marks = triggerFieldOf(live)?.PlotMarks?.Marks;
                await until(() => marks != null && (marks.GroupCount > 0) == want, 60 * 3);
                await frames(30);
                var pcCell = live.OwnPoint is { } pcAt ? Ms2.Ui.CubeCell.Of(pcAt) : default;
                GD.Print($"live: combat {step}: PLOTMARKS pc {live.OwnPoint} cell {pcCell} groups {marks?.GroupCount ?? -1}");
                if (marks != null)
                    foreach (int g in marks.Groups)
                        GD.Print($"live: combat {step}: PLOTMARKS group {g}: {string.Join("; ", marks.MarksOf(g))}");
                Check($"{step}: the own plot marks are {(want ? "up" : "down")} (groups {marks?.GroupCount ?? -1})", marks != null && (marks.GroupCount > 0) == want);
                Shot($"{(pm.Length > 1 ? pm[1] : "plotmarks")}.png");
                continue;
            }
            if (step.StartsWith("mesoburst:"))      // mesoburst:<mobs>:<npc id>: that many mobs spawned beside the player and killed together by one GM kill near (the server's death and drops), so their meso piles come in together; the pickup key is held and the step waits until no meso has come for 3 s (at most 30 s). Each pickup's sound prints as an audio voice line. The GM item command does not drop mesos (it gives them)
            {
                var mp = step[10..].Split(':');
                int mobs = int.Parse(mp[0]), mob = int.Parse(mp[1]), added = npcs, gains = 0;
                var piles = new System.Collections.Generic.List<Ms2.Net.Packets.FieldAddItem>();
                void Pile(Ms2.Net.Packets.FieldAddItem d, bool shown) { if (shown && d.IsMeso) piles.Add(d); }
                System.Action<long, int> gain = (d, k) => { if (d > 0) gains++; };
                for (int i = 0; i < mobs; i++) { hud.SubmitChatLine("/npc " + mob); await frames(6); }
                await until(() => npcs - added >= mobs, 60 * 10); await frames(10);
                // MS2_LIVE_MESOBURST_PRESSES: attack presses at the mobs first, for a server whose GM kill records no damage
                // dealer and so drops nothing (the upstream server)
                for (int i = 0, presses = int.Parse(Env(Hook.LIVE_MESOBURST_PRESSES, "0")); i < presses && lastNpc != null; i++)
                {
                    hud.FaceScripted(lastNpc.Position); await frames(4); hud.AttackScripted(); await frames(24);
                }
                live.DropAdded += Pile;
                live.MesoChanged += gain;
                live.PickupKeyHeld = true;
                hud.SubmitChatLine("/kill near --distance 600");
                int last = -1;
                for (int n = 0, quiet = 0; n < 60 * 30 && quiet < 180; n++, quiet = gains == last && piles.Count > 0 ? quiet + 1 : 0)
                {
                    last = gains;
                    await frames(1);
                }
                live.PickupKeyHeld = false;
                live.DropAdded -= Pile;
                live.MesoChanged -= gain;
                GD.Print($"live: combat {step}: {npcs - added} mob(s), {piles.Count} meso pile(s): {string.Join(" ", piles.Select(d => d.Amount))}");
                Check($"{step}: {gains} meso pickups of {piles.Count} piles", piles.Count > 1 && gains == piles.Count);
                Shot("mesoburst_picked.png");
                continue;
            }
            if (step == "gohome")      // the game menu's go home (RequestHome 3, -1), then the field entry
            {
                int entered = 0; void Entered(int map, long ms) => entered++;
                live.FieldEntered += Entered;
                live.SendHomeWarp();
                await until(() => entered > 0, 60 * 90); await frames(240);
                live.FieldEntered -= Entered;
                Check($"the field entry after go home (map {live.CurrentEntry?.MapId})", entered > 0);
                Shot("home.png");
                continue;
            }
            if (step is "menuhome" or "leavehome" or "leavefield")      // the game menu's home entry and its box, the leave home box, or the system menu's leave (its box counts down and moves by itself); then the field entry
            {
                int entered = 0; void Entered(int map, long ms) => entered++;
                live.FieldEntered += Entered;
                int from = live.CurrentEntry?.MapId ?? 0;
                if (step == "menuhome") Check($"{step}: the home entry is dispatched", hud.GameMenuEntryScripted(22));
                else if (step == "leavefield") Check($"{step}: the field has the leave entry", hud.LeaveFieldScripted());
                else hud.LeaveHomeScripted();
                Ms2.Ui.Hud.MessageBoxData box = null;
                for (int t = 0; t < 60 && (box = hud.ShownBoxScripted()) == null && entered == 0; t++) await frames(10);
                GD.Print($"live: combat {step}: box '{box?.Msg}'");
                if (box != null) { await frames(30); Shot($"{step}_box.png"); if (step != "leavefield") hud.MessageBoxClickScripted(0, null); }
                await until(() => entered > 0, 60 * 90); await frames(240);
                live.FieldEntered -= Entered;
                Check($"{step}: the field entry (map {from} -> {live.CurrentEntry?.MapId})", entered > 0);
                Shot($"{step}.png");
                continue;
            }
            if (step.StartsWith("oxcreate:"))      // oxcreate:<ticket id>:<fee>:<max>:<share>: the host ticket double clicked in the bag, the create form's create button and the yes of the rules box (HomeAction 10 subs 0 and 3)
            {
                var a = step[9..].Split(':');
                int ticket = int.Parse(a[0]);
                string slot = hud.BagSlotScripted(ticket, live.Items.TabOf(ticket));
                GD.Print($"live: combat {step}: ticket ({slot}) {(hud.BagUseScripted(slot) ? "double clicked" : "no slot")}");
                for (int t = 0; t < 40 && hud.QuizCreate == null; t++) await frames(10);
                var form = hud.QuizCreate;
                Check($"{step}: the create form is open", form != null);
                if (form == null) continue;
                var before = hud.ShownBoxScripted();      // a box still up from an earlier step is not the server's rules box
                form.OnCallback("OnCreate", new object[] { double.Parse(a[1]), double.Parse(a[2]), double.Parse(a[3]) });
                Ms2.Ui.Hud.MessageBoxData box = null;
                for (int t = 0; t < 60 && ((box = hud.ShownBoxScripted()) == null || box == before); t++) await frames(10);
                if (box == before) box = null;
                Shot("ox_create_box.png");
                Check($"{step}: the rules box ({box?.Msg})", box != null);
                if (box != null) hud.BagBoxAnswerScripted(box, 0, box.Extra ?? "");
                // the made event opens the quiz buttons, and a server that moves the host into the event field shows the welcome there
                for (int t = 0; t < 90 && hud.OxQuiz == null && hud.QuizWelcome == null; t++) await frames(10);
                Shot("ox_created.png");
                string made = hud.OxQuiz != null ? "quiz buttons" : hud.QuizWelcome != null ? $"welcome in map {live.CurrentEntry?.MapId}" : "nothing";
                Check($"{step}: the event was made ({made})", made != "nothing");
                continue;
            }
            if (step.StartsWith("oxbuttons:"))      // oxbuttons:open|closed: the quiz buttons' state (open after entering the own house with the event enabled, closed elsewhere)
            {
                bool want = step[10..] == "open";
                for (int t = 0; t < 40 && (hud.OxQuiz != null) != want; t++) await frames(10);
                GD.Print($"live: combat {step}: map {live.CurrentEntry?.MapId}, owner {(live.CubeMap.Owner == live.OwnAccountId ? "own" : "other")}, buttons {(hud.OxQuiz != null ? "open" : "closed")}");
                Check($"{step}: the quiz buttons ({(hud.OxQuiz != null ? "open" : "closed")})", (hud.OxQuiz != null) == want);
                Shot($"ox_buttons_{step[10..]}.png");
                continue;
            }
            if (step == "homedemolish")      // the home menu's demolish entry (OnHomeDemolish) and its yes: with feature 0xd4 the fitting doll sweep (FittingDoll 9 and 10, logged with MS2_LIVE_PACKETS=1) goes out before RequestCube 0x1f
            {
                bool opened = hud.OpenHomeDemolishScripted();
                await frames(30);
                var box = hud.ShownBoxScripted();
                Check($"{step}: the demolish box of the home menu (menu {(opened ? "open" : "closed")}, box {box?.Msg})", opened && box != null);
                Shot("demolish_box.png");
                if (box != null) hud.BagBoxAnswerScripted(box, 0, box.Extra ?? "");
                await frames(240);
                Shot("demolished.png");
                continue;
            }
            if (step == "buildmode" || step.StartsWith("buildmode:"))      // buildmode[:item id]: the home menu's build mode (RequestSetCraftMode 1 + the holder's first cube the space allows, or that item), the guide the server creates, a moved guide's cell, the build mode off and the guide removed
            {
                bool sent;
                if (step.Length > 10) sent = live.SendCraftModeStart(int.Parse(step[10..]));
                else sent = live.SendCraftModeEnter();
                await until(() => live.CubeCraft.InCubeMode && live.CubeCraft.Guide != null, 60 * 10); await frames(60);
                var guide = live.CubeCraft.Guide;
                Check($"{step}: the request went out", sent);
                Check($"{step}: the build mode (cube mode {live.CubeCraft.CubeMode}, craft {live.CubeCraft.Current?.Mode}, item {live.CubeCraft.Current?.Item?.ItemId ?? 0})", live.CubeCraft.InCubeMode);
                Check($"{step}: the guide exists (id {guide?.Id ?? 0}, at {guide?.Position}, item {guide?.ItemId ?? 0})", guide != null);
                if (guide != null)
                {
                    var from = live.CubeCraft.Current.Cell;
                    guide.Position += new System.Numerics.Vector3(Ms2.Ui.CubeCell.Size * 2, 0, 0);
                    await frames(10);
                    var to = live.CubeCraft.Current.Cell;
                    GD.Print($"live: combat {step}: guide moved, cell {from} -> {to}");
                    Check($"{step}: the cell follows the moved guide", to != from);
                }
                Shot("buildmode.png");
                live.SendCraftModeOff();
                await until(() => !live.CubeCraft.InCubeMode, 60 * 10); await frames(60);
                Check($"{step}: the build mode ended (guide {(live.CubeCraft.Guide == null ? "removed" : "still there")})", !live.CubeCraft.InCubeMode);
                continue;
            }
            if (step.StartsWith("guidehold:"))      // guidehold:<item>[:<seconds>]: the pc GM-placed on its own plot's middle cell, the build mode with that item held for the seconds (30) while another client watches the guide, then off
            {
                var a = step[10..].Split(':');
                int itemId = int.Parse(a[0]), secs = a.Length > 1 ? int.Parse(a[1]) : 30;
                var stand = live.OwnPlotStandPoint();
                Check($"{step}: an own plot on this field ({stand})", stand != null);
                if (stand is { } at)
                {
                    hud.SubmitChatLine($"/coord {at.X:0} {at.Y:0} {at.Z:0} -f");
                    await frames(180);
                }
                bool sent = live.SendCraftModeStart(itemId);
                await until(() => live.CubeCraft.InCubeMode && live.CubeCraft.Guide != null, 60 * 10); await frames(60);
                var guide = live.CubeCraft.Guide;
                GD.Print($"live: combat {step}: GUIDEHOLD pc {live.OwnPoint} guide {guide?.Position} id {guide?.Id ?? 0} item {guide?.ItemId ?? 0} sent {sent}");
                Check($"{step}: the build mode with the guide", live.CubeCraft.InCubeMode && guide != null);
                Shot("guidehold_builder.png");
                await frames(60 * secs);
                Shot("guidehold_builder_end.png");
                live.SendCraftModeOff();
                await until(() => !live.CubeCraft.InCubeMode, 60 * 10); await frames(30);
                continue;
            }
            if (step.StartsWith("guidewatch:"))      // guidewatch:<seconds>: waits for another player's construction guide, stands 450 west of it and then 450 south (the same GM points as the original client's shots), shoots each, then waits for the guide to go
            {
                int secs = int.Parse(step[11..]);
                await until(() => live.OtherConstructionGuide(out _, out _, out _, out _), 60 * secs);
                bool seen = live.OtherConstructionGuide(out var at, out int item, out bool model, out string seq);
                Check($"{step}: another player's guide shown", seen);
                if (!seen) continue;
                GD.Print($"live: combat {step}: GUIDEWATCH guide {at} item {item} item model {model} sequence {seq}");
                Check($"{step}: the guide model plays {Ms2.Ui.CubeCraftState.ConstructionGuide.IdleSequence}", seq == Ms2.Ui.CubeCraftState.ConstructionGuide.IdleSequence);
                Check($"{step}: the held item's model on the lift node", item != 0 && model);
                foreach (var (dx, dy, shot) in new[] { (-450f, 0f, "guidewatch_w.png"), (0f, -450f, "guidewatch_s.png") })
                {
                    hud.SubmitChatLine($"/coord {at.X + dx:0} {at.Y + dy:0} {at.Z + 50:0} -f");
                    await frames(60);
                    // an account without the GM command runs there along the field's navmesh route (started with --nav, which builds the mesh; else straight)
                    var to = new Vector3(at.X + dx, at.Z, -(at.Y + dy));
                    var me = FieldPortals.ToMs2(live.OwnPlayer.GlobalPosition);
                    var route = (triggerFieldOf(live)?.GetNodeOrNull<NavDebug>(NavDebugPath)?.Navigation)?.FindPath(me.X, me.Y, me.Z, at.X + dx, at.Y + dy, at.Z);
                    var corners = new List<Vector3>();
                    if (route != null) foreach (var (cx, cy, cz) in route) corners.Add(new Vector3((float)cx, (float)cz, -(float)cy));
                    corners.Add(to);
                    float dist = 0;
                    foreach (var corner in corners)
                    {
                        dist = hud.DriveTowardScripted(corner, false);
                        for (int n = 0; n < 60 * 25 && dist > 60; n++) { dist = hud.DriveTowardScripted(corner, false); await frames(1); }
                    }
                    hud.DriveEnd();
                    dist = (live.OwnPlayer.GlobalPosition - to).Length();
                    GD.Print($"live: combat {step}: {shot} route {(route == null ? "none" : route.Count + " corners")}");
                    GD.Print($"live: combat {step}: {shot} from {FieldPortals.ToMs2(live.OwnPlayer.GlobalPosition)} ({dist:F0} off)");
                    await frames(120);
                    Shot(shot);
                }
                await until(() => !live.OtherConstructionGuide(out _, out _, out _, out _), 60 * secs);
                await frames(60);
                Check($"{step}: the guide went with its owner's build mode", !live.OtherConstructionGuide(out _, out _, out _, out _));
                Shot("guidewatch_after.png");
                continue;
            }
            if (step == "palette" || step.StartsWith("palette:"))      // palette[:item id]: the build mode (as buildmode) opens the cube palette (FUN_140ef4330); the 1, 2 and F keys reach its hot keys (FUN_140eee630); the build mode off closes it
            {
                bool sent;
                if (step.Length > 8) sent = live.SendCraftModeStart(int.Parse(step[8..]));
                else sent = live.SendCraftModeEnter();
                await until(() => live.CubeCraft.InCubeMode && live.PaletteHotKey != null, 60 * 10); await frames(90);
                Check($"{step}: the build mode (sent {sent}, cube mode {live.CubeCraft.CubeMode}, craft {live.CubeCraft.Current?.Mode})", live.CubeCraft.InCubeMode);
                Check($"{step}: the palette opened (item {live.CubeCraft.Current?.Item?.ItemId ?? 0})", live.PaletteHotKey != null);
                Shot("palette_open.png");
                if (flow.GetTree().GetFirstNodeInGroup(FieldContents.Group) is FieldContents { Talk.Open: true } talkOn)
                {
                    GD.Print($"live: combat {step}: a talk is open (script {talkOn.Talk.ScriptId}), ended before the keys");
                    talkOn.Talk.End();
                    await until(() => !talkOn.Talk.Open, 60 * 5); await frames(30);
                }
                for (int b = 0; b < 3 && hud.ShownBoxScripted() is { } box; b++)
                {
                    GD.Print($"live: combat {step}: a message box is shown ({box.Msg}), Enter before the keys");
                    Input.ParseInputEvent(new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = true });
                    await frames(4);
                    Input.ParseInputEvent(new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = false });
                    await frames(30);
                }
                GD.Print($"live: combat {step}: held before the keys (item {live.CubeCraft.Current?.Item?.ItemId ?? 0})");
                Shot("palette_held.png");
                var hot = live.PaletteHotKey;
                var seen = new System.Collections.Generic.List<string>();
                if (hot != null) live.PaletteHotKey = dik => { bool used = hot(dik); seen.Add($"0x{dik:x2}:{used}"); return used; };
                foreach (var key in new[] { Key.Key1, Key.Key2, Key.F })
                {
                    Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
                    await frames(3);
                    Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
                    await frames(30);
                }
                GD.Print($"live: combat {step}: hot keys reached {string.Join(" ", seen)}; item {live.CubeCraft.Current?.Item?.ItemId ?? 0}");
                Check($"{step}: the 1, 2 and F keys reach the palette ({seen.Count} of 3)", seen.Count == 3);
                Shot("palette_keys.png");
                foreach (bool down in new[] { true, false })      // GitHub issue #144: Esc passes the panels the client marks always on
                {
                    Input.ParseInputEvent(new InputEventKey { Keycode = Key.Escape, PhysicalKeycode = Key.Escape, Pressed = down });
                    await frames(2);
                }
                await frames(60);
                GD.Print($"live: combat {step}: after Esc help:{hud.WindowOpenScripted("constructhelp")} palette:{live.PaletteHotKey != null} cube mode:{live.CubeCraft.InCubeMode}");
                Check($"{step}: Esc keeps the interior design rank and the architect score panels open", hud.WindowOpenScripted("housingpoint") && hud.WindowOpenScripted("homeinfo"));
                Shot("palette_esc.png");
                live.SendCraftModeOff();
                await until(() => !live.CubeCraft.InCubeMode && live.PaletteHotKey == null, 60 * 10); await frames(60);
                Check($"{step}: the build mode off closes the palette", live.PaletteHotKey == null);
                // GitHub issue #144: out of the build mode the palette no longer takes the Esc (it only left the build mode,
                // uiugccubepalettedialog.cpp:955-959), so this press runs the close-all; the panels marked always on stay
                foreach (bool down in new[] { true, false })
                {
                    Input.ParseInputEvent(new InputEventKey { Keycode = Key.Escape, PhysicalKeycode = Key.Escape, Pressed = down });
                    await frames(2);
                }
                await frames(60);
                GD.Print($"live: combat {step}: second Esc system menu:{hud.SystemMenuOpen}");
                Check($"{step}: the close-all Esc out of the build mode keeps the interior design rank and the architect score panels open", hud.WindowOpenScripted("housingpoint") && hud.WindowOpenScripted("homeinfo"));
                Shot("palette_esc2.png");
                if (hud.SystemMenuOpen)
                {
                    foreach (bool down in new[] { true, false })
                    {
                        Input.ParseInputEvent(new InputEventKey { Keycode = Key.Escape, PhysicalKeycode = Key.Escape, Pressed = down });
                        await frames(2);
                    }
                    await frames(30);
                }
                GD.Print($"live: combat {step} done");
                continue;
            }
            if (step.StartsWith("cubeplace:"))      // cubeplace:<item id>[:x:y:z]: the build mode with that cube, its place on the cell (else the one in front), the build mode off
            {
                var a = step[10..].Split(':');
                int itemId = int.Parse(a[0]);
                (int, int, int)? cell = a.Length == 4 ? (int.Parse(a[1]), int.Parse(a[2]), int.Parse(a[3])) : null;
                if (!await live.EnterBuildModeWithItem(step, itemId, hud, frames, until, Check)) continue;
                Check($"the build mode with item {itemId} (cube mode {live.CubeCraft.CubeMode}, item {live.CubeCraft.Current?.Item?.ItemId ?? 0}, uid {live.CubeCraft.Current?.Item?.InstanceId ?? 0})", live.CubeCraft.InCubeMode && live.CubeCraft.Current?.Item?.ItemId == itemId);
                int key = live.PlaceHeldCube(cell);
                GD.Print($"live: combat {step}: place sent on cell 0x{key:x}");
                await frames(180);
                Shot("placed.png");
                live.SendCraftModeOff();
                await frames(120);
                continue;
            }
            if (step.StartsWith("cubeedit:"))      // cubeedit:<item>:<other item>: the build mode with the item; on the first free cell in front of the pc: the place (ConfirmPlacement, RequestCube 10), the rotate (R, 0xe), the replace with the other item (0xf), a refused place of the same item with its notice, the remove (E, the confirm box, 0xc); then the item placed and turned again and left for cubepersist
            {
                var a = step[9..].Split(':');
                int itemA = int.Parse(a[0]), itemB = int.Parse(a[1]);
                var notices = new System.Collections.Generic.List<string>();
                var sink = live.SystemNoticeSink;
                live.SystemNoticeSink = t => { notices.Add(t); GD.Print($"live: combat {step}: notice '{t}'"); sink?.Invoke(t); };
                try
                {
                    if (!await live.EnterBuildModeWithItem(step, itemA, hud, frames, until, Check)) continue;
                    Check($"{step}: the build mode with item {itemA} (cube mode {live.CubeCraft.CubeMode}, item {live.CubeCraft.Current?.Item?.ItemId ?? 0})", live.CubeCraft.InCubeMode && live.CubeCraft.Current?.Item?.ItemId == itemA);
                    var cells = live.FieldCubeCells();
                    var guide = live.CubeCraft.Guide;
                    if (cells == null || guide == null || live.OwnPlayer == null) { Check($"{step}: a cube map and a guide", false); live.SendCraftModeOff(); await until(() => !live.CubeCraft.InCubeMode, 60 * 5); continue; }
                    var g = live.OwnPlayer.GlobalPosition;
                    var f = -live.OwnPlayer.GlobalTransform.Basis.Z;
                    var (cx, cy, cz) = Ms2.Ui.CubeCell.Of(new System.Numerics.Vector3(g.X, -g.Z, g.Y) + new System.Numerics.Vector3(f.X, -f.Z, 0) * Ms2.Ui.CubeCell.Size * 2 + new System.Numerics.Vector3(0, 0, 10));
                    while (cells.HasCubeAtKey(Ms2.Ui.CubeCell.Key(cx, cy, cz)) && cz < 30) cz++;
                    int key = Ms2.Ui.CubeCell.Key(cx, cy, cz);
                    // GuideCell takes the guide's point moved by (75, 75, -200), so this point lands on the cell
                    guide.Position = new System.Numerics.Vector3(cx * Ms2.Ui.CubeCell.Size, cy * Ms2.Ui.CubeCell.Size, cz * Ms2.Ui.CubeCell.Size + 210f);
                    await frames(10);
                    int aimed = Ms2.Ui.CubeCell.Key(live.CubeCraft.Current.Cell);
                    GD.Print($"live: combat {step}: cell ({cx},{cy},{cz}) key 0x{key:x}, the craft aims at 0x{aimed:x}, look {live.CubeCraft.Current.GuideAsset}, check {live.CubeCraft.Current.Check}");
                    Check($"{step}: the craft aims at the free cell 0x{key:x} (0x{aimed:x})", aimed == key);
                    Shot("cubeedit_aim.png");

                    if (!await live.ConfirmBuildItemBeforePlace(step, "place", itemA, hud, until, Check)) continue;
                    var stop = live.ConfirmPlacement();
                    await until(() => cells.TryCubeItemAtKey(key, out var it) && it?.ItemId == itemA, 60 * 5); await frames(30);
                    Check($"{step}: place: {stop}, cube {ItemAt(cells, key)} at 0x{key:x}", stop == Ms2.Ui.CubeCraftState.PlacementStop.Send && ItemAt(cells, key) == itemA);
                    Shot("cubeedit_placed.png");

                    cells.TryRotation(key, out float r0);
                    // the answer turns the drawn cube over 200 ms (CubeTurns): the field adds the turn as the answer lands (from the
                    // cube's z rotation now); a slow lane display can run the whole 200 ms in one or two frames, so the start is
                    // read in the change itself and the frames in between are only logged
                    var turnLayer = triggerFieldOf(live)?.PlacedCubes;
                    float turnFrom = float.NaN;
                    bool turnStarted = false;
                    void OnTurn(Ms2.Ui.CubeChange c)
                    {
                        if (c.Kind == Ms2.Ui.CubeChangeKind.Rotated && c.Key == key && turnLayer != null) turnStarted = turnLayer.TurningScripted(key, out turnFrom);
                    }
                    cells.Changed += OnTurn;
                    var rs = live.CubeRotate();
                    var turnSeen = new List<float>();
                    await until(() =>
                    {
                        if (turnLayer?.TurningScripted(key, out float d) == true) { turnSeen.Add(d); if (turnSeen.Count == 2) Shot("cubeedit_midturn.png"); }
                        return cells.TryRotation(key, out float r) && r != r0 && turnLayer?.TurningScripted(key, out _) != true;
                    }, 60 * 5);
                    cells.Changed -= OnTurn;
                    cells.TryRotation(key, out float r1);
                    GD.Print($"live: combat {step}: the turn from {turnFrom:0.#} to {r1}, drawn over {turnSeen.Count} frame(s): {string.Join(" ", turnSeen.ConvertAll(d => d.ToString("0.#")))}");
                    float expectFrom = Ms2.Ui.CubeTurns.StartDegrees(r0, r1);
                    Check($"{step}: the rotate answer starts the drawn cube's turn from {expectFrom} (from {turnFrom:0.#})", turnStarted && turnFrom == expectFrom);
                    await frames(30);
                    Check($"{step}: rotate: {rs}, rotation {r0} -> {r1}, turn done {turnLayer?.TurningScripted(key, out _) == false}", r1 != r0 && turnLayer?.TurningScripted(key, out _) == false);
                    Shot("cubeedit_rotated.png");

                    if (!await live.ConfirmBuildItemBeforePlace(step, "same-item check", itemA, hud, until, Check)) continue;
                    int before = notices.Count;
                    var same = live.ConfirmPlacement();
                    await frames(30);
                    Check($"{step}: refused place of the same item: {same}, notice '{(notices.Count > before ? notices[^1] : "")}'", same == Ms2.Ui.CubeCraftState.PlacementStop.SameItem && notices.Count > before);
                    Shot("cubeedit_refused.png");

                    // this run takes the other cube by leaving the build mode and entering it with that cube (the palette's pick, RequestCube 1, is the dialog's)
                    live.SendCraftModeOff();
                    await until(() => !live.CubeCraft.InCubeMode, 60 * 10); await frames(30);
                    if (!await live.EnterBuildModeWithItem(step, itemB, hud, frames, until, Check)) continue;
                    guide = live.CubeCraft.Guide ?? guide;
                    guide.Position = new System.Numerics.Vector3(cx * Ms2.Ui.CubeCell.Size, cy * Ms2.Ui.CubeCell.Size, cz * Ms2.Ui.CubeCell.Size + 210f);
                    await frames(10);
                    if (!await live.ConfirmBuildItemBeforePlace(step, "replace", itemB, hud, until, Check)) continue;
                    var rp = live.ConfirmPlacement();
                    await until(() => ItemAt(cells, key) == itemB, 60 * 5); await frames(30);
                    Check($"{step}: replace: {rp}, cube {ItemAt(cells, key)} at 0x{key:x} (held {live.CubeCraft.Current?.Item?.ItemId ?? 0})", rp == Ms2.Ui.CubeCraftState.PlacementStop.Send && ItemAt(cells, key) == itemB);
                    Shot("cubeedit_replaced.png");

                    var rm = live.CubeRemoveKey();
                    await frames(30);
                    Shot("cubeedit_removebox.png");
                    if (rm == Ms2.Ui.CubeCraftState.EditStop.Confirm) Ms2.Ui.Hud.MessageBoxQueue.Clear(0);
                    await until(() => !cells.HasCubeAtKey(key), 60 * 5);
                    if (cells.HasCubeAtKey(key) && rm == Ms2.Ui.CubeCraftState.EditStop.Confirm)
                    {
                        GD.Print($"live: combat {step}: the box's close did not run the remove; the first button's path directly");
                        live.CubeRemove();
                        await until(() => !cells.HasCubeAtKey(key), 60 * 5);
                    }
                    await frames(30);
                    Check($"{step}: remove: {rm}, cell 0x{key:x} {(cells.HasCubeAtKey(key) ? "still holds a cube" : "empty")}", !cells.HasCubeAtKey(key));
                    Shot("cubeedit_removed.png");

                    // this run takes the other cube by leaving the build mode and entering it with that cube (the palette's pick, RequestCube 1, is the dialog's)
                    live.SendCraftModeOff();
                    await until(() => !live.CubeCraft.InCubeMode, 60 * 10); await frames(30);
                    if (!await live.EnterBuildModeWithItem(step, itemA, hud, frames, until, Check)) continue;
                    guide = live.CubeCraft.Guide ?? guide;
                    guide.Position = new System.Numerics.Vector3(cx * Ms2.Ui.CubeCell.Size, cy * Ms2.Ui.CubeCell.Size, cz * Ms2.Ui.CubeCell.Size + 210f);
                    await frames(10);
                    if (!await live.ConfirmBuildItemBeforePlace(step, "re-place", itemA, hud, until, Check)) continue;
                    live.ConfirmPlacement();
                    await until(() => ItemAt(cells, key) == itemA, 60 * 5); await frames(30);
                    cells.TryRotation(key, out float r2);
                    live.CubeRotate();
                    await until(() => cells.TryRotation(key, out float r) && r != r2, 60 * 5); await frames(30);
                    cells.TryRotation(key, out cubeEditRotation);
                    cubeEditKey = ItemAt(cells, key) == itemA ? key : -1; cubeEditItem = itemA;
                    GD.Print($"live: combat {step}: left item {itemA} at 0x{key:x} rotation {cubeEditRotation}");
                    Check($"{step}: a cube left for the re-entry (item {ItemAt(cells, key)}, rotation {cubeEditRotation})", cubeEditKey == key);
                }
                finally { live.SystemNoticeSink = sink; }
                live.SendCraftModeOff();
                await until(() => !live.CubeCraft.InCubeMode, 60 * 10); await frames(60);
                continue;
            }
            if (step == "cubepersist")      // after a re-entry: the cube cubeedit left is in the field's cube map with its item and rotation
            {
                var cells = live.FieldCubeCells();
                float rot = 0; cells?.TryRotation(cubeEditKey, out rot);
                Check($"{step}: cell 0x{cubeEditKey:x} holds item {(cells == null ? 0 : ItemAt(cells, cubeEditKey))} (left {cubeEditItem}) rotation {rot} (left {cubeEditRotation})",
                    cells != null && cubeEditKey != -1 && ItemAt(cells, cubeEditKey) == cubeEditItem && rot == cubeEditRotation);
                Shot("cubepersist.png");
                continue;
            }
            if (step.StartsWith("cuberotate:"))
            {
                await live.CubeRotateStep(step, hud, frames, until, Shot, Check, (k, id, rot) => { cubeEditKey = k; cubeEditItem = id; cubeEditRotation = rot; });
                continue;
            }
            if (step.StartsWith("cubeuse"))      // cubeuse[:range]: a run to the nearest function cube, then the use of the nearest usable one (vfunc_8's request)
            {
                // cubeuse:<range>:<item>: only the cubes of that item
                var ua = step.Length > 8 ? step[8..].Split(':') : System.Array.Empty<string>();
                float range = ua.Length > 0 ? float.Parse(ua[0]) : 300;
                int onlyItem = ua.Length > 1 ? int.Parse(ua[1]) : 0;
                if ((onlyItem == 0 ? live.NearestFunctionCube() : live.NearestFunctionCubeOfItem(onlyItem, float.MaxValue)) is { } near)
                {
                    var at = new Vector3(near.Position.X, near.Position.Z, -near.Position.Y);
                    float dist = hud.DriveTowardScripted(at, false);
                    for (int walk = 0; walk < 60 * 25 && dist > 120; walk++) { dist = hud.DriveTowardScripted(at, false); await frames(1); }
                    hud.DriveEnd(); hud.FaceScripted(at); await frames(60);
                    GD.Print($"live: combat {step}: at {dist:F0} from {near.Id}");
                }
                var c = onlyItem == 0 ? live.UseNearestFunctionCube(range) : live.UseNearestFunctionCubeOfItem(range, onlyItem);
                GD.Print($"live: combat {step}: {(c != null ? $"use sent for {c.Id} (item {c.ItemId}, state {c.State})" : "no usable cube in range")}");
                await frames(180);
                // the state the server's answer left and the box group it wrote (a generated cube's still state: 9 or 5)
                if (c != null)
                {
                    var body = (live.player?.GetParent() as Field)?.PlacedCubes?.BodyAt(c.CellKey);
                    GD.Print($"live: combat {step}: {c.Id} state {c.State}, group {c.CollisionGroup}, box layer {body?.CollisionLayer.ToString() ?? "none"}");
                }
                Shot("cubeuse.png");
                continue;
            }
            if (step == "cubecheck")      // the home's placed cubes as the field's cube layer has them: a down ray at each (the top it hits, its body), its node shown; the map's floor cubes drawn and hidden against the area rule
            {
                var fld = live.player?.GetParent() as Field;
                var layer = fld?.PlacedCubes;
                var cells = fld?.Cubes?.Cells;
                if (layer == null || cells == null) { Check($"{step}: the field has a cube layer", false); continue; }
                var space = live.player.GetWorld3D().DirectSpaceState;
                var down = RayQuery.CastRay();
                int hits = 0, drawn = 0, nodes = 0;
                foreach (int key in cells.PlacedKeys)
                {
                    var (x, y, z) = Ms2.Ui.CubeCell.Unpack(key);
                    var at = FieldBuilder.ToGodotPoint(new Ms2.Formats.Model.Vec3(x * Ms2.Ui.CubeCell.Size, y * Ms2.Ui.CubeCell.Size, (z + 1) * Ms2.Ui.CubeCell.Size));
                    var h = down.Nearest(space, at + Vector3.Up * 100, at + Vector3.Down * 1000, default, 0x389);
                    var body = layer.BodyAt(key);
                    bool own = h is { } hit && body != null && hit.ColliderId == body.GetInstanceId();
                    var node = layer.NodeAt(key);
                    bool shown = node != null && node.IsVisibleInTree();
                    if (node != null) nodes++;
                    cells.TryCubeItemAtKey(key, out var item);
                    GD.Print($"live: combat {step}: cube ({x}, {y}, {z}) item {item?.ItemId ?? 0}: hit {(h is { } t ? $"{t.Position.Y:F0}" : "none")} (top {(z + 1) * Ms2.Ui.CubeCell.Size}), own body {own}, {(node == null ? "no model drawn" : shown ? "shown" : "hidden")}");
                    if (own) hits++;
                    if (shown) drawn++;
                }
                int floors = 0, floorsShown = 0, floorsAgree = 0;
                foreach (int key in cells.MapCellKeys)
                {
                    floors++;
                    bool d = layer.MapDrawn(key);
                    if (d) floorsShown++;
                    if (d == cells.ShowsMapCell(key)) floorsAgree++;
                }
                GD.Print($"live: combat {step}: area {cells.Area} height {cells.Height} bounds {cells.Bounds}; {cells.PlacedKeys.Count} placed, {hits} hit on their own body, {drawn} of {nodes} drawn shown; map floors {floors}, {floorsShown} drawn, {floorsAgree} as the area rule says; {layer.Count} in the layer (function {layer.FunctionCubes}, no item {layer.NoItem}, no model {layer.NoModel})");
                // a cube whose model is not in the data but has generatePhysX keeps its box with nothing drawn (no node)
                Check($"{step}: every placed cube in the layer collides, every drawn one shows", hits + layer.FunctionCubes + layer.NoItem + layer.NoModel >= cells.PlacedKeys.Count && drawn == nodes);
                Check($"{step}: the floor cubes follow the area rule", floorsAgree == floors);
                Shot("cubecheck.png");
                continue;
            }
            if (step.StartsWith("aimcast:"))      // aimcast:<skill id>[:<frames to wait after>]: a mob in front, the player turned to it, then the cast
            {
                var parts = step[8..].Split(':');
                if (parts[^1] == "new") parts = parts[..^1];
                uint sid = uint.Parse(parts[0]);
                int gap = parts.Length > 1 ? int.Parse(parts[1]) : 165;
                int mob = int.Parse(Env(Hook.LIVE_COMBAT_MOB, "0")), added = npcs;
                if (step.EndsWith(":new") || aimMobs == 0 || kills > aimKills)
                {
                    aimMobs++; aimKills = kills;
                    hud.SubmitChatLine("/npc " + mob);
                    await until(() => npcs > added, 60 * 5); await frames(120);
                }
                float dist = lastNpc?.Root != null && GodotObject.IsInstanceValid(lastNpc.Root) ? hud.FaceScripted(lastNpc.Position) : -1;
                for (int walk = 0; walk < 60 * 25 && dist > 250 && lastNpc?.Root != null && GodotObject.IsInstanceValid(lastNpc.Root); walk++)
                {      // the mob spawned far away: a run to it
                    dist = hud.DriveTowardScripted(lastNpc.Position, false); await frames(1);
                }
                hud.DriveEnd(); await frames(20);
                if (lastNpc?.Root != null && GodotObject.IsInstanceValid(lastNpc.Root)) dist = hud.FaceScripted(lastNpc.Position);
                var target = lastNpc; int before = hitCount.GetValueOrDefault(target);
                GD.Print($"live: combat {step}: distance {dist:F0}: {(hud.CastSkillScripted(sid) ? "cast" : "refused")}");
                await frames(gap);
                GD.Print($"live: combat {step}: numbers on the mob {hitCount.GetValueOrDefault(target) - before}");
                Shot($"aimcast{sid}_{Math.Abs(step.GetHashCode()) % 1000}.png");
                continue;
            }
            // sweep:<skill id>[/<skill id>...]: each skill cast once at a live mob in front (spawned again when the last one died),
            // after the previous cast's sequence ended and the spirit refilled; one line per skill with what the cast did: the
            // client's request (cast or the refusal), the sends (cast, attack targets, region hits, splashes), the sequences
            // the own player played, the effects the own skill state kept (MS2_LIVE_FX_TRACE=1), the damage numbers on the mob,
            // spirit and stamina before and after, own buffs (and the ones the buff strip drew), server refusals, kills and the quick slots' cooldown answer
            if (step.StartsWith("sweep:"))
            {
                int mob = int.Parse(Env(Hook.LIVE_COMBAT_MOB, "0"));
                int watch = int.Parse(Env(Hook.LIVE_SWEEP_FRAMES, "150"));
                // the own pc walks in until the mob is this near (melee skills reach less than the default)
                float near = float.Parse(Env(Hook.LIVE_SWEEP_NEAR, "200"), System.Globalization.CultureInfo.InvariantCulture);
                int fx = 0, buffs = 0, buffEnds = 0, buffUpdates = 0;
                // the ids the cast's window added (a field's recovery region adds its own again and again, so the ids, not a count)
                var buffIds = new System.Collections.Generic.List<uint>();
                // the ids the window changed (an effect already on, such as a passive's, restarted or restacked by the cast)
                var modIds = new System.Collections.Generic.List<uint>();
                void Fx(string f) => fx++;
                void Buff(Ms2.Net.Packets.BuffPacket b)
                {
                    if (b == null) return;
                    if (b.Mode == Ms2.Net.Packets.BuffPacket.Add) { buffs++; if (b.State is { } st && !buffIds.Contains(st.Id)) buffIds.Add(st.Id); }
                    else if (b.Mode == Ms2.Net.Packets.BuffPacket.Remove) buffEnds++;
                    else { buffUpdates++; if (b.State is { } st && !modIds.Contains(st.Id)) modIds.Add(st.Id); }
                }
                // the ids the cast's window put on other objects (the mob's debuffs)
                var otherIds = new System.Collections.Generic.List<uint>();
                void Other(Ms2.Net.Packets.BuffPacket b)
                {
                    if (b?.Mode == Ms2.Net.Packets.BuffPacket.Add && b.State is { } st && !otherIds.Contains(st.Id)) otherIds.Add(st.Id);
                }
                live.OtherBuffReceived += Other;
                Ui.HudScene.OwnEffectKept += Fx;
                live.BuffReceived += Buff;
                var stats = Ms2Godot.Ui.StubHudData.Instance;
                FieldNpcs.Placed target = null;
                // the spot the sweep started on: a skill that carried the pc far or onto water (a sequence skill is held on water,
                // stateskill.cpp:1813) puts it back there with the gm move before the next cast, with a mob spawned there again
                var home = FieldPortals.ToMs2(live.player.GlobalPosition);
                // a killed mob's corpse stays a while: it is dropped once a kill is counted since <since> or the npc shows dead
                // (the kill's exp can come after the npc's death)
                void DropDead(int since) { if (target != null && (kills > since || live.NpcDead(target.ObjectId))) goneNpcs.Add(target.ObjectId); }
                // another mob spawned and walked to (the last one died), its distance after the walk (-1 when none came)
                async System.Threading.Tasks.Task<float> NewTarget()
                {
                    int added = npcs;
                    hud.SubmitChatLine("/npc " + mob);
                    await until(() => npcs > added, 60 * 5); await frames(90);
                    target = npcs > added ? lastNpc : null;
                    float d = Alive(target) ? hud.FaceScripted(target.Position) : -1;
                    for (int walk = 0; walk < 60 * 15 && d > near && Alive(target); walk++) { d = hud.DriveTowardScripted(target.Position, false); await frames(1); }
                    hud.DriveEnd();
                    await frames(10);
                    return d;
                }
                foreach (string entry in step[6..].Split('/'))
                {
                    // <skill id>@<distance>: the own pc put that far from the mob on the line to it before the cast (a rush's mob
                    // further than its move start)
                    // <skill id>^<prep id>[+<prep id>...]*<casts>=<effect id>: a skill whose condition's requireEffect needs an
                    // own effect first: the prep skills cast in turn, at most <casts> times, until the effect is on and enabled
                    // ('+' between the prep ids: ',' ends the step)
                    string spec = entry, prep = null;
                    int hat = entry.IndexOf('^');
                    if (hat >= 0) { spec = entry[..hat]; prep = entry[(hat + 1)..]; }
                    uint[] preps = null; int most = 0; uint need = 0;
                    if (prep != null && !TryParseSweepPrep(prep, out preps, out most, out need))
                    {
                        Check($"{step}: sweep entry '{entry}': the prep is not <id>[+<id>...]*<casts>=<effect id>", false);
                        continue;
                    }
                    int at = spec.IndexOf('@');
                    uint sid = uint.Parse(at < 0 ? spec : spec[..at]);
                    float away = at < 0 ? 0 : float.Parse(spec[(at + 1)..], System.Globalization.CultureInfo.InvariantCulture);
                    var nowAt = FieldPortals.ToMs2(live.player.GlobalPosition);
                    if (live.player.OnWater || new Vector2((float)(nowAt.X - home.X), (float)(nowAt.Y - home.Y)).Length() > 400)
                    {
                        GD.Print($"live: sweep {sid}: pc at {nowAt:F0} (water {live.player.OnWater}), back to {home:F0}");
                        hud.DriveEnd();
                        hud.SubmitChatLine($"/coord {home.X:0} {home.Y:0} {home.Z + 5:0} -f");
                        var g = new Vector3((float)home.X, (float)home.Z, (float)-home.Y);
                        await until(() => new Vector2(live.player.GlobalPosition.X - g.X, live.player.GlobalPosition.Z - g.Z).Length() < 30, 60 * 5);
                        await frames(30);
                        if (target != null) goneNpcs.Add(target.ObjectId);
                    }
                    if (!Alive(target))
                    {
                        int added = npcs;
                        hud.SubmitChatLine("/npc " + mob);
                        await until(() => npcs > added, 60 * 5); await frames(90);
                        target = npcs > added ? lastNpc : null;
                    }
                    float dist = Alive(target) ? hud.FaceScripted(target.Position) : -1;
                    for (int walk = 0; walk < 60 * 15 && dist > near && Alive(target); walk++) { dist = hud.DriveTowardScripted(target.Position, false); await frames(1); }
                    hud.DriveEnd();
                    uint needId = 0;
                    if (prep != null)
                    {
                        needId = need;
                        // an effect left from an earlier skill that ends within 3 s would be gone by the cast: it is waited out and prepped again
                        if (live.OwnBuffList?.Buffs.FirstOrDefault(b => b.Enabled != 0 && b.Id == need) is { } left && left.EndTick - live.OwnBuffList.ServerTick() < 3000)
                            await until(() => live.OwnBuffList?.HasEnabledWithId(need) != true, 60 * 5);
                        int n = 0, killsAtCast = kills;
                        for (; n < most && live.OwnBuffList?.HasEnabledWithId(need) != true; n++)
                        {
                            await until(() => string.IsNullOrEmpty(live.player?.SkillSequence), 60 * 4);
                            await until(() => stats.SpCurrent >= stats.SpMax, 60 * 6);
                            // a prep whose effect comes from a hit (a stack per arrow that lands) needs a live mob every cast
                            DropDead(killsAtCast);
                            if (!Alive(target)) await NewTarget();
                            if (Alive(target)) hud.FaceScripted(target.Position);
                            killsAtCast = kills;
                            hud.CastSkillScripted(preps[n % preps.Length]);
                            await frames(30);
                        }
                        await frames(20);
                        DropDead(killsAtCast);     // the skill itself goes at a live mob
                        GD.Print($"live: sweep {sid}: prep {n} casts, effect {need} {(live.OwnBuffList?.HasEnabledWithId(need) == true ? "on" : "off")}");
                    }
                    await until(() => string.IsNullOrEmpty(live.player?.SkillSequence), 60 * 4);
                    await until(() => stats.SpCurrent >= stats.SpMax, 60 * 6);
                    await frames(10);
                    // a mob a damage over time killed during the waits: another one, walked to again
                    DropDead(int.MaxValue);
                    if (!Alive(target)) dist = await NewTarget();
                    if (away > 0 && Alive(target))
                    {
                        // Godot and MS2 units are the same scale (FieldPortals.ToMs2 only swaps the axes); y is up
                        var me = live.player.GlobalPosition; var back = me - target.Position; back.Y = 0;
                        if (back.LengthSquared() > 1e-6f) { var to = target.Position + back.Normalized() * away; to.Y = me.Y; live.player.GlobalPosition = to; }
                        await frames(10);
                    }
                    // the placement is a move: an effect that is off while the pc moves (Snipe's 10500111 for Screwdriver Shot)
                    // comes back only once the server sees it stand
                    if (needId != 0 && live.OwnBuffList?.HasEnabledWithId(needId) != true)
                    {
                        ulong needFrom = Time.GetTicksMsec();
                        await until(() => live.OwnBuffList?.HasEnabledWithId(needId) == true, 60 * 6);
                        GD.Print($"live: sweep {sid}: effect {needId} {(live.OwnBuffList?.HasEnabledWithId(needId) == true ? "on" : "still off")} after {Time.GetTicksMsec() - needFrom} ms");
                    }
                    if (Alive(target)) dist = hud.FaceScripted(target.Position);
                    int sp0 = stats.SpCurrent, ep0 = stats.EpCurrent, c0 = live.CastsSent, d0 = live.DamagesSent, h0 = live.HitsSent,
                        s0 = live.SplashesSent, f0 = live.SkillUseFailures, n0 = hitCount.GetValueOrDefault(target), nAny0 = numbers, k0 = kills, fx0 = fx, b0 = buffs, be0 = buffEnds, bu0 = buffUpdates;
                    var sounds = FieldAudio.Instance;
                    int snd0 = sounds?.EffectSoundsPlayed ?? 0, hsnd0 = sounds?.HitSoundsPlayed ?? 0;
                    int spLow = sp0, epLow = ep0;
                    buffIds.Clear(); otherIds.Clear(); modIds.Clear();
                    // the own pc's farthest ground move from here in the window (a movement skill's rush, leap or blink)
                    var pos0 = live.player.GlobalPosition; float moved = 0;
                    bool cast = hud.CastSkillScripted(sid);
                    if (!cast && (live.OwnBuffList?.IsSkillUseDisabled(sid) ?? false))
                    {
                        // an own buff's skillUseDisableIDs holds the skill (0x1f): the cast again once that buff is gone
                        ulong waitFrom = Time.GetTicksMsec();
                        while (live.OwnBuffList.IsSkillUseDisabled(sid) && Time.GetTicksMsec() - waitFrom < 60000) await frames(10);
                        GD.Print($"live: sweep {sid}: disabled by an own buff, cast again after {Time.GetTicksMsec() - waitFrom} ms");
                        await until(() => stats.SpCurrent >= stats.SpMax, 60 * 6);
                        if (Alive(target)) dist = hud.FaceScripted(target.Position);
                        sp0 = stats.SpCurrent; spLow = sp0;
                        cast = hud.CastSkillScripted(sid);
                    }
                    // a refused cast's required effect as the own list holds it then: gone, or kept but not enabled
                    if (!cast && needId != 0)
                        GD.Print($"live: sweep {sid}: refused with effect {needId} " + (live.OwnBuffList?.Buffs.FirstOrDefault(b => b.Id == needId) is { } nb
                            ? $"kept, enabled {nb.Enabled}, level {nb.Level}, ends in {(long)nb.EndTick - live.OwnBuffList.ServerTick()} ms" : "not kept"));
                    // the target's hit candidate as the cast's pick saw it (the npc nearest the mob's node): why a cast in reach sends no hit
                    string tgt = "none";
                    if (Alive(target))
                    {
                        var cands = new System.Collections.Generic.List<Ms2.Ui.Skills.HitCandidate>();
                        live.HitCandidates(cands);
                        var g = target.Position; var tp = new System.Numerics.Vector3(g.X, -g.Z, g.Y);
                        var me = live.player.GlobalPosition;
                        float best = float.MaxValue; Ms2.Ui.Skills.HitCandidate c = default;
                        foreach (var h in cands)
                            if (h.Kind == Ms2.Ui.Skills.HitKind.Npc && System.Numerics.Vector3.DistanceSquared(h.Position, tp) < best) { best = System.Numerics.Vector3.DistanceSquared(h.Position, tp); c = h; }
                        tgt = best == float.MaxValue ? $"no candidate of {cands.Count}"
                            : $"{c.Id} off {MathF.Sqrt(best):F0} hp {c.Hp} hidden {c.Hidden} dead {c.Dead} team {c.Team} state {c.StateId} inv {c.Invincible} dz {c.Position.Z - me.Y:F0}";
                    }
                    var seqs = new System.Collections.Generic.List<string>();
                    var barIds = new System.Collections.Generic.List<uint>();
                    string cdEarly = null; ulong castMs = Time.GetTicksMsec();
                    for (int frame = 0; frame < watch; frame++)
                    {
                        if (live.player?.SkillSequence is { Length: > 0 } q && !seqs.Contains(q)) seqs.Add(q);
                        var step2 = live.player.GlobalPosition - pos0; step2.Y = 0; moved = MathF.Max(moved, step2.Length());
                        foreach (var bid in buffIds) if (!barIds.Contains(bid) && hud.BuffBarShowsScripted(bid)) barIds.Add(bid);
                        spLow = Math.Min(spLow, stats.SpCurrent); epLow = Math.Min(epLow, stats.EpCurrent);
                        // the cooldown read early: frames run slow under a software display, so a short cooldown has ended by the window's end
                        if (frame == 10) cdEarly = hud.CooldownScripted(sid);
                        if (frame == 20) Shot($"sweep{sid}.png");
                        await frames(1);
                    }
                    GD.Print($"live: sweep {sid}: {(cast ? "cast" : "refused")} dist {dist:F0} sent {live.CastsSent - c0} dmg {live.DamagesSent - d0} " +
                        $"hit {live.HitsSent - h0} splash {live.SplashesSent - s0} seq [{string.Join(' ', seqs)}] move {moved:F0} fx {fx - fx0} " +
                        $"numbers {hitCount.GetValueOrDefault(target) - n0} sp {sp0}->{spLow} ep {ep0}->{epLow} buffs +{buffs - b0}/-{buffEnds - be0}/~{buffUpdates - bu0} [{string.Join(' ', buffIds)}] bar [{string.Join(' ', barIds)}] other [{string.Join(' ', otherIds)}] mod [{string.Join(' ', modIds)}] " +
                        $"snd {(sounds?.EffectSoundsPlayed ?? 0) - snd0}/{(sounds?.HitSoundsPlayed ?? 0) - hsnd0} failed {live.SkillUseFailures - f0} kill {kills - k0} mob {(target == null ? "none" : Alive(target) ? "alive" : "gone")} cd {cdEarly} (at 10 frames), end {hud.CooldownScripted(sid)} after {Time.GetTicksMsec() - castMs} ms tgt {tgt} numbers on any npc {numbers - nAny0}");
                    DropDead(k0);     // the next skill gets a live mob
                }
                Ui.HudScene.OwnEffectKept -= Fx;
                live.BuffReceived -= Buff;
                live.OtherBuffReceived -= Other;
                continue;
            }
            // runspeed:<x y z>: a run toward the map point for up to 3 s, the own speed measured each frame over the frame delta the
            // pc stepped with (as swimdash), in StateWalk (2) or StateSwim (0x1b) only. The median step is checked against the state's
            // base speed times the own move-speed rate (PC::vfunc_95, pc.cpp:2589-2595: statewalk.cpp:207, stateswim.cpp:170), and
            // the own current movement speed stat (0xe) is logged with it, so two runs around a speed buff show the ratio.
            if (step.StartsWith("runspeed:"))
            {
                var c = step[9..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var to = new Vector3(float.Parse(c[0]), float.Parse(c[2]), -float.Parse(c[1]));
                var pc = live.player;
                if (pc == null || !GodotObject.IsInstanceValid(pc)) continue;
                var speeds = new List<float>();
                var seen = new SortedDictionary<int, int>();
                int state = 0;
                var prev = pc.GlobalPosition;
                var start = FieldPortals.ToMs2(prev);
                for (int i = 0; i < 180; i++)
                {
                    float dist = hud.DriveTowardScripted(to, false);
                    if (dist < 60) break;
                    float stepDt = (float)Math.Min(pc.GetProcessDeltaTime(), 0.25);
                    await frames(1);
                    int s = live.OwnCurStateIdNow;
                    seen[s] = seen.TryGetValue(s, out int k) ? k + 1 : 1;
                    var at = pc.GlobalPosition;
                    float moved = new Vector2(at.X - prev.X, at.Z - prev.Z).Length();
                    prev = at;
                    if (i >= 6 && stepDt > 0 && (s == 2 || s == 0x1b) && (state == 0 || s == state)) { state = s; speeds.Add(moved / stepDt); }
                }
                hud.DriveEnd();
                speeds.Sort();
                float median = speeds.Count > 0 ? speeds[speeds.Count / 2] : 0;
                float baseSpeed = state == 0x1b ? Movement.MoveConfig.SwimSpeed : Movement.MoveConfig.RunSpeed;
                // on water vfunc_95 also takes 1 + the own GetAbilityRate(3) (pc.cpp:2589-2595, equipment.cpp:691)
                float ability = state == 0x1b ? live.OwnAbilityRate(Ms2.Net.Replay.OwnMoveSpeed.SwimSpeedAbility) : 0f;
                float rate = pc.MoveSpeed.PcRate, expected = baseSpeed * rate * (1f + ability);
                long stat = live.Me.Stats2[Ms2.Net.Packets.PcStat.MovementSpeed];
                var states = string.Join(" ", seen.Select(e => $"0x{e.Key:x}:{e.Value}"));
                Check($"runspeed: state 0x{state:x}, {speeds.Count} frames, median {median:0.0} units/s, movement speed stat {stat}, rate {rate:0.000}, swim ability {ability:0.000}, expected {baseSpeed} x rate x (1 + ability) = {expected:0.0}, from {start} to {FieldPortals.ToMs2(pc.GlobalPosition)}, frames by state {states}",
                    speeds.Count >= 20 && Math.Abs(median - expected) <= expected * 0.05f);
                await frames(30);
                continue;
            }
            // swimdash:<x y z>:<skill id>: a run from where the pc stands toward the map point across water. At the swim (StateSwim
            // 0x1b) the attack key is pressed and held (the swim dash, keytable.cpp:1460, StateSwimDash 0x1c) with the position and
            // state logged each frame, then let go; the run turns back toward its start, the skill is cast in the water (a level
            // with a sequence is held on water, StateSkill::FUN_1417ea570, stateskill.cpp:1812-1815) and again on the shore. The
            // speeds are over the frame deltas the pc stepped with (Player.Step, cut at a quarter second), so a slow frame or a
            // shot does not count as time moved. Checks: the swim, the dash's state, send and speed, the held cast, the cast on land.
            if (step.StartsWith("swimdash:"))
            {
                var sp = step[9..].Split(':');
                var c = sp[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var to = new Vector3(float.Parse(c[0]), float.Parse(c[2]), -float.Parse(c[1]));
                uint sid = uint.Parse(sp[1]);
                var pc = live.player;
                var back = pc.GlobalPosition;
                int State() => live.OwnCurStateIdNow;
                string At() => $"{FieldPortals.ToMs2(pc.GlobalPosition)}, state 0x{State():x}, water {pc.OnWater}";
                // this step resumes on SceneTree.process_frame, before the nodes' _Process of that frame, so the move seen after
                // an await is the player's step of the frame before it, which ran with the delta read before the await
                float Dt() => (float)Math.Min(pc.GetProcessDeltaTime(), 0.25);
                static float Flat(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();
                int n = 0;
                for (; n < 60 * 15 && State() != 0x1b; n++) { hud.DriveTowardScripted(to, false); await frames(1); }
                Check($"swimdash: the swim (0x1b) after {n} frames, at {At()}", State() == 0x1b);
                int sent0 = live.CastsSent;
                live.AttackKeyHeld = true;
                GD.Print($"live: combat swimdash: the attack key: {(hud.AttackScripted() ? "a request" : "no request")}, at {At()}");
                bool dashed = false;
                Vector3 from = default, last = default; float dashT = 0; int inDash = 0;
                for (int i = 0; i < 30 && inDash < 4; i++)
                {
                    hud.DriveTowardScripted(to, false); float stepDt = Dt(); await frames(1);
                    int s = State();
                    GD.Print($"live: combat swimdash f{i}: {At()} step dt {stepDt:0.000}");
                    if (s == 0x1c)
                    {
                        if (!dashed) { dashed = true; from = pc.GlobalPosition; }
                        else { last = pc.GlobalPosition; dashT += stepDt; inDash++; }
                    }
                    else if (dashed) break;
                }
                if (State() == 0x1c) Shot("swimdash_dash.png");
                float speed = dashT > 0 ? Flat(last, from) / dashT : 0;
                Check($"swimdash: the attack key in the water entered the swim dash (0x1c), {live.CastsSent - sent0} sends, {inDash} frames at {speed:0} units/s (table/constants.xml SwimDashSpeed {Movement.MoveConfig.SwimDashSpeed} m/s)",
                    dashed && live.CastsSent == sent0 + 1);
                live.AttackKeyHeld = false;
                for (int i = 0; i < 3; i++) { hud.DriveTowardScripted(to, false); await frames(1); }
                GD.Print($"live: combat swimdash: the attack key let go: {At()}");
                // back toward the start: the swim again, its speed, then the cast in the water
                for (n = 0; n < 60 * 15 && State() != 0x1b; n++) { hud.DriveTowardScripted(back, false); await frames(1); }
                for (int i = 0; i < 2; i++) { hud.DriveTowardScripted(back, false); await frames(1); }
                var s0 = pc.GlobalPosition; float swimT = 0;
                for (int i = 0; i < 3; i++) { hud.DriveTowardScripted(back, false); float stepDt = Dt(); await frames(1); swimT += stepDt; }
                float swim = swimT > 0 && State() == 0x1b ? Flat(pc.GlobalPosition, s0) / swimT : 0;
                GD.Print($"live: combat swimdash: the swim back at {swim:0} units/s, the dash at {speed:0}, at {At()}");
                sent0 = live.CastsSent;
                GD.Print($"live: combat swimdash: cast {sid} in the water: {(hud.CastSkillScripted(sid) ? "not refused" : "refused")}, at {At()}");
                hud.DriveTowardScripted(back, false); await frames(1);
                int castState = State();
                Shot("swimdash_cast_in_water.png");
                Check($"swimdash: the cast in the water is not sent ({live.CastsSent - sent0} sends), state 0x{castState:x}", live.CastsSent == sent0 && castState == 0x1b);
                for (n = 0; n < 60 * 15 && (pc.OnWater || State() is 0x1b or 0x1c); n++) { hud.DriveTowardScripted(back, false); await frames(1); }
                for (int i = 0; i < 10; i++) { hud.DriveTowardScripted(back, false); await frames(1); }
                hud.DriveEnd();
                await frames(30);
                Check($"swimdash: out of the water after {n} frames, at {At()}", !pc.OnWater && State() is not (0x1b or 0x1c));
                sent0 = live.CastsSent;
                GD.Print($"live: combat swimdash: cast {sid} on land: {(hud.CastSkillScripted(sid) ? "not refused" : "refused")}, at {At()}");
                await frames(15);
                Shot("swimdash_cast_on_land.png");
                Check($"swimdash: the cast on land is sent ({live.CastsSent - sent0} sends)", live.CastsSent == sent0 + 1);
                await frames(120);
                continue;
            }
            // climbcast:<skill id>: casts from a ladder and a rope of the field, each the bottom segment of its stack nearest the pc
            // with ground under it, reached by the GM coordinate warp and taken with the up key. StateLadder::vfunc_8 and
            // StateRope::vfunc_8 call only State::vfunc_8 (stateladder.cpp:246-248, statemanager.cpp:1342-1344), which polls with
            // m_b38 false (state.cpp:634-639), so FUN_141769b70 refuses the skill with a sequence (skillslot.cpp:3011-3012) with no
            // notice, and the pc stays on the ladder or rope. On each: the skill's key pressed (the key route of a press), then the
            // skill's quick slot clicked; neither sends a cast and the pc is still held. Then left by the down key (or a jump) and
            // the skill cast at once on the ground: sent. The skill goes onto a key bound quick slot first when no key gives it.
            // chargekey:<skill id>:<frames>[:<second skill id>@<frame>]: the skill put on a key bound quick slot (dragged from the skill book when no key gives it),
            // then its key held down as a player holds it for that many frames and let go; the own cast printed every 10 frames,
            // shots before, while held and after (a charging skill's loop, its charging_combo with the key held, the release);
            // with a second skill, that skill's key pressed at that held frame and its cast checked before the release
            // boxclick:<skill id>: the skill on a key bound quick slot; a message box shown (its move layer puts state flag 0x20 on the
            // own pc), the slot clicked (the click presses the slot's key); the box closed and the slot clicked again
            if (step.StartsWith("chargekey:") || step.StartsWith("boxclick:"))
            {
                var c = step[(step.IndexOf(':') + 1)..].Split(':');
                uint sid = uint.Parse(c[0]);
                bool charge = step.StartsWith("chargekey:");
                string tag = charge ? "chargekey" : "boxclick";
                int dik = hud.SkillKeyScripted(sid);
                if (dik == 0)
                {
                    hud.SkillBookOpenScripted();
                    await until(() => hud.SkillBookTreeShown, 60 * 10); await frames(30);
                    for (int s = 0; s < 8 && dik == 0; s++)
                    {
                        hud.SkillBookDragScripted(sid, s);
                        await until(() => hud.QuickSlotOfSkill(sid) == s, 60 * 5); await frames(10);
                        dik = hud.SkillKeyScripted(sid);
                    }
                    for (int e = 0; e < 3 && hud.SkillBookShown; e++) { hud.EscScripted(); await frames(60); }
                }
                int slot = hud.QuickSlotOfSkill(sid);
                var key = dik != 0 ? hud.GodotKeyScripted(dik) : null;
                GD.Print($"live: combat {tag}: skill {sid} on quick slot {slot}, key 0x{dik:x} ({key?.ToString() ?? "none"})");
                Check($"{tag}: skill {sid} on a key bound quick slot", dik != 0 && slot >= 0 && key != null);
                if (dik == 0 || slot < 0 || key is not { } k) continue;
                bool Cooling() => System.Text.RegularExpressions.Regex.IsMatch(hud.CooldownScripted(sid), @"(?<!not )shown \d");
                await until(() => !Cooling(), 60 * 20); await frames(30);
                uint Flags() => live.player is { } pc && GodotObject.IsInstanceValid(pc) ? pc.StateFlags : 0;
                if (charge)
                {
                    int hold = int.Parse(c[1]), sent0 = live.CastsSent;
                    // the slot refresh events of the cooldown table (SkillCooltimes.SlotRefresh), counted while the step runs
                    int refreshes = 0;
                    Action<int> onRefresh = _ => refreshes++;
                    live.Cooltimes.SlotRefresh += onRefresh;
                    GD.Print($"live: combat chargekey: before the press: {hud.CooldownScripted(sid)}");
                    Shot($"chargekey_{sid}_before.png");
                    // an optional <second skill id>@<frame>: that skill's key pressed (and let go 6 frames later) at that frame
                    // of the hold, the key of the first still down (Cripple pressed in Squall's last stage, while its 10200281
                    // buff is enabled). The second skill must already be on a key; the frame must leave the press and its
                    // release inside the hold (0..frames-7), else the step itself fails and no second key is pressed
                    uint sid2 = 0; int at2 = -1; Key? key2 = null;
                    if (c.Length > 2 && c[2].Split('@') is [var s2, var a2])
                    {
                        sid2 = uint.Parse(s2); at2 = int.Parse(a2);
                        if (at2 < 0 || at2 + 6 >= hold)
                        {
                            Check($"chargekey: second skill frame {at2} inside the hold (0..{hold - 7})", false);
                            at2 = -1;
                        }
                        else
                        {
                            int dik2 = hud.SkillKeyScripted(sid2);
                            key2 = dik2 != 0 ? hud.GodotKeyScripted(dik2) : null;
                            GD.Print($"live: combat chargekey: second skill {sid2} key 0x{dik2:x} ({key2?.ToString() ?? "none"}) at held frame {at2}");
                            Check($"chargekey: second skill {sid2} on a key bound quick slot", key2 != null);
                        }
                    }
                    bool second = false, down2 = false;
                    Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = true });
                    for (int f = 0; f < hold; f++)
                    {
                        if (f % 10 == 0) GD.Print($"live: combat chargekey: held frame {f}: {hud.OwnCastScripted()}; cooldown {hud.CooldownScripted(sid)}; refreshes {refreshes}");
                        if (f == hold / 2) Shot($"chargekey_{sid}_held.png");
                        if (key2 is { } k2 && f == at2)
                        {
                            GD.Print($"live: combat chargekey: second skill {sid2} pressed at held frame {f}: {hud.OwnCastScripted()}");
                            Input.ParseInputEvent(new InputEventKey { Keycode = k2, PhysicalKeycode = k2, Pressed = true });
                            down2 = true;
                        }
                        if (key2 is { } k3 && f == at2 + 6)
                        {
                            Input.ParseInputEvent(new InputEventKey { Keycode = k3, PhysicalKeycode = k3, Pressed = false });
                            down2 = false;
                        }
                        if (key2 != null && f > at2 && !second && hud.OwnCastIdScripted.Skill == sid2)
                        {
                            second = true;
                            GD.Print($"live: combat chargekey: second skill {sid2} cast at held frame {f}: {hud.OwnCastScripted()}");
                            Shot($"chargekey_{sid}_{sid2}.png");
                        }
                        await frames(1);
                    }
                    // the second key never stays down into the next steps
                    if (down2 && key2 is { } k4) Input.ParseInputEvent(new InputEventKey { Keycode = k4, PhysicalKeycode = k4, Pressed = false });
                    if (key2 != null) Check($"chargekey: second skill {sid2} cast while {sid} held", second);
                    GD.Print($"live: combat chargekey: let go after {hold} frames: {hud.OwnCastScripted()}");
                    Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = false });
                    for (int f = 0; f < 120; f++)
                    {
                        if (f % 10 == 0) GD.Print($"live: combat chargekey: released frame {f}: {hud.OwnCastScripted()}; cooldown {hud.CooldownScripted(sid)}; refreshes {refreshes}");
                        if (f == 20) Shot($"chargekey_{sid}_released.png");
                        await frames(1);
                    }
                    GD.Print($"live: combat chargekey: casts sent {live.CastsSent - sent0}, slot refreshes {refreshes}, cooldown {hud.CooldownScripted(sid)}");
                    live.Cooltimes.SlotRefresh -= onRefresh;
                    Shot($"chargekey_{sid}_after.png");
                    await until(() => !hud.OwnSkillStateRunsScripted, 60 * 5); await frames(30);
                    continue;
                }
                foreach (bool box in new[] { true, false })
                {
                    if (box)
                    {
                        Ms2.Ui.Hud.MessageBoxQueue.ShowWithCallback("boxclick", 0, (_, _) => true);
                        await until(() => Ms2Godot.Ui.MessageBoxLayer.Instance?.Shown == true, 60 * 5); await frames(30);
                    }
                    await until(() => !Cooling(), 60 * 20); await frames(10);
                    int sent0 = live.CastsSent;
                    Shot($"boxclick_{sid}_{(box ? "box" : "nobox")}_before.png");
                    bool clicked = hud.QuickSlotClickScripted(slot);
                    await frames(4);
                    bool runs = hud.OwnSkillStateRunsScripted;
                    await frames(26);
                    Shot($"boxclick_{sid}_{(box ? "box" : "nobox")}_after.png");
                    GD.Print($"live: combat boxclick: {(box ? "message box shown" : "no box")}, state flags 0x{Flags():x}: slot {slot} clicked {clicked}, "
                        + $"skill state {(runs ? "entered" : "not entered")}, casts sent {live.CastsSent - sent0}");
                    Check($"boxclick: {(box ? "with the box the press is refused" : "without the box the press casts")}",
                        box ? !runs && live.CastsSent == sent0 : runs && live.CastsSent > sent0);
                    if (box)
                    {
                        Ms2Godot.Ui.MessageBoxLayer.Instance?.Click(0);
                        await until(() => Ms2Godot.Ui.MessageBoxLayer.Instance?.Shown != true, 60 * 5); await frames(30);
                    }
                    await until(() => !hud.OwnSkillStateRunsScripted, 60 * 5); await frames(30);
                }
                continue;
            }
            // guidekey: every key's cast read with no guide limit, then with the guide's item limit (8, a tutorial step's shortcut limit)
            // on: the keys whose read changes and the system notices that show (the key table's type 1 keys refuse with a notice)
            if (step == "guidekey")
            {
                var guide = Ms2.Ui.Guide.GuideManager.Current;
                GD.Print($"live: combat guidekey: guide manager {(guide != null ? "present" : "absent")}");
                if (guide == null) { Check("guidekey: a guide manager", false); continue; }
                var binds = hud.KeyBindingsScripted();
                int type1 = binds.Count(b => b.Type == 1 && b.Slot != 0), spare = 0;
                Ms2.Net.Packets.KeyBinding spareWas = default;
                if (type1 == 0)
                {
                    // no type 1 key on this character: bind a spare key as one (the table's own binding call, no save), undone below;
                    // a key with a pair key (left/right) is skipped, since the binding call binds the pair too
                    var codes = binds.Where(b => b.Type != 0 && b.Code != 0 && !Ms2.Ui.KeyTable.IsQuickSlotAction(b.Code) && b.Code != 0x49401 && b.Code != 0x493e2).Select(b => b.Code).Distinct().ToList();
                    foreach (var b in binds)
                    {
                        if (b.Type != 0 || hud.GodotKeyScripted(b.Key) == null || Ms2.Ui.KeyTable.GetPairKey(b.Key, out _)) continue;
                        foreach (var code in codes) if (hud.KeyBindScripted(b.Key, 1, code, 1, 0)) { spare = b.Key; spareWas = b; break; }
                        if (spare != 0) break;
                    }
                }
                GD.Print($"live: combat guidekey: {type1} type 1 key(s) in the table; spare key 0x{spare:x} bound as one: {spare != 0}");
                var free = new System.Collections.Generic.Dictionary<int, int>();
                for (int dik = 1; dik < Ms2.Ui.KeyboardKeys.Count; dik++) if (hud.GodotKeyScripted(dik) != null) free[dik] = hud.KeyReadScripted(dik).Read;
                guide.AddLimit(Ms2.Ui.Guide.GuideLimit.ItemUse);
                int changed = 0, noticed = 0, firstNotice = 0;
                try
                {
                    foreach (var (dik, was) in free)
                    {
                        var (read, notices) = hud.KeyReadScripted(dik);
                        if (read != was || notices > 0)
                        {
                            changed += read != was ? 1 : 0; noticed += notices;
                            if (firstNotice == 0 && notices > 0) firstNotice = dik;
                            GD.Print($"live: combat guidekey: key 0x{dik:x} read {was} -> {read}, notices {notices}");
                        }
                    }
                    var (count, last) = hud.SystemNoticesScripted;
                    GD.Print($"live: combat guidekey: under the item limit {changed} key(s) changed their read, {noticed} notice(s) shown, last notice \"{last}\"");
                    await frames(20);
                    Shot("guidekey_notice.png");
                }
                finally { guide.RemoveLimit(Ms2.Ui.Guide.GuideLimit.ItemUse); }
                int again = 0;
                foreach (var dik in free.Keys) again += hud.KeyReadScripted(dik).Notices;
                if (spare != 0) hud.KeyBindScripted(spare, spareWas.Type, spareWas.Code, spareWas.Slot, spareWas.Priority);
                GD.Print($"live: combat guidekey: with the limit off again: {again} notice(s)");
                Check("guidekey: no notice once the limit is off", again == 0);
                continue;
            }
            // slottween:<skill id>: the quick slot icon's use tween (BaseSlot.startIconTween) on a key press (UIMainPlayerInfo::
            // FUN_1419f1c80 from MyPC::vfunc_104) and on a mouse click on the slot (SkillSlot::vfunc_13): the skill put on a key
            // bound slot (skill id 0: the first key bound slot the bar shows a skill on), then each route once with the slot's icon
            // scale read each frame and a shot every second frame
            if (step.StartsWith("slottween:"))
            {
                uint sid = uint.Parse(step[10..]);
                for (int s = 0; s < Ms2.Ui.Hud.MainPlayerInfoController.SlotCount && sid == 0; s++)
                    if (hud.QuickSlotShownSkill(s) is > 0 and var shown && hud.SkillKeyScripted((uint)shown) != 0) sid = (uint)shown;
                int dik = hud.SkillKeyScripted(sid);
                if (dik == 0)
                {
                    bool open = hud.SkillBookOpenScripted();
                    await until(() => hud.SkillBookTreeShown, 60 * 10); await frames(30);
                    for (int s = 0; s < 8 && dik == 0; s++)
                    {
                        bool dropped = hud.SkillBookDragScripted(sid, s);
                        await until(() => hud.QuickSlotOfSkill(sid) == s, 60 * 5); await frames(10);
                        dik = hud.SkillKeyScripted(sid);
                        GD.Print($"live: combat slottween: window {(open ? "open" : "refused")}, {sid} dropped on quick slot {s}: {dropped}, key 0x{dik:x}");
                    }
                    for (int e = 0; e < 3 && hud.SkillBookShown; e++) { hud.EscScripted(); await frames(60); }
                }
                int slot = hud.QuickSlotOfSkill(sid);
                Check($"slottween: skill {sid} on a key bound quick slot ({slot}, key 0x{dik:x})", dik != 0 && slot >= 0);
                if (dik == 0 || slot < 0) continue;
                bool Cooling() => System.Text.RegularExpressions.Regex.IsMatch(hud.CooldownScripted(sid), @"(?<!not )shown \d");
                foreach (string route in new[] { "key", "click" })
                {
                    await until(() => !Cooling(), 60 * 20);
                    hud.CloseAllDialogsScripted(); await frames(30);   // a login window (the guide) over the bar takes the click
                    var at = hud.QuickSlotPointScripted(slot);
                    if (route == "click" && at is { } p0) { hud.SendMouseScripted(p0, null, false); await frames(2); }
                    double rest = hud.QuickSlotIconScaleScripted(slot);
                    Shot($"slottween_{route}_00.png");
                    int sent0 = live.CastsSent;
                    if (route == "key" && hud.GodotKeyScripted(dik) is { } gk)   // through Godot's input, as the player's key
                    {
                        Input.ParseInputEvent(new InputEventKey { Keycode = gk, PhysicalKeycode = gk, Pressed = true });
                        await frames(1);
                        Input.ParseInputEvent(new InputEventKey { Keycode = gk, PhysicalKeycode = gk, Pressed = false });
                    }
                    else if (at is { } p) { hud.SendMouseScripted(p, true, false); await frames(1); hud.SendMouseScripted(p, false, false); }
                    var scales = new System.Collections.Generic.List<string>();
                    double min = rest;
                    for (int f = 1; f <= 20; f++)
                    {
                        await frames(1);
                        double sc = hud.QuickSlotIconScaleScripted(slot);
                        min = Math.Min(min, sc); scales.Add(sc.ToString("0.00"));
                        if (f % 2 == 0 && f <= 16) Shot($"slottween_{route}_{f:00}.png");
                    }
                    await frames(20);
                    double end = hud.QuickSlotIconScaleScripted(slot);
                    if (route == "click" && at is { } p1) hud.SendMouseScripted(p1 + new Vector2(0, -200), null, false);
                    Check($"slottween: the {route} on quick slot {slot} (key 0x{dik:x}{(route == "click" ? $", at {at?.ToString() ?? "none"}" : "")}): " +
                          $"{live.CastsSent - sent0} sends, icon scale {rest:0.00} -> [{string.Join(" ", scales)}] -> {end:0.00}: shrinks and grows back",
                        rest > 0.99 && min < 0.95 && end > 0.99);
                    await until(() => live.OwnCurStateIdNow != 0x10, 60 * 6); await frames(30);
                }
                continue;
            }
            if (step.StartsWith("climbcast:"))
            {
                uint sid = uint.Parse(step[10..]);
                var pc = live.player;
                if (pc == null || !GodotObject.IsInstanceValid(pc)) continue;
                int State() => live.OwnCurStateIdNow;
                string At() => $"{FieldPortals.ToMs2(pc.GlobalPosition)}, state 0x{State():x}, move {pc.State}";
                bool Cooling() => System.Text.RegularExpressions.Regex.IsMatch(hud.CooldownScripted(sid), @"(?<!not )shown \d");
                static bool OnIt(Player p) => p.State is Player.MoveState.Ladder or Player.MoveState.Rope;
                int dik = hud.SkillKeyScripted(sid);
                if (dik == 0)
                {
                    bool open = hud.SkillBookOpenScripted();
                    await until(() => hud.SkillBookTreeShown, 60 * 10); await frames(30);
                    for (int s = 0; s < 8 && dik == 0; s++)
                    {
                        bool dropped = hud.SkillBookDragScripted(sid, s);
                        await until(() => hud.QuickSlotOfSkill(sid) == s, 60 * 5); await frames(10);
                        dik = hud.SkillKeyScripted(sid);
                        GD.Print($"live: combat climbcast: window {(open ? "open" : "refused")}, {sid} dropped on quick slot {s}: {dropped}, key 0x{dik:x}");
                    }
                    for (int e = 0; e < 3 && hud.SkillBookShown; e++) { hud.EscScripted(); await frames(60); }
                }
                int slot = hud.QuickSlotOfSkill(sid);
                GD.Print($"live: combat climbcast: skill {sid} on quick slot {slot}, key 0x{dik:x}, the bar shows {hud.QuickSlotShownSkill(slot)}");
                Check($"climbcast: skill {sid} on a key bound quick slot ({slot}, key 0x{dik:x})", dik != 0 && slot >= 0);
                // the bottom segments: no usable segment of the same kind under them within a span
                var all = pc.Climbs.All.Where(c => c.Usable).ToList();
                bool Bottom(Movement.Climbables.Climb c) => !all.Any(d => d != c && d.IsRope == c.IsRope && d.Base.Y < c.Base.Y - 1 &&
                    d.Base.Y > c.Base.Y - Movement.MoveConfig.LadderSpan - 10 && new Vector2(d.Base.X - c.Base.X, d.Base.Z - c.Base.Z).Length() < 10);
                async Task<bool> Take(Movement.Climbables.Climb c)
                {
                    var want = c.IsRope ? Player.MoveState.Rope : Player.MoveState.Ladder;
                    hud.DriveScripted(Vector2.Zero, false); pc.JumpHeld = false;
                    if (new Vector2(pc.GlobalPosition.X - c.Base.X, pc.GlobalPosition.Z - c.Base.Z).Length() > 30)
                    {
                        var m = FieldPortals.ToMs2(c.Base);
                        hud.SubmitChatLine($"/coord {m.X:0} {m.Y:0} {m.Z + 30:0} -f");
                        await until(() => new Vector2(pc.GlobalPosition.X - c.Base.X, pc.GlobalPosition.Z - c.Base.Z).Length() < 40, 60 * 4);
                        await frames(60);
                    }
                    float feet = pc.GlobalPosition.Y;
                    if (feet < c.Base.Y - 85 || feet > c.Base.Y + 60) { GD.Print($"live: combat climbcast: {c.Name} base {FieldPortals.ToMs2(c.Base)}: feet at {At()}, no ground under it"); return false; }
                    await frames(2);
                    hud.DriveScripted(new Vector2(0, 1), false);
                    await until(() => pc.State == want, 20);
                    if (pc.State != want) { hud.DriveScripted(Vector2.Zero, false); GD.Print($"live: combat climbcast: {c.Name} not taken, at {At()}"); return false; }
                    await frames(15);     // the take, then a short climb step up with the key held (a short stack tops out)
                    hud.DriveScripted(Vector2.Zero, false);
                    await frames(20);
                    if (pc.State != want) GD.Print($"live: combat climbcast: {c.Name} taken, then left at {At()}");
                    return pc.State == want;
                }
                foreach (bool rope in new[] { false, true })
                {
                    string kind = rope ? "rope" : "ladder";
                    int wantState = rope ? 9 : 8;
                    var here = pc.GlobalPosition;
                    var cands = all.Where(c => c.IsRope == rope && Bottom(c)).OrderBy(c => (c.Base - here).Length()).Take(8).ToList();
                    Movement.Climbables.Climb on = null;
                    foreach (var c in cands) if (await Take(c)) { on = c; break; }
                    Check($"climbcast: a {kind} taken ({cands.Count} bottom segments tried in order, {all.Count(c => c.IsRope == rope)} usable), {(on == null ? "none" : $"{on.Name} at {FieldPortals.ToMs2(on.Base)}")}, at {At()}", on != null);
                    if (on == null) continue;
                    foreach (string route in new[] { "key", "slot" })
                    {
                        if (route == "slot" && State() != wantState && !await Take(on)) { Check($"climbcast: the {kind} taken again", false); break; }
                        await until(() => !Cooling(), 60 * 20);
                        int st0 = State(), sent0 = live.CastsSent;
                        Shot($"climbcast_{kind}_{route}_before.png");
                        string how = route == "key" ? $"key press {hud.CastKeyScripted(dik)?.ToString() ?? "no skill"}" : $"slot click {hud.QuickSlotClickScripted(slot)}";
                        await frames(2);
                        int st1 = State(); var mv1 = pc.State; var at1 = At();
                        await frames(13);
                        Shot($"climbcast_{kind}_{route}.png");
                        int st2 = State(); var mv2 = pc.State;
                        Check($"climbcast: on the {kind} (state 0x{st0:x}) the {how}: {live.CastsSent - sent0} sends, 2 frames later state 0x{st1:x}, move {mv1}, at {at1}, 15 frames later state 0x{st2:x}, move {mv2}: refused, still on the {kind} as the client",
                            st0 == wantState && live.CastsSent == sent0 && st1 == wantState && st2 == wantState && mv1 == (rope ? Player.MoveState.Rope : Player.MoveState.Ladder) && mv2 == mv1);
                        GD.Print($"live: combat climbcast: after the {route} cast {At()}");
                    }
                    // taken again, left, then the cast at once on the ground
                    if (State() != wantState && !await Take(on)) { Check($"climbcast: the {kind} taken again to step off", false); continue; }
                    hud.DriveScripted(new Vector2(0, -1), false);
                    await until(() => !OnIt(pc), 60 * 4);
                    hud.DriveScripted(Vector2.Zero, false);
                    string leftBy = "down key";
                    if (OnIt(pc)) { leftBy = "jump"; pc.JumpHeld = true; await frames(3); pc.JumpHeld = false; await until(() => !OnIt(pc), 60 * 2); }
                    await until(() => pc.State is Player.MoveState.Idle or Player.MoveState.Walk, 60 * 3);
                    await until(() => !Cooling(), 60 * 20);
                    int off = State(), sent1 = live.CastsSent;
                    string offAt = At();
                    bool req = hud.CastSkillScripted(sid);
                    await frames(15);
                    Shot($"climbcast_{kind}_off.png");
                    Check($"climbcast: off the {kind} by the {leftBy} (state 0x{off:x}, at {offAt}), the cast at once: {(req ? "not refused" : "refused")}, {live.CastsSent - sent1} sends",
                        off != wantState && req && live.CastsSent == sent1 + 1);
                    await until(() => State() != 0x10, 60 * 6); await frames(60);
                }
                hud.DriveEnd();
                continue;
            }
            // climbedge[:<skill id>]: the climb skill (action 0x1d, 20000011 by default) cast on a cube edge to climb down with
            // no wall ahead. MyPC::FUN_141527650 (mypc.cpp:1931-1972) lets it through on PC::FUN_14165b500(1) or (2); (2) is the
            // edge test (pc.cpp:3884-3955). The cube tops near the pc are searched for a spot and facing where the edge test
            // passes and the wall test does not; the pc is put there by the GM coordinate warp, turned, and the skill cast: sent,
            // the pc snapped off the edge and climbing down. Then on the middle of the same cube top (neither test passes):
            // refused, no send.
            if (step.StartsWith("climbedge"))
            {
                uint sid = step.Length > 10 ? uint.Parse(step[10..]) : 20000011u;
                var pc = live.player;
                if (pc == null || !GodotObject.IsInstanceValid(pc) || pc.Cubes == null) continue;
                string At() => $"{FieldPortals.ToMs2(pc.GlobalPosition)}, state 0x{live.OwnCurStateIdNow:x}, move {pc.State}";
                const float cell = Movement.MoveConfig.CubeSize, half = cell / 2;
                var home = Movement.CubeGrid.Ms2(pc.GlobalPosition);
                (Vector3 Feet, float Rot, Vector3 Middle)? found = null;
                int tried = 0;
                var tops = pc.Cubes.All.Where(e => pc.Cubes.Neighbour(e.Key, 0, 0, 1) == null && pc.Cubes.Neighbour(e.Key, 0, 0, 2) == null)
                    .Select(e => new Vector3(e.Value.X, e.Value.Y, e.Value.Z)).OrderBy(p => (p - home).LengthSquared()).Take(3000).ToList();
                var keep = pc.GlobalPosition;
                foreach (var b in tops)
                {
                    // 20 inside the -Y face and the -X face, at the middle and 30 to either side; each of the four facings
                    foreach (var off in new[] { new Vector3(0, -half + 20, 0), new Vector3(30, -half + 20, 0), new Vector3(-30, -half + 20, 0),
                                                new Vector3(-half + 20, 0, 0), new Vector3(-half + 20, 30, 0), new Vector3(-half + 20, -30, 0) })
                    {
                        var f = b + off + new Vector3(0, 0, cell);
                        foreach (float rot in new[] { 0f, 90f, 180f, 270f })
                        {
                            tried++;
                            pc.GlobalPosition = new Vector3(f.X, f.Z, -f.Y);
                            pc.SetRotZ(rot);
                            if (pc.ClimbDownEdge() && !pc.ClimbTargetAhead) { found = (f, rot, b + new Vector3(0, 0, cell)); break; }
                        }
                        if (found != null) break;
                    }
                    if (found != null) break;
                    if (tried % 2400 == 0) { pc.GlobalPosition = keep; await frames(1); keep = pc.GlobalPosition; }
                }
                pc.GlobalPosition = keep;
                Check($"climbedge: a cube edge to climb down with no wall ahead ({tops.Count} cube tops, {tried} spot/facings tried): {(found is { } q ? $"feet {q.Feet}, facing {q.Rot}" : "none")}", found != null);
                if (found is not { } e0) continue;
                float Cool() => live.Cooltimes.Remain(sid, false, (uint)CastTick());
                async Task<(bool Req, int Sends, bool Edge, bool Wall, string At, float CoolBefore, float CoolAfter)> CastAt(Vector3 feet, float rot)
                {
                    hud.DriveScripted(Vector2.Zero, false);
                    hud.SubmitChatLine($"/coord {feet.X:0} {feet.Y:0} {feet.Z + 5:0} -f");
                    var g = new Vector3(feet.X, feet.Z, -feet.Y);
                    await until(() => new Vector2(pc.GlobalPosition.X - g.X, pc.GlobalPosition.Z - g.Z).Length() < 5 && pc.State == Player.MoveState.Idle, 60 * 5);
                    await frames(30);
                    pc.SetRotZ(rot);
                    await frames(2);
                    bool edge = pc.ClimbDownEdge(), wall = pc.ClimbTargetAhead;
                    string at = At();
                    int sent0 = live.CastsSent;
                    float coolBefore = Cool();
                    bool req = hud.CastSkillScripted(sid);
                    float coolAfter = Cool();
                    await frames(15);
                    return (req, live.CastsSent - sent0, edge, wall, at, coolBefore, coolAfter);
                }
                // on the edge: the cast, then the gate's snap (pc.cpp:3946-3952) and StateClimb TakeDown (stateskill.cpp:2059,
                // state.cpp:1048-1051); the down key held from the cast on climbs on down from Hang (DownLand, then Idle).
                // Shots: standing, the snap, the take down, the end
                float coolSent = 0f;
                {
                    hud.DriveScripted(Vector2.Zero, false);
                    hud.SubmitChatLine($"/coord {e0.Feet.X:0} {e0.Feet.Y:0} {e0.Feet.Z + 5:0} -f");
                    var g = new Vector3(e0.Feet.X, e0.Feet.Z, -e0.Feet.Y);
                    await until(() => new Vector2(pc.GlobalPosition.X - g.X, pc.GlobalPosition.Z - g.Z).Length() < 5 && pc.State == Player.MoveState.Idle, 60 * 5);
                    await frames(30);
                    pc.SetRotZ(e0.Rot);
                    await frames(2);
                    bool edge = pc.ClimbDownEdge(), wall = pc.ClimbTargetAhead;
                    string at0 = At();
                    var feet0 = pc.GlobalPosition;
                    Shot("climbedge_0_stand.png");
                    int sent0 = live.CastsSent;
                    bool req = hud.CastSkillScripted(sid);
                    coolSent = Cool();
                    var snap = pc.GlobalPosition;
                    var snapState = pc.State;
                    Check($"climbedge: on the edge (edge test {edge}, wall test {wall}, at {at0}) skill {sid}: {(req ? "requested" : "no request")}, {live.CastsSent - sent0} sends: passes as the client",
                        edge && !wall && req && live.CastsSent == sent0 + 1);
                    // the target is the face hit 91 below the feet plus 28 out and 105 up: 20 inside the face, 48 out and 14 up
                    float outBy = new Vector2(snap.X - feet0.X, snap.Z - feet0.Z).Length(), upBy = snap.Y - feet0.Y;
                    Check($"climbedge: the snap from {FieldPortals.ToMs2(feet0)} to {FieldPortals.ToMs2(snap)} ({outBy:0.#} out, {upBy:0.#} up, want 48 and 14), move {snapState}, state 0x{live.OwnCurStateIdNow:x}",
                        Mathf.Abs(outBy - 48) < 2 && Mathf.Abs(upBy - 14) < 2 && snapState == Player.MoveState.Climb);
                    await frames(1);
                    Shot("climbedge_1_snap.png");
                    hud.DriveScripted(new Vector2(0, -1), false);
                    // the lowest point on the wall, from the first frame on (a slow frame can cover the whole take down): below
                    // the wall's foot Down leaves it (a fall when no ground is near). The shot once it is 60 down the wall
                    float lowY = snap.Y;
                    bool OnWall()
                    {
                        if (pc.State != Player.MoveState.Climb) return false;
                        lowY = Mathf.Min(lowY, pc.GlobalPosition.Y);
                        return true;
                    }
                    await until(() => !OnWall() || snap.Y - lowY >= 60, 60 * 6);
                    Shot("climbedge_2_down.png");
                    string atDown = At();
                    await until(() => !OnWall(), 60 * 6);
                    string atOff = At();
                    hud.DriveScripted(Vector2.Zero, false);
                    await until(() => pc.State == Player.MoveState.Idle, 60 * 5);
                    await frames(20);
                    Shot("climbedge_3_end.png");
                    Check($"climbedge: climbed down (in the take down {atDown}; off the wall {atOff}, lowest on it {feet0.Y - lowY:0} below the edge; at the end {At()}): at least 90 down the wall, then off it",
                        feet0.Y - lowY >= 90 && pc.State != Player.MoveState.Climb);
                }
                await frames(120);
                await until(() => Cool() == 0, 60 * 30);   // the edge cast's cooldown over: the middle cast meets only the gate
                var r2 = await CastAt(e0.Middle, e0.Rot);
                Shot("climbedge_middle.png");
                Check($"climbedge: on the middle of the cube top (edge test {r2.Edge}, wall test {r2.Wall}, at {r2.At}) skill {sid}: {r2.Sends} sends: refused as the client",
                    !r2.Edge && !r2.Wall && r2.Sends == 0);
                // UseStateSkill sets *pResult before the gate (stateskill.cpp:2004), so MyPC::vfunc_102 starts the cooldown of a
                // refused state skill too (mypc.cpp:1230): the same cooldown as the sent cast (0 when the data gives the skill none)
                Check($"climbedge: the refused cast's cooldown: {r2.CoolBefore:0.##} s before it (0: refused by the gate, not cooling), {r2.CoolAfter:0.##} s after it, the sent cast's {coolSent:0.##} s: started as the client",
                    r2.CoolBefore == 0 && Mathf.Abs(r2.CoolAfter - coolSent) < 0.1f);
                hud.DriveEnd();
                continue;
            }
            // climbwall:<skill id>: a sequence skill cast high on a cube climb wall: refused. FUN_141769b70 refuses one while
            // PCBase::vfunc_99(0) holds (skillslot.cpp:3031-3033), the fall timer past 100 ms with the ground more than 30
            // below (pcbase.cpp:2544-2556), and the climb's moves run that timer (StateClimb::MoveByPhase, state.cpp:1433-1491).
            // The cubes near the pc are searched for a wall 6 cubes high at MS2 +Y or +X of an empty column with a floor (the
            // directions PC::FUN_14165b500(1) casts along); the pc is put on that floor by the GM coordinate warp, runs and
            // jumps into the wall, climbs up with the up key, and casts.
            if (step.StartsWith("climbwall:"))
            {
                uint sid = uint.Parse(step[10..]);
                var pc = live.player;
                if (pc == null || !GodotObject.IsInstanceValid(pc) || pc.Cubes == null) continue;
                string At() => $"{FieldPortals.ToMs2(pc.GlobalPosition)}, state 0x{live.OwnCurStateIdNow:x}, move {pc.State}";
                const float cell = Movement.MoveConfig.CubeSize;
                var cubes = pc.Cubes;
                var home = Movement.CubeGrid.Ms2(pc.GlobalPosition);
                bool Has((int X, int Y, int Z) k, int dx, int dy, int dz) => cubes.Neighbour(k, dx, dy, dz) != null;
                var walls = new System.Collections.Generic.List<(Vector3 Floor, Vector3 Dir, float Rot)>();
                // the columns between the camera and the pc's column (the camera's MS2 back direction, one cube) open up to 6 high,
                // so the shots show the pc on the wall
                var back = FieldPortals.ToMs2(pc.GlobalPosition) - FieldPortals.ToMs2(pc.GlobalPosition
                    + new Vector3(-Mathf.Sin(pc.CameraYaw), 0, -Mathf.Cos(pc.CameraYaw)));
                double backLen = Math.Sqrt(back.X * back.X + back.Y * back.Y);
                int cx = Math.Abs(back.X) > backLen * 0.38 ? Math.Sign(back.X) : 0;
                int cy = Math.Abs(back.Y) > backLen * 0.38 ? Math.Sign(back.Y) : 0;
                var sideCells = new[] { (cx, 0), (0, cy), (cx, cy) }.Where(c => c != (0, 0)).Distinct().ToArray();
                // the column at (dx, dy) of k: empty (open) or full (!open) from cube from to cube to above k
                bool Open((int X, int Y, int Z) k, int dx, int dy, int from, int to, bool open = true)
                {
                    for (int z = from; z <= to; z++) if (Has(k, dx, dy, z) == open) return false;
                    return true;
                }
                // the line from a point (MS2) to the camera, at the camera's present offset from the pc, crosses no cube
                var cam = hud.GetViewport().GetCamera3D();
                var camOff = cam != null ? cam.GlobalPosition - pc.GlobalPosition : Vector3.Zero;
                GD.Print($"live: combat climbwall: camera offset {camOff:0} (Godot) at the search");
                bool Seen(Vector3 ms2)
                {
                    var gp = new Vector3(ms2.X, ms2.Z, -ms2.Y);
                    for (int i = 1; i <= 60; i++)
                        if (cubes.CubeAt(gp + camOff * (i / 60f)) != null) return false;
                    return true;
                }
                // the pc's feet, middle and head 40 short of the face, on the floor and where the 60 frames of up stop (about
                // 600 above the floor, the wall's top 300 above the hands)
                bool BodySeen(Vector3 near)
                {
                    foreach (float h in new[] { 0f, 600f })
                        foreach (float b in new[] { 30f, 100f, 170f })
                            if (!Seen(near + new Vector3(0, 0, h + b))) return false;
                    return true;
                }
                foreach (var e in cubes.All.OrderBy(e => (new Vector3(e.Value.X, e.Value.Y, e.Value.Z) - home).LengthSquared()))
                {
                    var k = e.Key;
                    if (!Open(k, 0, 0, 1, 5, false)) continue;
                    // the wall at +Y (facing 180) or +X (facing 90) of the column the pc stands in
                    foreach (var (dx, dy, rot) in new[] { (0, -1, 180f), (-1, 0, 90f) })
                    {
                        if (!Open(k, dx, dy, 0, 5) || !Has(k, dx, dy, -1)) continue;
                        if (sideCells.Any(c => !Open(k, dx + c.Item1, dy + c.Item2, 0, 5))) continue;
                        var fk = cubes.Neighbour(k, dx, dy, -1).Value;
                        var fv = cubes.All.First(c => c.Key == fk).Value;
                        var top = new Vector3(fv.X, fv.Y, fv.Z + cell);
                        if (cam == null || !BodySeen(top + new Vector3(-dx, -dy, 0) * (cell / 2 - 40))) continue;
                        walls.Add((top, new Vector3(-dx, -dy, 0), rot));
                        break;
                    }
                    if (walls.Count >= 16) break;
                }
                // the first of them whose floor is not water (a sequence skill is held on water, stateskill.cpp:1813)
                (Vector3 Floor, Vector3 Dir, float Rot)? wallAt = null;
                var feet = Vector3.Zero;
                foreach (var cand in walls)
                {
                    // 30 short of the face (the face is half a cube from the column's middle)
                    feet = cand.Floor + cand.Dir * (cell / 2 - 30);
                    hud.DriveScripted(Vector2.Zero, false); pc.JumpHeld = false;
                    hud.SubmitChatLine($"/coord {feet.X:0} {feet.Y:0} {feet.Z + 5:0} -f");
                    var g = new Vector3(feet.X, feet.Z, -feet.Y);
                    await until(() => new Vector2(pc.GlobalPosition.X - g.X, pc.GlobalPosition.Z - g.Z).Length() < 5
                        && pc.State is Player.MoveState.Idle or Player.MoveState.Swim, 60 * 5);
                    await frames(30);
                    if (pc.OnWater || pc.State == Player.MoveState.Swim || FieldPortals.ToMs2(pc.GlobalPosition).Z < feet.Z - 20) { GD.Print($"live: combat climbwall: floor top {cand.Floor} is water, next"); continue; }
                    // the wall takes a climb (a fluid or prop column does not): PC::FUN_14165b500(1) from the foot, facing it
                    pc.SetRotZ(cand.Rot);
                    await frames(5);
                    if (!pc.ClimbTargetAhead) { GD.Print($"live: combat climbwall: floor top {cand.Floor}, wall toward {cand.Dir}: no climb target ahead, next"); continue; }
                    // the line to the camera again with the camera settled on this spot
                    camOff = cam.GlobalPosition - pc.GlobalPosition;
                    if (!BodySeen(cand.Floor + cand.Dir * (cell / 2 - 40)))
                    { GD.Print($"live: combat climbwall: floor top {cand.Floor}: a cube on the line to the camera (offset {camOff:0}), next"); continue; }
                    wallAt = cand;
                    break;
                }
                Check($"climbwall: a cube wall 6 high with a floor before it, open toward the camera (columns {string.Join(" ", sideCells)}, no cube on the line from the pc to the camera at the foot and 600 up), floor not water, a climb target from the foot ({walls.Count} found): {(wallAt is { } w ? $"floor top {w.Floor}, wall toward {w.Dir}, facing {w.Rot}" : "none")}", wallAt != null);
                if (wallAt is not { } wa) continue;
                pc.SetRotZ(wa.Rot);
                await frames(5);
                var face = wa.Floor + wa.Dir * cell;
                var faceG = new Vector3(face.X, feet.Z, -face.Y);
                hud.DriveTowardScripted(faceG, false);
                var input = pc.Input2;
                GD.Print($"live: combat climbwall: spot feet {feet:0} facing {wa.Rot}, camera yaw {Mathf.RadToDeg(pc.CameraYaw):0.#}, move input toward the wall {input} (x right, y forward), at {At()}");
                Shot("climbwall_base.png");
                // the control: the same skill on the floor is sent, so the refusal on the wall is the wall's
                hud.DriveScripted(Vector2.Zero, false);
                int sentF = live.CastsSent;
                bool reqF = hud.CastSkillScripted(sid);
                await frames(15);
                Check($"climbwall: skill {sid} on the floor before the wall: {(reqF ? "requested" : "no request")}, {live.CastsSent - sentF} sends (the control)", reqF && live.CastsSent - sentF == 1);
                await until(() => !System.Text.RegularExpressions.Regex.IsMatch(hud.CooldownScripted(sid), @"(?<!not )shown \d") && pc.State == Player.MoveState.Idle, 60 * 15);
                await frames(30);
                pc.SetRotZ(wa.Rot);
                await frames(2);
                hud.DriveTowardScripted(faceG, false);
                await frames(4);
                pc.JumpHeld = true;
                await frames(2);
                pc.JumpHeld = false;
                await until(() => { hud.DriveTowardScripted(faceG, false); return pc.State == Player.MoveState.Climb; }, 90);
                bool took = pc.State == Player.MoveState.Climb;
                Check($"climbwall: the jump into the wall takes it (move {pc.State}, at {At()})", took);
                if (!took) { hud.DriveEnd(); continue; }
                hud.DriveScripted(Vector2.Zero, false);
                await frames(60);
                hud.DriveScripted(new Vector2(0, 1), false);
                await frames(60);
                hud.DriveScripted(Vector2.Zero, false);
                await frames(10);
                bool high = pc.State == Player.MoveState.Climb && pc.SwingFalling;
                string atHigh = At();
                Shot("climbwall_high.png");
                int sent0 = live.CastsSent;
                bool req = hud.CastSkillScripted(sid);
                await frames(15);
                Shot("climbwall_cast.png");
                Check($"climbwall: high on the wall (fall test {pc.SwingFalling}, at {atHigh}) skill {sid}: {(req ? "requested" : "no request")}, {live.CastsSent - sent0} sends, after it move {pc.State}: refused as the client",
                    high && live.CastsSent == sent0 && pc.State == Player.MoveState.Climb);
                hud.DriveEnd();
                continue;
            }
            // cast:<skill id>[:<frames to wait after>[:<frame>/<frame>...]]: the own cast, shots before, during and after;
            // more shots at the listed frames after the cast (each past 15 and before the wait's end). With
            // MS2_LIVE_FX_TRACE=1 and a frame list, the shot before and at 15 are left out and each effect the own skill
            // state keeps is shot two frames later instead (a shot stalls the frame, so timed shots miss a short effect)
            // hitcast:<skill id>:<mob skill id>[:<seconds>]: the nearest mob made to cast its skill at the own player (the server's
            // mob-attack GM command, again each 2 s) until the own player is in the hit state (0xd), at most the seconds (default 20); then the skill is
            // cast as its key would cast it, the answer and the state logged, shots before and 10 and 30 frames after
            if (step.StartsWith("hitcast:"))
            {
                var hp = step[8..].Split(':');
                uint sid = uint.Parse(hp[0]);
                string mobSkill = hp[1];
                int secs = hp.Length > 2 ? int.Parse(hp[2]) : 20;
                var me = live.OwnPlayer;
                bool InHit() => me?.ClientStateId == Ms2.Ui.Skills.HitReaction.StateHit;
                for (int t = 0; t < secs && !InHit(); t += 2)
                {
                    hud.SubmitChatLine($"/mob-attack {mobSkill}");
                    await until(InHit, 120);
                }
                GD.Print($"live: combat {step}: hit state {(InHit() ? "entered" : "not entered")}, state {me?.ClientStateId:x}");
                if (!InHit()) continue;
                Shot($"hitcast{sid}_0.png");
                bool cast = hud.CastSkillScripted(sid);
                GD.Print($"live: combat {step}: {(cast ? "cast" : "refused")} in the hit state; state {me?.ClientStateId:x}, skill {me?.SkillSequence}");
                for (int f = 1; f <= 30; f++)
                {
                    await frames(1);
                    if (f is 10 or 30)
                    {
                        Shot($"hitcast{sid}_f{f}.png");
                        GD.Print($"live: combat {step}: frame {f}: state {me?.ClientStateId:x}, skill {me?.SkillSequence}");
                    }
                }
                continue;
            }
            if (step.StartsWith("cast:"))
            {
                var parts = step[5..].Split(':');
                uint sid = uint.Parse(parts[0]);
                int gap = parts.Length > 1 ? int.Parse(parts[1]) : 165;
                bool onKeep = parts.Length > 2 && TestHooks.Env(Hook.LIVE_FX_TRACE) == "1";
                if (gap > 60 && !onKeep) Shot($"cast{sid}_0.png");
                int kept = 0, keepShotAt = -1, frame = 0;
                void Kept(string fx) { kept++; if (keepShotAt < 0) keepShotAt = frame + 2; }
                if (onKeep) Ui.HudScene.OwnEffectKept += Kept;
                GD.Print($"live: combat {step}: {(hud.CastSkillScripted(sid) ? "cast" : "refused")} at {Time.GetTicksMsec()}");
                var list = parts.Length > 2 ? parts[2].Split('/').Select(int.Parse).Where(f => onKeep || f > 15).ToList() : new List<int>();
                for (; frame < gap; frame++)
                {
                    if (frame == 15 && gap > 60 && !onKeep) Shot($"cast{sid}_1.png");
                    if (frame == keepShotAt) { Shot($"cast{sid}_keep{kept}.png"); keepShotAt = -1; }
                    else if (list.Contains(frame)) Shot($"cast{sid}_f{frame}.png");
                    await frames(1);
                }
                if (onKeep) Ui.HudScene.OwnEffectKept -= Kept;
                continue;
            }
            // equip:<item id>[:2[:<item command options>]]: the item made by the GM item command and put on through the bag's equip action (as equip, with
            // the id in the step instead of MS2_LIVE_COMBAT_WEAPON); :2 a second copy for the other hand (as equip2); the options are
            // added to the item command as written, e.g. "equip:15400293:1:--limit-break 30" for a worn item at limit break level 30
            if (step.StartsWith("equip:"))
            {
                var eq = step[6..].Split(':');
                int item = int.Parse(eq[0]), copies = eq.Length > 1 ? int.Parse(eq[1]) : 1;
                string itemLine = HarnessSteps.ItemLine(item, eq.Length > 2 ? eq[2] : "");
                int Worn() => live.Me.Equips?.Count(e => e.Id == item) ?? 0;
                int had = live.Items.All.Count(e => e.Id == item);
                GD.Print($"live: combat {step}: item {(hud.SubmitChatLine(itemLine) ? "sent" : "no chat window")}");
                await until(() => live.Items.All.Count(e => e.Id == item) > had, 60 * 10); await frames(60);
                Check($"{item} is in the bag", live.Items.All.Any(e => e.Id == item));
                GD.Print($"live: combat {step}: {(hud.EquipScripted(item, copies > 1) || EquipDirect(item, copies > 1) ? "sent" : "not sent")}");
                await until(() => Worn() >= copies, 60 * 10); await frames(60);
                Check($"{item} is worn ({Worn()} of {copies})", Worn() >= copies);
                Shot($"equip{item}.png");
                continue;
            }
            // cooldown:<skill id>: the quick slots' cooldown answer for the skill (HudScene.CooldownScripted), logged
            if (step.StartsWith("movieend:"))      // movieend:<secs>: until the playing cut scene movie has ended (one Esc does not skip), at most that long
            {
                await until(() => !live.Movie.IsPlaying, 60 * int.Parse(step[9..]));
                Check("no cut scene movie plays", !live.Movie.IsPlaying);
                await frames(60);
                continue;
            }
            if (step.StartsWith("learn:"))      // learn:<skill id>[/<skill id>...]: skill points by the GM command, the skill window opened, each learnt with the skills it requires, applied
            {
                var ids = step[6..].Split('/').Select(uint.Parse).ToArray();
                hud.SubmitChatLine("/player skillpoint 30");
                await frames(90);
                bool open = hud.SkillBookOpenScripted();
                await until(() => hud.SkillBookTreeShown, 60 * 10); await frames(60);
                foreach (var id in ids)
                {
                    string got = hud.SkillBookLearnScripted(id);
                    await frames(20);
                    GD.Print($"live: combat {step}: {id}: {got}: {hud.SkillBookSlotState(id) ?? "not in the tree"}");
                }
                GD.Print($"live: combat {step}: window {(open ? "open" : "refused")}, apply {(hud.SkillBookApplyScripted() ? "sent" : "refused")}");
                await frames(60);
                // a job above rank 1 asks first (SkillBookTreeController.ApplySkill, its box's checkboxes preset to the shown
                // job level): both ticked send every rank's skills (OnApplyConfirm rank 0), the preset alone only the shown rank's
                if (Ms2Godot.Ui.MessageBoxLayer.Instance?.Shown == true)
                {
                    Ms2Godot.Ui.MessageBoxLayer.Instance.Tick(0);
                    Ms2Godot.Ui.MessageBoxLayer.Instance.Tick(1);
                    await frames(5);
                    Ms2Godot.Ui.MessageBoxLayer.Instance.Click(0);
                    GD.Print($"live: combat {step}: the apply's box answered OK with both ranks ticked");
                }
                await until(() => !hud.SkillBookWaiting, 60 * 5);
                await frames(60);
                int escs = 0;
                for (; escs < 3 && hud.SkillBookShown; escs++) { hud.EscScripted(); await frames(60); }
                GD.Print($"live: combat {step}: skill window {(hud.SkillBookShown ? "still open" : "closed")} after {escs} Esc press(es)");
                continue;
            }
            if (step == "hudonce")      // the HUD's live player watch counted (HudScene.LiveWatchScripted), one per event and model
            {
                var counts = hud.LiveWatchScripted(out bool once);
                Check($"each live event reaches the HUD once ({counts})", once);
                continue;
            }
            if (step.StartsWith("cooldown:"))
            {
                GD.Print($"live: combat {step}: {hud.CooldownScripted(uint.Parse(step[9..]))}");
                continue;
            }
            if (step.StartsWith("level:"))
            {
                int level = int.Parse(step[6..]);
                GD.Print($"live: combat {step}: {(hud.SubmitChatLine("/player level " + level) ? "sent" : "no chat window")}");
                await until(() => live.Me.User.Level == level, 60 * 20); await frames(60);
                Check($"the character is level {level}", live.Me.User.Level == level);
                continue;
            }
            if (step.StartsWith("store"))      // the bank steps: storeopen, storenpc:<npc id>, storegive:N, storedeposit:N, storewithdraw:N, storemove, storemeso{deposit|withdraw}:N, storesort, storeclose
            {
                int sid = storeItem;
                long Bank() { long n = 0; foreach (var e in live.Storage.All) if (e.Id == sid) n += e.Amount; return n; }
                long Bag() { long n = 0; foreach (var e in live.Items.All) if (e.Id == sid) n += e.Amount; return n; }
                string arg = step.Contains(':') ? step[(step.IndexOf(':') + 1)..] : "";
                string name = step.Contains(':') ? step[..step.IndexOf(':')] : step;
                long bag0 = Bag(), bank0 = Bank(), meso0 = live.Storage.Meso;
                int slots0 = live.Storage.Count;
                switch (name)
                {
                    case "storeopen":
                    {
                        GD.Print("live: combat store: opener not exercised (the play opener does not exist on the scratch server)");
                        GD.Print($"live: combat store open: {(hud.StoreOpenScripted() ? "open" : "not open")}");
                        await until(() => live.Storage.Ready, 60 * 10); await frames(60);
                        Check($"the bank is loaded ({live.Storage.Count} item(s), {live.Storage.Meso} meso)", live.Storage.Ready);
                        Shot("store_open.png");
                        break;
                    }
                    case "storenpc":      // storenpc:<npc id>: the own pc put in front of the field's bank npc (no walk), the action key; the talk without a script opens the bank (CNpc::OpenTalkUi)
                    {
                        int id = int.Parse(arg);
                        var tfc = flow.GetTree().GetFirstNodeInGroup(FieldContents.Group) as FieldContents;
                        FieldNpcs.Placed n = null;
                        await until(() => (n = live.TalkNpcs.FirstOrDefault(x => x.Row.Id == id && Alive(x))) != null, 60 * 30);
                        Check($"{step}: the bank npc in the field (kind {n?.Row.Kind})", n != null);
                        if (n == null || tfc?.Talk == null || live.player == null || !GodotObject.IsInstanceValid(live.player)) break;
                        double yaw = n.Root.Rotation.Y;
                        var front = new Vector3((float)Math.Sin(yaw), 0, (float)Math.Cos(yaw));
                        live.player.GlobalPosition = n.Position + front * 120 + new Vector3(0, 20, 0);
                        live.player.Velocity = Vector3.Zero;
                        live.player.Face(-front);
                        await frames(90);
                        Shot("store_npc_before.png");
                        bool ready0 = live.Storage.Ready;
                        tfc.Talk.ActionKey();
                        await until(() => hud.StoreIsOpen && live.Storage.Ready, 60 * 10); await frames(60);
                        GD.Print($"live: combat store npc {id}: bank ready before {ready0}, talking {live.IsTalking()} (npc object {live.TalkNpcId}), talk window {tfc.Talk.Open}");
                        Check($"the bank npc's talk opened the bank ({live.Storage.Count} item(s), {live.Storage.Meso} meso)", hud.StoreIsOpen && live.Storage.Ready);
                        Check("no talk window over it", !tfc.Talk.Open);
                        Shot("store_npc_open.png");
                        break;
                    }
                    case "storegive":
                    {
                        foreach (var cand in Env(Hook.LIVE_STORE_ITEM, "0").Split(';'))      // the first id the GM item command gives
                        {
                            storeItem = sid = int.Parse(cand); bag0 = Bag();
                            hud.SubmitChatLine($"/item {sid} --amount {arg}");
                            await until(() => Bag() != bag0, 60 * 3); await frames(30);
                            if (Bag() != bag0) break;
                        }
                        Check($"the bag holds the item ({bag0} -> {Bag()})", Bag() == bag0 + long.Parse(arg));
                        break;
                    }
                    case "storedeposit":
                    {
                        int n = int.Parse(arg);
                        var held = live.Items.All.FirstOrDefault(e => e.Id == sid);
                        GD.Print($"live: combat store deposit {n}: {(held != null && hud.StoreDepositScripted(held.Uid, n) ? "sent" : "not sent")}");
                        await until(() => Bank() != bank0, 60 * 10); await frames(60);
                        Check($"the bank holds the deposit ({bank0} -> {Bank()}), the bag lost it ({bag0} -> {Bag()})", Bank() == bank0 + n && Bag() == bag0 - n);
                        Shot("store_deposit.png");
                        break;
                    }
                    case "storewithdraw":
                    {
                        int n = int.Parse(arg);
                        int slot = -1; foreach (var e in live.Storage.All) if (e.Id == sid) { slot = e.InventorySlot; break; }
                        GD.Print($"live: combat store withdraw {n} from slot {slot}: {(slot >= 0 && hud.StoreWithdrawScripted(slot, n) ? "sent" : "not sent")}");
                        await until(() => Bank() != bank0, 60 * 10); await frames(60);
                        Check($"the bank lost the withdrawal ({bank0} -> {Bank()}), the bag has it ({bag0} -> {Bag()})", Bank() == bank0 - n && Bag() == bag0 + n);
                        Shot("store_withdraw.png");
                        break;
                    }
                    case "storemove":      // a bank slot dragged onto the first free one (the merge/split of the bank's own slots)
                    {
                        int from = -1; foreach (var e in live.Storage.All) if (e.Id == sid) { from = e.InventorySlot; break; }
                        int to = live.Storage.EmptySlot();
                        GD.Print($"live: combat store move {from} -> {to}: {(from >= 0 && hud.StoreMoveScripted(from, to) ? "sent" : "not sent")}");
                        await until(() => live.Storage.Slot(to) != null, 60 * 10); await frames(60);
                        Check($"the item moved to bank slot {to}", live.Storage.Slot(to) != null && live.Storage.Slot(from) == null);
                        Shot("store_move.png");
                        break;
                    }
                    case "storemesodeposit":
                    case "storemesowithdraw":
                    {
                        long n = long.Parse(arg); bool dep = name == "storemesodeposit";
                        long wallet0 = hud.WalletMeso;
                        GD.Print($"live: combat store meso {name} {n}: {(hud.StoreMesoScripted(dep, n) ? "sent" : "not sent")}");
                        await until(() => live.Storage.Meso != meso0, 60 * 10); await frames(60);
                        long wantBank = dep ? meso0 + n : meso0 - n;
                        Check($"the bank meso is {live.Storage.Meso} (wanted {wantBank})", live.Storage.Meso == wantBank);
                        Check($"the wallet is {hud.WalletMeso} (was {wallet0})", hud.WalletMeso == (dep ? wallet0 - n : wallet0 + n));
                        Shot("store_" + name + ".png");
                        break;
                    }
                    case "storeexpand":      // the expand button (onClickExpandSlot): below the maximum its price box answered yes, the server's extend raises the capacity
                    {
                        int cap0 = live.Storage.Capacity;
                        var shown0 = hud.ShownBoxScripted();
                        GD.Print($"live: combat store expand: {(hud.StoreExpandScripted() ? "pressed" : "not open")}, capacity {cap0}, extended {live.Storage.Extended}");
                        await frames(60);
                        var box = hud.ShownBoxScripted();
                        GD.Print($"live: combat store expand box \"{(box != shown0 ? box?.Msg : null)}\"");
                        Shot("store_expand_box.png");
                        if (box != null && box != shown0) hud.BagBoxAnswerScripted(box, 0, box.Extra);
                        await until(() => live.Storage.Capacity != cap0, 60 * 5); await frames(60);
                        Check($"the bank grew ({cap0} -> {live.Storage.Capacity}, extended {live.Storage.Extended})", live.Storage.Capacity > cap0);
                        Shot("store_expand.png");
                        break;
                    }
                    case "storesort":
                        GD.Print($"live: combat store sort: {(hud.StoreSortScripted() ? "sent" : "not sent")}");
                        await frames(240); Shot("store_sort.png");
                        Check($"the bank still has {live.Storage.Count} item(s) (was {slots0})", live.Storage.Count == slots0);
                        break;
                    case "storeclose":
                    {
                        bool talking0 = live.IsTalking();
                        GD.Print($"live: combat store close: {(hud.StoreCloseScripted() ? "sent" : "not open")}");
                        await frames(120); Shot("store_close.png");
                        GD.Print($"live: combat store close: talking {talking0} -> {live.IsTalking()}, bank open {hud.StoreIsOpen}");
                        break;
                    }
                    default: GD.Print($"live: combat: unknown step {step}"); break;
                }
                continue;
            }
            if (step.StartsWith("bag"))      // the bag steps: baggive:N (MS2_LIVE_BAG_ITEM), bagkeep (MS2_LIVE_BAG_KEEP, one item), bagopen, bagclose, bagsort[:id], bagui, bagdrop:N, bagdestroy, bagexpand[:id], baguse:id[:box|yes|notice], bagselect:id[:row|open], bagtip[:shot], bagyes, bagmove:id, bagmerge:id:N, baggemon:id, baggemoff:id[:drag], bagnamecheck:id:name[:used|rename], baggacha:id[:multi], baglullu:id[:multi], bagtreasure:id[:free]
            {
                string arg = step.Contains(':') ? step[(step.IndexOf(':') + 1)..] : "";
                string name = step.Contains(':') ? step[..step.IndexOf(':')] : step;
                long Count(int id) { long n = 0; foreach (var e in live.Items.All) if (e.Id == id) n += e.Amount; return n; }
                var boxes = new System.Collections.Generic.List<Ms2.Ui.Hud.MessageBoxData>();
                hud.WatchBagBoxes(boxes.Add);
                string Tags() => string.Join(";", boxes.Select(b => b.Extra));
                Ms2.Ui.Hud.MessageBoxData Box(string tag) => boxes.LastOrDefault(b => b.Extra == tag);
                async Task<bool> Pointer(bool overUi)      // the mouse moved over the open bag, or onto the field away from every window
                {
                    var points = new System.Collections.Generic.List<Vector2>();
                    if (overUi) { if (hud.BagScreenPoint() is { } p) points.Add(p); }
                    else points.AddRange(new[] { new Vector2(120, 330), new Vector2(240, 220), new Vector2(400, 420), new Vector2(640, 300) });
                    foreach (var p in points)
                    {
                        Input.WarpMouse(p); await frames(12);
                        if (hud.CursorOverUiNow() == overUi) { GD.Print($"live: combat bag pointer at {p} over the UI {overUi}"); return true; }
                    }
                    return false;
                }
                switch (name)
                {
                    case "bagopen":      // the bag opened as the key does
                        Check("the bag is open", hud.OpenInventoryScripted());
                        await frames(60);
                        break;
                    case "bagclose":      // the bag shut, as its close button does
                        hud.CloseInventoryScripted();
                        await frames(30);
                        break;
                    case "baggive": case "bagkeep":
                    {
                        int id = int.Parse(Env(name == "baggive" ? Hook.LIVE_BAG_ITEM : Hook.LIVE_BAG_KEEP, "0"));
                        long n0 = Count(id);
                        hud.SubmitChatLine(name == "baggive" ? $"/item {id} --amount {arg}" : $"/item {id}");
                        await until(() => Count(id) != n0, 60 * 5); await frames(30);
                        Check($"the bag holds item {id} ({n0} -> {Count(id)})", Count(id) == n0 + (name == "baggive" ? long.Parse(arg) : 1));
                        break;
                    }
                    case "bagsort":      // bagsort[:item id]: the tab of that item, else of MS2_LIVE_BAG_ITEM
                    {
                        int id = arg.Length > 0 ? int.Parse(arg) : int.Parse(Env(Hook.LIVE_BAG_ITEM, "0")); int tab = live.Items.TabOf(id);
                        long n0 = Count(id); int changed = 0;
                        System.Action<long> onChanged = _ => changed++;
                        live.Items.Changed += onChanged;
                        Check($"the bag shows tab {tab}", hud.BagSlotScripted(id, tab) != null);
                        GD.Print($"live: combat bag sort: {(hud.BagSortScripted() ? "clicked" : "not clicked")}");
                        await until(() => changed > 0, 60 * 5); await frames(60);
                        live.Items.Changed -= onChanged;
                        Check($"the server answered the sort of tab {tab} ({changed} change(s)), the item kept ({n0} -> {Count(id)})", changed > 0 && Count(id) == n0);
                        Shot("bag_sort.png");
                        break;
                    }
                    case "bagui":
                    {
                        int id = int.Parse(Env(Hook.LIVE_BAG_ITEM, "0")); long n0 = Count(id);
                        string slot = hud.BagSlotScripted(id, live.Items.TabOf(id));
                        Check("the pointer is over the bag", await Pointer(true));
                        Check($"the drag ended on no slot ({slot})", slot != null && hud.BagDragEndScripted(slot));
                        await frames(120);
                        Check($"over the UI the item returns: no box ({Tags()}), the bag kept it ({n0} -> {Count(id)})", boxes.Count == 0 && Count(id) == n0);
                        break;
                    }
                    case "bagtip":      // bagtip[:<shot name>]: the bag open on the tab of MS2_LIVE_BAG_ITEM, the pointer on its first stack, the tooltip logged and shot
                    {
                        int id = int.Parse(Env(Hook.LIVE_BAG_ITEM, "0"));
                        string slot = hud.BagSlotScripted(id, live.Items.TabOf(id));
                        await frames(30);
                        Check($"the item {id} has a bag slot ({slot}) the pointer reaches", slot != null && await HoverSlot(new[] { name, slot, arg.Length > 0 ? arg : "bagtip" }));
                        break;
                    }
                    case "bagdrop":
                    {
                        int id = int.Parse(Env(Hook.LIVE_BAG_ITEM, "0")); long n0 = Count(id); int n = int.Parse(arg);
                        string slot = hud.BagSlotScripted(id, live.Items.TabOf(id));
                        var held = live.Items.All.FirstOrDefault(e => e.Id == id);
                        Check("the pointer is over the field", await Pointer(false));
                        Check($"the drag ended on no slot ({slot})", slot != null && hud.BagDragEndScripted(slot));
                        await frames(30);
                        var dropBox = Box(Ms2.Ui.Hud.InventoryController.DropBox);
                        if (dropBox == null && Box(Ms2.Ui.Hud.InventoryController.DestroyBox) is { } kept)
                        {
                            // An item that cannot go on the ground asks to be destroyed instead (InventoryController.CanDragOut): the box
                            // is shut with Esc, so the item stays and the next steps find the field clear.
                            GD.Print($"live: combat bag drop {id}: the destroy box instead: {kept.Msg}");
                            Shot("bag_dropbox.png");
                            bool esc = hud.EscScripted();
                            await until(() => Ms2.Ui.Hud.MessageBoxQueue.Current() != kept, 60 * 2); await frames(30);
                            Check($"the destroy box shuts on Esc ({Tags()})", esc && Ms2.Ui.Hud.MessageBoxQueue.Current() != kept);
                            Check($"the bag kept the item ({n0} -> {Count(id)})", Count(id) == n0);
                            break;
                        }
                        Check($"the stack asks in the drop box ({Tags()}), its count {dropBox?.InputDefault}", dropBox != null && dropBox.InputDefault == n0.ToString());
                        Shot("bag_dropbox.png");
                        GD.Print($"live: combat bag drop {n}: {(hud.BagBoxAnswerScripted(dropBox, 0, $"drop,{n}") ? "answered" : "no box")}");
                        await until(() => Count(id) != n0, 60 * 5); await frames(60);
                        Check($"the bag lost the drop ({n0} -> {Count(id)})", Count(id) == n0 - n);
                        Shot("bag_drop.png");
                        break;
                    }
                    case "bagdestroy":
                    {
                        int id = int.Parse(Env(Hook.LIVE_BAG_KEEP, "0")); long n0 = Count(id);
                        string slot = hud.BagSlotScripted(id, live.Items.TabOf(id));
                        var held = live.Items.All.FirstOrDefault(e => e.Id == id);
                        GD.Print($"live: combat bag destroy target {held?.Uid} rule {held?.Transfer.Rule}");
                        Check("the pointer is over the field", await Pointer(false));
                        Check($"the drag ended on no slot ({slot})", slot != null && hud.BagDragEndScripted(slot));
                        await frames(30);
                        var destroyBox = Box(Ms2.Ui.Hud.InventoryController.DestroyBox);
                        Check($"an item that cannot go on the ground asks in the destroy box ({Tags()}): {destroyBox?.Msg}", destroyBox != null);
                        Shot("bag_destroybox.png");
                        GD.Print($"live: combat bag destroy: {(hud.BagBoxAnswerScripted(destroyBox, 0, Ms2.Ui.Hud.InventoryController.DestroyBox) ? "answered" : "no box")}");
                        await until(() => Count(id) != n0, 60 * 5); await frames(60);
                        Check($"the item is gone ({n0} -> {Count(id)})", Count(id) == n0 - (held?.Amount ?? 0));
                        break;
                    }
                    case "bagsearch":      // the search of MS2_LIVE_BAG_ITEM's name in another case, then of a name no item has
                    {
                        int id = int.Parse(Env(Hook.LIVE_BAG_ITEM, "0"));
                        string slot = hud.BagSlotScripted(id, live.Items.TabOf(id));
                        string itemName = hud.BagItemName(slot) ?? "";
                        string query = new string(itemName.Select(ch => ch >= 'a' && ch <= 'z' ? (char)(ch - 32) : ch).ToArray());
                        GD.Print($"live: combat bag search \"{query}\": {(hud.BagSearchScripted(query) ? "searched" : "no dialog")}");
                        await frames(10);
                        var (marked, scroll) = hud.BagSearchState(slot);
                        Check($"the search finds {slot}, marked {marked}, the list at row {scroll}, no box ({Tags()})", slot != null && marked && boxes.Count == 0);
                        Shot("bag_search.png");
                        hud.BagSearchScripted("zzzz");
                        await frames(10);
                        var none = boxes.LastOrDefault();
                        Check($"a name no item has says so: {none?.Msg}", none != null && none.Msg == hud.CommonText(0x937) && !hud.BagSearchState(slot).Marked);
                        GD.Print($"live: combat bag search box: {(hud.BagBoxAnswerScripted(none, 0, none?.Extra ?? "") ? "answered" : "no box")}");
                        await frames(10);
                        break;
                    }
                    case "bagexpand":      // bagexpand[:item id], as bagsort
                    {
                        int id = arg.Length > 0 ? int.Parse(arg) : int.Parse(Env(Hook.LIVE_BAG_ITEM, "0")); int tab = live.Items.TabOf(id);
                        hud.BagSlotScripted(id, tab);
                        long merat0 = hud.WalletMerat;
                        if (merat0 < 390) { hud.SubmitChatLine("/player currency meret 390"); await until(() => hud.WalletMerat >= 390, 60 * 5); await frames(30); }
                        long merat1 = hud.WalletMerat;
                        int extra0 = live.Items.ExtraSlots.TryGetValue(tab, out var e0) ? e0 : 0;
                        GD.Print($"live: combat bag expand tab {tab} (extra {extra0}, merets {merat0} -> {merat1}): {(hud.BagExpandScripted() ? "clicked" : "no dialog")}");
                        await frames(30);
                        var expandBox = Box(Ms2.Ui.Hud.InventoryController.ExpandSlotBox);
                        Check($"the expand asks ({Tags()}): {expandBox?.Msg}", expandBox != null);
                        Shot("bag_expandbox.png");
                        GD.Print($"live: combat bag expand box: {(hud.BagBoxAnswerScripted(expandBox, 0, Ms2.Ui.Hud.InventoryController.ExpandSlotBox) ? "answered" : "no box")}");
                        await until(() => (live.Items.ExtraSlots.TryGetValue(tab, out var e) ? e : 0) != extra0, 60 * 5); await frames(90);
                        int extra1 = live.Items.ExtraSlots.TryGetValue(tab, out var e1) ? e1 : 0;
                        Check($"tab {tab} has 6 more slots ({extra0} -> {extra1})", extra1 == extra0 + 6);
                        Check($"the server took the price ({merat1} -> {hud.WalletMerat})", hud.WalletMerat == merat1 - 390);
                        Shot("bag_expand.png");
                        var done = hud.ShownBoxScripted();      // the answer (mode 0xa): box 0x2a2, closed as its OK closes it
                        Check($"the expand's answer box shows: {done?.Msg}", done != null && done.Msg == hud.CommonText(0x2a2));
                        GD.Print($"live: combat bag expand answer: {(hud.BagBoxAnswerScripted(done, 0, done?.Extra ?? "") ? "answered" : "no box")}");
                        await frames(30);
                        break;
                    }
                    case "baglack":      // baglack[:item id]: the expand with no merets, RequestExpandSlots' meret purchase ask (ShowLackMeratAsk)
                    {
                        int id = arg.Length > 0 ? int.Parse(arg) : int.Parse(Env(Hook.LIVE_BAG_ITEM, "0")); int tab = live.Items.TabOf(id);
                        hud.BagSlotScripted(id, tab);
                        if (hud.WalletMerat > 0) { hud.SubmitChatLine("/player currency meret 0"); await until(() => hud.WalletMerat == 0, 60 * 5); await frames(30); }
                        int extra0 = live.Items.ExtraSlots.TryGetValue(tab, out var e0) ? e0 : 0;
                        GD.Print($"live: combat bag lack tab {tab} (extra {extra0}, merets {hud.WalletMerat}): {(hud.BagExpandScripted() ? "clicked" : "no dialog")}");
                        await frames(30);
                        var confirm = Box(Ms2.Ui.Hud.InventoryController.ExpandSlotBox);      // RequestExpandSlots asks the lack only after the expand's yes
                        Check($"the expand asks first: {confirm?.Msg}", confirm != null);
                        GD.Print($"live: combat bag lack expand box: {(hud.BagBoxAnswerScripted(confirm, 0, Ms2.Ui.Hud.InventoryController.ExpandSlotBox) ? "answered yes" : "no box")}");
                        await frames(30);
                        var ask = hud.ShownBoxScripted();
                        Check($"the expand with no merets asks to charge: {ask?.Msg}", ask != null && ask.Msg == hud.CommonTextScripted("s_err_lack_merat_ask"));
                        Shot("bag_lackmerat.png");
                        GD.Print($"live: combat bag lack box: {(hud.BagBoxAnswerScripted(ask, 1, ask?.Extra ?? "") ? "answered no" : "no box")}");
                        await frames(30);
                        Check($"tab {tab} unchanged ({extra0})", (live.Items.ExtraSlots.TryGetValue(tab, out var e1) ? e1 : 0) == extra0);
                        break;
                    }
                    case "bagyes":      // bagyes: the message box shown now answered with its first button (a bind-on-equip box's yes)
                    {
                        var shown = hud.ShownBoxScripted();
                        GD.Print($"live: combat bag yes \"{shown?.Extra}\": {(hud.BagBoxAnswerScripted(shown, 0, shown?.Extra ?? "") ? "answered" : "no box")}");
                        await frames(30);
                        break;
                    }
                    case "baguse":      // baguse:<item id>[:box|yes|notice]: the item given when missing, its slot double clicked
                    {
                        var parts = arg.Split(':');
                        int id = int.Parse(parts[0]); string expect = parts.Length > 1 ? parts[1] : "box";
                        if (Count(id) == 0) { hud.SubmitChatLine($"/item {id}"); await until(() => Count(id) > 0, 60 * 5); await frames(30); }
                        long n0 = Count(id);
                        var notices = new System.Collections.Generic.List<string>();
                        string slot = hud.BagSlotScripted(id, live.Items.TabOf(id));
                        hud.WatchBagNotices(notices.Add);
                        GD.Print($"live: combat bag use {id} ({slot}, {n0} held): {(hud.BagUseScripted(slot) ? "double clicked" : "no slot")}");
                        await frames(30);
                        hud.WatchBagNotices(null);
                        var shown = boxes.LastOrDefault();
                        GD.Print($"live: combat bag use {id}: boxes [{Tags()}] type {shown?.Type} msg \"{shown?.Msg}\" notices [{string.Join(" | ", notices)}]");
                        Shot($"bag_use_{id}.png");
                        if (expect == "notice")
                        {
                            Check($"item {id}: a notice, no box, the item kept ({n0} -> {Count(id)})", notices.Count > 0 && boxes.Count == 0 && Count(id) == n0);
                            break;
                        }
                        Check($"item {id}: a box ({Tags()}), no notice, the item kept ({n0} -> {Count(id)})", shown != null && notices.Count == 0 && Count(id) == n0);
                        if (expect == "yes")
                        {
                            var extra0 = string.Join(",", live.Items.ExtraSlots.Select(kv => $"{kv.Key}:{kv.Value}"));
                            GD.Print($"live: combat bag use {id} yes: {(hud.BagBoxAnswerScripted(shown, 0, shown?.Extra ?? "") ? "answered" : "no box")}");
                            await until(() => Count(id) != n0, 60 * 5); await frames(60);
                            var extra1 = string.Join(",", live.Items.ExtraSlots.Select(kv => $"{kv.Key}:{kv.Value}"));
                            Check($"item {id} used by the server ({n0} -> {Count(id)}), extra slots [{extra0}] -> [{extra1}]", Count(id) == n0 - 1);
                            Shot($"bag_use_{id}_yes.png");
                            if (hud.ShownBoxScripted() is { } after) { GD.Print($"live: combat bag use {id} answer box \"{after.Msg}\""); hud.BagBoxAnswerScripted(after, 0, after.Extra); }
                        }
                        else
                        {
                            int button = shown?.Extra.Length > 0 ? 1 : 0;      // a tagged ask: its no; an untagged box: its OK
                            GD.Print($"live: combat bag use {id} button {button}: {(hud.BagBoxAnswerScripted(shown, button, shown?.Extra ?? "") ? "answered" : "no box")}");
                            await frames(120);
                            Check($"item {id}: nothing used ({n0} -> {Count(id)})", Count(id) == n0);
                        }
                        await frames(30);
                        break;
                    }
                    case "bagtry":      // bagtry:<item id>: the sweep of item functions; the item given when missing, double clicked; what the client did (box, notice, use request, count) logged and shot, then Esc and a box's last button
                    {
                        int id = int.Parse(arg);
                        if (Count(id) == 0) { hud.SubmitChatLine($"/item {id}"); await until(() => Count(id) > 0, 60 * 5); await frames(30); }
                        long n0 = Count(id);
                        if (n0 == 0) { GD.Print($"live: combat bag try {id}: not given"); Check($"item {id} given", false); break; }
                        var notices = new System.Collections.Generic.List<string>();
                        string sent = null;
                        var send0 = live.Inventory.RequestUse;
                        live.Inventory.RequestUse = (u, a) => { sent = $"\"{a}\""; send0?.Invoke(u, a); };
                        int super0 = live.OwnSuperChatId, superSent0 = live.SuperChatRequestsSent;   // the super chat use goes out on its own packet; the server's answer sets the item
                        int calls0 = live.CashCallsBegun;       // a call item's use is the call state (the bank, the market or the medic arrive at its end)
                        boxes.Clear();
                        var shown0 = hud.ShownBoxScripted();
                        string slot = hud.BagSlotScripted(id, live.Items.TabOf(id));
                        hud.WatchBagNotices(notices.Add);
                        bool clicked = hud.BagUseScripted(slot);
                        await frames(90);
                        hud.WatchBagNotices(null);
                        live.Inventory.RequestUse = send0;
                        if (sent == null && live.SuperChatRequestsSent != superSent0) sent = "super chat";
                        if (sent == null && live.CashCallsBegun != calls0) sent = "cash call";
                        var box = boxes.LastOrDefault() ?? (hud.ShownBoxScripted() is { } b && b != shown0 ? b : null);
                        string fn = hud.ItemFunctionScripted(id);
                        GD.Print($"live: combat bag try {id} {fn}: {(clicked ? "double clicked" : "no slot")}, request {sent ?? "none"}, " +
                            $"box \"{box?.Msg}\" [{box?.Extra}], notices [{string.Join(" | ", notices)}], count {n0} -> {Count(id)}");
                        Shot($"bag_try_{id}.png");
                        if (live.OwnSuperChatId != super0) GD.Print($"live: combat bag try {id} {fn}: super chat selected {live.OwnSuperChatId}");
                        bool answered = box != null || notices.Count > 0 || sent != null || Count(id) != n0 || live.OwnSuperChatId != super0;
                        if (hud.ShownBoxScripted() is { } open && open != shown0) hud.BagBoxAnswerScripted(open, open.Extra.Length > 0 ? 1 : 0, open.Extra);
                        int taken = 0;      // a window the use opened takes an Esc before the bag does
                        for (int i = 0; i < 3; i++) { if (hud.EscScripted()) taken++; await frames(20); }
                        if (!answered && taken >= 2) GD.Print($"live: combat bag try {id} {fn}: a window opened ({taken} Esc taken)");
                        Check($"item {id} {fn}: the client answered (box, notice, request, used or a window)", clicked && (answered || taken >= 2));
                        await frames(30);
                        break;
                    }
                    case "bagselect":   // bagselect:<item id>[:<row>|open]: the select box item given when missing and double clicked, its list checked; a row picked and OK: the box used and the row's reward in the bag; open: closed unpicked
                    {
                        var parts = arg.Split(':');
                        int id = int.Parse(parts[0]); string what = parts.Length > 1 ? parts[1] : "0";
                        if (Count(id) == 0) { hud.SubmitChatLine($"/item {id}"); await until(() => Count(id) > 0, 60 * 5); await frames(30); }
                        long n0 = Count(id);
                        string slot = hud.BagSlotScripted(id, live.Items.TabOf(id));
                        GD.Print($"live: combat bag select {id} ({slot}, {n0} held): {(hud.BagUseScripted(slot) ? "double clicked" : "no slot")}");
                        await until(() => hud.SelectItemBoxScripted() != null, 60 * 5); await frames(30);
                        var open = hud.SelectItemBoxScripted();
                        GD.Print($"live: combat bag select {id}: picks {open?.Picks} box {open?.Box}, rows [{string.Join(",", open?.Rewards.Select(e => e.ItemId) ?? Enumerable.Empty<int>())}]");
                        Shot($"bag_select_{id}.png");
                        Check($"item {id}: the select dialog lists box {open?.Box} ({open?.Rewards.Count} rows)", open is { Rewards.Count: > 0 });
                        if (open is not { } o || o.Rewards.Count == 0) { hud.SelectItemBoxCloseScripted(); break; }
                        if (what == "open")
                        {
                            hud.SelectItemBoxCloseScripted();
                            await frames(60);
                            Check($"item {id}: closed unpicked, nothing used ({n0} -> {Count(id)})", hud.SelectItemBoxScripted() == null && Count(id) == n0);
                            break;
                        }
                        int row = Math.Min(int.Parse(what), o.Rewards.Count - 1);
                        int reward = o.Rewards[row].ItemId; long r0 = Count(reward);
                        GD.Print($"live: combat bag select {id} row {row} ({reward}): {(hud.SelectItemBoxPickScripted(row) ? "picked" : "no row")}, ok {hud.SelectItemBoxOkScripted()}");
                        await until(() => Count(id) != n0 && Count(reward) > r0, 60 * 5); await frames(60);
                        Check($"item {id} used by the server ({n0} -> {Count(id)}), row {row} item {reward} in the bag ({r0} -> {Count(reward)}), the dialog closed",
                            Count(id) == n0 - 1 && Count(reward) > r0 && hud.SelectItemBoxScripted() == null);
                        Shot($"bag_select_{id}_ok.png");
                        break;
                    }
                    case "baggacha":    // baggacha:<item id>[:multi]: the capsules given (1, or 10 for multi), one double clicked, the machine's open: the capsules used by the server and the result bound
                    {
                        var parts = arg.Split(':');
                        int id = int.Parse(parts[0]); bool multi = parts.Length > 1 && parts[1] == "multi"; int need = multi ? 10 : 1;
                        int machine = hud.GachaMachineScripted(id);    // the capsule machine item a GachaCapsuleMachine open also needs held
                        foreach (int give in machine != 0 && machine != id ? new[] { id, machine } : new[] { id })
                            if (Count(give) < need) { long g0 = Count(give); hud.SubmitChatLine($"/item {give} --amount {need - g0}"); await until(() => Count(give) >= need, 60 * 5); await frames(30); }
                        long n0 = Count(id);
                        string slot = hud.BagSlotScripted(id, live.Items.TabOf(id));
                        GD.Print($"live: combat gacha {id} ({slot}, {n0} held): {(hud.BagUseScripted(slot) ? "double clicked" : "no slot")}");
                        await until(() => hud.GachaBoxScripted() != null, 60 * 5); await frames(90);
                        Shot($"gacha_{id}.png");
                        Check($"item {id}: the gacha machine is open (box {hud.GachaBoxScripted()?.Box}), nothing used ({n0} -> {Count(id)})", hud.GachaBoxScripted() is { } g && g.Box == id && Count(id) == n0);
                        if (hud.GachaBoxScripted() == null) break;
                        var notices = new System.Collections.Generic.List<string>();
                        hud.WatchBagNotices(notices.Add);
                        GD.Print($"live: combat gacha {id} {(multi ? "multi" : "single")}: {(hud.GachaBoxOpenScripted(multi) ? "open clicked" : "not open")}");
                        await until(() => hud.GachaBoxScripted() is { Slots: > 0 } || hud.GachaBoxScripted() == null, 60 * 20); await frames(120);
                        hud.WatchBagNotices(null);
                        var after = hud.GachaBoxScripted();
                        GD.Print($"live: combat gacha {id}: sent {after?.Sent} slots {after?.Slots}, boxes [{Tags()}] notices [{string.Join(" | ", notices)}]");
                        Shot($"gacha_{id}_result.png");
                        Check($"item {id}: {need} used by the server ({n0} -> {Count(id)}), the result bound ({after?.Slots} slots), no box or notice",
                              Count(id) == n0 - need && after is { Slots: > 0, Sent: false } && notices.Count == 0);
                        hud.GachaBoxCloseScripted();
                        await frames(60);
                        Check($"item {id}: the machine closed", hud.GachaBoxScripted() == null);
                        break;
                    }
                    case "baglullu":    // baglullu:<item id>[:multi]: the Lullu box item, its keys and boxes given, the item double clicked, the box's open button: a key and a box used per open, the result bound
                    {
                        var parts = arg.Split(':');
                        int id = int.Parse(parts[0]); bool multi = parts.Length > 1 && parts[1] == "multi"; int need = multi ? 10 : 1;
                        var (keyItem, boxItem) = hud.LulluItemsScripted(id);
                        GD.Print($"live: combat lullu {id}: key item {keyItem}, box item {boxItem}");
                        var want = new System.Collections.Generic.Dictionary<int, long> { [id] = 1 };   // an item that is also a key or box: the sum
                        foreach (int give in new[] { keyItem, boxItem }) if (give != 0) want[give] = (want.TryGetValue(give, out long w) && give != id ? w : 0) + need;
                        foreach (var (give, n) in want)
                            if (Count(give) < n) { long g0 = Count(give); hud.SubmitChatLine($"/item {give} --amount {n - g0}"); await until(() => Count(give) >= n, 60 * 5); await frames(30); }
                        long k0 = Count(keyItem), b0 = Count(boxItem);
                        string slot = hud.BagSlotScripted(id, live.Items.TabOf(id));
                        GD.Print($"live: combat lullu {id} ({slot}, keys {k0}, boxes {b0}): {(hud.BagUseScripted(slot) ? "double clicked" : "no slot")}");
                        await until(() => hud.LulluBoxScripted() != null, 60 * 5); await frames(90);
                        Shot($"lullu_{id}.png");
                        Check($"item {id}: the Lullu box is open (box {hud.LulluBoxScripted()?.Box}), nothing used (keys {k0} -> {Count(keyItem)})", hud.LulluBoxScripted() is { } l && l.Box == id && Count(keyItem) == k0);
                        if (hud.LulluBoxScripted() == null) break;
                        var notices = new System.Collections.Generic.List<string>();
                        hud.WatchBagNotices(notices.Add);
                        GD.Print($"live: combat lullu {id} {(multi ? "multi" : "single")}: {(hud.LulluBoxOpenScripted(multi ? 1 : 0) ? "open clicked" : "not open")}");
                        await until(() => hud.LulluBoxScripted() is { Slots: > 0 } || hud.LulluBoxScripted() == null, 60 * 20); await frames(120);
                        hud.WatchBagNotices(null);
                        var after = hud.LulluBoxScripted();
                        GD.Print($"live: combat lullu {id}: sent {after?.Sent} slots {after?.Slots}, keys {k0} -> {Count(keyItem)}, boxes {b0} -> {Count(boxItem)}, boxes [{Tags()}] notices [{string.Join(" | ", notices)}]");
                        Shot($"lullu_{id}_result.png");
                        long keysUsed = k0 - Count(keyItem), boxesUsed = b0 - Count(boxItem);
                        Check($"item {id}: {need} key(s) and box(es) used by the server (keys -{keysUsed}, boxes -{boxesUsed}), the result bound ({after?.Slots} slots)",
                              (keyItem == boxItem ? keysUsed == 2 * need : keysUsed == need && (boxItem == 0 || boxesUsed == need)) && after is { Slots: > 0, Sent: false });
                        hud.LulluBoxCloseScripted();
                        await frames(60);
                        Check($"item {id}: the Lullu box closed", hud.LulluBoxScripted() == null);
                        break;
                    }
                    case "bagtreasure": // bagtreasure:<map item id>[:free]: the map given when missing, the talk's open-dialog action for ItemTreasureMapDialog (as NpcTalk sub 4 raises it), the map picked: its cost; the submit: the appraise (paid: the map used and the item shown; free without the npc's free talk: refused, the map kept); back and closed
                    {
                        var parts = arg.Split(':');
                        int id = int.Parse(parts[0]); bool free = parts.Length > 1 && parts[1] == "free";
                        if (Count(id) == 0) { hud.SubmitChatLine($"/item {id}"); await until(() => Count(id) > 0, 60 * 5); await frames(30); }
                        long n0 = Count(id);
                        long uid = live.Items.All.First(e => e.Id == id).Uid;
                        live.RaiseTalkDialogOpen(Ms2.Ui.Hud.ItemTreasureMapDialogController.Name, free ? Ms2.Ui.Hud.ItemTreasureMapDialogController.FreeArgument : "");
                        live.TalkDialogs.OpenPending();     // no talk window here: the load that flushes the queue is this check's
                        await until(() => hud.TreasureMapScripted() != null, 60 * 5); await frames(90);
                        var tm = hud.TreasureMapScripted();
                        GD.Print($"live: combat treasure map {id} (uid {uid}, {n0} held): state {tm?.State} free {tm?.Free} maps [{string.Join(",", tm?.Maps ?? new())}]");
                        Shot($"treasure_{id}{(free ? "_free" : "")}.png");
                        Check($"item {id}: the treasure map dialog is open (free {tm?.Free}) and lists the map", tm is { } t0 && t0.Free == free && t0.Maps.Contains(uid));
                        if (tm is not { } t1 || !t1.Maps.Contains(uid)) { hud.TreasureMapCloseScripted(); break; }
                        GD.Print($"live: combat treasure map {id}: {(hud.TreasureMapPickScripted(t1.Maps.IndexOf(uid)) ? "picked" : "not open")}");
                        await until(() => hud.TreasureMapScripted() is { Target: > 0 }, 60 * 10); await frames(60);
                        var picked = hud.TreasureMapScripted();
                        GD.Print($"live: combat treasure map {id}: target {picked?.Target} shown {picked?.Shown}");
                        Shot($"treasure_{id}{(free ? "_free" : "")}_cost.png");
                        Check($"item {id}: the server's cost answer shows the map (target {picked?.Target}, shown {picked?.Shown})", picked is { } p1 && p1.Target == uid && p1.Shown == id);
                        if (picked is not { Target: > 0 }) { hud.TreasureMapCloseScripted(); break; }
                        GD.Print($"live: combat treasure map {id}: submit {(hud.TreasureMapSubmitScripted() ? "clicked" : "not open")}, state {hud.TreasureMapScripted()?.State}");
                        await until(() => hud.TreasureMapScripted() is { State: not 1 }, 60 * 15); await frames(90);
                        var done = hud.TreasureMapScripted();
                        GD.Print($"live: combat treasure map {id}: state {done?.State} shown {done?.Shown}, held {n0} -> {Count(id)}");
                        Shot($"treasure_{id}{(free ? "_free" : "")}_result.png");
                        if (free)
                            Check($"item {id}: the free appraise without the npc's free talk is refused: back to the list, the map kept ({n0} -> {Count(id)})",
                                  done is { State: 0, Shown: 0 } && Count(id) == n0);
                        else
                        {
                            Check($"item {id}: appraised: the map used ({n0} -> {Count(id)}), the result item {done?.Shown} shown with the back button",
                                  done is { State: 2 } d2 && d2.Shown != 0 && d2.Shown != id && Count(id) == n0 - 1);
                            hud.TreasureMapSubmitScripted();
                            await frames(60);
                            Check($"item {id}: back to the list (state {hud.TreasureMapScripted()?.State})", hud.TreasureMapScripted() is { State: 0 });
                        }
                        hud.TreasureMapCloseScripted();
                        await frames(60);
                        Check($"item {id}: the treasure map dialog closed", hud.TreasureMapScripted() == null);
                        break;
                    }
                    case "bagnamecheck": // bagnamecheck:<item id>:<name>[:used|rename]: the name change item used, the name sent, the answer's box checked and closed; rename: the confirm's yes, the item used by the server; the name "back" is the login name
                    {
                        var parts = arg.Split(':');
                        int id = int.Parse(parts[0]); string newName = parts[1]; bool expectUsed = parts.Length > 2 && parts[2] == "used";
                        bool rename = parts.Length > 2 && parts[2] == "rename";
                        if (newName == "back") newName = live.Me.User?.Name ?? "";
                        if (Count(id) == 0) { hud.SubmitChatLine($"/item {id}"); await until(() => Count(id) > 0, 60 * 5); await frames(30); }
                        long n0 = Count(id);
                        string slot = hud.BagSlotScripted(id, live.Items.TabOf(id));
                        GD.Print($"live: combat name change {id} ({slot}): {(hud.BagUseScripted(slot) ? "double clicked" : "no slot")}");
                        await frames(30);
                        var input = hud.ShownBoxScripted();
                        Check($"item {id}: the name box (type {input?.Type}, tag {input?.Extra}, input max {input?.InputMaxChars})",
                              input is { Type: 10, Extra: Ms2.Ui.CharNameChange.Tag, InputMaxChars: Ms2.Ui.CharNameChange.MaxLength });
                        if (input == null) break;
                        GD.Print($"live: combat name change {id} \"{newName}\": {(hud.BagBoxAnswerScripted(input, 0, Ms2.Ui.CharNameChange.Tag + "," + newName) ? "answered" : "no box")}");
                        await until(() => hud.ShownBoxScripted() is { } b && b != input, 60 * 5); await frames(30);
                        var answer = hud.ShownBoxScripted();
                        GD.Print($"live: combat name change {id} answer: type {answer?.Type} tag \"{answer?.Extra}\" msg \"{answer?.Msg}\" args [{string.Join(",", answer?.Args ?? new())}]");
                        Shot($"name_change_{id}.png");
                        if (expectUsed)
                            Check($"\"{newName}\" is used: the plain box with the name", answer is { Type: 0, Extra: "" } && answer.Msg.Contains(newName));
                        else
                            Check($"\"{newName}\" is free: the confirm box with the item and the name", answer is { Type: 1, Extra: Ms2.Ui.CharNameChange.ConfirmTag }
                                  && answer.ArgString(1, "") == newName && answer.ArgLong(0, 0) == live.Items.All.First(e => e.Id == id).Uid);
                        if (rename && answer is { Type: 1, Extra: Ms2.Ui.CharNameChange.ConfirmTag })
                        {
                            GD.Print($"live: combat name change {id} \"{newName}\" yes: {(hud.BagBoxAnswerScripted(answer, 0, answer.Extra) ? "answered" : "no box")}");    // HandleConfirmChangeCharNameButton's yes
                            await until(() => Count(id) == n0 - 1 || hud.ShownBoxScripted() is { } r && r != answer, 60 * 5); await frames(60);
                            var refusal = hud.ShownBoxScripted();
                            Shot($"name_change_{id}_done.png");
                            Check($"item {id}: renamed to \"{newName}\", the item used by the server ({n0} -> {Count(id)}), no refusal box (\"{refusal?.Msg}\")",
                                  Count(id) == n0 - 1 && refusal == null);
                            if (refusal != null) hud.BagBoxAnswerScripted(refusal, 0, refusal.Extra);
                            break;
                        }
                        if (answer != null && answer != input) hud.BagBoxAnswerScripted(answer, answer.Type == 0 ? 0 : 1, answer.Extra);    // its OK, or the confirm's no
                        await frames(120);
                        Check($"item {id}: nothing used ({n0} -> {Count(id)})", Count(id) == n0);
                        break;
                    }
                    case "bagmove":      // bagmove:<item id>: the item given when missing, its stack dragged onto the first empty cell of its tab
                    {
                        int id = int.Parse(arg);
                        if (Count(id) == 0) { hud.SubmitChatLine($"/item {id}"); await until(() => Count(id) > 0, 60 * 5); await frames(30); }
                        hud.BagSlotScripted(id, live.Items.TabOf(id));
                        var e = live.Items.All.First(x => x.Id == id);
                        short from = e.InventorySlot; int amount = e.Amount; long total = Count(id);
                        string src = hud.BagSlotOfUidScripted(e.Uid), dst = hud.BagSlotOfUidScripted(0);
                        GD.Print($"live: combat bag move {id} uid {e.Uid} {src} -> {dst}: {(hud.DragEndOnScripted(src, dst) ? "dropped" : "no slot")}");
                        await frames(3);      // drawn, the answer not in yet under an added latency (MS2_LIVE_NET_DELAY_MS)
                        GD.Print($"live: combat bag move sent: {dst} shows uid {hud.BagShownUidScripted(dst)}, {src} shows uid {hud.BagShownUidScripted(src)}, the server's slot {live.Items.Get(e.Uid)?.InventorySlot}");
                        Shot($"bag_move_{id}_sent.png");
                        await until(() => live.Items.Get(e.Uid)?.InventorySlot != from, 60 * 5); await frames(30);
                        Check($"item {id} moved by the server ({src} -> {dst}: slot {from} -> {live.Items.Get(e.Uid)?.InventorySlot}), the stack's count kept ({amount} -> {live.Items.Get(e.Uid)?.Amount}, all {total} -> {Count(id)})",
                              dst != null && hud.BagSlotOfUidScripted(e.Uid) == dst && live.Items.Get(e.Uid)?.Amount == amount && Count(id) == total);
                        Shot($"bag_move_{id}.png");
                        break;
                    }
                    case "bagmerge":      // bagmerge:<item id>:<amount>: the amount given, then the largest stack dragged onto the smallest
                    {
                        var parts = arg.Split(':'); int id = int.Parse(parts[0]); int n = int.Parse(parts[1]);
                        System.Collections.Generic.List<Ms2.Net.Packets.EquipItem> Stacks() => live.Items.All.Where(x => x.Id == id).OrderBy(x => x.Amount).ToList();
                        long n0 = Count(id);
                        hud.SubmitChatLine($"/item {id} --amount {n}");
                        await until(() => Count(id) == n0 + n, 60 * 5); await frames(30);
                        var st = Stacks();
                        GD.Print($"live: combat bag merge {id}: stacks [{string.Join(",", st.Select(x => $"{x.Uid}:{x.Amount}@{x.InventorySlot}"))}]");
                        Check($"item {id} is held in two stacks or more", st.Count >= 2);
                        if (st.Count < 2) break;
                        var small = st[0]; var big = st[^1]; int a0 = small.Amount, b0 = big.Amount; long total = Count(id);
                        hud.BagSlotScripted(id, live.Items.TabOf(id));
                        string src = hud.BagSlotOfUidScripted(big.Uid), dst = hud.BagSlotOfUidScripted(small.Uid);
                        GD.Print($"live: combat bag merge {big.Uid} ({b0}, cell {src}) onto {small.Uid} ({a0}, cell {dst}): {(hud.DragEndOnScripted(src, dst) ? "dropped" : "no slot")}");
                        await until(() => (live.Items.Get(small.Uid)?.Amount ?? 0) != a0, 60 * 5); await frames(30);
                        int a1 = live.Items.Get(small.Uid)?.Amount ?? 0, b1 = live.Items.Get(big.Uid)?.Amount ?? 0;
                        GD.Print($"live: combat bag merge after: {small.Uid} @{live.Items.Get(small.Uid)?.InventorySlot} cell {hud.BagSlotOfUidScripted(small.Uid)}, "
                                 + $"{big.Uid} @{live.Items.Get(big.Uid)?.InventorySlot} cell {hud.BagSlotOfUidScripted(big.Uid)}");
                        Check($"the server stacked them: {small.Uid} {a0} -> {a1}, {big.Uid} {b0} -> {b1}, total {total} -> {Count(id)}",
                              a1 > a0 && b1 < b0 && a1 + b1 == a0 + b0 && Count(id) == total);
                        Shot($"bag_merge_{id}.png");
                        break;
                    }
                    case "baggemon":      // baggemon:<gem id>: the gem given when missing, the character window opened, the gem right clicked in the bag (mode 12)
                    {
                        int id = int.Parse(arg);
                        if (Count(id) == 0) { hud.SubmitChatLine($"/item {id}"); await until(() => Count(id) > 0, 60 * 5); await frames(30); }
                        long n0 = Count(id);
                        Check("the character window is open", hud.OpenCharScripted()); await frames(30);
                        hud.CharGemTabScripted(); await frames(30);
                        string slot = hud.BagSlotScripted(id, live.Items.TabOf(id));
                        GD.Print($"live: combat bag gem on {id} ({slot}): {(hud.BagRightClickScripted(slot) ? "right clicked" : "no slot")}");
                        await frames(30);
                        if (hud.ShownBoxScripted() is { Extra: Ms2.Ui.Hud.MyInfoController.BindOnGemEquipBox } bind)
                        { GD.Print($"live: combat bag gem bind box \"{bind.Msg}\": {(hud.BagBoxAnswerScripted(bind, 0, bind.Extra) ? "yes" : "no box")}"); }
                        await until(() => hud.WornGemSlotScripted(id) != null, 60 * 5); await frames(30);
                        Check($"gem {id} worn ({hud.WornGemSlotScripted(id)}), the bag {n0} -> {Count(id)}", hud.WornGemSlotScripted(id) != null && Count(id) == n0 - 1);
                        Shot($"bag_gem_on_{id}.png");
                        break;
                    }
                    case "baggemoff":      // baggemoff:<gem id>[:drag]: the worn gem's slot right clicked (GemSlot::vfunc_14), or dragged onto an empty bag cell
                    {
                        var parts = arg.Split(':'); int id = int.Parse(parts[0]); bool drag = parts.Length > 1 && parts[1] == "drag";
                        long n0 = Count(id);
                        hud.OpenCharScripted(); hud.CharGemTabScripted(); await frames(30);
                        string gem = hud.WornGemSlotScripted(id);
                        hud.BagSlotScripted(id, live.Items.TabOf(id));
                        string empty = hud.BagSlotOfUidScripted(0);
                        bool done = drag ? hud.DragEndOnScripted(gem, empty) : hud.CharRightClickScripted(gem);
                        GD.Print($"live: combat bag gem off {id} ({gem}{(drag ? " -> " + empty : "")}): {(done ? (drag ? "dropped" : "right clicked") : "no slot")}");
                        await until(() => hud.WornGemSlotScripted(id) == null, 60 * 5); await frames(30);
                        Check($"gem {id} taken off ({hud.WornGemSlotScripted(id) ?? "none worn"}), the bag {n0} -> {Count(id)}", gem != null && hud.WornGemSlotScripted(id) == null && Count(id) == n0 + 1);
                        Shot($"bag_gem_off_{id}.png");
                        break;
                    }
                    default: GD.Print($"live: combat: unknown step {step}"); break;
                }
                hud.WatchBagBoxes(null);
                continue;
            }
            if (step.StartsWith("lock"))      // the item lock steps: lockgive, lockopen, lockselect, lockconfirm, lockcheck, lockunlock, lockclose
            {
                string lname = step;
                switch (lname)
                {
                    case "lockgive":
                    {
                        foreach (var cand in Env(Hook.LIVE_LOCK_ITEM, "0").Split(';'))      // the first id the GM item command gives
                        {
                            lockId = int.Parse(cand);
                            var known = live.Items.All.Select(e => e.Uid).ToHashSet();
                            hud.SubmitChatLine($"/item {lockId}");
                            await until(() => live.Items.All.Any(e => e.Id == lockId && !known.Contains(e.Uid)), 60 * 3); await frames(30);
                            if (live.Items.All.FirstOrDefault(e => e.Id == lockId && !known.Contains(e.Uid)) is { } got) { lockUid = got.Uid; break; }
                        }
                        Check($"the bag holds the item to lock (id {lockId})", lockUid != 0 && live.Items.Get(lockUid) != null);
                        break;
                    }
                    case "lockopen":
                        Check("the lock dialog is open", hud.LockOpenScripted());
                        await frames(90); Shot("lock_open.png");
                        break;
                    case "lockselect":
                    {
                        bool sent = hud.LockSelectScripted(lockUid);
                        GD.Print($"live: combat lock select: {(sent ? "sent" : "not sent")}");
                        await until(() => live.LockBook.Contains(lockUid), 60 * 10); await frames(60);
                        Check("the item is in the lock bag (the server's answer)", live.LockBook.Contains(lockUid));
                        Shot("lock_select.png");
                        break;
                    }
                    case "lockconfirm":
                    {
                        byte state0 = live.Items.Get(lockUid)?.LockState ?? 0; long at0 = live.Items.Get(lockUid)?.UnlockTime ?? 0;
                        GD.Print($"live: combat lock confirm: {(hud.LockConfirmScripted() ? "asked and answered yes" : "no box")}");
                        await until(() => !live.LockBook.Contains(lockUid), 60 * 10); await frames(60);
                        var r = hud.LockRulesScripted(lockUid);
                        GD.Print($"live: combat lock state: {state0} -> {r.State}, unlock time {at0} -> {r.UnlockAt}, server time {r.Now}");
                        Check("the item left the lock bag after the answer", !live.LockBook.Contains(lockUid));
                        Shot("lock_confirm.png");
                        break;
                    }
                    case "lockcheck":
                    {
                        var r = hud.LockRulesScripted(lockUid);
                        GD.Print($"live: combat lock rules: not locked={r.NotLocked} state={r.State} unlock time={r.UnlockAt} server time={r.Now}");
                        Check("the item is locked (a trade, a shop sale and a dismantle are refused by the lock rule)", !r.NotLocked);
                        break;
                    }
                    case "lockfree":
                    {
                        var r = hud.LockRulesScripted(lockUid);
                        GD.Print($"live: combat lock rules: not locked={r.NotLocked} state={r.State} unlock time={r.UnlockAt} server time={r.Now}");
                        Check("the item is free (the lock rule lets it through)", r.NotLocked);
                        break;
                    }
                    case "lockunlock":
                    {
                        Check("the unlock tab is up", hud.LockTabScripted(1));
                        GD.Print($"live: combat lock select (unlock): {(hud.LockSelectScripted(lockUid) ? "sent" : "not sent")}");
                        await until(() => live.LockBook.Contains(lockUid), 60 * 10); await frames(60);
                        Check("the item is in the unlock bag", live.LockBook.Contains(lockUid));
                        GD.Print($"live: combat lock unlock confirm: {(hud.LockConfirmScripted() ? "asked and answered yes" : "no box")}");
                        await until(() => !live.LockBook.Contains(lockUid), 60 * 10); await frames(60);
                        var r = hud.LockRulesScripted(lockUid);
                        GD.Print($"live: combat lock state after the unlock request: {r.State}, unlock time {r.UnlockAt}, server time {r.Now}, wait {r.UnlockAt - r.Now} s");
                        Shot("lock_unlock.png");
                        break;
                    }
                    case "lockclose":
                        hud.LockCloseScripted(); await frames(60); Shot("lock_close.png");
                        break;
                    default: GD.Print($"live: combat: unknown step {step}"); break;
                }
                continue;
            }
            // the item enhancement windows: enhexchange:<scroll>:<made item>, enhextract:<scroll>:<gear>:<made item>,
            // enhsocket:<scroll>:<gear>, enhrepack:<scroll>:<gear>, enhlimit:<gear>, enhtransform:<gear>:<output>, enhselect,
            // enhcreate:<item>, enhmerge:<gear>:<crystal>. Each gives what it needs through the GM item command, opens the window as the player does and logs
            // the server's answer.
            if (step.StartsWith("enh"))
            {
                var a = step.Split(':');
                long Count(int id) { long n = 0; foreach (var e in live.Items.All) if (e.Id == id) n += e.Amount; return n; }
                async Task<long> Give(int id, string extra)
                {
                    // the upstream GMS2 server's item command has no --socket: it rolls the open sockets itself (most often none)
                    if (live.GameProfile.IsGms2) extra = System.Text.RegularExpressions.Regex.Replace(extra, @" --socket \d+", "");
                    var known = live.Items.All.Select(e => e.Uid).ToHashSet();
                    hud.SubmitChatLine($"/item {id}{extra}");
                    await until(() => live.Items.All.Any(e => e.Id == id && !known.Contains(e.Uid)), 60 * 5); await frames(30);
                    long uid = live.Items.All.FirstOrDefault(e => e.Id == id && !known.Contains(e.Uid))?.Uid ?? 0;
                    if (uid == 0) uid = live.Items.All.FirstOrDefault(e => e.Id == id)?.Uid ?? 0;      // a stack the item joined
                    GD.Print($"live: combat {a[0]}: gave {id}{extra} -> uid {uid}");
                    return uid;
                }
                bool Use(int id)
                {
                    string slot = hud.BagSlotScripted(id, live.Items.TabOf(id));
                    bool used = hud.BagUseScripted(slot);
                    GD.Print($"live: combat {a[0]}: use {id} ({slot}): {(used ? "double clicked" : "no slot")}");
                    return used;
                }
                Ms2.Ui.Items.Item Held(long uid) => hud.ItemSocketSystemScripted()?.FindItem(uid);      // the window's own lookup (open only)
                int Locked(long uid) => Held(uid)?.Record?.Socket is { } so ? Ms2.Ui.Items.ItemSocketScroll.LockedSlotCount(so) : -1;
                int GemAt(long uid, int i) => Held(uid)?.Record?.Socket?.Gems is { } gs && i < gs.Count ? gs[i]?.GemId ?? 0 : -1;
                async Task<bool> SocketTab(int tab)
                {
                    if (!hud.ItemSocketSystemOpenScripted()) hud.ItemSocketSystemButtonScripted();
                    await until(() => hud.ItemSocketSystemOpenScripted(), 60 * 5); await frames(30);
                    var sw = hud.ItemSocketSystemScripted();
                    sw?.SelectTab(tab);                                     // root.changeTab(n): the movie's tab, as a tab click
                    await frames(30);
                    GD.Print($"live: combat {a[0]}: socket window open={hud.ItemSocketSystemOpenScripted()} tab {tab}: {(sw != null ? "changeTab" : "no window")}");
                    return hud.ItemSocketSystemOpenScripted();
                }
                async Task AnswerBox(string what)
                {
                    await until(() => hud.ShownBoxScripted() != null, 60 * 3); await frames(20);
                    var box = hud.ShownBoxScripted();
                    GD.Print($"live: combat {a[0]}: {what} box {(box != null ? $"\"{box.Msg}\"" : "none")}");
                    if (box != null) { Shot($"{a[0]}_{what}_box.png"); hud.BagBoxAnswerScripted(box, 0, box.Extra ?? ""); }
                }
                switch (a[0])
                {
                    case "enhsockunlock":      // enhsockunlock:<gear>: the socket window's unlock page: the gear, two copies as the pieces, onClickAction
                    {
                        int gear = int.Parse(a[1]);
                        hud.SubmitChatLine("/player currency meso 50000000"); await frames(60);
                        // the pieces match the source's open socket count (EnableSocketUnlockFunction); the GMS2 server rolls each copy's open
                        // sockets, so it gets six copies and the largest group of one open count gives the source and the pieces
                        var copies = new List<long>();
                        for (int k = live.GameProfile.IsGms2 ? 6 : 3; k > 0; k--) copies.Add(await Give(gear, " --socket 0 --rarity 4"));
                        var group = copies.GroupBy(u => live.Items.Get(u)?.Socket?.Gems.Count ?? -1).OrderByDescending(x => x.Count()).First().ToList();
                        if (group.Count < 3) { Check($"unlock: three copies of {gear} with one open socket count", false); break; }
                        long g0 = group[0], g1 = group[1], g2 = group[2];
                        if (live.GameProfile.IsGms2) await Give(40100001, " --amount 200");   // the GMS2 server takes the fee as crystal fragments (tag CrystalPiece), not meso
                        Check($"unlock: the socket window opened on its unlock page", await SocketTab(2));
                        int l0 = Locked(g0);
                        if (hud.ItemSocketSystemScripted()?.Page is not Ms2.Ui.Hud.SocketUnlockPage page) { Check("unlock: the unlock page is shown", false); break; }
                        int si = page.SourceItems.ToList().FindIndex(i => i.Uid == g0);
                        GD.Print($"live: combat unlock source {g0} row {si} of {page.SourceItems.Count}: {(hud.ItemSocketSystemCallScripted(Ms2.Ui.Hud.SocketUnlockPage.SelectSourceCall, (double)si) ? "raised" : "no window")}");
                        await until(() => page.State == 1 && page.Selected?.Uid == g0, 60 * 5); await frames(30);
                        Check($"unlock: the server's stage answer selected {g0} (state {page.State})", page.State == 1 && page.Selected?.Uid == g0);
                        // the multi-select list's picks: the two copies (the movie's getSelectedList)
                        page.SelectedOverride = () => new List<uint> { (uint)page.IngredientEquips.ToList().FindIndex(i => i.Uid == g1), (uint)page.IngredientEquips.ToList().FindIndex(i => i.Uid == g2) };
                        int pi = page.IngredientEquips.ToList().FindIndex(i => i.Uid == g1);
                        GD.Print($"live: combat unlock piece {g1} row {pi} of {page.IngredientEquips.Count}: {(hud.ItemSocketSystemCallScripted(Ms2.Ui.Hud.SocketUnlockPage.SelectIngredientCall, (double)pi) ? "raised" : "no window")}");
                        await frames(60);
                        Shot("enh_sockunlock_open.png");
                        long meso0 = hud.ItemSocketSystemScripted()?.Meso() ?? -1;
                        GD.Print($"live: combat unlock action: {(hud.ItemSocketSystemCallScripted(Ms2.Ui.Hud.ItemSocketSystemPage.ClickActionCall) ? "raised" : "no window")}");
                        await frames(30);
                        if (hud.ShownBoxScripted() != null) await AnswerBox("confirm");
                        await until(() => Locked(g0) < l0, 60 * 5); await frames(90);
                        GD.Print($"live: combat unlock result: locked {l0} -> {Locked(g0)}, pieces kept {live.Items.Get(g1) != null}/{live.Items.Get(g2) != null}, meso {meso0} -> {hud.ItemSocketSystemScripted()?.Meso()}, state {page.State}");
                        Check($"unlock: a socket of {g0} opened ({l0} -> {Locked(g0)} locked), the pieces taken", Locked(g0) < l0 && live.Items.Get(g1) == null && live.Items.Get(g2) == null);
                        Shot("enh_sockunlock_done.png");
                        page.SelectedOverride = null;
                        hud.ItemSocketSystemCloseScripted(); await frames(30);
                        break;
                    }
                    case "enhgem":      // enhgem:<gear>:<gem>: the put on / off page: the gear, the gem (its box), then the socket's remove (its box)
                    {
                        int gear = int.Parse(a[1]), gem = int.Parse(a[2]);
                        // GMS2: upstream rolls the sockets, so the gear the unlock step opened is taken when the bag has it
                        long g = live.GameProfile.IsGms2 && live.Items.All.FirstOrDefault(e => e.Id == gear && e.Socket?.Gems.Count > 0
                                     && (e.Socket.Gems[0] == null || e.Socket.Gems[0].GemId == 0)) is { } open ? open.Uid : await Give(gear, " --socket 1");
                        await Give(gem, "");
                        long n0 = Count(gem);
                        Check($"gem: the socket window opened on its put on / off page", await SocketTab(1));
                        if (hud.ItemSocketSystemScripted()?.Page is not Ms2.Ui.Hud.GemStoneManagePage page) { Check("gem: the put on / off page is shown", false); break; }
                        int ei = page.Equipment.ToList().FindIndex(i => i.Uid == g);
                        GD.Print($"live: combat gem equipment {g} row {ei} of {page.Equipment.Count}: {(hud.ItemSocketSystemCallScripted(Ms2.Ui.Hud.GemStoneManagePage.SelectEquipmentCall, (double)ei) ? "raised" : "no window")}");
                        await until(() => page.Selected?.Uid == g, 60 * 3); await frames(30);
                        int gi = page.Gems.ToList().FindIndex(i => i.ItemId == gem);
                        Check($"gem: {g} selected, gem {gem} listed (row {gi} of {page.Gems.Count})", page.Selected?.Uid == g && gi >= 0);
                        Shot("enh_gem_open.png");
                        GD.Print($"live: combat gem put on row {gi}: {(hud.ItemSocketSystemCallScripted(Ms2.Ui.Hud.GemStoneManagePage.SelectGemCall, (double)gi) ? "raised" : "no window")}");
                        await AnswerBox("puton");
                        await until(() => GemAt(g, 0) == gem, 60 * 5); await frames(60);
                        GD.Print($"live: combat gem put on result: socket 0 gem {GemAt(g, 0)}, bag {n0} -> {Count(gem)}, page socket {page.Sockets.FirstOrDefault()?.Gem?.ItemId}");
                        bool on = GemAt(g, 0) == gem && Count(gem) == n0 - 1;
                        Check($"gem: {gem} put on {g} socket 0 (the server's op 9), the bag {n0} -> {Count(gem)}", on);
                        Shot("enh_gem_on.png");
                        GD.Print($"live: combat gem remove socket 0: {(hud.ItemSocketSystemCallScripted(Ms2.Ui.Hud.ItemSocketSystemPage.SocketDelCall, 0.0) ? "raised" : "no window")}");
                        await AnswerBox("putoff");
                        await until(() => GemAt(g, 0) == 0, 60 * 5); await frames(60);
                        GD.Print($"live: combat gem remove result: socket 0 gem {GemAt(g, 0)}, bag {Count(gem)}");
                        Check($"gem: socket 0 of {g} emptied (the server's op 11), the gem back ({Count(gem)})", on && GemAt(g, 0) == 0 && Count(gem) == n0);
                        Shot("enh_gem_off.png");
                        hud.ItemSocketSystemCloseScripted(); await frames(30);
                        break;
                    }
                    case "enhgemsetting":      // the worn transparency gem's config button opens the setting; a box flipped; OK sends mode 3; the badge comes back
                    {
                        bool[] Hidden() => live.Me.Gems?.FirstOrDefault(x => x != null && x.GemType == 1)?.GemHidden;
                        Check("gem setting: the config button opened the window", hud.GemConfigScripted(1));
                        await until(() => hud.GemSettingOpenScripted(), 60 * 5); await frames(60);
                        var c = hud.GemSettingScripted();
                        var before = Hidden()?.ToArray() ?? new bool[Ms2.Ui.Hud.GemSettingDialogController.Boxes.Length];
                        GD.Print($"live: combat gem setting open={c != null} slot={c?.Slot} hidden [{string.Join("", before.Select(b => b ? '1' : '0'))}]");
                        Shot("enh_gemsetting_open.png");
                        if (c == null) break;
                        bool cap = c.GetCheckBoxValue("m_cp");
                        if (c.Host?.Child("m_cp") is { } box) c.Host.Set(box, "selected", !cap);                 // the cap box clicked
                        await frames(20);
                        GD.Print($"live: combat gem setting ok: {(hud.GemSettingCallScripted("onOk") ? "raised" : "no window")}");
                        await until(() => Hidden() is { Length: > 0 } h && h[0] != cap, 60 * 5); await frames(60);
                        var after = Hidden() ?? System.Array.Empty<bool>();
                        GD.Print($"live: combat gem setting result: hidden [{string.Join("", after.Select(b => b ? '1' : '0'))}], window open={hud.GemSettingOpenScripted()}");
                        Check($"gem setting: the server's badge carries the cap flag {!cap}", after.Length > 0 && after[0] == !cap);
                        hud.CloseMyInfoScripted(); await frames(30);
                        break;
                    }
                    case "enhlapen":      // enhlapen:<shard|red>: the open quest and level set, the shard given, the bag cell right clicked on the equip page; red: the data's first with a skill above level 1, whose skill must then be at that level
                    {
                        var red = a[1] == "red" ? hud.RedLapenshardScripted() : default;
                        int shard = a[1] == "red" ? red.Id : int.Parse(a[1]);
                        hud.SubmitChatLine("/player level 60"); await frames(60);
                        foreach (var q in new[] { 20002390, 20002391 })      // the command starts a quest the player lacks, a second call completes it
                            for (int k = 0; k < 2; k++) { hud.SubmitChatLine($"/quest {q} --state Completed"); await frames(60); }
                        long u = await Give(shard, "");
                        Check("lapenshard: the window opened", hud.OpenLapenshardScripted());
                        await frames(90);
                        int bare = red.Id != 0 ? hud.OwnSkillLevelScripted(red.Skill) : 0;
                        GD.Print($"live: combat lapenshard equip {u}: {(hud.EquipLapenshardScripted(u) ? "right clicked" : "not in the bag list")}");
                        int Worn() { for (int s = 1; s <= Ms2.Ui.Hud.LapenshardEquipTabPage.Slots; s++) if (hud.WornLapenshardScripted(s) == shard) return s; return 0; }
                        await until(() => Worn() != 0, 60 * 5); await frames(60);
                        GD.Print($"live: combat lapenshard result: worn in slot {Worn()}, bag has it {live.Items.Get(u) != null}");
                        Check($"lapenshard: {shard} worn (slot {Worn()})", Worn() != 0);
                        if (red.Id != 0) Check($"lapenshard: skill {red.Skill} level {bare} -> {hud.OwnSkillLevelScripted(red.Skill)}, the item's {red.Level}", hud.OwnSkillLevelScripted(red.Skill) == red.Level && bare != red.Level);
                        Shot("enh_lapen_on.png");
                        break;
                    }
                    case "enhclear":      // the GM inventory clear of one tab (a test character's full gear tab refuses the gives)
                    {
                        int before = live.Items.All.Count();
                        hud.SubmitChatLine($"/player inventory clear {(a.Length > 1 ? a[1] : "Gear")}");
                        await frames(120);
                        GD.Print($"live: combat {a[0]}: bag items {before} -> {live.Items.All.Count()}");
                        break;
                    }
                    case "enhexchange":      // the use opens the window on the scroll; onOk(1) sends the exchange; the made item arrives
                    {
                        int scroll = int.Parse(a[1]), made = int.Parse(a[2]);
                        await Give(scroll, " --amount 20");
                        long s0 = Count(scroll), m0 = Count(made);
                        Use(scroll);
                        await until(() => hud.ItemExchangeScrollOpenScripted(), 60 * 5); await frames(60);
                        var st = hud.ItemExchangeScrollStateScripted();
                        GD.Print($"live: combat exchange window: open={st.Open} row={st.Row} type={st.Type} target={st.Target} ok={st.Ok}");
                        Check($"exchange scroll {scroll}: the window is open on its row", st.Open && st.Row == scroll);
                        Shot("enh_exchange_open.png");
                        GD.Print($"live: combat exchange ok(1): {(hud.ItemExchangeScrollCallScripted("onOk", "1") ? "raised" : "no window")}");
                        await until(() => Count(made) > m0, 60 * 5); await frames(60);
                        GD.Print($"live: combat exchange result: scrolls {s0} -> {Count(scroll)}, made {made} {m0} -> {Count(made)}");
                        Check($"exchange: item {made} made ({m0} -> {Count(made)}), scrolls taken ({s0} -> {Count(scroll)})", Count(made) > m0 && Count(scroll) < s0);
                        Shot("enh_exchange_done.png");
                        hud.ItemExchangeScrollCloseScripted(); await frames(30);
                        break;
                    }
                    case "enhextract":      // the use opens the window; the gear dropped on it; onOk sends the extraction; the made item arrives
                    {
                        int scroll = int.Parse(a[1]), gear = int.Parse(a[2]), made = int.Parse(a[3]);
                        long g = await Give(gear, ""); await Give(scroll, " --amount 2");
                        long s0 = Count(scroll), m0 = Count(made);
                        Use(scroll);
                        await until(() => hud.ItemExtractionScrollOpenScripted(), 60 * 5); await frames(60);
                        Check($"extraction scroll {scroll}: the window is open", hud.ItemExtractionScrollOpenScripted());
                        GD.Print($"live: combat extraction drop {g}: {(hud.ItemExtractionScrollDropScripted(g) ? "dropped" : "no window")}");
                        await frames(60);
                        var st = hud.ItemExtractionScrollStateScripted();
                        GD.Print($"live: combat extraction window: open={st.Open} scroll={st.Scroll} target={st.Target} made={st.Made}");
                        Check($"extraction: gear {g} on the slot, made item {made} shown", st.Target == g && st.Made == made);
                        Shot("enh_extract_open.png");
                        GD.Print($"live: combat extraction ok: {(hud.ItemExtractionScrollCallScripted("onOk") ? "raised" : "no window")}");
                        // onOk asks first (the scroll is used up): the box's OK sends the extraction
                        await until(() => hud.ShownBoxScripted() != null, 60 * 3); await frames(30);
                        var box = hud.ShownBoxScripted();
                        GD.Print($"live: combat extraction confirm box: {(box != null ? "shown" : "none")}");
                        Shot("enh_extract_confirm.png");
                        if (box != null) hud.BagBoxAnswerScripted(box, 0, box.Extra ?? "");
                        await until(() => Count(made) > m0, 60 * 5); await frames(60);
                        GD.Print($"live: combat extraction result: scrolls {s0} -> {Count(scroll)}, made {made} {m0} -> {Count(made)}, gear kept {live.Items.Get(g) != null}");
                        Check($"extraction: item {made} made ({m0} -> {Count(made)}), a scroll taken ({s0} -> {Count(scroll)})", Count(made) > m0 && Count(scroll) < s0);
                        Shot("enh_extract_done.png");
                        hud.ItemExtractionScrollCloseScripted(); await frames(30);
                        break;
                    }
                    case "enhsocket":      // the use asks the server (type 0 opens the window with the count and chance); the gear dropped; onClickAction
                    {
                        int scroll = int.Parse(a[1]), gear = int.Parse(a[2]);
                        long g = await Give(gear, " --socket 0 --rarity 4"); await Give(scroll, "");   // no socket unlocked: the scroll has one to open; rarity 4: the scroll's rank (epic)
                        long s0 = Count(scroll);
                        Use(scroll);
                        await until(() => hud.ItemSocketScrollOpenScripted(), 60 * 5); await frames(60);
                        var st = hud.ItemSocketScrollStateScripted();
                        GD.Print($"live: combat socket window: open={st.Open} count={st.Count} prob={st.Prob}");
                        Check($"socket scroll {scroll}: the server's type 0 opened the window", st.Open);
                        GD.Print($"live: combat socket drop {g}: {(hud.ItemSocketScrollDropScripted(g) ? "dropped" : "no window")}");
                        await frames(60);
                        st = hud.ItemSocketScrollStateScripted();
                        Check($"socket: gear {g} on the slot", st.Target == g);
                        Shot("enh_socket_open.png");
                        GD.Print($"live: combat socket action: {(hud.ItemSocketScrollCallScripted("onClickAction") ? "raised" : "no window")}");
                        await until(() => Count(scroll) < s0, 60 * 5); await frames(90);
                        GD.Print($"live: combat socket result: scrolls {s0} -> {Count(scroll)}, window open={hud.ItemSocketScrollStateScripted().Open}");
                        Check($"socket: the scroll used ({s0} -> {Count(scroll)})", Count(scroll) < s0);
                        Shot("enh_socket_done.png");
                        hud.ItemSocketScrollCloseScripted(); await frames(30);
                        break;
                    }
                    case "enhrepack":      // the use asks the server (type 0 opens the window); the gear dropped: its check runs on the client
                    {
                        int scroll = int.Parse(a[1]), gear = int.Parse(a[2]);
                        long g = await Give(gear, ""); await Give(scroll, "");
                        Use(scroll);
                        await until(() => hud.ItemRepackingScrollOpenScripted(), 60 * 5); await frames(60);
                        Check($"repacking scroll {scroll}: the server's type 0 opened the window", hud.ItemRepackingScrollOpenScripted());
                        GD.Print($"live: combat repack drop {g}: {(hud.ItemRepackingScrollDropScripted(g) ? "dropped" : "no window")}");
                        await frames(60);
                        GD.Print($"live: combat repack window: target={hud.ItemRepackingScrollStateScripted().Target} (a new item still has its trade count: the check refuses it)");
                        Shot("enh_repack.png");
                        hud.ItemRepackingScrollCloseScripted(); await frames(30);
                        break;
                    }
                    case "enhlimit":      // the inventory's button opens the window; onSelect asks the preview; onEnchant the limit break
                    {
                        int gear = int.Parse(a[1]);
                        long g = await Give(gear, " --enchant 15");
                        // the first step's catalysts (Chaos Onyx, Onyx, Prism Shard, Prism Stone) and the fee's meso
                        foreach (var (cat, n) in new[] { (40100024, 54), (40100023, 3510), (40100055, 64), (40100056, 4) }) await Give(cat, $" --amount {n}");
                        hud.SubmitChatLine("/player currency meso 5000000"); await frames(60);
                        hud.UnlimitedEnchantInventoryScripted();
                        await until(() => hud.UnlimitedEnchantOpenScripted(), 60 * 5); await frames(60);
                        var st = hud.UnlimitedEnchantStateScripted();
                        GD.Print($"live: combat limit break window: open={st.Open} items={st.Items}");
                        Check("limit break: the inventory's button opened the window with the gear listed", st.Open && st.Items > 0);
                        string u = unchecked((ulong)g).ToString(System.Globalization.CultureInfo.InvariantCulture);
                        GD.Print($"live: combat limit break select: {(hud.UnlimitedEnchantCallScripted("onSelect", u) ? "raised" : "no window")}");
                        await until(() => hud.UnlimitedEnchantStateScripted().Target == g, 60 * 5); await frames(60);
                        st = hud.UnlimitedEnchantStateScripted();
                        GD.Print($"live: combat limit break preview: target={st.Target} level={st.PreviewLevel} fee={st.Fee}");
                        Check($"limit break: the server's preview put gear {g} up at level {st.PreviewLevel}", st.Target == g && st.PreviewLevel > 0);
                        Shot("enh_limit_preview.png");
                        int lv0 = live.Items.Get(g)?.LimitBreak.Level ?? -1;
                        GD.Print($"live: combat limit break enchant: {(hud.UnlimitedEnchantCallScripted("onEnchant", u) ? "raised" : "no window")}");
                        await until(() => (live.Items.Get(g)?.LimitBreak.Level ?? -1) != lv0, 60 * 5); await frames(90);
                        GD.Print($"live: combat limit break result: level {lv0} -> {live.Items.Get(g)?.LimitBreak.Level ?? -1}");
                        Check($"limit break: gear {g} level {lv0} -> {live.Items.Get(g)?.LimitBreak.Level ?? -1}", (live.Items.Get(g)?.LimitBreak.Level ?? -1) > lv0);
                        Shot("enh_limit_done.png");
                        hud.UnlimitedEnchantCloseScripted(); await frames(60);
                        GD.Print($"live: combat limit break closed: talking={live.IsTalking()}");
                        Check("limit break: the window's close ended the talk", !live.IsTalking());
                        break;
                    }
                    case "enhtransform":      // the inventory's button opens the window; the first target picked; the submit; the output arrives
                    {
                        int gear = int.Parse(a[1]), output = int.Parse(a[2]);
                        long g = await Give(gear, " --rarity 4 --enchant 3");
                        long o0 = Count(output);
                        hud.EnchantTransformInventoryScripted();
                        await until(() => hud.EnchantTransformOpenScripted(), 60 * 5); await frames(60);
                        var st = hud.EnchantTransformStateScripted();
                        GD.Print($"live: combat transform window: open={st.Open} targets={st.Targets} state={st.State}");
                        Check("transform: the inventory's button opened the window with a target", st.Open && st.Targets > 0);
                        GD.Print($"live: combat transform pick 0: {(hud.EnchantTransformCallScripted("OnSelectTargetItem", 0) ? "raised" : "no window")}");
                        await frames(30);
                        st = hud.EnchantTransformStateScripted();
                        GD.Print($"live: combat transform picked {st.Selected} state={st.State} submit=\"{st.Submit}\"");
                        Shot("enh_transform_pick.png");
                        GD.Print($"live: combat transform submit: {(hud.EnchantTransformCallScripted("OnSubmitTransform") ? "raised" : "no window")}");
                        await until(() => Count(output) > o0, 60 * 5); await frames(90);
                        GD.Print($"live: combat transform result: gear {g} kept {live.Items.Get(g) != null}, output {output} {o0} -> {Count(output)}, state={hud.EnchantTransformStateScripted().State}");
                        Check($"transform: gear {g} taken, output {output} given", live.Items.Get(g) == null && Count(output) > o0);
                        Shot("enh_transform_done.png");
                        hud.EnchantTransformCloseScripted(); await frames(30);
                        break;
                    }
                    case "enhselect":      // the enchant button opens the choice; the exp button begins the npc's talk and opens the enchant window
                    {
                        hud.EnchantSelectToggleScripted();
                        await until(() => hud.EnchantSelectOpenScripted(), 60 * 5); await frames(60);
                        Check("enchant select: the window is open", hud.EnchantSelectOpenScripted());
                        Shot("enh_select.png");
                        GD.Print($"live: combat enchant select exp: {(hud.EnchantSelectClickScripted(2) ? "clicked" : "no window")}");
                        await frames(90);
                        Check("enchant select: the choice closed and the enchant window opened", !hud.EnchantSelectOpenScripted() && hud.ItemEnchantShownScripted());
                        Shot("enh_select_enchant.png");
                        // the exp npc's talk is a talk without an npc (FUN_141b213c0): the item choice's NpcTalk goes out as mode 6
                        // with the npc (uiitemenchantdialog.cpp:747), and the server begins that npc's script 31
                        var (without, npc) = live.EnchantBook.Talk();
                        GD.Print($"live: combat enchant select talk: without npc {without}, npc {npc} (NpcTalk mode {(without ? 6 : 4)})");
                        Check("enchant select: the enchant reports the talk without an npc with the exp npc", without && npc == Ms2.Ui.Hud.EnchantSelectDialogController.ExpNpc);
                        var heldSel = hud.EnchantBagScripted();
                        if (heldSel.Count > 0)
                        {
                            GD.Print($"live: combat enchant select item {heldSel[0]}: {(hud.EnchantSelectScripted(heldSel[0]) ? "sent" : "not sent")}");
                            await until(() => hud.EnchantStateScripted().Selected == heldSel[0] && hud.EnchantStateScripted().Ingredients > 0, 60 * 10); await frames(60);
                            var sts = hud.EnchantStateScripted();
                            Check("enchant select: the server's info for the item chosen in the talk without an npc", sts.Selected == heldSel[0] && sts.Ingredients > 0);
                            Shot("enh_select_item.png");
                        }
                        hud.EnchantCloseScripted(); await frames(30);
                        break;
                    }
                    case "enhmerge":      // enhmerge:<gear>:<crystal>: the inventory's button opens the window; the gear picked (the server's mode 1 lists the crystal), the crystal picked (mode 2 preview), onMerge (mode 5 result); a second merge on the merged gear asks first, the server's mode 4 choice is answered by the new option's radio and the button
                    {
                        int gear = int.Parse(a[1]), crystal = int.Parse(a[2]);
                        long g = await Give(gear, " --rarity 3");
                        long cr = await Give(crystal, " --amount 2");
                        // the meso for two merges; the ingredients follow the gear's rarity (the server's CostMultiplier), so each
                        // round tops them up from the mode 2 preview
                        hud.SubmitChatLine("/player currency meso 5000000"); await frames(60);
                        string U(long uid) => unchecked((ulong)uid).ToString(System.Globalization.CultureInfo.InvariantCulture);
                        void Log(string what)
                        {
                            var m = hud.ItemMergeStateScripted();
                            GD.Print($"live: combat merge {what}: open={m.Open} phase={m.Phase} item={m.Item} material={m.Material} materials=[{string.Join(",", m.Materials ?? System.Array.Empty<long>())}] meso={m.Meso} ingredients={m.Ingredients} merged={m.Merged} bags={hud.ItemMergeBagsScripted()}");
                        }
                        hud.ItemMergeInventoryScripted();
                        await until(() => hud.ItemMergeOpenScripted() && hud.ItemMergeStateScripted().Phase >= 1, 60 * 5); await frames(60);
                        Log("window");
                        Check("merge: the window opened and the server's info answer set phase 1", hud.ItemMergeStateScripted() is { Open: true, Phase: 1 });
                        for (int round = 1; round <= 2; round++)
                        {
                            if (round == 1)
                            {
                                bool tile = hud.ItemMergeClickScripted(g, false);
                                Check($"merge 1: gear {g} has a tile in the merge bag and its click picks it", tile);
                                GD.Print($"live: combat merge pick {g}: {(tile ? "tile clicked" : hud.ItemMergeCallScripted("onMergeItemSelect", U(g)) ? "no tile, raised" : "no window")}");
                            }
                            else
                            {
                                // after the result the merge button resets the movie (onResetDialog) and picks the same gear again
                                await until(() => !hud.ItemMergeBusyScripted(), 60 * 10);
                                GD.Print($"live: combat merge again: {(hud.ItemMergePressScripted() ? "pressed" : "no window")}");
                            }
                            await until(() => hud.ItemMergeStateScripted().Phase == 2, 60 * 5);
                            await until(() => hud.ItemMergeStateScripted().Materials?.Contains(cr) == true, 60 * 5); await frames(60);
                            Log($"round {round} item");
                            var st = hud.ItemMergeStateScripted();
                            Check($"merge {round}: gear {g} picked, the server's mode 1 lists crystal {cr}", st.Item == g && st.Materials.Contains(cr));
                            if (round == 1) Shot("enh_merge_item.png");
                            bool picked = hud.ItemMergeClickScripted(cr, true);
                            Check($"merge {round}: crystal {cr} has a tile in the material bag and its click picks it", picked);
                            GD.Print($"live: combat merge material {cr}: {(picked ? "tile clicked" : hud.ItemMergeCallScripted("onMaterialItemSelect", U(cr)) ? "no tile, raised" : "no window")}");
                            await until(() => hud.ItemMergeStateScripted() is { Phase: 3, Meso: > 0 }, 60 * 5); await frames(60);
                            Log($"round {round} preview");
                            st = hud.ItemMergeStateScripted();
                            Check($"merge {round}: the server's mode 2 preview gave the price ({st.Meso}) and {st.Ingredients} ingredients", st.Material == cr && st.Meso > 0 && st.Ingredients > 0);
                            if (round == 1) Shot("enh_merge_preview.png");
                            foreach (var (id, need) in hud.ItemMergeIngredientsScripted())
                            {
                                long have = Count(id);
                                GD.Print($"live: combat merge ingredient {id}: need {need}, have {have}");
                                if (have < need) await Give(id, $" --amount {need - have}");
                            }
                            long c0 = Count(crystal);
                            GD.Print($"live: combat merge button: {(hud.ItemMergePressScripted() ? "pressed" : "no window")}");
                            if (round == 2)
                            {
                                // the gear holds a merged option: the warn box first; its first button merges, the server answers mode 4
                                await until(() => hud.ShownBoxScripted() != null, 60 * 3); await frames(30);
                                var box = hud.ShownBoxScripted();
                                GD.Print($"live: combat merge warn box: {(box != null ? "shown" : "none")}");
                                Check("merge 2: the merged gear asks first", box != null);
                                Shot("enh_merge_warn.png");
                                if (box != null) hud.BagBoxAnswerScripted(box, 0, box.Extra ?? "");
                                await until(() => hud.ItemMergeStateScripted().Phase == 5, 60 * 3);
                                if (!live.GameProfile.IsGms2)
                                {
                                    await until(() => hud.ItemMergeStateScripted().Phase == 4, 60 * 5);
                                    // the old and new options show when the mold animation ends (the movie's onShowResult clears m_merging)
                                    await until(() => !hud.ItemMergeBusyScripted(), 60 * 10); await frames(30);
                                    Log("choice");
                                    Check($"merge 2: the server's mode 4 put the old and new options up (phase 4), a crystal taken ({c0} -> {Count(crystal)})", hud.ItemMergeStateScripted().Phase == 4 && Count(crystal) < c0);
                                    Shot("enh_merge_choice.png");
                                    // the player's path: the new option's radio, then the button (its doMerge is cleared once the mold is on "show")
                                    bool chose = hud.ItemMergeChooseScripted(true);
                                    GD.Print($"live: combat merge keep new: {(chose && hud.ItemMergePressScripted() ? "radio picked, pressed" : "no window")}");
                                }
                            }
                            await until(() => hud.ItemMergeStateScripted().Phase == 6, 60 * 5); await frames(90);
                            Log($"round {round} result");
                            st = hud.ItemMergeStateScripted();
                            Check($"merge {round}: the server's mode 5 result (phase {st.Phase}), the gear holds a merged option, a crystal taken ({c0} -> {Count(crystal)})", st.Phase == 6 && st.Merged && Count(crystal) < c0);
                            Shot($"enh_merge_result{round}.png");
                        }
                        hud.ItemMergeCloseScripted(); await frames(30);
                        Check("merge: the close button closed it", !hud.ItemMergeOpenScripted());
                        break;
                    }
                    case "enhcreate":      // left Ctrl+O opens the GM create window; a search; the create sends RequestItemCreate; the item arrives
                    {
                        int id = int.Parse(a[1]);
                        long c0 = Count(id);
                        hud.ItemOptionCreateToggleScripted();
                        await until(() => hud.ItemOptionCreateOpenScripted(), 60 * 5); await frames(60);
                        Check("item create: the window is open", hud.ItemOptionCreateOpenScripted());
                        int listed = hud.ItemOptionCreateSearchScripted(id.ToString(System.Globalization.CultureInfo.InvariantCulture));
                        GD.Print($"live: combat item create search {id}: {listed} listed");
                        Check($"item create: the search lists item {id}", listed > 0);
                        await frames(30); Shot("enh_create.png");
                        GD.Print($"live: combat item create: {(hud.ItemOptionCreateScripted(id, 1, 1) ? "raised" : "no window")}");
                        await until(() => Count(id) > c0, 60 * 5); await frames(60);
                        Check($"item create: the server made item {id} ({c0} -> {Count(id)})", Count(id) > c0);
                        hud.ItemOptionCreateToggleScripted(); await frames(30);
                        Check("item create: Ctrl+O again closed it", !hud.ItemOptionCreateOpenScripted());
                        break;
                    }
                    default: GD.Print($"live: combat: unknown step {step}"); break;
                }
                continue;
            }
            if (step.StartsWith("scroll"))      // the enchant scroll steps: scrolluse:<scroll id>, scrollput:<gear id>[:<result code>[:<rarity>]], scrollpress:<level>, scrollwarp:<map>, scrollclose
            {
                string arg = step.Contains(':') ? step[(step.IndexOf(':') + 1)..] : "";
                long Count(int id) { long n = 0; foreach (var e in live.Items.All) if (e.Id == id) n += e.Amount; return n; }
                long UidOf(int id) { foreach (var e in live.Items.All) if (e.Id == id) return e.Uid; return 0; }
                int LevelOf(long uid) => live.Items.Get(uid)?.Enchant?.Level ?? -1;
                var book = live.ScrollBook;
                var notices = new System.Collections.Generic.List<int>();
                void Noticed(int id) => notices.Add(id);
                book.Notice += Noticed;
                try
                {
                    switch (step[..(step.Contains(':') ? step.IndexOf(':') : step.Length)])
                    {
                        case "scrolluse":      // the scroll given when missing and double clicked in the bag: the server's mode 0 opens the window
                        {
                            int id = int.Parse(arg);
                            if (Count(id) == 0) { hud.SubmitChatLine($"/item {id} --amount 2"); await until(() => Count(id) > 0, 60 * 5); await frames(30); }
                            long n0 = Count(id), uid = UidOf(id);
                            string slot = hud.BagSlotScripted(id, live.Items.TabOf(id));
                            GD.Print($"live: combat scroll use {id} ({slot}, {n0} held): {(hud.BagUseScripted(slot) ? "double clicked" : "no slot")}");
                            await until(() => hud.EnchantScrollOpenScripted(), 60 * 5); await frames(90);
                            var st = hud.EnchantScrollStateScripted();
                            GD.Print($"live: combat scroll window: open={st.Open} scroll={st.Scroll} type={st.Type} target={st.Target} levels={book.LevelMin}-{book.LevelMax} types=[{string.Join(",", book.EquipTypes)}] ranks=[{string.Join(",", book.Ranks)}]");
                            Check($"scroll {id}: the window is open on its uid ({uid}), the scroll kept ({n0} -> {Count(id)})", st.Open && st.Scroll == uid && st.Type > 0 && Count(id) == n0);
                            Shot($"scroll_open_{id}.png");
                            break;
                        }
                        case "scrollput":      // the gear given when missing (at its own rank, or the rarity given where the data has no fixed rank) and dropped on the window's slot: a preview, or the answer code given
                        {
                            var parts = arg.Split(':');
                            int id = int.Parse(parts[0]); int code = parts.Length > 1 ? int.Parse(parts[1]) : 0;
                            string rarity = parts.Length > 2 ? " --rarity " + int.Parse(parts[2]) : "";
                            if (Count(id) == 0) { hud.SubmitChatLine($"/item {id}{rarity}"); await until(() => Count(id) > 0, 60 * 5); await frames(30); }
                            long uid = UidOf(id); int lv0 = LevelOf(uid);
                            Check($"gear {id} is in the bag ({uid})", uid != 0);
                            if (uid == 0) break;
                            GD.Print($"live: combat scroll put {id} ({uid}, level {lv0}): {(hud.EnchantScrollDropScripted(id, live.Items.TabOf(id)) ? "dropped" : "no window")}");
                            await until(() => hud.EnchantScrollStateScripted().Slot == uid || notices.Count > 0, 60 * 5); await frames(60);
                            var st = hud.EnchantScrollStateScripted();
                            GD.Print($"live: combat scroll put {id}: slot={st.Slot} open={st.Open} notices [{string.Join(",", notices.Select(n => $"0x{n:x}"))}]");
                            if (code == 0) Check($"gear {id}: the preview put it on the slot, no notice, level kept ({lv0} -> {LevelOf(uid)})", st.Slot == uid && notices.Count == 0 && LevelOf(uid) == lv0);
                            else Check($"gear {id}: answer {code} gives notice 0x{Ms2.Ui.Items.EnchantScrollBook.FirstNotice + code - 1:x}, the slot empty, level kept ({lv0} -> {LevelOf(uid)})",
                                notices.SequenceEqual(new[] { Ms2.Ui.Items.EnchantScrollBook.FirstNotice + code - 1 }) && st.Slot != uid && LevelOf(uid) == lv0);
                            Shot($"scroll_put_{id}{(code == 0 ? "" : "_" + code)}.png");
                            break;
                        }
                        case "scrollpress":      // the enchant button: the server's result 0 stores the item at the level given, the scroll used, the result box shown; its OK closes the window
                        {
                            int level = int.Parse(arg);
                            var st0 = hud.EnchantScrollStateScripted();
                            var scroll = live.Items.Get(st0.Scroll); int scrollId = scroll?.Id ?? 0;
                            long n0 = Count(scrollId); int lv0 = LevelOf(st0.Slot);
                            GD.Print($"live: combat scroll press (item {st0.Slot} level {lv0}, scroll {scrollId} x{n0}): {(hud.EnchantScrollPressScripted() ? "clicked" : "no button")}");
                            await until(() => LevelOf(st0.Slot) != lv0 || notices.Count > 0, 60 * 5); await frames(60);
                            var box = hud.ShownBoxScripted();
                            GD.Print($"live: combat scroll result: level {lv0} -> {LevelOf(st0.Slot)}, scroll {n0} -> {Count(scrollId)}, box \"{box?.Extra}\" notices [{string.Join(",", notices.Select(n => $"0x{n:x}"))}]");
                            Check($"the item is stored at level {level} ({lv0} -> {LevelOf(st0.Slot)}), one scroll used ({n0} -> {Count(scrollId)}), the result box shown",
                                LevelOf(st0.Slot) == level && Count(scrollId) == n0 - 1 && box?.Extra == Ms2.Ui.Hud.EnchantScrollDialogController.ResultTag && notices.Count == 0);
                            Shot("scroll_result.png");
                            GD.Print($"live: combat scroll result OK: {(hud.BagBoxAnswerScripted(box, 0, box?.Extra ?? "") ? "answered" : "no box")}");
                            await until(() => !hud.EnchantScrollStateScripted().Open, 60 * 3); await frames(60);
                            Check("the result box's OK closed the window", !hud.EnchantScrollStateScripted().Open);
                            Shot("scroll_closed.png");
                            break;
                        }
                        // scrollpressclose:<level>: the enchant button, then the window closed before the answer. The client's dialog
                        // object outlives its window (OnEnchantScroll finds it either way, scenestategame.cpp:8084), so FUN_140f3c6c0
                        // still stores the item and shows the result box (uienchantscrolldialog.cpp:276-287); its OK leaves the window closed
                        case "scrollpressclose":
                        {
                            int level = int.Parse(arg);
                            var st0 = hud.EnchantScrollStateScripted();
                            var scroll = live.Items.Get(st0.Scroll); int scrollId = scroll?.Id ?? 0;
                            long n0 = Count(scrollId); int lv0 = LevelOf(st0.Slot);
                            bool pressed = hud.EnchantScrollPressScripted();
                            hud.EnchantScrollCloseScripted();
                            bool closedBefore = !book.IsOpen && !book.SlotRegistered && LevelOf(st0.Slot) == lv0;   // the window's own IsClosed waits for its close animation
                            GD.Print($"live: combat scroll press then close (item {st0.Slot} level {lv0}, scroll {scrollId} x{n0}): {(pressed ? "clicked" : "no button")}, closed before the answer {closedBefore}");
                            await until(() => LevelOf(st0.Slot) != lv0 || notices.Count > 0, 60 * 5); await frames(60);
                            var box = hud.ShownBoxScripted();
                            GD.Print($"live: combat scroll result (window closed): level {lv0} -> {LevelOf(st0.Slot)}, scroll {n0} -> {Count(scrollId)}, box \"{box?.Extra}\" notices [{string.Join(",", notices.Select(n => $"0x{n:x}"))}]");
                            Check($"window closed before the answer ({closedBefore}): the item is stored at level {level} ({lv0} -> {LevelOf(st0.Slot)}), one scroll used ({n0} -> {Count(scrollId)}), the result box shown",
                                pressed && closedBefore && LevelOf(st0.Slot) == level && Count(scrollId) == n0 - 1 && box?.Extra == Ms2.Ui.Hud.EnchantScrollDialogController.ResultTag && notices.Count == 0);
                            Shot("scroll_result_closed.png");
                            GD.Print($"live: combat scroll result OK: {(hud.BagBoxAnswerScripted(box, 0, box?.Extra ?? "") ? "answered" : "no box")}");
                            await frames(60);
                            Check("the result box's OK left the window closed and the book reset", !hud.EnchantScrollStateScripted().Open && !book.IsOpen && !book.SlotRegistered && hud.ShownBoxScripted() == null);
                            break;
                        }
                        // scrollwarp:<map>: a field change with the window open. The client keeps its dialogs over a field move
                        // (WorldService FUN_141bbc580: CUIService FUN_141adc3d0 closes only 0x4f38, uiservice.cpp:1568; FUN_141adb900
                        // only disables the movies, :1215), and so does this port (ChangeField swaps the field under the HUD), so the
                        // window stays open and the next scrolluse updates it
                        case "scrollwarp":
                        {
                            bool open0 = hud.EnchantScrollStateScripted().Open && book.IsOpen;
                            int entered = 0; void Entered(int map, long ms) => entered++;
                            live.FieldEntered += Entered;
                            GD.Print($"live: combat scroll warp {arg} (window open {open0}): {(hud.SubmitChatLine("/warp " + arg) ? "sent" : "no chat window")}");
                            await until(() => entered > 0, 60 * 90); await frames(240);
                            live.FieldEntered -= Entered;
                            if (flow.GetTree().CurrentScene is Ui.HudScene next) hud = next;
                            Check($"scroll warp {arg}: the window was open, the field entered (map {live.CurrentEntry?.MapId}), the window stayed open (book open {book.IsOpen})",
                                open0 && entered > 0 && book.IsOpen && hud.EnchantScrollStateScripted().Open);
                            break;
                        }
                        // scrollrelog: the system menu's character select with the window open, then the same character entered again.
                        // The game UI scene goes (the HUD leaves the tree, its teardown closes the window, vfunc_67) while the session and
                        // its book stay, so the book is closed at character select and the next scrolluse opens the window again
                        // (FUN_140f3b920's OpenDialog only when IsDialogOpen(0x4ee0) is false, uienchantscrolldialog.cpp:199)
                        case "scrollrelog":
                        {
                            bool open0 = hud.EnchantScrollStateScripted().Open && book.IsOpen;
                            long id = live.Me.User?.CharacterId ?? 0;
                            bool listed = false; void Listed() => listed = true;
                            live.CharacterListReturned += Listed;
                            live.SendRequestQuit();
                            GD.Print($"live: combat scroll relog (window open {open0}, character {id}): quit sent");
                            await until(() => listed && flow.Current == GameFlow.State.Lobby, 60 * 60);
                            live.CharacterListReturned -= Listed;
                            bool lobby = listed && flow.Current == GameFlow.State.Lobby;
                            bool closedAtList = !book.IsOpen;
                            await until(() => flow.GetTree().CurrentScene is Ui.CharacterListScene { Controller: { Host.Entity: not null } d } && d.InputOn, 60 * 30);
                            Ui.UiBridge.Raise(Ui.Contracts.UICharacterListDialogContract.Movie, Ui.Contracts.UICharacterListDialogContract.ToHost.OnGameStart, id.ToString(System.Globalization.CultureInfo.InvariantCulture));
                            await until(() => flow.Current == GameFlow.State.Game && flow.GetTree().CurrentScene is Ui.HudScene && live.Me.User?.CharacterId == id && live.OwnPlayer != null, 60 * 90);
                            await frames(240);
                            bool back = flow.GetTree().CurrentScene is Ui.HudScene next && next != hud;
                            if (back) hud = (Ui.HudScene) flow.GetTree().CurrentScene;
                            Check($"scroll relog: the window was open, character select came ({lobby}) with the book closed ({closedAtList}), the character entered again on a new HUD ({back}) with the window closed",
                                open0 && lobby && closedAtList && back && !book.IsOpen && !hud.EnchantScrollStateScripted().Open);
                            break;
                        }
                        case "scrollclose":
                            hud.EnchantScrollCloseScripted(); await frames(60);
                            Check("the scroll window closed", !hud.EnchantScrollStateScripted().Open);
                            break;
                        default: GD.Print($"live: combat: unknown step {step}"); break;
                    }
                }
                finally { book.Notice -= Noticed; }
                continue;
            }
            if (step.StartsWith("rscroll"))      // the Change Attributes scroll steps: rscrolluse:<scroll id>, rscrollput:<gear id>[:<rarity>], rscrollconfirm[:<pick>] (boxes answered yes), rscrollclose
            {
                string arg = step.Contains(':') ? step[(step.IndexOf(':') + 1)..] : "";
                long Count(int id) { long n = 0; foreach (var e in live.Items.All) if (e.Id == id) n += e.Amount; return n; }
                long UidOf(int id) { foreach (var e in live.Items.All) if (e.Id == id) return e.Uid; return 0; }
                string State() { var s = hud.ItemRemakeScrollStateScripted(); return $"open={s.Open} state={s.State} target={s.Target} option={s.Option} options={s.Options} input={s.Input}"; }
                var seen = new System.Collections.Generic.List<string>();
                void Seen(Ms2.Net.Packets.ChangeAttributesScrollPacket p, Maple2.PacketLib.Tools.ByteReader _) => seen.Add($"type {p.Type} uid {p.Uid} flag {p.Flag} code {p.Code}");
                live.ChangeAttributesScrollReceived += Seen;
                try
                {
                    switch (step[..(step.Contains(':') ? step.IndexOf(':') : step.Length)])
                    {
                        case "rscrolluse":      // the scroll given when missing and double clicked in the bag: the server's type 0 opens the window
                        {
                            int id = int.Parse(arg);
                            if (Count(id) == 0) { hud.SubmitChatLine($"/item {id} --amount 2"); await until(() => Count(id) > 0, 60 * 5); await frames(30); }
                            long n0 = Count(id), uid = UidOf(id);
                            string slot = hud.BagSlotScripted(id, live.Items.TabOf(id));
                            GD.Print($"live: combat rscroll use {id} ({slot}, {n0} held): {(hud.BagUseScripted(slot) ? "double clicked" : "no slot")}");
                            await until(() => hud.ItemRemakeScrollOpenScripted(), 60 * 5); await frames(90);
                            GD.Print($"live: combat rscroll window: {State()} packets=[{string.Join("; ", seen)}]");
                            Check($"rscroll {id}: the window is open, the scroll kept ({n0} -> {Count(id)})", hud.ItemRemakeScrollOpenScripted() && Count(id) == n0);
                            Shot($"rscroll_open_{id}.png");
                            break;
                        }
                        case "rscrollput":      // the gear given when missing and dropped on the window's item slot
                        {
                            var parts = arg.Split(':');
                            int id = int.Parse(parts[0]);
                            string rarity = parts.Length > 1 ? " --rarity " + int.Parse(parts[1]) : "";
                            if (Count(id) == 0) { hud.SubmitChatLine($"/item {id}{rarity}"); await until(() => Count(id) > 0, 60 * 5); await frames(30); }
                            long uid = UidOf(id);
                            Check($"gear {id} is in the bag ({uid})", uid != 0);
                            if (uid == 0) break;
                            GD.Print($"live: combat rscroll put {id} ({uid}): {(hud.ItemRemakeScrollDropScripted(uid) ? "dropped" : "no window")}");
                            await frames(60 * 2);
                            GD.Print($"live: combat rscroll window: {State()}");
                            Shot($"rscroll_put_{id}.png");
                            break;
                        }
                        case "rscrollconfirm":  // the confirm button (the pick for the new roll's step), the boxes it asks answered yes
                        {
                            var s0 = hud.ItemRemakeScrollStateScripted();
                            int pick = arg.Length > 0 ? int.Parse(arg) : 0;
                            GD.Print($"live: combat rscroll confirm in state {s0.State} pick {pick}: {(hud.ItemRemakeScrollConfirmScripted(pick) ? "raised" : "no window")}");
                            await frames(60);
                            for (int i = 0; i < 3 && hud.ShownBoxScripted() is { } box; i++)
                            {
                                GD.Print($"live: combat rscroll box \"{box.Msg}\": {(hud.BagBoxAnswerScripted(box, 0, box.Extra ?? "") ? "answered yes" : "no box")}");
                                await frames(60);
                            }
                            await until(() => seen.Count > 0 || hud.ItemRemakeScrollStateScripted().State != s0.State, 60 * 10); await frames(60 * 3);
                            GD.Print($"live: combat rscroll window: {State()} packets=[{string.Join("; ", seen)}]");
                            Shot($"rscroll_confirm_{s0.State}.png");
                            break;
                        }
                        case "rscrollclose":
                            hud.ItemRemakeScrollCloseScripted(); await frames(60);
                            for (int i = 0; i < 2 && hud.ShownBoxScripted() is { } box; i++)
                            {
                                GD.Print($"live: combat rscroll close box \"{box.Msg}\": {(hud.BagBoxAnswerScripted(box, 0, box.Extra ?? "") ? "answered yes" : "no box")}");
                                await frames(60);
                            }
                            Check("the scroll remake window closed", !hud.ItemRemakeScrollStateScripted().Open);
                            Shot("rscroll_close.png");
                            break;
                        default: GD.Print($"live: combat: unknown step {step}"); break;
                    }
                }
                finally { live.ChangeAttributesScrollReceived -= Seen; }
                continue;
            }
            if (step.StartsWith("remake"))      // the Change Attributes steps: remakeopen, remakeput:<gear id>[:<rarity>[:give]], remakepress[:<row to lock>] (none: -1, no lock), remakeapply:new|keep, remakeclose
            {
                string arg = step.Contains(':') ? step[(step.IndexOf(':') + 1)..] : "";
                long Count(int id) { long n = 0; foreach (var e in live.Items.All) if (e.Id == id) n += e.Amount; return n; }
                long UidOf(int id) { foreach (var e in live.Items.All) if (e.Id == id) return e.Uid; return 0; }
                string State() { var s = hud.ItemRemakeStateScripted(); return $"open={s.Open} state={s.State} cur={s.Cur} new={s.New} options={s.Options} locked={s.Locked}"; }
                switch (step[..(step.Contains(':') ? step.IndexOf(':') : step.Length)])
                {
                    case "remakeopen":      // the inventory's button; the open answer (kind 6) unlocks the input
                        GD.Print($"live: combat remake button: {(hud.ItemRemakeButtonScripted() ? "clicked" : "no bag")}");
                        await until(() => hud.ItemRemakeOpenScripted(), 60 * 5); await frames(60 * 3);
                        GD.Print($"live: combat remake window: {State()}");
                        Check("the remake window is open", hud.ItemRemakeOpenScripted());
                        Shot("remake_open.png");
                        break;
                    case "remakeput":       // the gear given when missing (at the rarity given) and picked as the movie's onSelectItem picks it
                    {
                        var parts = arg.Split(':');
                        int id = int.Parse(parts[0]);
                        string rarity = parts.Length > 1 ? " --rarity " + int.Parse(parts[1]) : "";
                        if (Count(id) == 0) { hud.SubmitChatLine($"/item {id}{rarity}"); await until(() => Count(id) > 0, 60 * 5); await frames(30); }
                        long uid = UidOf(id);
                        Check($"gear {id} is in the bag ({uid})", uid != 0);
                        if (uid == 0) break;
                        var costs = new System.Collections.Generic.List<Ms2.Net.Packets.EnchantIngredient>();
                        void Ingredients(Ms2.Net.Packets.ChangeAttributesPacket p, Maple2.PacketLib.Tools.ByteReader _)
                        {
                            if (p.Kind != 4) return;
                            costs.Clear(); costs.AddRange(p.Ingredients);
                            GD.Print($"live: combat remake ingredients: {string.Join(", ", p.Ingredients.Select(g => $"id {g.ItemId} tag 0x{g.Tag:x} x{g.Count}"))}");
                        }
                        live.ChangeAttributesReceived += Ingredients;
                        GD.Print($"live: combat remake pick {id} ({uid}): {(hud.ItemRemakeCallScripted("onSelectItem", uid.ToString(System.Globalization.CultureInfo.InvariantCulture)) ? "raised" : "no window")}");
                        await until(() => hud.ItemRemakeStateScripted().Cur == uid, 60 * 5); await frames(60 * 2);
                        GD.Print($"live: combat remake window: {State()}");
                        Shot($"remake_put_{id}.png");
                        if (parts.Length > 2 && parts[2] == "give")     // the costs into the bag (the server's GM commands), then the pick again for the new counts
                        {
                            foreach (var g in costs)
                            {
                                int give = g.ItemId != 0 ? g.ItemId : hud.TagItemIdScripted(g.Tag);
                                if (give == 0 || Count(give) >= g.Count) continue;
                                long g0 = Count(give);
                                GD.Print($"live: combat remake give {give} x{g.Count - g0}: {(hud.SubmitChatLine($"/item {give} --amount {g.Count - g0}") ? "sent" : "no chat window")}");
                                await until(() => Count(give) >= g.Count, 60 * 5); await frames(30);
                            }
                            await frames(60);
                            costs.Clear();
                            GD.Print($"live: combat remake pick again: {(hud.ItemRemakeCallScripted("onSelectItem", uid.ToString(System.Globalization.CultureInfo.InvariantCulture)) ? "raised" : "no window")}");
                            await until(() => costs.Count > 0, 60 * 5); await frames(60 * 2);
                            GD.Print($"live: combat remake window: {State()}");
                            Shot($"remake_given_{id}.png");
                        }
                        live.ChangeAttributesReceived -= Ingredients;
                        break;
                    }
                    case "remakepress":     // the remake button with the row to lock given (-1, the default: none); the boxes it asks are answered yes
                    {
                        var s0 = hud.ItemRemakeStateScripted();
                        int option = arg.Length > 0 ? int.Parse(arg) : -1;
                        GD.Print($"live: combat remake press on {s0.Cur}: {(hud.ItemRemakeCallScripted("onClickRemake", s0.Cur.ToString(System.Globalization.CultureInfo.InvariantCulture), option) ? "raised" : "no window")}");
                        await frames(60);
                        for (int i = 0; i < 3 && hud.ShownBoxScripted() is { } box; i++)
                        {
                            GD.Print($"live: combat remake box \"{box.Msg}\": {(hud.BagBoxAnswerScripted(box, 0, box.Extra ?? "") ? "answered yes" : "no box")}");
                            await frames(60);
                        }
                        await until(() => hud.ItemRemakeStateScripted().New != 0, 60 * 10); await frames(60 * 4);
                        GD.Print($"live: combat remake window: {State()}");
                        Shot("remake_result.png");
                        break;
                    }
                    case "remakeapply":     // the movie's onClickApply: 1 the new roll, 0 the current one
                    {
                        int pick = arg == "keep" ? 0 : 1;
                        GD.Print($"live: combat remake apply {arg}: {(hud.ItemRemakeCallScripted("onClickApply", pick) ? "raised" : "no window")}");
                        await frames(60 * 4);
                        GD.Print($"live: combat remake window: {State()}");
                        Shot($"remake_apply_{arg}.png");
                        break;
                    }
                    case "remakeclose":
                        hud.ItemRemakeCloseScripted(); await frames(60);
                        Check("the remake window closed", !hud.ItemRemakeStateScripted().Open);
                        Shot("remake_close.png");
                        break;
                    default: GD.Print($"live: combat: unknown step {step}"); break;
                }
                continue;
            }
            if (step.StartsWith("petui:"))      // the pet window steps, see RunPetUiStep
            {
                await RunPetUiStep(step[6..]);
                continue;
            }
            if (step.StartsWith("lab:"))      // the design lab dialogs: lab:browse / lab:editor (the console's buttons), lab:publish=<desc>, lab:b:<browse action>, lab:e:<editor action>, lab:waitfile=<path>=<s>, lab:state
            {
                var w = step[4..];
                var sent0 = live.MinigamePacketsSent;
                bool ok;
                if (w == "browse" || w == "editor") ok = hud.LabOpenScripted(w == "browse");
                else if (w.StartsWith("publish=")) ok = hud.LabPublishHeldScripted(w[8..]);
                else if (w.StartsWith("b:")) ok = hud.LabBrowseScripted(w[2..]);
                else if (w.StartsWith("e:typefile=")) ok = hud.LabEditorScripted("type=" + System.IO.File.ReadAllText(w[11..]));
                else if (w.StartsWith("e:")) ok = hud.LabEditorScripted(w[2..]);
                else if (w.StartsWith("waitfile="))      // waits for the run script's go file (the other client's step done)
                {
                    var a = w[9..].Split('=');
                    var path = a[0];
                    await until(() => System.IO.File.Exists(path), 60 * int.Parse(a[1]));
                    ok = System.IO.File.Exists(path);
                }
                else ok = w == "state";
                await frames(60);
                GD.Print($"live: lab {w}: ok {ok}, sent {live.MinigamePacketsSent - sent0}, last {live.LastMinigameOut}, in {live.LastMinigameIn}; {hud.LabStateScripted()}");
                Check($"lab {w}", ok);
                continue;
            }
            if (step.StartsWith("minigames:"))      // the minigame windows: open each, feed the packets a live server never sends, check, shoot
            {
                var w = step[10..];
                var sent0 = live.MinigamePacketsSent;
                if (w.StartsWith("row="))      // row=<button label>[=<nth>[=<name typed first>]]: a click on the maker console's row (Save, Load, Start, Stop; a listed project's Load, Rename, Delete by nth), then the sent packet and the title
                {
                    var r = w[4..].Split('=');
                    var clicked = hud.GameMakerRowScripted(r[0], r.Length > 1 ? int.Parse(r[1]) : 0, r.Length > 2 ? r[2] : null);
                    await frames(45);
                    GD.Print($"live: minigames {w}: clicked {clicked}, sent {live.MinigamePacketsSent - sent0}, last {live.LastMinigameOut}, in {live.LastMinigameIn}, title '{hud.GameMakerTitleScripted()}'");
                    Check($"minigames: maker row {r[0]} clicked", clicked);
                    continue;
                }
                if (w == "ok" || w == "title")      // ok: the open confirm box answered with OK; title: the project label as the console shows it
                {
                    bool done = w == "ok" ? hud.ConfirmBoxOkScripted() : true;
                    await frames(45);
                    GD.Print($"live: minigames {w}: {done}, title '{hud.GameMakerTitleScripted()}', sent {live.MinigamePacketsSent - sent0}, last {live.LastMinigameOut}");
                    Check($"minigames: maker {w}", done);
                    continue;
                }
                switch (w)
                {
                    case "arcade":
                        Check("minigames: arcade main opened", hud.ArcadeMainOpenScripted()); await frames(120);
                        hud.ArcadeInjectScripted(Ms2.Net.Packets.PlayArcadeMessage.Ranking); await frames(60);
                        GD.Print($"live: minigames arcade: {hud.MinigameState}; sent {live.MinigamePacketsSent - sent0}");
                        Shot("minigames_arcade.png");
                        break;
                    case "arcadeenter":      // last: the server answers by moving the player into the arcade map
                        { var opened = hud.ArcadeMainOpenScripted(); await frames(120); Check("minigames: arcade enter sent", opened && hud.ArcadeEnterScripted(1) && live.MinigamePacketsSent > sent0); }
                        await frames(300);
                        GD.Print($"live: minigames arcadeenter: sent {live.MinigamePacketsSent - sent0}, in: {live.LastMinigameIn}, field {live.FieldId}");
                        Shot("minigames_arcadeenter.png");
                        break;
                    case "arcadefx":
                        hud.ArcadeInjectScripted(Ms2.Net.Packets.PlayArcadeMessage.Start); await frames(30);
                        hud.ArcadeInjectScripted(Ms2.Net.Packets.PlayArcadeMessage.LifeInit); await frames(30);
                        hud.ArcadeInjectScripted(Ms2.Net.Packets.PlayArcadeMessage.ScoreUpdate); await frames(30);
                        hud.ArcadeInjectScripted(Ms2.Net.Packets.PlayArcadeMessage.TextEffect); await frames(60);
                        GD.Print($"live: minigames arcadefx: {hud.MinigameState}");
                        Check("minigames: life bar shows 3/5", hud.MinigameState.Contains("life=3/5"));
                        Shot("minigames_arcadefx.png");
                        hud.ArcadeInjectScripted(Ms2.Net.Packets.PlayArcadeMessage.CloseScore); await frames(30);
                        break;
                    case "marble":
                        Check("minigames: blue marble opened", hud.BlueMarbleOpenScripted()); await frames(150);
                        GD.Print($"live: minigames marble: {hud.MinigameState}; sent {live.MinigamePacketsSent - sent0} last {live.LastMinigameOut} in {live.LastMinigameIn}");
                        Shot("minigames_marble.png");
                        break;
                    case "roll":      // the open board's dice button, then a picture every 20 frames until the piece stands
                    case "rollclose":      // the same, but the board is closed while the piece moves (the question answered with OK) and opened again
                        Check($"minigames: {w} pressed", hud.BlueMarbleRollScripted());
                        for (int i = 0; i < (w == "roll" ? 30 : 6); i++)
                        {
                            await frames(20);
                            GD.Print($"live: minigames {w} {i}: notice {hud.BlueMarbleNoticeScripted()}; {hud.MinigameState}; in {live.LastMinigameIn}");
                            Shot($"minigames_{w}_{i:00}.png");
                        }
                        if (w == "roll") break;
                        hud.MinigameCloseAllScripted(); await frames(30);
                        GD.Print($"live: minigames rollclose: box {hud.ConfirmBoxOkScripted()}");
                        await frames(60);
                        Check("minigames: the board opens again", hud.BlueMarbleOpenScripted()); await frames(150);
                        GD.Print($"live: minigames rollclose: {hud.MinigameState}; in {live.LastMinigameIn}");
                        Shot("minigames_rollclose_again.png");
                        break;
                    case "cards":
                        Check("minigames: card reverse opened", hud.CardReverseOpenScripted()); await frames(150);
                        GD.Print($"live: minigames cards: {hud.MinigameState}; sent {live.MinigamePacketsSent - sent0} last {live.LastMinigameOut} in {live.LastMinigameIn}");
                        Shot("minigames_cards.png");
                        break;
                    case "maker":
                        Check("minigames: game maker opened", hud.GameMakerOpenScripted()); await frames(150);
                        GD.Print($"live: minigames maker: {hud.MinigameState}");
                        Shot("minigames_maker.png");
                        break;
                    case "makerpick":      // the script picker: "..." shows the Lua Script dialog, a pick sets the label, play sends Ugd
                        {
                            Check("minigames: game maker opened", hud.GameMakerOpenScripted()); await frames(90);
                            var lua = System.IO.Path.Combine(OS.GetUserDataDir(), "makerpick.lua");
                            System.IO.File.WriteAllText(lua, "print('maker')");
                            Check("minigames: lua picker shown", hud.GameMakerBrowseScripted()); await frames(60);
                            Shot("minigames_maker_picker.png");
                            var label = hud.GameMakerPickScripted(lua); await frames(30);
                            Check("minigames: picked file on the label", label == "makerpick.lua");
                            int n0 = live.MinigamePacketsSent;
                            hud.GameMakerPlayScripted(); await frames(30);
                            Check("minigames: play sent the script", live.MinigamePacketsSent == n0 + 1 && live.LastMinigameOut.Contains("Ugd"));
                            GD.Print($"live: minigames makerpick: label {label}; sent {live.MinigamePacketsSent - n0} last {live.LastMinigameOut}");
                            Shot("minigames_maker_picked.png");
                        }
                        break;
                    case "pvp":
                        Check("minigames: ugc pvp control opened", hud.UgcPvpScripted(1)); await frames(150);
                        GD.Print($"live: minigames pvp: {hud.MinigameState}");
                        Shot("minigames_pvp.png");
                        GD.Print($"live: minigames pvp start: {hud.UgcPvpStartScripted()} sent {live.MinigamePacketsSent - sent0} last {live.LastMinigameOut}");
                        await frames(60);
                        break;
                    case "close":
                        hud.MinigameCloseAllScripted(); await frames(90);
                        GD.Print($"live: minigames close: {hud.MinigameState}");
                        break;
                    default: GD.Print($"live: minigames: unknown step {w}"); break;
                }
                continue;
            }
            if (step.StartsWith("enchant"))      // the item enchant steps: enchantgm:<args>, enchantopen, enchantselect[:top], enchantcatalyst:<k>, enchantpress, enchantclose
            {
                switch (step.StartsWith("enchantcatalyst:") ? "enchantcatalyst" : step.StartsWith("enchantgm:") ? "enchantgm" : step == "enchantselect:top" ? "enchantselect" : step)
                {
                    case "enchantgm":      // enchantgm:<args>: the server's GM item command with those arguments (/item <id> --rarity 4 --enchant 13)
                        GD.Print($"live: combat enchant gm /item {step[10..]}: {(hud.SubmitChatLine("/item " + step[10..]) ? "sent" : "no chat window")}");
                        await frames(120);
                        break;
                    case "enchantcatalyst":      // enchantcatalyst:<k>: catalysts of the equip bag picked until k are selected (0: only the shot of the count and borders)
                    {
                        int k = int.Parse(step["enchantcatalyst:".Length..], System.Globalization.CultureInfo.InvariantCulture);
                        var cands = hud.EnchantCatalystsScripted();
                        var picked = hud.EnchantCatalystStateScripted().Uids ?? System.Array.Empty<long>();
                        GD.Print($"live: combat enchant catalysts: {cands.Count} in the bag ({string.Join(",", cands)}), {picked.Count} selected");
                        foreach (long u in cands.Where(c => !picked.Contains(c)).Take(System.Math.Max(0, k - picked.Count)))
                        {
                            int before = hud.EnchantCatalystStateScripted().Uids?.Count ?? 0;
                            GD.Print($"live: combat enchant catalyst pick {u}: {(hud.EnchantCatalystPickScripted(u) ? "sent" : "not sent")}");
                            await until(() => (hud.EnchantCatalystStateScripted().Uids?.Count ?? 0) > before, 60 * 5); await frames(30);
                        }
                        await frames(60);
                        var cs = hud.EnchantCatalystStateScripted();
                        GD.Print($"live: combat enchant catalyst state: weight={cs.Weight} of={cs.Of} uids={string.Join(",", cs.Uids ?? System.Array.Empty<long>())} text={cs.Text}");
                        Check($"the server's selection holds {k} catalysts", (cs.Uids?.Count ?? 0) == System.Math.Min(k, cands.Count));
                        Shot($"enchant_catalyst_{k}.png");
                        break;
                    }
                    case "enchantopen":
                        Check("the enchant window is open", hud.EnchantOpenScripted(Env(Hook.LIVE_ENCHANT_MODE, "")));
                        await frames(90); Shot("enchant_open.png");
                        break;
                    case "enchantselect":      // enchantselect:top: the bag item of the highest enchant level; else the worn weapon (MS2_LIVE_COMBAT_WEAPON, after the equip step) when MS2_LIVE_ENCHANT_WORN=1, else the first item of the bag
                    {
                        var held = hud.EnchantBagScripted();
                        GD.Print($"live: combat enchant bag: {held.Count} items");
                        int weapon = int.Parse(Env(Hook.LIVE_COMBAT_WEAPON, "0"));
                        long uid = Env(Hook.LIVE_ENCHANT_WORN, "0") == "1" ? (live.Me.Equips?.FirstOrDefault(e => e.Id == weapon)?.Uid ?? 0) : (held.Count > 0 ? held[0] : 0);
                        if (step == "enchantselect:top")      // the bag item with the highest enchant level
                            uid = live.Items.All.Where(i => held.Contains(i.Uid)).OrderByDescending(i => i.Enchant?.Level ?? 0).FirstOrDefault()?.Uid ?? uid;
                        Check("the item is in the enchantable bag", uid != 0 && held.Contains(uid));
                        var (talkWithout, talkNpc) = live.EnchantBook.Talk();
                        GD.Print($"live: combat enchant talk: without npc {talkWithout}, npc {talkNpc} (NpcTalk mode {(talkWithout ? 6 : 4)})");
                        GD.Print($"live: combat enchant select {uid}: {(hud.EnchantSelectScripted(uid) ? "sent" : "not sent")}");
                        await until(() => hud.EnchantStateScripted().Selected == uid && hud.EnchantStateScripted().Ingredients > 0, 60 * 10); await frames(60);
                        var st = hud.EnchantStateScripted();
                        GD.Print($"live: combat enchant state: selected={st.Selected} state={st.State} ready={st.Ready} result item={st.ResultId} chance={st.Chance} ingredients={st.Ingredients}");
                        Check("the server's info is in (the ingredients and rates of the selected item)", st.Selected == uid && st.Ingredients > 0);
                        Shot("enchant_select.png");
                        break;
                    }
                    case "enchantgive":      // the selected item's costs into the bag (the server's GM item command)
                    {
                        foreach (var (id, n) in hud.EnchantCostsScripted())
                        {
                            GD.Print($"live: combat enchant give {id} x{n}: {(hud.SubmitChatLine($"/item {id} --amount {n}") ? "sent" : "no chat window")}");
                            await frames(60);
                        }
                        await frames(90); Shot("enchant_given.png");
                        break;
                    }
                    case "enchantpress":
                    {
                        int asked = hud.EnchantPressScripted();
                        GD.Print($"live: combat enchant press: boxes asked={asked}");
                        await frames(180);
                        var st = hud.EnchantStateScripted();
                        GD.Print($"live: combat enchant after press: selected={st.Selected} state={st.State} ready={st.Ready} result item={st.ResultId}");
                        Shot("enchant_press.png");
                        break;
                    }
                    case "enchantclose":
                        hud.EnchantCloseScripted(); await frames(60); Shot("enchant_close.png");
                        break;
                    default: GD.Print($"live: combat: unknown step {step}"); break;
                }
                continue;
            }
            switch (step.StartsWith("lift:") ? "lift" : step.StartsWith("mobloot:") || step.StartsWith("mobmeso:") ? "mobloot"
                : step.StartsWith("bagfull:") ? "bagfull" : step.StartsWith("orbpick:") ? "orbpick" : step.StartsWith("unequip:") ? "unequip" : step.StartsWith("autoloot:") || step.StartsWith("autofull:") ? "autoloot"
                : step.StartsWith("petloot:") ? "petloot" : step)
            {
                case "attack":
                {
                    await EnsureCombatWeapon();
                    int mob = int.Parse(Env(Hook.LIVE_COMBAT_MOB, "0")), added = npcs;
                    GD.Print($"live: combat spawn: {(hud.SubmitChatLine("/npc " + mob) ? "sent" : "no chat window")}");
                    await until(() => npcs > added, 60 * 5); await frames(120);
                    Check("the mob is in the field", npcs > added);
                    LogWornKfms(live, "attack spawned");
                    Shot("attack_spawned.png");
                    // the spawned mob: the first npc of the mob's id the server added after the spawn command (another npc the field adds
                    // meanwhile, a respawn, is not it)
                    var target = serverNpcs.Skip(added).FirstOrDefault(n => n.Row?.Id == mob);
                    killTarget = target;
                    if (target == null) GD.Print($"live: combat attack: no npc {mob} among the {npcs - added} npc(s) added after the spawn: {string.Join(' ', serverNpcs.Skip(added).Select(n => n.Row?.Id ?? 0))}");
                    int presses = 0, ownBefore = ownKillExps;
                    // its death, once a damage number landed on it: its exp over it (NpcExpShown), an own exp line while it was hit (an
                    // ExpUp without npc id), its death sequence (NpcDead) or its removal by the server. Latched: NpcDead reads false again
                    // once the server removed the corpse. The press loop stops at the first
                    bool died = false, expOver = false, ownExp = false, deadSeen = false, removed = false;
                    bool Died()
                    {
                        if (died || target == null || hitCount.GetValueOrDefault(target) == 0) return died;
                        expOver |= expShownIds.Contains(target.ObjectId); ownExp |= ownKillExps > ownBefore;
                        deadSeen |= live.NpcDead(target.ObjectId); removed |= goneNpcs.Contains(target.ObjectId);
                        return died = expOver || ownExp || deadSeen || removed;
                    }
                    for (; presses < 30 && target != null && !Died(); presses++)
                    {
                        // the mob walks after a hit that does not kill it (level 1): the pc turns to it before every press
                        if (presses > 0 && Alive(target)) { hud.FaceScripted(target.Position); await frames(10); }
                        bool cast = hud.AttackScripted();
                        if (presses == 0) { Check("the attack key gave a cast request", cast); await frames(30); LogWornKfms(live, "attack cast"); Shot("attack_cast.png"); }
                        await frames(20); if (presses < 3) Shot($"attack_press{presses}.png"); await frames(40);
                        if (presses == 1) Shot("attack_hit.png");
                    }
                    await frames(120);
                    killTarget = null;
                    Check($"damage numbers came back ({numbers})", numbers > 0);
                    Died();
                    Check($"the kill reached the client (mob {target?.ObjectId}: {(target == null ? 0 : hitCount.GetValueOrDefault(target))} number(s) on it, exp over it {expOver}, own exp line {ownExp}, dead {deadSeen}, removed {removed}, {presses} press(es))", died);
                    Shot("attack_end.png");
                    break;
                }
                case "deathpush":      // the death push seen: a mob (MS2_LIVE_COMBAT_MOB) spawned and attacked (the skill MS2_LIVE_COMBAT_SKILL when set, else the attack key), each press followed by a strip of 16 shots 5 frames apart (deathpush_p<press>_f<frame>.png) until its kill came back; the throw and landing lines come from NpcLayer ("live: npc ... death push")
                {
                    int mob = int.Parse(Env(Hook.LIVE_COMBAT_MOB, "0")), added = npcs;
                    hud.SubmitChatLine("/npc " + mob);
                    await until(() => npcs > added, 60 * 5); await frames(120);
                    Check("the mob is in the field", npcs > added && lastNpc != null);
                    uint pushSkill = uint.Parse(Env(Hook.LIVE_COMBAT_SKILL, "0"));
                    var target = lastNpc;
                    int deadBefore = kills, press = 0;
                    bool killed() => kills > deadBefore || !Alive(target);     // the exp number over the npc, or the npc gone (a server that shows no exp there)
                    for (; press < 20 && !killed(); press++)
                    {
                        if (Alive(target)) { hud.FaceScripted(target.Position); await frames(10); }
                        bool sent = pushSkill != 0 ? hud.CastSkillScripted(pushSkill) : hud.AttackScripted();
                        if (!sent) GD.Print($"live: combat deathpush: press {press} refused");
                        for (int f = 0; f < 80; f += 5) { await frames(5); Shot($"deathpush_p{press}_f{f + 5:00}.png"); }
                        await frames(40);
                    }
                    Check($"the kill reached the client ({press} press(es))", killed());
                    break;
                }
                case "mobhit":      // the own player hit by a mob: a mob (MS2_LIVE_MOB_HIT, default 21001015 whose own skill 40000012 pushes; a hit of no push and no hitImmuneBreak keeps the state) spawned, then made to cast MS2_LIVE_MOB_SKILL (default 40000012) at the own player (the server's mob-attack GM command) every 2 s, up to 20 times, until a record enters the own player's hit state; the reaction lines come from ReactToHits ("live: mode N hit on the own player")
                {
                    int mob = int.Parse(Env(Hook.LIVE_MOB_HIT, "21001015")), added = npcs;
                    hud.SubmitChatLine("/npc " + mob);
                    await until(() => npcs > added, 60 * 5); await frames(120);
                    Check("the mob is in the field", npcs > added && lastNpc != null);
                    string mobSkill = Env(Hook.LIVE_MOB_SKILL, "40000012");
                    int hitsBefore = live.LiveOwnHits, statesBefore = live.LiveOwnHitStates, casts = 0;
                    for (; casts < 20 && live.LiveOwnHitStates == statesBefore; casts++)
                    {
                        hud.SubmitChatLine("/mob-attack " + mobSkill);
                        await until(() => live.LiveOwnHitStates > statesBefore, 120);
                    }
                    await frames(10); Shot("mobhit.png");
                    GD.Print($"live: combat mobhit: {live.LiveOwnHits - hitsBefore} record(s) on the own player, {live.LiveOwnHitStates - statesBefore} hit state(s), {casts} cast(s)");
                    Check("a mob's hit entered the own player's hit state", live.LiveOwnHitStates > statesBefore);
                    break;
                }
                case "aimattack":      // attack, the player turned to the mob before each press; hits (damage numbers) per press
                {
                    int mob = int.Parse(Env(Hook.LIVE_COMBAT_MOB, "0")), added = npcs;
                    hud.SubmitChatLine("/npc " + mob);
                    await until(() => npcs > added, 60 * 5); await frames(120);
                    Check("the mob is in the field", npcs > added && lastNpc != null);
                    int deadBefore = kills, hitPresses = 0, press = 0, need = int.Parse(Env(Hook.LIVE_COMBAT_PRESSES, "3"));
                    for (; press < 12 && press < need; press++)
                    {
                        if (kills > deadBefore)      // the mob died: a fresh one takes the next press, so the count is of presses at a live mob
                        {
                            deadBefore = kills; int again = npcs;
                            hud.SubmitChatLine("/npc " + mob);
                            await until(() => npcs > again, 60 * 5); await frames(120);
                        }
                        float dist = lastNpc?.Root != null && GodotObject.IsInstanceValid(lastNpc.Root) ? hud.FaceScripted(lastNpc.Position) : -1;
                        await frames(20);
                        var target = lastNpc;      // the number counts only when it lands on the mob the press aimed at
                        int before = hitCount.GetValueOrDefault(target);
                        hud.AttackScripted();
                        await until(() => hitCount.GetValueOrDefault(target) > before, 60 * 2);
                        bool hit = hitCount.GetValueOrDefault(target) > before;
                        if (hit) { hitPresses++; await frames(6); Shot($"aim_dmg_in{press}.png"); }
                        GD.Print($"live: combat aim press {press}: distance {dist:F0}, numbers on the mob {hitCount.GetValueOrDefault(target) - before}");
                        await frames(60);
                    }
                    Check($"enough presses to judge ({press}, need {need})", press >= need);
                    Check($"hits per press: {hitPresses} of {press}", press >= need && hitPresses == press);
                    break;
                }
                case "skipmovie": case "skipmoviebutton":    // a playing cut scene movie skipped as the client does: Esc asks box 0x88c, its first button runs Exit; then until the server's stop (skipmoviebutton: the swf pane's own exit button is clicked, as onExit does)
                {
                    await until(() => live.Movie.IsPlaying, 60 * 30);
                    int id = live.Movie.CutSceneId;
                    Check("a cut scene movie plays", live.Movie.IsPlaying);
                    if (!live.Movie.IsPlaying) break;
                    int sends = live.Movie.Sends;
                    if (step == "skipmoviebutton" || Env(Hook.LIVE_SKIP_BUTTON, "") == "1")      // the exit button clicked on the movie's own m_exit instead of Esc
                    {
                        await frames(60);
                        Check("the exit button was clicked", hud.CutSceneSwfExitClickScripted());
                        GD.Print($"live: combat skip movie {id}: exit button clicked");
                    }
                    else
                    {
                        hud.Escape();
                        GD.Print($"live: combat skip movie {id}: Esc pressed");
                    }
                    await until(() => hud.ShownBoxScripted() != null, 60 * 3); await frames(45);   // the box fades in
                    var ask = hud.ShownBoxScripted();
                    Check($"the skip asks a box ({ask?.Msg})", ask != null);
                    Check("nothing is sent before the answer", live.Movie.Sends == sends);
                    Shot("skipmovie_box.png");
                    hud.Escape(); await frames(5);
                    Check("a second Esc asks no second box", hud.ShownBoxScripted() == ask);
                    GD.Print($"live: combat skip movie: box answered {(hud.BagBoxAnswerScripted(ask, 0, ask?.Extra ?? "") ? "yes" : "no box")}");
                    await frames(10);
                    Check(id == 0 ? "a movie without a cut scene id sends nothing" : "the answer sent the stop request", live.Movie.Sends == sends + (id == 0 ? 0 : 1));
                    await until(() => !live.Movie.IsPlaying, 60 * 15);
                    GD.Print($"live: combat skip movie {id}: the server {(live.Movie.IsPlaying ? "did not stop it" : "stopped it")}");
                    break;
                }
                case "hitlast":      // the npc the server added last (no spawn of our own), faced and attacked until it dies or the field changes; up to MS2_LIVE_COMBAT_PRESSES presses
                {
                    await until(() => lastNpc != null, 60 * int.Parse(Env(Hook.LIVE_NPC_WAIT, "0")));     // MS2_LIVE_NPC_WAIT: seconds to wait for the server's npc
                    await frames(120);
                    // MS2_LIVE_NPC_NEAR=<units>: the own pc placed that far from the npc on the line to it first (no walk; the
                    // position goes out with the next sync, as the portal move step does)
                    if (lastNpc?.Root != null && GodotObject.IsInstanceValid(lastNpc.Root) && float.TryParse(Env(Hook.LIVE_NPC_NEAR, ""), out float near)
                        && live.player != null && GodotObject.IsInstanceValid(live.player))
                    {
                        var away = live.player.GlobalPosition - lastNpc.Position; away.Y = 0;
                        live.player.GlobalPosition = lastNpc.Position + (away.LengthSquared() > 1e-6f ? away.Normalized() : Vector3.Forward) * near + new Vector3(0, 5, 0);
                        live.player.Velocity = Vector3.Zero;
                        await frames(90);
                    }
                    var target = lastNpc; int deadBefore = kills, press = 0, need = int.Parse(Env(Hook.LIVE_COMBAT_PRESSES, "20"));
                    int? field = live.FieldId;
                    Check($"a server npc to attack ({target?.Row?.Id})", target != null);
                    for (; target != null && press < need && kills == deadBefore && live.FieldId == field && GodotObject.IsInstanceValid(target.Root); press++)
                    {
                        float dist = hud.FaceScripted(target.Position);
                        await frames(20);
                        int before = hitCount.GetValueOrDefault(target);
                        hud.AttackScripted();
                        await frames(90);
                        GD.Print($"live: combat hitlast press {press}: distance {dist:F0}, numbers on the npc {hitCount.GetValueOrDefault(target) - before}");
                    }
                    await frames(60 * 10);
                    bool gone = target != null && !GodotObject.IsInstanceValid(target.Root);
                    Check($"the npc died ({kills - deadBefore} exp line(s), removed {gone}, {press} press(es), field {field} -> {live.FieldId})", kills > deadBefore || gone || live.FieldId != field);
                    break;
                }
                case "death":
                {
                    int mob = int.Parse(Env(Hook.LIVE_COMBAT_MOB, "0")), count = int.Parse(Env(Hook.LIVE_COMBAT_MOBS, "3"));
                    for (int i = 0; i < count; i++) { hud.SubmitChatLine("/npc " + mob); await frames(20); }
                    await until(() => live.Me.Dead, 60 * 90); await frames(180);
                    Check("the own character is dead", live.Me.Dead);
                    Check("the tombstone exists", live.Tomb != null);
                    Check("the revival dialog or the auto-revive countdown is up", hud.RevivalUiUp());
                    // the tomb's model: MS2TombStoneDark while the revival is blocked (PC::FUN_14165cac0, pc.cpp:4043)
                    GD.Print($"live: combat death: revival blocked {live.OwnRevivalBlocked} (count {live.Me.RevivalConfirmCount}, flag {live.Me.RevivalFlag}, end tick {live.Me.RevivalEndTick})");
                    Shot("death.png");
                    break;
                }
                case "revive":
                {
                    Check("the revival dialog is open", hud.RevivalUiUp());
                    GD.Print($"live: combat free revive: {(hud.ReviveScripted(1) ? "sent" : "no dialog")}");
                    bool alive = false;     // seen at the revival itself: a mob that stands on the spot kills the revived character again
                    await until(() => alive = !live.Me.Dead, 60 * 15);
                    Check("the character is alive again", alive);
                    await frames(30);
                    GD.Print($"live: combat revived: penalty count {live.Me.RevivalConfirmCount}, end tick {live.Me.RevivalEndTick}");
                    Shot("revived.png");
                    break;
                }
                case "equip":
                    await EquipWeaponItem(int.Parse(Env(Hook.LIVE_COMBAT_WEAPON, "0")));
                    break;
                case var wearStep when wearStep.StartsWith("wear:"):     // wear:<item id>: the item given and put on by the equip action; its slot and the own stats logged
                {
                    int id = int.Parse(step[5..]);
                    string Stats() => string.Join(' ', live.Me.Stats2.Take(5));
                    string stats0 = Stats();
                    string sent = null;
                    var send0 = live.Inventory.RequestEquip;
                    live.Inventory.RequestEquip = (u, s, m) => { sent = $"slot {(Ms2.Net.Packets.EquipSlot) s} mode {m}"; send0?.Invoke(u, s, m); };
                    var shown0 = hud.ShownBoxScripted();
                    await EquipWeaponItem(id);
                    await frames(60);
                    live.Inventory.RequestEquip = send0;
                    var box = hud.ShownBoxScripted() is { } b && b != shown0 ? b : null;
                    GD.Print($"live: combat wear {id}: request {sent ?? "none"}, box \"{box?.Msg}\", slots [{string.Join(' ', live.Me.Equips?.Where(e => e.Id == id).Select(e => e.Slot.ToString()) ?? new string[0])}], stats {stats0} -> {Stats()}");
                    if (box != null) hud.BagBoxAnswerScripted(box, 0, box.Extra);
                    Shot($"wear_{id}.png");
                    break;
                }
                case "equip2":     // a second copy of the weapon item, put on by the same equip action (the other hand)
                {
                    int weapon = int.Parse(Env(Hook.LIVE_COMBAT_WEAPON, "0"));
                    GD.Print($"live: combat weapon item 2: {(hud.SubmitChatLine($"/item {weapon}") ? "sent" : "no chat window")}");
                    await frames(120);
                    GD.Print($"live: combat equip 2: {(hud.EquipScripted(weapon, true) || EquipDirect(weapon, true) ? "sent" : "not sent")}");
                    await frames(120);
                    GD.Print($"live: combat worn: {string.Join(' ', live.Me.Equips?.Where(e => e.Id == weapon).Select(e => e.Slot.ToString()) ?? new string[0])}");
                    Shot("equipped2.png");
                    break;
                }
                case "lift":      // MS2_LIVE_LIFT_AT=x,y,z (the lift's map point): a run to it, then the action key in its reach
                {
                    var p = step.StartsWith("lift:") ? step[5..].Split(' ') : Env(Hook.LIVE_LIFT_AT, "0,0,0").Split(';')[0].Split(',');
                    var at = new Vector3(float.Parse(p[0]), float.Parse(p[2]), -float.Parse(p[1]));
                    float dist = hud.FaceScripted(at);
                    for (int walk = 0; walk < 60 * 25 && dist > 80; walk++)
                    {
                        dist = hud.DriveTowardScripted(at, false); await frames(1);
                    }
                    hud.DriveEnd(); hud.FaceScripted(at); await frames(60);
                    var mp = live.OwnPlayer.GlobalPosition;
                    GD.Print($"live: combat lift: distance {dist:F0} (3D {mp.DistanceTo(at):F0}) at {mp.X:F0} {-mp.Z:F0} {mp.Y:F0}, polled lift '{live.Liftables.Polled}', text field focus {Ms2.Ui.InputBlock.Active}");
                    Shot("lift_before.png");
                    await PressActionKey(frames);
                    await until(() => live.CubeCraft.InCubeMode, 60 * 5); await frames(90);
                    var me = live.OwnPlayer;
                    Check("the lift craft came back (cube mode, craft mode 2)", live.CubeCraft.InCubeMode && me.Craft.HoldsLift);
                    Check("the carried model is on the body", me.Craft.HasGuide2);
                    string idle = me.Anims.Name(Movement.ActionAnims.Act.CraftIdle);
                    Check($"the carry idle plays ({me.Anim.CurrentAnimation}, CRAFT_IDLE is {idle})", idle != null && me.Anim.CurrentAnimation == idle);
                    Shot("carry_idle.png");
                    string walkName = me.Anims.Name(Movement.ActionAnims.Act.CraftWalk), seen = "";
                    for (int i = 0; i < 50; i++) { hud.DriveScripted(new Vector2(0, 1), true); await frames(1); if (i == 40) seen = me.Anim.CurrentAnimation; }
                    Check($"the carry walk plays ({seen}, CRAFT_WALK is {walkName})", walkName != null && seen == walkName);
                    Shot("carry_walk.png");
                    hud.DriveEnd(); await frames(90);
                    break;
                }
                case "putdown":      // the action key in cube mode, where the player stands and faces
                {
                    Check("in cube mode before the put-down", live.CubeCraft.InCubeMode);
                    GD.Print($"live: combat put-down poll: state id {live.InteractPlayerStateId()}, server state {live.Me.State}, move {live.OwnPlayer?.State}, craft holds lift {live.CubeCraft.Current?.HoldsLift}");
                    await PressActionKey(frames);
                    GD.Print($"live: combat put-down after the press: state id {live.InteractPlayerStateId()}, server state {live.Me.State}, move {live.OwnPlayer?.State}");
                    await until(() => !live.CubeCraft.InCubeMode, 60 * 5); await frames(30);
                    var me = live.OwnPlayer;
                    Check("the craft ended after the put-down", !live.CubeCraft.InCubeMode && !me.Craft.HasGuide2);
                    Shot("putdown.png");
                    await frames(60 * 3);
                    GD.Print($"live: combat put-down: idle plays {me.Anim.CurrentAnimation}");
                    Shot("putdown_after.png");
                    break;
                }
                case "guidestep":     // MS2_LIVE_GUIDE_STEP: the saved tutorial step, then 6 s of guide ticks
                {
                    GD.Print($"live: combat guide step: {(hud.GuideStepScripted(int.Parse(Env(Hook.LIVE_GUIDE_STEP, "55"))) ? "set" : "no guide")}");
                    await frames(60 * 8);
                    GD.Print($"live: combat guide state: {hud.GuideStateText()}");
                    break;
                }
                case "tutorialwalk":     // the tutorial field's guide chain walked as a player walks it, until the barrier step (260) opens
                {
                    // Each update every open guide event's close conditions are met the way a player meets them: the own pc put
                    // into the position cube (no walk: the climb steps need the wall), the named window opened or shut, the tutorial
                    // weapon put on through the bag's equip action (the right click's RequestEquipItem); a timeout is waited out. Each
                    // event is logged and shot when it opens, with the guide's summary on screen.
                    var g = live.Guide;
                    if (g == null) { Check("the guide runs", false); break; }
                    var seen = new List<int>();
                    var done = new HashSet<Ms2.Ui.Guide.GuideCondition>();
                    bool equippedThisPass = false;
                    bool Meet(Ms2.Ui.Guide.GuideCondition c)
                    {
                        if (c.Not) return false;
                        switch (c)
                        {
                            case Ms2.Ui.Guide.PositionCondition p when p.Cubes.Count > 0:
                                if (done.Add(c) && live.player != null)
                                {
                                    var at = p.Cubes[0].Pos;
                                    live.player.GlobalPosition = new Vector3(at.X, at.Z + 20, -at.Y);
                                }
                                return true;
                            case Ms2.Ui.Guide.DialogCondition d when d.DialogName.Equals("InventoryDialog", StringComparison.OrdinalIgnoreCase):
                                if (d.IsOpen == 1) hud.OpenInventoryScripted(); else hud.CloseInventoryScripted();
                                return true;
                            case Ms2.Ui.Guide.DialogCondition d when d.DialogName.Equals("MyInfoDialog", StringComparison.OrdinalIgnoreCase):
                                if (d.IsOpen == 1) hud.OpenMyInfoScripted(); else hud.CloseMyInfoScripted();
                                return true;
                            case Ms2.Ui.Guide.EquipItemCondition e when e.ItemId != 0 && e.SlotType == 0:
                                if (live.Me.Equips?.Any(q => q.Id == e.ItemId && q.Slot.ToString().Equals(e.SlotName, StringComparison.OrdinalIgnoreCase)) == true) return true;
                                if (!live.Items.All.Any(i => i.Id == e.ItemId)) return false;
                                if (!equippedThisPass && done.Add(c))   // one equip a pass: the two hands' requests do not race
                                {
                                    equippedThisPass = true;
                                    GD.Print($"live: tutorial walk: equip {e.ItemId} {e.SlotName}: {(hud.EquipScripted(e.ItemId, e.SlotName.Equals("LH", StringComparison.OrdinalIgnoreCase)) ? "sent" : "not sent")}");
                                }
                                return true;
                            case Ms2.Ui.Guide.JobCodeCondition j:
                                return j.Value == (live.Me.User?.JobCode ?? 0);   // the guide's JobGroup (LiveGuideWorld)
                            case Ms2.Ui.Guide.AnyOneCondition any:
                                foreach (var child in any.Children) if (Meet(child)) return true;
                                return false;
                            case Ms2.Ui.Guide.AllOfCondition all:
                                foreach (var child in all.Children) if (!Meet(child)) return false;
                                return true;
                            case Ms2.Ui.Guide.TimeoutCondition:
                                return true;
                            default:
                                return false;
                        }
                    }
                    for (int t = 0; t < 60 * 240 && !seen.Contains(260); t += 20)
                    {
                        foreach (var e in g.Entities)
                        {
                            if (e.State != 2) continue;
                            if (!seen.Contains(e.Id))
                            {
                                seen.Add(e.Id);
                                GD.Print($"live: tutorial walk: event {e.Id} open at {t / 60f:F1} s (save {e.SaveId}:{e.SaveStep})");
                                await frames(20);
                                Shot($"walk_{seen.Count:D2}_{e.Id}.png");
                            }
                        }
                        equippedThisPass = false;
                        foreach (var e in g.Entities)
                            if (e.State == 2) foreach (var c in e.CloseConditions) Meet(c);
                        if (hud.ShownBoxScripted() is { Extra: Ms2.Ui.Hud.InventoryController.BindOnEquipBox } bind)   // a bind-on-equip item asks first
                            hud.BagBoxAnswerScripted(bind, 0, bind.Extra);
                        await frames(20);
                    }
                    GD.Print($"live: tutorial walk: opened {string.Join(" ", seen)}; sent 251 {(seen.Contains(260) ? "yes" : "no")}");
                    Check("the walk reached the barrier step (260)", seen.Contains(260));
                    break;
                }
                case "adventurelive":     // adventure level (new and older dialog), daily mission tabs, level-up package: each opened, one reward claimed where offered
                {
                    await frames(60);
                    hud.SubmitChatLine("/player prestige 40"); await frames(120);
                    GD.Print($"live: combat adventure: {hud.AdventureStateScripted()}");
                    // new dialog (0x4f67)
                    Check("the adventure level window opens", hud.OpenWindowScripted("adventure"));
                    await frames(120);
                    GD.Print($"live: combat adventure new: {hud.AdventureStateScripted()}");
                    Shot("adventure-new.png");
                    // each claimable level's button in turn until the server's claim lands (a stat point level sends nothing, as the client)
                    int claimedBefore = hud.AdventureClaimedScripted();
                    uint claimed = 0;
                    for (int nth = 0; nth < 20 && hud.AdventureClaimedScripted() == claimedBefore; nth++)
                    {
                        claimed = hud.AdventureClaimScripted(nth);
                        if (claimed == 0) break;
                        await frames(90);
                        GD.Print($"live: combat adventure claim: level {claimed}: claimed {claimedBefore} -> {hud.AdventureClaimedScripted()}");
                    }
                    Check("a claimed level reward is stored by the server", hud.AdventureClaimedScripted() > claimedBefore);
                    GD.Print($"live: combat adventure after claim: {hud.AdventureStateScripted()}");
                    Shot("adventure-claimed.png");
                    hud.AdventureCloseScripted(); await frames(90);
                    // the older dialog (0x4f87), forced past feature 0xfb
                    Check("the older adventure level window opens", hud.OpenWindowScripted("adventureold"));
                    await frames(120);
                    GD.Print($"live: combat adventure old: {hud.AdventureStateScripted()}");
                    Shot("adventure-old.png");
                    hud.AdventureCloseScripted(); await frames(90);
                    // daily missions: every tab, clicked as a player does (the movie raises onChangeIndex)
                    Check("the daily mission window opens", hud.OpenWindowScripted("dailymission"));
                    await frames(120);
                    Shot("dailymission-0.png");
                    for (int tabNo = 0; tabNo < 6; tabNo++)
                    {
                        if (hud.DailyTabPointScripted(tabNo) is not { } tp) { GD.Print($"live: combat dailymission tab {tabNo}: no button"); continue; }
                        hud.MouseScripted(tp, null); await frames(6);
                        hud.MouseScripted(tp, true); await frames(4);
                        hud.MouseScripted(tp, false); await frames(60);
                        GD.Print($"live: combat dailymission clicked tab {tabNo} at {tp}: {hud.DailyGroupScripted()}");
                        Shot($"dailymission-click-{tabNo}.png");
                    }
                    // level-up package: a package quest started by the GM command, so the menu entry lists and the window opens
                    hud.AdventureCloseScripted();
                    GD.Print($"live: combat levelpackage before: {hud.LevelUpPackageStateScripted()}");
                    int pq = live.LevelUpPackage.Ids.Count > 0 ? (int)live.LevelUpPackage.Ids[0] : 0;
                    foreach (uint pid in live.LevelUpPackage.Ids)      // the client's rule: every package quest known, one in progress
                    {
                        hud.SubmitChatLine($"/quest {pid} --state Started");
                        await until(() => live.Quests.Get((int)pid)?.State == 1, 60 * 3); await frames(10);
                    }
                    await frames(60);
                    GD.Print($"live: combat levelpackage started: {hud.LevelUpPackageStateScripted()}");
                    bool pk = hud.LevelUpPackageMenuScripted();
                    await frames(150);
                    GD.Print($"live: combat levelpackage window: {(pk ? "open" : "not open")}");
                    Shot("levelpackage.png");
                    int pc = hud.LevelUpPackageClaimScripted();
                    GD.Print($"live: combat levelpackage claim: quest {pc}");
                    await frames(180);
                    GD.Print($"live: combat levelpackage after claim: quest state {live.Quests.Get(pq)?.State}, {hud.LevelUpPackageStateScripted()}");
                    Shot("levelpackage-claimed.png");
                    break;
                }
                case "jobchange":     // the game menu's jobchange entry (listed at the change level), its window, its change button
                {
                    await frames(60);
                    string menu = hud.ChangeJobMenuState();
                    GD.Print($"live: combat job change menu: {menu}");
                    Check("the game menu lists the job change entry", menu.StartsWith("listed True", StringComparison.Ordinal));
                    bool clicked = hud.ChangeJobMenuClickScripted();
                    await until(() => hud.ChangeJobWindowState() != null, 60 * 5); await frames(60);
                    string win = hud.ChangeJobWindowState();
                    GD.Print($"live: combat job change window: click {clicked}, {win ?? "not open"}");
                    Shot("jobchange-window.png");
                    Check("the entry opens the job change window with the sub job's row", win != null && !win.Contains("name \"\"", StringComparison.Ordinal));
                    Check("the window plays the row's preview movie", win != null && !win.EndsWith("video none", StringComparison.Ordinal));
                    bool pressed = hud.ChangeJobPressScripted();
                    await until(() => hud.ChangeJobWindowState() == null, 60 * 3);
                    Check("the change button closes the window", pressed && hud.ChangeJobWindowState() == null);
                    break;
                }
                case "skillgate":     // an archer's skill window: the gated slots locked, no point into a gated skill (at level 10+, one into a skill it opens)
                {
                    const uint Stream = 10500001, Barrage = 10500021, Gate10 = 10500041;
                    int level = live.Me.User.Level;
                    bool open = hud.SkillBookOpenScripted();
                    await until(() => hud.SkillBookTreeShown, 60 * 10); await frames(60);
                    GD.Print($"live: combat skill gate at level {level}: window {(open ? "open" : "refused")}, tree {hud.SkillBookTreeShown}");
                    foreach (var id in new[] { Stream, Gate10, Barrage }) GD.Print($"live: combat skill gate {id}: {hud.SkillBookSlotState(id) ?? "not in the tree"}");
                    string req = hud.SkillBookRequireText(Barrage);
                    GD.Print($"live: combat skill gate {Barrage} requirements: {req}");
                    Shot($"skillgate-{level}.png");
                    Check($"the tree is shown at level {level}", hud.SkillBookTreeShown);
                    Check($"{Barrage} (level 16, {Stream} 3) is locked", hud.SkillBookSlotState(Barrage)?.StartsWith("disabled True", StringComparison.Ordinal) == true);
                    Check($"{Stream} (learnt with the rank) is open", hud.SkillBookSlotState(Stream)?.StartsWith("disabled False", StringComparison.Ordinal) == true);
                    Check($"{Gate10} (level 10) is {(level >= 10 ? "open" : "locked")}", hud.SkillBookSlotState(Gate10)?.StartsWith($"disabled {level < 10}", StringComparison.Ordinal) == true);
                    Check($"the {Barrage} tooltip's requirement shows level 16 unmet", req?.Contains("16", StringComparison.Ordinal) == true && req.Contains("ff4040", StringComparison.Ordinal));
                    bool up = hud.SkillBookPointUpScripted(Barrage);
                    await frames(30);
                    GD.Print($"live: combat skill gate {Barrage} point up ({(up ? "taken" : "refused")}): {hud.SkillBookSlotState(Barrage)}");
                    Check($"no point goes into {Barrage}", hud.SkillBookSlotState(Barrage)?.Contains("learnt False", StringComparison.Ordinal) == true);
                    if (level >= 10)
                    {
                        hud.SkillBookPointUpScripted(Gate10);
                        await frames(30);
                        GD.Print($"live: combat skill gate {Gate10} point up: {hud.SkillBookSlotState(Gate10)}");
                        Check($"a point goes into {Gate10} at level {level}", hud.SkillBookSlotState(Gate10)?.Contains("learnt True", StringComparison.Ordinal) == true);
                    }
                    break;
                }
                case "skillkey":     // a learnt active skill of the skill window right clicked (onRegisterShortcutkey): KeyTable mode 4, the server puts it on the page
                {
                    bool open = hud.SkillBookOpenScripted();
                    await until(() => hud.SkillBookTreeShown, 60 * 10); await frames(30);
                    if (hud.SkillBookPickScripted(false) == 0 && hud.SkillBookPickScripted(true) == 0)
                    {
                        // nothing learnt in the shown tree (a rank 2 window right after the awakening): the rank 1 button first
                        hud.SkillBookCallbackScripted("onChangeSubJob", 0.0);
                        await frames(30);
                        GD.Print($"live: combat skill key: no learnt skill in the shown tree, rank 1 button: {hud.SkillBookRankScripted()}");
                    }
                    uint id = hud.SkillBookPickScripted(false);
                    if (id == 0 && hud.SkillBookPickScripted(true) is var on and > 0)
                    {
                        // every learnt active skill is on the page: one taken off first by the quick slot's right click
                        int was = hud.QuickSlotOfSkill(on);
                        hud.QuickSlotRemoveScripted(was);
                        await until(() => hud.QuickSlotOfSkill(on) < 0, 60 * 5); await frames(10);
                        GD.Print($"live: combat skill key: {on} taken off quick slot {was}: {(hud.QuickSlotOfSkill(on) < 0 ? "gone" : "still there")}");
                        id = hud.QuickSlotOfSkill(on) < 0 ? on : 0;
                    }
                    GD.Print($"live: combat skill key: window {(open ? "open" : "refused")}, skill {id}, quick slot before {hud.QuickSlotOfSkill(id)}");
                    bool clicked = id != 0 && hud.SkillBookRightClickScripted(id);
                    await frames(3);      // drawn, the answer not in yet under an added latency (MS2_LIVE_NET_DELAY_MS)
                    int shownAt = -1;
                    for (int q = 0; q < 22 && shownAt < 0; q++) if (id != 0 && hud.QuickSlotShownSkill(q) == (int)id) shownAt = q;
                    GD.Print($"live: combat skill key sent: the bar shows {id} on {shownAt}, the server's page has it on {hud.QuickSlotOfSkill(id)}");
                    Shot("skillkey-sent.png");
                    await until(() => hud.QuickSlotOfSkill(id) >= 0, 60 * 5); await frames(10);
                    int slot = hud.QuickSlotOfSkill(id);
                    GD.Print($"live: combat skill key: right click {(clicked ? "sent" : "not sent")}, quick slot after {slot}, the bar shows {hud.QuickSlotShownSkill(slot)}");
                    Shot("skillkey.png");
                    Check("a learnt active skill off the quick slots is in the tree", id != 0);
                    Check($"the right click puts {id} on the quick slot page", clicked && slot >= 0);
                    Check("the quick slot bar shows it", slot >= 0 && hud.QuickSlotShownSkill(slot) == (int)id);
                    break;
                }
                case "skilldrag":     // a learnt active skill of the skill window dragged onto an empty quick slot: KeyTable mode 3, the server's page has it there
                {
                    bool open = hud.SkillBookOpenScripted();
                    await until(() => hud.SkillBookTreeShown, 60 * 10); await frames(30);
                    uint id = hud.SkillBookPickScripted(false);
                    if (id == 0) id = hud.SkillBookPickScripted(true);
                    int target = hud.QuickSlotEmptyScripted();
                    if (target < 0 && id != 0)
                    {
                        // a full bar (a level 99 character): the skill's own slot, or the last bar slot, emptied by the quick
                        // slot's right click first, then the drag puts the skill there
                        int free = hud.QuickSlotOfSkill(id) is var own and >= 0 && own < 22 ? own : 21;
                        hud.QuickSlotRemoveScripted(free);
                        await until(() => hud.QuickSlotEmptyScripted() >= 0, 60 * 5); await frames(10);
                        target = hud.QuickSlotEmptyScripted();
                        GD.Print($"live: combat skill drag: the bar was full, quick slot {free} emptied first: empty slot {target}");
                    }
                    GD.Print($"live: combat skill drag: window {(open ? "open" : "refused")}, skill {id} (on quick slot {hud.QuickSlotOfSkill(id)}), empty slot {target}");
                    bool dragged = id != 0 && target >= 0 && hud.SkillBookDragScripted(id, target);
                    await frames(3);      // drawn, the answer not in yet under an added latency (MS2_LIVE_NET_DELAY_MS)
                    GD.Print($"live: combat skill drag sent: the bar shows {hud.QuickSlotShownSkill(target)} on {target}, the server's page has {id} on {hud.QuickSlotOfSkill(id)}");
                    Shot("skilldrag-sent.png");
                    await until(() => hud.QuickSlotOfSkill(id) == target, 60 * 5); await frames(10);
                    GD.Print($"live: combat skill drag: {(dragged ? "dropped" : "not dropped")}, the server's page has it on {hud.QuickSlotOfSkill(id)}, the bar shows {hud.QuickSlotShownSkill(target)} there");
                    Shot("skilldrag.png");
                    Check("a learnt active skill and an empty quick slot", id != 0 && target >= 0);
                    Check($"the dropped skill {id} is on quick slot {target} of the server's page", dragged && hud.QuickSlotOfSkill(id) == target);
                    Check("the quick slot bar shows it", target >= 0 && hud.QuickSlotShownSkill(target) == (int)id);
                    break;
                }
                case "skillreset":     // a point applied (Job mode 9), then the reset button, its box's OK (Job mode 10): the server's book has the point, then not
                {
                    bool open = hud.SkillBookOpenScripted();
                    await until(() => hud.SkillBookTreeShown, 60 * 10); await frames(30);
                    uint id = hud.SkillBookLevelableScripted();
                    int before = hud.BookLevelScripted(id);
                    GD.Print($"live: combat skill reset: window {(open ? "open" : "refused")}, level {live.Me.User.Level}, skill {id} at {before}, {hud.SkillBookSlotState(id)}");
                    bool up = id != 0 && hud.SkillBookCallbackScripted("onSkillPointUp", (double)id);
                    bool applied = up && hud.SkillBookCallbackScripted("onApplySkill");
                    // a sub job rank above 1 (feature 0xca) asks which rank's tree first (OnApplyConfirm): its OK
                    await frames(20);
                    if (applied && Ms2Godot.Ui.MessageBoxLayer.Instance?.Shown == true)
                    {
                        Shot("skillreset-apply-box.png");
                        Ms2Godot.Ui.MessageBoxLayer.Instance.Tick(0);
                        Ms2Godot.Ui.MessageBoxLayer.Instance.Tick(1);
                        await frames(5);
                        Ms2Godot.Ui.MessageBoxLayer.Instance.Click(0);
                        GD.Print("live: combat skill reset: the apply's rank box answered OK");
                    }
                    await until(() => !hud.SkillBookWaiting && hud.BookLevelScripted(id) == before + 1, 60 * 5); await frames(10);
                    int after = hud.BookLevelScripted(id);
                    GD.Print($"live: combat skill reset: apply {(applied ? "sent" : "not sent")}, the book has {id} at {after}, waiting {hud.SkillBookWaiting}");
                    Shot("skillreset-applied.png");
                    Check($"a skill takes a point at level {live.Me.User.Level}", id != 0 && up);
                    Check($"the apply's answer has {id} at {before + 1}", applied && after == before + 1);
                    bool reset = hud.SkillBookCallbackScripted("onResetSkill");
                    await until(() => Ms2Godot.Ui.MessageBoxLayer.Instance?.Shown == true, 60 * 3); await frames(10);
                    bool box = Ms2Godot.Ui.MessageBoxLayer.Instance?.Shown == true;
                    Shot("skillreset-box.png");
                    // the reset box presets the shown rank's checkbox (PromptReset); the skill can be of the other rank: both
                    // ticked reset every rank (OnResetConfirm rank 0)
                    Ms2Godot.Ui.MessageBoxLayer.Instance?.Tick(0);
                    Ms2Godot.Ui.MessageBoxLayer.Instance?.Tick(1);
                    await frames(5);
                    Ms2Godot.Ui.MessageBoxLayer.Instance?.Click(0);
                    await until(() => !hud.SkillBookWaiting && hud.BookLevelScripted(id) <= 1, 60 * 5); await frames(10);
                    int back = hud.BookLevelScripted(id);
                    GD.Print($"live: combat skill reset: button {(reset ? "taken" : "refused")}, box {(box ? "shown" : "not shown")}, the book has {id} at {back}, waiting {hud.SkillBookWaiting}, {hud.SkillBookSlotState(id)}");
                    Shot("skillreset-done.png");
                    Check("the reset button asks first", reset && box);
                    // a reset puts every skill of the rank back to level 1, learnt only when it is learnt with the rank (SkillPointSimulator.ResetRank)
                    Check($"the reset's answer takes {id} from {after} back to 1 or unlearnt", back <= 1 && back < after && !hud.SkillBookWaiting);
                    break;
                }
                case "subjob":     // the skill window's rank buttons: below rank 2 the rank 2 one keeps the rank 1 tree; at rank 2 the rank 1 one, then the rank 2 one
                {
                    bool open = hud.SkillBookOpenScripted();
                    await until(() => hud.SkillBookTreeShown, 60 * 10); await frames(30);
                    int rank = hud.SkillBookJobRankScripted;
                    string first = hud.SkillBookRankScripted();
                    GD.Print($"live: combat sub job: window {(open ? "open" : "refused")}, job rank {rank}, opened on: {first}");
                    if (rank < 2)
                    {
                        bool took = hud.SkillBookCallbackScripted("onChangeSubJob", 1.0);
                        await frames(30);
                        string after = hud.SkillBookRankScripted();
                        GD.Print($"live: combat sub job: rank 2 button {(took ? "taken" : "refused")}: {after}");
                        Shot($"subjob-{rank}.png");
                        Check("below rank 2 the rank 2 button keeps the rank 1 tree", after?.StartsWith("rank 1", StringComparison.Ordinal) == true && after.EndsWith("ranks 1", StringComparison.Ordinal));
                    }
                    else
                    {
                        Check("at rank 2 the window opens on the rank 2 tree", first?.StartsWith("rank 2", StringComparison.Ordinal) == true && first.EndsWith("ranks 2", StringComparison.Ordinal));
                        hud.SkillBookCallbackScripted("onChangeSubJob", 0.0);
                        await frames(30);
                        string one = hud.SkillBookRankScripted();
                        GD.Print($"live: combat sub job: rank 1 button: {one}");
                        Shot("subjob-rank1.png");
                        Check("the rank 1 button shows the rank 1 tree", one?.StartsWith("rank 1", StringComparison.Ordinal) == true && one.EndsWith("ranks 1", StringComparison.Ordinal));
                        hud.SkillBookCallbackScripted("onChangeSubJob", 1.0);
                        await frames(30);
                        string two = hud.SkillBookRankScripted();
                        GD.Print($"live: combat sub job: rank 2 button: {two}");
                        Shot("subjob-rank2.png");
                        Check("the rank 2 button shows the rank 2 tree again", two == first);
                    }
                    break;
                }
                case "openchar":
                {
                    GD.Print($"live: combat char window: {(hud.OpenCharScripted() ? "open" : "refused")}");
                    await frames(60 * 4);
                    GD.Print($"live: combat guide state: {hud.GuideStateText()}");
                    break;
                }
                case "statplus":      // the character window (opened when shut) and the plus button of the first stat row: one stat point used
                {
                    bool open = hud.OpenMyInfoScripted();
                    await frames(120);
                    int before = live.Me.StatPoints.Remaining;
                    bool pressed = hud.PressStatPlusScripted(1);
                    await until(() => live.Me.StatPoints.Remaining != before, 60 * 5); await frames(30);
                    GD.Print($"live: combat stat plus: window {(open ? "open" : "refused")}, pressed {pressed}, remaining {before} -> {live.Me.StatPoints.Remaining}");
                    break;
                }
                case "statreset":      // the character window (opened when shut), its reset button and the yes of its box: the used points back
                {
                    bool open = hud.OpenMyInfoScripted();
                    await frames(120);
                    int used0 = live.Me.StatPoints.Used, remaining0 = live.Me.StatPoints.Remaining;
                    var shown0 = hud.ShownBoxScripted();
                    bool pressed = hud.PressStatResetScripted();
                    await frames(60);
                    var box = hud.ShownBoxScripted();
                    GD.Print($"live: combat stat reset: window {(open ? "open" : "refused")}, pressed {pressed}, box \"{(box != shown0 ? box?.Msg : null)}\"");
                    Shot("stat_reset_box.png");
                    if (box != null && box != shown0) hud.BagBoxAnswerScripted(box, 0, box.Extra);
                    await until(() => live.Me.StatPoints.Used != used0, 60 * 5); await frames(60);
                    GD.Print($"live: combat stat reset: used {used0} -> {live.Me.StatPoints.Used}, remaining {remaining0} -> {live.Me.StatPoints.Remaining}");
                    Check($"the stat points are back (used {used0} -> {live.Me.StatPoints.Used}, remaining {remaining0} -> {live.Me.StatPoints.Remaining})",
                        used0 > 0 && live.Me.StatPoints.Used == 0 && live.Me.StatPoints.Remaining == remaining0 + used0);
                    Shot("stat_reset.png");
                    break;
                }
                case "mailread":      // the open mail list's system tab and its first row read (the mail's read request)
                {
                    bool tab = hud.ClickMail("m_tab", "tab:0");
                    await frames(120);
                    bool row = hud.ClickMail("m_list", "row:0");
                    await frames(180);
                    GD.Print($"live: combat mail read: tab {(tab ? "clicked" : "not there")}, row {(row ? "clicked" : "not there")}, unread alarm {live.Mails.UnreadAlarm}");
                    break;
                }
                case "learningauto:off":      // the learning quest dialog stops opening by itself, for shots of the screen centre
                {
                    GD.Print($"live: combat learning quest auto open off: {(hud.LearningAutoOpenOffScripted() ? "set" : "no dialog")}");
                    break;
                }
                case "esc":
                {
                    GD.Print($"live: combat esc: {(hud.EscScripted() ? "taken" : "not taken")}");
                    await frames(60 * 4);
                    GD.Print($"live: combat guide state: {hud.GuideStateText()}");
                    break;
                }
                case "openbag":
                {
                    GD.Print($"live: combat bag: {(hud.OpenInventoryScripted() ? "open" : "refused")}");
                    await frames(60 * 4);
                    GD.Print($"live: combat guide state: {hud.GuideStateText()}");
                    break;
                }
                case "equipclick:right": case "equipclick:double":     // MS2_LIVE_COMBAT_STEP=equipclick:right|double — the real slot click on a fresh GM item
                {
                    int weapon = int.Parse(Env(Hook.LIVE_COMBAT_WEAPON, "0"));
                    string arg = step[(step.IndexOf(':') + 1)..];
                    int button = arg == "double" ? 0 : 1;
                    if (!live.Items.All.Any(e => e.Id == weapon))
                    {
                        GD.Print($"live: combat weapon item: {(hud.SubmitChatLine($"/item {weapon}") ? "sent" : "no chat window")}");
                        await until(() => live.Items.All.Any(e => e.Id == weapon), 60 * 10); await frames(60);
                    }
                    Check("the item is in the bag", live.Items.All.Any(e => e.Id == weapon));
                    GD.Print($"live: combat guide state: {hud.GuideStateText()}");
                    GD.Print($"live: combat slot click {arg}: {(hud.SlotClickScripted(weapon, button) ? "raised" : "no slot")}");
                    await until(() => live.Me.Equips?.Any(e => e.Id == weapon) == true, 60 * 6); await frames(60);
                    GD.Print($"live: combat guide state after: {hud.GuideStateText()}");
                    Check("the item is worn after the click", live.Me.Equips?.Any(e => e.Id == weapon) == true);
                    Shot("equipclick.png");
                    break;
                }
                case "unequip":
                {
                    // unequip:<item id>, or MS2_LIVE_COMBAT_WEAPON without one
                    int weapon = int.Parse(step.StartsWith("unequip:") ? step["unequip:".Length..] : Env(Hook.LIVE_COMBAT_WEAPON, "0"));
                    GD.Print($"live: combat unequip: {(hud.UnequipScripted(weapon) ? "sent" : "not worn")}");
                    await until(() => live.Me.Equips?.Any(e => e.Id == weapon) != true, 60 * 10); await frames(60);
                    Check("the weapon is off", live.Me.Equips?.Any(e => e.Id == weapon) != true);
                    break;
                }
                case "revivepaid":
                {
                    Check("the revival dialog is open", hud.RevivalUiUp());
                    long meso0 = live.Me.Meso, cost = hud.RevivalMesoCost();
                    GD.Print($"live: combat paid revive dialog: {hud.RevivalState()}, meso {meso0}, meso revives used {live.Me.MesoRevivalsUsed}");
                    GD.Print($"live: combat paid revive: {(hud.ReviveScripted(2) ? "sent" : "no dialog")}");
                    bool alive = false;
                    await until(() => alive = !live.Me.Dead, 60 * 15);
                    Check("the character is alive again after the paid revive", alive);
                    await frames(30);
                    GD.Print($"live: combat paid revived: meso {meso0} -> {live.Me.Meso}, meso revives used {live.Me.MesoRevivalsUsed}, " +
                        $"penalty count {live.Me.RevivalConfirmCount}, end tick {live.Me.RevivalEndTick}");
                    // an instant revive the server answers for free would pass the alive check alone; the dialog's cost is
                    // printed beside what the server took (a server that charges its own price differs here, it is not a FAIL)
                    await until(() => live.Me.Meso < meso0, 60 * 3);
                    GD.Print($"live: combat paid revive cost: dialog {cost}, taken {meso0 - live.Me.Meso} ({(meso0 - live.Me.Meso == cost ? "same" : "differs")})");
                    Check($"the paid revive took mesos ({meso0} -> {live.Me.Meso})", live.Me.Meso < meso0);
                    Shot("revived_paid.png");
                    break;
                }
                case "mobloot":
                {
                    // MS2_LIVE_COMBAT_MOB spawned and killed, again up to MS2_LIVE_LOOT_KILLS times until a kill drops an item (not a meso,
                    // a currency or a ball); then shots of the kill's drops on the ground, a run to each with the pickup key held, the bag after
                    // mobloot:<npc id> names the mob; mobmeso:<npc id> is one kill whose mesos are picked up, with no item check
                    bool mesoOnly = step.StartsWith("mobmeso:");
                    int mob = int.Parse(step.Length > 8 ? step[8..] : Env(Hook.LIVE_COMBAT_MOB, "0")), most = mesoOnly ? 1 : int.Parse(Env(Hook.LIVE_LOOT_KILLS, "8"));
                    string tag = mesoOnly ? "mobmeso" : "mobloot";
                    var made = new System.Collections.Generic.List<Ms2.Net.Packets.FieldAddItem>();
                    void Made(Ms2.Net.Packets.FieldAddItem d, bool shown) { if (shown) made.Add(d); }
                    live.DropAdded += Made;
                    static bool IsItem(Ms2.Net.Packets.FieldAddItem d) => !d.IsMeso && !Ms2.Formats.World.DropPickup.IsCurrencyId(d.ItemId) && !Ms2.Formats.World.DropPickup.IsSpecialId(d.ItemId);
                    var mine = new System.Collections.Generic.List<Ms2.Net.Packets.FieldAddItem>();
                    int kill = 0;
                    // the mesos before the first kill: a meso the player stands on is picked as it lands, before the run to the drops
                    long mesoStart = mesoDelta;
                    // the bag the same: an item the player stands on is picked as it lands, so the run's own baseline already holds it
                    long bagStart = BagSum(live);
                    // and per item id: another item landing in the bag in the meantime (a quest reward, a GM item) must not
                    // pass for the dropped one
                    var heldStart = new System.Collections.Generic.Dictionary<int, long>();
                    foreach (var e in live.Items.All) heldStart[e.Id] = heldStart.GetValueOrDefault(e.Id) + e.Amount;
                    long Held(int id) { long n = 0; foreach (var e in live.Items.All) if (e.Id == id) n += e.Amount; return n; }
                    for (; kill < most && !mine.Any(IsItem); kill++)
                    {
                        int added = npcs;
                        hud.SubmitChatLine("/npc " + mob);
                        await until(() => npcs > added, 60 * 15); await frames(60);
                        var target = lastNpc;
                        if (target == null || npcs == added) { Check("the mob is in the field", false); break; }
                        int deadBefore = kills, press = 0;
                        bool Gone() => kills > deadBefore || !GodotObject.IsInstanceValid(target.Root) || live.NpcDead(target.ObjectId);
                        int presses = int.Parse(Env(Hook.LIVE_COMBAT_PRESSES, "30"));
                        for (; press < presses && !Gone(); press++) { hud.FaceScripted(target.Position); await frames(20); hud.AttackScripted(); await frames(60); }
                        // MS2_LIVE_LOOT_FINISH=1: a mob still up after the presses is finished by the GM kill near the player (the
                        // server's kill goes through the same death and the same drops, the player its damage dealer); =all kills
                        // every mob and NPC of the field instead, for a server whose kill near finds none
                        if (!Gone() && Env(Hook.LIVE_LOOT_FINISH, "0") is "1" or "all") { hud.SubmitChatLine(Env(Hook.LIVE_LOOT_FINISH, "0") == "all" ? "/kill all" : "/kill near --distance 600"); await until(Gone, 60 * 5); }
                        await until(() => made.Any(d => d.SourceObjectId == target.ObjectId), 60 * 6); await frames(60 * 3);
                        mine = made.Where(d => d.SourceObjectId == target.ObjectId).ToList();
                        GD.Print($"live: combat mobloot kill {kill}: npc {target.ObjectId} dead {Gone()} after {press} press(es), drops {string.Join(" ", mine.Select(d => $"{d.ItemId}x{d.Amount}/r{d.Rarity}"))}");
                    }
                    live.DropAdded -= Made;
                    var items = mine.Where(IsItem).ToList();
                    if (!mesoOnly) Check($"a kill dropped an item ({kill} kill(s); {string.Join(" ", items.Select(d => d.ItemId))})", items.Count > 0);
                    else Check($"the kill dropped mesos ({string.Join(" ", mine.Where(d => d.IsMeso).Select(d => d.Amount))})", mine.Any(d => d.IsMeso));
                    foreach (var d in mine)
                        if (live.DropShown(d.ObjectId) is { } s)
                            GD.Print($"live: combat mobloot drop {d.ObjectId} item {d.ItemId} rarity {d.Rarity}: state {s.State}, grade effect {s.Glow}, beEffect {s.BeEffect}, at {FieldPortals.ToMs2(s.At)} (packet {d.Position}), player at {FieldPortals.ToMs2(live.OwnPlayer.GlobalPosition)}");
                    // a run to near the first item drop (the pickup key up), so the shot has the drops in the middle of the view
                    if ((items.Count > 0 ? items : mine).FirstOrDefault() is { } first)
                    {
                        for (int n = 0; n < 60 * 8 && live.DropShown(first.ObjectId) is { } fs && hud.DriveTowardScripted(fs.At, false) > 300; n++) await frames(1);
                        hud.DriveEnd();
                    }
                    await frames(60); Shot(tag + "_ground.png");
                    if (flow.GetViewport().GetCamera3D() is { } cam)
                        foreach (var d in mine)
                            if (live.DropShown(d.ObjectId) is { } s && !cam.IsPositionBehind(s.At))
                                GD.Print($"live: combat mobloot drop {d.ObjectId} item {d.ItemId} on the shot at {cam.UnprojectPosition(s.At)}");
                    long bag0 = BagSum(live), meso0 = mesoDelta;
                    live.PickupKeyHeld = true;
                    foreach (var d in mine.OrderBy(d => d.IsMeso ? 0 : 1))
                    {
                        for (int n = 0; n < 60 * 10 && live.DropShown(d.ObjectId) is { } s; n++)
                        {
                            float dist = hud.DriveTowardScripted(s.At, false);
                            if (dist < 50) hud.DriveEnd();
                            await frames(1);
                        }
                        hud.DriveEnd();
                        GD.Print($"live: combat mobloot pickup {d.ObjectId} item {d.ItemId}: {(live.DropShown(d.ObjectId) == null ? "gone" : "still there")}");
                    }
                    await until(() => BagSum(live) != bag0 || !items.Any(), 60 * 5); await frames(90);
                    live.PickupKeyHeld = false;
                    if (!mesoOnly) Check($"the bag took the item ({bagStart} -> {bag0} -> {BagSum(live)}; held {string.Join(" ", items.Select(i => $"{i.ItemId}:{heldStart.GetValueOrDefault(i.ItemId)}->{Held(i.ItemId)}"))})",
                        items.Any(i => Held(i.ItemId) > heldStart.GetValueOrDefault(i.ItemId)));
                    if (mine.Any(d => d.IsMeso)) Check($"the meso count changed ({mesoDelta - mesoStart}, {mesoDelta - meso0} on the run)", mesoDelta > mesoStart);
                    Shot(tag + "_picked.png");
                    GD.Print($"live: combat bag: {(hud.OpenInventoryScripted() ? "open" : "refused")}");
                    await frames(60);
                    if (items.FirstOrDefault() is { } shown && live.Inventory?.TabOfItem(shown.ItemId) is int tab)
                        GD.Print($"live: combat bag tab {tab} of item {shown.ItemId}: {(hud.InventoryTabScripted(tab) ? "shown" : "not shown")}");
                    await frames(60); Shot(tag + "_bag.png");
                    break;
                }
                case "orbpick":
                {
                    // orbpick:<npc id>[:<orb id>]: an elite whose hits roll the SP and EP orb drop box (globalHitDropBoxId 100000) is
                    // spawned and hit (again, up to three spawns) until a hit drops the orb (90000009 / 90000010, any orb without an id;
                    // the GM item command gives a currency id straight to the player and cannot drop one), and the pickup key is held at
                    // it. InitDrop gives the orb the DropSPEPBall constants (LoadSpepBallConstants, dropitem.cpp:269-270, :1093-1102), so
                    // the key reaches it as far as DropSPEPBallMaxLength and the pickup flies it to DropSPEPBallTargetZPos above the
                    // player; FUN_141190900 sends it with no bag-full refusal (:954-958), auto loot takes it whatever its switches (a special id, FUN_141261340), and the
                    // server's pickup carries the EP gained for the EP orb (scenestategame.cpp:2438)
                    string[] arg = step[8..].Split(':');
                    int mob = int.Parse(arg[0]), want = arg.Length > 1 ? int.Parse(arg[1]) : 0;
                    bool Wanted(int id) => want == 0 ? Ms2.Formats.World.DropPickup.IsSpepBallId(id) : id == want;
                    var notices = new System.Collections.Generic.List<int>();
                    var made = new System.Collections.Generic.List<Ms2.Net.Packets.FieldAddItem>();
                    var sets = new System.Collections.Generic.Dictionary<int, (Ms2.Formats.World.DropConstants Set, bool SpepBall)?>();
                    var picks = new System.Collections.Generic.List<Ms2.Net.Packets.FieldPickupItem>();
                    var autoAsked = new System.Collections.Generic.HashSet<int>();
                    void Notice(int n) => notices.Add(n);
                    void Made(Ms2.Net.Packets.FieldAddItem d, bool shown) { if (shown && Ms2.Formats.World.DropPickup.IsSpepBallId(d.ItemId)) { made.Add(d); sets[d.ObjectId] = live.DropSet(d.ObjectId); } }
                    void Pick(Ms2.Net.Packets.FieldPickupItem x) => picks.Add(x);
                    void Auto(int objectId) => autoAsked.Add(objectId);
                    live.DropAdded += Made;
                    live.DropPickupRead += Pick;
                    live.DropAutoRequest += Auto;
                    live.DropNotice += Notice;
                    int press = 0, spawns = 0, presses = int.Parse(Env(Hook.LIVE_COMBAT_PRESSES, "40"));
                    for (; spawns < 3 && !made.Any(d => Wanted(d.ItemId)) && !live.Me.Dead; spawns++)
                    {
                        int added = npcs;
                        hud.SubmitChatLine("/npc " + mob);
                        await until(() => npcs > added, 60 * 15); await frames(60);
                        var target = lastNpc;
                        if (target == null || npcs == added) break;
                        for (; press < presses && !made.Any(d => Wanted(d.ItemId)) && !live.Me.Dead && GodotObject.IsInstanceValid(target.Root) && !live.NpcDead(target.ObjectId); press++)
                        {
                            hud.FaceScripted(target.Position); await frames(20); hud.AttackScripted();
                            // auto loot can take the orb on the hit: the pickup shots come at once (the EP gauge shows about 1.45 s)
                            await until(() => picks.Any(x => x.Picked && made.Any(d => d.ObjectId == x.ObjectId && Wanted(d.ItemId))), 60);
                        }
                        await until(() => made.Any(d => Wanted(d.ItemId)), 60 * 2);
                    }
                    live.DropAdded -= Made;
                    var drop = made.FirstOrDefault(d => Wanted(d.ItemId));
                    int item = drop?.ItemId ?? want;
                    GD.Print($"live: combat orbpick npc {mob}: {spawns} spawn(s), {press} press(es), orbs {string.Join(" ", made.Select(d => $"{d.ItemId}x{d.Amount}"))}{(live.Me.Dead ? ", the player died" : "")}");
                    Check($"a hit on npc {mob} dropped the orb {(want == 0 ? "" : want.ToString())}", drop != null);
                    if (drop != null)
                    {
                        var set = sets.GetValueOrDefault(drop.ObjectId);
                        GD.Print($"live: combat orbpick {item}: range {set?.Set.MaxLength}, target z {set?.Set.TargetZ}, pickup vel {set?.Set.PickUpVel}, gravity {set?.Set.PickUpGravity}, hover {set?.Set.RotateTime}s x{set?.Set.RotateVel}");
                        Check("the orb takes the SPEP ball constants", set?.SpepBall == true);
                        if (live.DropShown(drop.ObjectId) != null) { await frames(10); Shot($"orb_{item}_ground.png"); }
                        // MS2_LIVE_ORB_DRAIN=<skill>x<count>[x<gap frames>]: the skill cast toward the orb that many times before
                        // the pickup, so the EP ball lands on a drained EP (the own EP gauge's refill, scenestategame.cpp:2445)
                        if (Env(Hook.LIVE_ORB_DRAIN, "").Split('x') is { Length: >= 2 } drain && live.DropShown(drop.ObjectId) is { } at)
                        {
                            int gap = drain.Length > 2 ? int.Parse(drain[2]) : 15;
                            for (int i = 0, count = int.Parse(drain[1]); i < count && !picks.Any(x => x.ObjectId == drop.ObjectId && x.Picked); i++)
                            {
                                hud.FaceScripted(at.At);
                                GD.Print($"live: combat orbpick drain {drain[0]}: {(hud.CastSkillScripted(uint.Parse(drain[0])) ? "cast" : "refused")}, EP {Ms2Godot.Ui.StubHudData.Instance.EpCurrent}");
                                for (int f = 0; f < gap && !picks.Any(x => x.ObjectId == drop.ObjectId && x.Picked); f++) await frames(1);
                            }
                        }
                        live.PickupKeyHeld = true;
                        bool shot = false;
                        for (int n = 0; n < 60 * 8 && !picks.Any(x => x.ObjectId == drop.ObjectId && x.Picked); n++)
                        {
                            if (live.DropShown(drop.ObjectId) is { } s && hud.DriveTowardScripted(s.At, false) < 50) hud.DriveEnd();
                            await frames(1);
                        }
                        // the frame the pickup was read on and a few after (the own EP gauge's SetEp runs for about 1.45 s)
                        if (picks.Any(x => x.ObjectId == drop.ObjectId && x.Picked)) { Shot($"orb_{item}_picked.png"); await frames(3); Shot($"orb_{item}_picked2.png"); }
                        hud.DriveEnd();
                        for (int n = 0; n < 60 && live.DropShown(drop.ObjectId) is { } s; n++)
                        {
                            if (!shot && s.State == Ms2.Formats.World.DropMotion.FlyToPicker) { shot = true; Shot($"orb_{item}_fly.png"); }
                            await frames(1);
                        }
                        live.PickupKeyHeld = false;
                        var got = picks.FirstOrDefault(x => x.ObjectId == drop.ObjectId && x.Picked);
                        GD.Print($"live: combat orbpick {item}: picked {got != null} by {got?.PickerId} ({(autoAsked.Contains(drop.ObjectId) ? "auto loot" : "the key")}) ep +{got?.Ep} (ep ball {got?.EpBall}), notices {string.Join(" ", notices.Select(x => $"0x{x:x}"))}, the hud EP {Ms2Godot.Ui.StubHudData.Instance.EpCurrent}/{Ms2Godot.Ui.StubHudData.Instance.EpMax}");
                        Check($"the orb {item} was picked up by the player", got != null && got.PickerId == live.SelfObjectId);
                        Check("no bag-full refusal came", !notices.Contains(Ms2.Formats.World.DropPickup.BagFullNotice));
                        if (item == Ms2.Net.Packets.FieldPickupItem.EpItemId) Check($"the EP orb's pickup carries the EP gained (+{got?.Ep})", got?.EpBall == true);
                        await frames(60); Shot($"orb_{item}_after.png");
                    }
                    live.DropPickupRead -= Pick;
                    live.DropAutoRequest -= Auto;
                    live.DropNotice -= Notice;
                    break;
                }
                case "bagfull":
                {
                    // bagfull:<item id>: the GM item command fills the item's tab (a non-stacking item takes every free cell), the same
                    // item is dropped by the player, and the pickup key is held at the drop. CDropItem::FUN_141190900's bag test refuses
                    // the request: notice 0x43 and the bag-full system sound, the drop left on the ground and the bag unchanged
                    int item = int.Parse(step[8..]);
                    var notices = new System.Collections.Generic.List<int>();
                    var sounds = new System.Collections.Generic.List<(string Key, bool Played)>();
                    var made = new System.Collections.Generic.List<Ms2.Net.Packets.FieldAddItem>();
                    void Notice(int n) => notices.Add(n);
                    void Sound(string k, bool played) => sounds.Add((k, played));
                    void Made(Ms2.Net.Packets.FieldAddItem d, bool shown) { if (shown && d.ItemId == item) made.Add(d); }
                    long bag0 = BagSum(live);
                    GD.Print($"live: combat bagfull give {item}: {(hud.SubmitChatLine($"/item {item} --amount 500") ? "sent" : "no chat window")}");
                    await until(() => BagSum(live) > bag0, 60 * 10); await frames(60 * 3);
                    int tab = live.Inventory?.TabOfItem(item) ?? -1;
                    Check($"the item's tab {tab} is full ({bag0} -> {BagSum(live)})", tab >= 0 && live.Inventory?.HasEmptyCell(tab) == false);
                    live.DropAdded += Made;
                    GD.Print($"live: combat bagfull drop {item}: {(hud.SubmitChatLine($"/item {item} --drop") ? "sent" : "no chat window")}");
                    await until(() => made.Count > 0, 60 * 10); await frames(60 * 2);
                    live.DropAdded -= Made;
                    var drop = made.FirstOrDefault();
                    Check("the dropped item is in the field", drop != null);
                    if (drop == null) break;
                    long bag1 = BagSum(live);
                    await frames(30); Shot("bagfull_ground.png");
                    live.DropNotice += Notice;
                    live.DropSystemSound += Sound;
                    live.PickupKeyHeld = true;
                    for (int n = 0; n < 60 * 8 && live.DropShown(drop.ObjectId) is { } s && !notices.Contains(Ms2.Formats.World.DropPickup.BagFullNotice); n++)
                    {
                        if (hud.DriveTowardScripted(s.At, false) < 50) hud.DriveEnd();
                        await frames(1);
                    }
                    hud.DriveEnd();
                    await frames(20); Shot("bagfull_notice.png");
                    await frames(60 * 2);
                    live.PickupKeyHeld = false;
                    live.DropNotice -= Notice;
                    live.DropSystemSound -= Sound;
                    GD.Print($"live: combat bagfull: notices {string.Join(" ", notices.Distinct().Select(n => $"0x{n:x}"))} ({notices.Count}), sounds {string.Join(" ", sounds.Distinct().Select(x => $"{x.Key}:{(x.Played ? "played" : "not played")}"))} ({sounds.Count})");
                    Check("the bag-full notice came", notices.Contains(Ms2.Formats.World.DropPickup.BagFullNotice));
                    Check("the bag-full sound played", sounds.Any(x => x.Key == Ms2.Formats.World.DropPickup.BagFullSound && x.Played));
                    Check($"the drop stays and the bag is unchanged ({bag1} -> {BagSum(live)})", live.DropShown(drop.ObjectId) != null && BagSum(live) == bag1);
                    break;
                }
                case "autoloot":
                {
                    // autoloot:<npc id>: auto loot off (the options block, as the item-get dialog sets it) while the mob is killed, up
                    // to MS2_LIVE_LOOT_KILLS times until it drops an item; then the character file's options back and a run to the drop
                    // with the pickup key up. MyPC::FUN_141530db0 requests it on its own (mypc.cpp:4724-4734) and the bag takes it.
                    // autofull:<npc id>: before the options come back the drop's tab is filled (the GM item command, the drop's own item
                    // to the last cell and stack), so the request is refused: notice 0x43, the server's refusal mode 1, which clears the
                    // request flag (scenestategame.cpp:2450-2454), and auto loot asks again once the repeat delay is over.
                    bool full = step.StartsWith("autofull:");
                    int mob = int.Parse(step[9..]), most = int.Parse(Env(Hook.LIVE_LOOT_KILLS, "8"));
                    var options = GameOptions.AutoLoot;
                    var saved = options.Clone();
                    options.CopyFrom(new Ms2.Formats.Options.GameOption.AutoLoot { Pet = false });
                    var made = new System.Collections.Generic.List<Ms2.Net.Packets.FieldAddItem>();
                    void Made(Ms2.Net.Packets.FieldAddItem d, bool shown) { if (shown) made.Add(d); }
                    static bool IsItem(Ms2.Net.Packets.FieldAddItem d) => !d.IsMeso && !Ms2.Formats.World.DropPickup.IsCurrencyId(d.ItemId) && !Ms2.Formats.World.DropPickup.IsSpecialId(d.ItemId);
                    live.DropAdded += Made;
                    Ms2.Net.Packets.FieldAddItem drop = null;
                    for (int kill = 0; kill < most && drop == null; kill++)
                    {
                        int added = npcs;
                        hud.SubmitChatLine("/npc " + mob);
                        await until(() => npcs > added, 60 * 15); await frames(60);
                        var target = lastNpc;
                        if (target == null || npcs == added) { Check("the mob is in the field", false); break; }
                        int deadBefore = kills, press = 0;
                        bool Gone() => kills > deadBefore || !GodotObject.IsInstanceValid(target.Root) || live.NpcDead(target.ObjectId);
                        int presses = int.Parse(Env(Hook.LIVE_COMBAT_PRESSES, "30"));
                        for (; press < presses && !Gone(); press++) { hud.FaceScripted(target.Position); await frames(20); hud.AttackScripted(); await frames(60); }
                        // MS2_LIVE_LOOT_FINISH=1 or all: a mob still up is finished by the GM kill, as in mobloot
                        if (!Gone() && Env(Hook.LIVE_LOOT_FINISH, "0") is "1" or "all") { hud.SubmitChatLine(Env(Hook.LIVE_LOOT_FINISH, "0") == "all" ? "/kill all" : "/kill near --distance 600"); await until(Gone, 60 * 5); }
                        await until(() => made.Any(d => d.SourceObjectId == target.ObjectId), 60 * 6); await frames(60 * 3);
                        drop = made.FirstOrDefault(d => d.SourceObjectId == target.ObjectId && IsItem(d) && live.DropShown(d.ObjectId) != null);
                        GD.Print($"live: combat autoloot kill {kill}: npc {target.ObjectId} dead {Gone()} after {press} press(es), drops {string.Join(" ", made.Where(d => d.SourceObjectId == target.ObjectId).Select(d => $"{d.ItemId}x{d.Amount}/r{d.Rarity}/kind 0x{d.DropKind:x}"))}");
                    }
                    live.DropAdded -= Made;
                    Check("a kill dropped an item that stays with auto loot off", drop != null);
                    if (drop == null) { options.CopyFrom(saved); break; }
                    var on = saved.Clone();
                    var kinds = Kinds();
                    int type = kinds.TypeOf(drop.ItemId);
                    if (drop.DropKind == 0x3ed) on.Other = true;   // such a drop needs the "other" switch, off in the default file
                    GD.Print($"live: combat autoloot drop {drop.ObjectId} item {drop.ItemId} type {type} rarity {drop.Rarity} kind 0x{drop.DropKind:x}: the options take it {on.Takes(drop.ItemId, type, drop.Rarity, drop.DropKind == 0x3ed, live.Me.User?.Level)}");
                    if (full)
                    {
                        // the room the item has in its tab: every empty cell at SlotMax and what its own stacks still take
                        int tab = live.Inventory.TabOfItem(drop.ItemId);
                        long slotMax = Math.Max(1u, kinds.SlotMax(drop.ItemId));
                        var cells = live.Inventory.Cells(tab);
                        long room = cells.Count(c => c.Empty) * slotMax + cells.Where(c => !c.Empty && c.ItemId == drop.ItemId).Sum(c => Math.Max(0, slotMax - c.Amount));
                        long had = BagSum(live);
                        GD.Print($"live: combat autofull fill tab {tab} with {room} of {drop.ItemId} (slot max {slotMax}): {(hud.SubmitChatLine($"/item {drop.ItemId} --amount {room}") ? "sent" : "no chat window")}");
                        await until(() => live.Inventory.HasEmptyCell(tab) == false, 60 * 10); await frames(60 * 2);
                        Check($"the drop's tab {tab} is full ({had} -> {BagSum(live)})", live.Inventory.HasEmptyCell(tab) == false);
                    }
                    var asks = new System.Collections.Generic.List<(uint At, string What)>();
                    void Ask(int id) { if (id == drop.ObjectId) asks.Add(((uint)Time.GetTicksMsec(), "request")); }
                    void Refused(int id, int mode) { if (id == drop.ObjectId) asks.Add(((uint)Time.GetTicksMsec(), $"refused mode {mode}")); }
                    void Notice(int n) { if (n == Ms2.Formats.World.DropPickup.BagFullNotice) asks.Add(((uint)Time.GetTicksMsec(), "notice 0x43")); }
                    var sounds = new System.Collections.Generic.List<(string Key, bool Played)>();
                    void Sound(string k, bool played) => sounds.Add((k, played));
                    live.DropAutoRequest += Ask; live.DropRefused += Refused; live.DropNotice += Notice; live.DropSystemSound += Sound;
                    long bag0 = BagSum(live);
                    live.PickupKeyHeld = false;
                    options.CopyFrom(on);
                    for (int n = 0; n < 60 * 8 && live.DropShown(drop.ObjectId) is { } s && asks.Count == 0; n++)
                    {
                        if (hud.DriveTowardScripted(s.At, false) < 40) hud.DriveEnd();
                        await frames(1);
                    }
                    hud.DriveEnd();
                    await frames(20); Shot(full ? "autofull_asked.png" : "autoloot_asked.png");
                    // MS2_LIVE_LOOT_NO_REFUSAL=1: a server that answers a full-bag request with nothing (no mode 1)
                    bool refuses = Env(Hook.LIVE_LOOT_NO_REFUSAL, "0") != "1";
                    if (full && refuses) await until(() => asks.Count(a => a.What == "request") >= 3, 60 * 8);
                    else if (full) await frames(60 * 8);
                    else await until(() => live.DropShown(drop.ObjectId) == null && BagSum(live) > bag0, 60 * 5);
                    await frames(60);
                    live.DropAutoRequest -= Ask; live.DropRefused -= Refused; live.DropNotice -= Notice; live.DropSystemSound -= Sound;
                    options.CopyFrom(saved);
                    uint t0 = asks.Count > 0 ? asks[0].At : 0;
                    GD.Print($"live: combat {(full ? "autofull" : "autoloot")}: {string.Join(", ", asks.Select(a => $"{a.What} +{a.At - t0} ms"))}; key held {live.PickupKeyHeld}; "
                        + $"sounds {string.Join(" ", sounds.Select(x => $"{x.Key}:{(x.Played ? "played" : "not played")}"))}");
                    Shot(full ? "autofull_after.png" : "autoloot_after.png");
                    if (!full)
                    {
                        Check("auto loot asked for the drop with the pickup key up", asks.Any(a => a.What == "request"));
                        Check($"the bag took the item ({bag0} -> {BagSum(live)})", BagSum(live) > bag0 && live.DropShown(drop.ObjectId) == null);
                        break;
                    }
                    var seq = asks.Where(a => a.What != "notice 0x43").Select(a => a.What).ToList();
                    if (!refuses)
                        // no refusal clears the request flag, so auto loot does not ask again (OnFieldPickupItem mode 1 is what clears it)
                        Check($"one auto request, and none after it with no refusal ({string.Join(" > ", seq)})", seq.Count == 1 && seq[0] == "request");
                    else
                    {
                        bool alternates = seq.Count >= 3 && seq.Select((w, i) => w == (i % 2 == 0 ? "request" : "refused mode 1")).All(x => x);
                        Check($"each auto request waits for the mode 1 refusal before the next ({string.Join(" > ", seq)})", alternates);
                        var reqs = asks.Where(a => a.What == "request").Select(a => a.At).ToList();
                        Check($"the next request comes after the repeat delay ({string.Join(" ", reqs.Zip(reqs.Skip(1), (x, y) => y - x))} ms)", reqs.Count >= 2 && reqs.Zip(reqs.Skip(1), (x, y) => y - x).All(d => d >= Ms2.Formats.World.DropPickup.RepeatDelayMs));
                    }
                    Check("the bag-full notice came with the requests", asks.Any(a => a.What == "notice 0x43"));
                    Check("the bag-full sound played", sounds.Any(x => x.Key == Ms2.Formats.World.DropPickup.BagFullSound && x.Played));
                    Check($"the drop stays and the bag is unchanged ({bag0} -> {BagSum(live)})", live.DropShown(drop.ObjectId) != null && BagSum(live) == bag0);
                    break;
                }
                case "petloot":
                {
                    // petloot:<npc id>: with the own pet summoned (a petuse step before) and auto loot off, the mob is killed up to
                    // MS2_LIVE_LOOT_KILLS times until it drops; the player stands and the pickup key stays up, so only the pet's pick
                    // (CPet::FUN_140b10400, every 100 ms while the pet's emotion is battle) can ask for the drops. Logged: the pet's
                    // battle state and loot flags, each pet request and what the bag got.
                    // petloot:item:<item id> drops that item at the player (the GM item command's drop) instead of a kill.
                    int dropItem = step.StartsWith("petloot:item:") ? int.Parse(step[13..]) : 0;
                    int mob = dropItem != 0 ? 0 : int.Parse(step[8..]), most = int.Parse(Env(Hook.LIVE_LOOT_KILLS, "8"));
                    var options = GameOptions.AutoLoot;
                    var saved = options.Clone();
                    options.CopyFrom(new Ms2.Formats.Options.GameOption.AutoLoot { Pet = false });
                    live.PickupKeyHeld = false;
                    var made = new System.Collections.Generic.List<Ms2.Net.Packets.FieldAddItem>();
                    var petAsks = new System.Collections.Generic.List<(int Drop, int Pet, uint At)>();
                    void Made(Ms2.Net.Packets.FieldAddItem d, bool shown) { if (shown) made.Add(d); }
                    void PetAsk(int d, int pet) => petAsks.Add((d, pet, (uint)Time.GetTicksMsec()));
                    live.DropAdded += Made; live.DropPetRequest += PetAsk;
                    long bag0 = BagSum(live);
                    if (dropItem != 0)
                    {
                        hud.SubmitChatLine($"/item {dropItem} --drop");
                        await until(() => made.Count > 0, 60 * 10);
                        GD.Print($"live: combat petloot drop: item {dropItem}, drops {made.Count}");
                    }
                    for (int kill = 0; dropItem == 0 && kill < most && made.Count == 0; kill++)
                    {
                        int added = npcs;
                        hud.SubmitChatLine("/npc " + mob);
                        await until(() => npcs > added, 60 * 15); await frames(60);
                        var target = lastNpc;
                        if (target == null || npcs == added) { Check("the mob is in the field", false); break; }
                        int deadBefore = kills, press = 0;
                        bool Gone() => kills > deadBefore || !GodotObject.IsInstanceValid(target.Root) || live.NpcDead(target.ObjectId);
                        int presses = int.Parse(Env(Hook.LIVE_COMBAT_PRESSES, "30"));
                        for (; press < presses && !Gone(); press++) { hud.FaceScripted(target.Position); await frames(20); hud.AttackScripted(); await frames(60); }
                        if (!Gone()) { hud.SubmitChatLine("/kill near --distance 600"); await until(Gone, 60 * 5); }
                        await until(() => made.Count > 0, 60 * 6);
                        GD.Print($"live: combat petloot kill {kill}: npc {target.ObjectId} dead {Gone()} after {press} press(es), drops {made.Count}");
                    }
                    int battleFrames = 0, petFrames = 0;
                    await until(() =>
                    {
                        if (live.OwnPetForPick() is { } p) { petFrames++; if (p.Battle) battleFrames++; }
                        return petAsks.Count > 0 && made.All(d => live.DropShown(d.ObjectId) == null);
                    }, 60 * 10);
                    await frames(60 * 2);
                    live.DropAdded -= Made; live.DropPetRequest -= PetAsk;
                    options.CopyFrom(saved);
                    var pet = live.OwnPetForPick();
                    GD.Print($"live: combat petloot: pet {pet?.Id ?? 0} battle {pet?.Battle} ({battleFrames}/{petFrames} frames while waiting) row {pet?.HasRow} loot {(live.Pets.Loot is { } l ? l.ToString() : "none")}; "
                        + $"drops {string.Join(" ", made.Select(d => $"{d.ObjectId}:{d.ItemId}/r{d.Rarity}/kind 0x{d.DropKind:x}{(live.DropShown(d.ObjectId) == null ? " gone" : " stays")}"))}; "
                        + $"pet requests {string.Join(" ", petAsks.Select(a => $"{a.Drop}@{a.At - (petAsks.Count > 0 ? petAsks[0].At : 0)}"))}; bag {bag0} -> {BagSum(live)}");
                    Shot("petloot_after.png");
                    Check("the own pet is summoned", pet != null);
                    Check("a kill dropped something", made.Count > 0);
                    Check($"the pet asked for a drop ({petAsks.Count} request(s))", petAsks.Count > 0);
                    break;
                }
                case "watchdrops":
                {
                    // MS2_LIVE_WATCH_SECONDS of the field's drops (another player's kill): each add made or not, the pickup key held
                    // where the player stands; checks: drops came, and none owned by another player was made or picked here
                    int secs = int.Parse(Env(Hook.LIVE_WATCH_SECONDS, "90"));
                    var seen = new System.Collections.Generic.List<(Ms2.Net.Packets.FieldAddItem D, bool Made)>();
                    void Seen(Ms2.Net.Packets.FieldAddItem d, bool shown) => seen.Add((d, shown));
                    live.DropAdded += Seen;
                    long bag0 = BagSum(live), meso0 = mesoDelta;
                    bool shot = false;
                    live.PickupKeyHeld = true;
                    ulong end = Time.GetTicksMsec() + (ulong)secs * 1000;      // seconds, not frames: two clients on one machine run slow
                    while (Time.GetTicksMsec() < end)
                    {
                        await frames(30);
                        if (!shot && seen.Count > 0) { await frames(120); Shot("watch_drops.png"); shot = true; }
                    }
                    live.PickupKeyHeld = false;
                    live.DropAdded -= Seen;
                    long own = live.CharacterId;
                    var others = seen.Where(s => s.D.OwnerType <= 1 && s.D.OwnerUid != own).ToList();
                    GD.Print($"live: combat watchdrops: {seen.Count} add(s): {string.Join(" ", seen.Select(s => $"{s.D.ItemId}x{s.D.Amount}/owner{s.D.OwnerType}:{(s.D.OwnerUid == own ? "me" : s.D.OwnerUid.ToString())}/{(s.Made ? "made" : "not made")}"))}");
                    Check($"another player's drops came ({others.Count})", others.Count > 0);
                    Check("none of another player's drops was made here", others.All(s => !s.Made));
                    Check($"the bag and meso are unchanged ({bag0} -> {BagSum(live)}, meso {mesoDelta - meso0})", BagSum(live) == bag0 && mesoDelta == meso0);
                    Shot("watch_end.png");
                    break;
                }
                case "loot":
                {
                    int item = int.Parse(Env(Hook.LIVE_COMBAT_ITEM, "0")), meso = int.Parse(Env(Hook.LIVE_COMBAT_MESO, "500"));
                    int mesoItem = int.Parse(Env(Hook.LIVE_COMBAT_MESO_ITEM, "90000001"));
                    long bag0 = BagSum(live);
                    GD.Print($"live: combat drop item: {(hud.SubmitChatLine($"/item {item} --drop") ? "sent" : "no chat window")}");
                    await frames(120); Shot("loot_item_dropped.png");
                    live.PickupKeyHeld = true;      // the pickup key held (the key handler's flag)
                    await until(() => BagSum(live) != bag0, 60 * 10); await frames(60);
                    live.PickupKeyHeld = false;
                    Check($"the bag changed ({bag0} -> {BagSum(live)})", BagSum(live) != bag0);
                    Shot("loot_item_picked.png");
                    GD.Print($"live: combat drop meso: {(hud.SubmitChatLine($"/item {mesoItem} --amount {meso} --drop") ? "sent" : "no chat window")}");
                    await frames(120); Shot("loot_meso_dropped.png");
                    live.PickupKeyHeld = true;
                    await until(() => mesoDelta > 0, 60 * 10); await frames(60);
                    live.PickupKeyHeld = false;
                    Check($"the meso count changed ({mesoDelta})", mesoDelta > 0);
                    Shot("loot_meso_picked.png");
                    break;
                }
                default: GD.Print($"live: combat: unknown step {step}"); break;
            }
        }
        }
        finally
        {
            live.DamageNumbered -= onDamageNumbered;
            live.NpcExpShown -= onNpcExpShown;
            live.ExpGained -= onExpGained;
            live.NpcAdded -= onNpcAdded;
            live.NpcRemoved -= onNpcRemoved;
            live.Quests.ProgressUpdated -= onQuestProgress;
            live.MesoChanged -= onMesoChanged;
        }
    }
#endif

    /// <summary>The survskin step's category order: the tail, the glide on foot, then the mount (a glide pick while riding
    /// shows nothing new).</summary>
    static readonly int[] SurvSkinOrder = { 0, 2, 1 };

    /// <summary>The field's navmesh debug node, the guidewatch step's route source.</summary>
    static readonly NodePath NavDebugPath = "NavDebug";

    /// <summary>The cubeuse step's pick of one item's cubes (a scripted run's pick, not the client's): the nearest usable cube of
    /// <paramref name="item"/> within <paramref name="range"/> of the own pc, or null.</summary>
    Ms2.Ui.FunctionCubes.Cube NearestFunctionCubeOfItem(int item, float range)
    {
        var cubes = FieldCubeCells()?.Functions;
        if (cubes == null || OwnPlayer == null) return null;
        var g = OwnPlayer.GlobalPosition;
        var at = new System.Numerics.Vector3(g.X, -g.Z, g.Y);
        Ms2.Ui.FunctionCubes.Cube found = null;
        float best = range;
        foreach (var c in cubes.All)
        {
            if (c.ItemId != item || !c.Usable) continue;
            float d = System.Numerics.Vector3.Distance(at, c.Position);
            if (d <= best) { found = c; best = d; }
        }
        return found;
    }

    /// <summary>The cubeuse step's use of the nearest usable cube of <paramref name="item"/> within <paramref name="range"/>: the
    /// request <see cref="UseNearestFunctionCube"/> sends. Returns the cube, or null.</summary>
    Ms2.Ui.FunctionCubes.Cube UseNearestFunctionCubeOfItem(float range, int item)
    {
        if (game == null) return null;
        var c = NearestFunctionCubeOfItem(item, range);
        if (c != null) Send(new FunctionCubeUseRequest(c.Id));
        return c;
    }

    /// <summary>The item ids of the data's item files (item/&lt;...&gt;/&lt;id&gt;.xml names, else the ids of the itemdata files), in
    /// id order, for the meret market preview step's picks.</summary>
    static List<int> MeratAvatarItemIds(Ms2.Formats.Pack.PackSet packs)
    {
        var ids = new List<int>();
        foreach (var e in packs.List("Xml"))
            if (e.StartsWith("item/", StringComparison.OrdinalIgnoreCase) && int.TryParse(System.IO.Path.GetFileNameWithoutExtension(e), out int id))
                ids.Add(id);
        if (ids.Count == 0)
        {
            var rx = new System.Text.RegularExpressions.Regex("<item\\s+id=\"(\\d+)\"");
            foreach (var e in packs.List("Xml"))
                if (e.StartsWith("itemdata/", StringComparison.OrdinalIgnoreCase))
                    foreach (System.Text.RegularExpressions.Match m in rx.Matches(Ms2.Formats.Text.PackXml.Text(packs.Read("Xml", e))))
                        ids.Add(int.Parse(m.Groups[1].Value));
        }
        ids.Sort();
        return ids;
    }
}
#endif
