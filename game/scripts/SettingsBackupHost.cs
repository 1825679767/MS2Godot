using System.Globalization;
using Godot;
using Ms2.Formats.Options;
using Ms2.Ui;
using Ms2Godot.Flow;
using Ms2Godot.Ui;

namespace Ms2Godot;

/// <summary>
/// Connects <see cref="SettingsArchive"/> to the live game's <c>user://</c> paths, active <see cref="KeyTable"/>,
/// <see cref="GameOptions"/>, <see cref="Settings"/>, and open HUD layout.
/// </summary>
public static class SettingsBackupHost
{
    /// <summary>Raised after an import restores files so an open HUD reloads dialog positions, chat tabs, and key captions.</summary>
    public static event Action LayoutImported;

    public static string SettingsCfgPath => ProjectSettings.GlobalizePath(Settings.UserConfig);
    public static string GameOptionXmlPath => GameOptions.FilePath;
    public static string ConfigRootPath => System.IO.Path.GetDirectoryName(GameOptions.FilePath)
        ?? ProjectSettings.GlobalizePath("user://Config");
    public static string BackupDirectoryPath => System.IO.Path.Combine(ProjectSettings.GlobalizePath("user://"), "backups");

    static string ProfilesFolder => System.IO.Path.Combine(ProjectSettings.GlobalizePath("user://"), "profiles");

    /// <summary>The player's named sets of settings.</summary>
    public static SettingsProfiles Profiles => new(ProfilesFolder);

    /// <summary>Whether a profile saved now can hold the keys: they are the character's who is in the game.</summary>
    public static bool HasKeys => KeyTable.Game != null && ActiveCharacter() != null;

    /// <summary>Keeps the settings in force under a name. An install that never saved its game options runs on the shipped ones:
    /// they are written first, or the profile would not hold them.</summary>
    public static SettingsProfile SaveProfile(string name, bool keys)
    {
        if (GameOptions.Current != null && GameOptions.FromDefault) GameOptions.Save();
        return Profiles.Save(name, SettingsCfgPath, GameOptionXmlPath, ConfigRootPath, keys && HasKeys ? KeyTable.Game.ExportBindings() : null);
    }

    /// <summary>Puts a profile in force as an import does (<see cref="ImportNow"/>, with its copy of the settings before). Its keys
    /// go to the character who is in the game; without one they wait for the next field entry.</summary>
    public static SettingsImportResult LoadProfile(SettingsProfile profile)
    {
        var to = profile.Keys ? ActiveCharacter() : null;
        return ImportNow(profile.Path, to?.AccountId, to?.CharacterId, new ProfileParts(profile.Keys));
    }

    /// <summary>The currently active character's (accountId, characterId), or null on launcher/login/character select.</summary>
    public static (ulong AccountId, ulong CharacterId)? ActiveCharacter()
    {
        if (Session.Chosen?.User is { } u) return ((ulong)u.AccountId, (ulong)u.CharacterId);
        if (CharacterFolder.Shot is { } shot) return (shot.AccountId, shot.CharacterId);
        return null;
    }

    public static List<CharacterSlot> DiscoverCharacters() => SettingsArchive.DiscoverCharacters(ConfigRootPath);

    /// <summary>Exports settings, keybinds (keyboard + pad), GameOption.xml, and optional per-character layout files. The keys
    /// in force go with the character who is in the game; another one's export takes that character's stored keys.</summary>
    public static SettingsExportResult ExportNow(string destinationPath, ulong? accountId, ulong? characterId)
    {
        IReadOnlyList<KeyBindEntry> keybinds = SettingsArchive.KeysInForceAreOf(accountId, characterId, ActiveCharacter())
            ? KeyTable.Game?.ExportBindings() : null;
        var options = new SettingsExportOptions(
            SettingsCfgPath,
            GameOptionXmlPath,
            ConfigRootPath,
            accountId,
            characterId,
            keybinds);
        return SettingsArchive.Export(destinationPath, options);
    }

    /// <summary>The options host of the scene that is up (the field's HUD, login, character select); null when none is.</summary>
    public static Func<GameOptionHost> OptionHost;

    /// <summary>An import puts the options in force: the hud's <see cref="LayoutImported"/> part shows the damage meters itself.</summary>
    public static bool Applying { get; private set; }

    /// <summary>The scene's options host, else one of its own (its applies need no scene); null without game data.</summary>
    static GameOptionHost CurrentOptionHost()
    {
        if (OptionHost?.Invoke() is { } host) return host;
        if (Settings.DataDir is not { } data || Ms2.Formats.Pack.PackSet.ResolveFile(data, "Xml.m2d") == null) return null;
        return new GameOptionHost(null, Ms2.Formats.Pack.PackSet.Shared(data), static key => key);
    }

    /// <summary>
    /// Backs up the current settings set first, imports from <paramref name="sourcePath"/> (zip or folder),
    /// reloads <see cref="Settings"/>, <see cref="GameOptions"/>, and <see cref="KeyTable.Game"/>, puts the window, graphics
    /// and sound options in force, and notifies any open HUD. An open options dialog closes once the files are there: its pages
    /// are those of the replaced files. An import that fails throws and leaves the dialog and its unsaved changes as they are.
    /// Once the files are written it does not throw: a part that cannot be put in force waits for a restart. After a changed
    /// display (<see cref="SettingsImportResult.DisplayBefore"/>) the caller asks whether to keep it, else
    /// <see cref="RevertDisplay"/>.
    /// </summary>
    public static SettingsImportResult ImportNow(string sourcePath, ulong? targetAccountId, ulong? targetCharacterId,
        ProfileParts profile = null)
    {
        var active = ActiveCharacter();
        IReadOnlyList<KeyBindEntry> currentKeybinds = KeyTable.Game?.ExportBindings();
        var options = new SettingsImportOptions(
            SettingsCfgPath,
            GameOptionXmlPath,
            ConfigRootPath,
            BackupDirectoryPath,
            targetAccountId,
            targetCharacterId,
            currentKeybinds)
        { KeybindsOwner = active, Profile = profile };

        var optionHost = CurrentOptionHost();
        var optionsBefore = GameOptions.Current;
        bool mouseControlBefore = GameOptions.MouseControl.Value;
        var displayBefore = DisplayNow();
        int languageBefore = GameOptions.Language, voiceBefore = GameOptions.Voice;
        var own = new ExperimentalOptions();
        // path tracing: the run keeps the value it started with, the option shows the stored one
        var laterBefore = SettingsWaits.Snapshot(key => key == "path_tracing" ? Settings.PathTracing : own.Get(key));

        var result = SettingsArchive.Import(sourcePath, options);

        // The files are the imported ones from here on: a part that fails to apply does not keep the others from it.
        var waits = SettingsWait.None;
        void Apply(Action part)
        {
            try { part(); }
            catch (Exception ex)
            {
                waits |= SettingsWait.Restart;
                GD.PushError("settings-backup: an imported part is not in force before a restart: " + ex);
            }
        }

        // the options dialog saves its place as it closes: the imported one
        Apply(() => optionHost?.Movie?.ReloadAfterImport());
        Apply(() =>
        {
            // a display the player has not confirmed yet is not one to go back to
            if (optionHost?.Dialog?.CloseForReload() is { } unanswered)
                displayBefore = unanswered with { Monitor = unanswered.Monitor ?? displayBefore.Monitor };
        });

        // Reload global settings.cfg and GameOption.xml + character/account options from disk.
        Apply(() =>
        {
            if (result.RestoredGameOptionXml) GameOptions.PickImportedLanguage();
        });
        Apply(() =>
        {
            Settings.ReloadFromDisk();
        });
        Apply(() =>
        {
            GameOptions.ReloadAfterImport();
        });
        Apply(() => waits |= SettingsWaits.OfOptions(laterBefore, own.Get, key => own.Shown(key) && own.Lock(key) == null));
        Apply(() => waits |= SwitchLanguage(optionHost, languageBefore, voiceBefore));
        Apply(Net.CameraShakes.SyncOption);
        Apply(() =>
        {
            if (optionHost == null) return;
            Applying = true;
            try { ScreenMode.ReapplyOptions(optionHost, optionsBefore, mouseControlBefore); }
            finally { Applying = false; }
        });

        // The imported keyboard and gamepad keys: at once for the character who is in the game, else at the next field entry
        // of the character they were imported for.
        Apply(() =>
        {
            if (result.ImportedKeybinds.Count == 0) return;
            string xml = SettingsArchive.SerializeKeybindsXml(result.ImportedKeybinds);
            WriteKeybindsCopy(result.TargetAccountId, result.TargetCharacterId, SettingsArchive.KeybindsXmlEntry, xml);
            if (KeyTable.Game != null && SettingsArchive.KeysInForceAreOf(result.TargetAccountId, result.TargetCharacterId, active))
            {
                KeyTable.Game.ApplyImportedBindings(result.ImportedKeybinds, sendToServer: true);
            }
            else
            {
                WriteKeybindsCopy(result.TargetAccountId, result.TargetCharacterId, SettingsArchive.PendingKeybindsFileName, xml);
                waits |= SettingsWait.NextEntry;
            }
        });

        Apply(() => LayoutImported?.Invoke());
        var displayNow = DisplayNow();
        bool changed = optionHost != null ? GameOptionReapply.DisplayChanged(displayBefore, displayNow) : displayBefore.Monitor != displayNow.Monitor;
        return result with { Waits = waits, DisplayBefore = changed ? displayBefore : null };
    }

    static GraphicOptionPage.DisplayState DisplayNow()
    {
        var g = GameOptions.Current.GraphicOption;
        return new GraphicOptionPage.DisplayState(g.ScreenMode, g.ResolutionIndex, g.Width, g.Height, Settings.Monitor);
    }

    /// <summary>Puts the display back as it was before an import: the monitor, then the window, in force and stored.</summary>
    public static void RevertDisplay(GraphicOptionPage.DisplayState before)
    {
        if (before.Monitor is int monitor && monitor != Settings.Monitor)
        {
            var err = Settings.SaveMonitor(monitor);
            if (err != Error.Ok) GD.PushWarning($"settings-backup: the monitor is not saved ({err})");
            ScreenMode.SetMonitor(monitor);
        }
        if (CurrentOptionHost() is { } host) GameOptionReapply.RevertWindow(host, before);
    }

    /// <summary>Puts the reloaded language to use as the options dialog's Language tab does (<see cref="GameOptionHost.SwitchLanguage"/>):
    /// at once at login and character select, at the next scene change in the field. The voice waits for a restart.</summary>
    static SettingsWait SwitchLanguage(GameOptionHost host, int runningLanguage, int runningVoice)
    {
        if (!GameOptions.KeepRunningLanguage(runningLanguage, runningVoice, out int language, out int voice)) return SettingsWait.None;
        var wait = voice != runningVoice ? SettingsWait.Restart : SettingsWait.None;
        if (language == runningLanguage) return wait;
        var kind = host?.SwitchLanguage(language) ?? LanguageSwitch.Restart;
        return kind switch
        {
            LanguageSwitch.Now => wait,
            LanguageSwitch.NextScene => wait | SettingsWait.NextScene,
            _ => wait | SettingsWait.Restart,
        };
    }

    /// <summary>
    /// Applies, then deletes, any pending keybinds imported while outside a field (login / character select). The file goes
    /// last: when they cannot be applied it stays for the next entry.
    /// Returns the number of applied bindings, or 0 if none were pending.
    /// </summary>
    public static int ConsumePendingKeybinds(KeyTable keys)
    {
        if (keys == null) return 0;
        string path = FindPendingKeybindsPath();
        if (path == null) return 0;
        try
        {
            var entries = SettingsArchive.ParseKeybindsXml(System.IO.File.ReadAllText(path));
            int applied = entries.Count == 0 ? 0 : keys.ApplyImportedBindings(entries, sendToServer: true);
            try { System.IO.File.Delete(path); }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                GD.PushWarning("settings-backup: the applied keybinds file cannot be deleted: " + ex.Message);
            }
            return applied;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            GD.PushWarning("settings-backup: failed reading pending keybinds: " + ex.Message);
            return 0;
        }
    }

    static void WriteKeybindsCopy(ulong? acct, ulong? chr, string fileName, string xml)
    {
        try
        {
            string dir = acct.HasValue && chr.HasValue
                ? System.IO.Path.Combine(
                    ConfigRootPath,
                    acct.Value.ToString(CultureInfo.InvariantCulture),
                    chr.Value.ToString(CultureInfo.InvariantCulture))
                : ConfigRootPath;
            AtomicFile.Write(System.IO.Path.Combine(dir, fileName), xml);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            GD.PushWarning("settings-backup: " + ex.Message);
        }
    }

    static string FindPendingKeybindsPath()
    {
        if (ActiveCharacter() is { } active)
        {
            string charPath = System.IO.Path.Combine(
                ConfigRootPath,
                active.AccountId.ToString(CultureInfo.InvariantCulture),
                active.CharacterId.ToString(CultureInfo.InvariantCulture),
                SettingsArchive.PendingKeybindsFileName);
            if (System.IO.File.Exists(charPath)) return charPath;
        }
        string rootPath = System.IO.Path.Combine(ConfigRootPath, SettingsArchive.PendingKeybindsFileName);
        return System.IO.File.Exists(rootPath) ? rootPath : null;
    }
}
