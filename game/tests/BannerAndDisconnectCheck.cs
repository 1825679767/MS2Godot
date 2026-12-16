using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Godot;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Windowed scene check (res://tests/banner_and_disconnect.tscn) for P8 system banners and P14 disconnect / error boxes.
/// Measures UI open cost (first in session + repeat) for uisystemtext and uimessagebox, verifies visual rendering of
/// repeat xN warnings, independent quest banners, fallback dungeon error notices, and the two-button Return to Login /
/// Exit Game disconnect prompt with readable hints. Pass --shots DIR after `--` to save before/after PNGs.
/// </summary>
public partial class BannerAndDisconnectCheck : Node
{
    readonly List<string> fails = new();
    string shotDir;
    ColorRect bg;

    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    async Task SaveShot(string name)
    {
        if (string.IsNullOrEmpty(shotDir)) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var img = GetViewport().GetTexture().GetImage();
        if (img == null) { Check(false, $"screenshot {name}: null image"); return; }
        var path = Path.Combine(shotDir, name);
        var err = img.SavePng(path);
        Check(err == Error.Ok, $"save {name}: {err}");
        GD.Print($"check: shot {name} ({img.GetWidth()}x{img.GetHeight()})");
    }

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
            if (args[i] == "--shots") shotDir = args[i + 1];
        if (!string.IsNullOrEmpty(shotDir)) Directory.CreateDirectory(shotDir);

        bg = new ColorRect { Color = new Color(0.10f, 0.13f, 0.18f, 1.0f) };
        bg.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(bg);

        _ = RunAsync();
    }

    static string TextIn(UiHost h, AsDisplayObject clip, string childStep)
    {
        var step = h.Child(childStep, clip) as AsDisplayObject;
        if (step == null) return "";
        var tf = h.Child("textField", step) as AsTextField;
        return tf?.Text ?? "";
    }

    async Task RunAsync()
    {
        try
        {
            var dataDir = Settings.DataDir;
            Check(!string.IsNullOrEmpty(dataDir), "MS2_DATA must be set");
            if (string.IsNullOrEmpty(dataDir)) { Finish(); return; }

            var packs = PackSet.Shared(dataDir);
            var assets = UiAssets.Shared(packs);
            UiCode.Load(dataDir);
            var tables = GameTables.Shared(packs, assets.Language);
            MessageBoxData.CommonByKey = tables.Common;
            var model = new UiModel(tables) { HasLocalPlayer = true };
            var stage = GetViewport().GetVisibleRect().Size;

            // 1. Measure UI open cost: uisystemtext first-in-session & repeat-open (classic vs enhanced)
            double OpenSystemTextMs(bool classic, out MovieDialog dialog, out SystemTextController ctrl)
            {
                ctrl = new SystemTextController { TickMs = () => (uint)Time.GetTicksMsec(), ClassicBanners = classic };
                long t0 = Stopwatch.GetTimestamp();
                dialog = new MovieDialog(assets, ctrl, model, stage);
                AddChild(dialog);
                return Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            }

            double stClassicFirst = OpenSystemTextMs(classic: true, out var stBefore, out var cBefore);
            await Frames(5);
            for (int i = 0; i < 5; i++)
            {
                cBefore.ShowMessage("Skill is on cooldown.", SystemTextController.Warning, 0);
                await Frames(2);
            }
            await Frames(12);
            var warnBefore = stBefore.Host.Child("m_gameWarnMessage") as AsDisplayObject;
            Check(TextIn(stBefore.Host, warnBefore, "step1") == "Skill is on cooldown.", "classic warning shows plain text");
            await SaveShot("p8_before_classic.png");
            stBefore.Host.Unload();
            stBefore.QueueFree();
            await Frames(2);

            double stEnhancedRepeat = OpenSystemTextMs(classic: false, out var stAfter, out var cAfter);
            await Frames(5);
            for (int i = 0; i < 5; i++)
            {
                cAfter.ShowMessage("Skill is on cooldown.", SystemTextController.Warning, 0);
                await Frames(2);
            }
            cAfter.ShowMessage("Slay Slimes (3/8)", SystemTextController.Quest, 0);
            await Frames(16);
            var warnAfter = stAfter.Host.Child("m_gameWarnMessage") as AsDisplayObject;
            var questAfter = stAfter.Host.Child("m_questMessage") as AsDisplayObject;
            Check(TextIn(stAfter.Host, warnAfter, "step1") == "Skill is on cooldown. x5", "enhanced repeat warning shows x5");
            Check(TextIn(stAfter.Host, questAfter, "step1") == "Slay Slimes (3/8)", "independent quest banner displays");
            await SaveShot("p8_after_enhanced.png");

            // P14 fallback dungeon error on a clean SystemText instance so it displays immediately
            stAfter.Host.Unload();
            stAfter.QueueFree();
            await Frames(2);

            OpenSystemTextMs(classic: false, out var stDungeon, out var cDungeon);
            await Frames(5);
            var fallback = DungeonRoomErrorNotice.Of(0x22, 0, k => tables.Common(k) ?? "", _ => null);
            Check(fallback.Kind == RoomErrorKind.SystemNotice && fallback.Text == "Cannot enter dungeon (error 34).", "fallback dungeon notice text");
            cDungeon.ShowMessage(fallback.Text, SystemTextController.Warning, 0);
            await Frames(16);
            var warnDungeon = stDungeon.Host.Child("m_gameWarnMessage") as AsDisplayObject;
            Check(TextIn(stDungeon.Host, warnDungeon, "step1") == "Cannot enter dungeon (error 34).", "fallback dungeon notice rendered");
            await SaveShot("p14_after_dungeon_fallback.png");

            stDungeon.Host.Unload();
            stDungeon.QueueFree();
            await Frames(2);

            // 2. Measure uimessagebox open cost and capture P14 before/after disconnect boxes
            long mbT0 = Stopwatch.GetTimestamp();
            var mbCtrl = new MessageBoxController { PlaySound = _ => { } };
            var mbMovie = new MovieDialog(assets, mbCtrl, model, stage);
            AddChild(mbMovie);
            double mbFirstMs = Stopwatch.GetElapsedTime(mbT0).TotalMilliseconds;
            await Frames(4);

            // Before: classic 1-button OK box with raw Winsock disconnect message (no hint, no Return to Login button)
            var rawText = FrontEndConnection.Disconnected(10054, tables.Common);
            var oldBox = MessageBoxQueue.Create(0, rawText, null, "");
            Check(mbCtrl.ShowMessage(oldBox) == 1, "classic disconnect box opens");
            await Frames(14);
            await SaveShot("p14_before_disconnect.png");
            mbCtrl.CloseBox();
            await Frames(4);

            // After: P14 2-button To Login / Exit Game box (exact client socket reason for 10054; hint on unmapped/give-up)
            int returned = 0, exited = 0;
            var newText = DisconnectNotice.FormatDisconnectWithHint(10054, tables.Common);
            Check(newText == DisconnectNotice.FormatDisconnect(10054, tables.Common), "mapped socket 10054 preserves exact client reason");
            var unmappedText = DisconnectNotice.FormatDisconnectWithHint(99999, tables.Common);
            Check(unmappedText.Contains("99999", StringComparison.Ordinal) && unmappedText.Contains("\n", StringComparison.Ordinal), "unmapped socket appends hint");
            var giveUpText = DisconnectNotice.FormatGiveUpWithHint(tables.Common);
            Check(giveUpText.Contains("7", StringComparison.Ordinal) && giveUpText.Contains("\n", StringComparison.Ordinal), "give-up appends hint");
            var newBox = DisconnectNotice.BuildDisconnectBox(newText, () => returned++, () => exited++);
            Check(mbCtrl.ShowMessage(newBox) == 1, "enhanced disconnect box opens");
            await Frames(14);
            var mbox = mbCtrl.MovieBox() as AsDisplayObject;
            Check(mbox != null, "disconnect movie box exists");
            if (mbox != null)
            {
                string b0 = Rt.ToString(mbMovie.Host.Get(mbMovie.Host.Child("m_button0", mbox), "label"));
                string b1 = Rt.ToString(mbMovie.Host.Get(mbMovie.Host.Child("m_button1", mbox), "label"));
                Check(b0 == DisconnectNotice.ReturnToLoginLabel, $"button0 label '{b0}'");
                Check(b1 == DisconnectNotice.ExitGameLabel, $"button1 label '{b1}'");
            }
            await SaveShot("p14_after_disconnect.png");

            // Escape must not exit; Enter must choose Return to Login.
            mbCtrl.ProcessKey("escape");
            await Frames(2);
            Check(exited == 0 && returned == 0 && !mbCtrl.IsIdle, "Escape ignored on disconnect box");
            mbCtrl.ProcessKey("enter");
            await Frames(2);
            Check(returned == 1 && exited == 0, "Enter chooses Return to Login");

            mbMovie.Host.Unload();
            mbMovie.QueueFree();
            await Frames(2);

            // Repeat open cost for uimessagebox
            long mbT1 = Stopwatch.GetTimestamp();
            var mbCtrl2 = new MessageBoxController { PlaySound = _ => { } };
            var mbMovie2 = new MovieDialog(assets, mbCtrl2, model, stage);
            AddChild(mbMovie2);
            double mbRepeatMs = Stopwatch.GetElapsedTime(mbT1).TotalMilliseconds;
            mbMovie2.Host.Unload();
            mbMovie2.QueueFree();

            GD.Print($"check: open ms uisystemtext first={stClassicFirst:F1} repeat={stEnhancedRepeat:F1}, uimessagebox first={mbFirstMs:F1} repeat={mbRepeatMs:F1}");
        }
        catch (Exception ex)
        {
            Check(false, $"exception: {ex}");
        }
        Finish();
    }

    void Finish()
    {
        foreach (var f in fails) GD.PushError("banner/disconnect check FAIL: " + f);
        GD.Print($"banner/disconnect check: {(fails.Count == 0 ? "PASS" : $"FAIL ({fails.Count})")}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
