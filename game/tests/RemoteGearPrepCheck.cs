using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;
using V3 = System.Numerics.Vector3;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/remote_gear_prep.tscn) of the gear prep of another player entering the field
/// (RemoteLayer.GearPrep, EquipApplier.Prepare): the player's worn models are read and their textures decoded by workers
/// while the add (and only the entering player's own events) waits, so that the dress reads no model and decodes no
/// texture on the main thread.
/// - with the prep a geared player is dressed with no gear model read and no texture decoded on the main thread (the
///   workers read and decoded them), and no worker's pixels are left staged;
/// - it draws what a dress without the prep draws: the same meshes (path, visibility, surfaces, vertices, textures);
/// - without the prep (the shape before it) the dress reads its gear models on the main thread;
/// - a packet that catches up to the add (CatchUp) dresses the player at once, still with no main-thread read;
/// - an add and the remove after it run in their order;
/// - a not-ready add holds only its own player: other players', npc and skill events behind it still drain, the player's
///   own events wait and run after its dress in their order, and a damage naming the player (a projectile's bounce too)
///   dresses it at once;
/// - an item update for a held player dresses it first and the updated item is worn; a skill state (type 6) and a
///   random-target trigger effect for a held player dress it first too;
/// - a lookup of a held player changes nothing: a shown player's per-frame state asking for it gets the add's place with no
///   dress, a pet whose owner is held finds the owner (its summon sound plays once) and its per-frame option check dresses
///   nobody;
/// - players entering together in the same gear share one read of each model and one decode of each texture; players in
///   different gear prepared right after each other get their own files' pixels; a player leaving before its dress
///   leaves the shared reads to the others in the same gear, and pixels a first sharer's dress did not take go to the next;
/// - a hold ended by a handler of another dress in the same pass is dressed once;
/// - a layer freed with a prep running lets it go;
/// - workers on a slow disk stop no frame: the player waits past a second, the ones in kept gear come meanwhile;
/// - a player who wears nothing waits for no read: it is shown in the frame of its packet.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class RemoteGearPrepCheck : Node3D
{
    const int Self = 1;
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    PackSet packs;
    ModelBuilder mb, plainMb;
    FieldStub field, plainField;
    RemoteLayer layer, plain;

    public override void _Ready()
    {
        try { SetUp(); }
        catch (Exception ex) { fails.Add($"set up: {ex.GetType().Name}: {ex.Message}"); Done(); return; }
        _ = Guarded();
    }

    async System.Threading.Tasks.Task Guarded()
    {
        try { await Run(); }
        catch (Exception ex) { fails.Add($"run: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}"); }
        Done();
    }

    RemoteLayer Layer(out FieldStub f, out ModelBuilder b)
    {
        b = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        f = new FieldStub(packs);
        AddChild(f);
        var l = new RemoteLayer(f, b, Self) { ItemExists = _ => true };
        l.Tracker.Entered(Self);
        l.Numbered = (_, _, _) => { };
        l.OwnPosition = () => V3.Zero;
        return l;
    }

    void SetUp()
    {
        Settings.BakedRemoteAnimation = false;
        RemoteLayer.GearPrepOff = false;
        packs = PackSet.Shared(Settings.DataDir);
        layer = Layer(out field, out mb);
        plain = Layer(out plainField, out plainMb);
    }

    async System.Threading.Tasks.Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    FieldAddUser User(int id, int gender, int job, bool geared = true)
    {
        var u = new FieldAddUser { ObjectId = id, Position = new V3(id * 300, 0, 0), User = new UserBlock { Name = "r" + id, CharacterId = 1000 + id, Gender = (byte)gender, Job = job } };
        u.Stats[0].Health = 100; u.Stats[2].Health = 100;
        if (!geared) return u;
        var (items, _) = Look.StarterLook.Build(packs, gender, job, new Dictionary<string, int>(), 0);
        for (int i = 0; i < items.Count; i++) if (items[i].Uid == 0) items[i].Uid = id * 100 + i;
        u.Equips.AddRange(items);
        return u;
    }

    /// <summary>Frames until the layer's queue is empty (at most <paramref name="max"/>, and at least five seconds on the clock:
    /// without a window 600 frames pass in less time than the workers need); the frames it took.</summary>
    async System.Threading.Tasks.Task<int> Settle(RemoteLayer l, int max = 600)
    {
        int n = 0;
        ulong until = Time.GetTicksMsec() + 5000;
        while ((!l.Tracker.Events.IsEmpty || l.HeldUsers > 0) && (n < max || Time.GetTicksMsec() < until)) { await Frame(); n++; }
        await Frame();
        return n;
    }

    async System.Threading.Tasks.Task Run()
    {
        await Frame();
        // the bodies first (a body's own textures are not gear)
        layer.Tracker.AddUser(new UserAddedEvent(0, User(10, 1, 10, false), false));
        layer._Process(0);
        Check(layer.HasUser(10), "a player who wears nothing was held for a read of the workers");
        layer.Tracker.AddUser(new UserAddedEvent(0, User(11, 0, 10, false), false));
        plain.Tracker.AddUser(new UserAddedEvent(0, User(10, 1, 10, false), false));
        await Settle(layer); await Settle(plain);
        Check(layer.HasUser(10) && layer.HasUser(11) && plain.HasUser(10), "the bare bodies were not shown");

        // with the prep: the dress reads and decodes nothing on the main thread
        int reads0 = EquipApplier.GearMainReads, off0 = EquipApplier.GearReadOff, decOff0 = EquipApplier.GearDecodedOff;
        mb.DecodedKeys = new();
        layer.Tracker.AddUser(new UserAddedEvent(0, User(20, 1, 10), false));
        int frames = await Settle(layer);
        int reads = EquipApplier.GearMainReads - reads0, decodes = GearDecodes(mb);
        int readOff = EquipApplier.GearReadOff - off0, decOff = EquipApplier.GearDecodedOff - decOff0;
        GD.Print($"remote gear prep: with the prep player 20 shown after {frames} frames, workers read {readOff} models and decoded {decOff} textures; main thread {reads} gear reads, {decodes} decodes");
        Check(layer.HasUser(20), "player 20 (with the prep) was not shown");
        Check(reads == 0 && decodes == 0, $"with the prep: {reads} gear model reads and {decodes} texture decodes on the main thread (0 expected)");
        Check(readOff > 0 && decOff > 0, $"with the prep: workers read {readOff} models and decoded {decOff} textures (some expected)");
        Check(mb.StagedCount == 0, $"{mb.StagedCount} worker pixels left staged after the dress");

        // the same look without the prep (its own applier reads every model) draws the same meshes
        RemoteLayer.GearPrepOff = true;
        plain.Tracker.AddUser(new UserAddedEvent(0, User(20, 1, 10), false));
        await Settle(plain);
        RemoteLayer.GearPrepOff = false;
        Check(plain.HasUser(20), "player 20 (without the prep) was not shown");
        var a = Drawn(layer.NodeOf(20)); var b = Drawn(plain.NodeOf(20));
        Check(a.Count > 0, "player 20 draws no mesh");
        Check(a.SequenceEqual(b), $"with and without the prep player 20 draws differently: {a.Count} vs {b.Count} meshes, first difference {a.Zip(b).FirstOrDefault(p => p.First != p.Second)}");

        // without the prep (the shape before): the dress reads its gear models on the main thread
        RemoteLayer.GearPrepOff = true;
        reads0 = EquipApplier.GearMainReads;
        mb.DecodedKeys = new();
        layer.Tracker.AddUser(new UserAddedEvent(0, User(40, 0, 10), false));
        await Settle(layer);
        RemoteLayer.GearPrepOff = false;
        reads = EquipApplier.GearMainReads - reads0; decodes = GearDecodes(mb);
        GD.Print($"remote gear prep: without the prep player 40 read {reads} gear models and decoded {decodes} textures on the main thread");
        Check(layer.HasUser(40), "player 40 (without the prep) was not shown");
        Check(reads > 0, $"without the prep: {reads} gear model reads on the main thread (some expected)");

        // a packet naming the player catches up to its add: the dress runs at once, taking the prep's reads
        reads0 = EquipApplier.GearMainReads; off0 = EquipApplier.GearReadOff;
        layer.Tracker.AddUser(new UserAddedEvent(0, User(50, 1, 20), false));
        layer.SetTitle(50, 0);
        reads = EquipApplier.GearMainReads - reads0;
        Check(layer.HasUser(50), "player 50 was not shown by the catch up");
        Check(reads == 0 && EquipApplier.GearReadOff > off0, $"catch up: {reads} gear reads on the main thread, workers read {EquipApplier.GearReadOff - off0}");

        // an add and the remove after it keep their order
        int spawned = layer.UsersSpawned;
        layer.Tracker.AddUser(new UserAddedEvent(0, User(60, 0, 30), false));
        layer.Tracker.Events.Enqueue(new UserRemovedEvent(0, 60));
        await Settle(layer);
        Check(layer.UsersSpawned <= spawned + 1 && !layer.HasUser(60) && layer.HeldUsers == 0, $"add then remove: spawned {layer.UsersSpawned - spawned}, shown {layer.HasUser(60)}, held {layer.HeldUsers}");
        Check(mb.StagedCount == 0, $"{mb.StagedCount} worker pixels left staged after the later dresses");

        // a not-ready add holds its own player only: the events behind it for other players, npcs and skills drain
        RemoteLayer.GearPrepPaused = true;
        int forced0 = RemoteLayer.GearForcedTakes;
        layer.Tracker.AddUser(new UserAddedEvent(0, User(80, 1, 50), false));
        layer.Tracker.Events.Enqueue(new UserBattleEvent(0, 80, 1));
        layer.Tracker.Events.Enqueue(new UserBattleEvent(0, 10, 1));
        layer.Tracker.Events.Enqueue(new NpcRemovedEvent(0, 999999, false));
        layer.Tracker.Events.Enqueue(new SkillDamageEvent(0, new SkillDamage { OwnerId = 11 }));
        await Frame(); await Frame();
        bool drained = layer.Tracker.Events.IsEmpty, held = layer.HeldUsers == 1 && !layer.HasUser(80);
        Check(drained, "events behind a not-ready add did not drain");
        Check(layer.AwaitsDress("r80") && !layer.AwaitsDress("r10") && !layer.AwaitsDress("r999"), "the names a chat line waits for: the held player only");
        Check(held, $"a not-ready add was not held: held {layer.HeldUsers}, shown {layer.HasUser(80)}");
        Check(layer.InBattle(10), "player 10's battle stance behind a not-ready add was not applied");
        // whether a held player is dead: its add's health, then what the packets behind it change
        var well = User(91, 0, 50); well.Stats[0].Health = well.Stats[2].Health = 100;
        layer.Tracker.AddUser(new UserAddedEvent(0, well, false));
        var down = User(92, 0, 50); down.Stats[0].Health = 100; down.Stats[2].Health = 0;
        layer.Tracker.AddUser(new UserAddedEvent(0, down, false));
        await Frame();
        Check(layer.HeldUsers == 3 && !layer.PcDead(91) && layer.PcDead(92) && layer.FindHoldTarget(1, 92, "").Dead && !layer.FindHoldTarget(1, 91, "").Dead,
            $"held players: held {layer.HeldUsers}, the live one dead {layer.PcDead(91)}, the dead one dead {layer.PcDead(92)}");
        layer.Tracker.Events.Enqueue(new UserRevivalEvent(0, 92, 0));
        await Frame();
        Check(!layer.HasUser(92) && !layer.PcDead(92), "a held player revived behind its add is still dead");
        // the death state before the death: the dress finds the player in state 12, where the death sets no flag
        Check(layer.HeldUsers == 3, $"held {layer.HeldUsers} players before the death state");
        layer.Tracker.Events.Enqueue(new UserStateEvent(0, 91, 12));
        layer.Tracker.Events.Enqueue(new UserStatEvent(0, new PcStat(91, new Dictionary<byte, long[]> { [PcStat.Health] = new long[] { 100, 100, 0 } })));
        layer.Tracker.Events.Enqueue(new UserDeadEvent(0, 91, false));
        await Frame();
        bool heldDead = layer.PcDead(91);
        Check(!layer.HasUser(91), "player 91 is not held any more");
        RemoteLayer.GearPrepPaused = false;
        await Settle(layer);
        Check(layer.HasUser(91) && layer.PcDead(91) == heldDead, $"player 91: dead {heldDead} while held, {layer.PcDead(91)} once dressed");
        Check(layer.HasUser(80), "player 80 was not shown once its prep was ready");
        Check(!layer.AwaitsDress("r80"), "player 80 still waits for its body after the dress");
        Check(layer.InBattle(80), "player 80's own battle stance (held behind its add) was not applied after the dress");
        Check(RemoteLayer.GearForcedTakes == forced0, $"player 80 was dressed by force ({RemoteLayer.GearForcedTakes - forced0}), not when ready");
        GD.Print($"remote gear prep: held add: queue drained {drained}, held {held}, player 10 in battle {layer.InBattle(10)}, player 80 shown {layer.HasUser(80)} in battle {layer.InBattle(80)}");

        // a damage that names a held player dresses it at once (its hit needs the body)
        RemoteLayer.GearPrepPaused = true;
        layer.Tracker.AddUser(new UserAddedEvent(0, User(81, 0, 50), false));
        await Frame(); await Frame();
        Check(layer.HeldUsers == 1 && !layer.HasUser(81), $"player 81 was not held: held {layer.HeldUsers}, shown {layer.HasUser(81)}");
        layer.Tracker.Events.Enqueue(new SkillDamageEvent(0, new SkillDamage { OwnerId = 81 }));
        await Frame(); await Frame();
        RemoteLayer.GearPrepPaused = false;
        Check(layer.HasUser(81) && layer.HeldUsers == 0 && RemoteLayer.GearForcedTakes == forced0 + 1,
            $"a damage naming held player 81: shown {layer.HasUser(81)}, held {layer.HeldUsers}, forced {RemoteLayer.GearForcedTakes - forced0}");
        await Settle(layer);
        Check(mb.StagedCount == 0, $"{mb.StagedCount} worker pixels left staged after the held dresses");

        // a shown player's per-frame state asks for a held player (its rps partner's place): the lookup reads the held add and
        // dresses nothing, so the shown players' walk is not changed under it
        RemoteLayer.GearPrepPaused = true;
        forced0 = RemoteLayer.GearForcedTakes;
        layer.Tracker.AddUser(new UserAddedEvent(0, User(82, 1, 50), false));
        layer.Tracker.Events.Enqueue(new UserMovedEvent(0, 11, false, new V3(11 * 300, 0, 0), 0, new StateSync
        {
            State = 0x3c, SubState = 0x9a, Position = new Vector3S(11 * 300, 0, 0), SyncNumber = 1,
            SpecialTail = new RpsSyncTail(82, 1, -1, "").ToBytes(),
        }));
        for (int i = 0; i < 30; i++) await Frame();
        bool rps = layer.RpsCardOf(11) == 1;
        var heldAt = layer.PositionOf(82);
        Check(rps, $"player 11 did not take its rps record (card {layer.RpsCardOf(11)})");
        Check(layer.HeldUsers == 1 && !layer.HasUser(82) && RemoteLayer.GearForcedTakes == forced0,
            $"a per-frame lookup of held player 82 dressed it: held {layer.HeldUsers}, shown {layer.HasUser(82)}, forced {RemoteLayer.GearForcedTakes - forced0}");
        Check(heldAt == new V3(82 * 300, 0, 0), $"held player 82's place is {heldAt}, its add's expected");
        Check(layer.HasUserOrHeld(82) && layer.ObjectKind(82, Self) == 3, "held player 82 is not found as a player here");
        RemoteLayer.GearPrepPaused = false;
        await Settle(layer);
        Check(layer.HasUser(82) && RemoteLayer.GearForcedTakes == forced0, $"player 82 shown {layer.HasUser(82)}, forced {RemoteLayer.GearForcedTakes - forced0}");
        GD.Print($"remote gear prep: per-frame lookup of a held player: rps state {rps}, held place {heldAt}, forced {RemoteLayer.GearForcedTakes - forced0}");

        // a pet whose owner is held: its add finds the owner (the summon sound plays once) and the pet's per-frame option
        // check asks for the owner without dressing it
        int npcId = 0;
        var npcTable = new Ms2.Formats.World.NpcTable(packs);
        foreach (int id in new[] { 61000001, 21000001, 11000001 })
            if (npcTable.Find(id) != null) { npcId = id; break; }
        Check(npcId != 0, "no npc row for the pet");
        var npcLayer = (NpcLayer)typeof(RemoteLayer).GetField("npcs", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(layer);
        int sounds = 0, optionAsks = 0;
        layer.PetAdded = p => { if (layer.PositionOf(p.OwnerId) != null) sounds++; };
        npcLayer.PetOptionHides = (o, reasons) => { optionAsks++; return layer.PositionOf(o) == null || reasons; };
        RemoteLayer.GearPrepPaused = true;
        forced0 = RemoteLayer.GearForcedTakes;
        layer.Tracker.AddUser(new UserAddedEvent(0, User(83, 0, 50), false));
        var pet = new FieldAddPet(830, npcId, npcId, new V3(83 * 300, 0, 0), V3.Zero, 1f, 83);
        layer.Tracker.Events.Enqueue(new NpcAddedEvent(0, pet.AsNpc()) { Pet = pet });
        for (int i = 0; i < 30; i++) await Frame();
        int soundsHeld = sounds, asksHeld = optionAsks;
        Check(asksHeld > 0, "the pet's option check did not ask for its held owner");
        Check(layer.HeldUsers == 1 && !layer.HasUser(83) && RemoteLayer.GearForcedTakes == forced0,
            $"pet owner 83 was dressed while held: held {layer.HeldUsers}, shown {layer.HasUser(83)}, forced {RemoteLayer.GearForcedTakes - forced0}, option asks {optionAsks}");
        Check(sounds == 1, $"the pet of held owner 83 played its summon sound {sounds} times (1 expected)");
        RemoteLayer.GearPrepPaused = false;
        await Settle(layer);
        for (int i = 0; i < 5; i++) await Frame();
        Check(layer.HasUser(83) && RemoteLayer.GearForcedTakes == forced0 && sounds == 1,
            $"pet owner 83: shown {layer.HasUser(83)}, forced {RemoteLayer.GearForcedTakes - forced0}, summon sounds {sounds}");
        layer.PetAdded = null;
        npcLayer.PetOptionHides = null;
        GD.Print($"remote gear prep: pet of a held owner: sounds {soundsHeld} while held, {sounds} after, option asks {asksHeld} while held, forced {RemoteLayer.GearForcedTakes - forced0}");

        // a projectile's bounce onto a held player dresses it at once (its hit needs the body)
        RemoteLayer.GearPrepPaused = true;
        forced0 = RemoteLayer.GearForcedTakes;
        layer.Tracker.AddUser(new UserAddedEvent(0, User(84, 1, 50), false));
        await Frame(); await Frame();
        Check(layer.HeldUsers == 1 && !layer.HasUser(84), $"player 84 was not held: held {layer.HeldUsers}, shown {layer.HasUser(84)}");
        layer.Tracker.Events.Enqueue(new SkillDamageEvent(0, new SkillDamage
        {
            OwnerId = 10,
            Projectiles = new() { new SkillDamageTarget(1, 0, 0, new[] { new SkillDamageLink(2, 84, 1, 0) }) },
        }));
        await Frame(); await Frame();
        RemoteLayer.GearPrepPaused = false;
        Check(layer.HasUser(84) && layer.HeldUsers == 0 && RemoteLayer.GearForcedTakes == forced0 + 1,
            $"a bounce onto held player 84: shown {layer.HasUser(84)}, held {layer.HeldUsers}, forced {RemoteLayer.GearForcedTakes - forced0}");
        await Settle(layer);

        // an item update for a held player (its dye): read into the worn item like LiveSession's ItemUpdate handler, then
        // redressed; the player is dressed first and the new dye is worn
        RemoteLayer.GearPrepPaused = true;
        forced0 = RemoteLayer.GearForcedTakes;
        var add85 = User(85, 0, 30);
        long uid85 = add85.Equips[0].Uid;
        layer.Tracker.AddUser(new UserAddedEvent(0, add85, false));
        await Frame(); await Frame();
        Check(layer.HeldUsers == 1 && !layer.HasUser(85), $"player 85 was not held: held {layer.HeldUsers}, shown {layer.HasUser(85)}");
        var dye = new EquipColor(new Rgba(10, 20, 30, 255), new Rgba(40, 50, 60, 255), new Rgba(70, 80, 90, 255), 7, 3);
        var (known85, eq85) = layer.EquipOf(85, uid85);
        if (known85 && eq85 != null) eq85.Color = dye;
        layer.ItemUpdated(85, layer.EquipOf(85, uid85).Equip);
        RemoteLayer.GearPrepPaused = false;
        Check(known85 && eq85 != null, $"an item update for held player 85 found {(known85 ? "the player" : "no player")} and {(eq85 != null ? "the item" : "no item")}");
        Check(layer.HasUser(85) && layer.HeldUsers == 0 && RemoteLayer.GearForcedTakes == forced0 + 1,
            $"an item update for held player 85: shown {layer.HasUser(85)}, held {layer.HeldUsers}, forced {RemoteLayer.GearForcedTakes - forced0}");
        Check(layer.EquipOf(85, uid85).Equip?.Color == dye, $"held player 85 does not wear the updated item (dye {layer.EquipOf(85, uid85).Equip?.Color})");
        await Settle(layer);

        // a skill state (type 6) and a random-target trigger effect for a held player dress it first, so they land on it
        RemoteLayer.GearPrepPaused = true;
        forced0 = RemoteLayer.GearForcedTakes;
        layer.Tracker.AddUser(new UserAddedEvent(0, User(86, 1, 10), false));
        layer.Tracker.AddUser(new UserAddedEvent(0, User(87, 0, 20), false));
        await Frame(); await Frame();
        Check(layer.HeldUsers == 2 && !layer.HasUser(86) && !layer.HasUser(87), $"players 86, 87 were not held: held {layer.HeldUsers}");
        layer.TakeRecordsAgain(86);
        var node87 = layer.NodeOfTaken(87);
        RemoteLayer.GearPrepPaused = false;
        Check(layer.HasUser(86) && layer.HasUser(87) && layer.HeldUsers == 0 && RemoteLayer.GearForcedTakes == forced0 + 2,
            $"skill state / trigger effect on held players: shown {layer.HasUser(86)} {layer.HasUser(87)}, held {layer.HeldUsers}, forced {RemoteLayer.GearForcedTakes - forced0}");
        Check(node87 != null, "the trigger effect found no node for held player 87");
        await Settle(layer);

        // three players entering together in the same new gear: each model is read and each texture decoded once, by one
        // worker, for all three; all three draw the same meshes, and nothing is read on the main thread
        int wReads0 = EquipApplier.GearWorkerReads, wDec0 = EquipApplier.GearWorkerDecodes;
        reads0 = EquipApplier.GearMainReads; off0 = EquipApplier.GearReadOff; decOff0 = EquipApplier.GearDecodedOff;
        mb.DecodedKeys = new();
        foreach (int id in new[] { 90, 91, 92 }) layer.Tracker.AddUser(new UserAddedEvent(0, User(id, 1, 60), false));
        await Settle(layer);
        int wReads = EquipApplier.GearWorkerReads - wReads0, wDec = EquipApplier.GearWorkerDecodes - wDec0;
        readOff = EquipApplier.GearReadOff - off0; decOff = EquipApplier.GearDecodedOff - decOff0;
        reads = EquipApplier.GearMainReads - reads0; decodes = GearDecodes(mb);
        GD.Print($"remote gear prep: 3 players in the same gear: workers read {wReads} models ({readOff} taken) and decoded {wDec} textures ({decOff} taken); main thread {reads} gear reads, {decodes} decodes");
        Check(layer.HasUser(90) && layer.HasUser(91) && layer.HasUser(92), "players 90-92 (same gear) were not all shown");
        Check(readOff > 0 && wReads == readOff, $"same gear: workers read {wReads} models for {readOff} distinct ones (each once expected)");
        Check(decOff > 0 && wDec == decOff, $"same gear: workers decoded {wDec} textures for {decOff} distinct ones (each once expected)");
        Check(reads == 0 && decodes == 0, $"same gear: {reads} gear model reads and {decodes} texture decodes on the main thread (0 expected)");
        var d90 = Drawn(layer.NodeOf(90));
        Check(d90.Count > 0 && d90.SequenceEqual(Drawn(layer.NodeOf(91))) && d90.SequenceEqual(Drawn(layer.NodeOf(92))), "players 90-92 in the same gear draw differently");
        RemoteLayer.GearPrepOff = true;
        plain.Tracker.AddUser(new UserAddedEvent(0, User(90, 1, 60), false));
        await Settle(plain);
        RemoteLayer.GearPrepOff = false;
        Check(d90.SequenceEqual(Drawn(plain.NodeOf(90))), "player 90 (gear shared with 91 and 92) draws differently with and without the prep");
        Check(mb.StagedCount == 0, $"{mb.StagedCount} worker pixels left staged after the shared dresses");

        // two players in different new gear prepared right after each other: every texture's pixels are its own file's (a
        // fresh decode), so no read or decode buffer is shared between them; then both dress as without the prep
        var applier = (EquipApplier)typeof(RemoteLayer).GetField("equip", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(layer);
        var u93 = User(93, 0, 70); var u94 = User(94, 1, 80);
        var p93 = applier.Prepare(u93.Equips, 0, null); var p94 = applier.Prepare(u94.Equips, 1, null);
        applier.Advance(p93, true); applier.Advance(p94, true);
        int pixels = 0, wrong = 0, models = p93.Models.Count + p94.Models.Count;
        foreach (var t in p93.Textures.Concat(p94.Textures))
        {
            if (t.Img == null) continue;
            pixels++;
            using var fresh = mb.DecodeOffThread(t.Archive, t.Entry);
            if (fresh == null || !t.Img.GetData().AsSpan().SequenceEqual(fresh.GetData())) wrong++;
        }
        var shared = p93.Textures.Intersect(p94.Textures).Count();
        GD.Print($"remote gear prep: different gear back to back: {models} models, {pixels} textures decoded ({shared} shared), {wrong} differ from a fresh decode");
        Check(pixels > 0 && wrong == 0, $"different gear back to back: {wrong} of {pixels} decoded textures differ from their file's fresh decode");
        applier.Drop(p93); applier.Drop(p94);
        Check(p93.Models.Count == 0 && p94.Textures.Count == 0, "dropped preps kept their models or textures");
        layer.Tracker.AddUser(new UserAddedEvent(0, u93, false));
        layer.Tracker.AddUser(new UserAddedEvent(0, u94, false));
        await Settle(layer);
        RemoteLayer.GearPrepOff = true;
        plain.Tracker.AddUser(new UserAddedEvent(0, User(93, 0, 70), false));
        plain.Tracker.AddUser(new UserAddedEvent(0, User(94, 1, 80), false));
        await Settle(plain);
        RemoteLayer.GearPrepOff = false;
        foreach (int id in new[] { 93, 94 })
        {
            var x = Drawn(layer.NodeOf(id)); var y = Drawn(plain.NodeOf(id));
            Check(x.Count > 0 && x.SequenceEqual(y), $"player {id} (different gear back to back) draws differently with and without the prep: {x.Count} vs {y.Count} meshes");
        }

        // a player who leaves while another in the same gear still waits: the other's prep keeps the shared reads
        RemoteLayer.GearPrepPaused = true;
        wReads0 = EquipApplier.GearWorkerReads; reads0 = EquipApplier.GearMainReads;
        layer.Tracker.AddUser(new UserAddedEvent(0, User(95, 0, 90), false));
        layer.Tracker.AddUser(new UserAddedEvent(0, User(96, 0, 90), false));
        await Frame(); await Frame();
        layer.Tracker.Events.Enqueue(new UserRemovedEvent(0, 95));
        await Frame(); await Frame();
        RemoteLayer.GearPrepPaused = false;
        await Settle(layer);
        reads = EquipApplier.GearMainReads - reads0;
        Check(!layer.HasUser(95) && layer.HasUser(96) && reads == 0, $"a sharer left: 95 shown {layer.HasUser(95)}, 96 shown {layer.HasUser(96)}, {reads} gear reads on the main thread (0 expected)");
        Check(mb.StagedCount == 0, $"{mb.StagedCount} worker pixels left staged after a sharer left");

        // a first sharer whose dress takes none of its staged pixels (it threw, or no longer wears the item) hands them back
        // to the next prep in the same gear: that take stages them again, so its dress decodes nothing on the main thread
        var u97 = User(97, 1, 100);
        var q1 = applier.Prepare(u97.Equips, 1, null); var q2 = applier.Prepare(u97.Equips, 1, null);
        applier.Advance(q1, true); applier.Advance(q2, true);
        int staged0 = mb.StagedCount;
        applier.Take(q1); int stagedFirst = mb.StagedCount - staged0;
        applier.Release(q1); int stagedReleased = mb.StagedCount - staged0;
        applier.Take(q2); int stagedSecond = mb.StagedCount - staged0;
        applier.Release(q2);
        GD.Print($"remote gear prep: first sharer's dress took nothing: {stagedFirst} staged, {stagedReleased} left after its release, {stagedSecond} staged by the second sharer");
        Check(stagedFirst > 0 && stagedReleased == 0 && stagedSecond == stagedFirst && mb.StagedCount == staged0,
            $"pixels a first sharer's dress did not take: {stagedFirst} staged, {stagedReleased} left, the second sharer staged {stagedSecond} (all expected), {mb.StagedCount - staged0} left at the end");

        // a handler of one dress that ends another hold in the same pass (the shown event of 98 dressing held 99): 99 is
        // dressed once, not again by the pass
        RemoteLayer.GearPrepPaused = true;
        layer.Tracker.AddUser(new UserAddedEvent(0, User(98, 0, 90), false));
        layer.Tracker.AddUser(new UserAddedEvent(0, User(99, 0, 90), false));
        await Frame(); await Frame();
        int held98 = layer.HeldUsers, spawned98 = layer.UsersSpawned, shown99 = 0, left99 = 0;
        var takeHeldId = typeof(RemoteLayer).GetMethod("TakeHeldId", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Action<RemoteLayer.ShownPc> onShown = s => { if (s.ObjectId == 98) takeHeldId.Invoke(layer, new object[] { 99 }); else if (s.ObjectId == 99) shown99++; };
        Action<int> onLeft = id => { if (id == 99) left99++; };
        layer.PcShown += onShown; layer.PcLeft += onLeft;
        RemoteLayer.GearPrepPaused = false;
        await Settle(layer);
        layer.PcShown -= onShown; layer.PcLeft -= onLeft;
        Check(held98 == 2 && layer.HasUser(98) && layer.HasUser(99) && shown99 == 1 && left99 == 0 && layer.UsersSpawned == spawned98 + 2,
            $"a hold ended inside another dress: held {held98}, 99 shown {shown99} time(s), left {left99} time(s), spawned {layer.UsersSpawned - spawned98} (2 expected)");

        // workers that take 1.6 s (a slow disk): the frames go on, the player comes when they are done, one in kept gear before it
        using (var gate = new System.Threading.ManualResetEventSlim())
        {
            int late0 = RemoteLayer.GearHoldTimeouts;
            EquipApplier.ReadHook = () => gate.Wait(4000);
            layer.Tracker.AddUser(new UserAddedEvent(0, User(100, 1, 110), false));
            for (int i = 0; i < 4; i++) await Frame();
            layer.Tracker.AddUser(new UserAddedEvent(0, User(101, 1, 10), false));
            var clock = System.Diagnostics.Stopwatch.StartNew();
            double longest = 0, last = 0;
            while (clock.ElapsedMilliseconds < 1600) { await Frame(); double now = clock.Elapsed.TotalMilliseconds; longest = Math.Max(longest, now - last); last = now; }
            bool early = layer.HasUser(100), other = layer.HasUser(101);
            gate.Set();
            EquipApplier.ReadHook = null;
            await Settle(layer);
            GD.Print($"remote gear prep: slow workers: longest frame {longest:0} ms, {RemoteLayer.GearHoldTimeouts - late0} past the hold, player 101 shown meanwhile {other}");
            Check(!early && longest < 1000 && RemoteLayer.GearHoldTimeouts == late0, $"slow workers stopped a frame for {longest:0} ms (player 100 shown {early})");
            Check(other && layer.HasUser(100), $"slow workers: the player in kept gear shown meanwhile {other}, the waiting one after them {layer.HasUser(100)}");
        }

        // a layer freed while its prep runs lets the prep go
        plain.Tracker.AddUser(new UserAddedEvent(0, User(70, 0, 40), false));
        plainField.QueueFree();
        for (int i = 0; i < 30; i++) await Frame();
    }

    /// <summary>The main-thread decodes since <see cref="ModelBuilder.DecodedKeys"/> was set, less the face texture animation's
    /// frames (a face's flipbook, named by path under its item folder: item_face/00300003/01_idle.dds), which every shown face
    /// loads on its own clock, not the dress.</summary>
    static int GearDecodes(ModelBuilder b)
    {
        int n = 0;
        foreach (var k in b.DecodedKeys)
            if (k.IndexOf("/item_face/", StringComparison.Ordinal) is int i && (i < 0 || k.IndexOf('/', i + 11) < 0)) n++;
        b.DecodedKeys = null;
        return n;
    }

    /// <summary>A body's drawn meshes: path, visibility, and per surface its vertex count and textures.</summary>
    static List<string> Drawn(Node3D root)
    {
        var list = new List<string>();
        if (root == null) return list;
        foreach (var n in root.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>())
        {
            var sb = new System.Text.StringBuilder(root.GetPathTo(n).ToString()).Append(n.Visible ? " shown" : " hidden");
            var mesh = n.Mesh;
            for (int s = 0; s < (mesh?.GetSurfaceCount() ?? 0); s++)
            {
                sb.Append(" | ").Append(mesh is ArrayMesh am ? am.SurfaceGetArrayLen(s) : -1);
                var mat = n.GetActiveMaterial(s);
                if (mat is BaseMaterial3D bm && bm.AlbedoTexture is { } t) sb.Append(' ').Append(t.GetInstanceId());
                else if (mat is ShaderMaterial { Shader: { } sh } sm)
                    foreach (Godot.Collections.Dictionary p in sh.GetShaderUniformList())
                        if (sm.GetShaderParameter((string)p["name"]).AsGodotObject() is Texture2D tx) sb.Append(' ').Append((string)p["name"]).Append('=').Append(tx.GetInstanceId());
            }
            list.Add(sb.ToString());
        }
        list.Sort(StringComparer.Ordinal);
        return list;
    }

    void Done()
    {
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "remote gear prep: ALL OK" : $"remote gear prep: {fails.Count} failed");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
