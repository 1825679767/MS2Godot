using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/avatar_instrument_model.tscn) of the instrument's own models on the preview avatar, over every
/// instrument item of the data (itemdata/340.xml, the items whose InstrumentId names an instrument row). StatePlayInstrument::vfunc_4
/// (@0x140dde460, stateplayinstrumentdata.cpp:247-316): an item with an ItemPreset is put on as a Variant 5 item (PC::vfunc_127,
/// :302-316) in the right hand, so its preset model is built there in place of the worn weapon (the two trombone presets name
/// their kfm by an "urn:" name of the Effect pack, see EquipApplier.KfmOf); a row asset that is a nif hangs under the
/// avatar's root (:282-298); a kfm asset is an entity of the field world an AvatarPC owner leaves hidden (:262-266), counted apart.
/// The state's exit (vfunc_5 @0x140ddf110, :337-354) takes both off: a re-dress leaves neither, and the next instrument without a
/// preset gives the right hand back to the worn weapon. Runs on a male and a female starter look. Needs MS2_DATA and MS2_NIFXML.
/// The GMS2 data's instruments name no preset (itemPreset="empty"), so there only the row models are checked.
/// Quits with 0 when every item shows what the client puts on, else 1.
/// </summary>
public partial class AvatarInstrumentModelCheck : Node3D
{
    public override async void _Ready()
    {
        var fails = new List<string>();
        try { await Run(fails); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"avatar instrument model: {(fails.Count == 0 ? "ok" : $"FAIL ({fails.Count})\n  " + string.Join("\n  ", fails.Take(40)))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async System.Threading.Tasks.Task Run(List<string> fails)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var tables = GameTables.Shared(packs, "en");
        var rowsById = tables.Instruments.Instruments.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First());
        var equip = new EquipApplier(packs, ModelBuilder.Ui(packs, Settings.NifXml));
        var instrumentItems = new List<(int Id, Ms2.Ui.InstrumentTable.Instrument Row, bool Held)>();
        int noRow = 0;
        for (int id = 34000000; id < 34100000; id++)
        {
            if (tables.Items.Get(id) is not { } d || d.InstrumentId == 0) continue;
            if (!rowsById.TryGetValue(d.InstrumentId, out var row)) { noRow++; continue; }
            // a preset model with no group (34000069's 19100068) is put in no slot (FUN_1411ec190): the worn look stays
            instrumentItems.Add((id, row, d.ItemPreset != 0 && equip.WornModel(id)?.Element("slots")?.Elements("slot").Any() == true));
        }
        // an item without a preset model: the one played after a held one gives the right hand back
        int plain = instrumentItems.FirstOrDefault(i => !i.Held).Id;
        var control = new AvatarControl(new AvatarRotateLimit(0, 360), 0, 0, AvatarControl.PlayerStartZ);
        var skin = new SkinColor(new Rgba(0xC8, 0xD2, 0xE6, 0xFF), new Rgba(0xC8, 0xD2, 0xE6, 0xFF));
        int runs = 0, heldRuns = 0, heldShown = 0, nifRuns = 0, nifShown = 0, kfmRuns = 0, missingNif = 0, leftover = 0, handBack = 0;
        foreach (int gender in new[] { 0, 1 })
        {
            var (items, _) = Look.StarterLook.Build(packs, gender, 10, new Dictionary<string, int>(), 0);
            for (int i = 0; i < items.Count; i++) if (items[i].Uid == 0) items[i].Uid = 2001 + i;
            var look = new CharacterLook(3, "inst", (byte)gender, 0, items, skin);
            int wornRh = items.FirstOrDefault(i => i.Slot == EquipSlot.RH)?.Id ?? 0;
            foreach (var (id, row, held) in instrumentItems)
            {
                string at = $"{(gender == 0 ? "male" : "female")} item {id} (instrument {row.Id})";
                var view = AvatarView.Create(packs, Settings.NifXml, new Vector2I(64, 64), control, other: look);
                if (view == null) { fails.Add($"{at}: no avatar view"); continue; }
                AddChild(view);
                runs++;
                view.PlayInstrument(id, row, tables.CommonResource);
                for (int k = 0; k < 3; k++) await Frame();
                int rh = view.RightHandItem;
                if (held)
                {
                    heldRuns++;
                    if (rh == id) heldShown++;
                    else fails.Add($"{at}: the right hand builds {rh}, the item's preset model is not put on");
                }
                else if (rh != wornRh) fails.Add($"{at}: no preset model, yet the right hand builds {rh} (worn {wornRh})");
                string asset = row.Asset ?? "";
                if (asset.EndsWith(".kfm", StringComparison.OrdinalIgnoreCase)) kfmRuns++;
                else if (asset.Length > 0)
                {
                    if (!packs.Exists(CombatLayer.EffectArchive, asset.Replace('\\', '/').ToLowerInvariant())) missingNif++;
                    else
                    {
                        nifRuns++;
                        if (view.InstrumentModelShown) nifShown++;
                        else fails.Add($"{at}: the row's model {asset} does not hang on the avatar");
                    }
                }
                if (held && plain != 0 && plain != id)
                {
                    // the next instrument leaves the state first (vfunc_5: the item comes off), its own has no preset
                    view.PlayInstrument(plain, rowsById[tables.Items.Get(plain).InstrumentId], tables.CommonResource);
                    for (int k = 0; k < 2; k++) await Frame();
                    if (view.RightHandItem == wornRh) handBack++;
                    else fails.Add($"{at}: after item {plain} the right hand builds {view.RightHandItem}, not the worn {wornRh}");
                }
                view.Refresh();                      // a re-dress leaves the state: neither model stays
                for (int k = 0; k < 3; k++) await Frame();
                if (view.InstrumentModelShown || (held && view.RightHandItem == id)) leftover++;
                view.QueueFree();
                await Frame();
            }
        }
        GD.Print($"avatar instrument model: {instrumentItems.Count} instrument items ({noRow} naming no row), {runs} avatar runs; " +
            $"preset model in its hand {heldShown}/{heldRuns}, given back after a plain one {handBack}; row nif model hung {nifShown}/{nifRuns} " +
            $"({missingNif} nif assets not in the archive); {kfmRuns} kfm rows (no model on an AvatarPC); {leftover} left over after the re-dress");
        if (leftover > 0) fails.Add($"{leftover} runs kept an instrument model after the re-dress");
        // the GMS2 data's instruments all read itemPreset="empty" (no preset model): only the KMS data must hold some
        int presets = instrumentItems.Count(i => tables.Items.Get(i.Id).ItemPreset != 0);
        if (heldRuns == 0 && presets > 0) fails.Add($"{presets} instrument items name a preset, none with a model group");
        if (nifRuns == 0) fails.Add("no instrument row with a nif model in the data");
    }

    async System.Threading.Tasks.Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
}
