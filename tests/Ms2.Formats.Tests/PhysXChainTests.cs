using System.Numerics;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The NiPhysX chains of worn items (<see cref="PhysXChain"/>), which the client simulates in the field's item PhysX scene and which
/// moved nothing here before (GitHub issue #122: capes hung rigid), and the solver that moves them (<see cref="PhysXChainSim"/>).
/// </summary>
[DataFixture]
public class PhysXChainTests
{
    const string ItemArchive = "Resource/Model/Item";

    static (ModelData Md, PhysXChain Chain) Load(PackSet packs, NifSpec spec, string file)
    {
        var entry = packs.FindByFileName(ItemArchive, file);
        Assert.That(entry, Is.Not.Null, file);
        var nif = NifFile.Load(spec, packs.Read(ItemArchive, entry));
        var md = ModelData.Load(nif);
        return (md, PhysXChain.Read(nif, md));
    }

    static Vector3 V(Vec3 v) => new((float)v.X, (float)v.Y, (float)v.Z);
    static Quaternion Q(Quat q) => new((float)q.X, (float)q.Y, (float)q.Z, (float)q.W);

    /// <summary>The chain set on its kinematic nodes' rest poses, reset: every dynamic node at its own rest pose.</summary>
    static PhysXChainSim AtRest(ModelData md, PhysXChain chain)
    {
        var sim = new PhysXChainSim(chain);
        for (int i = 0; i < chain.Bodies.Length; i++)
            if (chain.Bodies[i].Kinematic)
            {
                var w = md.RootLocal.Compose(md.Bones[chain.Bodies[i].Bone].World);
                sim.SetKinematic(i, V(w.T), Q(w.Rotation));
            }
        sim.Reset();
        return sim;
    }

    [Test]
    [GameData]
    public void KingMantleIsTwoStrandsOfFourOnTheirOwnRoots()
    {
        var (packs, spec) = NifEnv.Open();
        var (md, chain) = Load(packs, spec, "11800015_f_mtkingmantle.nif");
        Assert.That(chain, Is.Not.Null);
        Assert.That(chain.Skipped, Is.Zero);
        Assert.That(chain.Bodies.Count(b => b.Kinematic), Is.EqualTo(3));
        Assert.That(chain.Bodies.Count(b => !b.Kinematic), Is.EqualTo(8));
        for (int i = 0; i < chain.Bodies.Length; i++)
        {
            var b = chain.Bodies[i];
            if (b.Kinematic) continue;
            Assert.That(b.Parent, Is.InRange(0, i - 1), "a parent comes first");
            Assert.That(b.Tip.Length(), Is.GreaterThan(1f), md.Bones[b.Bone].Name);
            Assert.That(b.Mass, Is.GreaterThan(0f));
            Assert.That((b.Swing1, b.Swing2), Is.Not.EqualTo((0f, 0f)));
        }
    }

    [Test]
    [GameData]
    public void BigPonyTailLimitsWidenDownTheTail()
    {
        var (packs, spec) = NifEnv.Open();
        var (md, chain) = Load(packs, spec, "10200055_f_bigponytail_p_a.nif");
        var dyn = chain.Bodies.Where(b => !b.Kinematic).ToArray();
        Assert.That(dyn.Select(b => md.Bones[b.Bone].Name), Is.EqualTo(new[] { "Bone02", "Bone03", "Bone04" }));
        Assert.That(dyn.Select(b => b.Swing1), Is.EqualTo(new[] { 0.262f, 0.436f, 0.524f }).Within(0.001f));
        Assert.That(dyn.Select(b => b.AngularDamping), Is.All.EqualTo(2.865f).Within(0.001f));
    }

    /// <summary>The pony hair assets (asset elements with jointangle rows) of the hair ItemModel files: itemmodel/102 (KMS),
    /// item/1/02/ (GMS2).</summary>
    static IEnumerable<System.Xml.Linq.XElement> PonyAssets(PackSet packs)
    {
        foreach (var entry in packs.List("Xml"))
        {
            if (!(entry.StartsWith("itemmodel/102", StringComparison.Ordinal) || entry.StartsWith("item/1/02/", StringComparison.Ordinal)) || !entry.EndsWith(".xml", StringComparison.Ordinal)) continue;
            foreach (var asset in Ms2.Formats.Text.PackXml.Parse(packs.Read("Xml", entry)).Descendants("asset"))
                if (asset.Element("jointangle") != null) yield return asset;
        }
    }

    /// <summary>An asset's nif: its name's last ':' part (urn:...:10200055_F_BigPonyTail_P_A).</summary>
    static string NifOf(System.Xml.Linq.XElement asset) => ((string)asset.Attribute("name") ?? "").Split(':')[^1].ToLowerInvariant() + ".nif";

    /// <summary>
    /// The hair's joint rows go over the nif's joints (CPonyTailPhysXHelper::UpdateModelPhysXValues, <see cref="PhysXChain.WithPonyJoints"/>):
    /// BigPonyTail's UConstraint01 / 02 / 03 (nif swing limits 0.262 / 0.436 / 0.524) take the rows' soft 0.5 / 0.5 / 0.2 on both
    /// swings, and their axes the rows' Euler turns: each lands within 35 degrees of the nif's own axis (31, 13, 24), where the
    /// matrix's rows instead of its columns would put them 92 to 142 degrees off. The cached chain keeps the nif's values.
    /// </summary>
    [Test]
    [GameData]
    public void PonyHairRowsOverrideBigPonyTailJoints()
    {
        var (packs, spec) = NifEnv.Open();
        var (md, chain) = Load(packs, spec, "10200055_f_bigponytail_p_a.nif");
        var asset = PonyAssets(packs).FirstOrDefault(a => NifOf(a) == "10200055_f_bigponytail_p_a.nif");
        Assert.That(asset, Is.Not.Null, "BigPonyTail's hair asset");
        var rows = PonyJoint.Read(asset);
        Assert.That(rows.Select(r => r.Name), Is.EqualTo(new[] { "UConstraint01", "UConstraint02", "UConstraint03" }));
        var over = chain.WithPonyJoints(rows);
        Assert.That(over, Is.Not.SameAs(chain));
        var soft = new Dictionary<string, float> { ["UConstraint01"] = 0.5f, ["UConstraint02"] = 0.5f, ["UConstraint03"] = 0.2f };
        int seen = 0;
        for (int i = 0; i < chain.Bodies.Length; i++)
        {
            var b0 = chain.Bodies[i]; var b1 = over.Bodies[i];
            if (b0.Kinematic) { Assert.That(b1, Is.SameAs(b0)); continue; }
            seen++;
            Assert.That((b1.Swing1, b1.Swing2), Is.EqualTo((soft[b0.JointName], soft[b0.JointName])), b0.JointName);
            float deg = MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Transform(Vector3.UnitX, b0.SwingFrame), Vector3.Transform(Vector3.UnitX, b1.SwingFrame)), -1, 1)) * 180 / MathF.PI;
            Assert.That(deg, Is.LessThan(35f), $"{b0.JointName}: the row's axis {deg:F0} degrees off the nif's");
        }
        Assert.That(seen, Is.EqualTo(3));
        Assert.That(chain.Bodies.Where(b => !b.Kinematic).Select(b => b.Swing1), Is.EqualTo(new[] { 0.262f, 0.436f, 0.524f }).Within(0.001f), "the nif's chain is unchanged");
    }

    /// <summary>No pony hair nif carries the "&lt;joint name&gt;0" / "1" NiFloatsExtraData anchors the client's override reads
    /// first, so the joint anchors stay the nif's (<see cref="PhysXChain.WithPonyJoints"/>).</summary>
    [Test]
    [GameData]
    public void PonyHairNifsCarryNoAnchorExtraData()
    {
        var (packs, spec) = NifEnv.Open();
        int nifs = 0, joints = 0;
        foreach (var file in PonyAssets(packs).Select(NifOf).Distinct())
        {
            var entry = packs.FindByFileName(ItemArchive, file);
            if (entry == null) continue;
            var nif = NifFile.Load(spec, packs.Read(ItemArchive, entry));
            var names = new HashSet<string>();
            for (int i = 0; i < nif.Blocks.Count; i++)
                if (nif.Blocks[i].Type == "NiPhysXD6JointDesc") names.Add(nif.StrField(nif.Blocks[i], "Joint Name"));
            if (names.Count == 0) continue;
            nifs++; joints += names.Count;
            for (int i = 0; i < nif.Blocks.Count; i++)
                if (nif.Blocks[i].Type == "NiFloatsExtraData" && nif.Name(i) is { Length: > 1 } n && names.Contains(n[..^1]) && n[^1] is '0' or '1')
                    Assert.Fail($"{file}: anchor extra data {n}");
        }
        Assert.That(nifs, Is.GreaterThan(20), "pony hair nifs with joints");
        TestContext.Out.WriteLine($"{nifs} pony hair nifs, {joints} joints, no anchor extra data");
    }

    /// <summary>The snapshot's actor poses and the nodes agree: reset on the rest kinematic nodes, every dynamic node sits at its
    /// rest origin and rotation, on every item chain of the data.</summary>
    [Test]
    [GameData]
    public void EveryItemChainRestsOnItsNodes()
    {
        var (packs, spec) = NifEnv.Open();
        int chains = 0, bodies = 0, skipped = 0;
        var bad = new List<string>();
        foreach (var entry in packs.List(ItemArchive).Where(e => e.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)))
        {
            var bytes = packs.Read(ItemArchive, entry);
            if (bytes.AsSpan().IndexOf("NiPhysXD6JointDesc"u8) < 0) continue;
            var nif = NifFile.Load(spec, bytes);
            var md = ModelData.Load(nif);
            var chain = PhysXChain.Read(nif, md);
            if (chain == null) continue;
            chains++; skipped += chain.Skipped;
            if (chain.Skipped > 0) TestContext.Out.WriteLine($"{entry}: {chain.Skipped} skipped");
            var sim = AtRest(md, chain);
            for (int i = 0; i < chain.Bodies.Length; i++)
            {
                var b = chain.Bodies[i];
                if (b.Kinematic) continue;
                bodies++;
                var w = md.RootLocal.Compose(md.Bones[b.Bone].World);
                float off = Vector3.Distance(sim.NodeOrigin(i), V(w.T));
                float turn = 2 * MathF.Acos(Math.Min(1, MathF.Abs(Quaternion.Dot(sim.NodeRotation(i), Q(w.Rotation)))));
                if (off > 0.5f || turn > 0.01f) bad.Add($"{entry} {md.Bones[b.Bone].Name} off {off:0.00} turn {turn:0.000}");
            }
        }
        TestContext.Out.WriteLine($"{chains} chains, {bodies} dynamic bodies, {skipped} skipped");
        Assert.That(chains, Is.GreaterThan(100));
        Assert.That(skipped, Is.Zero, "every dynamic actor hangs on a joint (some joints list the child first)");
        Assert.That(bad, Is.Empty);
    }

    /// <summary>
    /// Every item chain's rest shape holds up under the solver: its authored rest lies inside its own swing cone (no snap at
    /// the first step), and settled for 3 s under gravity along each file axis (the worn up differs per item) no position is
    /// NaN and no segment on a joint limited both ways folds back onto its parent's (the chain does not hang inside the
    /// parent's mesh; a free swing, as on the maid tails' last joint, may fold). Prints the counts,
    /// with the bodies whose two swing limits differ. It does not check which limit holds which side: every rest lies within
    /// a degree of its frame's x, so both orders pass (see <see cref="MaidTailSwingsSidewaysAndIsLockedFrontToBack"/>).
    /// </summary>
    [Test]
    [GameData]
    public void EveryItemChainSettlesFromItsRestShape()
    {
        var (packs, spec) = NifEnv.Open();
        int chains = 0, bodies = 0, uneven = 0, locked = 0, settles = 0;
        var bad = new List<string>();
        const float g0 = -PhysXChainSim.ItemSceneGravity;
        var gravities = new[] { new Vector3(0, 0, -g0), new Vector3(0, 0, g0), new Vector3(-g0, 0, 0), new Vector3(g0, 0, 0), new Vector3(0, -g0, 0), new Vector3(0, g0, 0) };
        foreach (var entry in packs.List(ItemArchive).Where(e => e.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)))
        {
            var bytes = packs.Read(ItemArchive, entry);
            if (bytes.AsSpan().IndexOf("NiPhysXD6JointDesc"u8) < 0) continue;
            var nif = NifFile.Load(spec, bytes);
            var md = ModelData.Load(nif);
            var chain = PhysXChain.Read(nif, md);
            if (chain == null) continue;
            chains++;
            var rest = AtRest(md, chain);
            for (int i = 0; i < chain.Bodies.Length; i++)
            {
                var b = chain.Bodies[i];
                if (b.Kinematic) continue;
                bodies++;
                if (MathF.Abs(b.Swing1 - b.Swing2) > 1e-4f) uneven++;
                if (MathF.Min(b.Swing1, b.Swing2) <= 1e-6f) locked++;
                var seg = Vector3.Normalize(rest.Tip(i) - rest.Pivot(i));
                var frame = Quaternion.Normalize(rest.NodeRotation(b.Parent) * b.SwingFrame);
                if (Vector3.Dot(PhysXChainSim.Clamp(seg, frame, b.Swing1, b.Swing2), seg) < 0.9998f)
                    bad.Add($"{entry} {md.Bones[b.Bone].Name}: the rest lies outside its swing cone");
            }
            foreach (var g in gravities)
            {
                var sim = AtRest(md, chain);
                for (int k = 0; k < 180; k++)
                {
                    for (int i = 0; i < chain.Bodies.Length; i++)
                        if (chain.Bodies[i].Kinematic)
                        {
                            var w = md.RootLocal.Compose(md.Bones[chain.Bodies[i].Bone].World);
                            sim.SetKinematic(i, V(w.T), Q(w.Rotation));
                        }
                    sim.Simulate(1f / 60, g, Vector3.Zero);
                }
                settles++;
                for (int i = 0; i < chain.Bodies.Length; i++)
                {
                    var b = chain.Bodies[i];
                    if (b.Kinematic) continue;
                    var t = sim.Tip(i);
                    if (!(float.IsFinite(t.X) && float.IsFinite(t.Y) && float.IsFinite(t.Z))) { bad.Add($"{entry} {md.Bones[b.Bone].Name} g {g}: NaN"); continue; }
                    if (chain.Bodies[b.Parent].Kinematic || MathF.Max(b.Swing1, b.Swing2) >= MathF.PI) continue;
                    var seg = Vector3.Normalize(t - sim.Pivot(i));
                    var up = Vector3.Normalize(sim.Pivot(b.Parent) - sim.Tip(b.Parent));
                    if (Vector3.Dot(seg, up) > MathF.Cos(0.5f))
                        bad.Add($"{entry} {md.Bones[b.Bone].Name} g {g}: folds onto its parent");
                }
            }
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {chains} chains, {bodies} dynamic bodies ({uneven} with two different swing limits, {locked} with a locked swing), {settles} settles");
        Assert.That(chains, Is.GreaterThan(100));
        Assert.That(uneven, Is.GreaterThan(0));
        Assert.That(bad, Is.Empty);
    }


    /// <summary>
    /// The maid costume tail (11850157) hangs on 1-DOF joints: its last joint has swing 1 free and swing 2 locked. PhysX 2.8.4
    /// lets swing 1 turn the twist axis toward the frame's z and swing 2 toward y (<see cref="PhysXChainBody.Swing1"/>), so
    /// under gravity along the frame's z the segment swings far, and under gravity along its y it stays on the frame's xz
    /// plane. With the two limits swapped it was the other way round: rigid toward z, free toward y.
    /// </summary>
    [Test]
    [GameData]
    public void MaidTailSwingsSidewaysAndIsLockedFrontToBack()
    {
        var (packs, spec) = NifEnv.Open();
        var (md, chain) = Load(packs, spec, "11850157_c_mtmaid01.nif");
        Assert.That(chain, Is.Not.Null);
        int hinge = Array.FindIndex(chain.Bodies, b => !b.Kinematic && b.Swing1 >= MathF.PI - 1e-4f && b.Swing2 < 1e-6f);
        Assert.That(hinge, Is.GreaterThanOrEqualTo(0), "a joint with swing 1 free and swing 2 locked");
        int parent = chain.Bodies[hinge].Parent;
        var rest = AtRest(md, chain);
        var frame0 = Quaternion.Normalize(rest.NodeRotation(parent) * chain.Bodies[hinge].SwingFrame);
        (float TowardY, float TowardZ) Settle(Vector3 g)
        {
            var sim = AtRest(md, chain);
            for (int k = 0; k < 300; k++)
            {
                for (int i = 0; i < chain.Bodies.Length; i++)
                    if (chain.Bodies[i].Kinematic)
                    {
                        var w = md.RootLocal.Compose(md.Bones[chain.Bodies[i].Bone].World);
                        sim.SetKinematic(i, V(w.T), Q(w.Rotation));
                    }
                sim.Simulate(1f / 60, g, Vector3.Zero);
            }
            var frame = Quaternion.Normalize(sim.NodeRotation(parent) * chain.Bodies[hinge].SwingFrame);
            var l = Vector3.Transform(Vector3.Normalize(sim.Tip(hinge) - sim.Pivot(hinge)), Quaternion.Conjugate(frame));
            return (MathF.Atan2(MathF.Abs(l.Y), l.X) * 180 / MathF.PI, MathF.Atan2(MathF.Abs(l.Z), l.X) * 180 / MathF.PI);
        }
        var z = Settle(Vector3.Transform(Vector3.UnitZ, frame0) * -PhysXChainSim.ItemSceneGravity);
        var y = Settle(Vector3.Transform(Vector3.UnitY, frame0) * -PhysXChainSim.ItemSceneGravity);
        TestContext.Out.WriteLine($"{DataSets.Name}: gravity along z: {z.TowardY:F1} toward y, {z.TowardZ:F1} toward z; along y: {y.TowardY:F1} toward y, {y.TowardZ:F1} toward z");
        Assert.That(z.TowardZ, Is.GreaterThan(45f), "swing 1 is free: the hinge swings toward z");
        Assert.That(z.TowardY, Is.LessThan(1f), "swing 2 is locked: nothing toward y");
        Assert.That(y.TowardY, Is.LessThan(1f), "gravity along y: the locked side holds");
    }

    /// <summary>Only an entity whose flat model contains PhysXProp gets its nif's PhysX prop (PropService::HandleSceneGraphAddedMessage
    /// returns for any other entity). A field actor (npc, pet, player) is made from its object's flat model name
    /// (WorldService::CreateObjectEntity @0x141bbaf00, worldservice_1.cpp:3042-3045), which the PCBase constructor sets to
    /// "GameObject" (pcbase.cpp:795) and no derived constructor changes; a worn item's model is named MS2EquipItem or
    /// MS2MannequinEquipItem (CEquipModel::FUN_141201780, equipmodel.cpp:852). So the chains in npc nifs never move in the
    /// client, and the worn ones do. Ours builds a swing only for worn items (EquipApplier).</summary>
    [Test]
    [GameData]
    public void OnlyWornItemModelsCarryThePhysXProp()
    {
        var (packs, _) = NifEnv.Open();
        var flats = new FlatLibrary(packs);
        HashSet<string> Closure(string model)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var todo = new Stack<string>();
            todo.Push(model);
            while (todo.Count > 0)
                if (todo.Pop() is var m && seen.Add(m) && flats.Get(m) is { } f)
                    foreach (var mixin in f.Mixins) todo.Push(mixin);
            return seen;
        }
        Assert.That(flats.Get("GameObject"), Is.Not.Null);
        Assert.That(Closure("GameObject"), Does.Not.Contain("PhysXProp"), "field actors");
        Assert.That(Closure("MS2EquipItem"), Does.Contain("PhysXProp"), "worn items");
        Assert.That(Closure("MS2MannequinEquipItem"), Does.Contain("PhysXProp"), "mannequin items");

        // The npc nifs do hold chains (11000041_warrior has one of four bodies): the rule above is what keeps them still.
        const string NpcArchive = "Resource/Model/Npc";
        int npcChains = packs.List(NpcArchive).Count(e => e.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)
            && packs.Read(NpcArchive, e).AsSpan().IndexOf("NiPhysXD6JointDesc"u8) >= 0);
        TestContext.Out.WriteLine($"{npcChains} npc nifs with chains");
        Assert.That(npcChains, Is.GreaterThan(0));
    }

    /// <summary>A hanging chain on a root that starts running lags behind it, swings a few seconds after the stop, then sleeps
    /// back under it; a chain whose root stands still stays still. Before the solver the worn chain kept its rest pose whatever
    /// the body did; before the spin-only damping it stopped within a second.</summary>
    [Test]
    [GameData]
    public void PonyTailLagsBehindARunningRootThenSettles()
    {
        var (packs, spec) = NifEnv.Open();
        var (md, chain) = Load(packs, spec, "10200055_f_bigponytail_p_a.nif");
        var sim = AtRest(md, chain);
        int leaf = chain.Bodies.Length - 1;
        int root = 0;
        var rootPos = sim.Pivot(root);
        var rootRot = sim.NodeRotation(root);
        var gravity = new Vector3(0, 0, PhysXChainSim.ItemSceneGravity);   // file space: z up
        var tip0 = sim.Tip(leaf) - rootPos;
        // the drop from the file pose swings a few seconds (angular damping slows only the spin about each centre), then the
        // chain sleeps
        for (int k = 0; k < 900; k++) { sim.SetKinematic(root, rootPos, rootRot); sim.Simulate(1f / 60, gravity, Vector3.Zero); }
        Assert.That(sim.Asleep, Is.True, "fifteen seconds on a still root: asleep");
        var hung = sim.Tip(leaf) - sim.Pivot(root);
        for (int k = 0; k < 60; k++) { sim.SetKinematic(root, rootPos, rootRot); sim.Simulate(1f / 60, gravity, Vector3.Zero); }
        Assert.That(Vector3.Distance(sim.Tip(leaf) - sim.Pivot(root), hung), Is.LessThan(0.5f), "a still root: the chain stays at rest");
        Assert.That(tip0, Is.Not.EqualTo(hung), "gravity moves the rest pose");

        // run along +x at 350 units/s for half a second. The lag is the swing back after the start: with no linear damping a
        // steady run has no lasting trail, and which way a single frame swings depends on the pendulum period (gravity). The
        // chain was asleep: the root's move wakes it before the step (PhysX's moveGlobalPose wakes the actors jointed to a
        // kinematic one), so it trails as an awake one does. Before, the sleeping chain rode the root's first step rigidly,
        // took its speed and lost the lag.
        float trail = float.MaxValue;
        for (int k = 0; k < 30; k++)
        {
            rootPos += new Vector3(350f / 60, 0, 0);
            sim.SetKinematic(root, rootPos, rootRot);
            sim.Simulate(1f / 60, gravity, Vector3.Zero);
            trail = MathF.Min(trail, (sim.Tip(leaf) - sim.Pivot(root)).X);
        }
        Assert.That(trail, Is.LessThan(hung.X - 15f), "the tail trails behind the run");
        // the client's tail still swings three seconds after a stop (same camera clip): only the spin about each centre is damped
        for (int k = 0; k < 180; k++) { sim.SetKinematic(root, rootPos, rootRot); sim.Simulate(1f / 60, gravity, Vector3.Zero); }
        Assert.That(sim.Asleep, Is.False, "three seconds after the stop");
        float swing = 0;
        for (int k = 0; k < 60; k++)
        {
            sim.SetKinematic(root, rootPos, rootRot); sim.Simulate(1f / 60, gravity, Vector3.Zero);
            swing = MathF.Max(swing, Vector3.Distance(sim.Tip(leaf) - sim.Pivot(root), hung));
        }
        Assert.That(swing, Is.GreaterThan(5f), "it still swings three to four seconds after the stop");
        for (int k = 0; k < 360; k++) { sim.SetKinematic(root, rootPos, rootRot); sim.Simulate(1f / 60, gravity, Vector3.Zero); }
        Assert.That(sim.Asleep, Is.True, "ten seconds after the stop it has slowed to sleep");
        Assert.That(Vector3.Distance(sim.Tip(leaf) - sim.Pivot(root), hung), Is.LessThan(2f), "stopped: it settles back");
    }

    /// <summary>Worn chains fall in the field's item PhysX scene (MS2PhysXSceneForItem, -9.8 m/s² on most fields), not in its
    /// MS2PhysXScene (-40): every field carries both, and the item scene's gravity is the chains'. Before, ours pulled them
    /// with the field scene's -40, four times too hard.</summary>
    [Test]
    [GameData]
    public void EveryFieldsItemSceneGravityIsItsOwn()
    {
        using var packs = new PackSet(DataSets.Dir());
        var flats = new FlatLibrary(packs);
        var counts = new SortedDictionary<float, int>();
        int fields = 0, both = 0;
        foreach (var x in packs.List(XBlock.Archive).Where(n => n.StartsWith("xblock/") && n.EndsWith(".xblock")))
        {
            FieldMap map;
            try { map = FieldMap.Load(packs, flats, x["xblock/".Length..^".xblock".Length]); }
            catch (Exception) { continue; }
            fields++;
            float g = PhysXChainSim.ItemGravity(map);
            counts[g] = counts.GetValueOrDefault(g) + 1;
            var field = map.OfModel("MS2PhysXScene").FirstOrDefault();
            if (field != null && map.OfModel("MS2PhysXSceneForItem").Any())
            {
                both++;
                Assert.That(map.OfModel("MS2PhysXSceneForItem").First().Get("SceneName"), Is.EqualTo("PhysXItemSceneName"), x);
                Assert.That(field.Get("SceneName"), Is.EqualTo("PhysXDefaultSceneName"), x);
            }
        }
        TestContext.Out.WriteLine($"{fields} fields, {both} with both scenes: " + string.Join(", ", counts.Select(kv => $"{kv.Key} x{kv.Value}")));
        Assert.That(counts.Keys, Is.SubsetOf(new[] { -980f, -700f, -400f }));
        Assert.That(counts.GetValueOrDefault(PhysXChainSim.ItemSceneGravity), Is.GreaterThan(fields * 95 / 100));
        Assert.That(both, Is.GreaterThan(fields * 95 / 100));
    }

    /// <summary>A long frame takes every 1/60 substep up to the item scene's MaxSubSteps 8 (PhysXSceneData::Simulate truncates
    /// past it): one 0.12 s call moves a falling chain as far as eight 0.015 s calls. Before, four steps cut the frame to
    /// 0.067 s.</summary>
    [Test]
    public void ALongFrameTakesUpToEightSubsteps()
    {
        PhysXChainSim Hanging()
        {
            var chain = new PhysXChain
            {
                Bodies =
                [
                    new PhysXChainBody { Kinematic = true, RestLocal = Quaternion.Identity, SwingFrame = Quaternion.Identity },
                    new PhysXChainBody { Parent = 0, Mass = 10, Anchor = Vector3.Zero, Tip = new Vector3(20, 0, 0),
                        RestLocal = Quaternion.Identity, SwingFrame = Quaternion.Identity, Swing1 = MathF.PI, Swing2 = MathF.PI },
                ],
            };
            var sim = new PhysXChainSim(chain);
            sim.SetKinematic(0, Vector3.Zero, Quaternion.Identity);
            sim.Reset();
            return sim;
        }
        var gravity = new Vector3(0, 0, PhysXChainSim.ItemSceneGravity);
        var once = Hanging();
        once.SetKinematic(0, Vector3.Zero, Quaternion.Identity);
        once.Simulate(0.12f, gravity, Vector3.Zero);
        var many = Hanging();
        for (int k = 0; k < 8; k++) { many.SetKinematic(0, Vector3.Zero, Quaternion.Identity); many.Simulate(0.015f, gravity, Vector3.Zero); }
        Assert.That(many.Tip(1).Z, Is.LessThan(-1f), "the chain falls");
        Assert.That(Vector3.Distance(once.Tip(1), many.Tip(1)), Is.LessThan(0.01f));
    }

    /// <summary>Angular Damping scales a body's spin about its centre of mass, not its swing about the joint: the joint gives
    /// the rod back the turn its moving centre carries. A rod pinned at one end keeps 1 - (1 - k)/4 of its swing rate a step
    /// (k the per-step scale), 3/4 even when the damping takes all its spin; the king mantle's hem bodies (Angular Damping 200
    /// and 300) still sway in the gusts. Before, the damping scaled the whole swing, and a k of 0 held the hem flat.</summary>
    [Test]
    public void AFullySpinDampedRodStillSwings()
    {
        var chain = new PhysXChain
        {
            Bodies =
            [
                new PhysXChainBody { Kinematic = true, RestLocal = Quaternion.Identity, SwingFrame = Quaternion.Identity },
                new PhysXChainBody { Parent = 0, Mass = 10, AngularDamping = 300, Tip = new Vector3(0, 0, -40),
                    RestLocal = Quaternion.Identity, SwingFrame = Quaternion.Identity, Swing1 = MathF.PI, Swing2 = MathF.PI },
            ],
        };
        var sim = new PhysXChainSim(chain);
        sim.SetKinematic(0, Vector3.Zero, Quaternion.Identity);
        sim.Reset();
        const float h = 1f / 60, force = 1000;
        float a = force / 10, v = 0, x = 0;
        for (int k = 0; k < 30; k++)
        {
            sim.SetKinematic(0, Vector3.Zero, Quaternion.Identity);
            sim.Simulate(h, Vector3.Zero, new Vector3(force, 0, 0));
            v = 0.75f * v + a * h;
            x += v * h;
        }
        TestContext.Out.WriteLine($"tip x {sim.Tip(1).X:F3}, a rod pinned at its end {x:F3}");
        Assert.That(sim.Tip(1).X, Is.EqualTo(x).Within(x * 0.05f));
    }

    [Test]
    public void AParentCarriesItsChildsWind()
    {
        // PhysX's joints hand a child's load to its parent: under a steady wind a hanging chain leans like one, each segment
        // at atan(wind on it and below / weight on it and below).
        static PhysXChainBody Rod(int parent, float mass) => new()
        {
            Parent = parent, Mass = mass, LinearDamping = 5, Tip = new Vector3(0, 0, -40), Anchor = parent > 0 ? new Vector3(0, 0, -40) : Vector3.Zero,
            RestLocal = Quaternion.Identity, SwingFrame = Quaternion.Identity, Swing1 = MathF.PI, Swing2 = MathF.PI,
        };
        var chain = new PhysXChain
        {
            Bodies =
            [
                new PhysXChainBody { Kinematic = true, RestLocal = Quaternion.Identity, SwingFrame = Quaternion.Identity },
                Rod(0, 30), Rod(1, 5),
            ],
        };
        var sim = new PhysXChainSim(chain);
        sim.SetKinematic(0, Vector3.Zero, Quaternion.Identity);
        sim.Reset();
        const float g = 980, wind = 8000;
        for (int k = 0; k < 600; k++)
        {
            sim.SetKinematic(0, Vector3.Zero, Quaternion.Identity);
            sim.Simulate(1f / 60, new Vector3(0, 0, -g), new Vector3(wind, 0, 0));
        }
        static float Lean(Vector3 seg) => MathF.Atan2(seg.X, -seg.Z);
        float upper = Lean(sim.Tip(1) - sim.Pivot(1)), lower = Lean(sim.Tip(2) - sim.Pivot(2));
        TestContext.Out.WriteLine($"lean upper {upper:F3} (chain {MathF.Atan(2 * wind / (35 * g)):F3}, alone {MathF.Atan(wind / (30 * g)):F3}), lower {lower:F3}");
        Assert.That(upper, Is.EqualTo(MathF.Atan(2 * wind / (35 * g))).Within(0.03f));
        Assert.That(lower, Is.EqualTo(MathF.Atan(wind / (5 * g))).Within(0.03f));
    }

    [Test]
    public void SwingClampHoldsTheEllipse()
    {
        var frame = Quaternion.Identity;
        // 1 rad toward z against a 0.5 swing 1 limit: held at 0.5
        var d = PhysXChainSim.Clamp(new Vector3(MathF.Cos(1), 0, MathF.Sin(1)), frame, 0.5f, 0.2f);
        Assert.That(MathF.Atan2(d.Z, d.X), Is.EqualTo(0.5f).Within(1e-4f));
        // toward y the swing 2 limit holds
        d = PhysXChainSim.Clamp(new Vector3(MathF.Cos(1), MathF.Sin(1), 0), frame, 0.5f, 0.2f);
        Assert.That(MathF.Atan2(d.Y, d.X), Is.EqualTo(0.2f).Within(1e-4f));
        // inside: untouched
        var inside = Vector3.Normalize(new Vector3(1, 0.05f, 0.1f));
        Assert.That(PhysXChainSim.Clamp(inside, frame, 0.5f, 0.2f), Is.EqualTo(inside));
    }

    [Test]
    public void SwingClampKeepsALockedSideOnThePlane()
    {
        var frame = Quaternion.Identity;
        // swing 2 locked, swing 1 free: a turn toward z with a hair toward y stays at its z turn, the y part dropped
        var d = PhysXChainSim.Clamp(Vector3.Normalize(new Vector3(MathF.Cos(1), 1e-5f, MathF.Sin(1))), frame, MathF.PI, 0);
        Assert.That(MathF.Atan2(d.Z, d.X), Is.EqualTo(1f).Within(1e-4f));
        Assert.That(d.Y, Is.EqualTo(0f));
        // swing 1 locked at 0, swing 2 at 0.3: a turn toward y is held at 0.3, toward z dropped
        d = PhysXChainSim.Clamp(Vector3.Normalize(new Vector3(MathF.Cos(1), MathF.Sin(1), 0.2f)), frame, 0, 0.3f);
        Assert.That(MathF.Atan2(d.Y, d.X), Is.EqualTo(0.3f).Within(1e-4f));
        Assert.That(d.Z, Is.EqualTo(0f));
        // both locked: the frame's x
        Assert.That(PhysXChainSim.Clamp(Vector3.Normalize(new Vector3(1, 1, 1)), frame, 0, 0), Is.EqualTo(Vector3.UnitX));
    }

    [Test]
    public void SimulateAllocatesNothing()
    {
        var chain = new PhysXChain
        {
            Bodies =
            [
                new PhysXChainBody { Kinematic = true, RestLocal = Quaternion.Identity, SwingFrame = Quaternion.Identity },
                new PhysXChainBody { Parent = 0, Mass = 10, AngularDamping = 3, Anchor = new Vector3(10, 0, 0), Tip = new Vector3(20, 0, 0),
                    RestLocal = Quaternion.Identity, SwingFrame = Quaternion.Identity, Swing1 = 0.5f, Swing2 = 0.5f },
                new PhysXChainBody { Parent = 1, Mass = 5, AngularDamping = 3, Anchor = new Vector3(20, 0, 0), Tip = new Vector3(20, 0, 0),
                    RestLocal = Quaternion.Identity, SwingFrame = Quaternion.Identity, Swing1 = 0.5f, Swing2 = 0.5f },
            ],
        };
        var sim = new PhysXChainSim(chain);
        sim.SetKinematic(0, Vector3.Zero, Quaternion.Identity);
        sim.Reset();
        float x = 0;
        long least = Alloc.Least(() =>
        {
            for (int k = 0; k < 100; k++)
            {
                x += 3;
                sim.SetKinematic(0, new Vector3(x, 0, 0), Quaternion.Identity);
                sim.Simulate(1f / 144, new Vector3(0, 0, PhysXChainSim.ItemSceneGravity), new Vector3(0, 100, 0));
            }
        });
        Assert.That(least, Is.Zero);
    }
}
