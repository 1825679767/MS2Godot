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
/// Headless check (res://tests/face_shadow_twin.tscn) of a pc's shadow-only meshes below the character shadow level, over every
/// face item (itemmodel 103) on each body whose gender it fits. A blended mesh casts through a "_shadow" twin
/// (ModelBuilder.Attached: ShadowsOnly, drawn with the opaque caster form of the mesh's own texture), a face item's FA mesh
/// among them. Below the level the client clears the model's casters (SetShadowCaster @0x141567330,
/// unit_141567000.cpp:184-224; FieldShadows.ModelCasters) and draws the model as before; a twin whose cast was only set Off
/// was drawn in colour instead, the face item's default face under the shown face layer (other eyes and brows over the face).
/// For each face: put on (EquipApplier.Reapply), the casters cleared at the headless level (2, below every row's real-shadow
/// level), then no twin is drawn and no shown mesh casts. Once per body a fade (NodeFade) runs before the casters are cleared
/// and ends after: the faded model casts nothing, before and after the clearing, and gets no cast back when the fade ends. Then, with the casters cleared,
/// a cap is put on and taken off (Reapply builds the cap and the hair, ears and face of its model variant again): the parts
/// built again stay out of the shadow and their twins are not drawn (FieldShadows.Recast).
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Prints the counts; quits with 0 when every look holds, else 1.
/// </summary>
public partial class FaceShadowTwinCheck : Node3D
{
    const string Kind = Ms2.Formats.Options.GraphicOptionTable.MyPC;

    public override async void _Ready()
    {
        var fails = new List<string>();
        try { await Run(fails); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"face shadow twin: {(fails.Count == 0 ? "ok" : $"FAIL ({fails.Count})\n  " + string.Join("\n  ", fails.Take(40)))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async System.Threading.Tasks.Task Run(List<string> fails)
    {
        if (FieldShadows.RealShadow(Kind)) { fails.Add($"level {FieldShadows.Level} casts the real shadow: nothing to check"); return; }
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
        var faces = files.Models(103).Select(e => (int)e.Attribute("id")).Distinct().OrderBy(i => i).ToList();
        if (faces.Count == 0) fails.Add("no face in itemmodel 103");
        int looks = 0, faceTwins = 0, twins = 0, fadeTaken = 0, capLooks = 0, capRebuilt = 0, capTwins = 0;
        var missing = new SortedSet<int>();

        foreach (int gender in new[] { 0, 1 })
        {
            string dir = gender == 0 ? "male" : "female";
            var md = builder.LoadModel($"{dir}/{(gender == 0 ? "m_body.nif" : "f_body.nif")}");
            var v = builder.Build(md, dir);
            AddChild(v);
            var (items, _) = Look.StarterLook.Build(packs, gender, 10, new Dictionary<string, int>(), 0);
            for (int i = 0; i < items.Count; i++) if (items[i].Uid == 0) items[i].Uid = 2001 + i;
            var start = items.Where(i => i.Slot != EquipSlot.FA).ToList();
            var equip = new EquipApplier(packs, builder);
            equip.Apply(v, md, gender, start);
            int firstFace = 0, lastFace = 0;

            foreach (int f in faces.Where(f => GenderOf(f) is var g && (g == 2 || g == gender)))
            {
                equip.Reapply(v, start.Append(new EquipItem { Id = f, Uid = 1001, Slot = EquipSlot.FA }).ToList());
                await Frame();
                if (equip.MissingIds.Contains(f)) { missing.Add(f); continue; }
                if (firstFace == 0) firstFace = f;
                lastFace = f;
                looks++;
                var shadowOnly = Twins(v);
                twins += shadowOnly.Count;
                faceTwins += shadowOnly.Count(t => t.Name.ToString().StartsWith($"eq{f}_"));
                FieldShadows.ModelCasters(v, Kind);
                Holds(v, shadowOnly, $"{dir} face {f}", fails);
            }
            // a cap on and off after the casters were cleared: the slots Reapply builds again keep them cleared
            if (lastFace != 0)
            {
                var faceItem = new EquipItem { Id = lastFace, Uid = 1001, Slot = EquipSlot.FA };
                int cap = new[] { 11300018, 11300262, 11300003 }.FirstOrDefault(c => GenderOf(c) is var g && (g == 2 || g == gender));
                if (cap == 0) fails.Add($"{dir}: no cap of the list fits");
                else
                {
                    var bare = start.Where(i => i.Slot != EquipSlot.CP).Append(faceItem).ToList();
                    foreach (var (worn, what) in new[] {
                        (bare.Append(new EquipItem { Id = cap, Uid = 1002, Slot = EquipSlot.CP }).ToList(), "put on"),
                        (bare, "taken off") })
                    {
                        equip.Reapply(v, worn);
                        capRebuilt += equip.SlotsRebuilt;
                        await Frame();
                        capLooks++;
                        var capTwinsNow = Twins(v);
                        capTwins += capTwinsNow.Count;
                        Holds(v, capTwinsNow, $"{dir} cap {cap} {what} below the level", fails);
                    }
                }
            }
            v.QueueFree();
            await Frame();

            // a fade over the casters clearing: the faded model casts nothing (NodeFade), no cast back when it ends
            if (firstFace == 0) continue;
            var fv = builder.Build(md, dir);
            AddChild(fv);
            new EquipApplier(packs, builder).Apply(fv, md, gender, start.Append(new EquipItem { Id = firstFace, Uid = 1001, Slot = EquipSlot.FA }).ToList());
            await Frame();
            var unfaded = Twins(fv);
            NodeFade.Set(fv, 0.5f, true);
            int taken = fv.FindChildren("*", "GeometryInstance3D", true, false).OfType<GeometryInstance3D>().Count(g => FieldShadows.Holds(g, FieldShadows.CastHold.Fade));
            fadeTaken += taken;
            if (taken == 0) fails.Add($"{dir}: the fade took no cast");
            Holds(fv, unfaded, $"{dir} faded face {firstFace}", fails);
            FieldShadows.ModelCasters(fv, Kind);
            Holds(fv, unfaded, $"{dir} faded face {firstFace} below the level", fails);
            NodeFade.Set(fv, 1f, true);
            await Frame();
            foreach (var g in Shown(fv))
                if (g.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off) fails.Add($"{dir} after the fade: {Path(fv, g)} casts ({g.CastShadow})");
            fv.QueueFree();
            await Frame();
        }
        GD.Print($"face shadow twin: {looks} face looks, {twins} shadow-only twins ({faceTwins} of the face items' meshes), "
            + $"{fadeTaken} casts taken by a fade, {capLooks} cap looks with {capRebuilt} slots built again and {capTwins} twins, {(DateTime.UtcNow - started).TotalSeconds:F0} s");
        GD.Print($"face shadow twin: {missing.Count} faces with no model file in the data: {string.Join(",", missing)}");
        if (looks == 0) fails.Add("no face look");
        if (faceTwins == 0) fails.Add("no face item mesh had a shadow twin");
        if (capRebuilt == 0) fails.Add("no cap put on or taken off built a slot again");
    }

    /// <summary>Below the level: none of the twins taken before the casters were cleared is drawn (a twin set to cast nothing
    /// draws its caster material in colour), and no shown mesh casts.</summary>
    static void Holds(Node3D v, List<GeometryInstance3D> before, string at, List<string> fails)
    {
        foreach (var t in before)
            if (GodotObject.IsInstanceValid(t) && t.IsVisibleInTree())
                fails.Add($"{at}: {Path(v, t)} is drawn ({(t.CastShadow == GeometryInstance3D.ShadowCastingSetting.ShadowsOnly ? "casts below the level" : "in colour with its caster material")})");
        foreach (var g in Shown(v))
            if (g.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off) fails.Add($"{at}: {Path(v, g)} casts ({g.CastShadow})");
    }

    /// <summary>The shadow-only twins on the model, drawn or not: a part built again once the casters are cleared has its twin
    /// hidden already (FieldShadows.Recast).</summary>
    static List<GeometryInstance3D> Twins(Node3D v) =>
        v.FindChildren("*", "GeometryInstance3D", true, false).Cast<GeometryInstance3D>()
            .Where(g => !g.IsQueuedForDeletion() && g.CastShadow == GeometryInstance3D.ShadowCastingSetting.ShadowsOnly).ToList();

    static IEnumerable<GeometryInstance3D> Shown(Node3D v) =>
        v.FindChildren("*", "GeometryInstance3D", true, false).Cast<GeometryInstance3D>().Where(g => !g.IsQueuedForDeletion() && g.IsVisibleInTree());

    static string Path(Node3D v, Node n) => v.GetPathTo(n).ToString();

    async System.Threading.Tasks.Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
}
