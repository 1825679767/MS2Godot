using Ms2.Formats.World;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;
using static Ms2.Ui.Tests.DungeonRoomPanelTests;

namespace Ms2.Ui.Tests;

/// <summary>
/// The room panel's reward slots (RefreshRewardPreview, uidungeonroomdialog.cpp:966-1054) through the dialog: the box path the keys 0x2a and
/// 0x1d choose behind the debug gate, and the tradable entry's trade count. One fixture on its own: the debug mode is the process-wide
/// <see cref="InputKeyHandler.DebugMode"/>, which other fixtures read.
/// </summary>
[DataFixture]
[NonParallelizable]
public class DungeonRoomRewardSlotTests
{
    static List<int> SlotIds(Env e) => RewardSlots(e).Select(s => s.Item.ItemId).ToList();

    static List<int> Listed(DungeonRoomData room, bool boxes) =>
        DungeonRoomInfoPanel.PreviewItems(Tables(), room, 0, 60, null, boxes).Take(DungeonRoomInfoPanel.RewardItemCount).Select(x => x.ItemId).ToList();

    /// <summary>
    /// The keys are read with IsKeyDown(key, true, 0) (:985-987; the bDebugOnly flag, unit_14116d540_inputkeyhandler.cpp:180): both held in
    /// normal play list the preview row only; in the debug mode they list the drop boxes' items. Through the panel's key hook and gate.
    /// </summary>
    [Test]
    [GameData]
    public void TheTwoKeysListTheBoxesOnlyInTheDebugMode()
    {
        var room = Rooms().RoomList.FirstOrDefault(r => r.GroupType > 0 && r.MaxUserCount > 0 && r.RewardDropBoxIds.Count > 0
            && Tables().RewardPreviews.GetDungeon((int) r.Id) != null && !Listed(r, true).SequenceEqual(Listed(r, false)));
        if (room == null) Assert.Ignore("no room whose preview row differs from its boxes");
        bool before = InputKeyHandler.DebugMode;
        try
        {
            InputKeyHandler.DebugMode = false;
            var e = Make(room, before: x => x.C.Hooks.KeyDown = k => k is 0x2a or 0x1d);
            Assert.That(SlotIds(e), Is.EqualTo(Listed(room, false)), "both keys held, no debug mode: the preview row");
            InputKeyHandler.DebugMode = true;
            e.Panel.Refresh();
            Assert.That(SlotIds(e), Is.EqualTo(Listed(room, true)), "both keys held in the debug mode: the boxes");
            e.C.Hooks.KeyDown = k => k == 0x2a;
            e.Panel.Refresh();
            Assert.That(SlotIds(e), Is.EqualTo(Listed(room, false)), "one key held in the debug mode: the preview row");
        }
        finally { InputKeyHandler.DebugMode = before; }
    }

    /// <summary>
    /// A tradable entry's item has its transfer count set to 0 (SetTransferCount(0), :1039-1040); the others keep the made item's own count.
    /// Every room's slots through the panel: the count is 0 exactly for the tradable entries.
    /// </summary>
    [Test]
    [GameData]
    public void OnlyATradableEntrysSlotItemHasTheTradeCountZero()
    {
        var rooms = Rooms().RoomList.Where(r => r.GroupType > 0 && r.MaxUserCount > 0 && r.RewardDropBoxIds.Count > 0).ToList();
        if (rooms.Count == 0) Assert.Ignore("no rooms with reward boxes");
        var e = Make(rooms[0], before: x => x.Model.HasLocalPlayer = true);
        int tradable = 0, plain = 0;
        foreach (var r in rooms)
        {
            e.Panel.SetRoom(r);
            e.Panel.Refresh();
            var entries = DungeonRoomInfoPanel.PreviewItems(Tables(), r, 0, 60).Take(DungeonRoomInfoPanel.RewardItemCount).ToList();
            var slots = e.Model.ItemSlots.Where(k => k.Key.StartsWith("DungeonRoomDialog_", StringComparison.Ordinal))
                .OrderBy(k => int.Parse(k.Key.Substring("DungeonRoomDialog_".Length))).ToList();
            Assert.That(slots.Count, Is.EqualTo(entries.Count), $"room {r.Id}");
            for (int i = 0; i < entries.Count; i++)
            {
                var item = slots[i].Value.Item;
                Assert.That(item.MadeTransferCount, Is.EqualTo(entries[i].Tradable ? 0u : (uint?) null), $"room {r.Id} slot {i} item {entries[i].ItemId}");
                if (entries[i].Tradable) tradable++; else plain++;
            }
        }
        TestContext.Out.WriteLine($"{rooms.Count} rooms: tradable slots {tradable}, other slots {plain}");
        Assert.That(plain, Is.GreaterThan(0));
        if (tradable == 0) Assert.Ignore("this data lists no tradable entry");
    }

    /// <summary>
    /// The tooltip text for a counted transfer type (3 and 5) with the count set to 0 (SetTransferCount(0)) differs from the made default
    /// (count 1). No room's tradable preview entry has a counted type, so this takes the counted items the rooms' drop boxes hold; the count
    /// is asserted above 0 so the check cannot pass empty.
    /// </summary>
    [Test]
    [GameData]
    public void ACountedTypesTooltipTextChangesWithTheCountSetToZero()
    {
        var seen = new HashSet<int>();
        int counted = 0;
        foreach (var r in Rooms().RoomList.Where(r => r.GroupType > 0 && r.MaxUserCount > 0))
            foreach (var x in DungeonRoomInfoPanel.PreviewItems(Tables(), r, 0, 60, null, true))
            {
                if (x.Rank == 0) continue;                                    // a global drop row without PackageUIShowGrade: no rank, no trade rule of one
                var d = Tables().Items.Get(x.ItemId);
                if (d == null || d.IsPetItem || d.TransferType is not (3 or 5) || !seen.Add(x.ItemId)) continue;
                counted++;
                var model = new UiModel(Tables());
                var zero = Item.Create(Tables().Items, x.ItemId, x.Rank); zero.MadeTransferCount = 0;
                var one = Item.Create(Tables().Items, x.ItemId, x.Rank);
                var a = new ItemTooltip(model, 0x200); a.Fill(zero);
                var b = new ItemTooltip(model, 0x200); b.Fill(one);
                Assert.That(a.Data["notExchange"], Is.Not.EqualTo(b.Data["notExchange"]), $"item {x.ItemId}: no count left vs the made count of 1");
            }
        TestContext.Out.WriteLine($"{counted} counted items");
        Assert.That(counted, Is.GreaterThan(0), "the data has counted transfer types in the room drop boxes");
    }
}
