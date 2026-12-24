using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/ox_quiz_entry.tscn): the UGC OX quiz buttons in the live HUD.
/// 1. The game scene's open list (uiservice.cpp:758-759) opens the quiz buttons 0x4f7d in the own house only while the event is
///    enabled (UIOxQuizDialog::vfunc_65, uioxquizdialog.cpp:51): not while disabled, not in another account's house.
/// 2. The buttons' cool time check is the own house on a field of map type 3 (FUN_1418fd280, FUN_1418fd2f0, uicommon.cpp:353, :373),
///    and the promote's shutdown check is the content shutdown 0x3d (unit_140dfef30_ugcoxevent.cpp:198).
/// 3. The system menu reads the HUD's host flag for the event field's leave warning (unit_140dfef30_ugcoxevent.cpp:341).
/// 4. The buttons' cool time is refreshed by the cube mode switch only (FUN_140ef4330, uiugccubepalettedialog.cpp:2496, :2507),
///    on entering and on leaving, not each frame and not once the buttons are closed; leaving the field (CloseClosableDialogs,
///    UnwatchQuiz) closes the buttons and clears the event and host flags.
/// 5. Entering the cube mode closes the open bag (CUIService::FUN_141adc190) and leaves the quiz buttons open.
/// Quits with 0 when all checks pass, else 1.
/// </summary>
public partial class OxQuizEntryCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new OxQuizEntryDriver());
    }
}

/// <summary>Driver at tree root so it outlives the ChangeSceneToFile into res://ui/hud.tscn.</summary>
public partial class OxQuizEntryDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const long Own = 7001, Other = 7002;
    const int HomeField = 62000000;
    LiveSession session;
    HudScene hud;
    int stage, wait;
    long fakeTick;
    float baseRemain;

    static bool Near(float a, float b) => Math.Abs(a - b) < 0.01f;

    bool CubePaletteOpen => (bool)typeof(HudScene).GetProperty("CubePaletteOpen", Private)!.GetValue(hud)!;
    bool BagOpen => typeof(HudScene).GetField("inventory", Private)!.GetValue(hud) is Ms2.Ui.Hud.InventoryController { IsClosed: false };
    readonly List<string> fails = new();
    readonly ulong startMs = Time.GetTicksMsec();

    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    void Finish()
    {
        if (LiveSession.Instance == session && session != null && !session.IsInsideTree())
        {
            typeof(LiveSession).GetProperty("Instance")!.SetValue(null, null);
            session.Free();
            session = null;
        }
        foreach (var f in fails) GD.Print("ox_quiz_entry FAIL: " + f);
        GD.Print(fails.Count == 0 ? "ox_quiz_entry OK" : $"ox_quiz_entry {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
        SetProcess(false);
    }

    public override void _Ready()
    {
        session = new LiveSession();
        typeof(LiveSession).GetField("selfObject", Private)!.SetValue(session, 1);
        typeof(LiveSession).GetProperty("Instance")!.SetValue(null, session);
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }

    void SetOwner(long owner) => typeof(CubeMapInfo).GetProperty("Owner")!.SetValue(session.CubeMap, owner);

    void OpenOnEntry() => typeof(HudScene).GetMethod("OpenHomeResizeOnEntry", Private)!.Invoke(hud, null);

    void SetHud(string field, object value) => typeof(HudScene).GetField(field, Private)!.SetValue(hud, value);

    OxQuizDialogController OxController => (OxQuizDialogController)typeof(HudScene).GetField("oxQuiz", Private)!.GetValue(hud);

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 240_000) { fails.Add($"timed out at stage {stage}"); Finish(); return; }
        try
        {
            if (stage == 0)
            {
                if (GetTree().CurrentScene is not HudScene h || !Field.LoadComplete) return;
                if (++wait < 30) return;
                hud = h;
                var packs = Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir);
                Check(HomeOptionHost.FieldIsHome(packs, HomeField), $"precondition: field {HomeField} has map type 3 in this data set");
                var hudModel = (Ms2.Ui.UiModel)typeof(HudScene).GetField("hudModel", Private)!.GetValue(hud)!;
                Check(hudModel.HasLocalPlayer, "precondition: the HUD has the local player");
                typeof(LiveSession).GetField("accountId", Private)!.SetValue(session, Own);
                var enter = new ServerEnter { ObjectId = 1, CharacterId = 1, Channel = 1, Wallet = new long[14], UnlockedMaps = Array.Empty<int>(), UnlockedTaxis = Array.Empty<int>() };
                typeof(LiveSession).GetField("entry", Private)!.SetValue(session,
                    new GameEntry(enter, null, new RequestFieldEnter(0, HomeField, 0, 0, 0, 0, default, default, 0)));
                Check(session.FieldId == HomeField, "precondition: the session's field is the home field");

                // 1. the entry open
                SetOwner(Own);
                SetHud("oxQuizEnable", false);
                OpenOnEntry();
                Check(hud.OxQuiz == null, "the quiz buttons opened in the own house while the event is not enabled");
                SetOwner(Other);
                SetHud("oxQuizEnable", true);
                OpenOnEntry();
                Check(hud.OxQuiz == null, "the quiz buttons opened in another account's house");
                SetOwner(Own);
                OpenOnEntry();
                Check(hud.OxQuiz != null, "the quiz buttons did not open on entering the own house with the event enabled");

                // 2. the cool time and shutdown checks
                var ox = OxController;
                Check(ox != null, "no quiz buttons controller");
                if (ox != null)
                {
                    Check(ox.CoolTimeActive(), "the cool time check is off in the own house on a map type 3 field");
                    SetOwner(Other);
                    Check(!ox.CoolTimeActive(), "the cool time check is on in another account's house");
                    SetOwner(Own);
                    Check(!ox.CreateShutdown(), "the promote is shut down without the content shutdown");
                    session.ContentShutdown.Apply(new ushort[] { 0x3d });
                    Check(ox.CreateShutdown(), "the content shutdown 0x3d does not shut the promote down");
                    session.ContentShutdown.Clear();
                }

                // 3. the system menu's host flag
                SetHud("ugcOxHost", true);
                typeof(HudScene).GetMethod("OpenSystemMenu", Private)!.Invoke(hud, null);
                var menu = (SystemMenuController)typeof(HudScene).GetField("systemMenu", Private)!.GetValue(hud);
                var hostHook = typeof(SystemMenuController).GetField("UgcOxHost")?.GetValue(menu) as Func<bool>;
                Check(hostHook != null, "the system menu has no UGC OX host hook");
                if (hostHook != null)
                {
                    Check(hostHook(), "the system menu does not see the HUD's host flag");
                    SetHud("ugcOxHost", false);
                    Check(!hostHook(), "the system menu keeps the host flag after it was cleared");
                }
                menu?.Close();
                stage = 1; wait = 0;
                return;
            }
            var oxc = OxController;
            if (stage == 1)
            {
                // 4. the cool time follows the cube mode switch, not the frame
                if (oxc == null) { fails.Add("no quiz buttons controller for the cool time stage"); Finish(); return; }
                oxc.TickMs = () => fakeTick;
                fakeTick = 1000;
                oxc.RefreshCoolTime();
                baseRemain = oxc.LastCooltime.Remain;
                fakeTick = 4000;
                stage = 2; wait = 0;
                return;
            }
            if (stage == 2)
            {
                // the open bag closes with the switch (CUIService::FUN_141adc190, uiservice.cpp:1521-1541), the quiz buttons stay
                if (wait == 0)
                {
                    typeof(LiveSession).GetProperty("Inventory")!.SetValue(session, new Ms2.Net.Packets.InventoryView(session.Items));
                    Check(hud.OpenInventoryScripted(), "precondition: the bag opens");
                }
                if (++wait < 10 || (!BagOpen && wait < 600)) return;
                Check(Near(oxc.LastCooltime.Remain, baseRemain), $"the quiz buttons' cool time was refreshed with no cube mode switch ({oxc.LastCooltime.Remain} s left, {baseRemain} before)");
                Check(BagOpen, "precondition: the bag is open before the cube mode");
                session.CubeCraft.Set(1, 0, null, false);
                Check(session.CubeCraft.InCubeMode, "precondition: the cube mode is on");
                stage = 3; wait = 0;
                return;
            }
            if (stage == 3)
            {
                if (!CubePaletteOpen && ++wait < 120) return;
                Check(CubePaletteOpen, "precondition: the cube palette opened in the cube mode");
                if (BagOpen && ++wait < 240) return;     // its close animation
                Check(!BagOpen, "the bag stays open in the cube mode");
                Check(Near(oxc.LastCooltime.Remain, baseRemain - 3), $"entering the cube mode did not refresh the quiz buttons' cool time ({oxc.LastCooltime.Remain} s left, {baseRemain} before)");
                fakeTick = 6000;
                session.CubeCraft.Set(0, 0, null, false);
                stage = 31; wait = 0;
                return;
            }
            if (stage == 31)
            {
                if (++wait < 10) return;
                Check(Near(oxc.LastCooltime.Remain, baseRemain - 5), $"leaving the cube mode did not refresh the quiz buttons' cool time ({oxc.LastCooltime.Remain} s left, {baseRemain} before)");
                oxc.Close();
                stage = 32; wait = 0;
                return;
            }
            if (stage == 32)
            {
                // closed buttons (the close tween ended) are not refreshed by the next switch
                if (hud.OxQuiz != null && ++wait < 120) return;
                Check(hud.OxQuiz == null, "precondition: the quiz buttons closed");
                fakeTick = 8000;
                session.CubeCraft.Set(1, 0, null, false);
                stage = 33; wait = 0;
                return;
            }
            if (stage == 33)
            {
                if (!CubePaletteOpen && ++wait < 120) return;
                Check(Near(oxc.LastCooltime.Remain, baseRemain - 5), $"the cube mode switch refreshed closed quiz buttons ({oxc.LastCooltime.Remain} s left, {baseRemain} before)");
                session.CubeCraft.Set(0, 0, null, false);
                stage = 4; wait = 0;
                return;
            }
            if (stage == 4)
            {
                if (++wait < 5) return;
                // the field's leave and the relogin's HUD teardown
                SetHud("ugcOxHost", true);
                SetHud("oxQuizEnable", true);
                OpenOnEntry();
                Check(hud.OxQuiz != null, "precondition: the quiz buttons reopened in the own house");
                typeof(HudScene).GetMethod("CloseClosableDialogs", Private)!.Invoke(hud, null);
                typeof(HudScene).GetMethod("UnwatchQuiz", Private)!.Invoke(hud, null);
                Check(hud.OxQuiz == null, "the quiz buttons stay open after the field's leave");
                Check(typeof(HudScene).GetField("oxQuizMovie", Private)!.GetValue(hud) == null, "the quiz buttons' movie stays after the field's leave");
                Check(!(bool)typeof(HudScene).GetField("oxQuizEnable", Private)!.GetValue(hud)!, "the event flag stays set after the field's leave");
                Check(!(bool)typeof(HudScene).GetField("ugcOxHost", Private)!.GetValue(hud)!, "the host flag stays set after the field's leave");
                Finish();
            }
        }
        catch (Exception e)
        {
            fails.Add($"stage {stage} threw {e}");
            Finish();
        }
    }
}
