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
/// instrument item of the data (ItemPreviewCamera.IsInstrumentItem over every item: itemdata/340.xml and 341.xml on the KMS
/// data, the itemdata files on the GMS2 data), each with the instrument row its InstrumentId names. StatePlayInstrument::vfunc_4 (@0x140dde460, stateplayinstrumentdata.cpp:247-316):
/// an item with an ItemPreset is put on as a Variant 5 item (PC::vfunc_127, :302-316), its model in the slot of its first model
/// group (an LH-only one leaves the worn right hand item; the two trombone presets name their kfm by an "urn:" name of the
/// Effect pack, see EquipApplier.KfmOf); data whose instruments name no preset holds the row's equipItemId (<see cref="HeldTool"/>,
/// the GMS2 data); a row asset that is a nif hangs under the avatar's root (:282-298); a kfm asset is an entity of the field world
/// an AvatarPC owner leaves hidden (:262-266), counted apart. The state's exit (vfunc_5 @0x140ddf110, :337-354) takes both off:
/// a re-dress leaves neither, and the next instrument without a held item gives the hand back to the worn item. Every texture
/// the held models and hung nifs look up is found (the hung nifs' in the Effect pack, CFileSystem::FindTexturePath,
/// filesystem.cpp:708-747). Runs on a male and a female starter look. Needs MS2_DATA and MS2_NIFXML.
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

    /// <summary>Every item id of the data set: the rows of the itemdata/&lt;n&gt;.xml files and the item/&lt;a&gt;/&lt;b&gt;/&lt;id&gt;.xml files.</summary>
    internal static SortedSet<int> ItemIds(PackSet packs)
    {
        var ids = new SortedSet<int>();
        var perFile = new System.Text.RegularExpressions.Regex(@"^item/\d+/\d+/(\d+)\.xml$");
        foreach (var entry in packs.List("Xml"))
        {
            if (entry.StartsWith("itemdata/") && entry.EndsWith(".xml") && int.TryParse(entry[9..^4], out _))
                foreach (var e in Ms2.Formats.Text.PackXml.Parse(packs.Read("Xml", entry)).Root.Elements("item"))
                    { if (int.TryParse((string)e.Attribute("id"), out int i)) ids.Add(i); }
            else if (perFile.Match(entry) is { Success: true } m) ids.Add(int.Parse(m.Groups[1].Value));
        }
        return ids;
    }

    async System.Threading.Tasks.Task Run(List<string> fails)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var tables = GameTables.Shared(packs, "en");
        var rowsById = tables.Instruments.Instruments.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First());
        var equip = new EquipApplier(packs, ModelBuilder.Ui(packs, Settings.NifXml));
        var instrumentItems = new List<(int Id, Ms2.Ui.InstrumentTable.Instrument Row, int HeldId, EquipSlot Slot, bool Held)>();
        int noRow = 0, named = 0;
        foreach (int id in ItemIds(packs))
        {
            if (tables.Items.Get(id) is not { } d || !ItemPreviewCamera.IsInstrumentItem(d)) continue;
            if (!rowsById.TryGetValue(d.InstrumentId, out var row)) { noRow++; continue; }
            var (heldId, slot) = HeldTool.Instrument(tables, id, row.EquipItemId);
            if (heldId != 0) named++;
            // a held model with no named group (34000069's 19100068, the GMS2 empty slot) is put in no slot (FUN_1411ec190)
            bool held = heldId != 0 && equip.WornModel(heldId)?.Element("slots")?.Elements("slot")
                .Any(e => !string.IsNullOrEmpty((string)e.Attribute("name"))) == true;
            instrumentItems.Add((id, row, heldId, slot, held));
        }
        // an item without a held model: the one played after a held one gives the hand back
        int plain = instrumentItems.FirstOrDefault(i => !i.Held).Id;
        var control = new AvatarControl(new AvatarRotateLimit(0, 360), 0, 0, AvatarControl.PlayerStartZ);
        var skin = new SkinColor(new Rgba(0xC8, 0xD2, 0xE6, 0xFF), new Rgba(0xC8, 0xD2, 0xE6, 0xFF));
        int runs = 0, heldRuns = 0, heldShown = 0, nifRuns = 0, nifShown = 0, kfmRuns = 0, missingNif = 0, leftover = 0, handBack = 0;
        int texLooked = 0, texMissed = 0;
        foreach (int gender in new[] { 0, 1 })
        {
            var (items, _) = Look.StarterLook.Build(packs, gender, 10, new Dictionary<string, int>(), 0);
            for (int i = 0; i < items.Count; i++) if (items[i].Uid == 0) items[i].Uid = 2001 + i;
            var look = new CharacterLook(3, "inst", (byte)gender, 0, items, skin);
            var worn = items.GroupBy(i => i.Slot).ToDictionary(g => g.Key, g => g.First().Id);
            int Worn(EquipSlot s) => worn.TryGetValue(s, out int w) ? w : 0;
            foreach (var (id, row, heldId, slot, held) in instrumentItems)
            {
                string at = $"{(gender == 0 ? "male" : "female")} item {id} (instrument {row.Id}, held {heldId} {slot})";
                var view = AvatarView.Create(packs, Settings.NifXml, new Vector2I(64, 64), control, other: look);
                if (view == null) { fails.Add($"{at}: no avatar view"); continue; }
                AddChild(view);
                for (int k = 0; k < 2; k++) await Frame();
                runs++;
                var tex0 = view.TextureCounts;
                view.PlayInstrument(id, row, tables.CommonResource);
                for (int k = 0; k < 3; k++) await Frame();
                var tex1 = view.TextureCounts;
                texLooked += tex1.Looked - tex0.Looked;
                texMissed += tex1.Missed - tex0.Missed;
                if (held)
                {
                    heldRuns++;
                    int built = view.BuiltItemIn(slot);
                    if (built == heldId && view.HeldInstrument == heldId) heldShown++;
                    else fails.Add($"{at}: {slot} builds {built} (state holds {view.HeldInstrument}), the held item is not put on");
                    if (slot != EquipSlot.RH && view.RightHandItem != Worn(EquipSlot.RH))
                        fails.Add($"{at}: an {slot}-only held item, yet the right hand builds {view.RightHandItem} (worn {Worn(EquipSlot.RH)})");
                }
                // the state still puts an item with no named group on (vfunc_127), in no slot: the worn item stays
                else if (view.RightHandItem != Worn(EquipSlot.RH) || view.HeldInstrument != heldId)
                    fails.Add($"{at}: no held model, yet the right hand builds {view.RightHandItem} (worn {Worn(EquipSlot.RH)}), state holds {view.HeldInstrument}");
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
                    // the next instrument leaves the state first (vfunc_5: the item comes off), its own holds nothing
                    view.PlayInstrument(plain, rowsById[tables.Items.Get(plain).InstrumentId], tables.CommonResource);
                    for (int k = 0; k < 2; k++) await Frame();
                    if (view.BuiltItemIn(slot) == Worn(slot) && view.HeldInstrument == 0) handBack++;
                    else fails.Add($"{at}: after item {plain} {slot} builds {view.BuiltItemIn(slot)}, not the worn {Worn(slot)}");
                }
                view.Refresh();                      // a re-dress leaves the state: neither model stays
                for (int k = 0; k < 3; k++) await Frame();
                if (view.InstrumentModelShown || view.HeldInstrument != 0 || (held && view.BuiltItemIn(slot) == heldId)) leftover++;
                view.QueueFree();
                await Frame();
            }
        }
        GD.Print($"avatar instrument model: {instrumentItems.Count} instrument items ({noRow} naming no row, {named} naming a held item), " +
            $"{runs} avatar runs; held model in its slot {heldShown}/{heldRuns}, given back after a plain one {handBack}; row nif model hung " +
            $"{nifShown}/{nifRuns} ({missingNif} nif assets not in the archive); {kfmRuns} kfm rows (no model on an AvatarPC); " +
            $"{leftover} left over after the re-dress; textures found {texLooked - texMissed}/{texLooked}");
        if (leftover > 0) fails.Add($"{leftover} runs kept an instrument model after the re-dress");
        if (named > 0 && heldRuns == 0) fails.Add($"{named} instrument items name a held item (preset or row equipItemId), none shows one");
        if (nifRuns == 0) fails.Add("no instrument row with a nif model in the data");
        if (texLooked == 0) fails.Add("the instrument models looked up no texture");
        if (texMissed != 0) fails.Add($"{texMissed} of {texLooked} instrument model textures not found (see the texture warnings)");
    }

    async System.Threading.Tasks.Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
}
