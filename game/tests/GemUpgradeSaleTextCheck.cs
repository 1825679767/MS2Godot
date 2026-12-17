using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/gem_upgrade_sale_text.tscn): the socket window's gem upgrade page (UIItemSocketSystemDialog 0x4f0a)
/// with a bag gem staged (OnSelectItemResult, op 7) shows the SaleGemStoneUpgrade game event's rate in m_content.m_saleDesc
/// when the event starts while the window is open (GameEventManagerCli Packet1 -> NotifyGameEventChanged -> the page's
/// OnGameEventChanged @0x140f7a440, FUN_140f78110) and drops it when the event is removed (Packet2). The fee goes to
/// m_upgradeFee, not over the sale text (the exe's write into m_saleDesc is kept fixed). Then the item remake window
/// (UIItemRemakeOptionDialog, registered for NotifyGameEventChanged by vfunc_8 :244) with an armour picked (state 2) asks for
/// the armour again when a SaleRemake event starts or ends (OnGameEventChanged :355-363: mode 4 on KMS, the local ingredient
/// list on GMS2), and not for other events. A stand-in live session carries the gem and the armour; the remake's sends are
/// caught. Quits with 0 when all checks pass, else 1.
/// </summary>
public partial class GemUpgradeSaleTextCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new GemUpgradeSaleTextDriver());
    }
}

/// <summary>Driver at tree root so it outlives the ChangeSceneToFile into res://ui/hud.tscn.</summary>
public partial class GemUpgradeSaleTextDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const BindingFlags PrivateStatic = BindingFlags.Static | BindingFlags.NonPublic;
    const long GemUid = 9301, ArmourUid = 9302;
    const int ArmourId = 11300073;
    const int EventId = 70, Rate = 1000;
    const byte RemakeClass = 0;   // every item class (GetRemakeSaleRate takes class 0 for all)
    LiveSession session;
    HudScene hud;
    ItemSocketSystemDialogController socket;
    MovieDialog movie;
    ItemRemakeOptionDialogController remake;
    readonly List<IOutPacket> remakeSent = new();
    readonly List<long> remakeAsked = new();
    int gemId, stage, wait;
    readonly List<string> fails = new();
    readonly ulong startMs = Time.GetTicksMsec();

    void Check(bool ok, string what) { GD.Print($"gem_upgrade_sale_text {(ok ? "ok" : "FAIL")}: {what}"); if (!ok) fails.Add(what); }

    void Finish()
    {
        if (LiveSession.Instance == session && session != null)
        {
            typeof(LiveSession).GetProperty("Instance")!.SetValue(null, null);
            session.Free();
            session = null;
        }
        GD.Print(fails.Count == 0 ? "gem_upgrade_sale_text OK" : $"gem_upgrade_sale_text {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
        SetProcess(false);
    }

    T Get<T>(string name) => (T)typeof(HudScene).GetField(name, Private)!.GetValue(hud);
    void Call(string name, params object[] args) => typeof(HudScene).GetMethod(name, Private)!.Invoke(hud, args);

    public override void _Ready()
    {
        try
        {
            var packs = Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir);
            var tables = GameTables.Shared(packs, GameOptions.StringLanguage);
            var gems = tables.GemstoneUpgrades;
            // a gem with a next tier that takes the sale (mask 8 takes none, FUN_140627a20)
            gemId = gems.ItemIds.OrderBy(i => i)
                .FirstOrDefault(i => gems.Find(i) is { } r && (r.Mask & 8) == 0 && !gems.IsLastTier(r) && tables.Items.Get(i) != null);
            if (gemId == 0) { fails.Add("no upgradable gem in the data"); Finish(); return; }
            session = new LiveSession();
            var kinds = (ItemKinds)typeof(LiveSession).GetMethod("Kinds", PrivateStatic)!.Invoke(null, null);
            var baseSlots = (Func<int, int>)typeof(LiveSession).GetMethod("BaseSlotTable", PrivateStatic)!.Invoke(null, null);
            session.Items.TabOf = id => kinds.TabOf(id);
            session.Items.BaseSlots ??= baseSlots;
            int tab = kinds.TabOf(gemId);
            session.Items.Apply(new ItemMessage.LoadTab(tab, new[] { new EquipItem { Id = gemId, Uid = GemUid, InventorySlot = 0, Amount = 1, Rarity = 1 } }));
            if (tables.Items.Get(ArmourId) == null) { fails.Add("no remake armour in the data"); Finish(); return; }
            var armour = new EquipItem { Id = ArmourId, Uid = ArmourUid, InventorySlot = 0, Amount = 1, Rarity = 4, RemakeCount = 3 };
            armour.Options.Stat[2][1] = 10;
            armour.Options.Stat[2][3] = 12;
            session.Items.Apply(new ItemMessage.LoadTab(kinds.TabOf(ArmourId), new[] { armour }));
            typeof(LiveSession).GetProperty("Inventory")!.SetValue(session, new InventoryView(session.Items));
            typeof(LiveSession).GetProperty("Instance")!.SetValue(null, session);
            GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
        }
        catch (Exception e) { fails.Add("setup threw " + e); Finish(); }
    }

    /// <summary>GameEvent 0xB2 through the session's dispatch (OnGameEvent): kind 1 adds the sale (a SaleRemake with its item class
    /// byte, gameevent.cpp:1995), kind 2 removes it.</summary>
    void GameEvent(bool add, string name = "SaleGemStoneUpgrade", int id = EventId)
    {
        var w = new ByteWriter();
        if (add) { w.WriteByte(1); w.WriteInt(1); w.WriteUnicodeString(name); w.WriteInt(id); w.WriteInt(Rate); if (name == "SaleRemake") w.WriteByte(RemakeClass); }
        else { w.WriteByte(2); w.WriteInt(1); w.WriteInt(id); }
        var m = GameEventMessage.Read(new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()));
        typeof(LiveSession).GetMethod("OnGameEvent", Private)!.Invoke(session, new object[] { m });
    }

    /// <summary>OnGameEventChanged's SendChangeAttributesMode4(Cur): the armour looked up again; KMS sends mode 4 with it.</summary>
    void RemakeAskedAgain(string what)
    {
        bool gms2 = remake.Gms2;
        bool sent = remakeSent.Count == 1 && remakeSent[0] is ChangeAttributesRequest { Mode: 4 } r && r.Uid == ArmourUid;
        Check(remakeAsked.Contains(ArmourUid) && (gms2 ? remakeSent.Count == 0 : sent),
            $"{what}: the picked armour is asked again (looked up {remakeAsked.Count}, sent {remakeSent.Count}, gms2 {gms2})");
        Check(remake.State == 2 && remake.Cur?.Uid == ArmourUid, $"{what}: still picked (state {remake.State})");
        remakeSent.Clear(); remakeAsked.Clear();
    }

    object Content()
    {
        var page = socket.Pages[0];
        var root = typeof(ItemSocketSystemPage).GetField("Root", Private)!.GetValue(page);
        return root == null ? null : movie.Host.Child("m_content", root);
    }

    string Text(string field) =>
        Content() is { } c && movie.Host.Child(field, c) is { } f ? movie.Host.Get(f, "htmlText")?.ToString() ?? "" : null;

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 240_000) { fails.Add($"timed out at stage {stage}"); Finish(); return; }
        try
        {
            switch (stage)
            {
                case 0:
                    if (GetTree().CurrentScene is not HudScene h || !Ms2Godot.Field.LoadComplete) return;
                    if (++wait < 30) return;
                    hud = h;
                    Call("SelectItemSocketSystemTab", 0);
                    wait = 0; stage = 1;
                    return;
                case 1:
                    socket = Get<ItemSocketSystemDialogController>("itemSocketSystem");
                    movie = Get<MovieDialog>("itemSocketSystemMovie");
                    if ((socket == null || movie == null || Content() == null) && ++wait < 600) return;
                    Check(socket != null && movie != null && Content() != null, "the gem upgrade page is open");
                    if (Content() == null) { Finish(); return; }
                    // OnSelectItemResult for a bag gem: no equipment (uid 0), the gem's uid
                    socket.OnPacket(new ItemSocketSystemPacket(ItemSocketSystemOp.StageGemUpgradeResult) { Uid = 0, Slot = 0xff, ItemUid = GemUid, Rate = 0.5f });
                    wait = 0; stage = 2;
                    return;
                case 2:
                    if (++wait < 5) return;
                    Check(Text("m_saleDesc") == "", $"no sale: no sale text ({Text("m_saleDesc")})");
                    GameEvent(true);
                    Check(session.GameRuleSales.GemStoneUpgradeRate == Rate, $"the rule holds the event's rate ({session.GameRuleSales.GemStoneUpgradeRate})");
                    wait = 0; stage = 3;
                    return;
                case 3:
                    if (++wait < 5) return;
                    string sale = Text("m_saleDesc"), fee = Text("m_upgradeFee");
                    Check(!string.IsNullOrEmpty(sale) && sale.Contains("10"), $"the event started while open shows its 10% sale ({sale})");
                    // the GMS2 movie has no m_content.m_upgradeFee: nothing is written there, the sale text stays
                    Check(fee == null || fee != "" && fee != sale, $"the fee goes to its own field ({fee ?? "no field in this movie"})");
                    GameEvent(false);
                    Check(session.GameRuleSales.GemStoneUpgradeRate == 0, "the removed event drops the rate");
                    wait = 0; stage = 4;
                    return;
                case 4:
                    if (++wait < 5) return;
                    Check(Text("m_saleDesc") == "", $"the removed event clears the sale text ({Text("m_saleDesc")})");
                    Call("OpenItemRemake");
                    wait = 0; stage = 5;
                    return;
                case 5:
                    remake = Get<ItemRemakeOptionDialogController>("itemRemake");
                    var remakeMovie = Get<MovieDialog>("itemRemakeMovie");
                    if ((remake == null || remakeMovie == null || !remakeMovie.Loaded) && ++wait < 600) return;
                    Check(remake != null && remakeMovie is { Loaded: true }, "the item remake window is open");
                    if (remake == null) { Finish(); return; }
                    wait = 0; stage = 6;
                    return;
                case 6:
                    if (++wait < 10) return;
                    remake.Send = remakeSent.Add;
                    var find = remake.FindItem;
                    remake.FindItem = uid => { remakeAsked.Add(uid); return find(uid); };
                    remake.OnPacket(new ChangeAttributesPacket(6) { Result = 0 }, null);                 // the open answer: state 1
                    remake.OnPacket(new ChangeAttributesPacket(4) { Uid = ArmourUid, Ingredients = new() }, null);   // the pick: state 2
                    Check(remake.State == 2 && remake.Cur?.Uid == ArmourUid, $"the armour is picked (state {remake.State})");
                    remakeSent.Clear(); remakeAsked.Clear();
                    GameEvent(true, "SaleRemake", EventId + 1);
                    RemakeAskedAgain("a SaleRemake event started");
                    GameEvent(false, "SaleRemake", EventId + 1);
                    RemakeAskedAgain("the SaleRemake event ended");
                    GameEvent(true, "SaleGemStoneUpgrade", EventId + 2);
                    Check(remakeAsked.Count == 0 && remakeSent.Count == 0, $"another event: the remake is not asked again ({remakeAsked.Count}, {remakeSent.Count})");
                    GameEvent(false, "SaleGemStoneUpgrade", EventId + 2);
                    Finish();
                    return;
            }
        }
        catch (Exception e) { Check(false, $"stage {stage} threw " + e); Finish(); }
    }
}
