using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Items;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The object weapons (the items a weapon cube puts in the hand, groups 180..183): the skill of the held item
/// (CItemData::FUN_14053dc90, itemdata.cpp:1142-1150), its cast flag (PC::m_n1050) and the skill state's release
/// (StateSkill vfunc_4 / vfunc_5 / vfunc_7, FUN_1417ebc00), the held item worn on layer 5 (PC::vfunc_127), and every object
/// weapon item of the data.
/// </summary>
[DataFixture]
public class ObjectWeaponItemTests
{
    static ItemData Item(int id, int skill) => new() { Id = id, Type = 1, Subtype = 0x51, Param1 = skill };

    [Test]
    public void TheItemSkillIsParam1OfAnEquipOfSubtype80To83Only()
    {
        Assert.That(new ItemData { Type = 1, Subtype = 0x50, Param1 = 7 }.ObjectWeaponSkillId, Is.EqualTo(7));
        Assert.That(new ItemData { Type = 1, Subtype = 0x53, Param1 = 7 }.ObjectWeaponSkillId, Is.EqualTo(7));
        Assert.That(new ItemData { Type = 1, Subtype = 0x54, Param1 = 7 }.ObjectWeaponSkillId, Is.EqualTo(0), "subtype past 0x53");
        Assert.That(new ItemData { Type = 1, Subtype = 0x4f, Param1 = 7 }.ObjectWeaponSkillId, Is.EqualTo(0));
        Assert.That(new ItemData { Type = 2, Subtype = 0x50, Param1 = 7 }.ObjectWeaponSkillId, Is.EqualTo(0), "not an equip");
    }

    [Test]
    public void TheGms2ObjectWeaponSkillFillsParam1()
    {
        var env = XElement.Parse("<environment><property type=\"1\" subtype=\"0\" /><objectWeaponSkill skillID=\"99900011\" /></environment>");
        var d = ItemData.Load(18100005, env, false);
        d.FillEquipSubtype();
        Assert.That(d.EquipSubtype, Is.EqualTo(81), "the 181 group on a subtype 0 file");
        Assert.That(d.ObjectWeaponSkillId, Is.EqualTo(99900011));
        var kms = XElement.Parse("<environment><property type=\"1\" subtype=\"81\" param1=\"99900021\" /><objectWeaponSkill skillID=\"5\" /></environment>");
        Assert.That(ItemData.Load(18100008, kms, false).ObjectWeaponSkillId, Is.EqualTo(99900021), "a param1 on the property wins");
    }

    [Test]
    public void HoldSetsTheCastFlagAndTheEquipAndReleaseClearsThem()
    {
        var h = new HeldItem();
        int changed = 0;
        h.Changed += () => changed++;
        h.Release();
        Assert.That(changed, Is.EqualTo(0), "nothing held: FUN_14165f1f0(0, 0) changes nothing");
        Assert.That(h.Hold(18100005, true), Is.True);
        Assert.That(h.CastFlag, Is.True);
        Assert.That(h.Equip, Is.Not.Null);
        Assert.That(h.Equip.Id, Is.EqualTo(18100005));
        Assert.That(h.Equip.Slot, Is.EqualTo(EquipSlot.RH));
        Assert.That(changed, Is.EqualTo(1), "the quick slot refresh on hold");
        h.Release();
        Assert.That(h.CastFlag, Is.False);
        Assert.That(h.Equip, Is.Null);
        Assert.That(changed, Is.EqualTo(2), "and on release");
        Assert.That(h.Hold(18100005, false), Is.False);
        Assert.That(changed, Is.EqualTo(2), "no item data: nothing held, no refresh");
    }

    [Test]
    public void TheHeldSkillIsCastOnlyWhileTheFlagIsSet()
    {
        var items = new Dictionary<int, ItemData> { [18100005] = Item(18100005, 99900011) };
        Func<int, ItemData> get = id => items.GetValueOrDefault(id);
        var h = new HeldItem();
        Assert.That(h.Skill(get), Is.EqualTo(0));
        h.Hold(18100005, true);
        Assert.That(h.Skill(get), Is.EqualTo(99900011));
        Assert.That(h.CastSkill(get), Is.EqualTo(99900011));
        Assert.That(h.CastSent(1, 99900011, 99900011), Is.False, "main type 1 keeps the flag");
        Assert.That(h.CastSent(4, 99900012, 99900011), Is.False, "another skill keeps it");
        Assert.That(h.CastSent(4, 99900011, 99900011), Is.True);
        Assert.That(h.CastFlag, Is.False);
        Assert.That(h.CastSkill(get), Is.EqualTo(0), "sent: the key and the slots no longer give the item's skill");
        Assert.That(h.Skill(get), Is.EqualTo(99900011), "the item is still held");
        Assert.That(h.Held, Is.True);
    }

    [Test]
    public void TheSkillStateLetsTheItemGoOnEnterByItsFlagAndOnLeaveByItsSkill()
    {
        var sent = new List<IOutPacket>();
        var h = new HeldItem();
        h.Hold(18100005, true);
        Assert.That(h.EnterSkill(false), Is.False, "releaseObjectWeapon 0 keeps the item");
        Assert.That(h.Held, Is.True);
        Assert.That(h.LeaveSkill(99900012, 99900011, sent.Add), Is.False, "leaving another skill's state keeps it");
        Assert.That(sent, Is.Empty);
        Assert.That(h.LeaveSkill(99900011, 99900011, sent.Add), Is.True);
        Assert.That(h.Held, Is.False);
        Assert.That(sent, Has.Count.EqualTo(1));
        Assert.That(sent[0], Is.InstanceOf<HeldItemReleaseRequest>(), "RequestCube 0x12");
        Assert.That(h.LeaveSkill(99900011, 99900011, sent.Add), Is.False, "nothing held");

        h.Hold(18100005, true);
        Assert.That(h.EnterSkill(true), Is.True);
        Assert.That(h.Held, Is.False);
        Assert.That(sent, Has.Count.EqualTo(1), "the enter release sends nothing (FUN_14165f1f0(0, 0))");
    }

    [Test]
    public void TheAttackKeyGivesTheRightHandItemSkillOnARowWithoutNormalAttack()
    {
        var table = WeaponActionTable.Load(XDocument.Parse("<ms2><weapon rh=\"0\" lh=\"0\" normalAttack=\"1\" actionprefix=\"\" />"
            + "<weapon rh=\"81\" lh=\"0\" normalAttack=\"0\" actionprefix=\"ObjectWeapon_TypeB_\" /></ms2>"));
        var items = new Dictionary<int, ItemData> { [18100005] = Item(18100005, 99900011) };
        items[18100005].FillEquipSubtype();
        var h = new HeldItem();
        h.Hold(18100005, true);
        var held = table.HeldAction(h.Equip, h.Equip, items.GetValueOrDefault, _ => true);
        Assert.That(held?.Prefix, Is.EqualTo("ObjectWeapon_TypeB_"), "the same item in both hands: the left counts 0");
        Assert.That(SkillCast.NormalAttackSkillId(held, table, h.Skill(items.GetValueOrDefault)), Is.EqualTo(99900011));
    }

    [Test]
    public void TheHeldItemIsWornOnlyWithAModelPreset()
    {
        var h = new HeldItem();
        Func<int, int?> withModel = _ => 0, noModel = _ => null;
        Assert.That(h.WornEquip(withModel), Is.Null, "nothing held");
        h.Hold(18100005, true);
        Assert.That(h.WornEquip(withModel), Is.SameAs(h.Equip), "PC::vfunc_127 wears an item with a model preset");
        Assert.That(h.WornEquip(noModel), Is.Null, "and nothing without one");
        h.Release();
        Assert.That(h.WornEquip(withModel), Is.Null);
    }

    [Test]
    public void TheHeldItemCoversTheRightHandAndKeepsTheLeft()
    {
        var sword = new EquipItem { Id = 13200001, Uid = 1, Slot = EquipSlot.RH };
        var shield = new EquipItem { Id = 14000001, Uid = 2, Slot = EquipSlot.LH };
        var cap = new EquipItem { Id = 11300000, Uid = 3, Slot = EquipSlot.CP };
        var look = new[] { sword, shield, cap };
        Assert.That(WornEquips.WithHeld(look, null), Is.EqualTo(look), "nothing held: the look as it is");
        var h = new HeldItem();
        h.Hold(18100005, true);
        var shown = WornEquips.Shown(WornEquips.WithHeld(look, h.Equip));
        Assert.That(shown[EquipSlot.RH].Id, Is.EqualTo(18100005), "FUN_1411e2e40: layer 5 is the top of the right hand");
        Assert.That(shown[EquipSlot.LH].Id, Is.EqualTo(14000001), "its LH group is not shown: the worn left hand stays");
        Assert.That(shown[EquipSlot.CP].Id, Is.EqualTo(11300000));
        Assert.That(WornEquips.Changed(WornEquips.Shown(look), shown), Is.EqualTo(new[] { EquipSlot.RH }), "only the right hand is rebuilt");
    }

    [Test]
    public void ReleaseObjectWeaponDefaultsToOn()
    {
        var doc = XDocument.Parse("<ms2>"
            + "<skill id=\"99900011\"><basic><kinds type=\"0\" subType=\"0\" /></basic></skill>"
            + "<skill id=\"99900901\"><basic><kinds type=\"0\" subType=\"0\" releaseObjectWeapon=\"0\" /></basic></skill></ms2>");
        var t = new SkillDataTable(() => new[] { doc }, (e, n, _) => e.Elements(n).ToList());
        Assert.That(t.GetSkillData(99900011).ReleaseObjectWeapon, Is.True);
        Assert.That(t.GetSkillData(99900901).ReleaseObjectWeapon, Is.False);
    }

    /// <summary>The raid's crystal throw (map 02020098_bf, Interaction_fragment_A02_ cubes, item 18100077, skill 99901033): the
    /// throw's skill state lets the crystal go on enter (StateSkill vfunc_4, stateskill.cpp:481-483) with no send, so the pull key
    /// picks the next crystal right after the throw (PullObjectWeaponAction refuses only while an item is held).</summary>
    [Test]
    [GameData]
    public void TheRaidCrystalThrowLetsTheCrystalGoAndTheNextIsPickedRightAway()
    {
        const int crystal = 18100077, throwSkill = 99901033;
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var items = tables.Items;
        Assert.That(items.Get(crystal)?.ObjectWeaponSkillId, Is.EqualTo(throwSkill), "the crystal's skill");
        var skill = tables.Skills.GetSkillData((uint)throwSkill);
        Assert.That(skill, Is.Not.Null, "the throw's skill row");
        Assert.That(skill.ReleaseObjectWeapon, Is.True, "the throw lets the crystal go");

        var map = FieldMap.Load(packs, new FlatLibrary(packs), "02020098_bf");
        var cells = new CubeCellMap();
        var crystals = new List<(int Key, System.Numerics.Vector3 Corner)>();
        foreach (var e in map.Entities)
        {
            if (!e.HasMixin("MS2CubeProp")) continue;
            var at = new System.Numerics.Vector3((float)e.Position.X, (float)e.Position.Y, (float)e.Position.Z);
            var t = CubeCellMap.MapTraits(e.Get);
            var cell = CubeCell.Of(at);
            if (cells.AddMapCube(cell, at, t) && t.Weapon && e.Get("ObjectWeaponItemCode") == crystal.ToString())
                crystals.Add((CubeCell.Key(cell.X, cell.Y, cell.Z), CubeCell.Position(at)));
        }
        TestContext.Progress.WriteLine($"{DataSets.Name}: 02020098_bf has {crystals.Count} crystal cubes");
        Assert.That(crystals, Has.Count.GreaterThanOrEqualTo(2), "two crystals of the map, one held and the next");

        var (first, second) = (crystals[0], crystals[1]);
        var atFirst = StandAt(cells, first.Key, first.Corner);
        var atSecond = StandAt(cells, second.Key, second.Corner);
        var sent = new List<IOutPacket>();
        var h = new HeldItem();
        Assert.That(PullObjectWeapon.Find(h.Held, 1, atFirst, 0f, cells), Is.EqualTo(first.Key), "the first crystal is picked");
        var hold = new ResponseCubeHeldItem(ResponseCubeHeldItem.ModeHold, 0, 1, first.Key, crystal, 61000);
        Assert.That(h.ResponseCube(hold, 1, cells.IsWeaponCube, items.Get(crystal) != null), Is.True, "the hold answer");
        cells.AwayOnHold(hold, 0);
        Assert.That(h.Held, Is.True);
        Assert.That(PullObjectWeapon.Find(h.Held, 1, atSecond, 0f, cells), Is.EqualTo(-1), "no second crystal while one is held");

        // the throw: the item's skill on the key, sent (m_n1050 cleared), its skill state entered
        int held = h.Skill(items.Get);
        Assert.That(h.CastSkill(items.Get), Is.EqualTo(throwSkill), "the key casts the throw");
        h.CastSent(skill.MainType, throwSkill, held);
        Assert.That(h.EnterSkill(skill.ReleaseObjectWeapon), Is.True, "entering the throw lets the crystal go");
        Assert.That(h.Held, Is.False);
        Assert.That(PullObjectWeapon.Find(h.Held, 1, atSecond, 0f, cells), Is.EqualTo(second.Key), "the next crystal right after the throw");
        Assert.That(h.LeaveSkill(throwSkill, held, sent.Add), Is.False, "leaving the throw has nothing to let go");
        Assert.That(sent, Is.Empty, "no RequestCube 0x12: the server lets go on the cast");
    }

    /// <summary>A point near <paramref name="corner"/> from which the pull key picks <paramref name="key"/> (nothing held).</summary>
    static System.Numerics.Vector3 StandAt(CubeCellMap cells, int key, System.Numerics.Vector3 corner)
    {
        float[] d = { 0f, 1f, -1f, 74f, -74f };
        foreach (var dz in new[] { 0f, 1f, 149f, -1f })
            foreach (var dx in d)
                foreach (var dy in d)
                {
                    var p = corner + new System.Numerics.Vector3(dx, dy, dz);
                    if (PullObjectWeapon.Find(false, 1, p, 0f, cells) == key) return p;
                }
        Assert.Fail($"no point picks cube {key:x}");
        return corner;
    }

    /// <summary>Every object weapon item id of the data: the KMS itemdata/180..183.xml rows, the GMS2 item/1/8x/ files.</summary>
    static List<int> ObjectWeaponIds(PackSet packs)
    {
        var ids = new SortedSet<int>();
        for (int file = 180; file <= 183; file++)
            if (packs.Exists("Xml", $"itemdata/{file}.xml") && GameStrings.Parse(packs.Read("Xml", $"itemdata/{file}.xml"))?.Root is { } root)
                foreach (var e in root.Elements("item")) ids.Add(Xml.Int(e, "id"));
        foreach (var id in ItemDataTable.PerItemIndex(packs.List("Xml")).Keys)
            if (id / 100000 is >= 180 and <= 183) ids.Add(id);
        return ids.ToList();
    }

    [Test]
    [GameData]
    public void EveryObjectWeaponItemHasItsSkillItsKindAndItsStance()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var items = tables.Items;
        var actions = WeaponActionTable.Load(packs);
        bool gms2 = UiDataRows.IsNa(packs);   // by the data read: a GMS2 run points both variables at GMS2
        var ids = ObjectWeaponIds(packs);
        Assert.That(ids, Is.Not.Empty, "the object weapon items");
        var models = tables.ItemModels;
        int rhSlot = ItemModelTable.SlotType("RH"), lhSlot = ItemModelTable.SlotType("LH");
        var noSkill = new List<int>();
        var noModel = new List<int>();
        var notRh = new List<string>();
        var noNif = new List<int>();
        var lhNif = new List<int>();
        var notInPack = new List<string>();
        var mapPack = new List<int>();
        var noLhGroup = new List<int>();
        var unknownSkill = new List<int>();
        var gated = new List<int>();
        int keeps = 0;
        foreach (int id in ids)
        {
            var d = items.Get(id);
            // a file whose environment's feature is off is not an item of the data (FeatureElements.SelectEnvironment)
            if (d == null) { gated.Add(id); continue; }
            int kind = 80 + id / 100000 - 180;
            Assert.That(d.EquipSubtype, Is.EqualTo(kind), $"{id}: the kind of its group");
            // PC::UpdateWeaponAction with the held item in both hands (layer 5 first): the left counts 0, the row of its kind
            var equip = new EquipItem { Id = id, Slot = EquipSlot.RH, Amount = 1 };
            var held = actions.HeldAction(equip, equip, items.Get, _ => true);
            Assert.That(held, Is.Not.Null, $"{id}: a weapon action row");
            Assert.That(held.Prefix, Is.EqualTo($"ObjectWeapon_Type{(char)('A' + kind - 80)}_"), $"{id}: the stance prefix");
            // PC::vfunc_127 wears it (a model preset); FUN_1411ec190 shows its first group, the right hand's, and the hands of
            // PC::FUN_141658150 draw every group (an LH group's nif goes to the left hand when the worn hands allow it)
            Assert.That(d.ItemPreset, Is.Not.EqualTo(0), $"{id}: a model preset");
            Assert.That(items.WornLayer(id), Is.Not.Null, $"{id}: worn by vfunc_127");
            if (models.Get(d.ItemPreset) is not { } model) noModel.Add(id);
            else if (model.FirstSlotType != rhSlot) notRh.Add($"{id}:{model.FirstSlotType}");
            else
            {
                // FUN_1411ec190 puts the held item in the slot of each group: with an LH group it is in both hands, so
                // UpdateWeaponAction counts the left 0 whatever is worn there (the HeldAction above)
                if (!model.HasSlotType(lhSlot)) noLhGroup.Add(id);
                var nifs = models.GetAssets(d.ItemPreset).Where(a => a.Name.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)).ToList();
                if (nifs.Count == 0) noNif.Add(id);
                else if (!nifs.Any(a => a.SlotType == rhSlot)) { if (nifs.All(a => a.SlotType == lhSlot)) lhNif.Add(id); else notRh.Add($"{id}:nif"); }
                // the nif is in the Model pack its path names (EquipApplier.Nif): Data/Resource/Model/<pack>/<entry>
                foreach (var a in nifs)
                {
                    var parts = a.Name.Replace('\\', '/').Split('/', 5);
                    if (parts.Length < 5 || !packs.Exists($"Resource/Model/{parts[3]}", parts[4].ToLowerInvariant())) notInPack.Add($"{id}:{a.Name}");
                    else if (parts[3] != "Item") mapPack.Add(id);
                }
            }
            int skill = d.ObjectWeaponSkillId;
            if (skill == 0) { noSkill.Add(id); continue; }
            // PC::GetNormalAttackSkillId: the row's normalAttack is 0, so the attack key casts the item's skill
            Assert.That(SkillCast.NormalAttackSkillId(held, actions, skill), Is.EqualTo(skill), $"{id}: the attack key");
            var s = tables.Skills.GetSkillData((uint)skill);
            if (s == null) { unknownSkill.Add(id); continue; }
            if (!s.ReleaseObjectWeapon) keeps++;
        }
        TestContext.Progress.WriteLine($"{DataSets.Name}: {ids.Count} object weapons, behind an off feature [{string.Join(' ', gated)}], no skill [{string.Join(' ', noSkill)}], "
            + $"skill not in the data [{string.Join(' ', unknownSkill)}], {keeps} skills keep the item on cast, "
            + $"no model [{string.Join(' ', noModel)}], first group not RH [{string.Join(' ', notRh)}], no nif [{string.Join(' ', noNif)}], nif in the LH group only [{string.Join(' ', lhNif)}], "
            + $"nif not in its pack [{string.Join(' ', notInPack)}], nif in another pack than Item [{string.Join(' ', mapPack.Distinct())}]");
        // the known data gaps stay listed (the line above prints them); a gap not in these lists fails, a fixed one does not
        Assert.That(gated, Is.SubsetOf(gms2 ? new[] { 18000101, 18100101, 18100102, 18100103 } : Array.Empty<int>()), "GMS2 items behind an off feature");
        // GMS2 has four items the KMS data lacks with no objectWeaponSkill; the KMS item 18000016's skill 99901010 has no row
        Assert.That(noSkill, Is.SubsetOf(gms2 ? new[] { 18000001, 18100001, 18100002, 18100003 } : Array.Empty<int>()), "object weapons without a skill");
        Assert.That(unknownSkill, Is.SubsetOf(gms2 ? Array.Empty<int>() : new[] { 18000016 }), "a skill with no skill row");
        // GMS2 18100073's preset has no item model: nothing is drawn while it is held
        Assert.That(noModel, Is.SubsetOf(gms2 ? new[] { 18100073 } : Array.Empty<int>()), "object weapons without an item model");
        Assert.That(notRh, Is.Empty, "a first group other than RH");
        Assert.That(noLhGroup, Is.Empty, "a model without an LH group (the worn left hand would count)");
        Assert.That(noNif, Is.Empty, "a model without a nif");
        Assert.That(notInPack, Is.Empty, "a nif not in the pack its path names");
        Assert.That(mapPack, Is.Not.Empty, "the lift items' map models (a pack other than Item)");
        // the flamethrowers and watering cans: the RH group draws nothing, the nif is the LH group's
        Assert.That(lhNif, Is.SubsetOf(new[] { 18300001, 18300002, 18300003, 18300004 }), "nif in the LH group only");
        Assert.That(keeps, Is.InRange(1, ids.Count - 1), "releaseObjectWeapon 0 on some skills (the 180 and 183 groups and two of 181), the default on the rest");
    }
}
