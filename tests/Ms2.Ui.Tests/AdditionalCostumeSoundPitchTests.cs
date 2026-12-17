using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// &lt;Basic costumeSetID&gt; (m_nCostumeSetID, additionalactionadditional.cpp:1077) and &lt;Motion soundPitch&gt;
/// (m_motion.m_nSoundPitch, :1106) of every additional effect level of the data set, and the held list's soundPitch as
/// AdditionalCliList's sum (FUN_140972a00, additionalcli_2.cpp:1083-1085) gives it.
/// </summary>
[DataFixture]
public class AdditionalCostumeSoundPitchTests
{
    static IEnumerable<XElement> Rows(Ms2.Formats.Pack.PackSet packs)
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

    static long I(XElement e, string name) =>
        e != null && long.TryParse((string)e.Attribute(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;

    [Test]
    [GameData]
    public void EveryLevelsCostumeSetAndSoundPitchAreTheDatas()
    {
        var packs = TestData.Packs(DataSets.Dir());
        int levels = 0, costume = 0, pitch = 0, heldPitch = 0;
        var wrong = new List<string>();
        foreach (var row in Rows(packs))
        {
            var d = AdditionalData.Load(row, _ => true);
            if (d == null) continue;
            var raws = row.Elements("level").ToList();
            for (int i = 0; i < raws.Count && i < d.Levels.Count; i++)
            {
                var lv = d.Levels[i];
                levels++;
                string at = $"effect {d.Id} level {lv.Level}";
                long set = I(raws[i].Element("Basic"), "costumeSetID"), sound = I(raws[i].Element("Motion"), "soundPitch");
                if (lv.CostumeSetId != set) wrong.Add($"{at}: costumeSetID {lv.CostumeSetId}, data {set}");
                if (lv.SoundPitch != sound) wrong.Add($"{at}: soundPitch {lv.SoundPitch}, data {sound}");
                if (set != 0) costume++;
                if (sound != 0) pitch++;
                // the held effect gives the list's pitch (the only effect held, so its own)
                var list = new AdditionalBuffList((_, _) => lv);
                list.Add(new BuffPacket(BuffPacket.Add, 5, 1, 5, 0, new BuffState(0, 1000, d.Id, lv.Level, 1, 1), 0));
                if (list.Find(1) is not { Summed: true }) continue;
                if (sound != 0) heldPitch++;
                if (list.SoundPitch != sound) wrong.Add($"{at}: list pitch {list.SoundPitch}, data {sound}");
            }
        }
        TestContext.Progress.WriteLine($"costume set and sound pitch ({DataSets.Name}): {levels} levels, costumeSetID on {costume}, soundPitch on {pitch} ({heldPitch} held in the sums)");
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong.Take(40)));
        Assert.That(levels, Is.GreaterThan(1000));
        if (pitch > 0) Assert.That(heldPitch, Is.GreaterThan(0), "no level with a soundPitch was held in the list's sums");
    }

    [Test]
    public void TheListsPitchIsTheLastNonzeroOfItsSummedEffects()
    {
        var a = new AdditionalLevelData { SoundPitch = 2 };
        var b = new AdditionalLevelData { SoundPitch = 0 };
        var c = new AdditionalLevelData { SoundPitch = 3 };
        var list = new AdditionalBuffList((id, _) => id == 1 ? a : id == 2 ? b : c);
        Assert.That(list.SoundPitch, Is.EqualTo(0), "no effects");
        list.Add(new BuffPacket(BuffPacket.Add, 5, 1, 5, 0, new BuffState(0, 1000, 1, 1, 1, 1), 0));
        Assert.That(list.SoundPitch, Is.EqualTo(2));
        list.Add(new BuffPacket(BuffPacket.Add, 5, 2, 5, 0, new BuffState(0, 1000, 2, 1, 1, 1), 0));
        Assert.That(list.SoundPitch, Is.EqualTo(2), "a zero pitch leaves the earlier one");
        list.Add(new BuffPacket(BuffPacket.Add, 5, 3, 5, 0, new BuffState(0, 1000, 3, 1, 1, 1), 0));
        Assert.That(list.SoundPitch, Is.EqualTo(3));
    }

    sealed class CostumeBody : IBuffBody
    {
        readonly CostumeManager manager;
        readonly int gender;
        readonly CostumeSetTable table;
        readonly Func<int, bool> exists;
        public int RedressCount;
        public CostumeBody(CostumeManager manager, int gender, CostumeSetTable table, Func<int, bool> exists)
        {
            this.manager = manager; this.gender = gender; this.table = table; this.exists = exists;
        }
        public bool IsPc => true;
        public bool IsLocalPlayer => true;
        public bool IsDead => false;
        public bool HiddenFromLocal => false;
        public void SetShadow(bool on) { }
        public void SetHideReason3(bool on) { }
        public void SetAlpha(float alpha) { }
        public void SetListHidden(bool hidden) { }
        public void SetScale(float multiplier, float dt) { }
        public void ApplyCostumeSet(uint costumeSetId) { if (manager.Apply(costumeSetId, gender, table, exists)) RedressCount++; }
        public void RemoveCostumeSet(uint costumeSetId) { if (manager.Remove(costumeSetId)) RedressCount++; }
        public void ClearCostumeSet() { if (manager.Clear()) RedressCount++; }
    }

    [Test]
    [GameData]
    public void CostumeSetTableLoadsJobIntroSetForBothGendersAndBuffAppliesLayer4Overlay()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var t = GameTables.Shared(packs, "en");
        var lv = t.Additional.GetLevel(70000124, 1);
        Assert.That(lv, Is.Not.Null, "buff 70000124 exists in both KMS and GMS2");
        Assert.That(lv.CostumeSetId, Is.EqualTo(10000001u));

        var male = t.CostumeSets.GetSet(10000001, 0);
        var female = t.CostumeSets.GetSet(10000001, 1);
        Assert.That(male, Is.Not.Null);
        Assert.That(female, Is.Not.Null);
        Assert.That((male.SlotItems[EquipSlot.CL], male.SlotItems[EquipSlot.PA], male.SlotItems[EquipSlot.SH]),
            Is.EqualTo((11400751, 11500658, 11700860)));
        Assert.That((female.SlotItems[EquipSlot.CL], female.SlotItems[EquipSlot.PA], female.SlotItems[EquipSlot.SH]),
            Is.EqualTo((11400752, 11500659, 11700861)));
        foreach (var slot in new[] { EquipSlot.CP, EquipSlot.MT, EquipSlot.EA, EquipSlot.GL, EquipSlot.RI })
        {
            Assert.That(male.TransparencySlots.ContainsKey(slot), Is.True, $"male transparency {slot}");
            Assert.That(male.TransparencySlots[slot], Is.GreaterThan(0), $"male transparency item id {slot}");
            Assert.That(t.Items.Get(male.TransparencySlots[slot]), Is.Not.Null, $"male transparency item data {slot}");
        }

        // Adding buff 70000124 applies costume set 10000001 at Variant 4 (layer 4), covering base gear and hiding transparency slots; removing restores base gear
        var mgr = new CostumeManager();
        var body = new CostumeBody(mgr, 0, t.CostumeSets, id => t.Items.Get(id) != null);
        var list = new AdditionalBuffList((id, level) => t.Additional.GetLevel(id, level)) { Body = body };
        var baseGear = new[]
        {
            new EquipItem { Id = 11300001, Slot = EquipSlot.CP, Amount = 1, Variant = -1 },
            new EquipItem { Id = 11400001, Slot = EquipSlot.CL, Amount = 1, Variant = -1 },
        };

        list.Add(new BuffPacket(BuffPacket.Add, 5, 1, 5, 0, new BuffState(0, 10000, 70000124, 1, 1, 1), 0));
        Assert.That(mgr.ActiveSetId, Is.EqualTo(10000001u));
        Assert.That(body.RedressCount, Is.EqualTo(1));
        Assert.That(mgr.Items, Has.All.Matches<EquipItem>(it => it.Variant == 4));
        var withCostume = CostumeManager.With(baseGear, mgr.Items).ToList();
        var drawn = WornEquips.Drawn(withCostume, _ => Array.Empty<EquipSlot>(), _ => true, it => WornEquips.Layer(it, _ => 0));
        Assert.That(drawn.Single(e => e.Slot == EquipSlot.CL).Id, Is.EqualTo(11400751), "layer-4 costume top covers base top");
        Assert.That(drawn.Single(e => e.Slot == EquipSlot.CP).Id, Is.EqualTo(male.TransparencySlots[EquipSlot.CP]), "layer-4 transparency cap covers base cap");

        list.Remove(1, 5);
        Assert.That(mgr.ActiveSetId, Is.EqualTo(0u));
        Assert.That(mgr.Items, Is.Empty);
        Assert.That(body.RedressCount, Is.EqualTo(2));
        var afterRemove = WornEquips.Drawn(CostumeManager.With(baseGear, mgr.Items).ToList(), _ => Array.Empty<EquipSlot>(), _ => true, it => WornEquips.Layer(it, _ => 0));
        Assert.That(afterRemove.Single(e => e.Slot == EquipSlot.CL).Id, Is.EqualTo(11400001));
        Assert.That(afterRemove.Single(e => e.Slot == EquipSlot.CP).Id, Is.EqualTo(11300001));

        // Reset path 1: ClearAll() clears active costume set via IBuffBody.ClearCostumeSet()
        list.Add(new BuffPacket(BuffPacket.Add, 5, 2, 5, 0, new BuffState(0, 10000, 70000124, 1, 1, 1), 0));
        Assert.That(mgr.ActiveSetId, Is.EqualTo(10000001u));
        list.ClearAll();
        Assert.That((mgr.ActiveSetId, mgr.Items.Count), Is.EqualTo((0u, 0)));

        // Reset path 2: field change (DropOwnPc clears CostumeManager, AddHeldTails re-applies held CostumeSetId buff)
        list.Add(new BuffPacket(BuffPacket.Add, 5, 3, 5, 0, new BuffState(0, 10000, 70000124, 1, 1, 1), 0));
        Assert.That(mgr.Clear(), Is.True);
        Assert.That((mgr.ActiveSetId, mgr.Items.Count), Is.EqualTo((0u, 0)));
        list.AddHeldTails();
        Assert.That(mgr.ActiveSetId, Is.EqualTo(10000001u));
        Assert.That(mgr.Items, Is.Not.Empty);
    }

    [Test]
    public void CostumeManagerApplyReplacesActiveSetAndIgnoresStaleRemove()
    {
        var table = CostumeSetTable.Load(XDocument.Parse("""
            <ms2>
              <costumeSet id="1"><set gender="0" slot_CL="11400751" /></costumeSet>
              <costumeSet id="2"><set gender="0" slot_CL="11400752" /></costumeSet>
            </ms2>
            """), null);
        var cm = new CostumeManager();
        Assert.That(cm.Apply(1, 0, table, _ => true), Is.True);
        Assert.That((cm.ActiveSetId, cm.Items.Single().Id), Is.EqualTo((1u, 11400751)));
        Assert.That(cm.Apply(2, 0, table, _ => true), Is.True);
        Assert.That((cm.ActiveSetId, cm.Items.Single().Id), Is.EqualTo((2u, 11400752)));
        Assert.That(cm.Remove(1), Is.False, "removing replaced set id is a no-op");
        Assert.That((cm.ActiveSetId, cm.Items.Single().Id), Is.EqualTo((2u, 11400752)));
        Assert.That(cm.Remove(2), Is.True);
        Assert.That((cm.ActiveSetId, cm.Items.Count), Is.EqualTo((0u, 0)));
    }
}
