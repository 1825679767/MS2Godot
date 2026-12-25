using System.Xml.Linq;
using Ms2.Net.Packets;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The skill sets of the own PC's effects (&lt;Basic skillSetID&gt;, AdditionalCliList::Add / Remove, additionalcli_2.cpp:208-216,
/// :258-264): each level that has one in the data, and the set on the quick slots with two effects, with a mount, over a field
/// change and with the body bound late.
/// </summary>
[DataFixture]
public class BuffSkillSetTests
{
    // effects 1 and 2 have the sets 10 and 20, effect 3 none, effect 4 the set 10 too; a mount has the set 90
    sealed class Own
    {
        public readonly SkillSetTable Table = SkillSetTable.Load(XDocument.Parse("""
            <ms2><skillSet id="10" skillIDs="11" skillLevels="1" /><skillSet id="20" skillIDs="22" skillLevels="1" />
            <skillSet id="90" skillIDs="99" skillLevels="1" /></ms2>
            """), _ => true);
        public readonly SkillSetList Sets = new();
        public readonly BuffSkillSets Buffs;
        public readonly AdditionalBuffList List;
        public readonly List<int> Applied = new();   // the set on the quick slots after each ApplySkillSet, 0 for none
        public bool BindPending;

        public Own()
        {
            Buffs = new BuffSkillSets(Sets, () => Table, () => Applied.Add(Sets.Current?.Id ?? 0), () => BindPending);
            List = new AdditionalBuffList((id, _) => new AdditionalLevelData { SkillSetId = id switch { 1 or 4 => 10, 2 => 20, _ => 0 } })
            { OwnerIsMyPc = true, SkillSets = Buffs };
        }

        public int Shown => Sets.Current?.Id ?? 0;
        public void Add(int key, uint id) => AddTo(List, key, id);
        public void Remove(int key) => List.Remove(key, 5);
        public void MountOn() => Sets.Add(90, Table);
        public void MountOff() => Sets.Remove(90, Table);
        /// <summary>The old MyPC goes with its skill system, as the session does at a field change.</summary>
        public void DropPc() { Buffs.Forget(); Sets.Drop(Table, null); }
    }

    static void AddTo(AdditionalBuffList list, int key, uint id) =>
        list.Add(new BuffPacket(BuffPacket.Add, 5, key, 5, 0, new BuffState(0, 1000, id, 1, 1, 1), 0));

    [Test]
    [GameData]
    public void EachSkillSetOfTheDataIsReadAndComesAndGoesWithItsEffect()
    {
        var t = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
        var rows = new (uint Effect, int Set)[]
        {
            (73000001, 99930021), (99910231, 99910231), (99920001, 99920001), (99920002, 99920002), (99920004, 99920003),
            (99930041, 99930041), (99940041, 99930042), (99940042, 99930042), (99940043, 99930043), (99940044, 99930044),
            (99940045, 99930045), (99940046, 99930046),
        };
        // the KMS (and CMS2) data has the feature of effect 99920004 (SurvivalContents03) off, and the GMS2 table has no wedding sets: their
        // effects add an id without a row, and the job's skills stay (CSkillSystem::AddSkillSet, skillslot.cpp:2582-2593)
        bool kms = DataSets.Name != "gms2";
        Assert.Multiple(() =>
        {
            foreach (var (effect, set) in rows)
            {
                if (kms && effect == 99920004) { Assert.That(t.Additional.GetLevel(effect, 1), Is.Null, $"effect {effect}"); continue; }
                bool row = kms || set is < 99930042 or > 99930046;
                Assert.That(t.Additional.GetLevel(effect, 1)?.SkillSetId, Is.EqualTo(set), $"effect {effect}");
                var sets = new SkillSetList();
                var list = new AdditionalBuffList(t.Additional.GetLevel)
                { OwnerIsMyPc = true, SkillSets = new BuffSkillSets(sets, () => t.SkillSets, null) };
                AddTo(list, 1, effect);
                Assert.That((sets.Ids.Single(), sets.Current?.Id), Is.EqualTo((set, row ? set : (int?) null)), $"effect {effect}: the table's row on the quick slots");
                list.Remove(1, 5);
                Assert.That((sets.Ids.Count, sets.Current), Is.EqualTo((0, (SkillSet) null)), $"effect {effect}: the job's skills are back");
            }
        });
        Assert.That(t.Additional.GetLevel(70000124, 1).SkillSetId, Is.EqualTo(0), "an effect without the attribute");
    }

    [Test]
    public void TwoEffectsTheLastAddedShows()
    {
        var o = new Own();
        o.Add(1, 1);
        o.Add(2, 2);
        o.Add(3, 3);
        Assert.That(o.Applied, Is.EqualTo(new[] { 10, 20 }), "an effect without a set applies nothing");
        o.Remove(1);
        Assert.That(o.Shown, Is.EqualTo(20), "the lower one goes, the upper stays");
        o.Remove(2);
        Assert.That(o.Shown, Is.EqualTo(0));

        o.Add(1, 1);
        o.Add(2, 2);
        o.Remove(2);
        Assert.That(o.Shown, Is.EqualTo(10), "the upper one goes, the lower is back");
        o.Add(4, 4);
        o.Remove(1);
        Assert.That((o.Shown, o.Sets.Ids.Count), Is.EqualTo((10, 1)), "two effects with one set: it stays until the last goes");
        o.Remove(4);
        o.Remove(4);
        Assert.That((o.Shown, o.Sets.Ids.Count), Is.EqualTo((0, 0)));
    }

    [Test]
    public void TheMountsSetAndAnEffectsKeepEachOther()
    {
        var o = new Own();
        o.MountOn();
        o.Add(1, 1);
        Assert.That(o.Shown, Is.EqualTo(10));
        o.Remove(1);
        Assert.That(o.Shown, Is.EqualTo(90), "still riding");
        o.Add(1, 1);
        o.MountOff();
        Assert.That(o.Shown, Is.EqualTo(10), "off the mount, the effect still on");
        o.MountOn();
        Assert.That(o.Shown, Is.EqualTo(90), "mounted with the effect on");
        o.Remove(1);
        Assert.That(o.Shown, Is.EqualTo(90));
        o.MountOff();
        Assert.That(o.Shown, Is.EqualTo(0));
    }

    [Test]
    public void AFieldChangeStartsWithoutTheOldSetsAndTheListGivesThemAgain()
    {
        var o = new Own();
        o.Add(1, 1);
        o.DropPc();
        Assert.That(o.Shown, Is.EqualTo(0));
        o.Remove(1);   // the leaving field's remove comes after the old MyPC went
        o.Add(1, 1);
        o.DropPc();
        o.MountOn();   // the next FieldAddUser: its mount, then the list emptied and decoded
        o.List.ClearAll();
        Assert.That(o.Shown, Is.EqualTo(90), "emptying the old list leaves the new mount's set");
        o.Add(7, 1);
        Assert.That(o.Sets.Ids, Is.EqualTo(new[] { 90, 10 }));
        o.Remove(7);
        Assert.That(o.Shown, Is.EqualTo(90));
    }

    [Test]
    public void TheOwnAddUserTwiceOnAFieldGivesASetOnce()
    {
        var o = new Own();
        o.Add(1, 1);
        o.Add(2, 2);
        o.List.ClearAll();
        Assert.That((o.Shown, o.Sets.Ids.Count), Is.EqualTo((0, 0)));
        o.Add(1, 1);
        Assert.That(o.Sets.Ids, Is.EqualTo(new[] { 10 }));
    }

    [Test]
    public void WithTheBodyBoundLateTheListsSetsComeAboveTheMounts()
    {
        var o = new Own { BindPending = true };   // a login with the effects on
        o.List.ClearAll();
        o.Add(1, 1);
        o.Add(2, 2);
        o.Add(4, 4);
        o.Remove(2);
        Assert.That((o.Applied.Count, o.Sets.Ids.Count), Is.EqualTo((0, 0)), "nothing before the body");
        o.BindPending = false;
        o.MountOn();
        o.Buffs.Flush();
        Assert.That(o.Sets.Ids, Is.EqualTo(new[] { 90, 10, 10 }));
        o.Buffs.Flush();
        Assert.That(o.Sets.Ids, Has.Count.EqualTo(3), "once");
        o.Remove(1);
        o.Remove(4);
        Assert.That(o.Shown, Is.EqualTo(90));
    }

    [Test]
    public void SetsKeptBackAreAppliedOneByOneSoAnOpenOnesLayoutIsItsOwn()
    {
        // CSkillSystem::AddSkillSet saves the current open set's layout (slotLock 0) from the quick slots: they must show that set
        var table = SkillSetTable.Load(XDocument.Parse("""
            <ms2><skillSet id="10" slotLock="0" skillIDs="11" skillLevels="1" /><skillSet id="20" skillIDs="22" skillLevels="1" /></ms2>
            """), _ => true);
        int onSlots = 0;   // the set the quick slots show, 0 for the player's own
        var saved = new List<(int Set, int OnSlots)>();
        SkillSetList sets = null;
        sets = new SkillSetList { SaveKeySetting = _ => saved.Add((sets.Current.Id, onSlots)) };
        bool pending = true;
        var buffs = new BuffSkillSets(sets, () => table, () => onSlots = sets.Current?.Id ?? 0, () => pending);
        var list = new AdditionalBuffList((id, _) => new AdditionalLevelData { SkillSetId = (int)id * 10 }) { OwnerIsMyPc = true, SkillSets = buffs };
        AddTo(list, 1, 1);
        AddTo(list, 2, 2);
        pending = false;
        buffs.Flush();
        Assert.That(saved, Is.EqualTo(new[] { (10, 10) }));
        Assert.That(onSlots, Is.EqualTo(20));
    }

    [Test]
    public void AnotherPcsEffectLeavesTheOwnQuickSlotsAlone()
    {
        var o = new Own();
        var other = new AdditionalBuffList((_, _) => new AdditionalLevelData { SkillSetId = 10 });
        AddTo(other, 1, 1);
        other.Remove(1, 5);
        Assert.That(o.Applied, Is.Empty);
    }

    [Test]
    public void AHeldKeyCastsTheOtherSlotOnceTheSetGoes()
    {
        // MyPC::FUN_141526730 asks GetSkillIdByKey on each poll: a key held over the end of the effect picks what its slot has now;
        // the running cast ends by its own key (m_nA4) and skill
        var o = new Own();
        var poll = new HeldKeyPoll();
        var job = new SkillData { Id = 1 };
        var giant = new SkillData { Id = 11 };
        SkillData Of(int key) => o.Shown == 10 ? giant : job;
        var bound = new List<int> { 30 };
        int Pick(uint tick) => poll.Pick(bound, true, _ => true, _ => false, Of, true, tick);
        o.Add(1, 1);
        Assert.That((Pick(100), Of(30).Id), Is.EqualTo((30, 11u)));
        o.Remove(1);
        Assert.That((Pick(200), Of(30).Id), Is.EqualTo((30, 1u)));
        Assert.That(poll.HeldCount, Is.EqualTo(1), "the key's hold goes on");
    }
}
