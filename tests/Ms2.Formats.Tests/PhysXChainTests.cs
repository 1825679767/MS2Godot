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

    /// <summary>Every worn joint of the data projects with NX_JPM_POINT_MINDIST; hair, tail and a few back items carry their
    /// own distance and angle (the short pigtail's three joints 2 / 0.02, 5 / 0.05, 10 / 5), most capes 0 / 0.</summary>
    [Test]
    [GameData]
    public void WornJointsCarryTheirOwnProjection()
    {
        var (packs, spec) = NifEnv.Open();
        int joints = 0, thresholds = 0;
        foreach (var entry in packs.List(ItemArchive).Where(e => e.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)))
        {
            var bytes = packs.Read(ItemArchive, entry);
            if (bytes.AsSpan().IndexOf("NiPhysXD6JointDesc"u8) < 0) continue;
            var nif = NifFile.Load(spec, bytes);
            var chain = PhysXChain.Read(nif, ModelData.Load(nif));
            if (chain == null) continue;
            foreach (var b in chain.Bodies.Where(b => !b.Kinematic))
            {
                joints++;
                Assert.That(b.ProjectionMode, Is.EqualTo(1), entry);
                if (b.ProjectionDistance != 0 || b.ProjectionAngle != 0) thresholds++;
            }
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {joints} worn joints, {thresholds} with a projection distance or angle");
        Assert.That(thresholds, Is.InRange(200, 300));
        var (_, pig) = Load(packs, spec, "00200028_m_shortpigtailhair_p_a.nif");
        Assert.That(pig.Bodies.Where(b => !b.Kinematic).Select(b => (MathF.Round(b.ProjectionDistance, 3), MathF.Round(b.ProjectionAngle, 3))),
            Is.EquivalentTo(new[] { (2f, 0.02f), (5f, 0.05f), (10f, 5f) }));
        var (_, cape) = Load(packs, spec, "11800018_m_mtknightmantle.nif");
        Assert.That(cape.Bodies.Where(b => !b.Kinematic).All(b => b.ProjectionDistance == 0 && b.ProjectionAngle == 0));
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
                if (PhysXChainSim.SwingOver(seg, frame, b.Swing1, b.Swing2) > 0.02f)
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
        // the hinge's joint projects with an angle (0.02 or 0.05 rad), which PhysX leaves alone on the locked side
        float slack = chain.Bodies[hinge].ProjectionAngle * 180 / MathF.PI + 0.1f;
        Assert.That(z.TowardY, Is.LessThan(slack), "swing 2 is locked: nothing toward y past the projection angle");
        Assert.That(y.TowardY, Is.LessThan(slack), "gravity along y: the locked side holds");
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
        Assert.That(flats.Get("MS2EquipItemNoPhysX"), Is.Not.Null);
        Assert.That(Closure("MS2EquipItemNoPhysX"), Does.Not.Contain("PhysXProp"), "remote PC worn items when ShowPhysx is off");

        // The npc nifs do hold chains (11000041_warrior has one of four bodies): the rule above is what keeps them still.
        const string NpcArchive = "Resource/Model/Npc";
        int npcChains = packs.List(NpcArchive).Count(e => e.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)
            && packs.Read(NpcArchive, e).AsSpan().IndexOf("NiPhysXD6JointDesc"u8) >= 0);
        TestContext.Out.WriteLine($"{npcChains} npc nifs with chains");
        Assert.That(npcChains, Is.GreaterThan(0));
    }

    /// <summary>CEquipModel::FUN_141201780 (@0x141201780, equipmodel.cpp:852-872): own PC and mannequins always get
    /// PhysXProp; other PCs get it only when GameOption.Optimizer.ShowPhysx (default false) is enabled.</summary>
    [Test]
    public void AllowChainGatesOnlyOtherPcOnShowPhysx()
    {
        Assert.That(PhysXChainSim.AllowChain(isOtherPc: false, showPhysx: false), Is.True, "own PC / mannequin when ShowPhysx is off");
        Assert.That(PhysXChainSim.AllowChain(isOtherPc: false, showPhysx: true), Is.True, "own PC / mannequin when ShowPhysx is on");
        Assert.That(PhysXChainSim.AllowChain(isOtherPc: true, showPhysx: false), Is.False, "other PC when ShowPhysx is off (default)");
        Assert.That(PhysXChainSim.AllowChain(isOtherPc: true, showPhysx: true), Is.True, "other PC when ShowPhysx is on");
    }

    /// <summary>Show PhysX survives a relog: the optimizer block's showphysx (GameOption.Optimizer, the character's option
    /// file) is saved and read back, default off. The client reads it when it builds an equip (CEquipModel::FUN_141201780,
    /// equipmodel.cpp:852-872, from CKfmModel::CreateEntity, kfmmodel.cpp:913-918); its graphic tab apply
    /// (gameoption.cpp:1290-1345) builds no equip again, so a change shows on the next equip a player is dressed in.</summary>
    [Test]
    public void ShowPhysxSurvivesSaveAndLoad()
    {
        Assert.That(new Ms2.Formats.Options.GameOption(0).OptimizerOption.ShowPhysx, Is.False, "default off");
        foreach (bool on in new[] { true, false })
        {
            var o = new Ms2.Formats.Options.GameOption(0);
            o.OptimizerOption.ShowPhysx = on;
            var doc = new System.Xml.Linq.XDocument(new System.Xml.Linq.XElement("ms2"));
            o.Save(doc);
            var back = new Ms2.Formats.Options.GameOption(0);
            back.OptimizerOption.ShowPhysx = !on;
            back.Load(doc, _ => true);
            Assert.That(back.OptimizerOption.ShowPhysx, Is.EqualTo(on), $"saved {on}");
            Assert.That(PhysXChainSim.AllowChain(isOtherPc: true, back.OptimizerOption.ShowPhysx), Is.EqualTo(on), $"other PC chain after reload, saved {on}");
        }
    }

    /// <summary>A hanging chain on a root that starts running lags behind it and still swings ten seconds after the stop, its
    /// swing shrinking as the PhysX 2.8.4 SDK's does on the same chain and run (the last body's pivot: 12.9 units off its
    /// hanging place 3-4 s after the stop, 9.4 at 9-10 s; the SDK never puts it to sleep). A chain whose root stands still
    /// comes to rest, and the run wakes it with no speed of its own, so it trails. Before the solver the worn chain kept its
    /// rest pose whatever the body did; before the spin-only damping it stopped within a second; before a root's move woke
    /// the chain, a sleeping chain rode its root and set off with it.</summary>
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
        TestContext.Out.WriteLine($"hung x {hung.X:F2}, trail {trail:F2}");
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
        for (int k = 0; k < 300; k++) { sim.SetKinematic(root, rootPos, rootRot); sim.Simulate(1f / 60, gravity, Vector3.Zero); }
        float late = 0;
        for (int k = 0; k < 60; k++)
        {
            sim.SetKinematic(root, rootPos, rootRot); sim.Simulate(1f / 60, gravity, Vector3.Zero);
            late = MathF.Max(late, Vector3.Distance(sim.Tip(leaf) - sim.Pivot(root), hung));
        }
        TestContext.Out.WriteLine($"swing 3-4 s after the stop {swing:F2}, 9-10 s {late:F2} (SDK pivot 12.85, 9.37: x0.73)");
        Assert.That(sim.Asleep, Is.False, "ten seconds after the stop it still swings, as the SDK's");
        Assert.That(late / swing, Is.InRange(0.6f, 0.85f), "the swing shrinks as the SDK's");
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
    /// the rod back the turn its moving centre carries, so a rod whose damping takes all its spin each step (the king mantle's
    /// hem bodies, Angular Damping 200 and 300) still sways in the gusts. A hanging 40-unit rod of 10 kg pushed sideways for
    /// half a second: the PhysX 2.8.4 SDK moves its tip 2.933 units (same rod, joint and steps). Before, the damping scaled
    /// the whole swing, and a k of 0 held the hem flat.</summary>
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
        for (int k = 0; k < 30; k++)
        {
            sim.SetKinematic(0, Vector3.Zero, Quaternion.Identity);
            sim.Simulate(1f / 60, new Vector3(0, 0, PhysXChainSim.ItemSceneGravity), new Vector3(1000, 0, 0));
        }
        const float physX = 2.933f;
        TestContext.Out.WriteLine($"tip x {sim.Tip(1).X:F3}, PhysX {physX}");
        Assert.That(sim.Tip(1).X, Is.EqualTo(physX).Within(physX * 0.02f));
    }

    /// <summary>A 40-unit rod on a root swung in a circle, its joint projected with a distance of 2: PhysX leaves the joint
    /// point's error under the distance alone (NX_JPM_POINT_MINDIST), so the pivot comes off the root's anchor, never more
    /// than 2, and once the root stops the point block pulls it back. With 0 the pivot stays on the anchor.</summary>
    [Test]
    public void AProjectionDistanceLeavesASmallJointErrorAlone()
    {
        static (float Max, float End) Gap(float distance)
        {
            var chain = new PhysXChain
            {
                Bodies =
                [
                    new PhysXChainBody { Kinematic = true, RestLocal = Quaternion.Identity, SwingFrame = Quaternion.Identity },
                    new PhysXChainBody { Parent = 0, Mass = 1, Tip = new Vector3(0, 0, -40), RestLocal = Quaternion.Identity,
                        SwingFrame = Quaternion.Identity, Swing1 = MathF.PI, Swing2 = MathF.PI, ProjectionDistance = distance },
                ],
            };
            var sim = new PhysXChainSim(chain);
            sim.SetKinematic(0, Vector3.Zero, Quaternion.Identity);
            sim.Reset();
            float max = 0;
            for (int k = 0; k < 240; k++)
            {
                float t = MathF.Min(k, 120) / 60f;
                var root = new Vector3(30 * MathF.Sin(6 * t), 30 * MathF.Cos(6 * t) - 30, 0);
                sim.SetKinematic(0, root, Quaternion.Identity);
                sim.Simulate(1f / 60, new Vector3(0, 0, PhysXChainSim.ItemSceneGravity), Vector3.Zero);
                float gap = Vector3.Distance(sim.Pivot(1), root);
                max = MathF.Max(max, gap);
                if (k == 239) return (max, gap);
            }
            return (max, 0);
        }
        var (max0, _) = Gap(0);
        var (max2, end2) = Gap(2);
        TestContext.Out.WriteLine($"distance 0: max gap {max0:F4}; distance 2: max gap {max2:F4}, 2 s after the stop {end2:F4}");
        Assert.That(max0, Is.LessThan(1e-3f));
        Assert.That(max2, Is.GreaterThan(0.5f).And.LessThanOrEqualTo(2.001f));
        Assert.That(end2, Is.LessThan(0.05f));
    }

    /// <summary>A rod in a 0.2 rad cone blown hard past it, its joint projected with an angle of 0.05: the SDK cuts the turn
    /// back until it is 0.05 outside the limit, so the rod sits past the cone by up to that (the limit row holds most of
    /// it), never more. With 0 it rests on the cone.</summary>
    [Test]
    public void AProjectionAngleLeavesASmallLimitErrorAlone()
    {
        static float Over(float angle)
        {
            var chain = new PhysXChain
            {
                Bodies =
                [
                    new PhysXChainBody { Kinematic = true, RestLocal = Quaternion.Identity, SwingFrame = Quaternion.Identity },
                    new PhysXChainBody { Parent = 0, Mass = 1, Tip = new Vector3(0, 0, -40), RestLocal = Quaternion.Identity,
                        SwingFrame = Quaternion.Identity, Swing1 = 0.2f, Swing2 = 0.2f, ProjectionAngle = angle },
                ],
            };
            var sim = new PhysXChainSim(chain);
            sim.SetKinematic(0, Vector3.Zero, Quaternion.Identity);
            sim.Reset();
            float max = 0;
            for (int k = 0; k < 120; k++)
            {
                sim.SetKinematic(0, Vector3.Zero, Quaternion.Identity);
                sim.Simulate(1f / 60, Vector3.Zero, new Vector3(20000, 0, 0));
                // the swing frames are the identity: the twist axis is the body's x
                var axis = Vector3.Transform(Vector3.UnitX, sim.NodeRotation(1));
                max = MathF.Max(max, PhysXChainSim.SwingOver(axis, Quaternion.Identity, 0.2f, 0.2f));
            }
            return max;
        }
        float over0 = Over(0), over5 = Over(0.05f);
        TestContext.Out.WriteLine($"angle 0: past the cone {over0:F4}; angle 0.05: {over5:F4}");
        Assert.That(over0, Is.LessThan(1e-3f));
        Assert.That(over5, Is.GreaterThan(0.003f).And.LessThanOrEqualTo(0.0505f));
    }

    /// <summary>A negative projection distance or angle (no shipped joint has one) projects as 0: a still rod stays finite
    /// (a negative distance divided the joint's zero error by zero: NaN), and a rod blown past its cone keeps the turn it has
    /// inside its twist range (a negative angle cut every unviolated degree of freedom inward at each projection).</summary>
    [Test]
    public void ANegativeProjectionThresholdProjectsAsZero()
    {
        static PhysXChainSim Rod(float distance, float angle)
        {
            var chain = new PhysXChain
            {
                Bodies =
                [
                    new PhysXChainBody { Kinematic = true, RestLocal = Quaternion.Identity, SwingFrame = Quaternion.Identity },
                    new PhysXChainBody { Parent = 0, Mass = 1, Tip = new Vector3(20, 0, 0), Com = new Vector3(10, 0, 0),
                        InertiaDiag = new Vector3(400 * 0.01f / 12, 400f / 12, 400f / 12), RestLocal = Quaternion.Identity,
                        SwingFrame = Quaternion.Identity, ChildFrame = Quaternion.Identity, Swing1 = 0.2f, Swing2 = 0.2f,
                        Swing1Limited = true, Swing2Limited = true, TwistLow = -0.3f, TwistHigh = 0.3f,
                        ProjectionDistance = distance, ProjectionAngle = angle },
                ],
            };
            var sim = new PhysXChainSim(chain);
            sim.SetKinematic(0, Vector3.Zero, Quaternion.Identity);
            sim.Reset();
            return sim;
        }
        var still = Rod(-2, -0.05f);
        for (int k = 0; k < 10; k++) still.Simulate(1f / 60, Vector3.Zero, Vector3.Zero);   // no force: the joint's error stays 0
        Assert.That(float.IsFinite(still.Tip(1).X) && float.IsFinite(still.Tip(1).Y) && float.IsFinite(still.Tip(1).Z), Is.True, $"still tip {still.Tip(1)}");
        Assert.That(Vector3.Distance(still.Tip(1), new Vector3(20, 0, 0)), Is.LessThan(1e-3f));
        PhysXChainSim[] pair = [Rod(-2, -0.05f), Rod(0, 0)];
        float diff = 0;
        for (int k = 0; k < 120; k++)
        {
            foreach (var sim in pair) Hold(sim, 1, 1f / 60, new Vector3(0, 20000, 0));
            diff = MathF.Max(diff, Vector3.Distance(pair[0].Tip(1), pair[1].Tip(1)));
        }
        TestContext.Out.WriteLine($"blown past the cone: negative thresholds against 0 / 0, tip apart up to {diff:G3}");
        Assert.That(diff, Is.LessThan(1e-4f));
    }

    /// <summary>A joint whose projection mode cuts no angle (linear min-dist, or none) leaves every angle error to its rows,
    /// as a point-mode joint with an angle threshold past any limit does, so they turn it back as that joint's rows do (no
    /// shipped joint has either mode: a synthetic rod with a locked twist, blown past its cone).</summary>
    [Test]
    public void AJointWhoseModeCutsNoAngleTurnsBackAsAnUnprojectedOne()
    {
        static PhysXChainSim Rod(int mode, float angle)
        {
            var chain = new PhysXChain
            {
                Bodies =
                [
                    new PhysXChainBody { Kinematic = true, RestLocal = Quaternion.Identity, SwingFrame = Quaternion.Identity },
                    new PhysXChainBody { Parent = 0, Mass = 1, Tip = new Vector3(20, 0, 0), Com = new Vector3(10, 0, 0),
                        InertiaDiag = new Vector3(400 * 0.01f / 12, 400f / 12, 400f / 12), RestLocal = Quaternion.Identity,
                        SwingFrame = Quaternion.Identity, ChildFrame = Quaternion.Identity, Swing1 = 0.2f, Swing2 = 0.2f,
                        Swing1Limited = true, Swing2Limited = true, TwistLow = 0, TwistHigh = 0,
                        ProjectionMode = mode, ProjectionDistance = 0, ProjectionAngle = angle },
                ],
            };
            var sim = new PhysXChainSim(chain);
            sim.SetKinematic(0, Vector3.Zero, Quaternion.Identity);
            sim.Reset();
            return sim;
        }
        float Over(PhysXChainSim sim)
        {
            float sum = 0;
            for (int k = 0; k < 120; k++)
            {
                Hold(sim, 1, 1f / 60, new Vector3(0, 20000, 0));
                sum += PhysXChainSim.SwingOver(Vector3.Transform(Vector3.UnitX, sim.NodeRotation(1)), Quaternion.Identity, 0.2f, 0.2f);
            }
            return sum / 120;
        }
        float point = Over(Rod(1, 5)), linear = Over(Rod(2, 0)), none = Over(Rod(0, 0));
        TestContext.Out.WriteLine($"mean swing past the cone: point mode angle 5 {point:G4}, linear angle 0 {linear:G4}, none {none:G4}");
        Assert.That(point, Is.GreaterThan(1e-3f));
        Assert.That(linear, Is.EqualTo(point).Within(0.05f * point));
        // mode none pulls no pivot in either, so its rod sits a little further out; without the push back both modes stay
        // about 12 times further past the cone (0.211 rad)
        Assert.That(none, Is.LessThan(2 * point));
    }

    /// <summary>A joint whose angle projection leaves its error (ProjectionAngle 5 rad, past any limit, which five hairs
    /// author) is held by its rows alone, and they turn it back past its cone and off its locked twist as the SDK 2.8.4 does.
    /// Each hair hangs on its rest pose and runs 8 s at 60 fps: a cape's gust along y (periods from a seeded draw) and a
    /// 350 units/s run along y from 2 s to 4 s, the same kinematic path through the SDK (PhysXChainSim.LimitBias).
    /// SDK: the short pigtail's first joint swings 18.5° on average, at most 55.6°; the warrior hair's three locked twists
    /// sit at a median 0.31, 0.12 and 0.05°, at most 10.6, 7.2 and 7.7°. Here 18.9° (53.6°), and 0.35, 0.29 and 0.29°
    /// (10.0, 7.4 and 8.5°); without the push back 32.2° (80.4°), and 12.7, 2.5 and 15.9° (48.1, 27.9 and 32.1°).</summary>
    [Test]
    [GameData]
    public void AnUnprojectedJointTurnsBackAsTheSdks()
    {
        var (packs, spec) = NifEnv.Open();
        var (pig, pigTwist) = SwingAndTwist(packs, spec, "00200028_m_shortpigtailhair_p_a.nif");
        var (war, warTwist) = SwingAndTwist(packs, spec, "10200074_m_warriorhair_p_a.nif");
        static float Mean(float[] a) => a.Average();
        static float Median(float[] a) { var c = (float[])a.Clone(); Array.Sort(c); return c[c.Length / 2]; }
        foreach (var (name, sw, tw) in new[] { ("pigtail", pig, pigTwist), ("warrior", war, warTwist) })
            for (int j = 0; j < sw.Length; j++)
                TestContext.Out.WriteLine($"{DataSets.Name} {name} joint {j + 1}: swing mean {Mean(sw[j]):F2} max {sw[j].Max():F2}, twist median {Median(tw[j]):F2} max {tw[j].Max():F2}");
        // the SDK's figures for the same run
        Assert.That(Mean(pig[0]), Is.EqualTo(18.5f).Within(2f), "pigtail joint 1 mean swing");
        Assert.That(pig[0].Max(), Is.EqualTo(55.6f).Within(5f), "pigtail joint 1 widest swing");
        Assert.That(Mean(war[0]), Is.EqualTo(19.3f).Within(2f), "warrior joint 1 mean swing");
        Assert.That(war[0].Max(), Is.EqualTo(40.8f).Within(5f), "warrior joint 1 widest swing");
        float[] sdkTwistMax = { 10.6f, 7.2f, 7.7f };
        for (int j = 0; j < 3; j++)
        {
            Assert.That(Median(warTwist[j]), Is.LessThan(1f), $"warrior joint {j + 1} median twist");
            Assert.That(warTwist[j].Max(), Is.EqualTo(sdkTwistMax[j]).Within(2f), $"warrior joint {j + 1} widest twist");
        }
    }

    /// <summary>Per dynamic joint, its swing and |twist| (degrees) at every frame of the run above.</summary>
    static (float[][] Swing, float[][] Twist) SwingAndTwist(PackSet packs, NifSpec spec, string file)
    {
        var (md, chain) = Load(packs, spec, file);
        var bodies = chain.Bodies;
        int n = bodies.Length;
        var kpos = new Vector3[n];
        var krot = new Quaternion[n];
        for (int i = 0; i < n; i++)
            if (bodies[i].Kinematic)
            {
                var w = md.RootLocal.Compose(md.Bones[bodies[i].Bone].World);
                kpos[i] = V(w.T);
                krot[i] = Q(w.Rotation);
            }
        var sim = AtRest(md, chain);
        var joints = Enumerable.Range(0, n).Where(i => !bodies[i].Kinematic).ToArray();
        const int fps = 60, frames = 8 * fps;
        var swing = joints.Select(_ => new float[frames]).ToArray();
        var twist = joints.Select(_ => new float[frames]).ToArray();
        var rnd = new Random(7);
        float elapsed = 0, period = 0, dt = 1f / fps;
        var off = Vector3.Zero;
        for (int f = 0; f < frames; f++)
        {
            float t = f * dt;
            if (t >= 2 && t < 4) off += Vector3.UnitY * (350 * dt);
            if (!(elapsed < period)) { period = 0.7f + 0.4f * ((float)rnd.NextDouble() - 0.5f); elapsed = 0; }
            float gust = 1500 * (1f / 60) * (1 - MathF.Cos(elapsed / period * 2 * MathF.PI));
            elapsed += dt;
            for (int i = 0; i < n; i++)
                if (bodies[i].Kinematic) sim.SetKinematic(i, kpos[i] + off, krot[i]);
            sim.Simulate(dt, new Vector3(0, 0, PhysXChainSim.ItemSceneGravity), new Vector3(0, gust * 100, 0));
            for (int k = 0; k < joints.Length; k++)
            {
                var b = bodies[joints[k]];
                var frame = Quaternion.Normalize(sim.NodeRotation(b.Parent) * b.SwingFrame);
                var q = Quaternion.Conjugate(frame) * Quaternion.Normalize(sim.NodeRotation(joints[k]) * b.ChildFrame);
                if (q.W < 0) q = -q;
                float tl = MathF.Sqrt(q.X * q.X + q.W * q.W);
                var tw = new Quaternion(q.X / tl, 0, 0, q.W / tl);
                var sw = q * Quaternion.Conjugate(tw);
                swing[k][f] = 2 * MathF.Acos(MathF.Min(1, MathF.Abs(sw.W))) / Deg;
                twist[k][f] = MathF.Abs(2 * MathF.Atan2(tw.X, tw.W)) / Deg;
            }
        }
        return (swing, twist);
    }

    [Test]
    public void AParentCarriesItsChildsWind()
    {
        // PhysX's joints hand a child's load to its parent: under a steady wind each rigid rod of a hanging chain leans where
        // the torques about its joint balance, its own wind and weight at its centre and its child's at its tip:
        // tan(upper) = (w/2 + w) / (30g/2 + 5g), tan(lower) = w / 5g. Alone the upper rod would lean at atan(w / 30g).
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
        float chained = MathF.Atan(1.5f * wind / (20 * g));
        TestContext.Out.WriteLine($"lean upper {upper:F3} (chain {chained:F3}, alone {MathF.Atan(wind / (30 * g)):F3}), lower {lower:F3}");
        Assert.That(upper, Is.EqualTo(chained).Within(0.03f));
        Assert.That(lower, Is.EqualTo(MathF.Atan(wind / (5 * g))).Within(0.03f));
    }

    /// <summary>The cone check the sweep uses is the one the solver holds: on a 0.5/0.2 cone a turn of 0.5 toward z and 0.2
    /// toward y sit on it, a 1 rad turn toward z is 0.5 past it, and a turn between the axes is bounded by the quarter-angle
    /// tangents' harmonic mean, not the angles' ellipse.</summary>
    [Test]
    public void SwingOverMeasuresPastTheCone()
    {
        var frame = Quaternion.Identity;
        Vector3 Turn(float toZ, float toY) => Vector3.Normalize(new Vector3(1, MathF.Tan(toY), MathF.Tan(toZ)));
        Assert.That(PhysXChainSim.SwingOver(Turn(0.5f, 0), frame, 0.5f, 0.2f), Is.EqualTo(0).Within(1e-4f));
        Assert.That(PhysXChainSim.SwingOver(Turn(0, 0.2f), frame, 0.5f, 0.2f), Is.EqualTo(0).Within(1e-4f));
        Assert.That(PhysXChainSim.SwingOver(Turn(1, 0), frame, 0.5f, 0.2f), Is.EqualTo(0.5f).Within(1e-4f));
        Assert.That(PhysXChainSim.SwingOver(Turn(-1, 0), frame, 0.5f, 0.2f), Is.EqualTo(0.5f).Within(1e-4f));
        // 45° between the axes on a 10°/5° cone: the SDK's rod rests 6.668° off the axis (the angles' ellipse gives 6.32°)
        float s1 = 10 * Deg, s2 = 5 * Deg;
        Vector3 At(float a) => new(MathF.Cos(a), MathF.Sin(a) * MathF.Sqrt(0.5f), MathF.Sin(a) * MathF.Sqrt(0.5f));
        Assert.That(PhysXChainSim.SwingOver(At(6.66f * Deg), frame, s1, s2), Is.EqualTo(0));
        Assert.That(PhysXChainSim.SwingOver(At(6.68f * Deg), frame, s1, s2), Is.GreaterThan(0));
    }

    [Test]
    public void SwingOverKeepsALockedSideOnThePlane()
    {
        var frame = Quaternion.Identity;
        // swing 2 locked, swing 1 free: any turn toward z is inside, a turn toward y is past
        Assert.That(PhysXChainSim.SwingOver(Vector3.Normalize(new Vector3(MathF.Cos(1), 0, MathF.Sin(1))), frame, MathF.PI, 0), Is.EqualTo(0));
        Assert.That(PhysXChainSim.SwingOver(Vector3.Normalize(new Vector3(1, 0.1f, 0)), frame, MathF.PI, 0), Is.EqualTo(MathF.Atan(0.1f)).Within(1e-3f));
        // swing 1 locked, swing 2 at 0.3: a turn toward y of 0.5 is 0.2 past
        Assert.That(PhysXChainSim.SwingOver(Vector3.Normalize(new Vector3(1, MathF.Tan(0.5f), 0)), frame, 0, 0.3f), Is.EqualTo(0.2f).Within(1e-3f));
        // both locked: any turn is past
        Assert.That(PhysXChainSim.SwingOver(Vector3.Normalize(new Vector3(1, 0, 0.1f)), frame, 0, 0), Is.EqualTo(MathF.Atan(0.1f)).Within(1e-3f));
    }

    /// <summary>A 20-unit, 1 kg rod on a kinematic root, its joint frame turned <paramref name="tilt"/> about the rod (x),
    /// swing limits <paramref name="s1"/> and <paramref name="s2"/> (rad), as the SDK probes set it up.</summary>
    static PhysXChainSim Rod(float s1, float s2, float tilt, float linearDamping, float angularDamping, bool freeTwist = false)
    {
        var frame = Quaternion.CreateFromAxisAngle(Vector3.UnitX, tilt);
        var chain = new PhysXChain
        {
            Bodies =
            [
                new PhysXChainBody { Kinematic = true, RestLocal = Quaternion.Identity, SwingFrame = Quaternion.Identity },
                new PhysXChainBody { Parent = 0, Mass = 1, LinearDamping = linearDamping, AngularDamping = angularDamping,
                    SolverIterations = 4, Tip = new Vector3(20, 0, 0), Com = new Vector3(10, 0, 0),
                    InertiaDiag = new Vector3(400 * 0.01f / 12, 400f / 12, 400f / 12),
                    RestLocal = Quaternion.Identity, SwingFrame = frame, ChildFrame = frame,
                    Swing1 = s1, Swing2 = s2, Swing1Limited = s1 < MathF.PI, Swing2Limited = s2 < MathF.PI,
                    TwistLow = freeTwist ? -MathF.PI : 0, TwistHigh = freeTwist ? MathF.PI : 0 },
            ],
        };
        var sim = new PhysXChainSim(chain);
        sim.SetKinematic(0, Vector3.Zero, Quaternion.Identity);
        sim.Reset();
        return sim;
    }

    static void Hold(PhysXChainSim sim, int frames, float dt, Vector3 wind = default, Vector3 root = default)
    {
        for (int k = 0; k < frames; k++)
        {
            sim.SetKinematic(0, root, Quaternion.Identity);
            sim.Simulate(dt, new Vector3(0, 0, PhysXChainSim.ItemSceneGravity), wind);
        }
    }

    const float Deg = MathF.PI / 180;

    /// <summary>PhysX 2.8's elliptical swing limit, measured on the SDK 2.8.4 with a rod on a 10°/5° cone whose frame is turned
    /// so gravity pulls between the cone's axes: the rod rests 8.002° off the axis at a 30° turn, 6.668° at 45°, 5.715° at 60°,
    /// straight down. That is the bound 1/(cos²α/tan(s1/4) + sin²α/tan(s2/4)) on tan(θ/4) along the swing's own direction α,
    /// held by a row that pushes straight back to the axis. Before, an ellipse in angles held it at 6.32° at 45°, pushed back
    /// along the ellipse's normal.</summary>
    [TestCase(30, 8.002f)]
    [TestCase(45, 6.668f)]
    [TestCase(60, 5.715f)]
    public void ASwingConeIsTheSdksInQuarterAngleTangents(float tilt, float sdk)
    {
        var sim = Rod(10 * Deg, 5 * Deg, tilt * Deg, 0, 5);
        Hold(sim, 180, 1f / 60);
        var dir = Vector3.Normalize(sim.Tip(1) - sim.Pivot(1));
        float off = MathF.Acos(Math.Clamp(dir.X, -1, 1)) / Deg;
        TestContext.Out.WriteLine($"tilt {tilt}: {off:F3}° off the axis (SDK {sdk}), sideways {dir.Y:F5}");
        Assert.That(off, Is.EqualTo(sdk).Within(0.02f));
        Assert.That(dir.Y, Is.EqualTo(0).Within(1e-3f), "it rests straight below the root");
    }

    /// <summary>The item scene steps a fixed 1/60 and carries the rest of a frame to the next (setTiming 1/60, 8,
    /// NX_TIMESTEP_FIXED), so a swing ends a second in the same place at 30, 60 and 144 frames a second. Before, each frame
    /// was cut into its own substeps, and the swing's path changed with the frame rate.</summary>
    [Test]
    public void TheSwingIsTheSameAtEveryFrameRate()
    {
        Vector3 TipAfterASecond(int fps)
        {
            var sim = Rod(MathF.PI, MathF.PI, 0, 0, 0);
            Hold(sim, fps, 1f / fps);
            return sim.Tip(1);
        }
        var at60 = TipAfterASecond(60);
        Assert.That(at60.Z, Is.LessThan(-5), "the rod falls");
        Assert.That(Vector3.Distance(TipAfterASecond(30), at60), Is.LessThan(0.01f));
        Assert.That(Vector3.Distance(TipAfterASecond(144), at60), Is.LessThan(0.05f));
    }

    /// <summary>A force added in a frame too short for a substep stays on the body until the next substep, as PhysX's
    /// addForce does: two 1/120 frames with a push each move a rod as one 1/60 frame with both pushes. Before, a frame's push
    /// acted only over that frame's own substep time.</summary>
    [Test]
    public void AForceWaitsForTheNextSubstep()
    {
        var at120 = Rod(MathF.PI, MathF.PI, 0, 0, 0);
        Hold(at120, 120, 1f / 120, new Vector3(0, 500, 0));
        var at60 = Rod(MathF.PI, MathF.PI, 0, 0, 0);
        Hold(at60, 60, 1f / 60, new Vector3(0, 1000, 0));
        Assert.That(at60.Tip(1).Y, Is.GreaterThan(5), "the push moves the rod");
        Assert.That(Vector3.Distance(at120.Tip(1), at60.Tip(1)), Is.LessThan(0.05f));
    }

    /// <summary>The cape gust is the client's strength × frame time × (1 - cos(2π·elapsed/period)), so a 28 fps frame pushes
    /// 60/28 times as hard as a 60 fps one (equipmodelforceapplier.cpp:182). Before, every frame pushed strength/60.</summary>
    [Test]
    public void TheCapeGustScalesWithTheFrameTime()
    {
        Assert.That(PhysXChainSim.WindGust(1500, 1f / 28, 0.35f, 0.7f), Is.EqualTo(2 * 1500f / 28).Within(1e-3f));
        Assert.That(PhysXChainSim.WindGust(1500, 1f / 60, 0.35f, 0.7f), Is.EqualTo(2 * 1500f / 60).Within(1e-3f));
        Assert.That(PhysXChainSim.WindGust(1500, 1f / 60, 0, 0.7f), Is.EqualTo(0).Within(1e-4f));
    }

    /// <summary>A hitch's frame time counts in the gust only up to the eight substeps the scene steps (8/60 s): a 10 s frame
    /// pushes as an 8/60 one, and a frame time that is not a positive number pushes nothing. The client multiplies the whole
    /// frame time in (equipmodelforceapplier.cpp:182) while PhysXSceneData::Simulate drops the time past eight substeps, so a
    /// 10 s hitch put a 75-times gust on those eight substeps and threw the cape about for half a second.</summary>
    [Test]
    public void AHitchsGustIsCutToTheStepsTheSceneTakes()
    {
        float most = PhysXChainSim.WindGust(1500, PhysXChainSim.MaxSteps * PhysXChainSim.MaxStep, 0.35f, 0.7f);
        Assert.That(most, Is.EqualTo(2 * 1500f * 8 / 60).Within(1e-2f));
        Assert.That(PhysXChainSim.WindGust(1500, 10, 0.35f, 0.7f), Is.EqualTo(most));
        Assert.That(PhysXChainSim.WindGust(1500, float.PositiveInfinity, 0.35f, 0.7f), Is.EqualTo(most));
        Assert.That(PhysXChainSim.WindGust(1500, float.NaN, 0.35f, 0.7f), Is.EqualTo(0));
        Assert.That(PhysXChainSim.WindGust(1500, -1f / 60, 0.35f, 0.7f), Is.EqualTo(0));
        Assert.That(PhysXChainSim.WindGust(1500, 0, 0.35f, 0.7f), Is.EqualTo(0));
    }

    /// <summary>The wind wakes a sleeping chain before the substep, as addForce with wakeup true does
    /// (equipmodelforceapplier.cpp:218): a rod asleep on a still root moves in its first gust's frame. Before, the step was
    /// skipped while the chain still slept and that frame's gust was lost.</summary>
    [Test]
    public void TheWindWakesASleepingChainBeforeTheStep()
    {
        var sim = Rod(160 * Deg, 160 * Deg, 0, 5, 5);
        Hold(sim, 180, 1f / 60);
        Assert.That(sim.Asleep, Is.True, "a still root: the rod sleeps");
        var before = sim.Tip(1);
        Hold(sim, 1, 1f / 60, new Vector3(0, 5000, 0));
        TestContext.Out.WriteLine($"first gust frame: tip moved {Vector3.Distance(sim.Tip(1), before):F4}");
        Assert.That(sim.Asleep, Is.False);
        Assert.That(sim.Tip(1).Y - before.Y, Is.GreaterThan(1), "the first gust moves it");
    }

    /// <summary>A kinematic parent's lever arm to the joint is its anchor turned by its pose this substep: a free rod (no
    /// swing or twist limit) hung on the root's own origin (no anchor offset) is carried the same by a root that moves 200 units and by one that moves 200
    /// units and turns 90°, since a turn about the joint point moves that point nowhere. Before, the arm ran from the root's
    /// new origin to the joint's old place, and the turn threw the rod sideways.</summary>
    [Test]
    public void ARootsTurnAboutTheJointDoesNotThrowTheChain()
    {
        Vector3 TipAfter(Quaternion turn)
        {
            var sim = Rod(MathF.PI, MathF.PI, 0, 0, 0, freeTwist: true);
            Hold(sim, 180, 1f / 60);
            var root = new Vector3(200, 0, 0);
            sim.SetKinematic(0, root, turn);
            sim.Simulate(1f / 60, new Vector3(0, 0, PhysXChainSim.ItemSceneGravity), Vector3.Zero);
            for (int k = 0; k < 3; k++)
            {
                sim.SetKinematic(0, root, turn);
                sim.Simulate(1f / 60, new Vector3(0, 0, PhysXChainSim.ItemSceneGravity), Vector3.Zero);
            }
            return sim.Tip(1) - root;
        }
        var moved = TipAfter(Quaternion.Identity);
        var turned = TipAfter(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2));
        TestContext.Out.WriteLine($"tip from the root: moved {moved}, moved and turned {turned}");
        Assert.That(Vector3.Distance(moved, turned), Is.LessThan(0.5f));
    }

    /// <summary>Each hull of a body counts with its own volume whichever way its faces wind: two 2-unit cubes 4 units apart,
    /// one wound outward and one inward, weigh as two outward ones (centre between them, the inertia of both about it).
    /// Before, the signed volumes were summed across the hulls, and the opposite windings cancelled.</summary>
    [Test]
    public void EachHullCountsWhicheverWayItWinds()
    {
        int[] outward = [0, 4, 6, 0, 6, 2, 1, 3, 7, 1, 7, 5, 0, 1, 5, 0, 5, 4, 2, 6, 7, 2, 7, 3, 0, 2, 3, 0, 3, 1, 4, 5, 7, 4, 7, 6];
        var inward = new int[outward.Length];
        for (int t = 0; t < outward.Length; t += 3) (inward[t], inward[t + 1], inward[t + 2]) = (outward[t], outward[t + 2], outward[t + 1]);
        Vector3[] Cube(float x0)
        {
            var p = new Vector3[8];
            for (int k = 0; k < 8; k++) p[k] = new Vector3(x0 + 2 * (k & 1), 2 * ((k >> 1) & 1), 2 * ((k >> 2) & 1));
            return p;
        }
        Assert.That(PhysXChain.HullMass([(Cube(0), outward)], out var one, out var oneDiag, out _), Is.True);
        Assert.That(Vector3.Distance(one, new Vector3(1, 1, 1)), Is.LessThan(1e-5f));
        Assert.That(Vector3.Distance(oneDiag, new Vector3(8f / 12)), Is.LessThan(1e-5f));
        Assert.That(PhysXChain.HullMass([(Cube(0), outward), (Cube(4), inward)], out var com, out var diag, out var off), Is.True,
            "the hulls hold volume");
        TestContext.Out.WriteLine($"com {com} diag {diag} off {off}");
        Assert.That(Vector3.Distance(com, new Vector3(3, 1, 1)), Is.LessThan(1e-4f));
        Assert.That(Vector3.Distance(diag, new Vector3(8f / 12, 8f / 12 + 4, 8f / 12 + 4)), Is.LessThan(1e-4f));
        Assert.That(off.Length(), Is.LessThan(1e-4f));
    }

    /// <summary>A scale that is not a positive number is ignored, so the chain keeps its last good one and stays finite.</summary>
    [Test]
    public void ABadScaleIsIgnored()
    {
        var sim = Rod(MathF.PI, MathF.PI, 0, 0, 0);
        sim.Scale = 0;
        Hold(sim, 30, 1f / 60);
        sim.Scale = float.NaN;
        Hold(sim, 30, 1f / 60);
        Assert.That(sim.Scale, Is.EqualTo(1));
        var tip = sim.Tip(1);
        Assert.That(float.IsFinite(tip.X) && float.IsFinite(tip.Y) && float.IsFinite(tip.Z), Is.True, $"tip {tip}");
    }

    /// <summary>A kinematic move keeps a chain awake, and a sleeping chain stays where it is until one: on the SDK 2.8.4 a rod
    /// on a root that creeps 0.001 units a frame stays awake through the creep and sleeps the frame it stops, and when the root
    /// then runs at 5 units a frame the rod, woken with no speed, swings back 70° in five frames. Before, a sleeping chain rode
    /// its root and set off with it.</summary>
    [Test]
    public void ARootMoveWakesTheChainAndItTrails()
    {
        var sim = Rod(160 * Deg, 160 * Deg, 0, 5, 5);
        Hold(sim, 180, 1f / 60);
        Assert.That(sim.Asleep, Is.True, "a still root: the rod sleeps");
        var root = Vector3.Zero;
        for (int k = 0; k < 60; k++)
        {
            root.X += 0.001f;
            Hold(sim, 1, 1f / 60, root: root);
            Assert.That(sim.Asleep, Is.False, "a creeping root keeps it awake");
        }
        Hold(sim, 1, 1f / 60, root: root);
        Assert.That(sim.Asleep, Is.True, "it sleeps the frame the root stops");
        for (int k = 0; k < 5; k++)
        {
            root.X += 5;
            Hold(sim, 1, 1f / 60, root: root);
        }
        var dir = Vector3.Normalize(sim.Tip(1) - sim.Pivot(1));
        float back = MathF.Acos(Math.Clamp(-dir.Z, -1, 1)) / Deg;
        TestContext.Out.WriteLine($"swung back {back:F1}° (SDK 70)");
        Assert.That(dir.X, Is.LessThan(0), "behind the root");
        Assert.That(back, Is.EqualTo(70).Within(5));
    }

    /// <summary>A worn chain's kinematic root is driven as the client's: every worn source is a NiPhysXDynamicSrc with
    /// Interpolate 0, whose UpdateToActors moves a kinematic actor with moveGlobalPose to the latest sampled pose
    /// (NiPhysXDynamicSrc.cpp:50-80; setGlobalPose only on a forced update, ours <see cref="PhysXChainSim.Reset"/>), pushed
    /// once before NiPhysXScene::Simulate's fixed substeps (NiPhysXScene.cpp:307-360), and the SDK carries the kinematic
    /// body from its last pose to the target across them. The Royal Cape on a root that runs 350 units/s along +y at
    /// 28 fps: the leaf tips' mean place over the run (2.5-4 s, from the root's pivot) is the SDK 2.8.4's on the same input
    /// (leaf 6 (-37.84, -48.58, -14.15), leaf 10 (-34.65, -43.65, -42.19)). Before, a root that jumped to its target in the
    /// first substep left the tips 14.7 units off.</summary>
    [Test]
    [GameData]
    public void ACapeRootIsDrivenAcrossTheSubstepsAsTheSdks()
    {
        var (packs, spec) = NifEnv.Open();
        var (md, chain) = Load(packs, spec, "11800018_m_mtknightmantle.nif");
        var sim = AtRest(md, chain);
        int n = chain.Bodies.Length;
        var kpos = new Vector3[n];
        var krot = new Quaternion[n];
        for (int i = 0; i < n; i++)
            if (chain.Bodies[i].Kinematic) { kpos[i] = sim.Pivot(i); krot[i] = sim.NodeRotation(i); }
        Assert.That(n, Is.EqualTo(11), "the Royal Cape's chain");
        Assert.That(chain.Bodies[6].Kinematic || chain.Bodies[10].Kinematic, Is.False);
        const float fps = 28, dt = 1 / fps;
        var gravity = new Vector3(0, 0, PhysXChainSim.ItemSceneGravity);
        var off = Vector3.Zero;
        Vector3 sum6 = Vector3.Zero, sum10 = Vector3.Zero;
        int count = 0;
        for (int f = 0; f < (int)(4 * fps); f++)
        {
            float t = f * dt;
            if (t >= 2) off += Vector3.UnitY * (350 * dt);
            for (int i = 0; i < n; i++)
                if (chain.Bodies[i].Kinematic) sim.SetKinematic(i, kpos[i] + off, krot[i]);
            sim.Simulate(dt, gravity, Vector3.Zero);
            if (f < (int)(2.5f * fps)) continue;
            sum6 += sim.Tip(6) - sim.Pivot(0);
            sum10 += sim.Tip(10) - sim.Pivot(0);
            count++;
        }
        var m6 = sum6 / count;
        var m10 = sum10 / count;
        TestContext.Out.WriteLine($"run mean leaf 6 {m6}, leaf 10 {m10} (SDK (-37.84, -48.58, -14.15), (-34.65, -43.65, -42.19))");
        Assert.That(Vector3.Distance(m6, new Vector3(-37.84f, -48.58f, -14.15f)), Is.LessThan(1.5f), "leaf 6");
        Assert.That(Vector3.Distance(m10, new Vector3(-34.65f, -43.65f, -42.19f)), Is.LessThan(1.5f), "leaf 10");
    }

    /// <summary>A standing cape sways in the wind as the client's: EquipModelWindApplier::OnTick's gust, strength × frame time
    /// × (1 - cos), added to every dynamic actor once a frame with wakeup true (equipmodelforceapplier.cpp:182, :218), keeps
    /// the Royal Cape swinging, and at 28 fps it blows 60/28 times as hard per substep as at 60 fps. Over 2-8 s on a still root
    /// the leaf tips' mean place (from the root's pivot) and their sway (the sd of the tip, all axes) are the SDK 2.8.4's on
    /// the same input: at 60 fps leaf 6 (-45.64, -43.34, -11.48) sd 1.78, leaf 10 (-38.15, -35.34, -45.22) sd 1.95; at 28 fps
    /// leaf 6 (-50.14, -40.33, -7.68) sd 3.12, leaf 10 (-42.05, -30.92, -44.24) sd 3.56. A gust of strength/60 a frame
    /// whatever the frame time leaves the 28 fps leaf tips 6.4 units off and swaying 0.6 as far.</summary>
    [Test]
    [GameData]
    public void AStandingCapeSwaysInTheWindAsTheSdksAt60And28Fps()
    {
        var (packs, spec) = NifEnv.Open();
        var (md, chain) = Load(packs, spec, "11800018_m_mtknightmantle.nif");
        (Vector3 Mean6, float Sd6, Vector3 Mean10, float Sd10) Sway(float fps)
        {
            var sim = AtRest(md, chain);
            var gravity = new Vector3(0, 0, PhysXChainSim.ItemSceneGravity);
            var rnd = new Random(7);
            float dt = 1 / fps, elapsed = 0, period = 0;
            Vector3 s6 = Vector3.Zero, s10 = Vector3.Zero, q6 = Vector3.Zero, q10 = Vector3.Zero;
            int count = 0;
            for (int f = 0; f < (int)(8 * fps); f++)
            {
                if (!(elapsed < period)) { period = 0.7f + 0.4f * ((float)rnd.NextDouble() - 0.5f); elapsed = 0; }
                float gust = PhysXChainSim.WindGust(1500, dt, elapsed, period);
                elapsed += dt;
                sim.Simulate(dt, gravity, new Vector3(0, gust * 100, 0));   // the wind along the wearer's +y, PhysX to world 100
                if (f < (int)(2 * fps)) continue;
                Assert.That(sim.Asleep, Is.False, "the wind keeps the cape awake");
                var a = sim.Tip(6) - sim.Pivot(0);
                var b = sim.Tip(10) - sim.Pivot(0);
                s6 += a; q6 += a * a; s10 += b; q10 += b * b;
                count++;
            }
            Vector3 m6 = s6 / count, m10 = s10 / count;
            float Sd(Vector3 q, Vector3 m) { var v = q / count - m * m; return MathF.Sqrt(MathF.Max(v.X + v.Y + v.Z, 0)); }
            return (m6, Sd(q6, m6), m10, Sd(q10, m10));
        }
        void Check(float fps, Vector3 m6, float sd6, Vector3 m10, float sd10)
        {
            var r = Sway(fps);
            TestContext.Out.WriteLine($"{fps} fps: leaf 6 {r.Mean6} sd {r.Sd6:F3}, leaf 10 {r.Mean10} sd {r.Sd10:F3}");
            Assert.That(Vector3.Distance(r.Mean6, m6), Is.LessThan(1f), $"{fps} fps leaf 6 place");
            Assert.That(Vector3.Distance(r.Mean10, m10), Is.LessThan(1f), $"{fps} fps leaf 10 place");
            Assert.That(r.Sd6, Is.EqualTo(sd6).Within(12).Percent, $"{fps} fps leaf 6 sway");
            Assert.That(r.Sd10, Is.EqualTo(sd10).Within(12).Percent, $"{fps} fps leaf 10 sway");
        }
        Check(60, new Vector3(-45.64f, -43.34f, -11.48f), 1.784f, new Vector3(-38.15f, -35.34f, -45.22f), 1.953f);
        Check(28, new Vector3(-50.14f, -40.33f, -7.68f), 3.12f, new Vector3(-42.05f, -30.92f, -44.24f), 3.558f);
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

    /// <summary>A running wearer's cape trails because the attach point leans forward, not because of the run's speed or bob.
    /// The client's Royal Cape 11800018 attach frame (the cape draw's skinning palette, slot 0 = MT_Point01) pitches its
    /// forward axis about +6..+16° at rest and -14..-22° in a run (about 290 units/s), and its hem bone L05 rides 48 back /
    /// -26 up from Bone01_ in the run against 42 / -37 at rest. This chain, driven by those poses at the client's frame
    /// time, reproduces the client's skinned vertices within 3-6 units; with the lean taken out it hangs at rest height
    /// through the run. So the drive must carry the attach bone's rotation, not only its position.</summary>
    [Test]
    [GameData]
    public void ARunningWearersLeanIsWhatTrailsTheCape()
    {
        var (packs, spec) = NifEnv.Open();
        var (md, chain) = Load(packs, spec, "11800018_m_mtknightmantle.nif");
        Assert.That(chain.Bodies[0].Kinematic && !chain.Bodies[6].Kinematic, Is.True, "Bone01_ is driven, L05 swings");
        // the hem's height below Bone01_, averaged over 0.3-1.5 s of a run along +x at 300 units/s, at 28 fps with the gust
        // along -x (the wind blows the cape back from the wearer's facing)
        float Run(float pitchDeg)
        {
            float p = pitchDeg * MathF.PI / 180;
            // the attach frame: x up, y the facing, z to the side; the pitch tips the facing up (+) or down (-)
            var rot = new[] { -(double)MathF.Sin(p), MathF.Cos(p), 0, 0, 0, 1, MathF.Cos(p), MathF.Sin(p), 0 };
            var sim = new PhysXChainSim(chain);
            var gravity = new Vector3(0, 0, PhysXChainSim.ItemSceneGravity);
            const float dt = 1f / 28, period = 0.7f;
            float elapsed = 0, sum = 0;
            int count = 0;
            for (int f = 0; f <= 3 * 28; f++)
            {
                var a = new Xform(new Vec3(f < 28 ? 0 : (f - 28) * dt * 300, 0, 0), rot, 1);
                for (int i = 0; i < chain.Bodies.Length; i++)
                    if (chain.Bodies[i].Kinematic)
                    {
                        var w = a.Compose(md.Bones[chain.Bodies[i].Bone].World);
                        sim.SetKinematic(i, V(w.T), Q(w.Rotation));
                    }
                if (f == 0) { sim.Reset(); continue; }
                if (!(elapsed < period)) elapsed = 0;
                float gust = PhysXChainSim.WindGust(1500, dt, elapsed, period);
                elapsed += dt;
                sim.Simulate(dt, gravity, new Vector3(-gust * 100, 0, 0));
                float t = (f - 28) * dt;
                if (t < 0.3f || t > 1.5f) continue;
                sum += sim.NodeOrigin(6).Z - sim.NodeOrigin(0).Z;
                count++;
            }
            return sum / count;
        }
        float leaning = Run(-17.5f), upright = Run(11);
        TestContext.Out.WriteLine($"hem below Bone01_ in the run: leaning {leaning:F1}, upright {upright:F1}");
        // here -31 and -43: the frame is the client's pitch alone, without its roll and step-to-step sway
        Assert.That(leaning, Is.GreaterThan(-35f), "leaning forward the hem rides up behind (client about -26)");
        Assert.That(upright, Is.LessThan(-38f), "upright it hangs as at rest (client about -37)");
        Assert.That(leaning - upright, Is.GreaterThan(8f));
    }
}
