using System.Text;
using System.Xml.Linq;
using Ms2.Audio;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// P15 cooldown-ready alerts and inactive hotbar page cooldown tracker:
/// threshold filtering (&lt; threshold ignored, &gt;= threshold triggers once per group), 250 ms chime debounce,
/// inactive-page tracking/auto-hide/page-switch/skill-set-lock, 0 B/frame when idle or ticking, and KMS+GMS2
/// sound/skill verification.
/// </summary>
[DataFixture]
public class CooldownFeedbackTrackerTests
{
    static SkillDataTable SyntheticTable() => new(() => new[] { XDocument.Parse("<ms2>"
        + "<skill id=\"100\"><basic mainType=\"1\"><stateAttr cooldownGroupID=\"7\"/><condition useCoolDownShowUI=\"1\"/><ui icon=\"./icon/100.png\"/></basic>"
        + "<level value=\"1\" cooldown=\"12000\"/></skill>"
        + "<skill id=\"101\"><basic mainType=\"1\"><stateAttr cooldownGroupID=\"7\"/><condition useCoolDownShowUI=\"1\"/><ui icon=\"./icon/101.png\"/></basic>"
        + "<level value=\"1\" cooldown=\"12000\"/></skill>"
        + "<skill id=\"102\"><basic mainType=\"1\"><condition useCoolDownShowUI=\"1\"/><ui icon=\"./icon/102.png\"/></basic>"
        + "<level value=\"1\" cooldown=\"4000\"/></skill>"
        + "<skill id=\"103\"><basic mainType=\"1\"><condition useCoolDownShowUI=\"1\"/><ui icon=\"./icon/103.png\"/></basic>"
        + "<level value=\"1\" cooldown=\"10000\"/></skill>"
        + "<skill id=\"104\"><basic mainType=\"1\"><condition useCoolDownShowUI=\"1\"/><ui icon=\"./icon/104.png\"/></basic>"
        + "<level value=\"1\" cooldown=\"20000\"/></skill>"
        + "<skill id=\"105\"><basic mainType=\"1\"><condition useCoolDownShowUI=\"0\"/><ui icon=\"./icon/105.png\"/></basic>"
        + "<level value=\"1\" cooldown=\"15000\"/></skill>"
        + "<skill id=\"106\"><basic mainType=\"1\"><condition useCoolDownShowUI=\"1\"/><ui icon=\"./icon/106.png\"/></basic>"
        + "<level value=\"1\" cooldown=\"2000\"/></skill>"
        + "</ms2>") }, (e, n, _) => e.Elements(n).ToList());

    static ServerKeyTable Pages(int currentPage, params (int Slot, int SkillId)[][] pageDefs)
    {
        var list = new List<IReadOnlyList<(int, QuickSlotEntry)>>();
        foreach (var pd in pageDefs)
        {
            var entries = new List<(int, QuickSlotEntry)>();
            foreach (var (slot, sid) in pd) entries.Add((slot, new QuickSlotEntry(sid, 0, 0)));
            list.Add(entries);
        }
        var bytes = ServerKeyTable.Write(0, false, Array.Empty<KeyBinding>(), currentPage, list);
        var t = new ServerKeyTable();
        t.Apply(new Maple2.PacketLib.Tools.ByteReader(bytes));
        return t;
    }

    [Test]
    public void ReadyAlertFiltersByThresholdDeduplicatesGroupAndDebouncesSound()
    {
        var table = SyntheticTable();
        var cool = new SkillCooltimes(table.GetSkillData);
        var keys = Pages(0, new[] { (0, 100), (1, 102), (2, 103), (3, 104), (4, 105) });
        uint serverNow = 1000, uiNow = 1000;
        var sounds = new List<string>();
        var tracker = new CooldownFeedbackTracker(
            table.GetSkillData,
            id => table.GetSkillData(id)?.GetLevelData(1)?.Cooldown,
            id => "Skill" + id,
            () => cool,
            () => keys,
            () => serverNow,
            () => uiNow,
            sounds.Add);
        cool.Started += tracker.OnCooldownStarted;
        cool.Ended += tracker.OnCooldownEnded;

        // Default off: threshold 0 fires nothing
        cool.SetDuration(serverNow, 103, 10f);
        serverNow += 10000; uiNow += 10000;
        cool.Update(serverNow);
        Assert.That(tracker.Alerts, Is.Empty);
        Assert.That(sounds, Is.Empty);

        // Enable at 8s threshold: 4s skill (< 8s) and hidden-UI 15s skill are ignored
        tracker.ReadyThresholdSeconds = 8;
        cool.SetDuration(serverNow, 102, 4f);
        cool.SetDuration(serverNow, 105, 15f);
        serverNow += 15000; uiNow += 15000;
        cool.Update(serverNow);
        Assert.That(tracker.Alerts, Is.Empty, "below threshold and non-UI cooldowns ignored");
        Assert.That(sounds, Is.Empty);

        // Group cooldown (100 and 101 share group 7): both ending at once triggers only 1 alert & 1 sound
        cool.SetDuration(serverNow, 100, 12f);
        serverNow += 12000; uiNow += 12000;
        cool.Update(serverNow);
        // Simulate a duplicate end event for sibling 101 in the same cooldown group within 50 ms
        uiNow += 50;
        tracker.OnCooldownEnded(table.GetSkillData(101).CooldownKey);
        Assert.That(tracker.Alerts.Count, Is.EqualTo(1), "group deduplicated to 1 alert");
        Assert.That(tracker.Alerts[0].SkillId, Is.EqualTo(100u));
        Assert.That(sounds.Count, Is.EqualTo(1));
        Assert.That(sounds[0], Is.EqualTo(CooldownFeedbackTracker.ReadySoundKey));

        // Distinct long-CD skill (103) ending 100 ms later shows visual alert but debounces sound (< 250 ms)
        cool.SetDuration(serverNow, 103, 10f);
        serverNow += 10000; uiNow += 100;
        cool.Update(serverNow);
        Assert.That(tracker.Alerts.Count, Is.EqualTo(2), "distinct skill adds second visual alert");
        Assert.That(sounds.Count, Is.EqualTo(1), "sound debounced within 250 ms");

        // Third skill (104) ending 300 ms after last sound plays sound again
        cool.SetDuration(serverNow, 104, 20f);
        serverNow += 20000; uiNow += 300;
        cool.Update(serverNow);
        Assert.That(tracker.Alerts.Count, Is.EqualTo(3));
        Assert.That(sounds.Count, Is.EqualTo(2), "sound plays again past 250 ms debounce");

        // Alerts expire cleanly after AlertDurationMs
        uiNow += CooldownFeedbackTracker.AlertDurationMs + 10;
        Assert.That(tracker.Tick(), Is.False);
        Assert.That(tracker.Alerts, Is.Empty);
    }

    [Test]
    public void ServerSyncedCooldownWithZeroStartUsesSkillBaseDurationAndRespectsThreshold()
    {
        var table = SyntheticTable();
        var cool = new SkillCooltimes(table.GetSkillData);
        // Page 1 (active): skill 100; Page 2 (inactive): 2s skill 106 and 10s skill 103
        var keys = Pages(0, new[] { (0, 100) }, new[] { (0, 106), (1, 103) });
        uint serverNow = 500_000u, uiNow = 10_000u;
        var sounds = new List<string>();
        var tracker = new CooldownFeedbackTracker(
            table.GetSkillData,
            id => table.GetSkillData(id)?.GetLevelData(1)?.Cooldown,
            id => "Skill" + id,
            () => cool,
            () => keys,
            () => serverNow,
            () => uiNow,
            sounds.Add)
        {
            ReadyThresholdSeconds = 8,
            InactiveBarEnabled = true,
        };
        cool.Started += tracker.OnCooldownStarted;
        cool.Ended += tracker.OnCooldownEnded;

        // Server SkillCooldown packet uses SetEnd(key, end, now) with Start == 0 -> c.Total == End * 0.001f (~502s)
        ulong key106 = table.GetSkillData(106).CooldownKey;
        ulong key103 = table.GetSkillData(103).CooldownKey;
        cool.SetEnd(key106, serverNow + 2000u, serverNow);
        cool.SetEnd(key103, serverNow + 10000u, serverNow);

        // Off-bar entries must use the skill's base cooldown (2s / 10s), NOT raw End * 0.001f (~502s / 510s)
        Assert.That(tracker.OffBarCount, Is.EqualTo(2));
        Assert.That(tracker.OffBarAt(0).SkillId, Is.EqualTo(106u));
        Assert.That(tracker.OffBarAt(0).TotalSeconds, Is.EqualTo(2f).Within(0.01f), "RebuildOffBar must not use Start==0 End*0.001f");
        Assert.That(tracker.OffBarAt(1).SkillId, Is.EqualTo(103u));
        Assert.That(tracker.OffBarAt(1).TotalSeconds, Is.EqualTo(10f).Within(0.01f));

        // Tick must not overwrite TotalSeconds with Start==0 End*0.001f either
        serverNow += 500u; uiNow += 500u;
        tracker.Tick();
        Assert.That(tracker.OffBarAt(0).TotalSeconds, Is.EqualTo(2f).Within(0.01f), "Tick must keep skill base duration");
        Assert.That(tracker.OffBarAt(1).TotalSeconds, Is.EqualTo(10f).Within(0.01f));

        // 2s skill ending must NOT bypass the 8s+ threshold even though c.Total == 502f
        serverNow += 1600u; uiNow += 1600u;
        cool.Update(serverNow);
        Assert.That(tracker.Alerts, Is.Empty, "2s server-synced cooldown must not fire at 8s+ threshold");
        Assert.That(sounds, Is.Empty);

        // 10s server-synced skill ending SHOULD still fire at 8s+ threshold
        serverNow += 8500u; uiNow += 8500u;
        cool.Update(serverNow);
        Assert.That(tracker.Alerts.Count, Is.EqualTo(1));
        Assert.That(tracker.Alerts[0].SkillId, Is.EqualTo(103u));
        Assert.That(sounds.Count, Is.EqualTo(1));
    }

    [Test]
    public void OffBarTrackerShowsOnlyCoolingInactivePageSkillsAndAutoHides()
    {
        var table = SyntheticTable();
        var cool = new SkillCooltimes(table.GetSkillData);
        // Page 1 (active, idx 0): skills 100, 102
        // Page 2 (idx 1): skills 100 (duplicate of active page!), 103 (10s), 105 (hidden UI)
        // Page 3 (idx 2): skills 104 (20s), 103 (duplicate of page 2 -> keeps lowest page 2)
        var keys = Pages(0,
            new[] { (0, 100), (1, 102) },
            new[] { (0, 100), (1, 103), (2, 105) },
            new[] { (0, 104), (1, 103) });
        uint serverNow = 1000, uiNow = 1000;
        var tracker = new CooldownFeedbackTracker(
            table.GetSkillData,
            id => table.GetSkillData(id)?.GetLevelData(1)?.Cooldown,
            id => "Skill" + id,
            () => cool,
            () => keys,
            () => serverNow,
            () => uiNow);
        cool.Started += tracker.OnCooldownStarted;
        cool.Ended += tracker.OnCooldownEnded;

        // Default off: nothing tracked
        cool.SetDuration(serverNow, 100, 12f);
        cool.SetDuration(serverNow, 103, 10f);
        cool.SetDuration(serverNow, 104, 20f);
        cool.SetDuration(serverNow, 105, 15f);
        Assert.That(tracker.OffBarCount, Is.Zero, "off by default");

        // Enable: shows 103 (P2, 10s) and 104 (P3, 20s) sorted ascending; excludes 100 (on active page) and 105 (hidden UI)
        tracker.InactiveBarEnabled = true;
        tracker.OnQuickSlotsChanged();
        Assert.That(tracker.OffBarCount, Is.EqualTo(2));
        Assert.That(tracker.OffBarAt(0).SkillId, Is.EqualTo(103u));
        Assert.That(tracker.OffBarAt(0).PageNumber, Is.EqualTo(2));
        Assert.That(tracker.OffBarAt(0).DisplayText, Is.EqualTo("10s"));
        Assert.That(tracker.OffBarAt(1).SkillId, Is.EqualTo(104u));
        Assert.That(tracker.OffBarAt(1).PageNumber, Is.EqualTo(3));
        Assert.That(tracker.OffBarAt(1).DisplayText, Is.EqualTo("20s"));

        // Switch active page to Page 2 (idx 1): now 103 is on active page, 100 is still on active page, only 104 (P3) stays
        keys.SetCurrentPage(1);
        tracker.OnQuickSlotsChanged();
        Assert.That(tracker.OffBarCount, Is.EqualTo(1));
        Assert.That(tracker.OffBarAt(0).SkillId, Is.EqualTo(104u));

        // Skill-set lock suppresses off-bar strip
        keys.Locked = true;
        tracker.OnQuickSlotsChanged();
        Assert.That(tracker.OffBarCount, Is.Zero, "locked skill-set hides off-bar strip");
        keys.Locked = false;
        keys.SetCurrentPage(0);
        tracker.OnQuickSlotsChanged();
        Assert.That(tracker.OffBarCount, Is.EqualTo(2));

        // Advance past 103's cooldown (10s) -> 103 drops, 104 shows "10s"
        serverNow += 10000;
        cool.Update(serverNow);
        Assert.That(tracker.Tick(), Is.True);
        Assert.That(tracker.OffBarCount, Is.EqualTo(1));
        Assert.That(tracker.OffBarAt(0).SkillId, Is.EqualTo(104u));
        Assert.That(tracker.OffBarAt(0).DisplayText, Is.EqualTo("10s"));

        // Advance past 104's cooldown -> auto-hides completely
        serverNow += 10500;
        cool.Update(serverNow);
        Assert.That(tracker.Tick(), Is.False);
        Assert.That(tracker.OffBarCount, Is.Zero);
    }

    [Test]
    public void TickAllocatesZeroBytesWhenIdleAndWhileTickingOffBarCooldowns()
    {
        var table = SyntheticTable();
        var cool = new SkillCooltimes(table.GetSkillData);
        var keys = Pages(0, new[] { (0, 102) }, new[] { (0, 103), (1, 104) });
        uint serverNow = 1000, uiNow = 1000;
        var tracker = new CooldownFeedbackTracker(
            table.GetSkillData,
            id => table.GetSkillData(id)?.GetLevelData(1)?.Cooldown,
            id => "Skill" + id,
            () => cool,
            () => keys,
            () => serverNow,
            () => uiNow)
        {
            ReadyThresholdSeconds = 8,
            InactiveBarEnabled = true,
        };
        cool.Started += tracker.OnCooldownStarted;
        cool.Ended += tracker.OnCooldownEnded;

        // Idle Tick: 0 B
        long idleBytes = Alloc.Least(() =>
        {
            for (int i = 0; i < 300; i++) tracker.Tick();
        });
        Assert.That(idleBytes, Is.EqualTo(0), "idle Tick must allocate 0 B");

        // Active ticking across tenths and whole-second boundaries: 0 B
        cool.SetDuration(serverNow, 103, 6f);
        cool.SetDuration(serverNow, 104, 15f);
        tracker.Tick();   // warm up
        long tickBytes = Alloc.Least(() =>
        {
            uint t0 = serverNow;
            for (int i = 0; i < 100; i++)
            {
                serverNow = t0 + (uint)(i * 33);
                tracker.Tick();
            }
            serverNow = t0;
        });
        TestContext.Progress.WriteLine($"CooldownFeedbackTracker.Tick: idle={idleBytes} B/300, active={tickBytes} B/100");
        Assert.That(tickBytes, Is.EqualTo(0), "active off-bar Tick must allocate 0 B");
    }

    /// <summary>Verifies ReadySoundKey exists in systemsound.xml and real dataset skills track off-bar cooldowns on both KMS and GMS2.</summary>
    [Test, GameData]
    public void ReadySoundAndRealSkillOffBarTrackingWorkOnBothDataSets()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var sounds = SystemSoundTable.Parse(Encoding.UTF8.GetString(packs.Read("Xml", "table/systemsound.xml")));
        for (int gender = 0; gender <= 1; gender++)
            Assert.That(sounds.Resolve(CooldownFeedbackTracker.ReadySoundKey, gender, 1, false), Is.Not.Null.And.Not.Empty,
                $"{DataSets.Name} gender {gender}");

        var tables = GameTables.Shared(packs, "en");
        SkillData longSkill = null;
        foreach (var s in tables.Skills.Skills.Rows)
        {
            if (!s.Condition.UseCoolDownShowUI || string.IsNullOrEmpty(s.Icon)) continue;
            var lv = s.GetLevelData(1);
            if (lv != null && lv.Cooldown >= 8f) { longSkill = s; break; }
        }
        Assert.That(longSkill, Is.Not.Null, "dataset has a visible >=8s cooldown skill");

        var cool = new SkillCooltimes(tables.Skills.GetSkillData);
        var keys = Pages(0, Array.Empty<(int, int)>(), new[] { (0, (int)longSkill.Id) });
        uint serverNow = 1000, uiNow = 1000;
        int played = 0;
        var tracker = new CooldownFeedbackTracker(
            tables.Skills.GetSkillData,
            id => tables.Skills.GetSkillData(id)?.GetLevelData(1)?.Cooldown,
            id => tables.SkillName(id),
            () => cool,
            () => keys,
            () => serverNow,
            () => uiNow,
            _ => played++)
        {
            ReadyThresholdSeconds = 8,
            InactiveBarEnabled = true,
        };
        cool.Started += tracker.OnCooldownStarted;
        cool.Ended += tracker.OnCooldownEnded;

        float cd = longSkill.GetLevelData(1).Cooldown;
        cool.SetDuration(serverNow, longSkill.Id, cd);
        Assert.That(tracker.OffBarCount, Is.EqualTo(1));
        Assert.That(tracker.OffBarAt(0).SkillId, Is.EqualTo(longSkill.Id));
        Assert.That(tracker.OffBarAt(0).PageNumber, Is.EqualTo(2));

        serverNow += (uint)(cd * 1000f) + 50;
        uiNow += (uint)(cd * 1000f) + 50;
        cool.Update(serverNow);
        Assert.That(tracker.OffBarCount, Is.Zero);
        Assert.That(tracker.Alerts.Count, Is.EqualTo(1));
        Assert.That(played, Is.EqualTo(1));
    }
}
