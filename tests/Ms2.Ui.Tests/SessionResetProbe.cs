using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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
/// The bodies of the session reset tests that run on the game's own LiveSession (see <see cref="GameSessionContext"/>): its
/// books, and the reset list its EnsureSessionResets builds. A step missing from that list fails here.
/// </summary>
static class SessionResetProbe
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    const BindingFlags Own = Any | BindingFlags.DeclaredOnly;

    static T Member<T>(object session, string name)
    {
        var type = session.GetType();
        var value = type.GetField(name, Any)?.GetValue(session) ?? type.GetProperty(name, Any)?.GetValue(session);
        Assert.That(value, Is.InstanceOf<T>(), $"LiveSession.{name}");
        return (T)value;
    }

    static SessionResetRegistry Production(object session)
    {
        var made = session.GetType().GetMethod("EnsureSessionResets", Any);
        Assert.That(made, Is.Not.Null, "LiveSession.EnsureSessionResets");
        return (SessionResetRegistry)made.Invoke(session, null);
    }

    static void Unhook(object owner, params string[] names)
    {
        foreach (var name in names)
        {
            var field = owner.GetType().GetField(name, Any) ?? owner.GetType().GetField($"<{name}>k__BackingField", Any);
            Assert.That(field, Is.Not.Null, $"{owner.GetType().Name}.{name}");
            field.SetValue(owner, null);
        }
    }

    internal static void TwoCycles(object session)
    {
        var reset = Production(session);
        var items = Member<ItemBook>(session, "Items");
        var storage = Member<StorageBook>(session, "Storage");
        var lockBook = Member<ItemLockBook>(session, "LockBook");
        var quests = Member<QuestBook>(session, "Quests");
        var party = Member<PartyBook>(session, "Party");
        var battle = Member<BattleRecordManager>(session, "BattleRecords");
        var skillPoints = Member<SkillPoints>(session, "SkillPoints");
        var scrollBook = Member<EnchantScrollBook>(session, "ScrollBook");
        var dungeonRecords = Member<DungeonRecordBook>(session, "DungeonRecords");
        var dungeonEnter = Member<DungeonEnterStates>(session, "DungeonEnterTable");
        var shutdown = Member<ContentShutdownState>(session, "ContentShutdown");
        var loginNotice = Member<LoginNoticeEvents>(session, "LoginNotice");
        var keyTable = Member<ServerKeyTable>(session, "KeyTable");
        var idleTimer = Member<WorldIdleTimer>(session, "IdleTimer");
        var fieldTimer = Member<WorldTimer>(session, "FieldTimer");
        var emotions = Member<EmotionList>(session, "Emotions");
        var fame = Member<FameBook>(session, "Fame");
        var autoEquip = Member<AutoEquip>(session, "AutoEquip");
        var wedding = Member<WeddingManagerState>(session, "Wedding");
        var adventure = Member<AdventureData>(session, "Adventure");
        var lapenshards = Member<LapenshardData>(session, "Lapenshards");
        var abilities = Member<CharacterAbilityData>(session, "CharacterAbility");
        var mastery = Member<MasteryData>(session, "Mastery");
        var fishingBook = Member<FishingBookData>(session, "FishingBook");
        var homeCooldowns = Member<HomeCooldowns>(session, "HomeCooldowns");
        var housing = Member<HousingState>(session, "Housing");
        var pets = Member<PetManager>(session, "Pets");
        var spawns = Member<SpawnNpcGuarantees>(session, "SpawnGuarantees");
        var savedAddr = Member<SavedServerAddress>(session, "savedAddress");
        var taxiAction = Member<TaxiStationAction>(session, "TaxiAction");
        var factors = Member<GlobalFactor>(session, "Factors");
        var moveSpeed = Member<OwnMoveSpeed>(session, "OwnMoveSpeed");
        var starShop = Member<StarShopEventValue>(session, "StarShop");
        var banWords = Member<DynamicBanWords>(session, "BanWords");
        Unhook(items, "Added", "Updated");   // the icon download of a UGC item needs the engine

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
            KeyInput.MoveAndAttack(false, 0x4e48);
            keyTable.Locked = true;
            idleTimer.SetIdleInterval(5000);
            idleTimer.ResetIdleTimer();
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
            banWords.Apply(new DynamicBanwordMessage(DynamicBanwordMessage.Load, 40 + cycle, new[] { new DynamicBanwordMessage.Entry(1, DynamicBanwordMessage.Mask, "word" + cycle, "") }));

            reset.ResetAll();

            // zero leftovers across every cache and timer
            Assert.That((banWords.Version, banWords.Count), Is.EqualTo((0L, 0)), $"cycle {cycle}: ban words");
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
            Assert.That(KeyInput.Shared.MoveHeld, Is.False, $"cycle {cycle}: move key lock");
            Assert.That(KeyInput.Shared.AttackHeld, Is.False, $"cycle {cycle}: attack key lock");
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

    /// <summary>One value the test put into a session: where, and what a new session holds there.</summary>
    sealed record Mark(string Field, object Owner, FieldInfo Info, object Fresh, object Put, bool Inner);

    // collections whose entries are the keys of another one: filled alone they are no state the game can have
    static readonly HashSet<string> NotFilled = new() { "Attend.order", "ConstructShowItems.held" };

    // the fields the reset list leaves as they are, and why that is right
    static readonly Dictionary<string, string> LeftByTheList = new()
    {
        ["Me"] = "a new one in LeaveCharacter",
        ["entry"] = "LeaveCharacter",
        ["chosen"] = "LeaveCharacter",
        ["fieldEntry"] = "torn down in LeaveCharacter",
        ["Movie"] = "stopped in LeaveCharacter",
        ["Cinematic"] = "its field is unloaded in LeaveCharacter",
        ["FieldProperties"] = "LeaveCharacter, and each field's leave",
        ["regionSkills"] = "LeaveCharacter, and each field's leave",
        ["HitEffects"] = "LeaveCharacter, and each field's build",
        ["RandomTargetEffects"] = "stopped in LeaveCharacter and at each field's leave",
        ["OwnKept"] = "starts empty at the own FieldAddUser",
        ["pvpManager"] = "its Clear (@0x141280c60) empties the ranking and the team tables and keeps the arena state",
    };

    internal static void EveryFieldIsCleared(object session)
    {
        var fresh = Activator.CreateInstance(session.GetType(), true);
        GC.SuppressFinalize(fresh);
        var reset = Production(session);
        var marks = new List<Mark>();
        foreach (var field in session.GetType().GetFields(Own))
        {
            var name = NameOf(field);
            if (field.FieldType.IsValueType || field.FieldType == typeof(string) || !Ours(field.FieldType)) continue;
            if (SessionResetTests.NonSessionLiveSessionFields.ContainsKey(name)) continue;
            Put(name, session, fresh, field, marks, false);
        }

        reset.ResetAll();

        var fields = marks.GroupBy(m => m.Field).ToList();
        var left = fields.Where(g => !g.Any(Cleared)).Select(g => g.Key).ToList();
        TestContext.Out.WriteLine($"{fields.Count} session fields filled, {left.Count} left");
        Assert.That(left.Except(LeftByTheList.Keys), Is.Empty,
            "session fields that keep what the last session put in: register them in EnsureSessionResets");
        Assert.That(LeftByTheList.Keys.Except(left), Is.Empty, "fields named as left by the list that it clears, or that are gone");
        Assert.That(fields.Count, Is.GreaterThan(190), "session fields the test can fill");
    }

    static string NameOf(FieldInfo field) =>
        field.Name.StartsWith('<') ? field.Name[1..field.Name.IndexOf('>')] : field.Name;

    static bool Ours(Type type) =>
        !typeof(Delegate).IsAssignableFrom(type) && !type.IsPointer && type.Assembly.GetName().Name != "GodotSharp";

    static bool Cleared(Mark m)
    {
        var now = m.Info.GetValue(m.Owner);
        if (!m.Info.FieldType.IsValueType && m.Put is not string && !ReferenceEquals(now, m.Put)) return true;
        if (CountOf(m.Put) is int) return CountOf(now) == (CountOf(m.Fresh) ?? 0);
        return m.Info.FieldType.IsValueType || m.Put is string ? Equals(now, m.Fresh) : now == null;
    }

    static int? CountOf(object value) => value switch
    {
        null or string => null,
        ICollection c => c.Count,
        _ => value.GetType().GetProperty("Count", Type.EmptyTypes) is { } p && p.PropertyType == typeof(int) ? (int)p.GetValue(value) : null,
    };

    static void Put(string name, object owner, object fresh, FieldInfo field, List<Mark> marks, bool inner)
    {
        var type = field.FieldType;
        object now = field.GetValue(owner), start = field.GetValue(fresh);
        void Set(object value)
        {
            if (field.IsInitOnly || value == null || Equals(value, start)) return;
            field.SetValue(owner, value);
            marks.Add(new Mark(name, owner, field, start, value, inner));
        }

        if (type.IsValueType || type == typeof(string)) { Set(Another(type, now)); return; }
        if (now == null)
        {
            if (field.IsInitOnly || Make(type) is not { } made) return;
            Set(made);
            if (CountOf(made) > 0) return;
            (now, start) = (made, Make(type));   // the step may empty it and keep it
        }
        if (CountOf(now) == 0)
        {
            var add = now.GetType().GetMethods(Any).FirstOrDefault(m => m.Name is "Add" or "Enqueue" or "Push" or "AddLast"
                && m.DeclaringType!.Namespace?.StartsWith("System.Collections", StringComparison.Ordinal) == true
                && m.GetParameters().All(p => !p.ParameterType.Name.StartsWith("LinkedListNode", StringComparison.Ordinal)));
            var args = add?.GetParameters().Select(p => Make(p.ParameterType)).ToArray();
            if (args != null && args.All(a => a != null))
            {
                add.Invoke(now, args);
                marks.Add(new Mark(name, owner, field, start, now, inner));
                return;
            }
        }
        if (!inner && start != null && type.Assembly.GetName().Name!.StartsWith("Ms2", StringComparison.Ordinal))
            for (var t = now.GetType(); t != null && t != typeof(object); t = t.BaseType)
                foreach (var f in t.GetFields(Own))
                    if (Ours(f.FieldType) && !NotFilled.Contains($"{name}.{NameOf(f)}")) Put(name, now, start, f, marks, true);
    }

    static object Another(Type type, object now)
    {
        if (type == typeof(string)) return "left over";
        if (type == typeof(bool)) return !(bool)now;
        if (type.IsEnum) return Enum.ToObject(type, Convert.ToInt64(now) == 1 ? 2 : 1);
        if (type.IsPrimitive && type != typeof(IntPtr) && type != typeof(UIntPtr))
            return Convert.ChangeType(type == typeof(char) ? 'x' : Convert.ToDouble(now) == 7 ? 8 : 7, type);
        return null;
    }

    /// <summary>A value of the type as the game could make it: through its shortest constructor whose arguments can be made too.</summary>
    static object Make(Type type, int depth = 0)
    {
        if (type == typeof(string) || type.IsPrimitive || type.IsEnum)
            return Another(type, type.IsValueType ? Activator.CreateInstance(type) : null);
        if (type.IsArray)
        {
            var item = type.GetArrayRank() == 1 && depth < 4 ? Make(type.GetElementType(), depth + 1) : null;
            var array = Array.CreateInstance(type.GetElementType()!, Enumerable.Repeat(item == null ? 0 : 1, type.GetArrayRank()).ToArray());
            if (item != null) array.SetValue(item, 0);
            return item == null && depth == 0 ? null : array;
        }
        if (type.IsInterface && type.IsGenericType && type.Namespace == "System.Collections.Generic")
        {
            var args = type.GetGenericArguments();
            var made = args.Length == 2 ? typeof(Dictionary<,>).MakeGenericType(args)
                : type.Name.Contains("Set", StringComparison.Ordinal) ? typeof(HashSet<>).MakeGenericType(args) : args[0].MakeArrayType();
            return Make(made, depth);
        }
        if (type.IsAbstract || !Ours(type) || OfEngine(type)) return null;
        if (Nullable.GetUnderlyingType(type) is { } under) return Make(under, depth);
        foreach (var ctor in type.GetConstructors(Any).OrderBy(c => c.GetParameters().Length))
        {
            var args = ctor.GetParameters().Select(p => depth >= 4 || p.ParameterType == type || p.ParameterType.IsByRefLike || p.ParameterType.IsByRef
                ? null : Make(p.ParameterType, depth + 1)).ToArray();
            if (args.Contains(null)) continue;
            try { return ctor.Invoke(args); }
            catch (TargetInvocationException) { }   // needs the engine or real data
        }
        return type.IsValueType ? Activator.CreateInstance(type) : null;
    }

    static bool OfEngine(Type type)
    {
        for (var t = type; t != null; t = t.BaseType) if (t.Assembly.GetName().Name == "GodotSharp") return true;
        return false;
    }
}
