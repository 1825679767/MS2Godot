using System.Text;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The looping controllers the scene time drives, per model archive: every active LOOP time controller (Flags ACTIVE 0x8,
/// cycle LOOP, not MANAGERCONTROLLED 0x20) with a span. Those whose phase does not come back to where it was after
/// 3600 s (frequency * 3600 not a whole number of spans) stepped when the scene time wrapped at the old one-hour rollover;
/// the client's game clock never wraps (SceneClock).
/// </summary>
[DataFixture]
public class SceneClockCensusTests
{
    static readonly string[] Archives = { "Resource/Model/Map", "Resource/Model/Effect", "Resource/Model/Character", "Resource/Model/Item", "Resource/Model/Npc" };

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void EveryLoopingControllerIsCountedAgainstTheHour(string env)
    {
        var dir = DataSets.DirOf(env);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) Assert.Ignore($"{env} not set");
        using var packs = new PackSet(dir);
        var spec = new NifSpec(NifEnv.NifXml());
        var marker = Encoding.ASCII.GetBytes("Controller");
        var report = new StringBuilder();
        int all = 0;
        foreach (var archive in Archives)
        {
            int nifs = 0, withLoops = 0, loops = 0, seams = 0, failed = 0;
            var seamNifs = new HashSet<string>(StringComparer.Ordinal);
            var types = new SortedDictionary<string, (int loops, int seams)>(StringComparer.Ordinal);
            foreach (var entry in packs.List(archive).Where(e => e.EndsWith(".nif", StringComparison.Ordinal)))
            {
                nifs++;
                var bytes = packs.Read(archive, entry);
                if (bytes.AsSpan().IndexOf(marker) < 0) continue;
                NifFile nif;
                try { nif = NifFile.Load(spec, bytes); } catch (Exception) { failed++; continue; }
                int n = 0;
                foreach (var b in nif.Blocks)
                {
                    if (!b.Has("Frequency") || !b.Has("Start Time") || !b.Has("Stop Time")) continue;
                    long flags = b.IntOr("Flags", 0);
                    if ((flags & 8) == 0 || (flags & 0x20) != 0 || ((flags >> 1) & 3) != 0) continue;
                    double span = b.Float("Stop Time") - b.Float("Start Time");
                    if (!(span > 0)) continue;
                    n++;
                    double turns = b.Float("Frequency") * 3600.0 / span;
                    double off = turns - Math.Round(turns);
                    bool seam = Math.Abs(off) > 1e-4;
                    var t = types.GetValueOrDefault(b.Type);
                    types[b.Type] = (t.loops + 1, t.seams + (seam ? 1 : 0));
                    if (!seam) continue;
                    seams++;
                    seamNifs.Add(entry);
                }
                if (n == 0) continue;
                withLoops++; loops += n;
            }
            all += loops;
            report.AppendLine($"{env} {archive}: {nifs} nifs ({failed} not read), {withLoops} with looping controllers, {loops} controllers, {seams} stepped at the hour in {seamNifs.Count} nifs");
            foreach (var (type, c) in types) report.AppendLine($"  {type}: {c.loops} loops, {c.seams} stepped");
        }
        TestContext.Out.Write(report.ToString());
        Assert.That(all, Is.GreaterThan(0));
    }
}
