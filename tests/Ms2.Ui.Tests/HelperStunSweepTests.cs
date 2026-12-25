using Ms2.Net.Packets;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Every effect level with a &lt;Motion stun&gt; (m_motion.m_nStun, additionalactionadditional.cpp:1103-1104), put on the own
/// mount's and the own construction guide's own lists: each list's Update latches it for a PCBase that is not a PC
/// (FUN_1409713b0, additionalcli_2.cpp:786-835), and the mount's and the guide's Unk_PCMove gate then read nothing
/// (FUN_141683ef0, unit_141682f80.cpp:509-511): <see cref="InputBlock.RideeKeysBlocked"/>, <see cref="InputBlock.GuideKeysBlocked"/>
/// and, riding, <see cref="InputBlock.ClickedMoveBlocked"/>. The counts pin the list: levels, effects, and the levels of each
/// stun value.
/// </summary>
[DataFixture]
[NonParallelizable]   // sets the InputBlock hooks
public class HelperStunSweepTests
{
    [GameData]
    [DataCase("MS2_DATA", 358, 270, "1 258, 2 19, 3 28, 4 6, 5 2, 6 9, 7 12, 8 2, 99 22")]
    [DataCase("MS2_CMS2_DATA", 361, 273, "1 258, 2 21, 3 28, 4 6, 5 2, 6 9, 7 13, 8 2, 99 22")]
    [DataCase("MS2_GMS2_DATA", 355, 268, "1 255, 2 19, 3 28, 4 6, 5 2, 6 9, 7 12, 8 2, 99 22")]
    public void EveryStunLevelShutsTheMountsAndTheGuidesKeys(string variable, int levels, int effects, string byValue)
    {
        if (variable == "MS2_DATA") DataSets.IgnoreWhenKmsSlotHoldsGms2Data("the KMS counts pin the KMS additional-effect table");
        var packs = TestData.Packs(RcGap.Data(variable));
        var rows = new List<AdditionalLevelData>();
        var ids = new HashSet<uint>();
        var values = new SortedDictionary<uint, int>();
        foreach (var d in GameTables.NewAdditionalTable(packs).LoadAll())
            foreach (var l in d.Levels)
            {
                if (l.Stun == 0) continue;
                rows.Add(l);
                ids.Add(d.Id);
                values[l.Stun] = values.GetValueOrDefault(l.Stun) + 1;
            }

        var savedRidee = InputBlock.RideeStunned;
        var savedGuide = InputBlock.GuideStunned;
        var savedRiding = InputBlock.OwnRiding;
        var savedDead = InputBlock.OwnDead;
        var bad = new List<string>();
        try
        {
            InputBlock.OwnDead = () => false;
            InputBlock.OwnRiding = () => true;
            foreach (var l in rows)
            {
                AdditionalLevelData Level(uint id, ushort level) => id == l.Parent.Id && level == l.Level ? l : null;
                var mount = new AdditionalBuffList(Level);
                var guide = new AdditionalBuffList(Level);
                InputBlock.RideeStunned = () => mount.IsStunned;
                InputBlock.GuideStunned = () => guide.IsStunned;
                if (InputBlock.RideeKeysBlocked || InputBlock.ClickedMoveBlocked || InputBlock.GuideKeysBlocked)
                {
                    bad.Add($"{l.Parent.Id} lv {l.Level}: shut before its buff");
                    continue;
                }
                var add = new BuffPacket(BuffPacket.Add, 5, 1, 7, 0, new BuffState(0, 1000, l.Parent.Id, l.Level, 1, 1), 0);
                mount.Add(add);
                guide.Add(add);
                mount.UpdateStun(true, false);
                guide.UpdateStun(true, false);
                if (!InputBlock.RideeKeysBlocked || !InputBlock.ClickedMoveBlocked || !InputBlock.GuideKeysBlocked)
                    bad.Add($"{l.Parent.Id} lv {l.Level} stun {l.Stun}");
            }
        }
        finally
        {
            InputBlock.RideeStunned = savedRidee;
            InputBlock.GuideStunned = savedGuide;
            InputBlock.OwnRiding = savedRiding;
            InputBlock.OwnDead = savedDead;
        }

        Assert.That(bad, Is.Empty, "levels whose stun did not shut the helpers' keys");
        Assert.That((rows.Count, ids.Count, string.Join(", ", values.Select(kv => $"{kv.Key} {kv.Value}"))),
            Is.EqualTo((levels, effects, byValue)));
    }
}
