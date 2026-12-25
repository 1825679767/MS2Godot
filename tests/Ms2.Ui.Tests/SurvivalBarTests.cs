using System.Xml.Linq;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The main bar's own rules on a Mushking Royale field of the global client: the extra slot rows held in one shape, and
/// the quick slots that take a found item by themselves.</summary>
public partial class HudTests
{
    /// <summary>UIMainPlayerInfo::OnLoadComplete on a survival field: expansionSlotActive(0, 1), enabledExpansionSlotToggle(0).</summary>
    [Test, GameData]
    public void ASurvivalFieldHoldsTheExtraSlotRows([Values] bool native)
    {
        bool survival = true;
        MainPlayerInfoController C() => new() { Send = _ => { }, OnSurvivalField = () => survival, SkillMinimize = true };
        var c = C();
        var m = Model();
        var h = native ? LoadNativeBar(c, m, new MoviePlaces(Load(new MainPlayerInfoController { Send = _ => { } }, Model()))) : Load(c, m);
        (bool Skill, bool Common, bool On) Rows()
        {
            if (native) return (c.Native.Controls.Skills.Folded, c.Native.Controls.Common.Folded, c.Native.Controls.Skills.On);
            object Toggle(string row) => h.Get(h.Get(h.Get(h.Get(h.Entity, "m_slot"), "m_skillCommon"), row), "m_toggle");
            return (Rt.ToBoolean(h.Get(Toggle("m_skillExpansion"), "selected")), Rt.ToBoolean(h.Get(Toggle("m_commonExpansion"), "selected")),
                Rt.ToBoolean(h.Get(Toggle("m_skillExpansion"), "enabled")));
        }
        Assert.That(Rows(), Is.EqualTo((false, true, false)), "the skill row open, the common row folded, no toggle");
        Assert.That((c.SkillRowFolded, c.CommonRowFolded), Is.EqualTo((false, true)));
        c.OnCallback("OnToggleSkillExpansionSlot", new object[] { false });
        c.OnCallback("OnToggleCommonExpansionSlot", new object[] { true });
        Assert.That((c.SkillMinimize, c.CommonMinimize), Is.EqualTo((true, false)), "the player's own folding is kept");

        survival = false;
        c.FieldEntered();
        for (int i = 0; i < 5; i++) h.Player.Tick();
        Assert.That(Rows(), Is.EqualTo((true, false, true)), "the next field: as the player left them, with the toggles");
        survival = true;
        c.FieldEntered();
        for (int i = 0; i < 5; i++) h.Player.Tick();
        Assert.That(Rows(), Is.EqualTo((false, true, false)), "and held again");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    const int Potion = 20300001, Grenade = 20300002, Plain = 20300003, BladerItem = 20000028;

    (MainPlayerInfoController C, UiModel M, ServerKeyTable T, List<IOutPacket> Sent) SlotRig(bool survival)
    {
        var m = Model();
        var t = TwoPages();
        m.Keys = new KeyTable(packs, "en"); m.ServerKeys = t; m.Keys.Apply(t);
        m.Player.JobGroup = 90;
        ItemData Data(int id, int skill, int mark)
        {
            var d = ItemData.Load(id, XElement.Parse($"""<e><property type="2" subtype="2" slotMax="100" survival="{mark}"/><skill skillID="{skill}"/></e>"""));
            d.FillGms2File();
            return d;
        }
        var data = new Dictionary<int, ItemData>
        {
            [Potion] = Data(Potion, 10500001, 1), [Grenade] = Data(Grenade, 10500011, 1), [Plain] = Data(Plain, 10500012, 0), [BladerItem] = Data(BladerItem, 0, 0),
        };
        var sent = new List<IOutPacket>();
        var c = new MainPlayerInfoController
        {
            Send = sent.Add, OnSurvivalField = () => survival,
            SlotWorld = () => new SlotWorld { Tables = m.Tables.Skills, HasPc = true, SkillSetActive = m.SkillSets.Current != null, ItemData = id => data.GetValueOrDefault(id) },
        };
        m.SkillSets = new SkillSetList();
        Load(c, m);
        c.OnShortkeyPageNotify(-1, 0);
        sent.Clear();
        return (c, m, t, sent);
    }

    /// <summary>UIMainPlayerInfo::vfunc_2 @gms with CKeyTable::FUN_14142ef50: the first free slot in the order 4-7, 0-3, 8-24, only
    /// with a skill set on, only for a survival item, once per item, and without a packet.</summary>
    [Test, GameData]
    public void AFoundSurvivalItemTakesAFreeQuickSlot()
    {
        var (c, m, t, sent) = SlotRig(true);
        c.OnItemAdded(new EquipItem { Id = Grenade, Uid = 71 });
        Assert.That(Enumerable.Range(0, 25).Any(i => c.ShownEntry(i).ItemId == Grenade), Is.False, "no skill set: the player's own slots stay");

        m.SkillSets.Add(5, SkillSetTable.Load(XDocument.Parse(
            """<ms2><skillSet id="5" version="5" slotLock="1" skillIDs="10500010" skillLevels="1" itemIDs="" /></ms2>"""), _ => true));
        c.ApplySkillSet();
        c.OnItemAdded(new EquipItem { Id = Plain, Uid = 70 });
        Assert.That(c.ShownEntry(5).IsEmpty, Is.True, "an item without the survival mark");
        c.OnItemAdded(new EquipItem { Id = Grenade, Uid = 71 });
        Assert.That(c.ShownEntry(5), Is.EqualTo(new QuickSlotEntry(10500011, Grenade, 0)), "slot 4 has the set's skill; a counted item keeps no uid");
        c.OnItemAdded(new EquipItem { Id = Grenade, Uid = 72 });
        c.OnItemAdded(new EquipItem { Id = Potion, Uid = 73 });
        Assert.That((c.ShownEntry(6).ItemId, c.ShownEntry(7).IsEmpty), Is.EqualTo((Potion, true)), "the same item takes no second slot");
        Assert.That(t.Entry(t.CurrentPage, 5).ItemId, Is.EqualTo(Grenade));
        c.OnItemAdded(new EquipItem { Id = BladerItem, Uid = 74 });
        Assert.That(c.ShownEntry(8).IsEmpty, Is.True, "no job item goes on by itself there");
        Assert.That(sent, Is.Empty, "the server is not told");
    }

    /// <summary>CKeyTable::FUN_14142f1c0 @0x14142f1c0, any other field: the job's item goes on its own slot when it is free and the
    /// job's quests are rewarded, and the server is told.</summary>
    [Test, GameData]
    public void AJobItemGoesOnItsOwnQuickSlot()
    {
        var (c, _, t, sent) = SlotRig(false);
        int done = 90000414;
        c.QuestRewarded = id => id <= done;
        c.OnItemAdded(new EquipItem { Id = Grenade, Uid = 71 });
        c.OnItemAdded(new EquipItem { Id = BladerItem, Uid = 74 });
        Assert.That((c.ShownEntry(8).IsEmpty, sent.Count), Is.EqualTo((true, 0)), "one of the two quests is open");
        done = 90000415;
        c.OnItemAdded(new EquipItem { Id = BladerItem, Uid = 74 });
        var want = new QuickSlotEntry(0, BladerItem, 74);
        Assert.That((c.ShownEntry(8), t.Entry(0, 8)), Is.EqualTo((want, want)));
        Assert.That(sent.OfType<KeyTableSetQuickSlotRequest>().Count(), Is.EqualTo(1));
        c.OnItemAdded(new EquipItem { Id = BladerItem, Uid = 75 });
        Assert.That(sent, Has.Count.EqualTo(1), "the slot is taken");
    }

    /// <summary>A channel change sends the whole bag again before the field comes in, where the client has no main bar: a slot the
    /// player left empty stays empty, and the server is told nothing. A find in the field still goes on.</summary>
    [Test, GameData]
    public void TheBagAServerSendsBeforeItsFieldPutsNothingOnTheBar([Values] bool survival)
    {
        var (c, m, _, sent) = SlotRig(survival);
        if (survival)
        {
            m.SkillSets.Add(5, SkillSetTable.Load(XDocument.Parse(
                """<ms2><skillSet id="5" version="5" slotLock="1" skillIDs="10500010" skillLevels="1" itemIDs="" /></ms2>"""), _ => true));
            c.ApplySkillSet();
        }
        bool inField = false;
        c.InField = () => inField;
        c.QuestRewarded = _ => true;
        var item = new EquipItem { Id = survival ? Grenade : BladerItem, Uid = 74 };
        int slot = survival ? 5 : 8;
        c.OnItemAdded(item);
        Assert.That((c.ShownEntry(slot).IsEmpty, sent.Count), Is.EqualTo((true, 0)), "the bag of a server just entered");
        inField = true;
        c.OnItemAdded(item);
        Assert.That(c.ShownEntry(slot).ItemId, Is.EqualTo(item.Id), "an item found in the field");
    }

    /// <summary>The uid a slot keeps: the global client asks the item's subtype 2 and its skill's useItem, the Korean one the item's
    /// type and its skill's kind.</summary>
    [Test]
    public void AQuickSlotKeepsTheUidOfAnItemItsSkillUsesUp()
    {
        var doc = XDocument.Parse("""<ms2><skill id="1"><basic/><level value="1"><consume useItem="1"/></level></skill><skill id="2"><basic/><level value="1"/></skill></ms2>""");
        var w = new SlotWorld { Tables = new SkillTables(JobTable.Empty, new SkillDataTable(() => new[] { doc }, (e, name, _) => e.Elements(name).ToList())) };
        ItemData D(int type, int subtype, bool global)
        {
            var d = ItemData.Load(1, XElement.Parse($"""<e><property type="{type}" subtype="{subtype}"/></e>"""));
            if (global) d.FillGms2File();
            return d;
        }
        Assert.That(QuickSlotEdit.SlotUid(w, D(2, 2, true), 1, 9), Is.EqualTo(9), "used up by the skill");
        Assert.That(QuickSlotEdit.SlotUid(w, D(2, 2, true), 2, 9), Is.EqualTo(0));
        Assert.That(QuickSlotEdit.SlotUid(w, D(2, 0, true), 2, 9), Is.EqualTo(9), "a consumable of another subtype");
        Assert.That(QuickSlotEdit.SlotUid(w, D(2, 0, false), 2, 9), Is.EqualTo(0), "a Korean consumable");
        Assert.That(QuickSlotEdit.SlotUid(w, D(4, 0, false), 2, 9), Is.EqualTo(9));
    }
}
