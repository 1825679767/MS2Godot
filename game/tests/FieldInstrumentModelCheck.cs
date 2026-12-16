using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Ui;
using Ms2Godot.Movement;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/field_instrument_model.tscn) of StatePlayInstrument's models on field PCs
/// (StatePlayInstrument::vfunc_4 @0x140dde460 / vfunc_5 @0x140ddf110, stateplayinstrumentdata.cpp:247-369), for every instrument
/// item of the data, on the own PC (Player's state, the own body's redress) and on another PC (RemotePc's state from a StateSync,
/// the EquipApplier redress), through the field's hooks (FieldInstrumentModels.Wire on a real field effect layer and actor spawner):
/// <list type="bullet">
/// <item>at the enter, the held item (the item with a preset, else the row's equip item) is in its model's first group's
/// slot, an LH-only one with the worn right hand kept; the row's nif hangs on the PC's visual;
/// the row's kfm is a field actor at the PC;</item>
/// <item>at the exit (the own PC's close, another PC's leave to idle), the worn right hand item is back and no hung model or
/// actor is left;</item>
/// <item>another PC's ensemble sub keeps the models; another instrument played at once takes the first's off; a despawn or the
/// own PC's leave from the tree inside the state leaves no model or actor.</item>
/// </list>
/// Needs MS2_DATA and MS2_NIFXML. Quits with 0 when all hold.
/// </summary>
public partial class FieldInstrumentModelCheck : Node3D
{
    readonly NxController.FaceGrids faceGrids = new();
    readonly List<string> fails = new();
    const string EffectArchive = "Resource/Model/Effect";

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"field instrument model: {(fails.Count == 0 ? "ok" : $"FAIL ({fails.Count})\n  " + string.Join("\n  ", fails.Take(40)))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async System.Threading.Tasks.Task Run()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var tables = GameTables.Shared(packs, GameOptions.StringLanguage);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        var equip = new EquipApplier(packs, builder);
        var fx = new RegionSkills(packs, builder);
        AddChild(fx);
        var spawner = new FieldNpcs(packs, AssetIndex.For(packs), builder);
        var actorParent = new Node3D { Name = "Actors" };
        AddChild(actorParent);

        var items = new List<(int Id, InstrumentTable.Instrument Row, bool Held)>();
        // the item each instrument item holds (the field's row: the item with a preset, else the row's equip item) and the slot
        // of its model's first group; heldNamed counts the items that name one, with a model group or not
        var heldOf = new Dictionary<int, (int Id, EquipSlot Slot)>();
        int heldNamed = 0;
        for (int id = 34000000; id < 34100000; id++)
        {
            if (tables.Items.Get(id) is not { InstrumentId: > 0 } d || tables.Instruments.FindInstrument(d.InstrumentId) is not { } row) continue;
            // from the data, not the field's row: the item with a preset (vfunc_4), else the instrument row's equip item
            int heldId = d.ItemPreset != 0 ? id : row.EquipItemId;
            var fieldRow = FieldInstrumentModels.Row(packs, id);
            if (fieldRow?.HeldItemId != heldId) fails.Add($"item {id}: the field's row holds {fieldRow?.HeldItemId}, the data names {heldId}");
            if (heldId != 0) heldNamed++;
            // a held model with no group (FUN_1411ec190 puts it in no slot) leaves the worn hands
            var groups = heldId != 0 ? equip.WornModel(heldId)?.Element("slots")?.Elements("slot").Select(e => (string)e.Attribute("name")).ToList() : null;
            bool isHeld = groups is { Count: > 0 };
            var slot = isHeld && Enum.TryParse<EquipSlot>(groups[0], true, out var first) ? first : EquipSlot.RH;
            if (fieldRow is { } fr && isHeld && fr.HeldSlot != slot) fails.Add($"item {id}: held {heldId} in {fr.HeldSlot}, its model's first group is {slot}");
            heldOf[id] = (heldId, slot);
            items.Add((id, row, isHeld));
        }
        if (items.Count == 0) { fails.Add("no instrument item with a row in the data"); return; }

        // the own PC: the body the field builds, dressed in the offline look
        var (ownVisual, ownAnim, _, _) = Look.PlayerLook.Build(builder, packs);
        var own = Player.Create(ownVisual, ownAnim, faceGrids);
        AddChild(own);
        own.SetProcess(false); own.SetPhysicsProcess(false);
        var ownWorn = Look.PlayerLook.OfflineWorn.ToList();
        if (!Look.PlayerLook.Redress(own, ownWorn)) { fails.Add("own: Redress refused the body PlayerLook built"); return; }
        FieldInstrumentModels.Wire(own.InstrumentModels, () => own.Visual, () => fx,
            () => (FieldPortals.ToMs2(own.GlobalPosition), own.FacingRotZ), () => (spawner, actorParent),
            () => Look.PlayerLook.Redress(own, ownWorn, null, own.InstrumentModels.Held), "own");
        await Frames(2);
        int ownRh = Look.PlayerLook.BuiltItemOn(ownVisual, EquipSlot.RH);

        // another PC: the body RemoteLayer.Spawn builds, dressed in a starter look
        var md = builder.LoadModel("female/f_body.nif");
        var (remoteWorn, _) = Look.StarterLook.Build(packs, 1, 10, new Dictionary<string, int>(), 0);
        // with the own look's right hand weapon, which the held item takes the place of and gives back
        if (ownWorn.FirstOrDefault(i => i.Slot == EquipSlot.RH) is { } weapon) { remoteWorn.RemoveAll(i => i.Slot == EquipSlot.RH); remoteWorn.Add(weapon.Clone()); }
        for (int i = 0; i < remoteWorn.Count; i++) remoteWorn[i].Uid = 3001 + i;
        var remoteVisual = builder.Build(md, "Female");
        equip.Apply(remoteVisual, md, 1, remoteWorn);
        int On(Node3D v, EquipSlot slot) => v == ownVisual ? Look.PlayerLook.BuiltItemOn(v, slot) : equip.BuiltItem(v, slot);
        int Rh(Node3D v) => On(v, EquipSlot.RH);
        RemotePc MakeRemote(string name, Node3D remoteVisual)
        {
            var anim = remoteVisual.GetNode<AnimationPlayer>("Model/AnimationPlayer");
            var pc = RemotePc.Create(name, remoteVisual, anim, ActionAnims.Load(packs, builder, md, anim, "female"), MoveConfig.SceneGravity,
                new Vector3(0, 25, 0), 0, faceGrids);
            AddChild(pc.Body);
            pc.PlayInstrumentLookup = id => tables.Items.Get(id) is { InstrumentId: > 0 } d ? tables.Instruments.FindInstrument(d.InstrumentId) : null;
            pc.InstrumentFx.CommonResource = tables.CommonResource;
            pc.InstrumentFx.Insert = _ => { };
            pc.InstrumentFx.Spawn = _ => 0;
            pc.InstrumentFx.Remove = _ => { };
            pc.InstrumentFx.Layer = () => fx;
            FieldInstrumentModels.Wire(pc.InstrumentModels, () => remoteVisual, () => fx,
                () => (new Vec3(pc.Position.X, pc.Position.Y, pc.Position.Z), pc.RotationZ), () => (spawner, actorParent),
                () => equip.Reapply(remoteVisual, remoteWorn, null, pc.InstrumentModels.Held), "remote");
            pc.HookPlayInstrument();
            pc.Spawn();
            return pc;
        }
        var remote = MakeRemote("B", remoteVisual);
        await Frames(2);
        int remoteRh = equip.BuiltItem(remoteVisual, EquipSlot.RH);
        // the server's state records of the PC: the instrument state with its item (StatePlayInstrumentData::vfunc_2), and idle
        void RemoteEnter(RemotePc pc, int itemId) => RemoteRecord(pc, PlayInstrumentState.StateId, itemId);
        void RemoteRecord(RemotePc pc, int state, int itemId)
        {
            var s = new StateSync { State = (byte)state, Flags = itemId != 0 ? StateSync.Flag.Flag1 : 0, Flag1Value = itemId, SyncNumber = 0x7fffffff };
            var p = pc.Position;
            s.Position = new Vector3S((short)p.X, (short)p.Y, (short)p.Z);
            pc.States.Push(SyncRecord.From(s));
            pc.Tick(1f / 60f);
        }

        int runs = 0, held = 0, heldOk = 0, heldLh = 0, nif = 0, nifOk = 0, kfm = 0, kfmOk = 0, back = 0, leftover = 0, missingNif = 0;
        // the textures the models of the whole list look up (each once: the builder keeps a texture it loaded)
        int lookups0 = builder.TextureLookups, misses0 = builder.TextureMisses;
        foreach (string who in new[] { "own", "remote" })
        {
            bool isOwn = who == "own";
            var visual = isOwn ? ownVisual : remoteVisual;
            var models = isOwn ? own.InstrumentModels : remote.InstrumentModels;
            int wornRh = isOwn ? ownRh : remoteRh;
            foreach (var (id, row, isHeld) in items)
            {
                string at = $"{who} item {id} (instrument {row.Id}, asset '{row.Asset}')";
                runs++;
                if (isOwn)
                {
                    var anims = new InstrumentAnimations(row.AnimationReady, row.AnimationPlayIdle, row.AnimationPlayLevel1, row.AnimationPlayLevel2,
                        row.AnimationPlayLevel3, row.AnimationPlayLevel4);
                    if (!own.EnterPlayInstrument(id, row.Id, anims)) { fails.Add($"{at}: the own PC did not enter"); continue; }
                }
                else
                {
                    RemoteEnter(remote, id);
                    if (remote.States.Cur != RemotePcStates.StatePlayInstrument) { fails.Add($"{at}: the PC did not enter"); continue; }
                }
                await Frames(1);
                int rh = Rh(visual);
                var (heldId, heldSlot) = heldOf[id];
                if (isHeld)
                {
                    held++;
                    int inSlot = On(visual, heldSlot);
                    // an LH-only model takes the left hand, and the worn right hand item stays (FUN_1411ec190)
                    bool rhOk = heldSlot == EquipSlot.RH || rh == wornRh;
                    if (heldSlot == EquipSlot.LH) heldLh++;
                    if (inSlot == heldId && rhOk) heldOk++;
                    else fails.Add($"{at}: {heldSlot} builds {inSlot}, not the held {heldId}; right hand {rh} (worn {wornRh})");
                }
                else if (rh != wornRh) fails.Add($"{at}: no held model, yet the right hand builds {rh} (worn {wornRh})");
                string asset = row.Asset ?? "";
                int hung = models.Model;
                if (PlayInstrumentModels.IsKfm(asset))
                {
                    kfm++;
                    if (models.Actor is FieldNpcs.TriggerActor t && IsInstanceValid(t.Root) && t.Root.GetParent() == actorParent) kfmOk++;
                    else fails.Add($"{at}: no field actor for the kfm");
                }
                else if (asset.Length > 0)
                {
                    if (!packs.Exists(EffectArchive, asset.Replace('\\', '/').ToLowerInvariant())) missingNif++;
                    else
                    {
                        nif++;
                        if (hung != 0 && fx.IsKept(hung) && HungOn(visual) == 1) nifOk++;
                        else fails.Add($"{at}: the row's model does not hang on the PC (handle {hung}, {HungOn(visual)} hung)");
                    }
                }
                if (isOwn) own.LeavePlayInstrument();   // the dialog's close: StateIdle
                else
                {
                    RemoteRecord(remote, RemotePcStates.StateIdle, 0);
                }
                await Frames(2);
                if (Rh(visual) == wornRh) back++;
                else fails.Add($"{at}: after the exit the right hand builds {Rh(visual)}, not the worn {wornRh}");
                if (models.Held != null || models.Model != 0 || models.Actor != null || (hung != 0 && fx.IsKept(hung)) || HungOn(visual) != 0
                    || actorParent.GetChildCount() != 0)
                {
                    leftover++;
                    fails.Add($"{at}: a model is left after the exit ({HungOn(visual)} hung, {actorParent.GetChildCount()} actors)");
                }
            }
        }

        int texLooked = builder.TextureLookups - lookups0, texMissed = builder.TextureMisses - misses0;
        GD.Print($"field instrument model: textures of the hung nifs, kfm actors and held items found {texLooked - texMissed}/{texLooked}");
        if (texLooked == 0) fails.Add("the instrument models looked up no texture");
        if (texMissed != 0) fails.Add($"{texMissed} of {texLooked} instrument model textures not found (see the texture warnings)");

        // the own PC's other ways out of the state (Player.Enter runs PlayInstrumentExit from any new state): a fall
        // (CheckOwnTick's OwnExit.Fall), a hit (PC::vfunc_124) and a death (MyPC::vfunc_137), each on a held item and a kfm row
        var exitItems = new[] { items.FirstOrDefault(i => i.Held), items.FirstOrDefault(i => PlayInstrumentModels.IsKfm(i.Row.Asset)),
            items.FirstOrDefault(i => !i.Held && i.Row.Asset.Length > 0 && !PlayInstrumentModels.IsKfm(i.Row.Asset)) }.Where(i => i.Id != 0).ToList();
        var ways = new (string Name, Action Leave)[]
        {
            ("fall", () => own.EnterIdleOrFall(true)),
            ("hit", () => own.EnterHit(new Ms2.Ui.Skills.StateHitData(), true)),
            ("death", () => own.EnterDead(false, 0)),
        };
        int pathRuns = 0, pathOk = 0;
        foreach (var (wayName, leave) in ways)
            foreach (var (id, row, isHeld) in exitItems)
            {
                string at = $"own {wayName} out of item {id}";
                own.EnterIdleOrFall(false);
                var anims = new InstrumentAnimations(row.AnimationReady, row.AnimationPlayIdle, row.AnimationPlayLevel1, row.AnimationPlayLevel2,
                    row.AnimationPlayLevel3, row.AnimationPlayLevel4);
                if (!own.EnterPlayInstrument(id, row.Id, anims)) { fails.Add($"{at}: the own PC did not enter"); continue; }
                await Frames(1);
                bool on = own.InstrumentModels.Model != 0 || own.InstrumentModels.Actor != null || own.InstrumentModels.Held != null;
                pathRuns++;
                leave();
                await Frames(2);
                if (on && own.State != Player.MoveState.PlayInstrument && Rh(ownVisual) == ownRh && HungOn(ownVisual) == 0
                    && actorParent.GetChildCount() == 0 && own.InstrumentModels.Held == null) pathOk++;
                else fails.Add($"{at}: state {own.State}, right hand {Rh(ownVisual)} (worn {ownRh}), {HungOn(ownVisual)} hung, {actorParent.GetChildCount()} actors{(on ? "" : ", no model at the enter")}");
            }
        own.EnterIdleOrFall(false);
        GD.Print($"field instrument model: own exit paths (fall, hit, death) {pathOk}/{pathRuns}");

        // another PC: the ensemble sub (0x80) keeps the models (vfunc_4 / vfunc_5 run only at the state's enter and exit);
        // a despawn inside the state (RemoteLayer's leave, RemotePc.Free) takes the hung model, the held item and the actor
        var kfmItem = items.FirstOrDefault(i => PlayInstrumentModels.IsKfm(i.Row.Asset)).Id;
        // a nif row's item, held when the data has one (GMS2's items name no preset: itemPreset="empty")
        var nifs = items.Where(i => i.Row.Asset.Length > 0 && !PlayInstrumentModels.IsKfm(i.Row.Asset)
            && packs.Exists(EffectArchive, i.Row.Asset.Replace('\\', '/').ToLowerInvariant())).OrderBy(i => i.Held ? 0 : 1).ToList();
        int nifItem = nifs.Count > 0 ? nifs[0].Id : 0;
        bool nifHeld = nifs.Count > 0 && nifs[0].Held;
        if (nifItem != 0)
        {
            RemoteEnter(remote, nifItem);
            remote.States.ChangeState(RemotePcStates.StatePlayInstrument, PlayInstrumentState.SubEnsemble);
            await Frames(1);
            var (nifHeldId, nifHeldSlot) = heldOf[nifItem];
            if (remote.InstrumentModels.Model == 0 || HungOn(remoteVisual) != 1 || On(remoteVisual, nifHeld ? nifHeldSlot : EquipSlot.RH) != (nifHeld ? nifHeldId : remoteRh))
                fails.Add($"ensemble: item {nifItem}'s models did not stay through the ensemble sub");
            RemoteRecord(remote, RemotePcStates.StateIdle, 0);
            await Frames(2);
        }
        else fails.Add("no instrument item with a nif model in the data");
        if (kfmItem != 0)
        {
            RemoteEnter(remote, kfmItem);
            remote.States.ChangeState(RemotePcStates.StatePlayInstrument, PlayInstrumentState.SubEnsemble);
            await Frames(1);
            if (actorParent.GetChildCount() != 1) fails.Add($"ensemble: item {kfmItem}'s actor did not stay through the ensemble sub");
            remote.Free();
            await Frames(2);
            if (actorParent.GetChildCount() != 0 || remote.InstrumentModels.Actor != null || remote.InstrumentModels.Held != null)
                fails.Add($"despawn inside the state: {actorParent.GetChildCount()} actors left");
        }
        if (nifItem != 0)
        {
            var otherVisual = builder.Build(md, "Female");   // a second PC, despawned with a hung model and a held item
            equip.Apply(otherVisual, md, 1, remoteWorn);
            var other = MakeRemote("C", otherVisual);
            RemoteEnter(other, nifItem);
            await Frames(1);
            bool hung = HungOn(otherVisual) == 1;
            int kept = other.InstrumentModels.Model;
            other.Free();
            await Frames(2);
            if (!hung || fx.IsKept(kept) || other.InstrumentModels.Model != 0 || other.InstrumentModels.Held != null) fails.Add($"despawn inside the state: item {nifItem}'s model {(hung ? "is left" : "never hung")}");
        }
        // the own PC leaves the tree inside the state (a field change, a relogin): Player._ExitTree drops the models
        if (nifItem != 0 || kfmItem != 0)
        {
            int item = kfmItem != 0 ? kfmItem : nifItem;
            var row = items.First(i => i.Id == item).Row;
            own.EnterPlayInstrument(item, row.Id, default);
            await Frames(1);
            own.QueueFree();
            await Frames(2);
            if (actorParent.GetChildCount() != 0 || own.InstrumentModels.Actor != null || own.InstrumentModels.Model != 0)
                fails.Add($"own leaves the tree inside the state: {actorParent.GetChildCount()} actors left");
        }

        GD.Print($"field instrument model: {items.Count} instrument items, {runs} runs (own and another PC); {heldNamed} items name a held item; " +
            $"held model in its slot {heldOk}/{held} ({heldLh} in the left hand, the worn right hand kept); row nif hung {nifOk}/{nif} ({missingNif} nif assets not in the archive); kfm actor placed {kfmOk}/{kfm}; " +
            $"worn right hand back {back}/{runs} (own worn {ownRh}, other worn {remoteRh}); {leftover} left over after the exit");
        if (ownRh == 0 || remoteRh == 0) fails.Add($"no worn right hand weapon to give back (own {ownRh}, other {remoteRh})");
        // both data sets hold an instrument in the hands: KMS by the items' presets, GMS2 by the rows' equip items
        if (held == 0) fails.Add($"no instrument item holds a model in the hands ({heldNamed} name a held item)");
        if (heldLh == 0) fails.Add("no LH-only held model in the list to check the worn right hand against");
        if (nif == 0) fails.Add("no instrument row with a nif model in the data");
    }

    /// <summary>The instrument models hung on a visual now.</summary>
    static int HungOn(Node3D visual)
    {
        int n = 0;
        foreach (var c in visual.GetChildren())
            if (c.Name.ToString().StartsWith("InstrumentModel_", StringComparison.Ordinal) && !c.IsQueuedForDeletion()) n++;
        return n;
    }

    async System.Threading.Tasks.Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
}
