using System;
using System.IO;
using System.Linq;
using Godot;
using Ms2.Avm2;
using Ms2.Formats.Options;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Flow;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// On-display verification for Item (d) Settings export/import (res://tests/settings_backup_check.tscn):
/// 1. Opens Options from the lobby (Login Simple Mode) and verifies Settings backup buttons on Graphics (not Experimental)
///    (d_options_backup_lobby.png) while absent from Interface; then opens in-game Options and verifies them under
///    Interface -> Client (d_options_backup.png) while absent from Experimental.
/// 2. Configures custom settings.cfg, GameOption.xml, keyboard+gamepad keybinds, Inventory dialog position, and
///    custom chat window tab name, then captures d_before_export.png.
/// 3. Exports to a .zip archive via SettingsBackupHost.ExportNow.
/// 4. Wipes user://settings.cfg and user://Config/, clears keybinds, reloads layout to defaults, verifies wiped state,
///    and captures d_after_wipe.png.
/// 5. Imports the zip back via SettingsBackupHost.ImportNow (verifying automatic pre-import backup in user://backups/),
///    verifies identical settings, keybinds (keyboard + pad), dialog position, and chat tab, and captures d_after_import.png.
/// 6. Imports the same zip onto another character (5555/9999) and verifies cross-character files were written cleanly.
/// </summary>
public partial class SettingsBackupCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new SettingsBackupDriver());
    }
}

public partial class SettingsBackupDriver : Node
{
    string shotDir;
    int failures;

    void Fail(string msg) { failures++; GD.Print("settings-backup-check: FAIL " + msg); }

    /// <summary>The system cursor and tooltip delay options: the cached value follows settings.cfg and applies live (the
    /// cursor layer draws or drops its shapes, the tooltip movie takes the delay).</summary>
    void CheckUiOptions(string when, bool on)
    {
        var layer = MouseCursorLayer.Instance;
        bool drawn = layer != null && (layer.Drawing || layer.Shapes != null);
        int delay = on ? Ms2.Ui.TooltipDelay.Smooth : Ms2.Ui.TooltipDelay.Classic;
        GD.Print($"settings-backup-check: {when} systemCursor={Settings.SystemCursor} drawn={drawn} layer={layer != null} tooltipDelay={Settings.TooltipDelay} live={Ms2.Ui.TooltipDelay.Mode}");
        if (Settings.SystemCursor != on) Fail($"{when}: system cursor option {Settings.SystemCursor}, expected {on}");
        if (layer != null && drawn != on) Fail($"{when}: system cursor shapes drawn={drawn}, expected {on}");
        if (Settings.TooltipDelay != delay || Ms2.Ui.TooltipDelay.Mode != delay)
            Fail($"{when}: tooltip delay {Settings.TooltipDelay} live {Ms2.Ui.TooltipDelay.Mode}, expected {delay}");
    }
    async System.Threading.Tasks.Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async System.Threading.Tasks.Task<bool> Until(Func<bool> cond, int maxFrames)
    {
        for (int i = 0; i < maxFrames; i++) { if (cond()) return true; await Frames(1); }
        return cond();
    }

    void Shot(string name)
    {
        if (string.IsNullOrEmpty(shotDir)) return;
        DirAccess.MakeDirRecursiveAbsolute(shotDir);
        GetViewport().GetTexture().GetImage().SavePng(Path.Combine(shotDir, name));
    }

    public override async void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
            if (args[i] == "--out") shotDir = args[i + 1];

        const ulong AcctA = 1001, CharA = 2002;
        const ulong AcctB = 5555, CharB = 9999;
        CharacterFolder.Shot = new CharacterFolder((long)AcctA, (long)CharA);

        // 1a) Lobby (Login Simple Mode): native Game tab is disabled, so Settings backup buttons live in their own section
        //     on Graphics (the page the lobby opens on), not on Experimental.
        var assets = UiAssets.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir));
        var lobbyOpts = new FrontEndOptions(assets, GameFlow.SceneIdFor(GameFlow.State.Login));
        AddChild(lobbyOpts);
        lobbyOpts.Open();
        if (!await Until(() => lobbyOpts.IsOpen && lobbyOpts.Host.Movie?.Host?.Entity != null, 300))
        {
            Done("FrontEndOptions (lobby) did not open");
            return;
        }
        await Frames(10);
        if (!lobbyOpts.Dialog.Simple)
            Fail("lobby FrontEndOptions did not enter Simple Mode");
        if (lobbyOpts.Dialog.ExtrasOf(OwnOptionTab.Interface)?.Has("export_settings") != false)
            Fail("lobby: Interface slice should not also expose export_settings");
        var lobbyEntity = lobbyOpts.Host.Movie.Host.Entity;
        var lobbyOptBar = lobbyOpts.Host.Movie.Host.Get(lobbyEntity, "m_option");
        lobbyOpts.Host.Movie.Host.Set(lobbyOptBar, "selectedIndex", 6);   // Experimental
        lobbyOpts.Host.Movie.Host.Invoke(lobbyEntity, "onOption", (object)null);
        await Frames(15);
        if (!Rt.IsNullish(lobbyOpts.Host.Movie.Host.Invoke(lobbyEntity, "getTabChild", "m_exportSettings", -1)))
            Fail("lobby: Settings backup buttons should not appear on Experimental tab");
        lobbyOpts.Host.Movie.Host.Set(lobbyOptBar, "selectedIndex", 1);   // Graphics
        lobbyOpts.Host.Movie.Host.Invoke(lobbyEntity, "onOption", (object)null);
        await Frames(15);
        var lobbySb = lobbyOpts.Host.Movie.Host.Get(lobbyEntity, "m_scrollBar");
        if (!Rt.IsNullish(lobbySb))
            lobbyOpts.Host.Movie.Host.Set(lobbySb, "position", 10000.0);
        await Frames(10);
        var lobbyExpBtn = lobbyOpts.Host.Movie.Host.Invoke(lobbyEntity, "getTabChild", "m_exportSettings", -1);
        var lobbyImpBtn = lobbyOpts.Host.Movie.Host.Invoke(lobbyEntity, "getTabChild", "m_importSettings", -1);
        if (Rt.IsNullish(lobbyExpBtn) || Rt.IsNullish(lobbyImpBtn))
            Fail("lobby: Settings backup buttons missing on Graphics tab");
        Shot("d_options_backup_lobby.png");
        lobbyOpts.Close();
        lobbyOpts.QueueFree();
        await Frames(10);

        // 1b) In-game (field mode): Settings backup buttons live under Interface -> Client and NOT on Experimental.
        var frontOpts = new FrontEndOptions(assets, 0);
        AddChild(frontOpts);
        frontOpts.Open();
        if (!await Until(() => frontOpts.IsOpen && frontOpts.Host.Movie?.Host?.Entity != null, 300))
        {
            Done("FrontEndOptions did not open");
            return;
        }
        await Frames(10);
        var optEntity = frontOpts.Host.Movie.Host.Entity;
        var mCategory = frontOpts.Host.Movie.Host.Get(optEntity, "m_category");
        frontOpts.Host.Movie.Host.Set(mCategory, "selectedIndex", 1);   // Game -> Interface
        frontOpts.Host.Movie.Host.Invoke(optEntity, "onCategory", (object)null);
        await Frames(15);
        // Scroll to the bottom via the native m_scrollBar (clamped to max position by CLIK ScrollBar).
        var sb = frontOpts.Host.Movie.Host.Get(optEntity, "m_scrollBar");
        if (!Rt.IsNullish(sb))
            frontOpts.Host.Movie.Host.Set(sb, "position", 10000.0);
        await Frames(10);
        var expBtn = frontOpts.Host.Movie.Host.Invoke(optEntity, "getTabChild", "m_exportSettings", -1);
        var impBtn = frontOpts.Host.Movie.Host.Invoke(optEntity, "getTabChild", "m_importSettings", -1);
        if (Rt.IsNullish(expBtn) || Rt.IsNullish(impBtn))
            Fail("in-game: Settings backup buttons missing on Interface tab");
        Shot("d_options_backup.png");
        // Verify Experimental does not duplicate the backup buttons in-game.
        var optBar = frontOpts.Host.Movie.Host.Get(optEntity, "m_option");
        frontOpts.Host.Movie.Host.Set(optBar, "selectedIndex", 6);   // Experimental
        frontOpts.Host.Movie.Host.Invoke(optEntity, "onOption", (object)null);
        await Frames(10);
        if (!Rt.IsNullish(frontOpts.Host.Movie.Host.Invoke(optEntity, "getTabChild", "m_exportSettings", -1))
            || !Rt.IsNullish(frontOpts.Host.Movie.Host.Invoke(optEntity, "getTabChild", "m_importSettings", -1)))
            Fail("in-game: Settings backup buttons should not appear on Experimental tab");
        frontOpts.Close();
        frontOpts.QueueFree();
        await Frames(10);

        // 2) Load HUD with active character 1001/2002 and customize settings, keybinds, chat tab, and dialog position.
        var hud = GD.Load<PackedScene>(GameFlow.GameScene).Instantiate<HudScene>();
        GetTree().Root.AddChild(hud);
        if (!await Until(() => KeyTable.Game != null && HudScene.ChatLog.Windows.Count > 0, 1800))
        {
            Done("HUD did not finish loading");
            return;
        }
        await Frames(45);

        // Write custom settings.cfg
        var cfg = new ConfigFile();
        cfg.Load(Settings.UserConfig);
        cfg.SetValue("alerts", "alert_desktop", true);
        cfg.SetValue("render", "day_night", true);
        cfg.SetValue("ui", "original_reward_toasts", true);
        cfg.SetValue("ui", "system_cursor", true);
        cfg.SetValue("ui", "tooltip_delay", Ms2.Ui.TooltipDelay.Smooth);
        cfg.Save(Settings.UserConfig);
        Settings.ReloadFromDisk();
        // the reward toasts keep the option they were made with until an import resets it
        var toasts = (Ms2.Ui.Hud.RewardNotifyController)hud.GetType().GetMethod("EnsureRewardNotify",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(hud, null);
        if (!Settings.OriginalRewardToasts || !toasts.OriginalToasts)
            Fail($"original_reward_toasts not on before export (setting={Settings.OriginalRewardToasts}, toasts={toasts.OriginalToasts})");
        CheckUiOptions("after reload", true);

        // Write retail-compatible GameOption.xml
        GameOptions.Current.SoundOption.MainSoundStep = 3;
        GameOptions.Save();

        // Customize both keyboard (0x21 = F) and gamepad (0x9b, combo 0x96+0x9b) bindings.
        int kbKey = 0x21;
        int padKey = 0x9b;
        int padCombo = KeyTable.MakeCombineKey(0x96, 0x9b, 0xf0);
        long kbAction = KeyTable.FirstQuickSlotAction + 7;
        long padAction = KeyTable.FirstQuickSlotAction + 8;
        long comboAction = KeyTable.FirstQuickSlotAction + 9;
        var currentBinds = KeyTable.Game.ExportBindings();
        for (int i = 0; i < currentBinds.Count; i++)
        {
            if (currentBinds[i].Key == kbKey) currentBinds[i] = new KeyBindEntry(kbKey, 1, kbAction, 0, 1);
            else if (currentBinds[i].Key == padKey) currentBinds[i] = new KeyBindEntry(padKey, 1, padAction, 0, 2);
            else if (currentBinds[i].Key == padCombo) currentBinds[i] = new KeyBindEntry(padCombo, 1, comboAction, 0, 2);
        }
        KeyTable.Game.ApplyImportedBindings(currentBinds, sendToServer: false);

        // Customize chat tab name and save MessengerDialog.xml.
        var chatWin = HudScene.ChatLog.Windows[0];
        string originalTabName = chatWin.Tabs[0].Name;
        chatWin.RenameTab(originalTabName, "RaidBackup");
        chatWin.SaveTransform();

        // Open Inventory, move it to a distinct position (540, 130), and save InventoryDialog.xml.
        hud.OpenInventoryScripted();
        await Frames(20);
        var inv = MovieDialog.Live.OfType<InventoryController>().FirstOrDefault();
        if (inv == null)
        {
            Done("Inventory dialog did not open");
            return;
        }
        static (float X, float Y) PosOf(UiController c) =>
            ((float)Rt.ToNumber(c.Host.Get(c.Host.Entity, "x")), (float)Rt.ToNumber(c.Host.Get(c.Host.Entity, "y")));
        static void MoveTo(UiController c, float x, float y)
        {
            c.Host.Set(c.Host.Entity, "x", (double)x);
            c.Host.Set(c.Host.Entity, "y", (double)y);
        }

        MoveTo(inv, 540f, 130f);
        inv.SaveTransform();
        await Frames(15);

        var (beforeX, beforeY) = PosOf(inv);
        GD.Print($"settings-backup-check: before export inv=({beforeX:F1},{beforeY:F1}) tab='{chatWin.Tabs[0].Name}' desktop={Settings.AlertDesktop} mainSound={GameOptions.Current.SoundOption.MainSoundStep}");
        Shot("d_before_export.png");

        // 3) Export to a zip outside user:// (in shotDir parent or temp).
        string exportZip = Path.Combine(
            string.IsNullOrEmpty(shotDir) ? Path.GetTempPath() : shotDir,
            "d_exported_settings.zip");
        var exported = SettingsBackupHost.ExportNow(exportZip, AcctA, CharA);
        GD.Print($"settings-backup-check: exported files={exported.FileCount} keys={exported.KeybindCount} charFiles={exported.CharacterFileCount} to {exportZip}");
        if (exported.KeybindCount < 100) Fail($"expected >100 keybinds exported, got {exported.KeybindCount}");
        if (exported.CharacterFileCount < 2) Fail($"expected >=2 character files exported, got {exported.CharacterFileCount}");

        // 4) Wipe user://settings.cfg and user://Config/ completely, reset live state, and capture d_after_wipe.png.
        if (File.Exists(SettingsBackupHost.SettingsCfgPath)) File.Delete(SettingsBackupHost.SettingsCfgPath);
        if (Directory.Exists(SettingsBackupHost.ConfigRootPath)) Directory.Delete(SettingsBackupHost.ConfigRootPath, recursive: true);
        Settings.ReloadFromDisk();
        GameOptions.ReloadAfterImport();
        KeyTable.Game.ClearAllBindings();
        MoveTo(inv, 40f, 40f);
        hud.ReloadLayoutAfterImport();
        await Frames(25);

        string wipedTab = HudScene.ChatLog.Windows[0].Tabs[0].Name;
        var (wipedX, wipedY) = PosOf(inv);
        GD.Print($"settings-backup-check: after wipe inv=({wipedX:F1},{wipedY:F1}) tab='{wipedTab}' desktop={Settings.AlertDesktop} mainSound={GameOptions.Current.SoundOption.MainSoundStep}");
        if (wipedTab == "RaidBackup") Fail("chat tab stayed RaidBackup after wipe");
        if (Settings.AlertDesktop) Fail("AlertDesktop stayed true after wipe");
        if (Settings.OriginalRewardToasts || toasts.OriginalToasts)
            Fail($"original_reward_toasts stayed on after wipe (setting={Settings.OriginalRewardToasts}, toasts={toasts.OriginalToasts})");
        CheckUiOptions("after wipe", false);
        if (KeyTable.Game.TryGetBinding(kbKey, out var kbWiped) && kbWiped.Code != 0) Fail("kbKey was not wiped");
        Shot("d_after_wipe.png");

        // 5) Import back onto character 1001/2002 (verifies backup created first + full restoration).
        var imported = SettingsBackupHost.ImportNow(exportZip, AcctA, CharA);
        await Frames(25);

        string restoredTab = HudScene.ChatLog.Windows[0].Tabs[0].Name;
        var (afterX, afterY) = PosOf(inv);
        GD.Print($"settings-backup-check: after import inv=({afterX:F1},{afterY:F1}) tab='{restoredTab}' desktop={Settings.AlertDesktop} mainSound={GameOptions.Current.SoundOption.MainSoundStep} backup={imported.BackupPath}");

        if (string.IsNullOrEmpty(imported.BackupPath) || !File.Exists(imported.BackupPath))
            Fail("pre-import backup zip was not created");
        if (!Settings.AlertDesktop || !Settings.DayNight)
            Fail($"settings.cfg not restored (desktop={Settings.AlertDesktop}, dayNight={Settings.DayNight})");
        if (!Settings.OriginalRewardToasts || !toasts.OriginalToasts)
            Fail($"original_reward_toasts not restored (setting={Settings.OriginalRewardToasts}, toasts={toasts.OriginalToasts})");
        CheckUiOptions("after import", true);
        if (GameOptions.Current.SoundOption.MainSoundStep != 3)
            Fail($"GameOption.xml MainSoundStep not restored ({GameOptions.Current.SoundOption.MainSoundStep})");
        if (!KeyTable.Game.TryGetBinding(kbKey, out var kbRestored) || kbRestored.Code != kbAction)
            Fail($"keyboard keybind not restored (got {kbRestored.Code}, expected {kbAction})");
        if (!KeyTable.Game.TryGetBinding(padKey, out var padRestored) || padRestored.Code != padAction)
            Fail($"gamepad keybind not restored (got {padRestored.Code}, expected {padAction})");
        if (!KeyTable.Game.TryGetBinding(padCombo, out var comboRestored) || comboRestored.Code != comboAction)
            Fail($"gamepad combo keybind not restored (got {comboRestored.Code}, expected {comboAction})");
        if (restoredTab != "RaidBackup")
            Fail($"chat tab not restored (got '{restoredTab}', expected 'RaidBackup')");
        if (MathF.Abs(afterX - beforeX) > 2f || MathF.Abs(afterY - beforeY) > 2f)
            Fail($"Inventory position not restored: ({afterX:F1},{afterY:F1}) vs ({beforeX:F1},{beforeY:F1})");
        Shot("d_after_import.png");

        // 6) Import the same archive onto ANOTHER character (5555/9999) and verify remapping works.
        var crossChar = SettingsBackupHost.ImportNow(exportZip, AcctB, CharB);
        string otherCharDir = Path.Combine(SettingsBackupHost.ConfigRootPath, AcctB.ToString(), CharB.ToString());
        if (!File.Exists(Path.Combine(otherCharDir, "InventoryDialog.xml")))
            Fail("cross-character import did not write 5555/9999/InventoryDialog.xml");
        if (!Directory.EnumerateFiles(otherCharDir, "*.xml").Any(f =>
                Path.GetFileName(f).StartsWith("MessengerDialog", StringComparison.OrdinalIgnoreCase)))
            Fail("cross-character import did not write 5555/9999/MessengerDialog*.xml");
        GD.Print($"settings-backup-check: cross-char 5555/9999 files={crossChar.RestoredCharacterFiles.Count} backup2={crossChar.BackupPath}");

        if (File.Exists(exportZip)) File.Delete(exportZip);
        hud.QueueFree();
        await Frames(5);
        Done(null);
    }

    void Done(string fail)
    {
        if (fail != null) Fail(fail);
        GD.Print($"settings-backup-check: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }
}
