using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/lamp_head_cache.tscn) of the per-install lamp heads (<see cref="LampHeads"/>) on 02000001_tw_tria,
/// on a cache folder of its own that starts empty.
/// <list type="bullet">
/// <item>With no file a field with the day and night cycle reads its lamp models live: the 4 lamp models, none stored.</item>
/// <item>The setup's pass reads every lamp model of the map archive and writes the file; a second pass finds it current and
/// reads none.</item>
/// <item>The file read back holds each of the field's 4 lamp models with the head, light size and sight the live read gives,
/// bit for bit.</item>
/// <item>A field built after the pass reads no lamp model and takes the 4 from the file; its lamps (head, size, sight, turned
/// by each placement) are the live field's, bit for bit.</item>
/// <item>02020001, which places 7 auroras and 3 galaxy ribbons, takes none of them as a lamp (<see cref="NightLamps.IsCandidate"/>:
/// the effect runtime plays them), on the raster as under the path tracer.</item>
/// </list>
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when all hold, else 1.
/// </summary>
public partial class LampHeadCacheCheck : Node
{
    const string XBlock = "02000001_tw_tria";
    const int TriaLampModels = 4;
    const string AuroraXBlock = "02020001_bf";
    const int AuroraEffects = 10;
    readonly List<string> fails = new();

    public override void _Ready()
    {
        string dir = Path.Combine(OS.GetUserDataDir(), "checks", $"lamp-heads-{System.Environment.ProcessId}");
        PackSet packs = null;
        try
        {
            Directory.CreateDirectory(dir);
            LampHeads.StoreDir = dir;
            packs = PackSet.Shared(Settings.DataDir);
            LampHeads.Forget(packs);
            var spec = ModelBuilder.SharedSpec(Settings.NifXml);
            var map = FieldMap.Load(packs, new FlatLibrary(packs), XBlock);
            var assets = AssetIndex.For(packs);
            var keys = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var e in map.Entities)
                if (Ms2.Ui.FieldCollision.NifLlid(e) is { } llid && assets.Resolve(llid) is var (a, en) && NightGlow.LampModel(a, en))
                    keys.Add((a + "/" + en).ToLowerInvariant());
            if (keys.Count != TriaLampModels) fails.Add($"{XBlock}: {keys.Count} lamp models, expected {TriaLampModels}");

            // the live field: no file
            var live = Lamps(packs, spec, map, out int liveReads, out int liveStored, out double liveMs);
            if (liveReads != keys.Count || liveStored != 0) fails.Add($"live field: {liveReads} read, {liveStored} stored; expected {keys.Count} read, 0 stored");

            // the setup's pass, every lamp model of the archive
            int threads = Math.Max(1, System.Environment.ProcessorCount - 1);
            var built = LampHeads.BuildAll(packs, spec, threads, null);
            GD.Print($"LampHeadCacheCheck: setup pass {built.Read} lamp models ({built.Failed} failed, {built.Held} held), {built.Bytes / 1024.0:F1} KB in {built.Seconds:F2} s on {built.Threads} threads");
            if (built.Current || built.Read == 0 || built.Held < keys.Count) fails.Add($"setup pass: {built}");
            var again = LampHeads.BuildAll(packs, spec, threads, null);
            if (!again.Current || again.Read != 0 || again.Held != built.Held) fails.Add($"second pass: {again}, expected current with {built.Held} held");
            GD.Print($"LampHeadCacheCheck: second pass current, checked in {again.Seconds * 1000:F1} ms");

            // the file read back against the live read, model by model
            LampHeads.Forget(packs);
            foreach (var k in keys)
            {
                string entry = k[(NightGlow.Archive.Length + 1)..];
                var stored = LampHeads.Find(packs, spec, k);
                var read = FieldBuilder.ReadLampModel(spec, packs, NightGlow.Archive, entry);
                if (stored is not { } s || read is not { } r) { fails.Add($"{k}: stored {stored != null}, read {read != null}"); continue; }
                if (!Same(s.At, r.Head) || BitConverter.SingleToInt32Bits(s.Size) != BitConverter.SingleToInt32Bits(r.Size) || !Same(s.Sight, r.Sight))
                    fails.Add($"{k}: stored {s.At} {s.Size} [{Show(s.Sight)}] != live {r.Head} {r.Size} [{Show(r.Sight)}]");
                else GD.Print($"LampHeadCacheCheck: {k}: head {s.At}, size {s.Size}, sight [{Show(s.Sight)}] same as live");
            }

            // the field after the pass
            var cached = Lamps(packs, spec, map, out int cachedReads, out int cachedStored, out double cachedMs);
            if (cachedReads != 0 || cachedStored != keys.Count) fails.Add($"cached field: {cachedReads} read, {cachedStored} stored; expected 0 read, {keys.Count} stored");
            if (cached.Count != live.Count) fails.Add($"cached field: {cached.Count} lamps, live {live.Count}");
            int lampsSame = 0;
            for (int i = 0; i < Math.Min(cached.Count, live.Count); i++)
            {
                var (x, y) = (live[i], cached[i]);
                if (x.Head != y.Head || BitConverter.SingleToInt32Bits(x.Size) != BitConverter.SingleToInt32Bits(y.Size) || !Same(x.Sight, y.Sight))
                    fails.Add($"lamp {i}: live {x.Head} {x.Size} [{Show(x.Sight)}], cached {y.Head} {y.Size} [{Show(y.Sight)}]");
                else lampsSame++;
            }
            GD.Print($"LampHeadCacheCheck: {lampsSame} of {live.Count} field lamps the same; lamp heads read {liveReads} in {liveMs:0.0} ms live, {cachedReads} in {cachedMs:0.0} ms after the pass ({cachedStored} stored)");

            // the models the effect runtime plays are no lamps
            var aurora = FieldMap.Load(packs, new FlatLibrary(packs), AuroraXBlock);
            Lamps(packs, spec, aurora, out _, out _, out _, out int effects);
            GD.Print($"LampHeadCacheCheck: {AuroraXBlock}: {effects} effect models left out of the lamps");
            if (effects != AuroraEffects) fails.Add($"{AuroraXBlock}: {effects} effect models left out of the lamps, expected {AuroraEffects}");
        }
        catch (Exception e) { fails.Add(e.ToString()); }
        finally
        {
            if (packs != null) LampHeads.Forget(packs);
            LampHeads.StoreDir = null;
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (IOException) { }
        }
        foreach (var f in fails) GD.PrintErr("LampHeadCacheCheck FAIL: " + f);
        GD.Print(fails.Count == 0 ? "LampHeadCacheCheck: OK" : $"LampHeadCacheCheck: {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    // the raster's lamps of a fresh field with the day and night cycle (its own model entries: each reads or takes its heads)
    static List<NightLamps.Lamp> Lamps(PackSet packs, Ms2.Formats.Nif.NifSpec spec, FieldMap map, out int reads, out int stored, out double ms) =>
        Lamps(packs, spec, map, out reads, out stored, out ms, out _);

    static List<NightLamps.Lamp> Lamps(PackSet packs, Ms2.Formats.Nif.NifSpec spec, FieldMap map, out int reads, out int stored, out double ms, out int effects)
    {
        var builder = new ModelBuilder(spec, packs) { DayNight = true, TextureArchives = [.. FieldBuilder.FieldTextureArchives] };   // as BuildSteps sets them
        var fb = new FieldBuilder(packs, AssetIndex.For(packs), builder) { DayNight = true, Lights = FieldLightSet.Read(map.Entities) };
        foreach (var _ in fb.AddNightLamps(map.Entities, false)) { }
        reads = fb.NightLampHeadReads;
        stored = fb.NightLampHeadsStored;
        ms = fb.NightLampHeadMs;
        effects = fb.NightLampEffects;
        return fb.Lamps;
    }

    static bool Same(Vector3 a, Vector3 b) =>
        BitConverter.SingleToInt32Bits(a.X) == BitConverter.SingleToInt32Bits(b.X) && BitConverter.SingleToInt32Bits(a.Y) == BitConverter.SingleToInt32Bits(b.Y)
        && BitConverter.SingleToInt32Bits(a.Z) == BitConverter.SingleToInt32Bits(b.Z);

    static bool Same(float[] a, float[] b)
    {
        if (a == null || b == null) return a == b;
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (BitConverter.SingleToInt32Bits(a[i]) != BitConverter.SingleToInt32Bits(b[i])) return false;
        return true;
    }

    static string Show(float[] s) => s == null ? "none" : string.Join(" ", s.Select(f => f.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)));
}
