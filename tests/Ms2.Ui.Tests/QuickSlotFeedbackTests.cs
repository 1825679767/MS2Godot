using System.Xml.Linq;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// P8 quickslot feedback: instant dirty-flagged slot refresh (deliberate improvement over UIMainPlayerInfo::vfunc_15
/// uimainplayerinfo.cpp:639's 200 ms poll), 0-byte allocation on idle/unchanged flushes, and distinct unusable-slot
/// reason classification (<see cref="SlotDisableReason"/> over SkillSlot::IsDisabled @0x141760c00, skillslot.cpp:1283).
/// </summary>
[DataFixture]
public class QuickSlotFeedbackTests
{
    static List<XElement> Levels(XElement e, string name, string attr) => e.Elements(name).ToList();

    static SkillTables Skills(params string[] skills)
    {
        var doc = XDocument.Parse("<ms2>" + string.Concat(skills) + "</ms2>");
        return new SkillTables(JobTable.Empty, new SkillDataTable(() => new[] { doc }, Levels));
    }

    const string SpSkill = "<skill id=\"100\"><basic mainType=\"1\"><ui icon=\"./icon/100.png\"/>"
        + "<condition useCoolDownShowUI=\"1\"><weapon lh=\"0\" rh=\"52\"/></condition></basic>"
        + "<level value=\"1\" sp=\"30\" cooldown=\"8000\"><motion sequenceName=\"Bow_Attack\"/></level></skill>";
    const string CondSpSkill = "<skill id=\"101\"><basic mainType=\"1\"><ui icon=\"./icon/101.png\"/>"
        + "<condition useCoolDownShowUI=\"1\" sp=\"25\"/></basic>"
        + "<level value=\"1\" cooldown=\"4000\"/></skill>";
    const string EpSkill = "<skill id=\"102\"><basic mainType=\"1\"><ui icon=\"./icon/102.png\"/>"
        + "<condition useCoolDownShowUI=\"1\"/></basic>"
        + "<level value=\"1\" ep=\"40\" cooldown=\"6000\"/></skill>";
    const string BuffSkill = "<skill id=\"103\"><basic mainType=\"1\"><ui icon=\"./icon/103.png\"/>"
        + "<condition useCoolDownShowUI=\"1\"><requireEffect code=\"9001\"/></condition></basic>"
        + "<level value=\"1\" sp=\"10\" cooldown=\"10000\"/></skill>";
    const string BlockedBuffSkill = "<skill id=\"104\"><basic mainType=\"1\"><ui icon=\"./icon/104.png\"/>"
        + "<condition useCoolDownShowUI=\"1\"><hasNotAdditionalEffectGroup id=\"77\"/></condition></basic>"
        + "<level value=\"1\"/></skill>";
    const string BookSkill = "<skill id=\"105\"><basic mainType=\"0\"><ui icon=\"./icon/105.png\"/>"
        + "<condition useCoolDownShowUI=\"1\"/></basic>"
        + "<level value=\"1\" sp=\"15\" cooldown=\"5000\"/></skill>";
    const string PotionSkill = "<skill id=\"200\"><basic mainType=\"3\"><ui icon=\"./icon/200.png\"/></basic><level value=\"1\"/></skill>";

    static readonly Dictionary<int, ItemData> TestItems = new()
    {
        [20000001] = ItemData.Load(20000001, XElement.Parse("<e><property type=\"2\" slotMax=\"100\"/><skill skillID=\"200\"/></e>")),
    };

    static SlotWorld MakeWorld(SkillTables t, params EquipItem[] bag)
    {
        var w = new SlotWorld
        {
            Tables = t,
            ItemData = id => TestItems.GetValueOrDefault(id),
            Jobs = new JobSystem(t),
            Level = 60,
            Hp = 2000,
            Sp = 100,
            Ep = 100,
            Field = new SlotField(),
            Weapon = (52, 0),
            Inventory = bag,
            TabOf = id => TestItems.ContainsKey(id) ? 2 : -1,
        };
        w.CanUseItem = i => w.CanUseItemDefault(i, DateTimeOffset.FromUnixTimeSeconds(1_000_000));
        return w;
    }

    [Test]
    public void DisableReasonDistinguishesSpEpBuffCooldownAndLocked()
    {
        var t = Skills(SpSkill, CondSpSkill, EpSkill, BuffSkill, BlockedBuffSkill, BookSkill, PotionSkill);
        var w = MakeWorld(t, new EquipItem { Uid = 1, Id = 20000001, Amount = 5, InventorySlot = 0 });

        // Usable SP skill -> None
        Assert.That(new SkillSlotState(w, 100, 0, 0).DisableReason(30), Is.EqualTo(SlotDisableReason.None));

        // Cost SP failure (why == 6) -> NoSp
        w.Sp = 10;
        Assert.That(new SkillSlotState(w, 100, 0, 0).DisableReason(30), Is.EqualTo(SlotDisableReason.NoSp));
        // Condition SP failure (why == 0xb) -> NoSp
        Assert.That(new SkillSlotState(w, 101, 0, 0).DisableReason(30), Is.EqualTo(SlotDisableReason.NoSp));
        w.Sp = 100;

        // Cost EP failure (why == 7) -> NoEp
        w.Ep = 20;
        Assert.That(new SkillSlotState(w, 102, 0, 0).DisableReason(30), Is.EqualTo(SlotDisableReason.NoEp));
        w.Ep = 100;

        // Missing required buff (why == 0x14) -> MissingBuff
        Assert.That(new SkillSlotState(w, 103, 0, 0).DisableReason(30), Is.EqualTo(SlotDisableReason.MissingBuff));
        w.HasEnabledEffect = id => id == 9001;
        Assert.That(new SkillSlotState(w, 103, 0, 0).DisableReason(30), Is.EqualTo(SlotDisableReason.None));

        // Blocked by buff group (why == 0x18) -> MissingBuff
        w.HasEnabledEffectGroup = g => g == 77;
        Assert.That(new SkillSlotState(w, 104, 0, 0).DisableReason(30), Is.EqualTo(SlotDisableReason.MissingBuff));
        w.HasEnabledEffectGroup = _ => false;

        // Cooldown -> Cooldown (takes precedence over SP when cooling)
        w.Sp = 0;
        w.CooldownRemain = (id, _) => id == 100 ? 3.5f : 0f;
        Assert.That(new SkillSlotState(w, 100, 0, 0).DisableReason(30), Is.EqualTo(SlotDisableReason.Cooldown));
        w.CooldownRemain = (_, _) => 0f;
        w.Sp = 100;

        // Locked: unlearned book skill, wrong weapon (0x1c), silenced (0x1e), dead (0xc), missing item
        Assert.That(new SkillSlotState(w, 105, 0, 0).DisableReason(30), Is.EqualTo(SlotDisableReason.Locked), "unlearned");
        w.Weapon = (51, 0);
        Assert.That(new SkillSlotState(w, 100, 0, 0).DisableReason(30), Is.EqualTo(SlotDisableReason.Locked), "wrong weapon");
        w.Weapon = (52, 0);
        w.BuffSkillMask = 1u << 1;
        Assert.That(new SkillSlotState(w, 100, 0, 0).DisableReason(30), Is.EqualTo(SlotDisableReason.Locked), "silenced");
        w.BuffSkillMask = 0;
        w.IsDead = true;
        Assert.That(new SkillSlotState(w, 100, 0, 0).DisableReason(30), Is.EqualTo(SlotDisableReason.Locked), "dead");
        w.IsDead = false;
        w.Inventory = Array.Empty<EquipItem>();
        Assert.That(new SkillSlotState(w, 200, 20000001, 1).DisableReason(30), Is.EqualTo(SlotDisableReason.Locked), "missing item");
    }

    /// <summary>Whole-list parity check on KMS and GMS2: DisableReason != None matches IsDisabled on every skill.</summary>
    [Test, GameData]
    public void DisableReasonMatchesIsDisabledAcrossEverySkill()
    {
        var tables = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en").Skills;
        var w = new SlotWorld
        {
            Tables = tables,
            Jobs = new JobSystem(tables),
            HasPc = true,
            Level = 70,
            Hp = 5000,
            Sp = 0,
            Ep = 0,
            Field = new SlotField(),
        };
        int total = 0, noSp = 0, noEp = 0, locked = 0, usable = 0;
        foreach (var s in tables.Skills.Rows)
        {
            total++;
            var state = new SkillSlotState(w, s.Id, 0, 0);
            var reason = state.DisableReason(30);
            Assert.That(reason != SlotDisableReason.None, Is.EqualTo(state.IsDisabled(30)), $"skill {s.Id}");
            switch (reason)
            {
                case SlotDisableReason.None: usable++; break;
                case SlotDisableReason.NoSp: noSp++; break;
                case SlotDisableReason.NoEp: noEp++; break;
                case SlotDisableReason.Locked: locked++; break;
            }
        }
        TestContext.Progress.WriteLine($"skills ({DataSets.Name}): {total} checked (usable={usable}, noSp={noSp}, noEp={noEp}, locked={locked})");
        Assert.That(total, Is.GreaterThan(100));
    }

    [Test, GameData]
    public void FlushSlotRefreshRunsImmediatelyTracksReasonsAndAllocatesZeroBytesWhenIdleOrUnchanged()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var src = TestData.Movies(packs);
        var t = Skills(SpSkill, EpSkill, BuffSkill, BookSkill, PotionSkill);
        var bag = new[] { new EquipItem { Uid = 1, Id = 20000001, Amount = 10, InventorySlot = 0 } };
        var w = MakeWorld(t, bag);

        var serverKeys = new ServerKeyTable();
        var pkt = ServerKeyTable.Write(0, false, Array.Empty<KeyBinding>(), 0, new IReadOnlyList<(int, QuickSlotEntry)>[]
        {
            new[]
            {
                (0, new QuickSlotEntry(100, 0, 0)),      // SP skill
                (1, new QuickSlotEntry(102, 0, 0)),      // EP skill
                (2, new QuickSlotEntry(103, 0, 0)),      // Buff skill
                (3, new QuickSlotEntry(105, 0, 0)),      // Unlearned book skill
                (4, new QuickSlotEntry(200, 20000001, 1)), // Potion item slot
                (6, new QuickSlotEntry(999999, 0, 0)),     // Unmapped/iconless entry (visually empty)
            },
        });
        serverKeys.Apply(new Maple2.PacketLib.Tools.ByteReader(pkt));

        var model = new UiModel(GameTables.Shared(packs, "en"))
        {
            Keys = new KeyTable(packs, "en"),
            HasLocalPlayer = true,
        };
        UiFixture.Apply(model);
        model.ServerKeys = serverKeys;
        var c = new MainPlayerInfoController { SlotWorld = () => w };
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, string.Join("; ", rt.Errors));
        for (int i = 0; i < 6; i++) p.Tick();

        // Initial binding classified each slot and left empty slot 5 as None
        Assert.That(c.SlotReason(0), Is.EqualTo(SlotDisableReason.None));
        Assert.That(c.SlotReason(1), Is.EqualTo(SlotDisableReason.None));
        Assert.That(c.SlotReason(2), Is.EqualTo(SlotDisableReason.MissingBuff));
        Assert.That(c.SlotReason(3), Is.EqualTo(SlotDisableReason.Locked));
        Assert.That(c.SlotReason(5), Is.EqualTo(SlotDisableReason.None), "empty slot stays None");
        Assert.That(c.SlotReason(6), Is.EqualTo(SlotDisableReason.None), "iconless slot shows no unusable cue");

        // Drop SP -> OnStatus queues refresh immediately; HasPendingSlotRefresh becomes true and FlushSlotRefresh clears it
        w.Sp = 5;
        model.Player.SpCur = 5;
        model.Notify(StatusEvent.Sp);
        Assert.That(c.HasPendingSlotRefresh, Is.True);
        int v0 = c.SlotReasonsVersion;
        c.FlushSlotRefresh();
        Assert.That(c.HasPendingSlotRefresh, Is.False);
        Assert.That(c.SlotReason(0), Is.EqualTo(SlotDisableReason.NoSp));
        Assert.That(c.SlotReason(6), Is.EqualTo(SlotDisableReason.None), "iconless slot stays None after FlushSlotRefresh");
        Assert.That(c.SlotReasonsVersion, Is.GreaterThan(v0));

        // Switching from NoSp -> Cooldown while still gray bumps SlotReasonsVersion without needing a 200 ms delay
        w.CooldownRemain = (id, _) => id == 100 ? 4f : 0f;
        int v1 = c.SlotReasonsVersion;
        c.QueueSlotRefresh(MainPlayerInfoController.RefreshGray);
        c.FlushSlotRefresh();
        Assert.That(c.SlotReason(0), Is.EqualTo(SlotDisableReason.Cooldown));
        Assert.That(c.SlotReasonsVersion, Is.GreaterThan(v1));

        // Restore usable state
        w.CooldownRemain = (_, _) => 0f;
        w.Sp = 100;
        c.QueueSlotRefresh(MainPlayerInfoController.RefreshGray);
        c.FlushSlotRefresh();
        Assert.That(c.SlotReason(0), Is.EqualTo(SlotDisableReason.None));

        // HP 0 <-> >0 flip queues RefreshGray even without SpConsumeChangeHpRate so death/revive flips immediately
        w.Hp = 0;
        model.Player.HpCur = 0;
        model.Notify(StatusEvent.Hp);
        Assert.That(c.HasPendingSlotRefresh, Is.True, "HP drop to 0 must queue slot refresh");
        c.FlushSlotRefresh();
        Assert.That(c.SlotReason(0), Is.EqualTo(SlotDisableReason.Locked));
        w.Hp = 2000;
        model.Player.HpCur = 2000;
        model.Notify(StatusEvent.Hp);
        Assert.That(c.HasPendingSlotRefresh, Is.True, "HP revive from 0 must queue slot refresh");
        c.FlushSlotRefresh();
        Assert.That(c.SlotReason(0), Is.EqualTo(SlotDisableReason.None));

        // Collapsing skill/common quickslot rows updates VisibleSlotMask with 0 B allocated
        uint maskExpanded = c.VisibleSlotMask();
        Assert.That(maskExpanded, Is.Not.Zero);
        c.Host.Invoke("expansionSlotActive", true, true);
        for (int i = 0; i < 3; i++) p.Tick();
        uint maskCollapsed = c.VisibleSlotMask();
        Assert.That(maskCollapsed, Is.Not.EqualTo(maskExpanded), "collapsing quickslot rows must change VisibleSlotMask");
        long visBytes = Alloc.Least(() =>
        {
            for (int k = 0; k < 200; k++) _ = c.VisibleSlotMask();
        });
        Assert.That(visBytes, Is.EqualTo(0), "VisibleSlotMask must allocate 0 B");
        c.Host.Invoke("expansionSlotActive", false, false);
        for (int i = 0; i < 3; i++) p.Tick();
        Assert.That(c.VisibleSlotMask(), Is.EqualTo(maskExpanded), "re-expanding quickslot rows restores VisibleSlotMask");

        // Allocation guard: 0 B when idle (pendingRefresh == 0)
        long idleBytes = Alloc.Least(() =>
        {
            for (int k = 0; k < 200; k++) c.FlushSlotRefresh();
        });
        Assert.That(idleBytes, Is.EqualTo(0), "idle FlushSlotRefresh must allocate 0 B");

        // Allocation guard: 0 B when dirty (SP/EP/bag ticks) and no slot state changed across 25 slots incl. item slots
        long unchangedBytes = Alloc.Least(() =>
        {
            for (int k = 0; k < 50; k++)
            {
                c.QueueSlotRefresh(MainPlayerInfoController.RefreshGray | MainPlayerInfoController.RefreshItemCount | MainPlayerInfoController.RefreshRecharge);
                c.FlushSlotRefresh();
            }
        });
        TestContext.Progress.WriteLine($"FlushSlotRefresh ({DataSets.Name}): idle={idleBytes} B/200, dirty-unchanged={unchangedBytes} B/50");
        Assert.That(unchangedBytes, Is.EqualTo(0), "dirty-unchanged FlushSlotRefresh must allocate 0 B");
    }
}
