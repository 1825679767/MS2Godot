using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The dungeon room panel's reward preview (UIDungeonRoomInfo::RefreshRewardPreview @0x1412b2250): the preview table, the unique box
/// items and the sort, over every room of the data set (needs MS2_DATA). Compared by item ids and counts, never by text.
/// </summary>
[DataFixture]
public class DungeonRoomRewardTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static GameTables Tables()
    {
        var d = DataSets.Dir();
        packs ??= new PackSet(d);
        return tables ??= new GameTables(packs, "en");
    }

    // ---- the table and its items ----

    [Test]
    public void ARewardPreviewItemReadsItsTagJobsAndLevelRange()
    {
        var e = XElement.Parse("<item itemID=\"13100007\" grade=\"3\" itemTag=\"EVENT\" reqJobs=\"70,10\" reqLevel=\"50-60\"/>");
        var i = RewardPreviewItem.Load(e);
        Assert.That((i.ItemId, i.Rank, i.Tag), Is.EqualTo((13100007, 3, RewardPreviewItemTag.Event)));
        Assert.That(i.ReqJobs, Is.EqualTo(new[] { 70, 10 }));
        Assert.That((i.ReqLevelLow, i.ReqLevelHigh), Is.EqualTo((50, 60)));
        Assert.That(RewardPreviewItem.ParseTag("New"), Is.EqualTo(RewardPreviewItemTag.New));
        Assert.That(RewardPreviewItem.ParseTag("other"), Is.EqualTo(RewardPreviewItemTag.None));
        // a range of another shape stays unread (GetLevelRangeAttr)
        Assert.That(RewardPreviewItem.Load(XElement.Parse("<item itemID=\"1\" reqLevel=\"50\"/>")).ReqLevelHigh, Is.EqualTo(0));
    }

    [Test]
    public void ThePreviewItemsAreFilteredByJobGroupAndLevel()
    {
        var any = RewardPreviewItem.Load(XElement.Parse("<item itemID=\"1\"/>"));
        Assert.That(any.IsValid(10, 1), Is.True, "no job list and no level range: shown to everyone");
        var knight = RewardPreviewItem.Load(XElement.Parse("<item itemID=\"1\" reqJobs=\"10\" reqLevel=\"20-30\"/>"));
        Assert.That(knight.IsValid(10, 25), Is.True);
        Assert.That(knight.IsValid(1, 25), Is.True, "job group 1 counts as 10 (IsJobValid)");
        Assert.That(knight.IsValid(20, 25), Is.False);
        Assert.That(knight.IsValid(10, 31), Is.False);
        Assert.That(knight.IsValid(10, 19), Is.False);
    }

    [Test]
    [GameData]
    public void TheCompareListsAHigherTagThenRankThenTypeThenId()
    {
        var t = Tables();
        var items = t.Items;
        var known = new List<ItemData>();
        foreach (var box in t.IndividualDrops.BoxIds.Take(300))
        {
            var l = new List<ItemDropEntry>();
            t.IndividualDrops.GetBoxItems(items, box, 0, 2, false, l);
            known.AddRange(l.Select(x => items.Get(x.ItemId)).Where(d => d != null && d.Rank > 0));
        }
        if (known.Count == 0 || !known.Any(d => d.Rank > known[0].Rank)) Assert.Ignore("this data has no two ranked items in its boxes");
        var a = known[0];
        var higher = known.First(d => d.Rank > a.Rank);
        RewardPreviewItem P(ItemData d, RewardPreviewItemTag t = RewardPreviewItemTag.None) => new() { ItemId = d.Id, Rank = d.Rank, Tag = t };
        Assert.That(RewardPreviewItem.Less(items, P(a, RewardPreviewItemTag.Event), P(higher)), Is.True, "a higher tag first, whatever the rank");
        Assert.That(RewardPreviewItem.Less(items, P(higher), P(a)), Is.True, "a higher rank first");
        Assert.That(RewardPreviewItem.Less(items, P(a), P(higher)), Is.False);
        Assert.That(RewardPreviewItem.Less(items, P(a), P(a)), Is.False, "an item is not before itself");
        Assert.That(RewardPreviewItem.Less(items, new RewardPreviewItem { ItemId = -5 }, P(a)), Is.False, "unknown data: false");
    }

    /// <summary>Every room of the data: with event boxes the grid lists their unique items first, tagged Event, then what it listed
    /// without them (RefreshRewardPreview :975-989).</summary>
    [Test]
    [GameData]
    public void EveryRoomListsTheEventBoxItemsFirstTaggedEvent()
    {
        var t = Tables();
        var drops = new List<ItemDropEntry>();
        uint box = 0;
        foreach (var id in t.IndividualDrops.BoxIds.Where(b => !IndividualDropTable.IsGlobalBox(b)))
        {
            drops.Clear();
            if (t.IndividualDrops.GetUniqueBoxItems(t.Items, id, 0, 2, drops) && drops.Count > 0) { box = (uint) id; break; }
        }
        if (box == 0) Assert.Ignore("this data has no individual drop box with an item");
        var expected = drops.Select(d => d.ItemId).ToList();
        int rooms = 0;
        foreach (var room in t.DungeonRooms.RoomList)
        {
            var plain = DungeonRoomInfoPanel.PreviewItems(t, room, 0, 60);
            var with = DungeonRoomInfoPanel.PreviewItems(t, room, 0, 60, new[] { box });
            Assert.That(plain.All(x => x.Tag != RewardPreviewItemTag.Event) || RawEventTag(room), Is.True, $"room {room.Id}");
            var ev = with.Where(x => x.Tag == RewardPreviewItemTag.Event).Select(x => x.ItemId).ToList();
            Assert.That(ev.Count, Is.GreaterThanOrEqualTo(expected.Count), $"room {room.Id}");
            Assert.That(expected.All(ev.Contains), Is.True, $"room {room.Id}: the event box items");
            Assert.That(with.Count, Is.EqualTo(plain.Count + expected.Count), $"room {room.Id}: the rest is what it listed without");
            Assert.That(DungeonRoomInfoPanel.PreviewItems(t, room, 0, 60, Array.Empty<uint>()).Select(x => x.ItemId), Is.EqualTo(plain.Select(x => x.ItemId)));
            rooms++;
        }
        TestContext.Out.WriteLine($"rooms={rooms} eventBox={box} items={expected.Count}");
        Assert.That(rooms, Is.GreaterThan(0));
    }

    /// <summary>The global preview sorts nothing: the event boxes' items, then the preview row's in the table's order.</summary>
    [Test]
    [GameData]
    public void TheUnsortedPreviewKeepsTheEventItemsThenTheTablesOrder()
    {
        var t = Tables();
        var drops = new List<ItemDropEntry>();
        var box = t.IndividualDrops.BoxIds.Where(b => !IndividualDropTable.IsGlobalBox(b)).First(b =>
        {
            drops.Clear();
            return t.IndividualDrops.GetUniqueBoxItems(t.Items, b, 0, 2, drops) && drops.Count > 0;
        });
        int moved = 0, rooms = 0;
        foreach (var room in t.DungeonRooms.RoomList)
        {
            if (RawPreviewItems(packs, (int) room.Id) is not { Count: > 0 } raw) continue;
            var row = raw.Select(RewardPreviewItem.Load).Where(x => x.IsValid(0, 60)).Select(x => x.ItemId).ToList();
            var got = DungeonRoomInfoPanel.PreviewItems(t, room, 0, 60, new[] { (uint) box }, sorted: false).Select(x => x.ItemId).ToList();
            Assert.That(got, Is.EqualTo(drops.Select(d => d.ItemId).Concat(row)), $"room {room.Id}");
            rooms++;
            if (!got.SequenceEqual(DungeonRoomInfoPanel.PreviewItems(t, room, 0, 60, new[] { (uint) box }).Select(x => x.ItemId))) moved++;
        }
        Assert.That(rooms, Is.GreaterThan(0));
        Assert.That(moved, Is.GreaterThan(0), "the sort moves items in some room");
    }

    static bool RawEventTag(DungeonRoomData room) => RawPreviewItems(packs, (int) room.Id)?.Any(e => RewardPreviewItem.Load(e).Tag == RewardPreviewItemTag.Event) == true;

    [Test]
    [GameData]
    public void AGlobalOrUnknownBoxListsNothing()
    {
        var t = Tables();
        var list = new List<ItemDropEntry>();
        Assert.That(t.IndividualDrops.GetUniqueBoxItems(t.Items, 5, 0, 2, list), Is.False, "ids below 10000000 are global boxes");
        Assert.That(t.IndividualDrops.GetUniqueBoxItems(t.Items, 99999999, 0, 2, list), Is.False);
        Assert.That(list, Is.Empty);
        Assert.That(IndividualDropTable.IsGlobalBox(9999999), Is.True);
        Assert.That(IndividualDropTable.IsGlobalBox(10000000), Is.False);
    }

    [Test]
    [GameData]
    public void TheUniqueItemsOfABoxHaveNoRepeatedIdAndNoHiddenOne()
    {
        var t = Tables();
        int checkedBoxes = 0;
        foreach (var id in t.IndividualDrops.BoxIds.Where(b => !IndividualDropTable.IsGlobalBox(b)).Take(400))
        {
            var list = new List<ItemDropEntry>();
            Assert.That(t.IndividualDrops.GetUniqueBoxItems(t.Items, id, 0, 2, list), Is.True);
            Assert.That(list.Select(x => x.ItemId).Distinct().Count(), Is.EqualTo(list.Count), $"box {id} lists an id twice");
            Assert.That(list.All(x => x.Tooltip != 2 && t.Items.Get(x.ItemId) != null), Is.True, $"box {id} lists a hidden or unknown item");
            checkedBoxes++;
        }
        if (checkedBoxes == 0) Assert.Ignore("this data has no individual drop box");
    }

    // ---- every room ----

    /// <summary>The preview row of the room by an independent read of the file: the last row of the id, its available items.</summary>
    static List<XElement> RawPreviewItems(PackSet p, int roomId)
    {
        string entry = TablePath.Resolve(p, "RewardPreview_dungeon.xml");
        if (entry == null) return null;
        var root = Ms2.Formats.Text.PackXml.Parse(p.Read("Xml", entry))?.Root;
        XElement row = null;
        foreach (var e in root?.Elements("preview") ?? Enumerable.Empty<XElement>())
            if (int.TryParse((string)e.Attribute("id"), out var id) && id == roomId) row = e;
        return row?.Elements("item").Where(i => FeatureElements.IsAvailable(p, i)).ToList();
    }

    /// <summary>
    /// Every room of the data: the reward grid lists its preview row (the items valid for the job and level), or, with no row, the
    /// unique items of its reward boxes, sorted by the client's compare. No room with a preview row or a displayable box item lists none.
    /// </summary>
    [TestCase(0, 60)]
    [TestCase(10, 30)]
    [TestCase(1, 60)]
    [TestCase(20, 60)]
    [TestCase(30, 60)]
    [TestCase(40, 60)]
    [TestCase(50, 60)]
    [TestCase(60, 60)]
    [TestCase(70, 60)]
    [TestCase(80, 60)]
    [TestCase(90, 60)]
    [TestCase(100, 60)]
    [TestCase(110, 60)]
    [GameData]
    public void EveryRoomListsItsRewardItems(int job, int level)
    {
        var t = Tables();
        t.RewardContents.PercentRoll = _ => true;      // the round rewards roll per item: every roll hits, so the lists compare
        int withItems = 0, rooms = 0;
        foreach (var room in t.DungeonRooms.RoomList)
        {
            rooms++;
            var got = DungeonRoomInfoPanel.PreviewItems(t, room, job, level);
            var raw = RawPreviewItems(packs, (int) room.Id);
            List<int> expected;
            if (raw != null)
            {
                expected = new();
                foreach (var e in raw)
                {
                    var i = RewardPreviewItem.Load(e);
                    if (i.IsValid(job, level)) expected.Add(i.ItemId);
                }
            }
            else
            {
                expected = new();
                foreach (var box in room.RewardDropBoxIds)
                {
                    var l = new List<ItemDropEntry>();
                    if (!t.IndividualDrops.GetBoxItems(t.Items, (int) box, job, 2, true, l)) continue;
                    var seen = new HashSet<int>();
                    foreach (var d in l)           // GetBoxItems without the dedupe: the first entry of an id per box
                        if (seen.Add(d.ItemId)) expected.Add(d.ItemId);
                }
                if (room.RoundGroup != null)
                {
                    var res = new Ms2.Quest.QuestRewards.RewardResult();
                    foreach (var round in room.RoundGroup.Rounds) t.RewardContents.GetReward(round.RewardId, room.DungeonLevel, res);
                    expected.AddRange(res.Items.Select(x => (int) x.ItemId));
                }
            }
            Assert.That(got.Select(x => x.ItemId).OrderBy(x => x), Is.EqualTo(expected.OrderBy(x => x)), $"room {room.Id}");
            for (int i = 1; i < got.Count; i++)
                Assert.That(RewardPreviewItem.Less(t.Items, got[i], got[i - 1]), Is.False, $"room {room.Id}: {got[i].ItemId} sorts before {got[i - 1].ItemId}");
            if (got.Count > 0) withItems++;
            if (raw is { Count: > 0 } && job == 0)
                Assert.That(got.Count + raw.Count(e => !RewardPreviewItem.Load(e).IsValid(job, level)), Is.EqualTo(raw.Count));
            if (raw == null && room.RewardDropBoxIds.Count > 0 && expected.Count == 0)
                TestContext.Out.WriteLine($"room {room.Id}: boxes {string.Join(",", room.RewardDropBoxIds)} list no item");
        }
        TestContext.Out.WriteLine($"rooms={rooms} withItems={withItems} job={job} level={level}");
        Assert.That(withItems, Is.GreaterThan(0));
    }

    /// <summary>
    /// Blaknov No. 1 (riyukuro/MS2Godot#221) on the KMS data: the room has no preview row, so the grid is its one reward
    /// box's displayable items for the job (the client's GetUniqueBoxItems): the job's own weapon of the box's one-per-job
    /// group, the thrown card deck, the ring, the earring and the ore, five icons for a wizard, a thief and an assassin
    /// alike. The deck stays for every job, as the box lists it without a job.
    /// </summary>
    [TestCase(30, 15200151)]
    [TestCase(70, 13100152)]
    [TestCase(80, 13400145)]
    [GameData]
    public void BlaknovNo1ListsTheJobsWeaponAndTheBoxsSharedItems(int job, int weapon)
    {
        if (DataSets.Name != "kms") Assert.Ignore("the KMS reward box of the room");
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("the KMS reward box of the room");
        var t = Tables();
        var room = t.DungeonRooms.RoomList.FirstOrDefault(r => r.Id == 21015001);
        if (room == null) Assert.Ignore("no Blaknov No. 1");
        var got = DungeonRoomInfoPanel.PreviewItems(t, room, job, 60).Select(x => x.ItemId).ToList();
        Assert.That(got, Is.EquivalentTo(new[] { weapon, 13400142, 12030049, 11230044, 30000575 }));
    }

    /// <summary>
    /// The rooms that name a reward drop box or have a preview row (the round-group rooms aside) never show an empty grid: a box room's
    /// first box item, and a preview row's first item for a player it is meant for (its first job and level), is listed.
    /// </summary>
    [Test]
    [GameData]
    public void NoRoomWithABoxOrAPreviewRowHasAnEmptyGrid()
    {
        var t = Tables();
        var empty = new List<uint>();
        foreach (var room in t.DungeonRooms.RoomList)
        {
            var preview = t.RewardPreviews.GetDungeon((int) room.Id);
            if (preview is { Count: > 0 })
            {
                var first = preview[0];
                int job = first.ReqJobs.Count > 0 ? first.ReqJobs[0] : 0, level = first.ReqLevelHigh > 0 ? first.ReqLevelHigh : 60;
                if (!DungeonRoomInfoPanel.PreviewItems(t, room, job, level).Any(x => x.ItemId == first.ItemId)) empty.Add(room.Id);
            }
            else if (room.RewardDropBoxIds.Count > 0 && DungeonRoomInfoPanel.PreviewItems(t, room, 0, 60).Count == 0 &&
                     room.RewardDropBoxIds.Any(b => !IndividualDropTable.IsGlobalBox((int) b) && t.IndividualDrops.Has((int) b)))
                empty.Add(room.Id);
        }
        Assert.That(empty, Is.Empty, "rooms with a box or a preview row and no item: " + string.Join(",", empty));
    }

    /// <summary>The room's description is the string table 0x15 text: a room with a uiDescription has one.</summary>
    [Test]
    [GameData]
    public void TheDescriptionIsTheFieldEntranceUiDescription()
    {
        var t = Tables();
        var rows = new GameStrings(packs, new[] { "en" }).Table("stringfieldenterance", "uiDescription");
        int with = 0;
        foreach (var room in t.DungeonRooms.RoomList)
        {
            string text = t.StringTableText(0x15, room.Id);
            bool raw = rows.TryGetValue(room.Id.ToString(), out var r) && !string.IsNullOrEmpty(r);
            Assert.That(text.Length > 0, Is.EqualTo(raw), $"room {room.Id}");
            if (raw) with++;
        }
        TestContext.Out.WriteLine($"{with} of {t.DungeonRooms.RoomList.Count()} rooms have a description");
        if (with == 0) Assert.Ignore("this data has no room description");
    }

    /// <summary>
    /// A room with no preview row lists the items its round group rewards (RefreshRewardPreview :1000-1010), and job group 1 reads the
    /// boxes as 10 (:974): every such room of the data lists each round reward item, and a job 1 player sees what a job 10 player does.
    /// </summary>
    [Test]
    [GameData]
    public void ARoomWithoutAPreviewRowListsItsRoundRewardsAndJobOneReadsTheBoxesAsTen()
    {
        var t = Tables();
        t.RewardContents.PercentRoll = _ => true;
        int withRounds = 0, missing = 0;
        foreach (var room in t.DungeonRooms.RoomList)
        {
            if (t.RewardPreviews.GetDungeon((int) room.Id) != null) continue;
            var one = DungeonRoomInfoPanel.PreviewItems(t, room, 1, 60).Select(x => x.ItemId).OrderBy(x => x).ToList();
            var ten = DungeonRoomInfoPanel.PreviewItems(t, room, 10, 60).Select(x => x.ItemId).OrderBy(x => x).ToList();
            Assert.That(one, Is.EqualTo(ten), $"room {room.Id}: job 1 counts as 10");
            if (room.RoundGroup == null) continue;
            var res = new Ms2.Quest.QuestRewards.RewardResult();
            foreach (var round in room.RoundGroup.Rounds) t.RewardContents.GetReward(round.RewardId, room.DungeonLevel, res);
            if (res.Items.Count == 0) continue;
            withRounds++;
            foreach (var r in res.Items)
                if (!ten.Contains((int) r.ItemId)) { missing++; TestContext.Out.WriteLine($"room {room.Id}: round item {r.ItemId} not listed"); }
        }
        TestContext.Out.WriteLine($"rooms with round reward items and no preview row: {withRounds}");
        Assert.That(missing, Is.EqualTo(0));
        if (withRounds == 0) Assert.Ignore("this data has no round-reward room without a preview row");
    }

    /// <summary>
    /// The box path (RefreshRewardPreview :984-987 with the preview row dropped): every room that has a preview row lists what its drop boxes'
    /// unique items and round rewards hold, not the row's items. The keys and the debug gate that choose this path are tested through the
    /// panel, in <see cref="DungeonRoomRewardSlotTests"/>.
    /// </summary>
    [Test]
    [GameData]
    public void TheBoxPathListsWhatTheBoxesAndRoundsHoldInsteadOfThePreviewRow()
    {
        var t = Tables();
        t.RewardContents.PercentRoll = _ => true;
        int rooms = 0, differ = 0;
        foreach (var room in t.DungeonRooms.RoomList)
        {
            if (t.RewardPreviews.GetDungeon((int) room.Id) == null) continue;
            var expected = new List<int>();
            var drops = new List<ItemDropEntry>();
            foreach (var box in room.RewardDropBoxIds)
            {
                drops.Clear();
                if (t.IndividualDrops.GetUniqueBoxItems(t.Items, (int) box, 10, 2, drops)) expected.AddRange(drops.Select(d => d.ItemId));
            }
            if (room.RoundGroup != null)
            {
                var res = new Ms2.Quest.QuestRewards.RewardResult();
                foreach (var round in room.RoundGroup.Rounds) t.RewardContents.GetReward(round.RewardId, room.DungeonLevel, res);
                expected.AddRange(res.Items.Select(r => (int) r.ItemId));
            }
            var held = DungeonRoomInfoPanel.PreviewItems(t, room, 10, 60, null, true).Select(x => x.ItemId).OrderBy(x => x).ToList();
            var row = DungeonRoomInfoPanel.PreviewItems(t, room, 10, 60).Select(x => x.ItemId).OrderBy(x => x).ToList();
            Assert.That(held, Is.EqualTo(expected.OrderBy(x => x).ToList()), $"room {room.Id}");
            rooms++;
            if (!held.SequenceEqual(row)) differ++;
        }
        TestContext.Out.WriteLine($"rooms with a preview row: {rooms}, of them listed differently with the keys held: {differ}");
        if (rooms == 0) Assert.Ignore("this data has no preview row");
        Assert.That(differ, Is.GreaterThan(0), "the keys change the list of some room");
    }

    /// <summary>
    /// Every made CItem has a transfer block (CItemTransfer::InitFromItem through FUN_140523c40), so a made item's tooltip has its trade
    /// lines. Every item the rooms list: the made item's tooltip has the "notExchange" text. The tradable entry's count of 0 (:1040) is
    /// checked through the panel, in <see cref="DungeonRoomRewardSlotTests"/>.
    /// </summary>
    [Test]
    [GameData]
    public void AMadeItemsTooltipHasTradeLines()
    {
        var t = Tables();
        var model = new UiModel(t);
        int items = 0, counted = 0;
        var seen = new HashSet<int>();
        foreach (var room in t.DungeonRooms.RoomList)
            foreach (bool boxes in new[] { false, true })
                foreach (var entry in DungeonRoomInfoPanel.PreviewItems(t, room, 10, 60, null, boxes))
                {
                    if (!seen.Add(entry.ItemId)) continue;
                    var item = Item.Create(t.Items, entry.ItemId, entry.Rank);
                    if (item == null) continue;
                    var tip = new ItemTooltip(model, 0x200);
                    Assert.That(tip.Fill(item), Is.True, "item " + entry.ItemId);
                    items++;
                    if (item.Data.IsPetItem) continue;          // the dismantle check is not ported: the member is left out
                    Assert.That(tip.Data.ContainsKey("notExchange"), Is.True, "item " + entry.ItemId + " (transfer type " + item.Data.TransferType + ")");
                    if (item.Data.TransferType is 3 or 5) counted++;
                }
        TestContext.Out.WriteLine($"made items listed by the rooms: {items}, counted transfer types: {counted}");
        if (items == 0) Assert.Ignore("this data lists no items");
    }

    /// <summary>
    /// A reward preview slot's tooltip (the binder's ItemInfoSlot through NotifyDragSlot::GetSlotTooltip): every item the rooms list gives
    /// an item tooltip through its bound slot name; another name gives none. Before, the dialogs answered no slot name, so hovering a reward
    /// showed nothing.
    /// </summary>
    [Test]
    [GameData]
    public void EveryPreviewSlotAnswersItsItemsTooltip()
    {
        var t = Tables();
        var model = new UiModel(t) { HasLocalPlayer = true };
        var binder = new ItemSlotBinder(model, "DungeonRoomDialog") { IconType = 0x403 };
        int items = 0;
        var seen = new HashSet<int>();
        foreach (var room in t.DungeonRooms.RoomList)
            foreach (var entry in DungeonRoomInfoPanel.PreviewItems(t, room, 10, 60))
            {
                if (!seen.Add(entry.ItemId)) continue;
                var item = Item.Create(t.Items, entry.ItemId, entry.Rank);
                if (item == null) continue;
                string name = binder.BindItem(item);
                var tip = binder.SlotTooltip(name);
                Assert.That(tip, Is.Not.Null, name);
                Assert.That(tip.Count, Is.GreaterThan(0), "item " + entry.ItemId + " has a tooltip body");
                items++;
            }
        Assert.That(binder.SlotTooltip("Other_1"), Is.Null, "a name the binder did not bind");
        binder.Clear();
        TestContext.Out.WriteLine("preview items with a slot tooltip: " + items);
        if (items == 0) Assert.Ignore("this data lists no items");
    }
}
