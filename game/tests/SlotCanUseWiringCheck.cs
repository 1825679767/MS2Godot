using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Godot;
using Ms2.Net.Packets;
using Ms2.Ui.Skills;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/slot_canuse_wiring.tscn, with game data): the quick slots' item use test is the own player's
/// PC::CanUseItem (pc.cpp:4683, MyPC). The slot world the HUD builds takes <see cref="LiveSession.CanUseOwnItem"/>; with it a
/// PC bang item is usable only with a PC bang grade, a VIP item only while the premium time runs, a wedding item only while the
/// wedding manager is in progress, and an item bound to another character never. The slot world's record-only default (what
/// the slots used before) refuses the first three even when the player qualifies. Quits with 0 when all hold, else 1.
/// </summary>
public partial class SlotCanUseWiringCheck : Node
{
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    public override void _Ready()
    {
        try { Run(); }
        catch (Exception e) { fails.Add("threw " + e); }
        foreach (var f in fails) GD.Print("slot_canuse_wiring FAIL: " + f);
        GD.Print(fails.Count == 0 ? "slot_canuse_wiring OK" : $"slot_canuse_wiring {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    /// <summary>Every item id of the data in file order: the KMS itemdata/ tables' rows, or the GMS2 files of one item each
    /// (<see cref="Ms2.Formats.World.PerItemFiles"/>) by id.</summary>
    static IEnumerable<int> ItemIds(Ms2.Formats.Pack.PackSet packs)
    {
        var perItem = Ms2.Formats.World.PerItemFiles.Index(packs);
        if (perItem.Count > 0)
        {
            var ids = new List<int>(perItem.Keys);
            ids.Sort();
            foreach (int id in ids) yield return id;
            yield break;
        }
        var perFile = new Regex(@"^itemdata/(\d+)\.xml$");
        foreach (var entry in packs.List("Xml"))
        {
            if (!perFile.IsMatch(entry)) continue;
            foreach (var e in Ms2.Formats.Text.PackXml.Parse(packs.Read("Xml", entry)).Root.Elements("item"))
                if (int.TryParse((string)e.Attribute("id"), out int id)) yield return id;
        }
    }

    /// <summary>The first item id of each requirement alone (PC bang, VIP, wedding, none), no pet or maid item.</summary>
    static (int pcBang, int vip, int wedding, int plain) Ids()
    {
        int pcBang = 0, vip = 0, wedding = 0, plain = 0;
        foreach (int id in ItemIds(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir)))
        {
            if (LiveSession.ItemDataOf(id) is not { IsPetItem: false, HasMaidId: false } d) continue;
            int flags = (d.PCBang ? 1 : 0) + (d.Vip ? 1 : 0) + (d.Wedding ? 1 : 0);
            if (flags > 1) continue;
            if (d.PCBang) pcBang = pcBang == 0 ? id : pcBang;
            else if (d.Vip) vip = vip == 0 ? id : vip;
            else if (d.Wedding) wedding = wedding == 0 ? id : wedding;
            else plain = plain == 0 ? id : plain;
            if (pcBang != 0 && vip != 0 && wedding != 0 && plain != 0) break;
        }
        return (pcBang, vip, wedding, plain);
    }

    void Run()
    {
        var (pcBangId, vipId, weddingId, plainId) = Ids();
        GD.Print($"slot_canuse_wiring: items pc bang {pcBangId}, vip {vipId}, wedding {weddingId}, plain {plainId}");
        if (pcBangId == 0 || vipId == 0 || weddingId == 0 || plainId == 0) { fails.Add("an item kind is missing from the data"); return; }
        var live = new LiveSession();
        AddChild(live);
        live.Me.User = new UserBlock();
        var world = new SlotWorld { ItemData = LiveSession.ItemDataOf, CanUseItem = live.CanUseOwnItem };   // as HudScene.QuickSlotWorld builds it live
        var before = new SlotWorld { ItemData = LiveSession.ItemDataOf };                                   // the record-only default the slots had
        EquipItem Item(int id, long bind = 0) => new() { Id = id, Uid = id, Amount = 1, Rarity = 1, Transfer = new ItemTransfer { HasBinding = bind != 0, BindingId = bind } };

        var plain = Item(plainId);
        Check(world.CanUse(new EquipItem { Id = plainId, Uid = 1, Amount = 1 }), "an item without a transfer block is not usable (unbound)");
        Check(world.CanUse(plain), "a plain item is not usable");
        Check(!world.CanUse(Item(plainId, live.CharacterId + 9)), "an item bound to another character is usable");
        Check(world.CanUse(Item(plainId, live.CharacterId)), "an item bound to the own character is not usable");

        var pcBang = Item(pcBangId);
        live.Me.User.PcBangGrade = 0;
        Check(!world.CanUse(pcBang), "a PC bang item is usable without a PC bang grade");
        live.Me.User.PcBangGrade = 1;
        Check(world.CanUse(pcBang), "a PC bang item is not usable with a PC bang grade");
        Check(!before.CanUse(pcBang), "the default (no PC bang feed) let the PC bang item through");

        var vip = Item(vipId);
        live.Me.PremiumTime = 0;
        Check(!world.CanUse(vip), "a VIP item is usable without VIP");
        live.Me.PremiumTime = live.ServerTime + 86_400;
        Check(world.CanUse(vip), "a VIP item is not usable while the premium time runs");
        Check(!before.CanUse(vip), "the default (no VIP feed) let the VIP item through");
        live.Me.PremiumTime = live.ServerTime - 1;
        Check(!world.CanUse(vip), "a VIP item is usable after the premium time ended");

        var wedding = Item(weddingId);
        Check(!world.CanUse(wedding), "a wedding item is usable without a wedding");
        live.Wedding.OnPacket(new WeddingPacket(0) { Proxy = new WeddingProxyState(0, 3, 0, 0, default, default, 0, "", "", "", "", Array.Empty<WeddingLogEntry>()) });
        Check(live.Wedding.IsInProgress, "precondition: the wedding proxy state 3 is in progress");
        Check(world.CanUse(wedding), "a wedding item is not usable while the wedding is in progress");
        Check(!before.CanUse(wedding), "the default (no wedding feed) let the wedding item through");

        Check(live.OwnItemUsePc() == live.OwnItemUsePc() && live.CanUseOwnItem == live.CanUseOwnItem, "the use inputs or the check are made per call");
    }
}
