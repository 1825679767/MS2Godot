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
/// Step 4 deletes the options folder, so the run needs a user folder of its own (XDG_DATA_HOME on Linux) and no
/// --options-file: the check stops before it touches anything when it sees neither.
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
    /// <summary>The options' window, antialiasing and sound volumes put in force, as the options dialog does.</summary>
    static void ApplyLive(GameOption.Graphic g)
    {
        ScreenMode.ApplyRequest(new WindowRequest(false, false, g.Width, g.Height));
        RendererSettings.ApplyMultisample(((SceneTree)Engine.GetMainLoop()).Root, GraphicOptionTable.GetMultisampleValue(g.MultisamplingIndex));
        FieldAudio.ApplyVolumes(SoundVolumes.From(GameOptions.Current.SoundOption, false, true));
    }

    /// <summary>What is in force now: the window, the root's antialiasing and the sound buses' volumes.</summary>
    static string Applied()
    {
        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        return $"{root.Size.X}x{root.Size.Y} {root.Msaa3D} {SoundBuses.Describe()}";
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

        // step 4 deletes the whole options folder: only ever the one of a user folder made for this run
        string ownRoot = Path.GetFullPath(ProjectSettings.GlobalizePath("user://Config"));
        if (Path.GetFullPath(SettingsBackupHost.ConfigRootPath) != ownRoot || (OS.GetName() == "Linux" && string.IsNullOrEmpty(OS.GetEnvironment("XDG_DATA_HOME"))))
        {
            Done($"needs its own user folder (XDG_DATA_HOME) and no --options-file: it deletes {SettingsBackupHost.ConfigRootPath}");
            return;
        }

        const ulong AcctA = 1001, CharA = 2002;
        const ulong AcctB = 5555, CharB = 9999;
        CharacterFolder.Shot = new CharacterFolder((long)AcctA, (long)CharA);

        // The window comes from the options here, as in the game: a scene that takes its window as it is (ScreenMode.AdoptWindow)
        // saves the one it started with, and this check exports a saved one.
        ScreenMode.ApplyRequest(new WindowRequest(false, false, 1280, 720));

        // The run's language; another one the data offers (none on data with one language) is what the archive holds.
        if (GameOptions.LanguagePickNeeded) GameOptions.ConfirmLanguage(GameOptions.PreselectedLanguage);
        int runLanguage = GameOptions.Language;
        int otherLanguage = GameOptions.OfferedLanguages.Where(l => l != runLanguage).DefaultIfEmpty(-1).First();
        bool runPathTracing = Settings.PathTracing;   // read once: the run keeps it

        Settings.OriginalInventory = true;      // steps 1a and 1b read the original window's own objects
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
        bool LobbyButton(string name) => !Rt.IsNullish(lobbyOpts.Host.Movie.Host.Invoke(lobbyEntity, "getTabChild", name, -1));
        // the page's clip loads after the movie opened
        if (!await Until(() => LobbyButton("m_exportSettings") && LobbyButton("m_importSettings"), 300))
            Fail("lobby: Settings backup buttons missing on Graphics tab");
        foreach (string name in new[] { "m_bugReportCopy", "m_openLogFolder", "m_openScreenshotFolder" })
            if (!LobbyButton(name)) Fail($"lobby: {name} missing on Graphics tab");
        // the picture shows them: they are at the bottom of the page
        lobbyOpts.Host.Movie.Host.Set(lobbyOpts.Host.Movie.Host.Get(lobbyEntity, "m_scrollBar"), "position", 10000.0);
        await Frames(10);
        Shot("d_options_backup_lobby.png");
        lobbyOpts.Close();
        lobbyOpts.QueueFree();
        await Frames(10);

        // 1b) In-game (field mode): the settings backup buttons are on one page (Backup & Support), and only there.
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
        bool HasButton(string name) => !Rt.IsNullish(frontOpts.Host.Movie.Host.Invoke(optEntity, "getTabChild", name, -1));
        int exportPages = 0, importPages = 0, pages = 0;
        for (int page = 1; page <= 64 && frontOpts.Host.Movie.ShowTab(page); page++)
        {
            pages++;
            await Frames(3);
            if (HasButton("m_importSettings")) importPages++;
            if (!HasButton("m_exportSettings")) continue;
            exportPages++;
            await Frames(10);
            Shot("d_options_backup.png");
        }
        if (exportPages != 1 || importPages != 1)
            Fail($"in-game: the settings backup buttons are on {exportPages} and {importPages} of {pages} pages, not on one");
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
        cfg.SetValue("render", "path_tracing", !runPathTracing);
        bool updateCheck = !Ms2.Formats.Options.ExperimentalOptionPage.DefaultOf("update_check");
        cfg.SetValue("updates", "update_check", updateCheck);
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
        var graphic = GameOptions.Current.GraphicOption;
        ScreenMode.Modes.Adopt(graphic, new WindowRequest(false, false, 1280, 720));
        graphic.MultisamplingIndex = 2;
        if (otherLanguage >= 0) GameOptions.Current.LanguageOption.LanguageIndex = otherLanguage;
        GameOptions.Save();
        ApplyLive(graphic);
        string appliedBefore = Applied();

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

        // The options dialog's place is in the archive too.
        GameOptionController OpenOptions()
        {
            typeof(HudScene).GetMethod("OpenGameOption", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(hud, new object[] { 0 });
            return MovieDialog.Live.OfType<GameOptionController>().FirstOrDefault(c => !c.IsClosed);
        }
        string optionsFile = Path.Combine(SettingsBackupHost.ConfigRootPath, AcctA.ToString(), CharA.ToString(), "GameOptionDialog.xml");
        if (OpenOptions() is { } placed)
        {
            await Frames(30);
            MoveTo(placed, 150f, 40f);
            placed.CloseAtOnce();
            await Frames(10);
        }
        // the rates place the dialog on every window size; x and y are only this size's
        static string PlaceIn(string file)
        {
            var t = File.Exists(file) ? System.Xml.Linq.XDocument.Load(file).Descendants("transform").FirstOrDefault() : null;
            return t == null ? null : $"{t.Attribute("rateX")?.Value} {t.Attribute("rateY")?.Value}";
        }
        string optionsPlace = PlaceIn(optionsFile);

        // A learning quest marked as seen: the mark is in the character's or the account's file.
        const System.Reflection.BindingFlags Inner = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        typeof(HudScene).GetMethod("LearningQuest", Inner)?.Invoke(hud, null);
        var learning = (LearningQuestController)typeof(HudScene).GetField("learningQuest", Inner).GetValue(hud);
        var seenMarks = learning == null ? null : (System.Collections.Generic.Dictionary<int, int>)typeof(LearningQuestController).GetField("seen", Inner).GetValue(learning);
        int learningId = learning?.Rows.Keys.FirstOrDefault() ?? 0;
        bool Seen() => seenMarks != null && seenMarks.TryGetValue(learningId, out int mark) && mark != 0;
        if (learningId == 0) Fail("no learning quest to mark");
        else
        {
            // the hud names them by the entered character (GameOptions.Folders), which this scene does not have
            learning.CharacterFile ??= Path.Combine(SettingsBackupHost.ConfigRootPath, AcctA.ToString(), CharA.ToString(), "learningQuestCharacter.xml");
            learning.AccountFile ??= Path.Combine(SettingsBackupHost.ConfigRootPath, AcctA.ToString(), "learningQuestAccount.xml");
            seenMarks[learningId] = 1;
            typeof(LearningQuestController).GetMethod("SaveSeen", Inner).Invoke(learning, null);
        }
        if (optionsPlace == null) Fail("the options dialog's place was not saved");

        var (beforeX, beforeY) = PosOf(inv);
        GD.Print($"settings-backup-check: before export inv=({beforeX:F1},{beforeY:F1}) tab='{chatWin.Tabs[0].Name}' desktop={Settings.AlertDesktop} mainSound={GameOptions.Current.SoundOption.MainSoundStep}");
        Shot("d_before_export.png");

        // 3) Export to a zip outside user:// (in shotDir parent or temp).
        string exportZip = Path.Combine(
            string.IsNullOrEmpty(shotDir) ? Path.GetTempPath() : shotDir,
            $"d_exported_settings-{System.Environment.ProcessId}.zip");   // two runs at once share the temp folder, and each deletes its own
        var exported = SettingsBackupHost.ExportNow(exportZip, AcctA, CharA);
        GD.Print($"settings-backup-check: exported files={exported.FileCount} keys={exported.KeybindCount} charFiles={exported.CharacterFileCount} to {exportZip}");
        if (exported.KeybindCount < 100) Fail($"expected >100 keybinds exported, got {exported.KeybindCount}");
        if (exported.CharacterFileCount < 2) Fail($"expected >=2 character files exported, got {exported.CharacterFileCount}");

        // 4) Wipe user://settings.cfg and user://Config/ completely, reset live state, and capture d_after_wipe.png.
        if (File.Exists(SettingsBackupHost.SettingsCfgPath)) File.Delete(SettingsBackupHost.SettingsCfgPath);
        if (Directory.Exists(SettingsBackupHost.ConfigRootPath)) Directory.Delete(SettingsBackupHost.ConfigRootPath, recursive: true);
        Settings.ReloadFromDisk();
        GameOptions.ReloadAfterImport();
        if (GameOptions.LanguagePickNeeded || GameOptions.Language != runLanguage) GameOptions.ConfirmLanguage(runLanguage);
        if (Settings.PathTracingNextStart != runPathTracing) Fail("path tracing for the next start stayed on after wipe");
        KeyTable.Game.ClearAllBindings();
        MoveTo(inv, 40f, 40f);
        // The guide looks for a new learning quest on a completed quest, a level and a server change only (@0x140ea3910), not after
        // an import: with a local player and a seen mark, where a MarkDirty would take, the reload leaves it unmarked.
        if (learning != null)
        {
            var (hasPlayer, inField) = (learning.HasLocalPlayer, learning.InFieldScene);
            var dirtyField = typeof(LearningQuestController).GetField("dirty", Inner);
            learning.HasLocalPlayer = () => true;
            learning.InFieldScene = () => true;
            learning.LoadSeen();
            seenMarks[learningId] = 1;
            learning.MarkDirty();
            if (!(bool)dirtyField.GetValue(learning)) Fail("the learning quest mark does not take in this check");
            dirtyField.SetValue(learning, false);
            hud.ReloadLayoutAfterImport();
            GD.Print($"settings-backup-check: learning quest marked by the import: {dirtyField.GetValue(learning)}, {seenMarks.Count} seen marks");
            if ((bool)dirtyField.GetValue(learning)) Fail("the import made the guide look for a new learning quest");
            dirtyField.SetValue(learning, false);
            (learning.HasLocalPlayer, learning.InFieldScene) = (hasPlayer, inField);
        }
        else hud.ReloadLayoutAfterImport();
        await Frames(25);

        string wipedTab = HudScene.ChatLog.Windows[0].Tabs[0].Name;
        var (wipedX, wipedY) = PosOf(inv);
        GD.Print($"settings-backup-check: after wipe inv=({wipedX:F1},{wipedY:F1}) tab='{wipedTab}' desktop={Settings.AlertDesktop} mainSound={GameOptions.Current.SoundOption.MainSoundStep}");
        if (wipedTab == "RaidBackup") Fail("chat tab stayed RaidBackup after wipe");
        learning?.LoadSeen();       // what the run holds when the import comes: the quest is new
        if (Seen()) Fail("the learning quest stayed seen after wipe");
        if (Settings.AlertDesktop) Fail("AlertDesktop stayed true after wipe");
        if (Settings.OriginalRewardToasts || toasts.OriginalToasts)
            Fail($"original_reward_toasts stayed on after wipe (setting={Settings.OriginalRewardToasts}, toasts={toasts.OriginalToasts})");
        CheckUiOptions("after wipe", false);
        if (KeyTable.Game.TryGetBinding(kbKey, out var kbWiped) && kbWiped.Code != 0) Fail("kbKey was not wiped");
        Shot("d_after_wipe.png");

        // The run is on other window, antialiasing and sound options, with the options dialog open, when the import comes.
        var other = GameOptions.Current;
        ScreenMode.Modes.Adopt(other.GraphicOption, new WindowRequest(false, false, 1024, 768));
        other.GraphicOption.MultisamplingIndex = 0;
        other.SoundOption.MainSoundStep = 9;
        ApplyLive(other.GraphicOption);
        await Frames(10);
        string appliedOther = Applied();
        if (appliedOther == appliedBefore) Fail("the other options did not change what is applied: " + appliedOther);
        var options = OpenOptions();
        if (options == null) Fail("the options dialog did not open");
        await Frames(30);
        if (options != null) MoveTo(options, 60f, 90f);

        // An archive that cannot be imported changes nothing: the options dialog stays, with what the player picked in it.
        string brokenZip = exportZip + ".broken.zip";
        File.WriteAllText(brokenZip, "not an archive");
        bool refused = false;
        try { SettingsBackupHost.ImportNow(brokenZip, AcctA, CharA); }
        catch (InvalidDataException) { refused = true; }
        File.Delete(brokenZip);
        await Frames(10);
        if (!refused) Fail("the broken archive was not refused");
        if (options is not { IsClosed: false }) Fail("the refused import closed the options dialog");
        if (Applied() != appliedOther) Fail("the refused import changed what is applied");

        // 5) Import back onto character 1001/2002 (verifies backup created first + full restoration).
        var imported = SettingsBackupHost.ImportNow(exportZip, AcctA, CharA);
        await Frames(25);

        string restoredTab = HudScene.ChatLog.Windows[0].Tabs[0].Name;
        var (afterX, afterY) = PosOf(inv);
        GD.Print($"settings-backup-check: after import inv=({afterX:F1},{afterY:F1}) tab='{restoredTab}' desktop={Settings.AlertDesktop} mainSound={GameOptions.Current.SoundOption.MainSoundStep} backup={imported.BackupPath}");

        string appliedAfter = Applied();
        GD.Print($"settings-backup-check: applied before export [{appliedBefore}], before import [{appliedOther}], after import [{appliedAfter}]");
        if (appliedAfter != appliedBefore) Fail("the imported window, antialiasing and sound options are not in force");
        if (options is { IsClosed: false }) Fail("the options dialog stayed open over the import");
        string optionsAfter = PlaceIn(optionsFile);
        if (optionsAfter != optionsPlace) Fail($"the options dialog saved its old place over the imported one: {optionsAfter} instead of {optionsPlace}");
        GD.Print($"settings-backup-check: learning quest {learningId} seen after import: {Seen()}");
        if (!Seen()) Fail("the imported learning quest mark is not read");
        if (string.IsNullOrEmpty(imported.BackupPath) || !File.Exists(imported.BackupPath))
            Fail("pre-import backup zip was not created");
        if (!Settings.AlertDesktop || !Settings.DayNight)
            Fail($"settings.cfg not restored (desktop={Settings.AlertDesktop}, dayNight={Settings.DayNight})");
        if (!Settings.OriginalRewardToasts || !toasts.OriginalToasts)
            Fail($"original_reward_toasts not restored (setting={Settings.OriginalRewardToasts}, toasts={toasts.OriginalToasts})");
        CheckUiOptions("after import", true);
        // what cannot be in force yet is kept for later and named to the player
        GD.Print($"settings-backup-check: waits={imported.Waits} language={GameOptions.Language} waiting={GameOptions.PendingLanguage} saved={GameOptions.Current.LanguageOption.LanguageIndex} run={runLanguage} other={otherLanguage} pathTracing={Settings.PathTracing} next={Settings.PathTracingNextStart}");
        if (Settings.UpdateCheck != updateCheck || !imported.Waits.HasFlag(SettingsWait.Restart)) Fail("the update check option is not restored with a restart notice");
        if (!imported.Waits.HasFlag(SettingsWait.NextMap)) Fail("day and night came back without the next map notice");
        if (Settings.PathTracing != runPathTracing || Settings.PathTracingNextStart == runPathTracing)
            Fail("path tracing is not kept for the next start");
        if (GameOptions.Language != runLanguage) Fail("the language changed under the strings in use");
        if (imported.Waits.HasFlag(SettingsWait.NextScene) != (otherLanguage >= 0)) Fail("the language notice does not follow the imported language");
        if (otherLanguage >= 0 && (GameOptions.PendingLanguage != otherLanguage || GameOptions.Current.LanguageOption.LanguageIndex != otherLanguage))
            Fail("the imported language does not wait for the next scene");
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
        // A part that fails to apply is named as waiting for a restart: the files are the imported ones by then.
        // The played character has another action on kbKey than the archive: its keys are not the other character's.
        long ownAction = KeyTable.FirstQuickSlotAction + 3;
        var archiveBinds = KeyTable.Game.ExportBindings();
        KeyTable.Game.ApplyImportedBindings(archiveBinds.Select(b => b.Key == kbKey ? new KeyBindEntry(kbKey, 1, ownAction, 0, 1) : b).ToList(), sendToServer: false);
        static void Broken() => throw new InvalidOperationException("a layout that fails (this check's own)");
        SettingsBackupHost.LayoutImported += Broken;
        SettingsImportResult crossChar = null;
        try { crossChar = SettingsBackupHost.ImportNow(exportZip, AcctB, CharB); }
        catch (InvalidOperationException ex) { Fail("an import whose files are written is reported as failed: " + ex.Message); }
        SettingsBackupHost.LayoutImported -= Broken;
        if (crossChar?.Waits.HasFlag(SettingsWait.Restart) != true) Fail("the part that failed to apply does not ask for a restart");
        string otherCharDir = Path.Combine(SettingsBackupHost.ConfigRootPath, AcctB.ToString(), CharB.ToString());
        if (!File.Exists(Path.Combine(otherCharDir, "InventoryDialog.xml")))
            Fail("cross-character import did not write 5555/9999/InventoryDialog.xml");
        if (!Directory.EnumerateFiles(otherCharDir, "*.xml").Any(f =>
                Path.GetFileName(f).StartsWith("MessengerDialog", StringComparison.OrdinalIgnoreCase)))
            Fail("cross-character import did not write 5555/9999/MessengerDialog*.xml");
        if (!KeyTable.Game.TryGetBinding(kbKey, out var ownKept) || ownKept.Code != ownAction)
            Fail($"an import for another character changed the keys of the played one (got {ownKept.Code}, expected {ownAction})");
        string waitingKeys = Path.Combine(otherCharDir, SettingsArchive.PendingKeybindsFileName);
        if (!File.Exists(waitingKeys) || !SettingsArchive.ParseKeybindsXml(File.ReadAllText(waitingKeys)).Any(b => b.Key == kbKey && b.Code == kbAction))
            Fail("the other character's imported keys do not wait for its next entry");
        if (crossChar?.Waits.HasFlag(SettingsWait.NextEntry) != true) Fail("the player is not told that the other character's keys wait");
        if (File.Exists(Path.Combine(SettingsBackupHost.ConfigRootPath, AcctA.ToString(), CharA.ToString(), SettingsArchive.PendingKeybindsFileName)))
            Fail("the import for the played character left keys waiting");
        string otherZip = exportZip + ".other.zip";
        SettingsBackupHost.ExportNow(otherZip, AcctB, CharB);
        using (var zip = System.IO.Compression.ZipFile.OpenRead(otherZip))
        using (var reader = new StreamReader(zip.GetEntry(SettingsArchive.KeybindsXmlEntry).Open()))
            if (SettingsArchive.ParseKeybindsXml(reader.ReadToEnd()).Any(b => b.Key == kbKey && b.Code == ownAction))
                Fail("the export of another character holds the keys of the played one");
        File.Delete(otherZip);
        KeyTable.Game.ApplyImportedBindings(archiveBinds, sendToServer: false);
        GD.Print($"settings-backup-check: cross-char 5555/9999 files={crossChar?.RestoredCharacterFiles.Count} backup2={crossChar?.BackupPath}");

        // 7) The import dialog asks to keep an imported display; without an answer the one before comes back.
        await CheckDisplayQuestion(exportZip);

        if (File.Exists(exportZip)) File.Delete(exportZip);
        hud.QueueFree();
        await Frames(5);
        if (otherLanguage >= 0 && (!GameOptions.ApplyPendingLanguage() || GameOptions.Language != otherLanguage))
            Fail("the imported language is not used from the next scene on");
        Done(null);
    }

    async System.Threading.Tasks.Task CheckDisplayQuestion(string archive)
    {
        const System.Reflection.BindingFlags Own = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        static string Shown()
        {
            var g = GameOptions.Current.GraphicOption;
            var size = ((SceneTree)Engine.GetMainLoop()).Root.Size;
            var stored = System.Xml.Linq.XDocument.Load(GameOptions.FilePath).Descendants("graphic").FirstOrDefault()?.ToString() ?? "";
            return $"{size.X}x{size.Y} option {g.ScreenMode} {g.Width}x{g.Height} file {stored.GetHashCode()}";
        }
        SettingsBackupDialog Import()
        {
            var dialog = SettingsBackupDialog.OpenImport();
            typeof(SettingsBackupDialog).GetField("pendingImportPath", Own).SetValue(dialog, archive);
            typeof(SettingsBackupDialog).GetMethod("RunConfirmedImport", Own).Invoke(dialog, null);
            return dialog;
        }

        var g = GameOptions.Current.GraphicOption;
        ScreenMode.Modes.Adopt(g, new WindowRequest(false, false, 1024, 768));
        GameOptions.Save();
        ApplyLive(g);
        await Frames(10);
        string small = Shown();
        foreach (string answer in new[] { "Esc", "nothing", "quit", "Keep" })
        {
            var dialog = Import();
            await Frames(10);
            string imported = Shown();
            if (imported == small) Fail($"display question ({answer}): the imported window is not in force: {imported}");
            if (!dialog.AskingDisplay) { Fail($"display question ({answer}): the changed display is not asked about"); continue; }
            Shot("d_display_question.png");
            ulong asked = Time.GetTicksMsec();
            if (answer == "Esc") dialog._Input(new InputEventKey { Pressed = true, Keycode = Key.Escape });
            else if (answer == "quit") dialog.Notification((int)Node.NotificationWMCloseRequest);
            else if (answer == "Keep") dialog.KeepDisplay();
            else
            {
                while (dialog.AskingDisplay && Time.GetTicksMsec() - asked < 25000) await Frames(1);
                ulong waited = Time.GetTicksMsec() - asked;
                if (waited < (GraphicOptionPage.KeepDisplaySeconds - 2) * 1000UL) Fail($"display question: gone after {waited} ms, before its countdown");
            }
            await Frames(10);
            if (dialog.AskingDisplay) Fail($"display question ({answer}): still up");
            string after = Shown(), expected = answer == "Keep" ? imported : small;
            GD.Print($"settings-backup-check: display question {answer}: before [{small}], imported [{imported}], after [{after}]");
            if (after != expected) Fail($"display question ({answer}): [{after}] instead of [{expected}]");
            dialog.QueueFree();
            await Frames(5);
        }

        // the same display again: nothing to ask
        var same = Import();
        await Frames(10);
        if (same.AskingDisplay) Fail("display question: asked about a display that stayed as it was");
        same.QueueFree();
        await Frames(5);
    }

    void Done(string fail)
    {
        if (fail != null) Fail(fail);
        GD.Print($"settings-backup-check: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }
}
