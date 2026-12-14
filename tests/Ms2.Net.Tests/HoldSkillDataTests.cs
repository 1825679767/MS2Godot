using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>StateMoveSkill::vfunc_38 (statemanager.cpp:745-754) sends a StateHold without a level row of its data's skill to
/// the fallback. Every StateHoldData the client makes keeps the ctor's skill 0x1312d1f level 1 (stateholddata.cpp:106-110):
/// the table has that row, so a retail hold never falls back. Needs MS2_DATA; skipped otherwise.</summary>
[DataFixture]
public class HoldSkillDataTests {
    [Test]
    [GameData]
    public void HoldSkillLevelRowIsInTheSkillTable() {
        using var packs = new PackSet(DataSets.Dir());
        var t = Ms2.Ui.GameTables.Shared(packs, "en");
        Assert.That(t.Skills.Skills.GetSkillLevelData((uint) Ms2.Net.Replay.RemotePcStates.HoldSkill, 1), Is.Not.Null);
    }
}
