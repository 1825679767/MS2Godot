using System.Numerics;
using System.Text;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The fixed z rotation buff: &lt;Motion fixedZRotation&gt; (AdditionalLevelData::Load, additionalactionadditional.cpp:1115;
/// GMS2's MotionProperty), summed by AdditionalCliList::FUN_140972a00 (additionalcli_2.cpp:1098-1099: above 0, the last
/// enabled, unsuspended effect) and read by TryGetFixedZRotation (additionalcli_2.cpp:686-691: when not 0) at the end of
/// PCBase::vfunc_105 (pcbase.cpp:2823), so the cast's rotation is the buff's, whatever the move keys or the facing.
/// The data sweep reads every effect of MS2_DATA and MS2_GMS2_DATA.
/// </summary>
[DataFixture]
public class FixedZRotationTests
{
    static AdditionalLevelData Level(string motion) =>
        AdditionalLevelData.Load(XElement.Parse("<level level=\"1\"><Basic durationTick=\"1000\"/>" + motion + "</level>"), null);

    static BuffPacket Add(int key, uint id, byte enabled = 1) =>
        new(BuffPacket.Add, 5, key, 5, 0, new BuffState(0, 1000, id, 1, 1, enabled), 0);

    static CastRecord Record(string stateAttr = "", string kinds = "")
    {
        var doc = XDocument.Parse("<ms2><skill id=\"100\"><basic mainType=\"1\"><kinds " + kinds + "/><stateAttr " + stateAttr + "/></basic><level value=\"1\">"
            + "<motion sequenceName=\"A\"><attack point=\"Hit_01\"><range rangeType=\"box\" distance=\"200\" applyTarget=\"1\"/></attack>"
            + "</motion></level></skill></ms2>");
        var t = new SkillDataTable(() => new[] { doc }, (e, n, _) => e.Elements(n).ToList());
        var d = t.GetSkillData(100);
        return new CastRecord { Skill = d, Level = d.GetLevelData(1) };
    }

    [Test]
    public void TheLevelReadsFixedZRotationInBothForms()
    {
        Assert.That(Level("<Motion abnormalImmuneBreak=\"5\" fixedZRotation=\"90\"/>").FixedZRotation, Is.EqualTo(90f));
        Assert.That(Level("<Motion abnormalImmuneBreak=\"5\"/>").FixedZRotation, Is.EqualTo(0f), "0 without the attribute");
        Assert.That(Level("").FixedZRotation, Is.EqualTo(0f), "0 without a motion");
        var gms2 = AdditionalData.Load(AdditionalTable.FromGms2(8, XElement.Parse(
            "<ms2><level><BasicProperty level=\"1\"/><MotionProperty useFixedZRotation=\"1\" fixedZRotation=\"105\"/></level></ms2>")), _ => true);
        Assert.That(gms2.GetLevel(1).FixedZRotation, Is.EqualTo(105f));
    }

    [Test]
    public void TheListTakesAnEnabledUnsuspendedEffectsRotationAbove0()
    {
        var levels = new Dictionary<uint, AdditionalLevelData>
        {
            [1] = Level("<Motion fixedZRotation=\"90\"/>"), [2] = Level("<Motion fixedZRotation=\"-30\"/>"), [3] = Level("<Motion/>"),
        };
        var list = new AdditionalBuffList((id, _) => levels.GetValueOrDefault(id));
        list.Apply(Add(10, 3));
        list.Apply(Add(11, 2));
        Assert.That(list.FixedZRotation, Is.EqualTo(0f), "none, and a rotation below 0 is not summed");
        list.Apply(Add(12, 1, enabled: 0));
        Assert.That(list.FixedZRotation, Is.EqualTo(0f), "not enabled");
        list.Apply(new BuffPacket(BuffPacket.Modify, 5, 12, 5, BuffPacket.ModifyState, new BuffState(0, 1000, 1, 1, 1, 1), null));
        Assert.That(list.FixedZRotation, Is.EqualTo(90f));
        list.Buffs.Single(b => b.Key == 12).Suspended = true;
        Assert.That(list.FixedZRotation, Is.EqualTo(0f), "suspended");
        list.Buffs.Single(b => b.Key == 12).Suspended = false;
        list.Apply(new BuffPacket(BuffPacket.Remove, 5, 12, 5, 0, null, null));
        Assert.That(list.FixedZRotation, Is.EqualTo(0f), "removed");
    }

    [Test]
    public void TheBuffsRotationFixesEveryBodyRotation()
    {
        // PCBase::vfunc_21 (pcbase.cpp:930-936): the remote PC's rotation takes the fixed z of its list
        var levels = new Dictionary<uint, AdditionalLevelData> { [1] = Level("<Motion fixedZRotation=\"90\"/>"), [3] = Level("<Motion/>") };
        var list = new AdditionalBuffList((id, _) => levels.GetValueOrDefault(id));
        list.Apply(Add(10, 3));
        Assert.That(list.FixRotationZ(30f), Is.EqualTo(30f), "no fixed rotation: the given z");
        list.Apply(Add(11, 1));
        Assert.That(list.FixRotationZ(30f), Is.EqualTo(90f));
        Assert.That(list.FixRotationZ(270f), Is.EqualTo(90f));
        list.Apply(new BuffPacket(BuffPacket.Remove, 5, 11, 5, 0, null, null));
        Assert.That(list.FixRotationZ(270f), Is.EqualTo(270f), "removed");
    }

    [Test]
    public void TheBuffsRotationFixesTheCastAim()
    {
        var r = Record();
        SkillCast.Aim(r, new Vector3(1, 2, 3), 30, Vector3.Zero, null, false, 90f);
        Assert.That(r.Rotation, Is.EqualTo(new Vector3(0, 0, 90)), "no key held: the buff's, not the facing 30");
        SkillCast.Aim(r, new Vector3(1, 2, 3), 30, new Vector3(-1, 0, 0), null, false, 105f);
        Assert.That(r.Rotation, Is.EqualTo(new Vector3(0, 0, 105)), "a key held (yaw 270): the buff's");
        Assert.That(r.Direction.X, Is.EqualTo(-1f).Within(1e-6f), "the direction stays the move keys' (CalcMoveDirection)");
        Assert.That(r.Direction.Y, Is.EqualTo(0f).Within(1e-6f));
        SkillCast.Aim(r, new Vector3(1, 2, 3), 30, new Vector3(-1, 0, 0), null, false, 0f);
        Assert.That(r.Rotation.Z, Is.EqualTo(270f).Within(1e-4f), "0: no fixed rotation (TryGetFixedZRotation returns 0)");
        SkillCast.Aim(r, new Vector3(1, 2, 3), 30, Vector3.Zero, null, false, -45f);
        Assert.That(r.Rotation, Is.EqualTo(new Vector3(0, 0, -45)), "TryGetFixedZRotation gives any value but 0");
    }

    [Test]
    public void AContinueSkillCastAgainKeepsTheRunningAim()
    {
        // pcbase.cpp:2575-2591 keeps the running record's rotation and never reaches vfunc_105
        var running = Record("moveType=\"0\"", "continue=\"1\"");
        running.Rotation = new Vector3(0, 0, 200);
        running.Direction = new Vector3(0, 1, 0);
        var r = Record("moveType=\"0\"", "continue=\"1\"");
        Assert.That(r.Skill.Continue, Is.True);
        SkillCast.Aim(r, Vector3.Zero, 30, Vector3.Zero, running, false, 90f);
        Assert.That(r.Rotation, Is.EqualTo(new Vector3(0, 0, 200)));
    }

    /// <summary>
    /// Every effect level whose motion has a fixedZRotation: the table reads the attribute's value, and with that effect on
    /// the owner's list a cast with no key held and one with a key held both aim at it. The levels are listed.
    /// </summary>
    [Test, GameData]
    public void EveryFixedZRotationLevelFixesTheCastAim()
    {
        using var packs = new PackSet(DataSets.Dir());
        var table = GameTables.NewAdditionalTable(packs);
        var marker = Encoding.UTF8.GetBytes("fixedZRotation");
        var want = new SortedDictionary<(uint Id, ushort Level), float>();
        var rows = packs.List("Xml").Where(n => n.StartsWith("additional/", StringComparison.OrdinalIgnoreCase) && n.IndexOf('/', 11) < 0).ToList();
        bool gms2 = rows.Count == 0;
        if (gms2)
            rows = packs.List("Xml").Where(n => n.StartsWith(AdditionalTable.Gms2Folder, StringComparison.OrdinalIgnoreCase)
                && n.IndexOf('/', AdditionalTable.Gms2Folder.Length) < 0 && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var n in rows)
        {
            var bytes = packs.Read("Xml", n);
            if (bytes.AsSpan().IndexOf(marker) < 0) continue;
            var root = GameStrings.Parse(bytes).Root;
            if (root == null) continue;
            if (gms2)
            {
                if (!uint.TryParse(Path.GetFileNameWithoutExtension(n), out var id)) continue;
                foreach (var l in root.Elements("level"))
                    if ((string)l.Element("MotionProperty")?.Attribute("fixedZRotation") is { } v)
                        want[(id, ushort.Parse((string)l.Element("BasicProperty")?.Attribute("level") ?? "1"))] = float.Parse(v, System.Globalization.CultureInfo.InvariantCulture);
            }
            else
                foreach (var e in root.Elements("additional"))
                    if (uint.TryParse((string)e.Attribute("id"), out var id))
                        foreach (var l in e.Elements("level"))
                            if ((string)l.Element("Motion")?.Attribute("fixedZRotation") is { } v)
                                want[(id, ushort.Parse((string)l.Attribute("level") ?? "1"))] = float.Parse(v, System.Globalization.CultureInfo.InvariantCulture);
        }
        TestContext.Progress.WriteLine($"fixed z rotation ({DataSets.Name}): {want.Count} levels: "
            + string.Join(", ", want.Select(kv => $"{kv.Key.Id}/{kv.Key.Level} = {kv.Value}")));
        Assert.That(want.Count, Is.GreaterThan(0), "levels with a fixedZRotation");
        var r = Record();
        int key = 1;
        foreach (var ((id, level), z) in want)
        {
            var lv = table.GetLevel(id, level);
            Assert.That(lv?.FixedZRotation, Is.EqualTo(z), $"{id}/{level} read");
            var list = new AdditionalBuffList((i, l) => table.GetLevel(i, l));
            list.Apply(new BuffPacket(BuffPacket.Add, 5, key++, 5, 0, new BuffState(0, 1000, id, level, 1, 1), 0));
            float sum = z > 0f ? z : 0f;
            Assert.That(list.FixedZRotation, Is.EqualTo(sum), $"{id}/{level} summed");
            SkillCast.Aim(r, Vector3.Zero, 33, Vector3.Zero, null, false, list.FixedZRotation);
            Assert.That(r.Rotation.Z, Is.EqualTo(sum != 0f ? sum : 33f), $"{id}/{level} no key held");
            SkillCast.Aim(r, Vector3.Zero, 33, new Vector3(0, 1, 0), null, false, list.FixedZRotation);
            Assert.That(r.Rotation.Z, Is.EqualTo(sum != 0f ? sum : 180f).Within(1e-4f), $"{id}/{level} a key held");
        }
    }
}
