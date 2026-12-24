using System.Globalization;
using System.Text;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The controllers a nif played as an effect runs (<see cref="TimeCtl.Runs"/>; CNifEffect::vfunc_4 @0x14154acf0,
/// nifeffectparam.cpp:865-885, starts each one it walks over whatever its ACTIVE flag): over every effect nif, the scene loaded
/// as an effect is the scene of the same file with every ACTIVE flag set, and the scene loaded as it is runs only the active ones.
/// </summary>
[DataFixture]
public class EffectStartSweepTests
{
    const string Archive = "Resource/Model/Effect";
    const long Active = 8;

    [Test]
    public void TheRule()
    {
        static NifStruct Ctl(long flags) => new() { ["Next Controller"] = -1L, ["Flags"] = flags };
        Assert.That(TimeCtl.Runs(Ctl(8), false) && TimeCtl.Runs(Ctl(8), true), Is.True, "active");
        Assert.That(TimeCtl.Runs(Ctl(4), false), Is.False, "inactive, attached as it is");
        Assert.That(TimeCtl.Runs(Ctl(4), true), Is.True, "inactive, played as an effect");
        Assert.That(TimeCtl.Runs(Ctl(0x28), true) || TimeCtl.Runs(Ctl(0x28), false), Is.False, "manager controlled");
        Assert.That(TimeCtl.StartedOnly(Ctl(4)), Is.True);
        Assert.That(TimeCtl.StartedOnly(Ctl(8)) || TimeCtl.StartedOnly(Ctl(0x20)), Is.False);
    }

    /// <summary>ComputeScaledTime (NiTimeController.cpp:192-220): a REVERSE controller begins at its start key, whatever that is, and
    /// turns back at its stop key; a LOOP one is as far in its span as the time from the start key says.</summary>
    [Test]
    public void AReverseControllerBeginsAtItsStart()
    {
        var c = new TimeCtl { Cycle = 1, Start = 0.5, Stop = 1.833 };
        Assert.That(c.Local(0), Is.EqualTo(0.5).Within(1e-9));
        Assert.That(c.Local(1), Is.EqualTo(1.5).Within(1e-9));
        Assert.That(c.Local(1.333), Is.EqualTo(1.833).Within(1e-9));
        Assert.That(c.Local(2.666), Is.EqualTo(0.5).Within(1e-9), "back at the start after both legs");
        Assert.That(new TimeCtl { Cycle = 0, Start = 0.5, Stop = 2.5 }.Local(0), Is.EqualTo(2).Within(1e-9));
    }

    [GameData]
    [DataCase("MS2_DATA", 1264, 54)]
    [DataCase("MS2_GMS2_DATA", 1544, 67)]
    public void AnEffectStartsEveryController(string env, int inactive, int nifs)
    {
        var (packs, spec) = NifEnv.Open();
        using var _ = packs;
        var entries = packs.List(Archive).Where(e => e.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)).OrderBy(e => e, StringComparer.Ordinal).ToList();
        var rows = entries.AsParallel().AsOrdered().WithDegreeOfParallelism(4).Select(entry =>
        {
            NifFile nif; EffectScene effect, plain;
            try { nif = NifFile.Load(spec, packs.Read(Archive, entry)); effect = EffectScene.Load(nif); plain = EffectScene.Load(nif, started: false); }
            catch (Exception) { return null; }
            var ctls = nif.Blocks.Where(b => b.ContainsKey("Next Controller")).ToList();
            var still = ctls.Where(TimeCtl.StartedOnly).ToList();
            string asEffect = Digest(effect), asIs = Digest(plain), allOn = null;
            if (still.Count > 0)
            {
                foreach (var c in still) c["Flags"] = c.IntOr("Flags", 0) | Active;
                allOn = Digest(EffectScene.Load(nif, started: false));
            }
            return new { entry, Still = still.Select(c => c.Type).ToList(), Count = ctls.Count,
                Managed = ctls.Where(c => (c.IntOr("Flags", 0) & TimeCtl.ManagerControlled) != 0).Select(c => c.Type).ToList(),
                Off = Off(effect), asEffect, asIs, allOn };
        }).ToList();
        var read = rows.Where(r => r != null).ToList();
        TestContext.Out.WriteLine($"{env}: {read.Count} of {rows.Count} effect nifs read, {read.Sum(r => r.Count)} controllers, {read.Sum(r => r.Still.Count)} inactive ones an effect starts in {read.Count(r => r.Still.Count > 0)} nifs");
        foreach (var g in read.SelectMany(r => r.Still).GroupBy(t => t).OrderBy(g => g.Key, StringComparer.Ordinal)) TestContext.Out.WriteLine($"{env}: inactive {g.Key}: {g.Count()}");
        foreach (var g in read.SelectMany(r => r.Managed).GroupBy(t => t).OrderBy(g => g.Key, StringComparer.Ordinal)) TestContext.Out.WriteLine($"{env}: manager controlled {g.Key}: {g.Count()}");
        int differ = 0;
        foreach (var r in read)
        {
            if (r.Still.Count == 0) { Assert.That(r.asEffect, Is.EqualTo(r.asIs), $"{r.entry}: every controller is active, but the two loads differ"); continue; }
            Assert.That(r.asEffect, Is.EqualTo(r.allOn), $"{r.entry}: the effect is not the file with every controller active");
            if (r.asEffect != r.asIs) differ++;
            TestContext.Out.WriteLine($"{env}: {r.entry}: {string.Join(", ", r.Still.GroupBy(t => t).Select(g => $"{g.Count()} {g.Key}"))}{(r.asEffect != r.asIs ? "" : " (reads the same)")}");
        }
        TestContext.Out.WriteLine($"{env}: {differ} nifs play differently as an effect");
        Assert.That(read.Count, Is.EqualTo(rows.Count), "every effect nif is read");
        Assert.That((read.Sum(r => r.Still.Count), differ), Is.EqualTo((inactive, nifs)), "inactive controllers an effect starts, and the nifs they are in");
        Assert.That(read.Sum(r => r.Off), Is.Zero, "controllers an effect holds without running them");
    }

    /// <summary>A map object, npc or item model with particles is attached as it is, so its inactive controllers stay still
    /// (NiPSEmitParticlesCtlr::Update returns on DontDoUpdate, NiPSEmitParticlesCtlr.cpp:86): the models that have one.</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void AnAttachedNifKeepsItsInactiveControllersStill(string env)
    {
        var (packs, spec) = NifEnv.Open();
        using var _ = packs;
        int read = 0;
        foreach (var archive in new[] { "Resource/Model/Map", "Resource/Model/Npc", "Resource/Model/Item" })
        {
            var rows = packs.List(archive).Where(e => e.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)).OrderBy(e => e, StringComparer.Ordinal).ToList()
                .AsParallel().AsOrdered().WithDegreeOfParallelism(4).Select(entry =>
                {
                    var raw = packs.Read(archive, entry);
                    if (raw.AsSpan().IndexOf("NiPSParticleSystem"u8) < 0 && raw.AsSpan().IndexOf("NiPSMeshParticleSystem"u8) < 0) return (entry, Read: false, Still: null, Bad: 0);
                    NifFile nif; EffectScene plain;
                    try { nif = NifFile.Load(spec, raw); plain = EffectScene.Load(nif, started: false); }
                    catch (Exception) { return (entry, Read: false, Still: (List<string>)null, Bad: 0); }
                    var still = nif.Blocks.Where(TimeCtl.StartedOnly).ToList();
                    int emitters = still.Count(c => c.Type == "NiPSEmitParticlesCtlr"), held = plain.Systems.Sum(d => d.Emitters.Count(e => e.ManagerControlled));
                    return (entry, Read: true, Still: still.Select(c => c.Type).ToList(), Bad: emitters > 0 && held == 0 && plain.Systems.Count > 0 ? 1 : 0);
                }).Where(r => r.Read).ToList();
            read += rows.Count;
            var with = rows.Where(r => r.Still.Count > 0).ToList();
            TestContext.Out.WriteLine($"{env}: {archive}: {rows.Count} models with particles, {with.Count} with an inactive controller");
            foreach (var r in with) TestContext.Out.WriteLine($"{env}: attached {archive}/{r.entry}: {string.Join(", ", r.Still.GroupBy(t => t).Select(g => $"{g.Count()} {g.Key}"))}");
            Assert.That(rows.Where(r => r.Bad > 0).Select(r => r.entry), Is.Empty, "an inactive emitter of an attached model emits");
        }
        Assert.That(read, Is.GreaterThan(0));
    }

    static IEnumerable<EffectMesh> Meshes(EffectScene s) => s.Meshes.Concat(s.Systems.Where(d => d.Material?.Mesh != null).Select(d => d.Material));

    /// <summary>The controllers of the scene's meshes that do not run though no manager has them (a managed one is left out by the reader
    /// or gives no curve).</summary>
    static int Off(EffectScene s) => Meshes(s).Sum(m => (m.AlphaCtl is { Active: false } && m.Alpha != null ? 1 : 0)
        + m.Flips.Count(f => !f.Ctl.Active && f.Curve != null) + m.Uv.Count(u => !u.Ctl.Active && u.Curve != null) + m.Colors.Count(c => c.Ctl is { Active: false }));

    /// <summary>What the scene's controllers give at eight times, and which ones it has.</summary>
    static string Digest(EffectScene s)
    {
        var b = new StringBuilder();
        void N(double v) => b.Append(v.ToString("G9", CultureInfo.InvariantCulture)).Append(' ');
        void Has(string what, object o) => b.Append(what).Append(o == null ? "- " : "+ ");
        void Own(TimeCtl c) { if (c == null) b.Append("- "); else { b.Append(c.Active ? "on " : "off ").Append(c.Cycle).Append(' '); N(c.Start); N(c.Stop); } }
        N(s.Duration);
        foreach (var n in s.Nodes) { Has("a", n.Anim); Own(n.AnimCtl); Has("v", n.Vis); Own(n.VisCtl); }
        foreach (var m in Meshes(s))
        {
            b.Append('\n').Append(m.Mesh.Name).Append(' ');
            for (int i = 0; i < 8; i++)
            {
                double t = i * 0.37;
                N(m.Opacity(t, false));
                foreach (var f in m.Flips) N(f.Frame(t, false));
                foreach (var u in m.Uv) if (u.Ctl.Active) N(u.Curve(u.Ctl.Local(t)));
            }
            foreach (var u in m.Uv) Own(u.Ctl);
            foreach (var c in m.Colors) Own(c.Ctl);
            Has("m", m.Morph); Own(m.Morph?.Ctl);
        }
        foreach (var d in s.Systems)
        {
            b.Append('\n').Append(d.Name).Append(' '); Has("r", d.ResetCtl);
            foreach (var e in d.Emitters) { b.Append(e.ManagerControlled ? "M " : "e "); Has("r", e.Rate); Has("o", e.On); foreach (var a in e.Anims ?? []) Has("f", a); }
            foreach (var f in d.Forces) { b.Append(f.ManagerControlled ? "M " : "f "); Has("o", f.On); Has("s", f.StrengthAnim); }
        }
        return b.ToString();
    }
}
