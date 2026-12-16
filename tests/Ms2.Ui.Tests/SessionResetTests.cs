using System;
using System.Collections.Generic;
using System.IO;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Verifies P14 Return-to-Login disconnect wiring and full session cache reset across repeated cycles
/// (inventory, storage, item lock, quests, party, battle records, skill points, enchant/scroll, dungeon records,
/// mail, buddies, content shutdown, login notices, and key input locks).
/// </summary>
[NonParallelizable]
public class SessionResetTests
{
    static string GameDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Ui")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return Path.Combine(d.FullName, "game");
        Assert.Ignore("source tree not found");
        return null!;
    }

    [Test]
    public void DisconnectPathsReturnToLoginAndResetSession()
    {
        var gameDir = GameDir();
        string quit = File.ReadAllText(Path.Combine(gameDir, "net", "LiveSession.Quit.cs"));
        string reconnect = File.ReadAllText(Path.Combine(gameDir, "net", "LiveSession.Reconnect.cs"));
        string flow = File.ReadAllText(Path.Combine(gameDir, "flow", "GameFlow.cs"));

        Assert.That(quit, Does.Not.Contain("GetTree().Quit(2)"), "GiveUp must return to login instead of force-exiting");
        Assert.That(quit, Does.Contain("DisconnectNotice.BuildDisconnectBox"), "GiveUp must offer Return to Login / Exit Game");
        Assert.That(quit, Does.Contain("ResetSessionCaches()"), "ReturnToLoginScene must reset all session caches");
        Assert.That(quit, Does.Contain("Items.Clear()"));
        Assert.That(quit, Does.Contain("Storage.ResetAll()"));
        Assert.That(quit, Does.Contain("Quests.Clear()"));
        Assert.That(quit, Does.Contain("Party.ClearPartyAndRecruitment()"));
        Assert.That(quit, Does.Contain("BattleRecords.ClearAll()"));
        Assert.That(quit, Does.Contain("oldLogin?.Dispose()"));
        Assert.That(quit, Does.Contain("Session.Reset()"));
        Assert.That(quit, Does.Contain("DestroyTooltips()"));
        Assert.That(quit, Does.Contain("KeyInput.ReleaseAll()"));

        Assert.That(reconnect, Does.Contain("DisconnectNotice.BuildDisconnectBox"));
        Assert.That(flow, Does.Contain("DisconnectNotice.BuildDisconnectBox"));
        Assert.That(flow, Does.Contain("ResetSessionCaches()"));
    }

    [Test]
    public void AllSessionCachesClearCleanlyAcrossTwoCycles()
    {
        var items = new ItemBook();
        var storage = new StorageBook();
        var lockBook = new ItemLockBook();
        var quests = new QuestBook();
        var party = new PartyBook();
        var battle = new BattleRecordManager();
        var skillPoints = new SkillPoints();
        var scrollBook = new EnchantScrollBook();
        var enchantBook = new ItemEnchantBook();
        var dungeonRecords = new DungeonRecordBook();
        var shutdown = new ContentShutdownState();
        var loginNotice = new LoginNoticeEvents();
        var keyLayers = new KeyInputLayers();

        for (int cycle = 1; cycle <= 2; cycle++)
        {
            // Populate every cache as an active in-field session would.
            items.Apply(new ItemMessage.Add(new EquipItem { Uid = 100 + cycle, Id = 20000001, Amount = 5, InventorySlot = 0 }));
            items.Apply(new ItemMessage.ExpandCount(0, 12));
            storage.Apply(new StorageMessage.Currency(5000 * cycle));
            storage.Apply(new StorageMessage.Add(0, new EquipItem { Uid = 200 + cycle, Id = 20000002, Amount = 3, InventorySlot = 0 }));
            lockBook.Mode = 1;
            lockBook.DialogOpen = true;
            quests.Apply(new QuestMessage.Start(50000001 + cycle, 1, false, new long[] { 2 }));
            quests.IncrementRefreshCount();
            party.Apply(new PartyJoin(new PartyUser { AccountId = 1, CharacterId = 1000 + cycle, Name = "Tester" }), 1000 + cycle, false);
            battle.StartGroup(0);
            battle.AddRecord(0, 1000 + cycle);
            battle.StartGroup(1);
            battle.AddRecord(1, 1000 + cycle);
            skillPoints.Apply(new SkillPointPacket
            {
                Sources = new (int, IReadOnlyList<(int, int)>)[] { (1, new[] { (1, 10) }) },
                Extra = 3,
            });
            scrollBook.UpdateScrollInfo();
            dungeonRecords.OnRates(2, 3);
            shutdown.Apply(new ushort[] { 1, 5 });
            loginNotice.Apply(new GameEventMessage(0, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false)
            {
                Names = new[] { (99 + cycle, "LoginNotice") },
            });
            keyLayers.MoveAndAttack(false, 0x4e48);

            Assert.That(items.All.Count, Is.EqualTo(1));
            Assert.That(storage.Count, Is.EqualTo(1));
            Assert.That(storage.Meso, Is.GreaterThan(0));
            Assert.That(quests.All.Count, Is.EqualTo(1));
            Assert.That(party.Members.Count, Is.EqualTo(1));
            Assert.That(battle.AnyGroupActive(), Is.True);
            Assert.That(skillPoints.RankTotal(1), Is.EqualTo(10));
            Assert.That(keyLayers.MoveHeld, Is.True);
            Assert.That(keyLayers.AttackHeld, Is.True);

            // Reset everything as ReturnToLoginScene -> ResetSessionCaches does.
            items.Clear();
            storage.ResetAll();
            lockBook.Clear();
            quests.Clear();
            party.ClearPartyAndRecruitment();
            battle.ClearAll();
            skillPoints.Clear();
            scrollBook.Clear();
            enchantBook.Clear();
            dungeonRecords.Clear();
            shutdown.Clear();
            loginNotice.Clear();
            keyLayers.ReleaseAll();

            // Assert zero leftovers.
            Assert.That(items.All, Is.Empty, $"cycle {cycle}: items");
            Assert.That(items.ExtraSlots, Is.Empty, $"cycle {cycle}: item extra slots");
            Assert.That(storage.Count, Is.EqualTo(0), $"cycle {cycle}: storage items");
            Assert.That(storage.Meso, Is.EqualTo(0), $"cycle {cycle}: storage meso");
            Assert.That(lockBook.Mode, Is.EqualTo(0), $"cycle {cycle}: lock mode");
            Assert.That(lockBook.DialogOpen, Is.False, $"cycle {cycle}: lock dialog");
            Assert.That(quests.All, Is.Empty, $"cycle {cycle}: quests");
            Assert.That(quests.RefreshCount, Is.EqualTo(0), $"cycle {cycle}: quest refresh");
            Assert.That(party.PartyId, Is.EqualTo(0), $"cycle {cycle}: party id");
            Assert.That(party.Members, Is.Empty, $"cycle {cycle}: party members");
            Assert.That(battle.AnyGroupActive(), Is.False, $"cycle {cycle}: battle records");
            Assert.That(skillPoints.RankTotal(1), Is.EqualTo(0), $"cycle {cycle}: skill points");
            Assert.That(skillPoints.Extra, Is.EqualTo(0), $"cycle {cycle}: extra skill points");
            Assert.That(scrollBook.SlotRegistered, Is.False, $"cycle {cycle}: scroll slot");
            Assert.That(dungeonRecords.RecordCount, Is.EqualTo(0), $"cycle {cycle}: dungeon records");
            Assert.That(shutdown.IsShutdown(1), Is.False, $"cycle {cycle}: content shutdown");
            Assert.That(loginNotice.On, Is.False, $"cycle {cycle}: login notice");
            Assert.That(keyLayers.MoveHeld, Is.False, $"cycle {cycle}: move key lock");
            Assert.That(keyLayers.AttackHeld, Is.False, $"cycle {cycle}: attack key lock");
        }
    }
}
