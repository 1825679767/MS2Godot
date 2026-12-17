using System.Globalization;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Formats.World;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The worn gem types beside the chat balloon and the buddy badge (<see cref="GemEquip"/>): the transparency gem (type 1,
/// CGemTransparency itemgem.cpp:300-346), the effect gem (type 10, CGemEffect :843-873) and the types that only have the
/// base no-op (CGemBase::vfunc_6 / vfunc_7).
/// </summary>
[DataFixture]
public class GemTypesTests
{
    static GemEquip.Gem Gem(int id, long uid, params int[] hidden)
    {
        var flags = new bool[10];
        foreach (var i in hidden) flags[i] = true;
        return new GemEquip.Gem(id, id) { Record = new EquipItem { Id = id, Uid = uid, GemType = 1, GemId = id, GemHidden = flags } };
    }

    static GemEquip Worn(Action<GemEquip> setup = null)
    {
        var c = new ChatBalloonController { TickMs = () => 0, Duration = 5000 };
        var g = new GemEquip(c, new ChatBalloonController.Actor { ObjectId = 7, IsPc = true });
        setup?.Invoke(g);
        return g;
    }

    // FUN_1405a46d0: the ten slot indexes are the setting window's boxes, each an equipment slot
    [Test]
    public void TheSlotIndexesMapToTheEquipSlots()
    {
        var want = new[] { EquipSlot.CP, EquipSlot.EY, EquipSlot.CL, EquipSlot.PA, EquipSlot.MT, EquipSlot.EA, EquipSlot.FH, EquipSlot.GL, EquipSlot.RI, EquipSlot.SH };
        Assert.That(want, Has.Length.EqualTo(GemSettingDialogController.Boxes.Length));
        for (int i = 0; i < want.Length; i++)
        {
            Assert.That(GemEquip.SlotOf(i), Is.EqualTo(want[i]), $"{i}");
            // the boxes' names are the slots' names
            Assert.That(GemSettingDialogController.Boxes[i], Is.EqualTo("m_" + want[i].ToString().ToLowerInvariant()));
        }
        Assert.That(GemEquip.SlotOf(10), Is.Null);
        Assert.That(GemEquip.SlotOf(-1), Is.Null);
    }

    [Test]
    public void TheTransparencyGemHidesItsFlaggedSlots()
    {
        int changed = 0;
        var g = Worn();
        g.TransparencyChanged += () => changed++;
        g.Set(new[] { (GemEquip.TransparencyType, Gem(11000001, 5, 0, 4)) });
        Assert.That(g.TransparentSlots, Is.Empty, "stored, not applied");
        g.ApplyAll();
        Assert.That(g.TransparentSlots, Is.EquivalentTo(new[] { EquipSlot.CP, EquipSlot.MT }));
        Assert.That(changed, Is.EqualTo(1));
        // the same gem applied again hides the same: nothing changes
        g.ApplyAll();
        Assert.That(changed, Is.EqualTo(1));
        // a new setting: the window's OK brings a new record (EquipByGemType replaces the item, then applies it)
        g.Equip(GemEquip.TransparencyType, Gem(11000001, 5, 1, 9));
        Assert.That(g.TransparentSlots, Is.EquivalentTo(new[] { EquipSlot.EY, EquipSlot.SH }));
        Assert.That(changed, Is.EqualTo(2));
        g.Remove(GemEquip.TransparencyType);
        Assert.That(g.TransparentSlots, Is.Empty);
        Assert.That(changed, Is.EqualTo(3));
        g.Remove(GemEquip.TransparencyType);
        Assert.That(changed, Is.EqualTo(3), "nothing worn: nothing to raise");
    }

    [Test]
    public void AnUnusableTransparencyGemOrAFieldWithoutGemsHidesNothing()
    {
        bool system = true, usable = true;
        var g = Worn(x => { x.GemSystem = () => system; x.CanUse = _ => usable; });
        system = false;
        g.Equip(GemEquip.TransparencyType, Gem(11000001, 5, 0));
        Assert.That(g.TransparentSlots, Is.Empty, "no gem system");
        system = true; usable = false;
        g.ApplyAll();
        Assert.That(g.TransparentSlots, Is.Empty, "PC::CanUseItem refused");
        usable = true;
        g.ApplyAll();
        Assert.That(g.TransparentSlots, Is.EquivalentTo(new[] { EquipSlot.CP }));
    }

    // UIPCInfoDialog::FUN_14132c330 (uipcinfodialog.cpp:436-446): the record's gems worn on the window avatar, whose transparency
    // gem hides its flagged slots when the avatar's CanUseItem passes and the field has the gem system
    [Test]
    public void ARecordsTransparencyGemHidesItsSlotsOnTheWindowAvatar()
    {
        var balloon = new EquipItem { Id = 11300001, Uid = 1, GemType = GemEquip.ChatBalloonType, GemId = 11300001 };
        var gems = new[] { balloon, Gem(11000001, 2, 0, 4).Record };
        Assert.That(GemEquip.TransparentSlotsOf(gems, _ => true, true), Is.EquivalentTo(new[] { EquipSlot.CP, EquipSlot.MT }));
        Assert.That(GemEquip.TransparentSlotsOf(gems, _ => true, false), Is.Empty, "no gem system");
        Assert.That(GemEquip.TransparentSlotsOf(gems, g => g.GemType != GemEquip.TransparencyType, true), Is.Empty, "CanUseItem refused");
        Assert.That(GemEquip.TransparentSlotsOf(new[] { balloon }, _ => true, true), Is.Empty, "no transparency gem");
        Assert.That(GemEquip.TransparentSlotsOf(null, _ => true, true), Is.Empty);
    }

    // CreateAvatarFromPCRecord (avatarpc.cpp:469-494): the field PC's PC bang grade and IsVip, else 1 and set; the record's
    // character id (TCreateCharInfo::ApplyToPC), which the owner bind of a bound gem reads
    [Test]
    public void TheRecordAvatarTakesTheFieldPcsGradeAndVipAndTheRecordsCharacter()
    {
        const long Now = 1_000_000;
        var away = PcItemUse.RecordAvatar(42, null, () => Now);
        Assert.That((away.CharacterId, away.PcBangGrade, PcItemUse.IsVip(away)), Is.EqualTo((42L, (byte)1, true)));
        var plain = PcItemUse.RecordAvatar(42, new PcItemUse.Pc { PcBangGrade = 0, ServerTime = () => Now }, () => Now);
        Assert.That((plain.PcBangGrade, PcItemUse.IsVip(plain)), Is.EqualTo(((byte)0, false)));
        var vip = PcItemUse.RecordAvatar(42, new PcItemUse.Pc { PremiumTime = Now + 60, ServerTime = () => Now }, () => Now);
        Assert.That(PcItemUse.IsVip(vip), Is.True, "premium time left");

        var bound = Gem(11000001, 2, 0).Record;
        bound.Transfer.HasBinding = true; bound.Transfer.BindingId = 42;
        var data = new ItemData { PCBang = true };
        Assert.That(PcItemUse.CanUseItem(bound, data, away), Is.True, "bound to the record's character, PC bang 1");
        Assert.That(PcItemUse.CanUseItem(bound, data, plain), Is.False, "the field PC has no PC bang grade");
        bound.Transfer.BindingId = 43;
        Assert.That(PcItemUse.CanUseItem(bound, new ItemData(), away), Is.False, "bound to another character");
    }

    [Test]
    public void AnEffectGemKeepsItsEffectByItemUid()
    {
        var table = EffectGems.Of((70900003, "CH/EffectBadge/Eff_EffectBadge_Rose_A01.xml"));
        var spawned = new List<string>();
        var stopped = new List<int>();
        int next = 100;
        var g = Worn(x =>
        {
            x.Effects = table;
            x.SpawnEffect = e => { spawned.Add(e); return ++next; };
            x.StopEffect = stopped.Add;
        });
        var gem = Gem(70900003, 41);
        g.Set(new[] { (GemEquip.EffectType, gem) });
        Assert.That(spawned, Is.Empty, "stored, not applied");
        g.ApplyAll();
        Assert.That(spawned, Is.EqualTo(new[] { "CH/EffectBadge/Eff_EffectBadge_Rose_A01.xml" }));
        // FUN_141271090: an item uid that keeps an effect is left
        g.ApplyAll();
        Assert.That(spawned, Has.Count.EqualTo(1));
        g.Remove(GemEquip.EffectType);
        Assert.That(stopped, Is.EqualTo(new[] { 101 }));
        // taken off and put on again: a new effect
        g.Equip(GemEquip.EffectType, gem);
        Assert.That(spawned, Has.Count.EqualTo(2));
        g.ReleaseEffects();
        Assert.That(stopped, Is.EqualTo(new[] { 101, 102 }));
        g.ReleaseEffects();
        Assert.That(stopped, Has.Count.EqualTo(2));
    }

    [Test]
    public void AnEffectGemWithoutDataOrASpawnKeepsNothing()
    {
        var spawned = new List<string>();
        var stopped = new List<int>();
        bool spawn = false;
        var g = Worn(x =>
        {
            x.Effects = EffectGems.Of((1, "a.xml"));
            x.SpawnEffect = e => { spawned.Add(e); return spawn ? 5 : 0; };
            x.StopEffect = stopped.Add;
        });
        g.Equip(GemEquip.EffectType, Gem(2, 10));      // CGemEffect::GetData: no such gem, vfunc_6 returns 0
        Assert.That(spawned, Is.Empty);
        g.Equip(GemEquip.EffectType, Gem(1, 11));      // the effect service gave no handle: nothing kept
        Assert.That(spawned, Has.Count.EqualTo(1));
        g.Remove(GemEquip.EffectType);
        Assert.That(stopped, Is.Empty);
        spawn = true;
        g.Equip(GemEquip.EffectType, Gem(1, 11));      // the same uid asks again, as nothing is kept for it
        g.Remove(GemEquip.EffectType);
        Assert.That(stopped, Is.EqualTo(new[] { 5 }));
    }

    [Test]
    public void TheGemTypesWithoutABehaviourChangeNothing()
    {
        // CGemBase::vfunc_6 / vfunc_7 return 1 and nothing else: the buff (8), 9, pet skin (11) and 12 gems
        int raised = 0;
        var g = Worn(x => { x.NameTag = _ => raised++; x.TransparencyChanged += () => raised++; x.SpawnEffect = _ => { raised++; return 1; }; });
        foreach (int type in new[] { 8, 9, 11, 12 })
        {
            g.Equip(type, new GemEquip.Gem(1, 1));
            g.Remove(type);
        }
        Assert.That(raised, Is.Zero);
    }

    // table/itemgemproperty_effect.xml: every row names an effect file of the effect pack, in both data sets
    [Test, GameData]
    public void EveryEffectGemRowNamesAShippedEffect()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var t = EffectGems.Load(packs);
        TestContext.Out.WriteLine($"{DataSets.Var}: {t.Count} effect gems");
        Assert.That(t.Count, Is.GreaterThanOrEqualTo(8), "KMS 9, GMS2 8");
        int missing = 0;
        foreach (var (id, effect) in t.All)
        {
            Assert.That(effect, Is.Not.Empty, $"{id}");
            Assert.That(t.Find(id), Is.EqualTo(effect));
            if (!packs.Exists("Xml", "effect/" + effect.ToLowerInvariant())) { missing++; TestContext.Out.WriteLine($"{id}: {effect} not shipped"); }
        }
        Assert.That(missing, Is.LessThanOrEqualTo(t.Count / 2), "a missing file spawns nothing, as in the client; most ship");
        Assert.That(t.Find(0), Is.Null);
    }

    // the ten constants the transparency gem puts on: each an item of the slot FUN_1405a46d0 maps its index to
    [Test, GameData]
    public void EveryTransparencyConstantIsAnItemOfItsSlot()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var keys = new[] { "CP", "EY", "CL", "PA", "MT", "EA", "FH", "GL", "RI", "SH" };
        for (int i = 0; i < keys.Length; i++)
        {
            string v = ClientConstantsTests.TableValue(packs, "Transparency" + keys[i]);
            Assert.That(v, Is.Not.Null, keys[i]);
            int id = int.Parse(v, CultureInfo.InvariantCulture);
            Assert.That(id, Is.GreaterThan(0), keys[i]);
            var d = tables.Items.Get(id);
            Assert.That(d, Is.Not.Null, $"{keys[i]} {id}");
            // the item file names its model slot in GMS2 data only (KMS items take it from the model table)
            if (d.FirstSlot.Length > 0) Assert.That(d.FirstSlot, Is.EqualTo(GemEquip.SlotOf(i)!.Value.ToString()), $"{keys[i]} {id}");
        }
    }

    // CGemNametag passes the gem id as text to UINameTag::Entity::FUN_141a5f040 and NameTag.setSkin builds nametag_bg_<id> of the
    // name tag library: every name tag gem item of the data names such a class (a missing one leaves the tag as before, as the client)
    [Test, GameData]
    public void EveryNameTagGemHasItsBackgroundClass()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var entry = packs.List("Resource/Gfx").First(e => System.IO.Path.GetFileNameWithoutExtension(e).Equals("commonnametag", StringComparison.OrdinalIgnoreCase));
        var lib = Ms2.Swf.SwfMovie.Parse(packs.Read("Resource/Gfx", entry));
        var classes = new HashSet<string>(lib.Exports.Values.Concat(lib.SymbolClasses.Values), StringComparer.OrdinalIgnoreCase);
        var ids = new List<int>();
        var file = new System.Text.RegularExpressions.Regex(@"^itemdata/\d+\.xml$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        foreach (var e in packs.List("Xml").Where(e => file.IsMatch(e.Replace('\\', '/'))))
            foreach (var x in GameStrings.Parse(packs.Read("Xml", e)).Root.Elements("item"))
                if (int.TryParse((string)x.Attribute("id"), out int id)) ids.Add(id);
        if (ids.Count == 0) ids.AddRange(ItemDataTable.PerItemIndex(packs.List("Xml")).Keys);
        var gems = ids.Distinct().Select(id => (id, d: tables.Items.Get(id))).Where(x => x.d != null && x.d.IsGemItem && x.d.GemSubtype == GemEquip.NameTagType).ToList();
        var missing = gems.Where(g => !classes.Contains("nametag_bg_" + GemEquip.ChatBalloonSkin(g.id))).Select(g => g.id).ToList();
        TestContext.Out.WriteLine($"{DataSets.Var}: {gems.Count} name tag gems, {classes.Count(c => c.StartsWith("nametag_bg_", StringComparison.OrdinalIgnoreCase))} classes, missing [{string.Join(",", missing)}]");
        var bySub = ids.Distinct().Select(id => tables.Items.Get(id)).Where(d => d != null && d.IsGemItem).GroupBy(d => d.Subtype).OrderBy(g => g.Key).Select(g => $"{g.Key}:{g.Count()}");
        TestContext.Out.WriteLine($"{DataSets.Var}: {ids.Distinct().Count()} items, gem items by subtype {string.Join(" ", bySub)}; first nametag classes {string.Join(",", classes.Where(c => c.StartsWith("nametag_bg_")).Take(3))}");
        // the GMS2 item files carry no name tag gems (only the effect and pet skin types), the restored KMS data 203
        Assume.That(gems, Is.Not.Empty, "no name tag gem items in this data");
        Assert.That(missing.Count, Is.LessThanOrEqualTo(gems.Count / 5), "most name tag gems have their class (the others show no skin, as the client)");
    }
}
