using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/cash_premium_hud_wiring.tscn): verifies the live HUD wiring for F5:
/// 1. WatchVip is attached at HUD load and CommunityNotifyCount(0x4f1b) reflects claimable VIP benefits.
/// 2. Opening inventory via real keyboard input (Key.I) and dragging out a non-droppable VIP item triggers
///    ItemUseError == 7 -> OpenDialog(0x4f1b) -> UIVIPDialog opens (invenslot.cpp:1461).
/// 3. With UIPcBangDialog closed, the PC bang 10s Godot.Timer fires and increments PcBang.ReceivableCount and
///    UpperHud.PcBangReceivable (uipcbangdialog.cpp:238-242).
/// 4. PremiumClub mode 0 for the own PC queues the quick slots' gray state (OnPremiumClub @0x141739f90,
///    scenestategame.cpp:8436-8437: MyPC::vfunc_108 -> FUN_1419f37f0(1)); another player's id does not.
/// Quits with 0 when all checks pass, else 1.
/// </summary>
public partial class CashPremiumHudWiringCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new CashPremiumHudWiringDriver());
    }
}

/// <summary>Driver at tree root so it outlives the ChangeSceneToFile into res://ui/hud.tscn.</summary>
public partial class CashPremiumHudWiringDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    LiveSession session;
    HudScene hud;
    InventoryController inv;
    Godot.Timer pcBangTimer;
    int vipItemId, vipItemTab;
    int stage, wait;
    readonly List<string> fails = new();
    readonly ulong startMs = Time.GetTicksMsec();

    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    static void Tap(Key key)
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
    }

    void Finish()
    {
        if (LiveSession.Instance == session && session != null && !session.IsInsideTree())
        {
            typeof(LiveSession).GetProperty("Instance")!.SetValue(null, null);
            session.Free();
            session = null;
        }
        foreach (var f in fails) GD.Print("cash_premium_hud_wiring FAIL: " + f);
        GD.Print(fails.Count == 0 ? "cash_premium_hud_wiring OK" : $"cash_premium_hud_wiring {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
        SetProcess(false);
    }

    public override void _Ready()
    {
        try
        {
            var packs = Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir);
            var tables = GameTables.Shared(packs, "en");
            // Find a VIP item (Vip == true); Transfer.Rule = 0 makes ItemTradeRules.CanDrop false so DragOut reaches ItemUseError == 7.
            foreach (var b in tables.Vip.BenefitItems)
            {
                var d = tables.Items.Get(b.ItemId);
                if (d != null && d.Vip)
                {
                    vipItemId = b.ItemId;
                    vipItemTab = 0;
                    break;
                }
            }
            if (vipItemId == 0)
            {
                fails.Add("no VIP item found in Vip.BenefitItems");
                Finish();
                return;
            }

            session = new LiveSession();
            // Set selfObject >= 0 so GameSceneHudOpen opens GameMenu immediately when HudScene loads.
            typeof(LiveSession).GetField("selfObject", Private)!.SetValue(session, 1);
            session.Me.PremiumTime = 0; // not VIP yet so ItemUseError(vipItem) == 7
            session.Items.TabOf = _ => vipItemTab;
            session.Items.BaseSlots = _ => 48;
            session.Items.Apply(new ItemMessage.LoadTab(vipItemTab, new[]
            {
                new EquipItem { Id = vipItemId, Uid = 9001, InventorySlot = 0, Amount = 1, Rarity = 1, Transfer = new ItemTransfer { Rule = 0 } },
            }));
            typeof(LiveSession).GetProperty("Inventory")!.SetValue(session, new InventoryView(session.Items));
            typeof(LiveSession).GetProperty("Instance")!.SetValue(null, session);
            GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
        }
        catch (Exception e)
        {
            fails.Add("setup threw " + e);
            Finish();
        }
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 240_000) { fails.Add($"timed out at stage {stage}"); Finish(); return; }
        try
        {
            switch (stage)
            {
                case 0:
                {
                    if (GetTree().CurrentScene is not HudScene h || !Field.LoadComplete) return;
                    if (++wait < 30) return;
                    hud = h;

                    // 1. WatchVip must already be active at HUD startup (before opening VIP dialog).
                    bool vipWatched = (bool)typeof(HudScene).GetField("vipWatched", Private)!.GetValue(hud)!;
                    Check(vipWatched, "WatchVip was not attached at HUD GameMenu startup");

                    // 2. Open Inventory via real keyboard input (Key.I).
                    Check(!hud.VipDialogOpenScripted, "precondition: VIP dialog closed before inventory shortcut");
                    Tap(Key.I);
                    wait = 0;
                    stage = 1;
                    return;
                }
                case 1:
                {
                    if (++wait < 15) return;
                    inv = (InventoryController)typeof(HudScene).GetField("inventory", Private)!.GetValue(hud);
                    if (inv == null || inv.IsClosed)
                    {
                        if (wait > 120) { fails.Add("Key.I did not open InventoryController"); Finish(); }
                        return;
                    }
                    // Switch to the VIP item's tab and drag slot 0 off the bag (InvenSlot::vfunc_17 -> OpenDialog(0x4f1b)).
                    inv.View.SelectTab(vipItemTab);
                    inv.DragOut("InventoryDialog.0");
                    wait = 0;
                    stage = 2;
                    return;
                }
                case 2:
                {
                    if (++wait < 15) return;
                    Check(hud.VipDialogOpenScripted, "dragging a non-droppable VIP item out of Inventory did not open UIVIPDialog (0x4f1b)");
                    if (hud.VipDialogOpenScripted) hud.ToggleVip();
                    inv.Close();

                    // 3. GameMenu VIP notify badge (0x4f1b): enable VIP time and verify CommunityNotifyCount(0x4f1b).
                    var hudModel = (UiModel)typeof(HudScene).GetField("hudModel", Private)!.GetValue(hud)!;
                    var gameMenu = (GameMenuController)typeof(HudScene).GetField("gameMenu", Private)!.GetValue(hud);
                    Check(gameMenu != null, "GameMenuController was not opened");
                    if (gameMenu != null)
                    {
                        session.Me.PremiumTime = session.ServerTime + 86_400;
                        session.Vip.ApplyClaimedList(Array.Empty<int>());
                        int expectedAll = hudModel.Tables.Vip.BenefitItems.Count;
                        int gotAll = gameMenu.NotifyCount(VipDialogController.UiId);
                        Check(expectedAll > 0 && gotAll == expectedAll,
                            $"GameMenu NotifyCount(0x4f1b) expected {expectedAll} claimable benefits, got {gotAll}");
                        int firstBenefitId = hudModel.Tables.Vip.BenefitItems[0].Id;
                        session.Vip.ApplyBenefitClaimed(firstBenefitId);
                        int gotAfterClaim = gameMenu.NotifyCount(VipDialogController.UiId);
                        Check(gotAfterClaim == expectedAll - 1,
                            $"GameMenu NotifyCount(0x4f1b) after claiming 1 benefit expected {expectedAll - 1}, got {gotAfterClaim}");
                    }

                    // 4. PC bang closed-dialog 10s Godot.Timer refresh.
                    Check(!hud.PcBangDialogOpenScripted, "precondition: UIPcBangDialog must be closed");
                    session.PcBang.Apply(new PcBangBonus(
                        PcBangBonusKind.Info, 0, 1, 0, 0, 0x00, 0,
                        new[] { new PcBangPlayBonus(vipItemId, 1, 1, 0, 60_000, 0) },
                        Array.Empty<PcBangGiftItem>(),
                        Show: false, PlayedIndex: 0, RewardGiftId: 0, NoticeCode: 0), featurePcBangEnabled: true, serverTick: 0);
                    Check(session.PcBang.ReceivableCount == 0, $"precondition: PcBang.ReceivableCount expected 0, got {session.PcBang.ReceivableCount}");

                    var timerField = typeof(HudScene).GetField("pcBangReceivableTimer", Private);
                    pcBangTimer = timerField?.GetValue(hud) as Godot.Timer;
                    Check(pcBangTimer != null, "HudScene did not create pcBangReceivableTimer Godot.Timer when IsPcBang became true");
                    if (pcBangTimer == null) { Finish(); return; }
                    Check(Math.Abs(pcBangTimer.WaitTime - 10.0) < 0.001, $"pcBangReceivableTimer.WaitTime expected 10.0, got {pcBangTimer.WaitTime}");
                    Check(!pcBangTimer.OneShot, "pcBangReceivableTimer must repeat (OneShot == false)");
                    Check(!pcBangTimer.IsStopped(), "pcBangReceivableTimer must be running while IsPcBang is true and dialog is closed");

                    // Advance elapsed play time past 60_000 ms (ReceivableCount stays 0 until the Timer fires UpdateReceivable).
                    typeof(PcBangState).GetProperty(nameof(PcBangState.PlayTimeMs))!.SetValue(session.PcBang, 70_000);
                    Check(session.PcBang.ReceivableCount == 0, "ReceivableCount must stay 0 before timer fires");
                    pcBangTimer.WaitTime = 0.05;
                    pcBangTimer.Start();
                    wait = 0;
                    stage = 3;
                    return;
                }
                case 3:
                {
                    if (++wait < 15) return;
                    Check(!hud.PcBangDialogOpenScripted, "UIPcBangDialog must still be closed when timer fires");
                    Check(session.PcBang.ReceivableCount == 1,
                        $"PC bang closed timer did not update ReceivableCount to 1 (got {session.PcBang.ReceivableCount})");
                    var upper = (UpperHudController)typeof(HudScene).GetField("upperHudSide", Private)!.GetValue(hud);
                    Check(upper != null && upper.PcBangReceivable == 1,
                        $"UpperHud.PcBangReceivable expected 1 after closed timer tick, got {upper?.PcBangReceivable}");
                    stage = 4;
                    return;
                }
                case 4:
                {
                    var info = (MainPlayerInfoController)typeof(HudScene).GetField("playerInfo", Private)!.GetValue(hud);
                    if (info == null) { fails.Add("HudScene.playerInfo missing"); Finish(); return; }
                    var onPremium = typeof(LiveSession).GetMethod("OnPremiumClub", Private)!;
                    long end = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 86_400;
                    info.FlushSlotRefresh();
                    onPremium.Invoke(session, new object[] { new PremiumClub(PremiumClubKind.Time, 0, true, 2, end, Array.Empty<int>()) });
                    Check(!info.HasPendingSlotRefresh, "another player's premium time must not queue the own quick slots");
                    info.FlushSlotRefresh();
                    onPremium.Invoke(session, new object[] { new PremiumClub(PremiumClubKind.Time, 0, true, 1, end, Array.Empty<int>()) });
                    Check(info.HasPendingGrayRefresh, "the own premium time must queue the quick slots' gray state (FUN_1419f37f0(1))");
                    Finish();
                    return;
                }
            }
        }
        catch (Exception e)
        {
            fails.Add($"stage {stage} threw {e}");
            Finish();
        }
    }
}
