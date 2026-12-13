using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>Holding a shoulder button on the pad shows the quick slot combination box (GitHub issue #129): the client's
/// WasKeyPressedGated calls UIMainPlayerInfo::ShowModifiedKeySelect (@0x1419f22a0, uimainplayerinfo.cpp:1177-1198), which hands the
/// movie { index, bPress, showSkillName, slotNames } for the combination's eight slots; the movie draws the box, the arrow and the
/// highlight. Before, nothing called the movie, so a held combination showed nothing.</summary>
public partial class HudTests
{
    /// <summary>Quick slots 0..23 each holding a different named skill (24 = the pad bar's three rows of eight).</summary>
    static (UiModel M, uint[] Skills) PadSlotModel()
    {
        var m = Model();
        var ids = new List<uint>();
        for (uint id = 10000001; ids.Count < 24 && id < 11999999; id++)
            if (m.Tables.SkillName(id).Length > 0 && m.Tables.Skills.GetSkillData(id) != null) ids.Add(id);
        Assert.That(ids, Has.Count.EqualTo(24), "named skills to fill the three rows");
        var entries = new List<(int, QuickSlotEntry)>();
        for (int i = 0; i < 24; i++) entries.Add((i, new QuickSlotEntry((int)ids[i], 0, 0)));
        var t = new ServerKeyTable();
        t.Apply(new Maple2.PacketLib.Tools.ByteReader(ServerKeyTable.Write(0, false, Array.Empty<KeyBinding>(), 0,
            new IReadOnlyList<(int, QuickSlotEntry)>[] { entries })));
        m.ServerKeys = t; m.Keys.Apply(t);
        m.Keys.LoadDefaultPadKeys(1);                                           // the Xbox pad file: L1, L2 and R2 carry the rows
        return (m, ids.ToArray());
    }

    [Test, GameData]
    public void EveryShoulderCombinationShowsItsBoxWithItsSlotsSkillNames()
    {
        var (m, ids) = PadSlotModel();
        var c = new MainPlayerInfoController { Send = _ => { }, SlotExpand = true, SlotWorld = () => new Ms2.Ui.Skills.SlotWorld { Tables = m.Tables.Skills, HasPc = true, Level = 99 } };
        var h = Load(c, m);
        var list = h.Get(h.Child("m_slot"), "m_gamePadSkillCommon");
        Assert.That(list, Is.InstanceOf<AsObject>(), "the pad skill list");
        int combos = 0;
        for (int i = 0; i < 3; i++)
        {
            int key = (int)m.Keys.FindKeyByActionAndPriority(800001 + i, 2);
            Assert.That(key, Is.InRange(0x96, 0x99), "the combination " + i + "'s shoulder key");
            c.ShowModifiedKeySelect(key, true);
            for (int p = 0; p < 40; p++) h.Player.Tick();
            Assert.That(Rt.ToString(h.Get(h.Get(list, "m_gamePadSelected" + (i + 1)), "currentLabel")), Is.EqualTo("show"), "combination " + i + " highlights its slots");
            var box = h.Get(list, "m_skillDesc" + (i + 1));
            Assert.That(Rt.ToBoolean(h.Get(box, "visible")), Is.True, "the skill name box is shown");
            string Name(string side, int n) => Rt.ToString(h.Get(h.Get(h.Get(box, side), "m_desc" + n), "text"));
            if (i < 2)
            {
                for (int k = 0; k < 4; k++) Assert.That(Name("m_left", k + 1), Is.EqualTo(m.Tables.SkillName(ids[i * 8 + k])), $"combination {i} left {k}");
                for (int k = 0; k < 4; k++) Assert.That(Name("m_right", k + 1), Is.EqualTo(m.Tables.SkillName(ids[i * 8 + 4 + k])), $"combination {i} right {k}");
            }
            combos++;
            c.ShowModifiedKeySelect(key, false);
            for (int p = 0; p < 40; p++) h.Player.Tick();
            Assert.That(Rt.ToString(h.Get(h.Get(list, "m_gamePadSelected" + (i + 1)), "currentLabel")), Is.EqualTo("hide"), "released: hidden again");
            Assert.That(Rt.ToBoolean(h.Get(box, "visible")), Is.False);
        }
        Assert.That(combos, Is.EqualTo(3));
    }

    [Test, GameData]
    public void TheNameBoxFollowsTheGamepadShowSkillNameOption()
    {
        var (m, _) = PadSlotModel();
        bool show = false;
        var c = new MainPlayerInfoController { Send = _ => { }, SlotExpand = true, ShowSkillName = () => show, SlotWorld = () => new Ms2.Ui.Skills.SlotWorld { Tables = m.Tables.Skills, HasPc = true, Level = 99 } };
        var h = Load(c, m);
        var list = h.Get(h.Child("m_slot"), "m_gamePadSkillCommon");
        int key = (int)m.Keys.FindKeyByActionAndPriority(800001, 2);
        c.ShowModifiedKeySelect(key, true);
        for (int p = 0; p < 40; p++) h.Player.Tick();
        Assert.That(Rt.ToBoolean(h.Get(h.Get(list, "m_skillDesc1"), "visible")), Is.False, "bShowSkillName off: no names, the highlight stays");
        Assert.That(Rt.ToString(h.Get(h.Get(list, "m_gamePadSelected1"), "currentLabel")), Is.EqualTo("show"));
    }

    [Test, GameData]
    public void ASlotTheBagLacksAndAnUnboundShoulderKeyGiveEmptyNames()
    {
        var (m, _) = PadSlotModel();
        var c = new MainPlayerInfoController { Send = _ => { }, SlotExpand = true, SlotWorld = () => new Ms2.Ui.Skills.SlotWorld { Tables = m.Tables.Skills, HasPc = true, Level = 99 } };
        Load(c, m);
        Assert.That(c.SlotDisplayName(-1), Is.Empty);
        Assert.That(c.SlotDisplayName(MainPlayerInfoController.SlotCount), Is.Empty);
        Assert.That(c.SlotDisplayName(0), Is.Not.Empty);
    }
}
