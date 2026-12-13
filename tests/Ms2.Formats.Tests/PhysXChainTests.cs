using System.Numerics;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The NiPhysX chains of worn items (<see cref="PhysXChain"/>), which the client simulates in the field's PhysX scene and which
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

    /// <summary>A hanging chain on a root that starts running lags behind it, then settles back under it; a chain whose root
    /// stands still stays still. Before the solver the worn chain kept its rest pose whatever the body did.</summary>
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
        var gravity = new Vector3(0, 0, -4000);   // file space: z up
        var tip0 = sim.Tip(leaf) - rootPos;
        for (int k = 0; k < 60; k++) { sim.SetKinematic(root, rootPos, rootRot); sim.Simulate(1f / 60, gravity, Vector3.Zero); }
        var hung = sim.Tip(leaf) - sim.Pivot(root);
        for (int k = 0; k < 120; k++) { sim.SetKinematic(root, rootPos, rootRot); sim.Simulate(1f / 60, gravity, Vector3.Zero); }
        Assert.That(Vector3.Distance(sim.Tip(leaf) - sim.Pivot(root), hung), Is.LessThan(0.5f), "a still root: the chain comes to rest");
        Assert.That(tip0, Is.Not.EqualTo(hung), "gravity moves the rest pose");

        // run along +x at 350 units/s for half a second
        for (int k = 0; k < 30; k++)
        {
            rootPos += new Vector3(350f / 60, 0, 0);
            sim.SetKinematic(root, rootPos, rootRot);
            sim.Simulate(1f / 60, gravity, Vector3.Zero);
        }
        var running = sim.Tip(leaf) - sim.Pivot(root);
        Assert.That(running.X, Is.LessThan(hung.X - 1f), "the tail trails the run");
        for (int k = 0; k < 240; k++) { sim.SetKinematic(root, rootPos, rootRot); sim.Simulate(1f / 60, gravity, Vector3.Zero); }
        Assert.That(Vector3.Distance(sim.Tip(leaf) - sim.Pivot(root), hung), Is.LessThan(1f), "stopped: it settles back");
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
                sim.Simulate(1f / 144, new Vector3(0, 0, -4000), new Vector3(0, 100, 0));
            }
        });
        Assert.That(least, Is.Zero);
    }
}
