using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/instance_budget.tscn) of how many blocks of Godot's global shader-parameter buffer a field
/// holds (InstanceUniformCensus): every geometry instance whose materials declare an instance uniform takes one, the buffer
/// has room for InstanceUniformCensus.BufferBlocks, and past that Godot prints "Too many instances using shader instance
/// variables" and drops the instance's values (a baked npc then draws without its own animation values). The headless
/// renderer lists the parameters but allocates nothing, so the count is the parameter lists, as the census counts them in game.
/// Each field is built as a live field is: the world (FieldBuilder.BuildSteps, its animated props handed to the contents), the
/// contents (FieldContents.Start, live: the props and the placed actors, no stand-in npcs), and the npcs the server can have up
/// at once, through NpcLayer with the setting's npc animation (baked by default, the bake made before the npc is added):
/// <list type="bullet">
/// <item>each npc spawn point the server spawns (as its field manager does): its npc list, each entry its count (1 when the
/// count is missing or the npc id itself); a point with no NpcCount or no known npc is dropped; a plain point counts when
/// it spawns at field creation (IsSpawnOnFieldCreate) or on its regen timer (RegenCheckTime), all its list; an event point
/// counts as if its trigger had fired, capped by its NpcCount, where the cap leaves a choice the npcs with the most blocks;</item>
/// <item>each region spawn: its population of the candidate with the most blocks.</item>
/// </list>
/// Every npc counts as shown: a hidden instance holds its block too (see InstanceUniformCensus: Godot keeps it until the
/// instance is freed), an npc is added shown and a field's sight band hides the npcs far from the own pc only after, and the
/// band is a trigger's to set and to clear: 82000000's turns it off for its winner camera
/// (trigger 82000000_survival/01_survival.xml, SightRange enable 0), and then every npc up is shown.
/// Each npc model is added once, counted and multiplied. The check fails when a field passes MS2_IUBUDGET_SHARE (default 0.75) of
/// the buffer, or when a shadow-only draw of the field (the shadow cells, the props' shadow twins: their caster form holds
/// none) holds a block, which the share alone would not catch at this buffer size (the old cells put 82000000 at 62%). Fields: MS2_IUBUDGET_FIELDS (comma separated field ids or xblocks) or 82000000, Tria, Kerning City, the two fields
/// with the most npc points (02000378_bf, 02020061_bf), Black Bean's field (02000551_bf) and Blue Rook's dungeon (02200001_dg).
/// An entry "npcs:&lt;npc id&gt;x&lt;count&gt;" is a built case: no field, that many of the npc (the check fails on
/// 23000101x1600: 8 blocks each, 78% of 16384). A field the data set lacks is printed and skipped (a run that measures no
/// field fails). Not counted, so the rest of the buffer is theirs: the players (a pc holds none until it is faded once, by an
/// invincibility blink or an alpha buff through NodeFade, and then its body, equips and face hold about 21 blocks until it
/// leaves: Tria's capacity of 200 is about 4200, 100 players on 82000000 about 2100, which with its 7379 at shadow level 4 is
/// 58% of 16384), their pets and mounts, the skill and hit effects of a fight, and the UI's 3D views (a portrait copy of a
/// pc, about 21 more). Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when every field is within the share,
/// else 1.
/// </summary>
public partial class InstanceBudgetCheck : Node3D
{
    static readonly string[] DefaultFields = { "82000000", "2000001", "2000100", "2000378", "2020061", "2000551", "2200001" };
    const string BuiltCase = "npcs:";

    readonly List<string> fails = new();
    PackSet packs;
    ModelBuilder builder;
    NpcTable table;
    RegionSpawnTable regions;
    List<string> fields;
    double share = 0.75;
    int index, wait, nextObject = 1, measured;
    // the field in the tree, waiting a frame for its instances' materials
    Node3D world, npcParent;
    FieldContents contents;
    NpcLayer layer;
    Dictionary<int, int> wanted;        // npc id -> how many the server can have up at once
    List<(int NpcId, int Population)> regionMobs;
    readonly Dictionary<int, int> blocksOf = new();   // npc id -> blocks of one npc
    readonly Dictionary<int, int> added = new();      // object id -> npc id, the npcs of this field's layer

    public override void _Ready()
    {
        packs = PackSet.Shared(Settings.DataDir);
        builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        table = FieldContents.Npcs(packs);
        regions = FieldContents.Regions(packs);
        NpcBakes.Blocking = true;
        // the highest shadow level (the field objects' shadow twins hold blocks of their own) unless MS2_IUBUDGET_SHADOW says
        GameOptions.Current.GraphicOption.ShadowLevel = int.TryParse(System.Environment.GetEnvironmentVariable("MS2_IUBUDGET_SHADOW"), out int sl) ? sl : 4;
        var env = System.Environment.GetEnvironmentVariable("MS2_IUBUDGET_FIELDS");
        fields = (string.IsNullOrEmpty(env) ? DefaultFields : env.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToList();
        if (double.TryParse(System.Environment.GetEnvironmentVariable("MS2_IUBUDGET_SHARE"), NumberStyles.Float, CultureInfo.InvariantCulture, out double s)) share = s;
        GD.Print($"instance budget: buffer blocks {InstanceUniformCensus.BufferBlocks}, share {share:0.##}, npc animation {(Settings.BakedNpcAnimation ? "baked" : "skeleton")}, shadow level {GameOptions.Current.GraphicOption.ShadowLevel}");
    }

    public override void _Process(double delta)
    {
        if (index == fields.Count) { Finish(); return; }
        string name = fields[index];
        try
        {
            if (world == null) { Build(name); wait = 2; return; }
            if (--wait > 0) return;
            Measure(name);
        }
        catch (System.IO.FileNotFoundException e) when (world != null && contents == null && !name.StartsWith(BuiltCase, StringComparison.Ordinal))
        {
            // a field one data set lacks (Blue Rook's dungeon is not in every set)
            GD.Print($"instance budget {name}: not in this data set ({e.Message})");
        }
        catch (Exception e) { fails.Add($"{name}: {e.InnerException ?? e}"); }
        Unload();
        index++;
    }

    void Build(string name)
    {
        world = new Node3D { Name = "World" };
        AddChild(world);
        npcParent = new Node3D { Name = "Npcs" };
        AddChild(npcParent);
        layer = new NpcLayer(packs, builder, table, npcParent);
        wanted = new Dictionary<int, int>();
        regionMobs = new List<(int, int)>();
        if (name.StartsWith(BuiltCase, StringComparison.Ordinal))
        {
            var parts = name[BuiltCase.Length..].Split('x');
            wanted[int.Parse(parts[0], CultureInfo.InvariantCulture)] = int.Parse(parts[1], CultureInfo.InvariantCulture);
        }
        else
        {
            var fd = int.TryParse(name, out int id) ? FieldData.FindById(packs, id) : FieldData.FindByXBlock(packs, name);
            string xblock = fd?.XBlock ?? name;
            var map = FieldMap.Load(packs, new FlatLibrary(packs), xblock);
            var assets = AssetIndex.For(packs);
            // as Field's load: the shadow options, the lights each draw takes, the build, its effects and particles
            FieldShadows.Begin(packs, fd?.ShadowOptionHighLevel ?? 0);
            var fb = new FieldBuilder(packs, assets, builder) { InstancingGrid = fd?.InstancingGrid ?? 0, CastsShadows = FieldShadows.MapObjects, ShadowLevel = FieldShadows.Level };
            contents = new FieldContents(packs, builder, assets);
            fb.DrawsInstance = contents.Props.TakesModel;
            fb.Lights = FieldLightSet.Read(map.Entities);
            foreach (var _ in fb.BuildSteps(map)) { }
            world.AddChild(fb.World);
            world.AddChild(FieldEffects.Build(packs, builder, fb.EffectEntities, new Dictionary<FieldEntity, Node3D>()));
            var particleCopies = new Dictionary<FieldEntity, (FieldInstancedParticles batch, int copy)>();
            world.AddChild(FieldEffects.BuildInstancedParticles(builder, fb.InstancedParticleBatches(), particleCopies));
            world.AddChild(FieldEffects.BuildParticles(builder, fb.ParticleEntities, fb.StaticParticleModelsNotIn(particleCopies)));
            // as Field's load: the animated props the static build left to the contents
            contents.Props.Entities.AddRange(fb.DrawnElsewhere);
            contents.Props.NotReceiving.UnionWith(fb.NotReceivingElsewhere);
            foreach (var (e, off) in fb.LightOffElsewhere) contents.Props.LightOff[e] = off;
            world.AddChild(contents);
            contents.Start(map, xblock, null, false);
            Spawns(map, fd?.Id ?? 0);
        }
        foreach (int npcId in wanted.Keys.Concat(regionMobs.SelectMany(r => Candidates(r.NpcId))).Distinct())
            if (!blocksOf.ContainsKey(npcId))
            {
                added[nextObject] = npcId;
                layer.Add(new Ms2.Net.Replay.NpcAddedEvent(0, new FieldAddNpc { ObjectId = nextObject++, NpcId = npcId }));
            }
    }

    // a region row is kept as (its first spawn point's id, population); its candidates are looked up again by that id
    readonly Dictionary<int, List<int>> regionCandidates = new();
    IEnumerable<int> Candidates(int key) => regionCandidates.TryGetValue(key, out var c) ? c : Enumerable.Empty<int>();

    /// <summary>The npcs the server can have up at once on the field (see the class summary).</summary>
    void Spawns(FieldMap map, int fieldId)
    {
        foreach (var e in map.Entities)
        {
            if (e.HasMixin("SpawnPointNPC") || e.HasMixin(FieldSpawnPoints.Model))
            {
                bool eventPoint = e.HasMixin(FieldSpawnPoints.Model) && !string.Equals(e.Flat?.Name, "SpawnPointNPC", StringComparison.OrdinalIgnoreCase);
                int npcCount = int.TryParse(e.Get("NpcCount"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int nc) ? nc : 0;
                var list = new List<(int Id, int Count)>();
                if (e.Raw.Sets.TryGetValue("NpcList", out var sets))
                    foreach (var (key, value) in sets)
                    {
                        if (!int.TryParse(key, out int npcId) || npcId <= 0 || table.Find(npcId)?.Kfm == null) continue;
                        int count = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int c) && c != npcId ? c : 1;
                        if (count > 0) list.Add((npcId, count));
                    }
                // a point without its own list takes its flat model's (the model named after the npc, its one entry the npc id
                // with itself as the count: 1)
                if (list.Count == 0 && !e.Raw.Sets.ContainsKey("NpcList") && int.TryParse(e.ModelName.TrimEnd('_'), out int modelNpc) && table.Find(modelNpc)?.Kfm != null)
                    list.Add((modelNpc, 1));
                if (list.Count == 0 || npcCount <= 0) continue;
                // a plain point spawns its whole list when the field is made (SpawnOnFieldCreate) or on its regen timer
                // (RegenCheckTime); one with neither is never spawned (only an event point is a trigger's to spawn). An event
                // point spawns at most its NpcCount, from the list's pool.
                if (!eventPoint && !e.Bool("IsSpawnOnFieldCreate", true) && !(int.TryParse(e.Get("RegenCheckTime"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int regen) && regen > 0)) continue;
                int total = list.Sum(x => x.Count);
                pointCaps.Add((list, eventPoint ? Math.Min(npcCount, total) : total));
                foreach (var (npcId, _) in list) wanted.TryAdd(npcId, 0);
            }
            else if (fieldId != 0 && e.HasMixin("MS2RegionSpawnBase") && int.TryParse(e.Get("SpawnPointID"), out int spawnId)
                && regions.Find(fieldId, spawnId) is { Population: > 0 } region)
            {
                var cands = regions.Candidates(region).Select(c => c.NpcId).Where(x => table.Find(x)?.Kfm != null).ToList();
                if (cands.Count == 0) continue;
                regionCandidates[spawnId] = cands;
                regionMobs.Add((spawnId, region.Population));
            }
        }
    }
    readonly List<(List<(int Id, int Count)> List, int Cap)> pointCaps = new();

    void Measure(string name)
    {
        foreach (var (id, npcId) in added)
            if (layer.RootOf(id) is { } root) blocksOf[npcId] = InstanceUniformCensus.Count(root).Blocks;
        var fieldTally = world.GetChildCount() > 0 ? InstanceUniformCensus.Count(world) : new InstanceUniformCensus.Tally();
        int Blocks(int npcId) => blocksOf.TryGetValue(npcId, out int b) ? b : 0;
        long npcBlocks = 0;
        int npcs = 0;
        if (name.StartsWith(BuiltCase, StringComparison.Ordinal))
            foreach (var (npcId, count) in wanted) { npcBlocks += (long)Blocks(npcId) * count; npcs += count; }
        foreach (var (list, cap) in pointCaps)
        {
            int left = cap;
            foreach (var (npcId, count) in list.OrderByDescending(x => Blocks(x.Id)))
            {
                int n = Math.Min(left, count);
                npcBlocks += (long)Blocks(npcId) * n; npcs += n; left -= n;
                if (left == 0) break;
            }
        }
        long mobBlocks = 0;
        int mobs = 0;
        foreach (var (key, population) in regionMobs)
        {
            mobBlocks += (long)Candidates(key).Max(Blocks) * population;
            mobs += population;
        }
        long total = fieldTally.Blocks + npcBlocks + mobBlocks;
        int limit = (int)(InstanceUniformCensus.BufferBlocks * share);
        var shaders = string.Join(", ", fieldTally.ByShader.OrderByDescending(x => x.Value).Take(6).Select(x => $"{x.Key} {x.Value}"));
        GD.Print($"instance budget {name}: {total} blocks of {InstanceUniformCensus.BufferBlocks} ({100.0 * total / InstanceUniformCensus.BufferBlocks:0.#}%): "
            + $"world, props and actors {fieldTally.Blocks} ({shaders}; shadow-only {fieldTally.ShadowOnly}); {npcs} spawn point npcs {npcBlocks}; {mobs} region mobs {mobBlocks}; {blocksOf.Count} npc models counted");
        measured++;
        // the field's shadow-only draws (FieldBuilder.AddShadowCells, the props' shadow twins) take the caster form, which holds no
        // block: one that holds a block is the old shape back, which the share alone would let through at this buffer size
        if (fieldTally.ShadowOnly > 0) fails.Add($"{name}: {fieldTally.ShadowOnly} shadow-only draws of the field hold a block (the caster form holds none)");
        if (total > limit) fails.Add($"{name}: {total} blocks, over {share:0.##} of {InstanceUniformCensus.BufferBlocks} ({limit})");
    }

    void Unload()
    {
        world?.QueueFree();
        npcParent?.QueueFree();
        world = npcParent = null;
        contents = null;
        layer = null;
        pointCaps.Clear();
        added.Clear();
        regionCandidates.Clear();
    }

    void Finish()
    {
        SetProcess(false);
        if (measured == 0) fails.Add("no field measured: none of them is in this data set");
        GD.Print($"instance budget: {measured} of {fields.Count} measured, {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
