using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Verifies Return-to-Login disconnect wiring, ServerKeyTable.Reset(), move cancellation inside
/// ResetSessionCaches(), central SessionResetRegistry, 2-cycle cache reset, and a LiveSession field walker
/// that fails if any new per-session cache field is omitted from LiveSession.SessionReset.cs.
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
        string sessionResetPath = Path.Combine(gameDir, "net", "LiveSession.SessionReset.cs");

        Assert.That(File.Exists(sessionResetPath), Is.True, "LiveSession.SessionReset.cs must hold the central reset registry");
        string sessionReset = File.ReadAllText(sessionResetPath);

        Assert.That(quit, Does.Not.Contain("GetTree().Quit(2)"), "GiveUp must return to login instead of force-exiting");
        Assert.That(quit, Does.Contain("DisconnectNotice.BuildDisconnectBox"), "GiveUp must offer To Login / Exit Game");
        Assert.That(quit, Does.Contain("DisconnectNotice.FormatGiveUpWithHint"), "GiveUp must use FormatGiveUpWithHint");
        Assert.That(quit, Does.Contain("ResetSessionCaches()"), "ReturnToLoginScene must reset all session caches");

        // CancelPendingMove() and Migrating = false must live inside ResetSessionCaches() so LoginConnectionLost runs them too.
        var resetMethod = Regex.Match(sessionReset + "\n" + quit, @"public void ResetSessionCaches\(\)\s*\{(?<body>.*?)\n    \}", RegexOptions.Singleline);
        Assert.That(resetMethod.Success, Is.True, "ResetSessionCaches() method must exist");
        Assert.That(resetMethod.Groups["body"].Value, Does.Contain("CancelPendingMove()"), "ResetSessionCaches must cancel pending server moves");
        Assert.That(resetMethod.Groups["body"].Value, Does.Contain("Migrating = false"), "ResetSessionCaches must clear Migrating");

        // The login server's dialect goes back to stock: the next login picks it again from its host.
        Assert.That(sessionReset, Does.Contain("ServerDialects.Current = Ms2.Net.ServerDialect.Stock"), "session reset must drop the server dialect");

        // Must call KeyTable.Reset() (not ClearPages()) on relog.
        Assert.That(sessionReset, Does.Contain("KeyTable.Reset()"), "session reset must call KeyTable.Reset()");
        Assert.That(sessionReset, Does.Not.Contain("KeyTable.ClearPages()"), "session reset must not use ClearPages()");

        string sessionResetCode = StripCommentsAndStrings(sessionReset);
        // Timers stopped, central SessionResetRegistry used, and preserved user settings / chat log handle left intact.
        Assert.That(sessionReset, Does.Contain("SessionResetRegistry"), "session reset must use SessionResetRegistry");
        Assert.That(sessionReset, Does.Contain("AutoFindFieldLeave()"), "must disarm AutoFind timer");
        Assert.That(sessionReset, Does.Contain("idleTimer?.Clear()"), "must disarm WorldIdleTimer");
        Assert.That(sessionReset, Does.Contain("FieldTimer.Clear()"), "must clear WorldTimer");
        // GuideManager.Current + guideWorld, StarShop, lazy guilds?.LeaveGame(), and TermTagStore cleared.
        Assert.That(sessionResetCode, Does.Contain("GuideManager.Current = null"), "session reset must clear static GuideManager.Current");
        Assert.That(sessionResetCode, Does.Contain("guideWorld?.ClearCamera()"), "session reset must clear guideWorld camera");
        Assert.That(sessionResetCode, Does.Contain("guideWorld = null"), "session reset must null guideWorld");
        Assert.That(sessionResetCode, Does.Contain("StarShop.Clear()"), "session reset must clear StarShop");
        Assert.That(sessionResetCode, Does.Contain("guilds?.LeaveGame()"), "session reset must use guilds?.LeaveGame() without instantiating lazy Guilds");
        Assert.That(sessionResetCode, Does.Not.Contain("Guilds.LeaveGame()"), "session reset must not instantiate lazy Guilds on front-end disconnect");
        Assert.That(sessionResetCode, Does.Contain("TermTagStore.Instance.Clear()"), "session reset must clear TermTagStore");

        Assert.That(sessionResetCode, Does.Not.Contain("GameOptions.Reset"), "GameOptions must stay intact across relogs");
        Assert.That(sessionResetCode, Does.Not.Contain("FileLogger"), "ChatLog file handle must stay intact across relogs");

        Assert.That(reconnect, Does.Contain("DisconnectNotice.BuildDisconnectBox"));
        Assert.That(reconnect, Does.Contain("DisconnectNotice.FormatDisconnectWithHint"));
        Assert.That(reconnect, Does.Contain("DisconnectNotice.FormatSessionEndedWithHint"));
        Assert.That(flow, Does.Contain("DisconnectNotice.BuildDisconnectBox"));
        Assert.That(flow, Does.Contain("ResetSessionCaches()"));
    }

    [Test]
    public void ServerKeyTableResetClearsLockedLoadedBindingsAndPagesWhileClearPagesPreservesPages()
    {
        var table = new ServerKeyTable();
        var pkt0 = ServerKeyTable.Write(
            mode: 0,
            useDefault: false,
            bindings: new[] { new KeyBinding(65, 1, 1001, 0, 0) },
            currentPage: 1,
            pageList: new IReadOnlyList<(int Slot, QuickSlotEntry Entry)>[]
            {
                new[] { (0, new QuickSlotEntry(101, 0, 0)) },
                new[] { (1, new QuickSlotEntry(202, 0, 0)) },
            });
        table.Apply(new Maple2.PacketLib.Tools.ByteReader(pkt0));
        table.Locked = true;

        Assert.That(table.Loaded, Is.True);
        Assert.That(table.Locked, Is.True);
        Assert.That(table.PageCount, Is.EqualTo(2));
        Assert.That(table.CurrentPage, Is.EqualTo(1));
        Assert.That(table.Bindings.Count, Is.EqualTo(1));

        // ClearPages() is for skill sets: keeps page count, Locked, Loaded, CurrentPage, Bindings.
        table.ClearPages();
        Assert.That(table.PageCount, Is.EqualTo(2));
        Assert.That(table.Locked, Is.True);
        Assert.That(table.Loaded, Is.True);
        Assert.That(table.Entry(1, 1).IsEmpty, Is.True);

        // Reset() is for relog: clears everything including Locked so mode 7 updates work on the next character.
        table.Reset();
        Assert.That(table.Loaded, Is.False);
        Assert.That(table.Locked, Is.False);
        Assert.That(table.UsesDefaultKeys, Is.False);
        Assert.That(table.Bindings, Is.Empty);
        Assert.That(table.PageNotified, Is.False);
        Assert.That(table.CurrentPage, Is.EqualTo(0));
        Assert.That(table.PageCount, Is.EqualTo(0));

        // Mode 7 quickslot update after Reset() must be accepted (not blocked by stale Locked == true).
        var pkt7 = ServerKeyTable.Write(
            mode: 7,
            useDefault: false,
            bindings: Array.Empty<KeyBinding>(),
            currentPage: 0,
            pageList: new IReadOnlyList<(int Slot, QuickSlotEntry Entry)>[]
            {
                new[] { (2, new QuickSlotEntry(303, 0, 0)) },
            });
        table.Apply(new Maple2.PacketLib.Tools.ByteReader(pkt7));
        Assert.That(table.PageCount, Is.EqualTo(1));
        Assert.That(table.Entry(0, 2).SkillId, Is.EqualTo(303));
    }

    [Test]
    public void SessionResetRegistryRunsAllRegisteredResetsAndRejectsDuplicates()
    {
        var reg = new SessionResetRegistry();
        var ran = new List<string>();
        reg.Register("alpha", () => ran.Add("alpha"));
        reg.Register("beta", () => ran.Add("beta"));
        Assert.That(reg.Count, Is.EqualTo(2));
        Assert.That(reg.Contains("alpha"), Is.True);
        Assert.That(() => reg.Register("alpha", () => { }), Throws.InvalidOperationException);

        reg.ResetAll();
        Assert.That(ran, Is.EqualTo(new[] { "alpha", "beta" }));
    }

    /// <summary>A step that throws does not keep the later ones from running; its name and error reach the owner, or the caller when none listens.</summary>
    [Test]
    public void AResetStepThatThrowsDoesNotStopTheLaterOnes()
    {
        var reg = new SessionResetRegistry();
        var ran = new List<string>();
        reg.Register("first", () => ran.Add("first"));
        reg.Register("broken", () => throw new InvalidOperationException("broken step"));
        reg.Register("last", () => ran.Add("last"));

        Assert.That(() => reg.ResetAll(), Throws.Exception, "an error nobody listens for is not swallowed");
        Assert.That(ran, Is.EqualTo(new[] { "first", "last" }));
    }

    [Test]
    public void AFailedResetStepIsReportedWithItsName()
    {
        var reg = new SessionResetRegistry();
        int later = 0;
        var failed = new List<(string Name, string Error)>();
        reg.Register("broken", () => throw new InvalidOperationException("broken step"));
        reg.Register("last", () => later++);
        reg.Failed = (name, e) => failed.Add((name, e.Message));

        reg.ResetAll();
        Assert.That(failed, Is.EqualTo(new[] { ("broken", "broken step") }));
        Assert.That(later, Is.EqualTo(1));
    }

    /// <summary>The books' clears end an open dialog without its close: no flag stays for the next character, nothing is sent.</summary>
    [Test]
    public void DialogBooksClearTheirOpenFlagsAndSendNothing()
    {
        int sent = 0;
        var breaks = new ItemBreakManager { Send = _ => sent++, DialogOpen = true, BreakInProgress = true, CanSendOptions = true };
        var enchant = new ItemEnchantBook { Send = _ => sent++, IsOpen = true };
        var scroll = new EnchantScrollBook { Send = _ => sent++, IsOpen = true };
        var locks = new ItemLockBook { Send = _ => sent++, DialogOpen = true, Mode = 1 };

        breaks.Clear();
        enchant.Clear();
        scroll.Clear();
        locks.Clear();

        Assert.Multiple(() =>
        {
            Assert.That(breaks.DialogOpen || breaks.BreakInProgress || breaks.CanSendOptions, Is.False, "item break");
            Assert.That(enchant.IsOpen, Is.False, "enchant");
            Assert.That(scroll.IsOpen, Is.False, "enchant scroll");
            Assert.That(locks.DialogOpen, Is.False, "item lock");
            Assert.That(sent, Is.Zero, "packets of a session that is gone");
        });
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
        var dungeonEnter = new DungeonEnterStates();
        var shutdown = new ContentShutdownState();
        var loginNotice = new LoginNoticeEvents();
        var keyLayers = new KeyInputLayers();
        var keyTable = new ServerKeyTable();
        uint tick = 1000;
        int syncWorldSends = 0;
        var idleTimer = new WorldIdleTimer(() => tick, _ => syncWorldSends++);
        var fieldTimer = new WorldTimer();
        var emotions = new EmotionList();
        var fame = new FameBook();
        var autoEquip = new AutoEquip { FeatureEnabled = () => true };
        var wedding = new WeddingManagerState();
        var adventure = new AdventureData();
        var lapenshards = new LapenshardData();
        var abilities = new CharacterAbilityData();
        var mastery = new MasteryData();
        var fishingBook = new FishingBookData();
        var homeCooldowns = new HomeCooldowns();
        var housing = new HousingState();
        var pets = new PetManager();
        var spawns = new SpawnNpcGuarantees();
        var savedAddr = new SavedServerAddress();
        var taxiAction = new TaxiStationAction();
        var factors = new GlobalFactor();
        var moveSpeed = new OwnMoveSpeed();
        var bingos = new HeldEventContexts<BingoEvent>(e => e.Id);
        var ugcComm = new UgcMapCommendationEvents();
        var petSpawns = new BattlePetSpawnEvents();
        var attend = new AttendEvents();
        var userValues = new GameEventUserValues(() => 1000L);
        var meratHeld = new MeratHeldProducts();
        var adBanners = new AdBannerStore();
        var starShop = new StarShopEventValue();

        var reg = new SessionResetRegistry();
        reg.Register("items", items.Clear);
        reg.Register("storage", storage.ResetAll);
        reg.Register("lockBook", lockBook.Clear);
        reg.Register("quests", quests.Clear);
        reg.Register("party", party.ClearPartyAndRecruitment);
        reg.Register("battle", battle.ClearAll);
        reg.Register("skillPoints", skillPoints.Clear);
        reg.Register("scrollBook", scrollBook.Clear);
        reg.Register("enchantBook", enchantBook.Clear);
        reg.Register("dungeonRecords", dungeonRecords.Clear);
        reg.Register("dungeonEnter", dungeonEnter.Clear);
        reg.Register("shutdown", shutdown.Clear);
        reg.Register("loginNotice", loginNotice.Clear);
        reg.Register("keyLayers", keyLayers.ReleaseAll);
        reg.Register("keyTable", keyTable.Reset);
        reg.Register("idleTimer", idleTimer.Clear);
        reg.Register("fieldTimer", fieldTimer.Clear);
        reg.Register("emotions", emotions.Clear);
        reg.Register("fame", fame.Clear);
        reg.Register("autoEquip", autoEquip.ResetAutoEquip);
        reg.Register("wedding", wedding.Reset);
        reg.Register("adventure", adventure.Clear);
        reg.Register("lapenshards", lapenshards.Clear);
        reg.Register("abilities", abilities.Clear);
        reg.Register("mastery", mastery.Clear);
        reg.Register("fishingBook", fishingBook.Clear);
        reg.Register("homeCooldowns", homeCooldowns.Clear);
        reg.Register("housing", housing.ResetAll);
        reg.Register("pets", pets.Reset);
        reg.Register("spawns", spawns.Clear);
        reg.Register("savedAddr", savedAddr.Clear);
        reg.Register("taxiAction", taxiAction.Clear);
        reg.Register("factors", factors.Reset);
        reg.Register("moveSpeed", moveSpeed.Reset);
        reg.Register("bingos", bingos.Clear);
        reg.Register("ugcComm", ugcComm.Clear);
        reg.Register("petSpawns", petSpawns.Clear);
        reg.Register("attend", () => { attend.Clear(); attend.ClearTimes(); });
        reg.Register("userValues", userValues.Clear);
        reg.Register("meratHeld", meratHeld.Clear);
        reg.Register("adBanners", adBanners.Clear);
        reg.Register("starShop", starShop.Clear);
        reg.Register("termTags", () => TermTagStore.Instance.Clear());

        for (int cycle = 1; cycle <= 2; cycle++)
        {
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
            skillPoints.Apply(new SkillPointPacket { Sources = new (int, IReadOnlyList<(int, int)>)[] { (1, new[] { (1, 10) }) }, Extra = 3 });
            scrollBook.UpdateScrollInfo();
            dungeonRecords.OnRates(2, 3);
            dungeonEnter.Apply(new[] { new DungeonEnterEntry(20001, 2) });
            shutdown.Apply(new ushort[] { 1, 5 });
            loginNotice.Apply(new GameEventMessage(0, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false)
            {
                Names = new[] { (99 + cycle, "LoginNotice") },
            });
            keyLayers.MoveAndAttack(false, 0x4e48);
            keyTable.Locked = true;
            idleTimer.SetIdleInterval(5000);
            idleTimer.ResetIdleTimer();
            tick += 6000;
            idleTimer.CheckIdleTimeout();
            int sendsBeforeReset = syncWorldSends;
            fieldTimer.Set(1000, 30000, 1);
            emotions.Apply(new EmoteMessage.Learn(new EmoteEntry(901 + cycle, 1, true, 0, 0, false)), 100);
            fame.Apply(new UserEnvMessage.FameByAlliance(true, new Dictionary<ushort, int> { [1] = 500 * cycle }));
            autoEquip.SetPendingItem(777 + cycle);
            autoEquip.ExcludeFromAutoEquip(888 + cycle);
            wedding.Target = "Partner";
            wedding.Step = 2;
            adventure.Exp = 1234 * cycle;
            adventure.Claimed.Add((uint)cycle);
            lapenshards.Apply(new LapenshardMessage.Equipped(1, 50001 + cycle));
            abilities.Apply(new CharacterAbilityMessage.Loaded(new[] { 10 + cycle }, 500, 3), _ => true);
            mastery.Load(new[] { 0, 100, 200 });
            fishingBook.Apply(new FishingMessage.List(new[] { new FishingMessage.Record(301, 2, 1, 50) }), true);
            homeCooldowns.Seed(1000, 2000);
            housing.Apply(new ResponseCubeHousingGrade(true, 100, 3, 500, new[] { 1, 2 }));
            pets.Inventory.ResetSlots(4);
            spawns.Set(2000001, 9001, 5000);
            savedAddr.Save("127.0.0.1", 21001);
            taxiAction.AddRequested(2000001);
            var stats = new long[MoveSpeedRate.StatCount];
            stats[MoveSpeedRate.MovementSpeedStat] = 150;
            stats[MoveSpeedRate.MountSpeedStat] = 150;
            moveSpeed.Apply(stats);
            starShop.Apply(new GameEventMessage(0, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false)
            {
                EventContexts = new object[] { new StarShopEvent(700 + cycle, 2001) },
            });
            TermTagStore.Instance.Apply(new TermTagMessage(0, Array.Empty<TermTagContext>(), new[] { new TermTagContext(10 + cycle, "Tag" + cycle, 0, 9999, false) }));

            reg.ResetAll();

            // Zero leftovers across every cache and timer; Clear() on idleTimer must NOT send SyncWorld.
            Assert.That(syncWorldSends, Is.EqualTo(sendsBeforeReset), $"cycle {cycle}: idleTimer.Clear must not send SyncWorld");
            Assert.That(idleTimer.IntervalMs, Is.EqualTo(0), $"cycle {cycle}: idleTimer interval");
            Assert.That(idleTimer.DeadlineTick, Is.EqualTo(0u), $"cycle {cycle}: idleTimer deadline");
            Assert.That(idleTimer.Idle, Is.False, $"cycle {cycle}: idleTimer idle");
            Assert.That(fieldTimer.State, Is.EqualTo((0u, 0u, 0)), $"cycle {cycle}: fieldTimer");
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
            Assert.That(dungeonEnter.Known, Is.False, $"cycle {cycle}: dungeon enter known");
            Assert.That(dungeonEnter.StateOf(20001), Is.EqualTo(0), $"cycle {cycle}: dungeon enter state");
            Assert.That(shutdown.IsShutdown(1), Is.False, $"cycle {cycle}: content shutdown");
            Assert.That(loginNotice.On, Is.False, $"cycle {cycle}: login notice");
            Assert.That(keyLayers.MoveHeld, Is.False, $"cycle {cycle}: move key lock");
            Assert.That(keyLayers.AttackHeld, Is.False, $"cycle {cycle}: attack key lock");
            Assert.That(keyTable.Locked, Is.False, $"cycle {cycle}: keyTable locked");
            Assert.That(emotions.All, Is.Empty, $"cycle {cycle}: emotions");
            Assert.That(fame.Points, Is.Empty, $"cycle {cycle}: fame points");
            Assert.That(autoEquip.PendingItem, Is.EqualTo(0), $"cycle {cycle}: autoEquip pending");
            Assert.That(autoEquip.ExcludedUids, Is.Empty, $"cycle {cycle}: autoEquip excluded");
            Assert.That(wedding.Target, Is.Empty, $"cycle {cycle}: wedding target");
            Assert.That(wedding.Step, Is.EqualTo(0), $"cycle {cycle}: wedding step");
            Assert.That(adventure.Exp, Is.EqualTo(0), $"cycle {cycle}: adventure exp");
            Assert.That(adventure.Claimed, Is.Empty, $"cycle {cycle}: adventure claimed");
            Assert.That(lapenshards.Count, Is.EqualTo(0), $"cycle {cycle}: lapenshards");
            Assert.That(abilities.Ids, Is.Empty, $"cycle {cycle}: abilities");
            Assert.That(mastery.Loaded, Is.False, $"cycle {cycle}: mastery loaded");
            Assert.That(mastery.Get(1), Is.EqualTo(0u), $"cycle {cycle}: mastery exp");
            Assert.That(fishingBook.Count, Is.EqualTo(0), $"cycle {cycle}: fishing book");
            Assert.That(homeCooldowns.LastBank, Is.EqualTo(0), $"cycle {cycle}: home bank cooldown");
            Assert.That(homeCooldowns.LastDoctor, Is.EqualTo(0), $"cycle {cycle}: home doctor cooldown");
            Assert.That(housing.Grade, Is.EqualTo(0), $"cycle {cycle}: housing grade");
            Assert.That(housing.RewardedGrades, Is.Empty, $"cycle {cycle}: housing rewarded");
            Assert.That(pets.Inventory.SlotCount, Is.EqualTo(0), $"cycle {cycle}: pet bag slots");
            Assert.That(spawns.Count, Is.EqualTo(0), $"cycle {cycle}: spawn guarantees");
            Assert.That(savedAddr.Host, Is.Empty, $"cycle {cycle}: saved server address");
            Assert.That(taxiAction.Requested, Is.Empty, $"cycle {cycle}: taxi requested");
            Assert.That(factors.Applied, Is.False, $"cycle {cycle}: global factor");
            Assert.That(moveSpeed.PcRate, Is.EqualTo(1f), $"cycle {cycle}: move speed");
            Assert.That(starShop.Value, Is.EqualTo(0), $"cycle {cycle}: star shop");
            Assert.That(TermTagStore.Instance.RunningCount, Is.EqualTo(0), $"cycle {cycle}: term tags running");
            Assert.That(TermTagStore.Instance.Loaded, Is.False, $"cycle {cycle}: term tags loaded");
        }
    }

    // Explicitly documented non-session LiveSession fields (process-lifetime infrastructure, immutable XML tables,
    // field-scoped Godot scene/visual objects torn down on scene unload, or live test-harness scratch).
    // Any NEW per-session cache field added to LiveSession MUST be registered in LiveSession.SessionReset.cs instead!
    static readonly Dictionary<string, string> NonSessionLiveSessionFields = new(StringComparer.Ordinal)
    {
        // Process-lifetime infrastructure & log redaction
        ["machine"] = "process-lifetime machine id bytes",
        ["exitCts"] = "node lifetime cancellation token source (cancelled on _ExitTree)",
        ["moveCts"] = "cancelled and disposed inside CancelPendingMove() at top of ResetSessionCaches()",
        ["sessionResets"] = "the session reset registry itself",
        ["serverAddresses"] = "process-lifetime log redaction set for bug reports",
        ["ownNames"] = "process-lifetime log redaction set for bug reports",
        ["packetsNotApplied"] = "process-lifetime once-per-opcode diagnostic log dedup",
        ["UnhandledOpcodes"] = "process-lifetime diagnostic opcode tracking",
        ["triggersNotApplied"] = "process-lifetime diagnostic trigger log dedup",
        ["homeActionLogged"] = "process-lifetime diagnostic home-action log dedup",
        ["moveClock"] = "monotonic Stopwatch for move packet pacing",
        ["netRandom"] = "packet fault simulator RNG",

        // Immutable game-data XML lookup tables (read-only after load from PackSet)
        ["ugcMaps"] = "immutable UgcMapTable loaded from PackSet XML",
        ["skillSetTable"] = "immutable SkillSetTable loaded from PackSet XML",
        ["CharacterAbilityTable"] = "immutable CharacterAbilityTable loaded from PackSet XML",
        ["MasteryTable"] = "immutable MasteryRecipeTable loaded from PackSet XML",
        ["ownHitData"] = "immutable StateHitData loaded from PackSet XML",
        ["treeFacts"] = "immutable TreeWateringFacts loaded from PackSet XML",

        // Field-scoped Godot scene/physics/visual objects & per-field controllers torn down by DropOwnPc / field unload
        ["player"] = "field-scoped Godot Player node dropped by DropOwnPc",
        ["Tomb"] = "field-scoped Godot PlayerTombstone node freed on field leave",
        ["fieldBuilder"] = "field-scoped ModelBuilder replaced on OnFieldBuilt",
        ["remote"] = "field-scoped RemoteLayer node freed with field scene",
        ["drops"] = "field-scoped DropLayer node freed with field scene",
        ["expOrbs"] = "field-scoped ExpOrbLayer node freed with field scene",
        ["fittingDollLayer"] = "field-scoped FittingDollLayer node freed with field scene",
        ["nurturingPlayer"] = "field-scoped Player ref replaced on field entry",
        ["ownItemUsePc"] = "field-scoped PcItemUse adapter replaced on field entry",
        ["ownGear"] = "field-scoped CraftGear.Dressed replaced on field entry",
        ["ownTails"] = "field-scoped PcTails replaced on DropOwnPc",
        ["ownBuffBody"] = "field-scoped IBuffBody replaced on DropOwnPc",
        ["ownStateExit"] = "field-scoped OwnStateExit adapter wired to active player",
        ["ownStateCastListenerField"] = "field-scoped OwnStateCastListener adapter",
        ["deathEffect"] = "field-scoped KeptEffectHandle stopped in StopCombatEffects",
        ["TimeScaleRamp"] = "field-scoped combat effect stopped in StopCombatEffects",
        ["Invincible"] = "field-scoped combat blink stopped in StopCombatEffects",
        ["glideEffectScope"] = "field-scoped glide effect scope dropped on field leave",
        ["ownSetFxScope"] = "field-scoped set-effect scope dropped on field leave",
        ["swimDashEffectScope"] = "field-scoped swim-dash effect scope dropped on field leave",
        ["buffEffects"] = "field-scoped FieldBuffEffects replaced on OnFieldBuilt",
        ["portalAction"] = "field-scoped PortalAction cleared on LeaveGame",
        ["reactors"] = "field-scoped FieldReactors replaced on OnFieldBuilt",
        ["reactorUser"] = "field-scoped ReactorUser adapter",
        ["reactState"] = "field-scoped ReactState replaced on field entry",
        ["fieldFacts"] = "field-scoped FieldData metadata replaced on field entry",
        ["treeFieldEntities"] = "field-scoped entity list replaced on field entry",
        ["Hold"] = "field-scoped HoldAction state replaced on field entry",
        ["HoldPc"] = "field-scoped HoldPcAction state replaced on field entry",
        ["losRay"] = "reusable physics RayQuery scratch",
        ["fishingGroundRay"] = "reusable physics RayQuery scratch",
        ["floatProbeRay"] = "reusable physics RayQuery scratch",
        ["floatBody"] = "field-scoped fishing float GuideBody cleared in FishingFieldLeft",
        ["fishingCaster"] = "field-scoped FishingCastListener cleared in FishingFieldLeft",
        ["fishingVisuals"] = "field-scoped LiveFishingVisuals cleared in FishingFieldLeft",
        ["fishingCubeMarkEffects"] = "field-scoped fishing mark ids cleared in FishingFieldLeft",
        ["CastingBar"] = "field-scoped CastingBarController replaced on HUD unload",
        ["cubeGuideMark"] = "field-scoped Godot CubeGuideMark node freed with field",
        ["constructionGuides"] = "field-scoped Godot ConstructionGuideActors node freed with field",
        ["guideModels"] = "field-scoped cube guide model cache freed with field",
        ["guideCameraFocus"] = "field-scoped camera focus cleared on cube leave",
        ["guideCameraTarget"] = "field-scoped camera target cleared on cube leave",
        ["liftLimits"] = "field-scoped cube lift limits replaced on field entry",
        ["CubeKeys"] = "field-scoped UgcKeyController cleared on field leave",
        ["removeConfirm"] = "field-scoped RemoveConfirmListener",
        ["CubeCraft"] = "field-scoped CubeCraftState cleared on cube service reset",
        ["cubeCraftOwner"] = "field-scoped CubeCraftOwner adapter",
        ["craftHolder"] = "field-scoped CubeHolder cleared on cube service reset",
        ["pullCubes"] = "field-scoped ICubeCells replaced on field entry",
        ["petHost"] = "stateless PetResponseHost adapter referencing LiveSession",
        ["ownFieldPet"] = "field-scoped active pet object id replaced on field entry",
        ["ownPetRow"] = "field-scoped active pet row replaced on field entry",
        ["selfAddAt"] = "field-scoped spawn position replaced on FieldAddUser",
        ["portalCaptionPortal"] = "field-scoped HUD action tooltip cache",
        ["liftCaptionLift"] = "field-scoped HUD action tooltip cache",
        ["npcCaptionNpc"] = "field-scoped HUD action tooltip cache",
        ["reactorCaptionState"] = "field-scoped HUD action tooltip cache",
        ["DungeonMissionHandlers"] = "handler list cleaned by SetStage(null) and HUD exit",
        ["constructionGuideSyncOut"] = "reusable per-frame outbound GuideObjectSyncOut packet scratch",
        ["floatSyncOut"] = "reusable per-frame outbound GuideObjectSyncOut packet scratch",
        ["floatSyncRecord"] = "reusable per-frame StateSync scratch for fishing float",
        ["guideSyncOut"] = "reusable per-frame outbound GuideObjectSyncOut packet scratch",
        ["guideSyncRecord"] = "reusable per-frame StateSync scratch for magic guide",

        // Live-test harness scratch (only populated by automated test-run scripts)
        ["buddySeen"] = "live-test CommunityRuns scratch list",
        ["lastPlaced"] = "live-test HousingInputRun scratch",
        ["housingCells"] = "live-test HousingRuns scratch dictionary",
        ["lastMinigameIn"] = "live-test MinigamesRuns scratch",
        ["lastMinigameOut"] = "live-test MinigamesRuns scratch",
    };

    static readonly HashSet<string> PrimitiveTypes = new(StringComparer.Ordinal)
    {
        "int", "long", "uint", "ulong", "short", "ushort", "byte", "sbyte", "bool",
        "float", "double", "decimal", "char", "string",
        "int?", "long?", "uint?", "ulong?", "short?", "ushort?", "byte?", "bool?", "float?", "double?",
        "Vector2", "Vector3", "Vector2?", "Vector3?",
        "System.Numerics.Vector2", "System.Numerics.Vector3", "System.Numerics.Vector3?",
        "Vec3", "Vec3?",
    };

    [Test]
    public void FieldWalkerCatchesUnregisteredPlainAndBracedInitializerFields()
    {
        const string synthetic = @"
namespace Ms2Godot.Net;
public partial class LiveSession
{
    public readonly List<int> PlantedPlainCache = new();
    public readonly Dictionary<int, string> PlantedBracedCache = new() { [1] = ""a"", [2] = ""b"" };
    public Dictionary<int, string> PlantedPropBraced { get; } = new() { [3] = ""c"" };
    public readonly MyBook KnownResetBook = new() { Flag = true };
}";
        var fields = new List<(string File, string TypeName, string FieldName)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        ParseLiveSessionFieldsFromSource("LiveSession.Synthetic.cs", synthetic, fields, seen);

        var names = fields.Select(f => f.FieldName).ToList();
        Assert.That(names, Is.EquivalentTo(new[]
        {
            "PlantedPlainCache",
            "PlantedBracedCache",
            "PlantedPropBraced",
            "KnownResetBook",
        }));

        var resetIds = new HashSet<string>(StringComparer.Ordinal) { "KnownResetBook" };
        var unaccounted = FindUnaccountedFields(fields, resetIds);
        Assert.That(unaccounted.Count, Is.EqualTo(3));
        Assert.That(unaccounted.Any(u => u.StartsWith("PlantedPlainCache ", StringComparison.Ordinal)), Is.True);
        Assert.That(unaccounted.Any(u => u.StartsWith("PlantedBracedCache ", StringComparison.Ordinal)), Is.True);
        Assert.That(unaccounted.Any(u => u.StartsWith("PlantedPropBraced ", StringComparison.Ordinal)), Is.True);
    }

    static List<string> FindUnaccountedFields(List<(string File, string TypeName, string FieldName)> fields, HashSet<string> resetIds)
    {
        var unaccounted = new List<string>();
        foreach (var (file, typeName, fieldName) in fields)
        {
            if (resetIds.Contains(fieldName)) continue;
            if (NonSessionLiveSessionFields.ContainsKey(fieldName)) continue;
            unaccounted.Add($"{fieldName} ({typeName} in {file})");
        }
        return unaccounted;
    }

    [Test]
    public void AllLiveSessionCacheFieldsAreAccountedForInSessionReset()
    {
        string netDir = Path.Combine(GameDir(), "net");
        string sessionResetPath = Path.Combine(netDir, "LiveSession.SessionReset.cs");
        Assert.That(File.Exists(sessionResetPath), Is.True, "LiveSession.SessionReset.cs must exist");

        string sessionResetSrc = StripCommentsAndStrings(File.ReadAllText(sessionResetPath));
        string quitSrc = StripCommentsAndStrings(File.ReadAllText(Path.Combine(netDir, "LiveSession.Quit.cs")));

        // Extract every identifier referenced in LiveSession.SessionReset.cs and LeaveGame/LeaveCharacter in LiveSession.Quit.cs.
        var resetIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in Regex.Matches(sessionResetSrc, @"\b([A-Za-z_][A-Za-z0-9_]*)\b"))
            resetIds.Add(m.Groups[1].Value);
        var leaveMatch = Regex.Match(quitSrc, @"void LeaveGame\(\).*?void LeaveCharacter\(\).*?\n    \}", RegexOptions.Singleline);
        if (leaveMatch.Success)
        {
            foreach (Match m in Regex.Matches(leaveMatch.Value, @"\b([A-Za-z_][A-Za-z0-9_]*)\b"))
                resetIds.Add(m.Groups[1].Value);
        }

        var fields = WalkLiveSessionNonPrimitiveFields(netDir);
        Assert.That(fields.Count, Is.GreaterThan(150), "LiveSession field walker should discover all non-primitive fields");

        var unaccounted = FindUnaccountedFields(fields, resetIds);
        var discoveredNames = new HashSet<string>(fields.Select(f => f.FieldName), StringComparer.Ordinal);

        Assert.That(unaccounted, Is.Empty,
            "Unclassified LiveSession cache/state field(s) found. Register them in LiveSession.SessionReset.cs (SessionResetRegistry) " +
            "or document why they are non-session in SessionResetTests.NonSessionLiveSessionFields:\n  - " +
            string.Join("\n  - ", unaccounted));

        // Guard against stale allowlist entries so the allowlist stays accurate.
        var stale = NonSessionLiveSessionFields.Keys.Where(k => !discoveredNames.Contains(k)).ToList();
        Assert.That(stale, Is.Empty, "Stale entries in NonSessionLiveSessionFields: " + string.Join(", ", stale));
    }

    static List<(string File, string TypeName, string FieldName)> WalkLiveSessionNonPrimitiveFields(string netDir)
    {
        var result = new List<(string, string, string)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string path in Directory.GetFiles(netDir, "LiveSession*.cs").OrderBy(p => p, StringComparer.Ordinal))
            ParseLiveSessionFieldsFromSource(Path.GetFileName(path), File.ReadAllText(path), result, seen);
        return result;
    }

    static bool HasFieldInitializerEquals(StringBuilder buf)
    {
        int parDepth = 0;
        for (int k = 0; k < buf.Length; k++)
        {
            char c = buf[k];
            if (c == '(') { parDepth++; continue; }
            if (c == ')') { parDepth--; continue; }
            if (parDepth != 0 || c != '=') continue;
            bool nextGt = k + 1 < buf.Length && buf[k + 1] == '>';
            bool nextEq = k + 1 < buf.Length && buf[k + 1] == '=';
            bool prevOp = k > 0 && buf[k - 1] is '=' or '!' or '<' or '>';
            if (!nextGt && !nextEq && !prevOp) return true;
        }
        return false;
    }

    static void ParseLiveSessionFieldsFromSource(string file, string source, List<(string File, string TypeName, string FieldName)> result, HashSet<string> seen)
    {
        string clean = StripCommentsAndStrings(source);
        foreach (Match cls in Regex.Matches(clean, @"\bclass\s+LiveSession\b[^{]*\{"))
        {
            int i = cls.Index + cls.Length;
            int depth = 1;
            bool inInitializer = false;
            var buf = new StringBuilder();
            while (i < clean.Length && depth > 0)
            {
                char c = clean[i];
                if (depth == 1)
                {
                    if (c == '{')
                    {
                        inInitializer = HasFieldInitializerEquals(buf);
                        if (!inInitializer) buf.Append(c);
                        depth++;
                    }
                    else if (c == '}') { depth--; }
                    else if (c == ';')
                    {
                        ParseMemberStatement(file, buf.ToString(), result, seen);
                        buf.Clear();
                    }
                    else buf.Append(c);
                }
                else
                {
                    if (!inInitializer && depth == 2) buf.Append(c);
                    if (c == '{') depth++;
                    else if (c == '}')
                    {
                        depth--;
                        if (depth == 1)
                        {
                            if (inInitializer)
                            {
                                inInitializer = false;
                            }
                            else
                            {
                                string stmt = buf.ToString();
                                if (Regex.IsMatch(stmt, @"\{\s*(?:(?:public|private|internal|protected)\s+)?get\s*;"))
                                {
                                    int j = i + 1;
                                    while (j < clean.Length && char.IsWhiteSpace(clean[j])) j++;
                                    if (j < clean.Length && clean[j] == '=')
                                    {
                                        int initDepth = 0;
                                        while (j < clean.Length)
                                        {
                                            if (clean[j] == '{') initDepth++;
                                            else if (clean[j] == '}') initDepth--;
                                            else if (clean[j] == ';' && initDepth == 0) break;
                                            j++;
                                        }
                                        i = j;
                                    }
                                    ParseMemberStatement(file, stmt, result, seen);
                                }
                                buf.Clear();
                            }
                        }
                    }
                }
                i++;
            }
        }
    }

    static void ParseMemberStatement(string file, string raw, List<(string, string, string)> output, HashSet<string> seen)
    {
        string s = Regex.Replace(raw.TrimStart(), @"^(?:\[[^\]]*\]\s*)+", "");
        s = Regex.Replace(s, @"\s+", " ").Trim();
        if (s.Length == 0) return;

        int eqIdx = s.IndexOf('=');
        int braceIdx = s.IndexOf('{');
        int headEnd = s.Length;
        if (eqIdx >= 0 && eqIdx < headEnd) headEnd = eqIdx;
        if (braceIdx >= 0 && braceIdx < headEnd) headEnd = braceIdx;
        string head = s.Substring(0, headEnd);

        if (Regex.IsMatch(head, @"\b(const|static|event|class|struct|enum|record|interface|delegate)\b")) return;
        if (s.Contains("=>", StringComparison.Ordinal)) return;

        if (braceIdx >= 0)
        {
            if (Regex.IsMatch(s, @"\{\s*(?:(?:public|private|internal|protected)\s+)?get\s*;"))
            {
                var pm = Regex.Match(s, @"^(?:(?:public|private|internal|protected|new|virtual|override|sealed|required)\s+)*(.+?)\s+(\w+)\s*\{");
                if (pm.Success)
                    AddIfTrackable(file, pm.Groups[1].Value.Trim(), pm.Groups[2].Value, output, seen);
            }
            return;
        }

        string lhs = eqIdx >= 0 ? s.Substring(0, eqIdx).Trim() : s;
        if (Regex.IsMatch(lhs, @"\w+\s*\([^)]*\)\s*$")) return;

        var fm = Regex.Match(s, @"^(?:(?:public|private|internal|protected|readonly|volatile|new)\s+)*(.*)$");
        string rest = fm.Groups[1].Value.Trim();
        int p = 0, ba = 0, bp = 0, bb = 0;
        while (p < rest.Length)
        {
            char ch = rest[p];
            if (ch == '<') ba++;
            else if (ch == '>') ba--;
            else if (ch == '(') bp++;
            else if (ch == ')') bp--;
            else if (ch == '[') bb++;
            else if (ch == ']') bb--;
            else if (char.IsWhiteSpace(ch) && ba == 0 && bp == 0 && bb == 0) break;
            p++;
        }
        string ftype = rest.Substring(0, p).Trim();
        string decls = rest.Substring(p).Trim();

        int start = 0;
        ba = bp = bb = 0;
        for (int idx = 0; idx <= decls.Length; idx++)
        {
            bool split = idx == decls.Length;
            if (!split)
            {
                char ch = decls[idx];
                if (ch == '<') ba++;
                else if (ch == '>') ba--;
                else if (ch == '(') bp++;
                else if (ch == ')') bp--;
                else if (ch == '[') bb++;
                else if (ch == ']') bb--;
                else if (ch == ',' && ba == 0 && bp == 0 && bb == 0) split = true;
            }
            if (split)
            {
                string part = decls.Substring(start, idx - start).Trim();
                int peq = part.IndexOf('=');
                string nm = (peq >= 0 ? part.Substring(0, peq) : part).Trim();
                if (Regex.IsMatch(nm, @"^\w+$"))
                    AddIfTrackable(file, ftype, nm, output, seen);
                start = idx + 1;
            }
        }
    }

    static void AddIfTrackable(string file, string ftype, string name, List<(string, string, string)> output, HashSet<string> seen)
    {
        if (string.IsNullOrEmpty(ftype) || PrimitiveTypes.Contains(ftype)) return;
        if (ftype.StartsWith("Action", StringComparison.Ordinal) || ftype.StartsWith("Func", StringComparison.Ordinal)
            || ftype.StartsWith("System.Action", StringComparison.Ordinal) || ftype.StartsWith("System.Func", StringComparison.Ordinal))
            return;
        if (seen.Add(name))
            output.Add((file, ftype, name));
    }

    static string StripCommentsAndStrings(string src)
    {
        var sb = new StringBuilder(src.Length);
        int i = 0, n = src.Length;
        while (i < n)
        {
            char c = src[i];
            if (c == '/' && i + 1 < n && src[i + 1] == '/')
            {
                while (i < n && src[i] != '\n') i++;
            }
            else if (c == '/' && i + 1 < n && src[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < n && !(src[i] == '*' && src[i + 1] == '/'))
                {
                    if (src[i] == '\n') sb.Append('\n');
                    i++;
                }
                i += 2;
            }
            else if (c == '@' && i + 1 < n && src[i + 1] == '"')
            {
                sb.Append("\"\"");
                i += 2;
                while (i < n)
                {
                    if (src[i] == '"')
                    {
                        if (i + 1 < n && src[i + 1] == '"') { i += 2; continue; }
                        i++;
                        break;
                    }
                    if (src[i] == '\n') sb.Append('\n');
                    i++;
                }
            }
            else if (c == '"')
            {
                sb.Append("\"\"");
                i++;
                while (i < n)
                {
                    if (src[i] == '\\') { i += 2; continue; }
                    if (src[i] == '"') { i++; break; }
                    if (src[i] == '\n') sb.Append('\n');
                    i++;
                }
            }
            else if (c == '\'')
            {
                sb.Append("' '");
                i++;
                while (i < n)
                {
                    if (src[i] == '\\') { i += 2; continue; }
                    if (src[i] == '\'') { i++; break; }
                    i++;
                }
            }
            else
            {
                sb.Append(c);
                i++;
            }
        }
        return sb.ToString();
    }
}
