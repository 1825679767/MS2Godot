using System.Collections.Concurrent;
using System.Text;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// What a kfm's sequences may move, and what goes on beside them. The client makes an actor's controller manager on the node the
/// kfm names as its model root, so its sequences bind nodes of that branch only (<see cref="KfAnimation.On"/>), and a node none
/// of them binds keeps the controller its nif gives it (<see cref="KfAnimation.FreeControllers"/>). The ghost stump boss needs
/// both: his sequences key the parent of his root at 0, where the nif has it 73.94 up, and his bats have only their own
/// controllers, so he stood sunk in the floor under bats that hung still.
/// </summary>
[DataFixture]
public class KfmModelRootTests
{
    const string Npc = "Resource/Model/Npc";
    const string Stump = "02/03/02030013/02030013_n_ghostump.kfm";

    /// <summary>The models whose sequences move, turn or scale a node outside the kfm's root (both data sets): the last one's
    /// nif has no node of the root's name at all.</summary>
    static readonly string[] KeyedOutside = ["02030013_n_ghostump", "11003288_prisongovernor2_battle", "11850126_c_mtchristmas02"];
    const string Tail = "11850126_c_mtchristmas02";

    static (KfmFile Kfm, NifFile Nif, ModelData Md, List<(string Name, KfAnimation Kf)> Clips) Load(PackSet packs, NifSpec spec, string archive, string entry)
    {
        var kfm = KfmFile.Load(packs, archive, entry);
        string folder = entry[..entry.LastIndexOf('/')];
        var nif = NifFile.Load(spec, packs.Read(archive, KfmFile.Resolve(entry, kfm.Nif)));
        var clips = new List<(string, KfAnimation)>();
        foreach (var s in kfm.Sequences)
        {
            string kf = KfmFile.ResolveIn(folder, s.KfPath);
            if (packs.Exists(archive, kf)) clips.Add((s.Name, KfAnimation.Read(spec, packs.Read(archive, kf), s.Name)));
        }
        return (kfm, nif, ModelData.Load(nif), clips);
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void TheStumpBossStandsAtTheHeightHisModelGivesHim(string env)
    {
        using var packs = new PackSet(DataSets.DirOf(env));
        var (kfm, _, md, clips) = Load(packs, new NifSpec(NifEnv.NifXml()), Npc, Stump);
        Assert.That(kfm.Root, Is.EqualTo("Point01"));
        int root = md.BoneIndex("Point01"), above = md.Bones[root].Parent;
        Assert.That(md.Bones[above].Name, Is.EqualTo("Main_Point01"));
        Assert.That(clips, Has.Count.EqualTo(21));
        foreach (var (name, kf) in clips)
        {
            // the kf puts the parent on the floor; the model keeps it up
            Assert.That(kf.Channels["Main_Point01"].T(0).Z, Is.EqualTo(0).Within(1e-3), name);
            var on = kf.On(md, kfm.Root);
            var above0 = on.Channels.TryGetValue("Main_Point01", out var ch) && ch.T != null ? ch.T(0).Z : md.Bones[above].Rest.T.Z;
            Assert.That(above0, Is.EqualTo(73.94).Within(0.01), $"{name}: the height of the root's parent");
            Assert.That(on.Channels.Keys, Is.EquivalentTo(kf.Channels.Keys.Where(k => k != "Main_Point01")), $"{name}: every other node still moves");
            Assert.That(kf.Channels.ContainsKey("Main_Point01"), Is.True, $"{name}: the sequence itself is not changed");
        }
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void TheStumpBossBatsFlyBesideEverySequence(string env)
    {
        using var packs = new PackSet(DataSets.DirOf(env));
        var (kfm, nif, md, clips) = Load(packs, new NifSpec(NifEnv.NifXml()), Npc, Stump);
        var moved = clips.SelectMany(c => c.Kf.On(md, kfm.Root).Channels.Keys).ToHashSet();
        var free = KfAnimation.FreeControllers(nif, md, moved);
        Assert.That(free, Is.Not.Null);
        Assert.That(free.Cycle, Is.EqualTo(0), "they go round for good");
        Assert.That(free.Channels, Has.Count.EqualTo(60));
        Assert.That(free.MeshTargets, Is.Empty);
        var bats = free.Channels.Where(c => c.Key.StartsWith("Bat", StringComparison.Ordinal) && c.Key.Contains("_Main_Point")).ToList();
        Assert.That(bats, Has.Count.EqualTo(10));
        foreach (var (name, ch) in bats)
        {
            double lo = double.MaxValue, hi = double.MinValue;
            for (int i = 0; i <= 480; i++) { var p = ch.T(free.Duration * i / 480); lo = Math.Min(lo, p.X); hi = Math.Max(hi, p.X); }
            Assert.That(hi - lo, Is.GreaterThan(20), $"{name} flies its round");
        }
        // each wing and path is where it began when the clip starts over
        foreach (var (name, ch) in free.Channels)
        {
            if (ch.T != null) { var (a, b) = (ch.T(0), ch.T(free.Duration)); Assert.That(Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) + Math.Abs(a.Z - b.Z), Is.LessThan(1), $"{name}: at the loop"); }
            if (ch.R != null) { var (a, b) = (ch.R(0), ch.R(free.Duration)); Assert.That(Math.Abs(a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W), Is.GreaterThan(0.99), $"{name}: turned at the loop"); }
        }
    }

    /// <summary>A kfm whose model root its nif does not have: the client's manager is made on no object, so the sequence binds
    /// nothing, and the controllers the nif gives the nodes it names go on by themselves.</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void ARootTheModelDoesNotHaveDrivesNothing(string env)
    {
        using var packs = new PackSet(DataSets.DirOf(env));
        const string archive = "Resource/Model/Item";
        string entry = packs.List(archive).Single(e => e.EndsWith("/" + Tail + ".kfm", StringComparison.OrdinalIgnoreCase));
        var (kfm, nif, md, clips) = Load(packs, new NifSpec(NifEnv.NifXml()), archive, entry);
        Assert.That(kfm.Root, Is.EqualTo("Point01"));
        Assert.That(md.Bones.Any(b => b.FileName == kfm.Root) || md.RootName == kfm.Root, Is.False, "the nif has no such node");
        Assert.That(clips, Is.Not.Empty);
        foreach (var (name, kf) in clips)
        {
            Assert.That(kf.Channels, Is.Not.Empty, $"{name}: the sequence itself moves nodes");
            Assert.That(kf.On(md, kfm.Root).Channels, Is.Empty, name);
            Assert.That(kf.On(md, kfm.Root).Duration, Is.EqualTo(kf.Duration), name);
        }
        Assert.That(md.SequenceRootLimits(kfm.Root), Is.True);
        Assert.That(md.UnderSequenceRoot(0, kfm.Root), Is.False);
    }

    /// <summary>What an evaluator outside the root drives does not matter: a mesh's alpha, a texture's flip or transform and a
    /// particle system's values are bound by the same search as a node's transform. No model of the data has one there.</summary>
    [Test]
    public void EverythingASequenceDrivesOutsideTheRootIsLeftOut()
    {
        var md = new ModelData { RootName = "Scene" };
        md.Bones.Add(new ModelBone { Name = "Above", FileName = "Above", Parent = -1 });
        md.Bones.Add(new ModelBone { Name = "Root", FileName = "Root", Parent = 0 });
        md.Bones.Add(new ModelBone { Name = "Leg", FileName = "Leg", Parent = 1 });
        md.Hung["In"] = 2; md.Hung["Out"] = 0; md.Hung["Top"] = -1;
        var kf = new KfAnimation { Name = "Idle_A", Duration = 1 };
        foreach (var n in new[] { "Above", "Root", "Leg", "Nowhere" }) kf.Channels[n] = new KfChannel { S = _ => 1 };
        foreach (var n in new[] { "In", "Out", "Top" })
        {
            kf.MaterialAlpha[n] = _ => 0.5;
            kf.TextureFlip[(n, 0)] = _ => 1;
            kf.TextureTransforms.Add(new KfTextureTransform { Node = n });
            kf.ParticleEmits.Add(new KfParticleEmit { System = n });
            kf.ParticleForceActives.Add(new KfForceActive { System = n });
            kf.ParticleEmitterFloats.Add(new KfEmitterFloat { System = n });
        }
        static string[] Driven(KfAnimation a) => [string.Join(',', a.Channels.Keys), string.Join(',', a.MaterialAlpha.Keys), string.Join(',', a.TextureFlip.Keys.Select(k => k.Node)),
            string.Join(',', a.TextureTransforms.Select(x => x.Node)), string.Join(',', a.ParticleEmits.Select(x => x.System)),
            string.Join(',', a.ParticleForceActives.Select(x => x.System)), string.Join(',', a.ParticleEmitterFloats.Select(x => x.System))];
        Assert.Multiple(() =>
        {
            Assert.That(Driven(kf.On(md, "Root")), Is.EqualTo(new[] { "Root,Leg,Nowhere", "In", "In", "In", "In", "In", "In" }));
            Assert.That(Driven(kf.On(md, "Missing")), Is.All.Empty);
            Assert.That(kf.On(md, "Scene"), Is.SameAs(kf), "the scene root holds everything");
            Assert.That(kf.On(md, ""), Is.SameAs(kf), "a kfm that names no root");
            Assert.That(kf.Channels, Has.Count.EqualTo(4), "the sequence itself is not changed");
            Assert.That(kf.MaterialAlpha, Has.Count.EqualTo(3));
        });
    }

    /// <summary>A billboard node is a node of the model like any other: the planes of 11820091 and of the dark cage stand under
    /// clamped controllers of their own, which play beside the sequences and hold their last key (the cage's has no mesh on
    /// it, so nothing of it is seen).</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void AControllerOnABillboardNodePlaysToo(string env)
    {
        using var packs = new PackSet(DataSets.DirOf(env));
        var spec = new NifSpec(NifEnv.NifXml());
        int seen = 0;
        foreach (var (stem, planes) in new[] { ("co_quest_darkcage_a01", 1), ("11820091_c_mthalloween06", 2) })
            foreach (var archive in new[] { Npc, "Resource/Model/Item", "Resource/Model/Map" })
                foreach (var entry in packs.List(archive).Where(e => e.EndsWith("/" + stem + ".kfm", StringComparison.OrdinalIgnoreCase)))
                {
                    var (kfm, nif, md, clips) = Load(packs, spec, archive, entry);
                    var free = KfAnimation.FreeControllers(nif, md, clips.SelectMany(c => c.Kf.On(md, kfm.Root).Channels.Keys).ToHashSet());
                    Assert.That(free?.Channels, Has.Count.EqualTo(planes), stem);
                    Assert.That(free.Cycle, Is.EqualTo(2), $"{stem}: clamped");
                    foreach (var (name, ch) in free.Channels)
                    {
                        var b = md.Bones[md.BoneIndex(name)];
                        Assert.That(nif.Blocks[b.Block].Type, Is.EqualTo("NiBillboardNode"), $"{stem} {name}");
                        Assert.That(md.Meshes.Any(m => m.ParentBone == md.BoneIndex(name)), Is.EqualTo(planes == 2), $"{stem} {name}: a mesh is drawn on it");
                        seen++;
                    }
                }
        Assert.That(seen, Is.EqualTo(env == "MS2_DATA" ? 3 : 1), "the GMS2 data has no 11820091");
    }

    /// <summary>
    /// Whole list: every kfm model of the archives the game plays kfms from. The sequences left by <see cref="KfAnimation.On"/> move
    /// nothing outside the kfm's root; the models that lose a moving node by it are the known three; and every controller that
    /// goes on beside the sequences moves a bone, on the app time, with finite values over its clip.
    /// </summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void EveryKfmModelKeepsWhatItsSequencesDoNotBind(string env)
    {
        using var packs = new PackSet(DataSets.DirOf(env));
        var spec = new NifSpec(NifEnv.NifXml());
        var outside = new ConcurrentBag<string>();
        var free = new ConcurrentBag<string>();
        var bad = new ConcurrentBag<string>();
        int models = 0;
        foreach (var archive in new[] { Npc, "Resource/Model/Item", "Resource/Model/Map", "Resource/Model/Effect", "Resource/Model/Character" })
            Parallel.ForEach(packs.List(archive).Where(e => e.EndsWith(".kfm", StringComparison.OrdinalIgnoreCase)).ToList(),
                new ParallelOptions { MaxDegreeOfParallelism = 6 }, entry =>
            {
                var kfm = KfmFile.Load(packs, archive, entry);
                string folder = entry[..Math.Max(entry.LastIndexOf('/'), 0)], nifEntry = KfmFile.Resolve(entry, kfm.Nif);
                if (!packs.Exists(archive, nifEntry)) return;
                Interlocked.Increment(ref models);
                var nif = NifFile.Load(spec, packs.Read(archive, nifEntry));
                var md = ModelData.Load(nif);
                bool limits = md.SequenceRootLimits(kfm.Root);
                var names = md.Controlled.ToHashSet();
                if (limits) for (int b = 0; b < md.Bones.Count; b++) if (!md.UnderSequenceRoot(b, kfm.Root)) names.Add(md.Bones[b].Name);
                if (names.Count == 0) return;
                var moved = new HashSet<string>();
                string stem = Path.GetFileNameWithoutExtension(entry);
                foreach (var kfEntry in kfm.Sequences.Select(s => KfmFile.ResolveIn(folder, s.KfPath)).Distinct())
                {
                    if (!packs.Exists(archive, kfEntry)) continue;
                    var raw = packs.Read(archive, kfEntry);
                    // only a kf that names one of them is worth a parse
                    string text = Encoding.Latin1.GetString(raw);
                    if (!names.Any(n => text.Contains(n, StringComparison.Ordinal))) continue;
                    KfAnimation kf;
                    try { kf = KfAnimation.Read(spec, raw); } catch (Exception) { continue; }
                    var on = kf.On(md, kfm.Root);
                    moved.UnionWith(on.Channels.Keys);
                    if (!limits) continue;
                    foreach (var k in on.Channels.Keys)
                        if (md.BoneIndex(k) is >= 0 and var b && !md.UnderSequenceRoot(b, kfm.Root)) bad.Add($"{stem}: {k} still moves in {kfEntry}");
                    foreach (var (k, ch) in kf.Channels)
                        if (!on.Channels.ContainsKey(k) && md.BoneIndex(k) is >= 0 and var at && Moves(ch, md.Bones[at].Rest, kf.Duration)) outside.Add(stem);
                }
                if (md.Controlled.All(moved.Contains) || KfAnimation.FreeControllers(nif, md, moved) is not { } own) return;
                free.Add($"{archive[(archive.LastIndexOf('/') + 1)..]}/{stem} {own.Channels.Count}{(own.Cycle == 0 ? " loops" : "")}");
                if (own.AppInit) bad.Add($"{stem}: a controller counts from its first update");
                foreach (var (k, ch) in own.Channels)
                {
                    if (md.BoneIndex(k) < 0) bad.Add($"{stem}: {k} is no bone");
                    for (int i = 0; i <= 60; i++)
                    {
                        double t = own.Duration * i / 60, sum = 0;
                        if (ch.T != null) { var v = ch.T(t); sum += v.X + v.Y + v.Z; }
                        if (ch.R != null) { var q = ch.R(t); sum += q.X + q.Y + q.Z + q.W; }
                        if (ch.S != null) sum += ch.S(t);
                        if (!double.IsFinite(sum)) { bad.Add($"{stem}: {k} not finite at {t:0.###}"); break; }
                    }
                }
            });
        static bool Moves(KfChannel ch, Xform rest, double duration)
        {
            for (int i = 0; i <= 40; i++)
            {
                double at = duration * i / 40;
                if (ch.T != null && ch.T(at) is var t && Math.Abs(t.X - rest.T.X) + Math.Abs(t.Y - rest.T.Y) + Math.Abs(t.Z - rest.T.Z) > 0.5) return true;
                if (ch.S != null && Math.Abs(ch.S(at) - rest.S) > 0.01) return true;
                if (ch.R != null && ch.R(at).ToMatrix().Zip(rest.R).Any(x => Math.Abs(x.First - x.Second) > 0.05)) return true;
            }
            return false;
        }
        TestContext.Out.WriteLine($"{models} kfm models, {free.Count} with controllers beside their sequences:\n  " + string.Join("\n  ", free.OrderBy(x => x, StringComparer.Ordinal)));
        Assert.That(bad.Distinct().OrderBy(x => x, StringComparer.Ordinal), Is.Empty);
        Assert.That(outside.Distinct().OrderBy(x => x, StringComparer.Ordinal), Is.EqualTo(KeyedOutside));
        Assert.That(free.Count(x => x.EndsWith("loops", StringComparison.Ordinal)), Is.GreaterThanOrEqualTo(10));
        Assert.That(free, Has.Some.EqualTo("Npc/02030013_n_ghostump 60 loops"));
    }
}
