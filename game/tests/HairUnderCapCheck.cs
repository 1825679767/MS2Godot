using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Items;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/hair_under_cap.tscn) of the model variants a worn cap picks on a built body, over the whole list
/// (CapModelVariant; CEquipment::FUN_1411e6ab0, equipment.cpp:1716-1725):
/// <list type="bullet">
/// <item>the hair (FUN_1411eb3c0 / FUN_1411eb550): every hair (itemmodel 102) on each body whose gender it fits, put on alone,
/// then under one cap of each variant letter the caps have (put on and taken off with EquipApplier.Reapply, as a put-on does).
/// Where the data packs the hair's model of the cap's letter (the probation mage hat, a _C cap, gives the short _c hair), the
/// hair is rebuilt from that model: its name is the variant's and its drawn vertices are that model's, not the own one's;
/// else the hair keeps its own model. Taking the cap off puts the own model back.</item>
/// <item>the ears (FUN_1411eacf0): the ear item 10500001 under every cap (itemmodel 113) that fits the body: a cap that folds the
/// ears (a part named _D.nif or an earfold model) draws the ear's _D model, any other cap the own one.</item>
/// <item>the hidden cap (Customize::Equipment::HideSlot, customize.cpp:1387-1399): each of those caps again with a Customize tag
/// (passed as tagged, left out of the look). It draws nothing and the hair takes its own model (FUN_1411eb3c0 asks
/// FUN_1411dc670), but the ear keeps the worn cap's fold: FUN_1411eacf0 finds the cap by FUN_1411e1860(6, 6, 0), which asks
/// only PC::CanUseItem (pc.cpp:4683, no tag test).</item>
/// <item>a cap above that fails CanUseItem (bound to another character): it draws and covers nothing, so the usable cap under it
/// (layer 0) still picks the hair's variant and folds the ears (FUN_1411e1860(6, 6, 0) takes the top usable cap).</item>
/// </list>
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Prints the counts; quits with 0 when every look holds, else 1.
/// </summary>
public partial class HairUnderCapCheck : Node3D
{
    public override async void _Ready()
    {
        var fails = new List<string>();
        try { await Run(fails); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"hair under cap: {(fails.Count == 0 ? "ok" : $"FAIL ({fails.Count})\n  " + string.Join("\n  ", fails.Take(40)))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async System.Threading.Tasks.Task Run(List<string> fails)
    {
        var started = DateTime.UtcNow;
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var files = new ItemFiles(packs);
        int GenderOf(int id)
        {
            var e = files.Item(id);
            var limit = e?.Element("environment")?.Element("limit") ?? e?.Descendants("limit").FirstOrDefault();
            return int.TryParse((string)limit?.Attribute("genderLimit"), out int g) ? g : 2;
        }
        bool Fits(int id, int gender) => GenderOf(id) is var g && (g == 2 || g == gender);
        bool Exists(string n) => CapModelVariant.Exists(packs, n);
        var hairs = files.Models(102).Select(e => (int)e.Attribute("id")).Distinct().OrderBy(i => i).ToList();
        var caps = files.Models(113).Select(e => (int)e.Attribute("id")).Distinct().OrderBy(i => i).ToList();
        if (hairs.Count == 0) fails.Add("no hair in itemmodel 102");
        if (caps.Count == 0) fails.Add("no cap in itemmodel 113");
        const int Ear = 10500001;
        var tables = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage);
        int looks = 0, covered = 0, variants = 0, redrawn = 0, own = 0, folded = 0, unfolded = 0, earRedrawn = 0, hiddenFolded = 0, hiddenHair = 0;
        var missing = new SortedSet<int>();
        int bindSkipped = 0;

        foreach (int gender in new[] { 0, 1 })
        {
            string dir = gender == 0 ? "male" : "female";
            bool ForGender(XElement a) => AssetGender.Matches((string)a.Attribute("gender"), gender);
            var md = builder.LoadModel($"{dir}/{(gender == 0 ? "m_body.nif" : "f_body.nif")}");
            var v = builder.Build(md, dir);
            AddChild(v);
            var (items, _) = Look.StarterLook.Build(packs, gender, 10, new Dictionary<string, int>(), 0);
            for (int i = 0; i < items.Count; i++) if (items[i].Uid == 0) items[i].Uid = 2001 + i;
            var start = items.Where(i => i.Slot is not (EquipSlot.CP or EquipSlot.HR or EquipSlot.ER)).ToList();
            var equip = new EquipApplier(packs, builder);
            equip.Apply(v, md, gender, start);
            var skel = v.GetNode<Skeleton3D>("Model/" + ModelBuilder.SkeletonName);

            // one cap per variant letter this body can wear, the first in id order
            var byLetter = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (int c in caps.Where(c => Fits(c, gender)))
            {
                var first = CapModelVariant.WornAssets(equip.WornModel(c), ForGender).Select(a => (string)a.Attribute("name")).FirstOrDefault();
                if (first != null) byLetter.TryAdd(CapModelVariant.Variant(first, out _), c);
            }
            GD.Print($"hair under cap {dir}: caps by letter {string.Join(" ", byLetter.Select(p => $"{p.Key}:{p.Value}"))}");

            (int Hair, int Cap, string Want)? hairProbe = null;
            foreach (int h in hairs.Where(h => Fits(h, gender)))
            {
                var hair = new EquipItem { Id = h, Uid = 1001, Slot = EquipSlot.HR };
                var worn = start.Append(hair).ToList();
                equip.Reapply(v, worn);
                await Frame();
                if (equip.MissingIds.Contains(h)) { missing.Add(h); continue; }
                string ownName = CapModelVariant.WornAssets(equip.WornModel(h), ForGender).Select(a => (string)a.Attribute("name")).FirstOrDefault();
                int ownVerts = Vertices(skel, h);
                foreach (var (letter, c) in byLetter)
                {
                    looks++;
                    var cap = new EquipItem { Id = c, Uid = 9001, Slot = EquipSlot.CP };
                    equip.Reapply(v, worn.Append(cap));
                    await Frame();
                    string at = $"{dir} hair {h} under {letter} cap {c}";
                    string want = CapModelVariant.Swap(ownName, letter);
                    bool packed = want.Length > 0 && want != ownName && Exists(want);
                    string got = equip.WornModelName(v, EquipSlot.HR);
                    int verts = Vertices(skel, h);
                    if (packed)
                    {
                        variants++;
                        hairProbe ??= (h, c, want);
                        if (got != want) fails.Add($"{at}: wears {got}, the client {want}");
                        if (verts != ownVerts) redrawn++;
                    }
                    else
                    {
                        own++;
                        // only the name: a cap that hides parts of the hair (CP hide/cut) draws fewer of its vertices
                        if (got != ownName) fails.Add($"{at}: wears {got}, the client its own {ownName}");
                    }
                    if (h == hairs.First(x => Fits(x, gender)))
                    {
                        // the same cap hidden by a Customize tag: the hair wears its own model (FUN_1411eb3c0 asks FUN_1411dc670)
                        hiddenHair++;
                        equip.Reapply(v, worn, tagged: new[] { cap });
                        await Frame();
                        if (equip.WornModelName(v, EquipSlot.HR) != ownName) fails.Add($"{at}, cap hidden: wears {equip.WornModelName(v, EquipSlot.HR)}, the client its own {ownName}");
                    }
                    equip.Reapply(v, worn);
                    await Frame();
                    if (equip.WornModelName(v, EquipSlot.HR) != ownName || Vertices(skel, h) != ownVerts)
                        fails.Add($"{at}: taking the cap off left {equip.WornModelName(v, EquipSlot.HR)} ({Vertices(skel, h)} vertices), own {ownName} ({ownVerts})");
                }
            }

            // the ear item under every cap this body can wear (the starter hair, no earfold on its own)
            int foldProbe = 0;
            var ear = new EquipItem { Id = Ear, Uid = 1002, Slot = EquipSlot.ER };
            var withEar = start.Append(ear).ToList();
            equip.Reapply(v, withEar);
            await Frame();
            string earOwn = CapModelVariant.WornAssets(equip.WornModel(Ear), ForGender).Select(a => (string)a.Attribute("name")).FirstOrDefault();
            string earFolded = CapModelVariant.Folded(earOwn ?? "", true);
            if (earOwn == null) fails.Add($"{dir}: ear {Ear} has no model");
            else
            {
                var earShape = Shape(skel, Ear);
                foreach (int c in caps.Where(c => Fits(c, gender)))
                {
                    var capIm = equip.WornModel(c);
                    if (capIm == null) continue;
                    equip.Reapply(v, withEar.Append(new EquipItem { Id = c, Uid = 9001, Slot = EquipSlot.CP }));
                    await Frame();
                    if (equip.MissingIds.Contains(c)) { missing.Add(c); continue; }
                    bool folds = CapModelVariant.EarsFold(null, capIm, true, ForGender);
                    string want = folds && Exists(earFolded) ? earFolded : earOwn;
                    string got = equip.WornModelName(v, EquipSlot.ER);
                    if (folds) folded++; else unfolded++;
                    if (folds && foldProbe == 0 && got == earFolded) foldProbe = c;
                    if (got != want) fails.Add($"{dir} ear under cap {c}: wears {got}, the client {want}");
                    if (folds && Shape(skel, Ear) != earShape) earRedrawn++;
                    // the cap hidden by a Customize tag: no cap model, the ear as under the worn cap
                    equip.Reapply(v, withEar, tagged: new[] { new EquipItem { Id = c, Uid = 9001, Slot = EquipSlot.CP } });
                    await Frame();
                    string hiddenGot = equip.WornModelName(v, EquipSlot.ER);
                    if (hiddenGot != want) fails.Add($"{dir} ear under hidden cap {c}: wears {hiddenGot}, the client {want}");
                    if (Vertices(skel, c) != 0) fails.Add($"{dir}: hidden cap {c} still draws {Vertices(skel, c)} vertices");
                    if (folds && hiddenGot == want && want == earFolded) hiddenFolded++;
                }
                equip.Reapply(v, withEar);
                await Frame();
                if (equip.WornModelName(v, EquipSlot.ER) != earOwn) fails.Add($"{dir}: the ear kept {equip.WornModelName(v, EquipSlot.ER)} with the cap off");
            }

            // a usable layer 0 cap under a layer 1 cap bound to another character: the bound one draws and covers nothing
            var rule = Ms2.Ui.Hud.PcItemUse.WornRule.Of(tables.Items.Get, () => new Ms2.Ui.Hud.PcItemUse.Pc { CharacterId = 7, ServerTime = () => 1_000_000 });
            EquipItem Bound(int notId) => new()
            {
                Id = caps.First(c => c != notId && Fits(c, gender)), Uid = 9002, Slot = EquipSlot.CP, Variant = 1,
                Transfer = new ItemTransfer { HasBinding = true, BindingId = 16 },
            };
            if (hairProbe is { } hp && foldProbe != 0)
            {
                var under = new EquipItem { Id = hp.Cap, Uid = 9001, Slot = EquipSlot.CP, Variant = 0 };
                var over = Bound(hp.Cap);
                if (rule.Covers(over)) bindSkipped++;
                else
                {
                    equip.Apply(v, md, gender, start.Append(new EquipItem { Id = hp.Hair, Uid = 1001, Slot = EquipSlot.HR }).Append(under).Append(over).ToList(), rule: rule);
                    await Frame();
                    covered++;
                    string got = equip.WornModelName(v, EquipSlot.HR);
                    if (got != hp.Want) fails.Add($"{dir} hair {hp.Hair} under cap {hp.Cap} under a bound cap: wears {got}, the client {hp.Want}");
                    var underFold = new EquipItem { Id = foldProbe, Uid = 9001, Slot = EquipSlot.CP, Variant = 0 };
                    equip.Apply(v, md, gender, start.Append(ear).Append(underFold).Append(Bound(foldProbe)).ToList(), rule: rule);
                    await Frame();
                    string earGot = equip.WornModelName(v, EquipSlot.ER);
                    if (earGot != earFolded) fails.Add($"{dir} ear under folding cap {foldProbe} under a bound cap: wears {earGot}, the client {earFolded}");
                }
            }
            else fails.Add($"{dir}: no hair variant or folding cap to probe a bound cap over a usable one");
            v.QueueFree();
            await Frame();
        }
        GD.Print($"hair under cap: {covered} looks with a bound cap over a usable one ({bindSkipped} skipped: the bind is skipped)");
        GD.Print($"hair under cap: {looks} hair x cap looks ({variants} take the cap's variant, {redrawn} of them drawn "
            + $"from other geometry, {own} keep their own), ear under {folded} folding caps ({earRedrawn} drawn from the _D geometry, {hiddenFolded} kept folded with the cap hidden) and {unfolded} other caps, {hiddenHair} hair looks under a hidden cap, {(DateTime.UtcNow - started).TotalSeconds:F0} s");
        GD.Print($"hair under cap: {missing.Count} items with no model file in the data: {string.Join(",", missing)}");
        if (looks == 0) fails.Add("no hair x cap look");
        if (variants == 0) fails.Add("no hair took a cap's variant");
        if (redrawn == 0) fails.Add("no hair under a cap was drawn from its variant's geometry");
        if (folded == 0) fails.Add("no cap folded the ears");
        if (earRedrawn == 0) fails.Add("no folded ear was drawn from its _D geometry");
        if (hiddenFolded == 0) fails.Add("no ear kept its fold under a hidden cap");
    }

    /// <summary>The vertices drawn by an item's meshes under the skeleton.</summary>
    static int Vertices(Skeleton3D skel, int id) =>
        skel.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>()
            .Where(m => !m.IsQueuedForDeletion() && m.Visible && CapPlaceCheck.Under(m, skel, $"eq{id}_"))
            .Sum(m => m.Mesh is ArrayMesh mesh ? Enumerable.Range(0, mesh.GetSurfaceCount()).Sum(s => mesh.SurfaceGetArrayLen(s)) : 0);

    /// <summary>The drawn vertices of an item and the size of their bounds (cm, rounded): a folded ear has the own ear's
    /// vertex count, bent into another shape.</summary>
    static (int, Vector3I) Shape(Skeleton3D skel, int id)
    {
        var meshes = skel.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>()
            .Where(m => !m.IsQueuedForDeletion() && m.Visible && CapPlaceCheck.Under(m, skel, $"eq{id}_") && m.Mesh != null).ToList();
        if (meshes.Count == 0) return (0, Vector3I.Zero);
        var box = meshes[0].Mesh.GetAabb();
        foreach (var m in meshes.Skip(1)) box = box.Merge(m.Mesh.GetAabb());
        return (Vertices(skel, id), (Vector3I)(box.Size * 1000).Round());
    }

    async System.Threading.Tasks.Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
}
