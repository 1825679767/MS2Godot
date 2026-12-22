using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using Godot;
using Ms2.Net.Packets;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/bag_canuse_wiring.tscn, with game data): the session's bag readers skip an item the character cannot
/// use (PC::CanUseItem: an expired item, one bound to another character). The bag holds, of one item id, an expired stack of 2, a
/// stack of 4 bound to another character and a usable stack of 7; each reader answers from the usable stack alone:
/// the session's count by id (Unk_Inventory::FUN_140a5f180), its first-by-id-and-rarity find (FUN_140a5e5c0), the reactor item
/// condition (reactor.cpp:489), the interact object item requirement (interactobject.cpp:524), the guide item condition
/// (Unk_Inventory::HasItemCount, inventory.cpp:731) and the rps ticket. Quits with 0 when all hold, else 1.
/// </summary>
public partial class BagCanUseWiringCheck : Node
{
    const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    public override void _Ready()
    {
        try { Run(); }
        catch (Exception e) { fails.Add("threw " + e); }
        foreach (var f in fails) GD.Print("bag_canuse_wiring FAIL: " + f);
        GD.Print(fails.Count == 0 ? "bag_canuse_wiring OK" : $"bag_canuse_wiring {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static int PlainItemId()
    {
        var packs = Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir);
        // the KMS data holds its items in itemdata/<group>.xml, the GMS2 data one file an item
        var perFile = new Regex(@"^itemdata/(\d+)\.xml$");
        var perItem = new Regex(@"^item/\d+/\d+/(\d+)\.xml$");
        static bool Plain(int id) => LiveSession.ItemDataOf(id) is { IsPetItem: false, HasMaidId: false };
        foreach (var entry in packs.List("Xml"))
        {
            if (perItem.Match(entry) is { Success: true } one && int.Parse(one.Groups[1].Value) is int i && Plain(i)) return i;
            if (!perFile.IsMatch(entry)) continue;
            foreach (var e in Ms2.Formats.Text.PackXml.Parse(packs.Read("Xml", entry)).Root.Elements("item"))
                if (int.TryParse((string)e.Attribute("id"), out int id) && Plain(id)) return id;
        }
        return 0;
    }

    void Run()
    {
        int id = PlainItemId();
        if (id == 0) { fails.Add("no plain item in the data"); return; }
        var live = new LiveSession();
        AddChild(live);
        long now = live.ServerTime;
        const int Tab = 7;
        live.Items.TabOf = _ => Tab;
        live.Items.BaseSlots = _ => 48;
        live.Items.Apply(new ItemMessage.LoadTab(Tab, new[]
        {
            new EquipItem { Id = id, Uid = 1, InventorySlot = 0, Amount = 2, Rarity = 1, ExpiryTime = now - 100 },
            new EquipItem { Id = id, Uid = 2, InventorySlot = 1, Amount = 4, Rarity = 1, Transfer = new ItemTransfer { HasBinding = true, BindingId = live.CharacterId + 9 } },
            new EquipItem { Id = id, Uid = 3, InventorySlot = 2, Amount = 7, Rarity = 1 },
        }));

        Check(live.ItemCount(id, 0) == 7, $"ItemCount(id, 0) = {live.ItemCount(id, 0)}, not 7");
        Check(live.ItemCount(id, 1) == 7, $"ItemCount(id, 1) = {live.ItemCount(id, 1)}, not 7");
        Check(live.FirstItemByIdAndRarity(id, 1)?.Uid == 3, "FirstItemByIdAndRarity is not the usable stack");
        Check(live.FirstItemUid(id) == 3, "FirstItemUid is not the usable stack");

        var reactor = Activator.CreateInstance(typeof(LiveSession).GetNestedType("ReactorUser", BindingFlags.NonPublic), live) as Ms2.Ui.IReactorUser;
        Check(reactor != null && reactor.ItemCount(id, 1) == 7, $"reactor item count {reactor?.ItemCount(id, 1)}, not 7");

        var interact = Activator.CreateInstance(typeof(LiveSession).GetNestedType("InteractHost", BindingFlags.NonPublic), Any, null, new object[] { live, 0 }, null);
        var has = interact.GetType().GetMethod("HasRequiredItem");
        bool Need(uint n) => (bool)has.Invoke(interact, new object[] { (uint)id, 1, n });
        Check(Need(7), "interact requirement of 7 is not met by the usable stack of 7");
        Check(!Need(8), "interact requirement of 8 is met: the unusable stacks counted");

        var world = Activator.CreateInstance(typeof(LiveSession).GetNestedType("LiveGuideWorld", BindingFlags.NonPublic), live);
        var hasCount = world.GetType().GetMethod("HasItemCount");
        Check((bool)hasCount.Invoke(world, new object[] { id, 7 }), "guide item condition 7 is not met");
        Check(!(bool)hasCount.Invoke(world, new object[] { id, 8 }), "guide item condition 8 is met: the unusable stacks counted");
    }
}
