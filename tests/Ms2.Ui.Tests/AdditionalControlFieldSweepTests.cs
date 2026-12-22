using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Every additional effect level of the data set against the client's reads of its control fields (AdditionalLevelData::Load,
/// additionalactionadditional.cpp:1086, :1103-1116): &lt;Motion stun stunAnimation confusionMove noFly skillUseDisable
/// skillUseDisableIDs&gt; and &lt;Basic itemSlotDisable&gt;. Each value in the data is read into the level, and a list holding the
/// level gives it back the way AdditionalCliList sums it (FUN_140972a00, additionalcli_2.cpp:1058-1110) or enters the stun
/// (FUN_1409713b0, :786-833). Every stun value is one StateStun knows (StateStun::vfunc_4, statestun.cpp:77-113: 1-8 and 99).
/// The KMS rows are additional/*.xml; the GMS2 rows are additionaleffect/&lt;id&gt;.xml, read as the KMS row
/// (<see cref="AdditionalTable.FromGms2"/>).
/// </summary>
[DataFixture]
public class AdditionalControlFieldSweepTests
{
    /// <summary>The stun values FUN_1409713b0 / StateStun::vfunc_4 give a sub of their own (statestun.cpp:77-113).</summary>
    static readonly uint[] KnownStuns = { 1, 2, 3, 4, 5, 6, 7, 8, 99 };

    internal static IEnumerable<XElement> Rows(Ms2.Formats.Pack.PackSet packs)
    {
        var names = packs.List("Xml");
        bool kms = false;
        foreach (var n in names.Where(n => n.StartsWith("additional/", StringComparison.OrdinalIgnoreCase) && n.IndexOf('/', 11) < 0
                                           && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).OrderBy(n => n, StringComparer.Ordinal))
            foreach (var e in GameStrings.Parse(packs.Read("Xml", n)).Root?.Elements("additional") ?? Enumerable.Empty<XElement>())
            {
                kms = true;
                yield return e;
            }
        if (kms) yield break;
        foreach (var n in names.Where(n => AdditionalTable.IsGms2File(n) && n.IndexOf('/', AdditionalTable.Gms2Folder.Length) < 0
                                           && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).OrderBy(n => n, StringComparer.Ordinal))
            if (uint.TryParse(Path.GetFileNameWithoutExtension(n), NumberStyles.None, CultureInfo.InvariantCulture, out uint id)
                && GameStrings.Parse(packs.Read("Xml", n)).Root is { } root)
                yield return AdditionalTable.FromGms2(id, root);
    }

    static uint U(XElement e, string name) =>
        e != null && (string)e.Attribute(name) is { } s && s.Trim().Length > 0 ? uint.Parse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture) : 0;

    static uint[] Ids(XElement e, string name) =>
        e != null && (string)e.Attribute(name) is { } s && s.Trim().Length > 0
            ? s.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(p => uint.Parse(p.Trim(), CultureInfo.InvariantCulture)).Distinct().OrderBy(v => v).ToArray()
            : null;

    /// <summary>
    /// The one &lt;Motion&gt; field the level data does not hold: ignoreCollisionGroups (additionalactionadditional.cpp:1110,
    /// summed at additionalcli_2.cpp:744-756) would leave groups out of a player's move (pcbase.cpp:1771). No row of either
    /// data set names a group, so the player's move asks no buff. A row that does fails here.
    /// </summary>
    [Test]
    [GameData]
    public void NoEffectTakesACollisionGroupOutOfTheMove()
    {
        int levels = 0;
        var named = new List<string>();
        foreach (var row in Rows(TestData.Packs(DataSets.Dir())))
            foreach (var level in row.Elements("level"))
            {
                levels++;
                var groups = ((string)level.Element("Motion")?.Attribute("ignoreCollisionGroups") ?? "").Trim();
                if (groups.Length != 0 && groups != "0") named.Add($"effect {(string)row.Attribute("id")}: {groups}");
            }
        Assert.That(levels, Is.GreaterThan(1000));
        Assert.That(named, Is.Empty, string.Join("\n", named.Take(20)));
    }

    [Test]
    [GameData]
    public void EveryControlFieldIsReadAndHeld()
    {
        var packs = TestData.Packs(DataSets.Dir());
        int rows = 0, levels = 0, stuns = 0, animations = 0, confusions = 0, noFlies = 0, masks = 0, idLists = 0, slots = 0;
        var stunValues = new SortedDictionary<uint, int>();
        var wrong = new List<string>();
        foreach (var row in Rows(packs))
        {
            var d = AdditionalData.Load(row, _ => true);
            if (d == null) continue;
            rows++;
            var raws = row.Elements("level").ToList();
            Assert.That(d.Levels.Count, Is.EqualTo(raws.Count), $"effect {d.Id}: every level read");
            for (int i = 0; i < raws.Count; i++)
            {
                var raw = raws[i];
                var lv = d.Levels[i];
                levels++;
                var motion = raw.Element("Motion");
                var basic = raw.Element("Basic");
                string at = $"effect {d.Id} level {lv.Level}";
                uint stun = U(motion, "stun"), confusion = U(motion, "confusionMove"), noFly = U(motion, "noFly");
                uint mask = U(motion, "skillUseDisable"), slot = U(basic, "itemSlotDisable");
                uint[] ids = Ids(motion, "skillUseDisableIDs");
                string animation = (string)motion?.Attribute("stunAnimation") ?? "";

                // the level holds what the data says
                if (lv.Stun != stun) wrong.Add($"{at}: stun {lv.Stun}, data {stun}");
                if (lv.StunAnimation != animation) wrong.Add($"{at}: stunAnimation '{lv.StunAnimation}', data '{animation}'");
                if ((uint)lv.ConfusionMove != confusion) wrong.Add($"{at}: confusionMove {lv.ConfusionMove}, data {confusion}");
                if ((uint)lv.NoFly != noFly) wrong.Add($"{at}: noFly {lv.NoFly}, data {noFly}");
                if (lv.SkillUseDisable != mask) wrong.Add($"{at}: skillUseDisable {lv.SkillUseDisable}, data {mask}");
                if (!(lv.SkillUseDisableIds ?? Array.Empty<uint>()).SequenceEqual(ids ?? Array.Empty<uint>()))
                    wrong.Add($"{at}: skillUseDisableIDs [{string.Join(",", lv.SkillUseDisableIds ?? Array.Empty<uint>())}], data [{string.Join(",", ids ?? Array.Empty<uint>())}]");
                if (lv.ItemSlotDisable != slot) wrong.Add($"{at}: itemSlotDisable {lv.ItemSlotDisable}, data {slot}");

                if (stun == 0 && confusion == 0 && noFly == 0 && mask == 0 && ids == null && slot == 0) continue;
                // a list holding only this level, enabled and not suspended, for the own pc
                var list = new AdditionalBuffList((_, _) => lv);
                list.Add(new BuffPacket(BuffPacket.Add, 5, 1, 7, 0, new BuffState(0, 1000, d.Id, lv.Level, 1, 1), 0));
                if (list.Find(1) == null) { wrong.Add($"{at}: not held"); continue; }
                if (stun != 0)
                {
                    stuns++;
                    stunValues[stun] = stunValues.GetValueOrDefault(stun) + 1;
                    if (animation.Length > 0) animations++;
                    if (Array.IndexOf(KnownStuns, stun) < 0) wrong.Add($"{at}: stun {stun} is no StateStun sub");
                    var entry = list.UpdateStun(mayEnter: true, ownerIsPc: true);
                    if (entry?.Stun != (int)stun || entry?.Sub != Ms2.Net.Replay.StunState.BuffSub((int)stun, true, false) || !list.IsStunned)
                        wrong.Add($"{at}: stun {stun} entered as {entry?.Stun}/{entry?.Sub}");
                }
                if (confusion != 0) { confusions++; if (!list.ConfusionMove) wrong.Add($"{at}: confusionMove not summed"); }
                if (noFly != 0) { noFlies++; if (!list.NoFly) wrong.Add($"{at}: noFly not summed"); }
                if (mask != 0) { masks++; if (list.SkillUseDisableMask != mask) wrong.Add($"{at}: skillUseDisable summed as {list.SkillUseDisableMask}"); }
                if (ids != null)
                {
                    idLists++;
                    foreach (var id in ids) if (!list.IsSkillUseDisabled(id)) wrong.Add($"{at}: skill {id} not disabled");
                }
                if (slot != 0)
                {
                    slots++;
                    if (!list.IsItemSlotDisabled((int)slot) || list.IsItemSlotDisabled((int)slot + 1)) wrong.Add($"{at}: item slot {slot} not disabled alone");
                }
            }
        }
        TestContext.Progress.WriteLine($"control fields ({DataSets.Name}): {rows} effects, {levels} levels; stun {stuns} levels "
            + $"({string.Join(", ", stunValues.Select(p => $"{p.Key}:{p.Value}"))}), stunAnimation {animations}, confusionMove {confusions}, "
            + $"noFly {noFlies}, skillUseDisable {masks}, skillUseDisableIDs {idLists}, itemSlotDisable {slots}; wrong {wrong.Count}");
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong.Take(40)));
        Assert.That(rows, Is.GreaterThan(1000));
        Assert.That(stuns, Is.GreaterThan(300), "stun levels");
        Assert.That(new[] { animations, confusions, noFlies, masks, idLists, slots }, Has.All.GreaterThan(0), "every control field is in the data");
    }
}
