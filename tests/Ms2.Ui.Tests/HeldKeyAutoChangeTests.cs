using System.Xml.Linq;
using Ms2.Net.Packets;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// MyPC::FUN_141526730's auto loop (mypc.cpp:1820-1840): with feature 0xca a key's skill goes through the changeSkill swap
/// (MyPC::FUN_141526c80 at GetSkillLevel, :1824-1828) before the loop reads the row for the press or key-down kind, so a held
/// key whose skill swaps to a press-only skill is not picked while held.
/// </summary>
public class HeldKeyAutoChangeTests
{
    const int KeyA = 0x1e;

    // 40 is a key-down skill that swaps to 41 under effect 900 (overlap 1, sign 1: equal); 41 is press-only (immediateActive)
    const string Held40 = "<skill id=\"40\"><basic mainType=\"1\"><stateAttr keyIsDown=\"1\"/>"
        + "<changeSkill changeSkillCheckEffectID=\"900\" changeSkillCheckEffectLevel=\"0\" changeSkillCheckEffectOverlapCount=\"1\""
        + " changeSkillID=\"41\" changeSkillCheckEffectCompareFunc=\"1\"/></basic><level value=\"1\"/></skill>";
    const string Press41 = "<skill id=\"41\"><basic mainType=\"1\"><kinds immediateActive=\"1\"/><stateAttr keyIsDown=\"0\"/></basic>"
        + "<level value=\"1\"/></skill>";

    static SkillTables Skills() => new(JobTable.Empty, new SkillDataTable(() => new[]
        { XDocument.Parse("<ms2>" + Held40 + Press41 + "</ms2>") }, (e, n, _) => e.Elements(n).ToList()));

    AdditionalBuffList buffs;
    SlotWorld w;
    readonly HashSet<int> features = new();

    [SetUp]
    public void SetUp()
    {
        features.Clear();
        buffs = new AdditionalBuffList((_, level) => new AdditionalLevelData { Level = level });
        var t = Skills();
        w = new SlotWorld
        {
            Tables = t, Jobs = new JobSystem(t), Level = 10, Hp = 100, Sp = 100, Ep = 100, Field = new SlotField(),
            HasEffect = (id, level, count, compare) => buffs.Has(id, level, count, compare),
            IsFeatureEnabled = features.Contains,
        };
    }

    void Buff900() => buffs.Add(new BuffPacket(BuffPacket.Add, 5, 1, 5, 0, new BuffState(0, 1000, 900, 1, 1, 1), 0));

    [Test]
    public void TheAutoLoopReadsTheSwappedRowOnlyWithFeature0xca()
    {
        Assert.That(SkillCast.AutoPickSkill(w, 0), Is.Null, "no skill on the key");
        Buff900();
        Assert.That(SkillCast.AutoPickSkill(w, 40).Id, Is.EqualTo(40u), "no 0xca: no swap (:1824)");
        features.Add(0xca);
        Assert.That(SkillCast.AutoPickSkill(w, 40).Id, Is.EqualTo(41u), "0xca: FUN_141526c80 swaps to 41");
        buffs = new AdditionalBuffList((_, level) => new AdditionalLevelData { Level = level });
        Assert.That(SkillCast.AutoPickSkill(w, 40).Id, Is.EqualTo(40u), "no effect: the key's own skill");
    }

    [Test]
    public void AHeldKeyWhoseSkillSwapsToAPressOnlySkillIsNotPickedWhileHeld()
    {
        features.Add(0xca);
        Buff900();
        var poll = new HeldKeyPoll();
        var bound = new List<int> { KeyA };
        Func<int, SkillData> own = k => k == KeyA ? w.Tables.GetSkillData(40) : null;
        Func<int, SkillData> auto = k => k == KeyA ? SkillCast.AutoPickSkill(w, 40) : null;
        bool pressed = false;
        Func<int, bool> isDown = k => k == KeyA, wasPressed = k => k == KeyA && pressed;
        Assert.That(poll.Pick(bound, true, isDown, wasPressed, own, true, 100, null, auto), Is.EqualTo(0),
            "held: 41 is press-only (:1831-1838), the hold picks nothing");
        pressed = true;
        Assert.That(poll.Pick(bound, true, isDown, wasPressed, own, true, 110, null, auto), Is.EqualTo(KeyA),
            "the press loop reads the key's own row (:1803-1806)");
        pressed = false;
        buffs = new AdditionalBuffList((_, level) => new AdditionalLevelData { Level = level });
        Assert.That(poll.Pick(bound, true, isDown, wasPressed, own, true, 120, null, auto), Is.EqualTo(KeyA),
            "no swap: the key-down skill counts while held");
    }
}

/// <summary>
/// The whole list for the auto loop's swap: every changeSkill pair (the skill's block and each level's) on both data sets, and
/// those whose target reads another press kind in FUN_141526730's auto loop (:1831-1838: an item kind, recharge or
/// immediateActive skill that is no key-down skill counts only when just pressed). Those pairs are the holds the swap changes.
/// </summary>
[DataFixture]
public class HeldKeyAutoChangeSweepTests
{
    static bool PressOnly(SkillData s) => (s.IsItemKind || s.RechargeMaxCount != 0 || s.ImmediateActive != 0) && !s.KeyIsDown;

    [Test, GameData("kms")]
    public void EveryChangePairsPressKindIsListed()
    {
        foreach (var (dir, name) in new[] { (RcGap.KmsData(), "KMS"), (DataSets.DirOf("MS2_GMS2_DATA"), "GMS2") })
        {
            var t = GameTables.Shared(TestData.Packs(dir), "en").Skills;
            var pairs = new HashSet<(uint, uint)>();
            foreach (var s in t.Skills.Values)
            {
                foreach (var to in s.Change.ChangeSkillId) pairs.Add((s.Id, to));
                foreach (var l in s.Levels)
                    foreach (var to in l.Change.ChangeSkillId) pairs.Add((s.Id, to));
            }
            int missing = 0;
            var differ = new List<string>();
            foreach (var (from, to) in pairs.OrderBy(p => p))
            {
                var a = t.GetSkillData(from);
                var b = t.GetSkillData(to);
                if (b == null) { missing++; continue; }
                if (PressOnly(a) != PressOnly(b))
                    differ.Add($"{from} ({(PressOnly(a) ? "press" : "held")}) -> {to} ({(PressOnly(b) ? "press" : "held")})");
            }
            TestContext.Out.WriteLine($"{name}: {pairs.Count} change pairs, {missing} to no row, {differ.Count} change the press kind");
            foreach (var d in differ) TestContext.Out.WriteLine("  " + d);
            Assert.That(pairs, Is.Not.Empty, $"{name}: the change blocks are read");
        }
    }
}
