using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Net.Packets;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless census (res://tests/worn_glow_census.tscn) of the worn item glow pass over the whole list. The client's glow click
/// draws every object of the main view whose material passes MS2MaterialSwapProcessor's test (PostProcessingService::CreateGlowClick
/// @0x1416a92e0, postprocessingservice.cpp:2810-2840; FUN_1414cffc0, ms2materialswapprocessor.cpp:158-170), a worn item's
/// as a field object's. The census:
/// <list type="bullet">
/// <item>reads every nif of the item pack and counts the ones with a mesh the glow pass keeps (ModelBuilder.HasGlowTwin: a glow
/// map or a night glow, a kept blend), and the body nifs with one;</item>
/// <item>finds every item model whose slot assets name such a nif (a .nif, or a kfm's nif) and wears it, alone in its slot over
/// the starter look, on each body whose gender it fits (itemdata limit genderLimit);</item>
/// <item>for each worn mesh the glow pass keeps: a twin is built (the mesh's child, or its sibling for a built model), on the
/// glow layer only, sharing the mesh; a skinned mesh's twin shares its Skin and resolves the same skeleton; a rigid one's
/// stands where the mesh does; it fades with the mesh (NodeFade.TwinOf) and shows exactly when the mesh does; no other worn
/// mesh has one;</item>
/// <item>after the put-off no twin is left;</item>
/// <item>per gender, the heaviest set (the item with the most glow meshes in each slot, worn together) is put on and off 20
/// times and the put-on's median ms printed (the Reapply call alone).</item>
/// </list>
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Prints the counts and the failures grouped by item. Quits with 0 when every
/// item holds, else 1.
/// </summary>
public partial class WornGlowCensusCheck : Node3D
{
    const string ItemArchive = "Resource/Model/Item";

    public override async void _Ready()
    {
        var fails = new List<string>();
        try { await Run(fails); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"worn glow census: {(fails.Count == 0 ? "ok" : $"FAIL ({fails.Count})\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static XDocument Models(PackSet packs, int prefix) =>
        packs.Exists("Xml", $"itemmodel/{prefix}.xml") ? PackXml.Parse(packs.Read("Xml", $"itemmodel/{prefix}.xml"))
            : Ms2.Formats.World.PerFileTable.ItemModels(packs, prefix);

    /// <summary>The item pack entry of an asset: a .nif by its name, a kfm's nif beside the kfm (as EquipApplier.AttachKfm
    /// reads it); null for another pack's model or a missing kfm.</summary>
    static string Entry(PackSet packs, string asset)
    {
        const string prefix = "Data/Resource/Model/Item/";
        string name = asset.Trim().Replace('\\', '/');
        if (name.EndsWith(".nif", StringComparison.OrdinalIgnoreCase))
        {
            if (name.StartsWith("Data/Resource/Model/", StringComparison.OrdinalIgnoreCase) && !name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
            return (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? name[prefix.Length..] : name).ToLowerInvariant();
        }
        string kfmName = name.Replace("urn:gamebryo-animation:", "").Replace("urn:", "");
        string kfmEntry = kfmName.Length > 0 ? packs.FindByFileName(ItemArchive, kfmName.ToLowerInvariant() + ".kfm") : null;
        if (kfmEntry == null) return null;
        try { return kfmEntry[..(kfmEntry.LastIndexOf('/') + 1)] + System.IO.Path.GetFileName(KfmFile.Load(packs.Read(ItemArchive, kfmEntry)).Nif.Replace('\\', '/')).ToLowerInvariant(); }
        catch (Exception) { return null; }
    }

    /// <summary>A mesh's glow twin by its name, the mesh's child or its sibling (the lookup is the census's own, so it runs on a
    /// tree without ModelBuilder.GlowTwinOf too).</summary>
    static MeshInstance3D TwinOf(MeshInstance3D mi)
    {
        var path = new NodePath(mi.Name + "_glow");
        var t = mi.GetNodeOrNull<MeshInstance3D>(path) ?? mi.GetParent()?.GetNodeOrNull<MeshInstance3D>(path);
        return t != null && !t.IsQueuedForDeletion() ? t : null;
    }

    async System.Threading.Tasks.Task Run(List<string> fails)
    {
        var started = DateTime.UtcNow;
        GlowPass.Wanted = true;     // as a field with the glow pass sets it (Field)
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);

        // 1. every nif of the item pack
        int nifs = 0, unreadable = 0, glowMap = 0, kept = 0, nightOnly = 0, blendCut = 0, glowMeshes = 0;
        var glowEntries = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var entry in packs.List(ItemArchive).Where(e => e.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)).OrderBy(e => e, StringComparer.Ordinal).ToList())
        {
            nifs++;
            ModelData md;
            try { md = builder.LoadModel(ItemArchive, entry); } catch (Exception) { unreadable++; continue; }
            if (md == null) { unreadable++; continue; }
            bool anyMap = md.Meshes.Any(m => m.Textures.ContainsKey("glow"));
            int n = md.Meshes.Count(ModelBuilder.HasGlowTwin);
            if (anyMap) glowMap++;
            if (anyMap && n == 0) blendCut++;
            if (n > 0 && !anyMap) nightOnly++;
            if (n == 0) continue;
            kept++; glowMeshes += n;
            glowEntries[entry.ToLowerInvariant()] = n;
        }
        GD.Print($"worn glow census: {nifs} item nifs ({unreadable} unreadable), {glowMap} with a glow map, {kept} with a mesh the glow pass keeps ({glowMeshes} meshes; {nightOnly} by night glow only), {blendCut} with a glow map on a blend the pass drops");
        foreach (var body in new[] { "male/m_body.nif", "female/f_body.nif" })
        {
            var md = builder.LoadModel(body);
            GD.Print($"worn glow census: body {body}: {md.Meshes.Count(ModelBuilder.HasGlowTwin)} glow meshes");
        }

        // 2. the item models wearing them
        var files = new Ms2.Ui.Items.ItemFiles(packs);
        int GenderOf(int id)
        {
            var e = files.Item(id);
            var limit = e?.Element("environment")?.Element("limit") ?? e?.Descendants("limit").FirstOrDefault();
            return int.TryParse((string)limit?.Attribute("genderLimit"), out int g) ? g : 2;
        }
        var items = new SortedDictionary<int, EquipSlot>();
        var namedBy = new Dictionary<int, List<string>>();
        var usedEntries = new HashSet<string>(StringComparer.Ordinal);
        int noSlot = 0;
        for (int prefix = 100; prefix < 1000; prefix++)
        {
            XDocument doc;
            try { doc = Models(packs, prefix); } catch (Exception) { continue; }
            foreach (var im in doc?.Descendants("ItemModel") ?? Enumerable.Empty<XElement>())
            {
                if (!int.TryParse((string)im.Attribute("id"), out int id)) continue;
                var slots = im.Element("slots")?.Elements("slot").ToList() ?? new List<XElement>();
                bool glows = false;
                foreach (var a in slots.SelectMany(s => s.Elements("asset")))
                    if (Entry(packs, (string)a.Attribute("name") ?? "") is { } e && glowEntries.ContainsKey(e))
                    {
                        glows = true; usedEntries.Add(e);
                        if (!namedBy.TryGetValue(id, out var l)) namedBy[id] = l = new();
                        l.Add($"{e} (gender {(string)a.Attribute("gender") ?? "-"})");
                    }
                if (!glows) continue;
                if (slots.Count == 0 || !Enum.TryParse<EquipSlot>((string)slots[0].Attribute("name"), true, out var slot) || slot == EquipSlot.Unknown) { noSlot++; continue; }
                items[id] = slot;
            }
        }
        var unused = glowEntries.Keys.Where(e => !usedEntries.Contains(e)).ToList();
        GD.Print($"worn glow census: {items.Count} item models wear them ({noSlot} with no wearable slot); {unused.Count} glow nifs no item model names: {string.Join(",", unused.Take(20))}");
        if (items.Count == 0) fails.Add("no item model wears a glow nif");

        // 3. worn
        var byItem = new SortedDictionary<int, List<string>>();
        void Fail(int id, string what) { if (!byItem.TryGetValue(id, out var l)) byItem[id] = l = new(); l.Add(what); }
        var missing = new SortedSet<int>();
        var unhungIds = new SortedSet<int>(); var redirectIds = new SortedSet<int>();
        int worn = 0, notHung = 0, redirected = 0, unfaded = 0, twins = 0, childTwins = 0, siblingTwins = 0, skinned = 0, rigid = 0, faded = 0, hidden = 0, freed = 0;
        foreach (int gender in new[] { 0, 1 })
        {
            string dir = gender == 0 ? "male" : "female";
            var md = builder.LoadModel($"{dir}/{(gender == 0 ? "m_body.nif" : "f_body.nif")}");
            var v = builder.Build(md, dir);
            AddChild(v);
            var (look, _) = Look.StarterLook.Build(packs, gender, 10, new Dictionary<string, int>(), 0);
            for (int i = 0; i < look.Count; i++) if (look[i].Uid == 0) look[i].Uid = 2001 + i;
            var equip = new EquipApplier(packs, builder);
            equip.Apply(v, md, gender, look);
            var gItems = items.Where(kv => GenderOf(kv.Key) is var g && (g == 2 || g == gender)).ToList();
            GD.Print($"worn glow census {dir}: {gItems.Count} items");
            var heaviest = new Dictionary<EquipSlot, (int Id, int Glow)>();
            foreach (var (id, slot) in gItems)
            {
                var start = look.Where(i => i.Slot != slot).ToList();
                var item = new EquipItem { Id = id, Uid = 9001, Slot = slot };
                int notAttachedBefore = equip.NotAttached;
                equip.Reapply(v, start.Append(item).ToList());
                await Frame();
                if (equip.MissingIds.Contains(id)) { missing.Add(id); equip.Reapply(v, look); continue; }
                worn++;
                string at = $"{dir} {slot}";
                var made = new List<MeshInstance3D>();
                int glow = 0;
                foreach (var (mi, m) in equip.MeshesOf(v, slot))
                {
                    if (!GodotObject.IsInstanceValid(mi)) continue;
                    var twin = TwinOf(mi);
                    if (!ModelBuilder.HasGlowTwin(m))
                    {
                        if (twin != null) Fail(id, $"{at}: {mi.Name} has a twin but no glow map");
                        continue;
                    }
                    glow++;
                    if (twin == null) { Fail(id, $"{at}: {mi.Name} ({m.Textures.GetValueOrDefault("glow")}) has no glow twin"); continue; }
                    twins++; made.Add(twin);
                    if (twin.GetParent() == mi) childTwins++; else if (twin.GetParent() == mi.GetParent()) siblingTwins++;
                    else Fail(id, $"{at}: {mi.Name}'s twin hangs on {twin.GetParent()?.Name}");
                    if (twin.Mesh != mi.Mesh) Fail(id, $"{at}: {mi.Name}'s twin draws another mesh");
                    if (twin.Layers != GlowPass.Bit) Fail(id, $"{at}: {mi.Name}'s twin is on layers {twin.Layers}");
                    if (twin.MaterialOverride == null) Fail(id, $"{at}: {mi.Name}'s twin has no glow material");
                    if (mi.Skin != null)
                    {
                        skinned++;
                        if (twin.Skin != mi.Skin) Fail(id, $"{at}: {mi.Name}'s twin has another skin");
                        var own = mi.GetNodeOrNull<Skeleton3D>(mi.Skeleton);
                        if (own == null || twin.GetNodeOrNull<Skeleton3D>(twin.Skeleton) != own) Fail(id, $"{at}: {mi.Name}'s twin is not on its skeleton");
                    }
                    else
                    {
                        rigid++;
                        if (!twin.GlobalTransform.IsEqualApprox(mi.GlobalTransform)) Fail(id, $"{at}: {mi.Name}'s twin stands at {twin.GlobalPosition}, the mesh at {mi.GlobalPosition}");
                    }
                    // the fade walk skips a mesh with an alpha controller or the 0x400 flag (ModelBuilder.Attached): its twin
                    // stays as the mesh does
                    if (!mi.HasMeta(NodeFade.Meta)) unfaded++;
                    else if (NodeFade.TwinOf(mi) == twin) faded++;
                    else Fail(id, $"{at}: {mi.Name}'s twin does not fade with it");
                    if (twin.IsVisibleInTree() != mi.IsVisibleInTree()) Fail(id, $"{at}: {mi.Name} shown {mi.IsVisibleInTree()}, its twin {twin.IsVisibleInTree()}");
                    else if (!mi.IsVisibleInTree()) hidden++;
                }
                // the item's preset model (itemdata itemPreset) is what it wears: one naming no glow nif has none to keep
                bool redirect = int.TryParse((string)equip.WornModel(id)?.Attribute("id"), out int wornModel) && wornModel != id && !namedBy.ContainsKey(wornModel);
                // a part the client hangs nowhere (no part name, a missing self node, a missed target: EquipApplier.NotAttached;
                // the CP creatures with no targetnode show through their characterIdle effect) has no worn mesh to glow
                bool unhung = equip.MeshesOf(v, slot).Count == 0 && equip.NotAttached > notAttachedBefore;
                if (glow == 0 && redirect) { redirected++; redirectIds.Add(id); }
                else if (glow == 0 && unhung) { notHung++; unhungIds.Add(id); }
                else if (glow == 0)
                {
                    var picks = equip.MeshesOf(v, slot);
                    Fail(id, $"{at}: no worn mesh the glow pass keeps (model {(string)equip.WornModel(id)?.Attribute("id")}, worn {equip.WornModelName(v, slot)}, {picks.Count} meshes: {string.Join(",", picks.Take(4).Select(p => p.Node.Name.ToString()))}; glow nifs {string.Join(", ", namedBy[id])})");
                }
                if (!heaviest.TryGetValue(slot, out var h) || glow > h.Glow) heaviest[slot] = (id, glow);
                equip.Reapply(v, look);
                await Frame();
                foreach (var t in made)
                    if (GodotObject.IsInstanceValid(t) && !t.IsQueuedForDeletion()) Fail(id, $"{at}: twin {t.Name} left after the put-off");
                    else freed++;
            }
            // the heaviest set: put on and off 20 times, the put-on's Reapply timed alone
            var set = heaviest.Values.Select(x => new EquipItem { Id = x.Id, Uid = 9100 + x.Id % 100, Slot = items[x.Id] }).ToList();
            var dressed = look.Where(i => set.All(s => s.Slot != i.Slot)).Concat(set).ToList();
            var ms = new List<double>();
            for (int r = 0; r < 21; r++)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                equip.Reapply(v, dressed);
                sw.Stop();
                if (r > 0) ms.Add(sw.Elapsed.TotalMilliseconds);    // the first reads the files
                await Frame();
                equip.Reapply(v, look);
                await Frame();
            }
            ms.Sort();
            GD.Print($"worn glow census {dir}: heaviest set {string.Join(",", set.Select(s => $"{s.Slot}:{s.Id}"))} ({heaviest.Values.Sum(x => x.Glow)} glow meshes): put-on median {ms[ms.Count / 2]:F2} ms, min {ms[0]:F2}, max {ms[^1]:F2}");
            v.QueueFree();
            await Frame();
        }
        foreach (var (id, l) in byItem)
            fails.Add($"item {id}: {l.Count}, e.g. {string.Join("; ", l.Take(3))}");
        GD.Print($"worn glow census: {worn} wears ({notHung} of parts the client hangs nowhere: {string.Join(",", unhungIds)}; {redirected} of preset models with no glow nif: {string.Join(",", redirectIds)}), {twins} twins ({childTwins} children, {siblingTwins} siblings; {skinned} skinned, {rigid} rigid), {faded} fade-linked ({unfaded} on meshes the fade walk skips), {hidden} hidden with their mesh, {freed} freed on the put-off; {byItem.Count} items failing, {(DateTime.UtcNow - started).TotalSeconds:F0} s");
        GD.Print($"worn glow census: {missing.Count} items with no model file in the data: {string.Join(",", missing)}");
        if (worn == 0) fails.Add("no glow item worn");
    }

    async System.Threading.Tasks.Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
}
