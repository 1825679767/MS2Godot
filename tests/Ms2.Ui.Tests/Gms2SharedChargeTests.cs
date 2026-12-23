using System.Text;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The skills that use another skill's charges. GMS2: &lt;stateAttr rechargeOriginSkillID&gt; (GetRechargeMaxCount @0x140464d60,
/// GetRechargeId @0x140464dd0, skilldata_gms2.cpp:217-240); KMS: rechargeShareOrigin (GetRechargeId @0x1407e9b90). The attribute is
/// read here from the files themselves, so the sweep holds for every row the data has.
/// </summary>
[DataFixture]
public class Gms2SharedChargeTests
{
    static XElement StateAttr(PackSet packs, uint id)
    {
        string path = JobTable.Gms2SkillFile(id);
        if (!packs.Exists("Xml", path)) return null;
        var raw = packs.Read("Xml", path);
        if (!Encoding.UTF8.GetString(raw).Contains("rechargeOriginSkillID")) return null;
        return GameStrings.Parse(raw).Descendants("stateAttr").FirstOrDefault(e => e.Attribute("rechargeOriginSkillID") != null);
    }

    static List<(SkillData Skill, SkillData Origin)> Shared()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var skills = GameTables.Shared(packs, "en").Skills.Skills;
        var found = new List<(SkillData, SkillData)>();
        foreach (var s in skills.Rows.ToList())
            if (StateAttr(packs, s.Id) is { } e && uint.TryParse((string)e.Attribute("rechargeOriginSkillID"), out uint origin) && origin != 0
                && skills.GetSkillData(origin) is { } o)
                found.Add((s, o));
        return found;
    }

    [Test, GameData]
    public void EverySkillThatNamesAnOriginUsesTheOriginsCharges()
    {
        var tables = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en").Skills;
        var rows = Shared();
        TestContext.Progress.WriteLine($"rechargeOriginSkillID ({DataSets.Name}): {string.Join(", ", rows.Select(r => $"{r.Skill.Id}->{r.Origin.Id}"))}");
        if (DataSets.HoldsKmsData) { Assert.That(rows, Is.Empty); return; }
        Assert.That(rows.Select(r => r.Skill.Id), Is.EquivalentTo(new uint[] { 10700272, 10700273, 10700274 }));
        Assert.Multiple(() =>
        {
            foreach (var (skill, origin) in rows)
            {
                string at = $"skill {skill.Id}";
                int max = (int)origin.RechargeMaxCount;
                Assert.That((int)skill.RechargeMaxCount, Is.EqualTo(max), at);
                var c = new SkillCooltimes(tables.GetSkillData);
                var w = new SlotWorld { Tables = tables, Jobs = new JobSystem(tables), Field = new SlotField(), RechargeRemain = c.RechargeRemain };
                (int, int) Left() => (SkillSlotState.RechargeRemainingOf(w, skill.Id), SkillSlotState.RechargeRemainingOf(w, origin.Id));

                // use: either skill's cast takes one of the same charges, and the time between two uses is one time
                c.OnRechargeSkillUsed(skill, 1000);
                Assert.That(Left(), Is.EqualTo((max - 1, max - 1)), $"{at}: used");
                Assert.That(c.RechargeTick(origin), Is.EqualTo(1000u), $"{at}: the tick of the use");
                c.OnRechargeSkillUsed(origin, 2000);
                Assert.That(Left(), Is.EqualTo((max - 2, max - 2)), $"{at}: the origin used");
                for (int i = 2; i < max; i++) c.OnRechargeSkillUsed(i % 2 == 0 ? skill : origin, 3000);
                Assert.That(Left(), Is.EqualTo((0, 0)), $"{at}: all used");
                Assert.That((c.CanUseRechargeSkill(skill, 90000), c.CanUseRechargeSkill(origin, 90000)), Is.EqualTo((false, false)), $"{at}: none left");

                // the server's cooldown packet: its key's low word is the cast skill, whichever of the two that is
                foreach (uint key in new[] { skill.Id, origin.Id })
                {
                    c.Apply(new SkillCooldown(new[] { new SkillCooldownEntry((long)(((ulong)skill.CooldownGroupId << 32) | key), 60000, 5) }), 50000);
                    Assert.That(Left(), Is.EqualTo((max - 5, max - 5)), $"{at}: the packet of {key}");
                    c.Refund(new RechargeRefund((int)key, 2, 0));
                    Assert.That(Left(), Is.EqualTo((max - 3, max - 3)), $"{at}: the refund of {key}");
                    c.Apply(new SkillUseFailed(0, 1, (int)key, 0, 0, 51000, 4f, 7));
                    Assert.That(Left(), Is.EqualTo((max - 7, max - 7)), $"{at}: the refused use of {key}");
                }

                // a job reset while the charges run
                c.ResetAll();
                Assert.That(Left(), Is.EqualTo((max, max)), $"{at}: reset");
            }
        });
    }

    [Test, GameData]
    public void TheKmsPairsKeepTheirOwnSharing()
    {
        if (!DataSets.HoldsKmsData) Assert.Pass("a rule of the KMS rows");
        var skills = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en").Skills.Skills;
        var shared = skills.Rows.Where(s => s.RechargeId != s.Id).Select(s => (s.Id, s.RechargeId)).OrderBy(p => p.Id).ToList();
        Assert.That(shared, Is.EqualTo(new[] { (10700272u, 10700271u), (10700274u, 10700273u) }));
    }

    /// <summary>The charges a server gives back (KMS 0x139) for every skill with charges of the data, the sharing ones too: the count and
    /// the cooldown are those of the charges the skill uses, whichever of the skills the packet names. Two packets in one frame both
    /// count, the floor holds, and a skill never cast (or not learned) owes nothing and gets nothing.</summary>
    [Test, GameData]
    public void ChargesGivenBackReachTheChargesASkillUses()
    {
        var tables = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en").Skills;
        var rows = tables.Skills.Rows.Where(s => s.RechargeMaxCount > 0).ToList();
        Assert.That(rows.Count(s => s.RechargeId != s.Id), Is.GreaterThan(0), "the data has sharing skills");
        Assert.Multiple(() =>
        {
            foreach (var s in rows)
            {
                string at = $"skill {s.Id} on the charges of {s.RechargeId}";
                if (tables.GetSkillData(s.RechargeId) is not { } origin) { Assert.Fail(at + ": no row"); continue; }
                Assert.That(origin.RechargeId, Is.EqualTo(origin.Id), at + ": one step");
                var c = new SkillCooltimes(tables.GetSkillData);
                (int, int) Used() => (c.RechargeUses(s), c.RechargeUses(origin));
                void Back(int count, int floor = 0) => c.GiveBack(new RechargeRefund((int)s.Id, count, floor));
                Back(1);
                Assert.That(Used(), Is.EqualTo((0, 0)), at + ": never cast");
                c.SetDuration(1000, s.RechargeId, 30f);
                c.SetRechargeUses(s.Id, 3);
                Back(1); Back(1);                                  // one frame: no Update between
                Assert.That((Used(), c.Remain(s.RechargeId, false, 2000) > 0), Is.EqualTo(((1, 1), true)), at + ": two packets, still cooling");
                Back(5, floor: 1);
                Assert.That(Used(), Is.EqualTo((1, 1)), at + ": the floor");
                Back(1);
                Assert.That((Used(), c.Remain(s.RechargeId, false, 2000)), Is.EqualTo(((0, 0), 0f)), at + ": none used, the cooldown is over");
            }
        });
    }

    static SkillDataTable Table(bool gms2) => new(() => new[] { XDocument.Parse("<ms2>"
        + "<skill id=\"1\"><basic><kinds type=\"0\"/><stateAttr rechargeMaxCount=\"4\"/></basic></skill>"
        + "<skill id=\"2\"><basic><kinds type=\"0\"/><stateAttr rechargeMaxCount=\"9\" rechargeOriginSkillID=\"1\"/></basic></skill>"
        + "<skill id=\"3\"><basic><kinds type=\"0\"/><stateAttr rechargeOriginSkillID=\"2\"/></basic></skill>"
        + "<skill id=\"4\"><basic><kinds type=\"0\"/><stateAttr rechargeMaxCount=\"5\" rechargeOriginSkillID=\"99\"/></basic></skill>"
        + "</ms2>") }, (e, n, _) => e.Elements(n).ToList(), gms2Rows: gms2);

    static (uint, uint) Charges(SkillDataTable t, uint id) => t.GetSkillData(id) is { } s ? (s.RechargeId, s.RechargeMaxCount) : default;

    [Test]
    public void TheOriginRowsOwnCountHolds()
    {
        var t = Table(true);
        Assert.That(Charges(t, 1), Is.EqualTo((1u, 4u)));
        Assert.That(Charges(t, 2), Is.EqualTo((1u, 4u)), "the origin's count, not its own 9");
        Assert.That(Charges(t, 3), Is.EqualTo((2u, 9u)), "one step only: the origin row's own count under the origin's id");
        Assert.That(Charges(t, 4), Is.EqualTo((4u, 5u)), "an origin without a row: its own charges");
    }

    [Test]
    public void AKmsRowDoesNotReadTheAttribute()
    {
        var t = Table(false);
        Assert.That(Charges(t, 2), Is.EqualTo((2u, 9u)));
        Assert.That(Charges(t, 3), Is.EqualTo((3u, 0u)));
    }
}
