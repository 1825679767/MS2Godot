using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Net.Replay;
using Ms2Godot.Movement;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Mount walk/swim gait animation speed (StateWalk::vfunc_9 @0x141800580 statewalk.cpp:337-372, StateSwim::vfunc_9
/// @0x1417fac90 stateswim.cpp:228-260, Ridee::vfunc_115 @0x141706490 ridee.cpp:862-865, Ridee::GetRunSpeed
/// @0x1417071d0 ridee.cpp:1029-1038) across KMS and GMS2 riding tables.
/// </summary>
[DataFixture]
public class MountGaitTests
{
    static readonly HashSet<int> NoRidingRowFiles = new() { 21000427 };

    [Test]
    public void MountWalkGaitScalesForBuffsSlowsWalkModeAndRunX()
    {
        // Typical mount: walk 1.0 m/s (100), run 5.5 m/s (550), runX 7.0 m/s (700)
        const float walk = 100f, run = 550f, runX = 700f;

        // Normal run at 100% mount speed -> 1.0x, RUN
        float normal = OwnMoveSpeed.MountWalkGait(run, run, walk, 1f, walkMode: false, walkRunX: false, out bool isRun);
        Assert.That(normal, Is.EqualTo(1f).Within(1e-5f));
        Assert.That(isRun, Is.True);

        // Speed buff (150% mount speed -> effective 825): 1 - (550 - 825) / (550 * 1.25) = 1.4x
        float buffed = OwnMoveSpeed.MountWalkGait(run * 1.5f, run, walk, 1f, walkMode: false, walkRunX: false, out isRun);
        Assert.That(buffed, Is.EqualTo(1.4f).Within(1e-5f));
        Assert.That(isRun, Is.True);

        // Slow debuff (50% mount speed -> effective 275): 1 - (550 - 275) / (550 * 1.65) = 0.69697x
        float slowed = OwnMoveSpeed.MountWalkGait(run * 0.5f, run, walk, 1f, walkMode: false, walkRunX: false, out isRun);
        Assert.That(slowed, Is.EqualTo(1f - 275f / (550f * 1.65f)).Within(1e-5f));
        Assert.That(isRun, Is.True);

        // Severe slow (20% mount speed -> effective 110 < (100+550)/2.5 = 260): switches to WALK gait
        float heavySlow = OwnMoveSpeed.MountWalkGait(run * 0.2f, run, walk, 1f, walkMode: false, walkRunX: false, out isRun);
        Assert.That(isRun, Is.False);
        Assert.That(heavySlow, Is.EqualTo(1f - (walk - 110f) / (walk * 1.35f)).Within(1e-5f));

        // WalkMode at 100% mount speed -> effective 100 == walk -> 1.0x, WALK
        float walking = OwnMoveSpeed.MountWalkGait(walk, run, walk, 1f, walkMode: true, walkRunX: false, out isRun);
        Assert.That(walking, Is.EqualTo(1f).Within(1e-5f));
        Assert.That(isRun, Is.False);

        // WalkMode with 50% slow -> effective 50 < walk -> 1 - 50 / 85 = 0.41176x, WALK
        float slowWalk = OwnMoveSpeed.MountWalkGait(walk * 0.5f, run, walk, 1f, walkMode: true, walkRunX: false, out isRun);
        Assert.That(slowWalk, Is.EqualTo(1f - 50f / 85f).Within(1e-5f));
        Assert.That(isRun, Is.False);

        // RunX (700 vs run 550) -> 1 - (550 - 700) / (550 * 1.25) = 1.21818x
        float sprint = OwnMoveSpeed.MountWalkGait(runX, run, walk, 1f, walkMode: false, walkRunX: true, out isRun);
        Assert.That(sprint, Is.EqualTo(1f + 150f / (550f * 1.25f)).Within(1e-5f));
        Assert.That(isRun, Is.True);

        // Rider scale rate multiplies the gait rate (Ridee::vfunc_115 -> PC::vfunc_115, ridee.cpp:862-865)
        float scaled = OwnMoveSpeed.MountWalkGait(run, run, walk, 0.75f, walkMode: false, walkRunX: false, out _);
        Assert.That(scaled, Is.EqualTo(0.75f).Within(1e-5f));
    }

    [Test]
    public void MountSwimGaitMatchesClientFormula()
    {
        // Water-runner uses rowRunSpeed (stateswim.cpp:238)
        float wrBuff = OwnMoveSpeed.MountSwimGait(550f * 1.5f, 550f, 350f, 100f, 1f, waterRunner: true);
        Assert.That(wrBuff, Is.EqualTo(1.4f).Within(1e-5f));

        // Swimming mount uses swimSpeed (stateswim.cpp:257)
        float swBuff = OwnMoveSpeed.MountSwimGait(350f * 1.5f, 550f, 350f, 100f, 1f, waterRunner: false);
        Assert.That(swBuff, Is.EqualTo(1.4f).Within(1e-5f));
        // 60% slow (210 > (100+350)/2.5 = 180): run-branch slow formula 1 - (350 - 210) / (350 * 1.65)
        float swSlow = OwnMoveSpeed.MountSwimGait(350f * 0.6f, 550f, 350f, 100f, 1f, waterRunner: false);
        Assert.That(swSlow, Is.EqualTo(1f - (350f - 210f) / (350f * 1.65f)).Within(1e-5f));
        // 50% slow (175 < 180): walk-branch transition formula 1 - (100 - 175) / (100 * 1.35)
        float swHeavySlow = OwnMoveSpeed.MountSwimGait(350f * 0.5f, 550f, 350f, 100f, 1f, waterRunner: false);
        Assert.That(swHeavySlow, Is.EqualTo(1f - (100f - 175f) / (100f * 1.35f)).Within(1e-5f));
    }

    [Test]
    public void MountGaitZeroWalkSpeedUnderSlowGuardsNonFiniteDivision()
    {
        // PC::vfunc_115 (pc.cpp:4362, 4379, 4388, 4405): _finite(fRate) ? fRate : 1.0f
        // Zero WalkSpeed (c == 0) with 20% effective speed enters a < (c + b) / 2.5f and divides by c * 1.35f == 0
        float rate = OwnMoveSpeed.MountWalkGait(550f * 0.2f, 550f, 0f, 1f, walkMode: false, walkRunX: false, out bool isRun);
        Assert.That(isRun, Is.False);
        Assert.That(rate, Is.EqualTo(1f).Within(1e-5f));

        // With scale != 1, finite fallback 1f is still multiplied by scale
        float scaled = OwnMoveSpeed.MountWalkGait(550f * 0.2f, 550f, 0f, 1.25f, walkMode: false, walkRunX: false, out _);
        Assert.That(scaled, Is.EqualTo(1.25f).Within(1e-5f));
    }

    [Test]
    public void MountGaitAllocatesZeroBytes()
    {
        float sum = 0f;
        for (int i = 0; i < 100; i++)
            sum += OwnMoveSpeed.MountWalkGait(550f, 550f, 100f, 1f, (i & 1) != 0, false, out _);
        long bytes = Ms2Godot.Tests.Alloc.Least(() =>
        {
            for (int i = 0; i < 10000; i++)
            {
                sum += OwnMoveSpeed.MountWalkGait(550f * 1.5f, 550f, 100f, 1f, (i & 1) != 0, (i & 2) != 0, out _);
                sum += OwnMoveSpeed.MountSwimGait(350f * 1.2f, 550f, 350f, 100f, 1f, (i & 1) != 0);
            }
        });
        Assert.That(bytes, Is.EqualTo(0), "bytes " + sum);
    }

    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    [GameData]
    public void EveryMountRowProducesFinitePositiveGaitRatesAndGroup1001Actions(string env)
    {
        using var packs = new PackSet(DataSets.DirOf(env));
        var actions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var ax = PackXml.Parse(packs.Read("Xml", "table/pcactiondata.xml"));
        foreach (var gid in new[] { "0", "1001" })
            foreach (var v in ax.Root?.Elements("group").FirstOrDefault(g => (string)g.Attribute("groupID") == gid)?.Elements("v") ?? Enumerable.Empty<XElement>())
                actions[(string)v.Attribute("type")] = ((string)v.Attribute("names") ?? "").Split(',')[0].Trim();

        TestContext.WriteLine($"{env} group 0+1001: RUN={actions.GetValueOrDefault("RUN")}, WALK={actions.GetValueOrDefault("WALK")}, WATER_SWIM={actions.GetValueOrDefault("WATER_SWIM")}");

        var ids = packs.List("Xml").Where(e => e.StartsWith("riding/") && e.Count(c => c == '/') == 1 && e.EndsWith(".xml"))
            .Select(e => int.TryParse(e[7..^4], out var id) ? id : -1).Where(id => id > 0).OrderBy(id => id).ToList();
        int rows = 0, zeroWalk = 0, zeroRun = 0, zeroSwim = 0;
        foreach (int id in ids)
        {
            if (NoRidingRowFiles.Contains(id)) continue;
            if (!RideData.HasAvailableRow(packs, id) && PackXml.Parse(packs.Read("Xml", $"riding/{id:D8}.xml")).Root?.Elements("riding").Any() == true)
                continue;
            var d = RideData.Load(packs, id);
            rows++;
            if (d.WalkSpeed <= 0f) zeroWalk++;
            if (d.RunSpeed <= 0f) zeroRun++;
            if (d.SwimSpeed <= 0f) zeroSwim++;
            float w = d.WalkSpeed * 100f, r = d.RunSpeed * 100f, s = d.SwimSpeed * 100f;
            foreach (float mult in new[] { 0.0f, 0.2f, 0.5f, 1.0f, 1.5f })
            {
                float rw = OwnMoveSpeed.MountWalkGait(r * mult, r, w, 1f, false, false, out _);
                float ww = OwnMoveSpeed.MountWalkGait(w * mult, r, w, 1f, true, false, out _);
                float sw = OwnMoveSpeed.MountSwimGait(s * mult, r, s, w, 1f, false);
                Assert.That(float.IsFinite(rw) && rw > 0f, Is.True, $"{env} ride {id} run*{mult}: {rw}");
                Assert.That(float.IsFinite(ww) && ww > 0f, Is.True, $"{env} ride {id} walk*{mult}: {ww}");
                Assert.That(float.IsFinite(sw) && sw > 0f, Is.True, $"{env} ride {id} swim*{mult}: {sw}");
            }
        }
        TestContext.WriteLine($"{env}: {rows} mounts checked (zeroWalk={zeroWalk}, zeroRun={zeroRun}, zeroSwim={zeroSwim})");
        Assert.That(rows, Is.GreaterThan(400));
    }
}
