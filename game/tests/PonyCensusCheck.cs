using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Net.Packets;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless census (res://tests/pony_census.tscn) of the pony tails under the hats (EquipApplier.HidePony,
/// CEquipment::FUN_1411ed270 @0x1411ed270, equipment.cpp:2534-2622) over the whole list: every hair with a pony part
/// (itemmodel 102) under every cap (itemmodel 113), on each body whose gender both items fit, each hair
/// with every place and size its file gives the tail. For each pair:
/// <list type="bullet">
/// <item>a hidden tail draws none of its meshes, a kept one is drawn (unless the cap's cutting names it);</item>
/// <item>every placed node of the cap is found in its collision tree, and no pair asks for a test the port leaves out;</item>
/// <item>with the cap off again every tail is drawn.</item>
/// </list>
/// Then the pairs known by eye: the captain hat and the safety helmet hide the big ponytail, the rabbit ears and the headphones
/// leave it. Prints the tails and the caps with their hidden and kept counts, and the longest single test.
/// <c>--part i/n</c> takes a share of the caps, <c>--list file</c> writes every pair with where the tail and the cap hang.
/// With <c>--shots &lt;dir&gt;</c> (on a display) it takes only those four caps' pictures, each without and with the test;
/// <c>--caps id,id</c> names other caps for it and <c>--hair id</c> another hair.
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when it holds, else 1.
/// </summary>
public partial class PonyCensusCheck : Node3D
{
    const int BigPonytail = 10200055;
    static readonly (string File, bool Hides)[] Known =
        { ("captainhat", true), ("safetyhelmet", true), ("rabbitear", false), ("studioheadphone", false) };

    public override async void _Ready()
    {
        var fails = new List<string>();
        try { await Run(fails); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"pony census: {(fails.Count == 0 ? "ok" : $"FAIL ({fails.Count})\n  " + string.Join("\n  ", fails.Take(40)))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static XDocument Models(PackSet packs, int prefix) =>
        packs.Exists("Xml", $"itemmodel/{prefix}.xml") ? PackXml.Parse(packs.Read("Xml", $"itemmodel/{prefix}.xml"))
            : Ms2.Formats.World.PerFileTable.ItemModels(packs, prefix);

    static IEnumerable<XElement> Assets(XElement model) => model?.Descendants("asset") ?? Enumerable.Empty<XElement>();
    static bool IsPony(XElement a) => (string)a.Attribute("pony") is { } p && p != "0";

    async System.Threading.Tasks.Task Run(List<string> fails)
    {
        var args = OS.GetCmdlineUserArgs();
        string Arg(string name) => Array.IndexOf(args, name) is var i && i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        string shots = Arg("--shots");
        int shotHair = Arg("--hair") is { } hid0 ? int.Parse(hid0) : BigPonytail;
        // --part i/n: every n-th cap from the i-th, so that runs side by side share the list
        int pi = Array.IndexOf(args, "--part");
        var part = pi >= 0 && pi + 1 < args.Length ? args[pi + 1].Split('/').Select(int.Parse).ToArray() : new[] { 0, 1 };
        int li = Array.IndexOf(args, "--list");
        using var list = li >= 0 && li + 1 < args.Length ? new System.IO.StreamWriter(args[li + 1]) : null;
        static string Where(Ms2.Formats.Model.Xform x) => FormattableString.Invariant($"{x.T.X:0.000},{x.T.Y:0.000},{x.T.Z:0.000}/{x.R[0]:0.000},{x.R[4]:0.000},{x.R[8]:0.000}/{x.S:0.000}");
        var started = DateTime.UtcNow;
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var files = new Ms2.Ui.Items.ItemFiles(packs);
        int GenderOf(int id)
        {
            var e = files.Item(id);
            var limit = e?.Element("environment")?.Element("limit") ?? e?.Descendants("limit").FirstOrDefault();
            return int.TryParse((string)limit?.Attribute("genderLimit"), out int g) ? g : 2;
        }
        List<int> Ids(int prefix, Func<XElement, bool> want) => (Models(packs, prefix)?.Descendants("ItemModel") ?? Enumerable.Empty<XElement>())
            .Where(want).Select(e => (int)e.Attribute("id")).Distinct().OrderBy(i => i).ToList();
        var hairs = Ids(102, m => Assets(m).Any(IsPony));
        var caps = Ids(113, _ => true);
        var known = Known.Select(k => (k.File, k.Hides, Cap: Ids(113, m => Assets(m).Any(a => ((string)a.Attribute("name") ?? "").Contains(k.File, StringComparison.OrdinalIgnoreCase)))
            .Where(c => GenderOf(c) != 0).Cast<int?>().FirstOrDefault())).ToList();
        GD.Print($"pony census: {hairs.Count} hairs with a tail, {caps.Count} caps; known caps {string.Join(", ", known.Select(k => $"{k.File} {k.Cap}"))}");
        foreach (var k in known.Where(k => k.Cap == null)) fails.Add($"no cap of the file {k.File}");
        if (shots != null)
        {
            hairs = new() { shotHair };
            caps = Arg("--caps") is { } ids ? ids.Split(',').Select(int.Parse).ToList() : known.Where(k => k.Cap != null).Select(k => k.Cap.Value).ToList();
            Stage(shots);
        }
        else
        {
            var always = known.Select(k => k.Cap).ToHashSet();      // every part holds the known pairs
            caps = caps.Where((c, i) => i % part[1] == part[0] || always.Contains(c)).ToList();
        }

        var tails = new SortedDictionary<string, (int Hidden, int Kept)>(StringComparer.Ordinal);
        var byCap = new SortedDictionary<int, (int Hidden, int Kept)>();
        var seen = new Dictionary<int, bool>();     // the known caps over the big ponytail
        var missing = new SortedSet<int>();
        int pairs = 0, cutTails = 0, styles = 0;
        // a hair without a saved style takes one of its own places and sizes for the tail by its uid (HairPlacement.Pick): a uid
        // for each of them, so that every place is tested and two runs test the same
        var hairModels = Models(packs, 102);
        List<(int Style, long Uid)> Styles(int hair)
        {
            var asset = Assets(hairModels.Descendants("ItemModel").First(m => (int)m.Attribute("id") == hair)).First(IsPony);
            int places = Math.Max(1, asset.Elements("custom").Count());
            int sizes = Math.Max(1, ((string)asset.Parent?.Element("scale")?.Attribute("value") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Length);
            var found = new List<(int, long)>();
            for (int i = 0; i < (shots != null ? 1 : Math.Max(places, sizes)); i++)
                for (long uid = 1001; ; uid++)
                    if (Ms2.Formats.Model.HairPlacement.Pick.ForItem(uid, hair) is var k && k.Custom % places == i % places && k.Scale % sizes == i % sizes) { found.Add((i, uid)); break; }
            return found;
        }
        var volumeCaps = new HashSet<int>();
        var bareTails = new SortedSet<string>(StringComparer.Ordinal);
        double worst = 0, total = 0;
        string worstAt = "";
        foreach (int gender in new[] { 0, 1 })
        {
            string dir = gender == 0 ? "male" : "female";
            var gHairs = hairs.Where(h => GenderOf(h) is var g && (g == 2 || g == gender)).ToList();
            var gCaps = caps.Where(c => GenderOf(c) is var g && (g == 2 || g == gender)).ToList();
            GD.Print($"pony census {dir}: {gHairs.Count} hairs x {gCaps.Count} caps");
            if (gHairs.Count == 0) continue;
            var md = builder.LoadModel($"{dir}/{(gender == 0 ? "m_body.nif" : "f_body.nif")}");
            var v = builder.Build(md, dir);
            AddChild(v);
            var (items, _) = Look.StarterLook.Build(packs, gender, 10, new Dictionary<string, int>(), 0);
            for (int i = 0; i < items.Count; i++) if (items[i].Uid == 0) items[i].Uid = 2001 + i;
            var start = items.Where(i => i.Slot is not (EquipSlot.CP or EquipSlot.HR)).ToList();
            var equip = new EquipApplier(packs, builder);
            equip.Apply(v, md, gender, start);
            foreach (int h in gHairs)
            foreach (var (style, uid) in Styles(h))
            {
                styles++;
                equip.Reapply(v, start);
                var worn = start.Append(new EquipItem { Id = h, Uid = uid, Slot = EquipSlot.HR }).ToList();
                equip.Reapply(v, worn);
                await Frame();
                if (equip.MissingIds.Contains(h)) { missing.Add(h); break; }
                var bare = equip.PonyOf(v);
                if (bare.Count == 0) { fails.Add($"{dir} hair {h} style {style}: no pony part"); continue; }
                if (bare.Any(p => p.Hidden || !p.Drawn)) fails.Add($"{dir} hair {h} style {style}: a tail is not drawn without a cap");
                foreach (int c in gCaps)
                {
                    equip.Reapply(v, worn.Append(new EquipItem { Id = c, Uid = 9001, Slot = EquipSlot.CP }));
                    if (shots != null || pairs % 8 == 0) await Frame();      // frees the parts taken off; the test itself needs no frame
                    if (equip.MissingIds.Contains(c)) { missing.Add(c); continue; }
                    pairs++;
                    var volumes = equip.CapCollisionOf(v);
                    if (volumes is { Missing: > 0 }) fails.Add($"{dir} cap {c}: {volumes.Value.Missing} placed nodes not in the collision tree");
                    if (volumes != null) volumeCaps.Add(c);
                    double ms = Math.Min(equip.PonyTestMs(v), equip.PonyTestMs(v));   // the lower of two: a pause of the process is not the test
                    total += ms;
                    if (ms > worst) { worst = ms; worstAt = $"hair {h} style {style} cap {c}"; }
                    var sum = byCap.GetValueOrDefault(c);
                    foreach (var p in equip.PonyOf(v))
                    {
                        var t = tails.GetValueOrDefault(p.Asset);
                        if (p.Hidden) { t.Hidden++; sum.Hidden++; } else { t.Kept++; sum.Kept++; }
                        tails[p.Asset] = t;
                        if (p.Bare) bareTails.Add(p.Asset);
                        list?.WriteLine($"{dir}\t{h}/{style}\t{c}\t{p.Asset}\t{(p.Hidden ? 1 : 0)}\t{Where(p.At)}\t{string.Join(" ", volumes?.Models.SelectMany(m => m.Attached).Select(a => Where(a.World)) ?? Array.Empty<string>())}");
                        if (p.Unported > 0) fails.Add($"{dir} hair {h} style {style} cap {c}: {p.Unported} pairs ask for a test that is left out");
                        if (p.Hidden && p.Drawn) fails.Add($"{dir} hair {h} style {style} cap {c}: {p.Asset} touches and is drawn");
                        if (p.Hidden && volumes == null) fails.Add($"{dir} hair {h} style {style} cap {c}: hidden by a cap without volumes");
                        if (!p.Hidden && !p.Drawn) cutTails++;
                        if (h == BigPonytail && style == 0 && known.Any(k => k.Cap == c)) seen[c] = seen.GetValueOrDefault(c) || p.Hidden;
                    }
                    byCap[c] = sum;
                    if (shots != null) await Shoot(shots, v, h, known.FirstOrDefault(k => k.Cap == c).File ?? $"{dir}-{c}-{(sum.Hidden > 0 ? "hidden" : "kept")}");
                }
                equip.Reapply(v, worn);
                await Frame();
                if (equip.PonyOf(v).Any(p => p.Hidden || !p.Drawn)) fails.Add($"{dir} hair {h} style {style}: a tail stays hidden with the cap off");
            }
            v.QueueFree();
            await Frame();
        }
        foreach (var k in known)
            if (shots != null && (shotHair != BigPonytail || k.Cap is not { } shot || !caps.Contains(shot))) continue;
            else if (k.Cap is { } c && (!seen.TryGetValue(c, out bool hid) || hid != k.Hides)) fails.Add($"{k.File} ({c}) over the big ponytail: {(seen.ContainsKey(c) ? hid ? "hidden" : "kept" : "not tested")}, want {(k.Hides ? "hidden" : "kept")}");
        foreach (var (name, t) in tails) GD.Print($"pony census tail\t{name}\t{t.Hidden}\t{t.Kept}");
        foreach (var (c, t) in byCap.Where(b => b.Value.Hidden > 0)) GD.Print($"pony census cap\t{c}\t{t.Hidden}\t{t.Kept}");
        GD.Print($"pony census: {styles} hair styles, {pairs} pairs, tails hidden {tails.Values.Sum(t => t.Hidden)}, kept {tails.Values.Sum(t => t.Kept)} ({cutTails} of them cut by the cap); "
            + $"caps with volumes {volumeCaps.Count}, hiding any tail {byCap.Count(b => b.Value.Hidden > 0)}, hiding every tail {byCap.Count(b => b.Value.Hidden > 0 && b.Value.Kept == 0)}, of {byCap.Count}; "
            + $"one test {total / Math.Max(1, pairs):0.000} ms, longest {worst:0.00} ms ({worstAt}); {(DateTime.UtcNow - started).TotalSeconds:0} s");
        GD.Print($"pony census: {bareTails.Count} tails without collision data in their file: {string.Join(",", bareTails)}");
        GD.Print($"pony census: {missing.Count} items with no model file in the data: {string.Join(",", missing)}");
        if (pairs == 0) fails.Add("no hair x cap pair");
    }

    Camera3D cam;

    void Stage(string dir)
    {
        System.IO.Directory.CreateDirectory(dir);
        AddChild(cam = new Camera3D { Fov = 30, Far = 5000 });
        AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-40, 150, 0) });
        AddChild(new WorldEnvironment { Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.55f, 0.6f, 0.65f), AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = Colors.White, AmbientLightEnergy = 0.7f } });
    }

    /// <summary>One cap from the side and behind: first with every tail shown, as without the test, then as the test left them.</summary>
    async System.Threading.Tasks.Task Shoot(string dir, Node3D body, int hair, string name)
    {
        var box = CapPlaceCheck.Bounds(body.GetNode<Skeleton3D>("Model/" + ModelBuilder.SkeletonName),
            body.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>().Where(m => !m.IsQueuedForDeletion() && m.Visible).ToList());
        var head = body.GlobalPosition + new Vector3(0, box is { } b ? b.Size[(int)b.GetLongestAxisIndex()] * 0.75f : 110, 0);
        var hidden = body.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>()
            .Where(m => !m.IsQueuedForDeletion() && !m.Visible && CapPlaceCheck.Under(m, body, $"eq{hair}_")).ToList();
        foreach (var (side, from) in new[] { ("side", new Vector3(1, 0.1f, 0)), ("back", new Vector3(0.7f, 0.2f, -0.7f)) })
        {
            cam.GlobalPosition = head + from.Normalized() * 330;
            cam.LookAt(head, Vector3.Up);
            foreach (bool test in new[] { false, true })
            {
                foreach (var m in hidden) m.Visible = !test;
                for (int i = 0; i < 6; i++) await Frame();
                GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(dir, $"{name}-{side}-{(test ? "after" : "before")}.png"));
            }
        }
    }

    async System.Threading.Tasks.Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
}
