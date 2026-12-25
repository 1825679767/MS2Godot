using System.Globalization;
using Godot;
using Ms2.Formats.Options;

namespace Ms2Godot.Ui;

/// <summary>
/// Native-file-dialog export and import assistant opened from the options' Settings backup buttons (Interface > Client in game, Graphics in the lobby).
/// Supports both single <c>.zip</c> archives and folders, per-character selection (including importing onto another
/// character), and explicit confirmation with automatic pre-import backup of the current settings set.
/// </summary>
public sealed partial class SettingsBackupDialog : CanvasLayer
{
    public enum Mode { Export, Import }

    const string NodeName = "SettingsBackupDialogLayer";

    readonly Mode mode;
    readonly List<(ulong AccountId, ulong CharacterId)?> charChoices = new();
    OptionButton formatOption;
    OptionButton characterOption;
    LineEdit customCharacterEdit;
    Label statusLabel;
    Button actionButton;
    FileDialog fileDialog;
    ConfirmationDialog confirmDialog;
    string pendingImportPath;
    HBoxContainer mainRow, keepRow;
    Label keepLabel;
    Button keepButton;
    GraphicOptionPage.DisplayState? revertTo;   // the display before the import while the question is up
    double keepLeft;
    int keepShown;

    public SettingsBackupDialog(Mode mode)
    {
        this.mode = mode;
        Name = NodeName;
        Layer = 30;
    }

    public static SettingsBackupDialog OpenExport() => Open(Mode.Export);
    public static SettingsBackupDialog OpenImport() => Open(Mode.Import);

    static SettingsBackupDialog Open(Mode mode)
    {
        if (Engine.GetMainLoop() is not SceneTree tree || tree.Root == null) return null;
        if (tree.Root.GetNodeOrNull<SettingsBackupDialog>(NodeName) is { } existing)
            existing.Leave();
        var dlg = new SettingsBackupDialog(mode);
        tree.Root.AddChild(dlg);
        return dlg;
    }

    public override void _Ready()
    {
        var backdrop = new ColorRect
        {
            Color = new Color(0f, 0f, 0f, 0.55f),
            MouseFilter = Control.MouseFilterEnum.Stop,
        };
        backdrop.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(backdrop);

        var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(center);

        var panel = new PanelContainer { CustomMinimumSize = new Vector2(520, 0) };
        var style = new StyleBoxFlat
        {
            BgColor = new Color(0.11f, 0.13f, 0.17f, 0.97f),
            BorderColor = new Color(0.32f, 0.45f, 0.64f, 0.9f),
            ContentMarginLeft = 18,
            ContentMarginRight = 18,
            ContentMarginTop = 16,
            ContentMarginBottom = 16,
        };
        style.SetBorderWidthAll(1);
        style.SetCornerRadiusAll(6);
        panel.AddThemeStyleboxOverride("panel", style);
        center.AddChild(panel);

        var root = new VBoxContainer();
        root.AddThemeConstantOverride("separation", 10);
        panel.AddChild(root);

        var title = new Label
        {
            Text = mode == Mode.Export ? GameOptions.UiText("Export Settings") : GameOptions.UiText("Import Settings"),
        };
        title.AddThemeFontSizeOverride("font_size", 18);
        root.AddChild(title);

        var desc = new Label
        {
            Text = mode == Mode.Export
                ? GameOptions.UiText("Includes keybinds (keyboard and pad), UI layout (dialog positions, chat tabs), GameOption.xml and settings.cfg.")
                : GameOptions.UiText("Restores settings, keybinds, and per-character UI layout. Current settings are backed up automatically first."),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        desc.AddThemeColorOverride("font_color", new Color(0.82f, 0.86f, 0.92f));
        root.AddChild(desc);

        // Format selector: Zip or Folder
        var fmtRow = new HBoxContainer();
        fmtRow.AddThemeConstantOverride("separation", 10);
        fmtRow.AddChild(new Label { Text = "Format:", CustomMinimumSize = new Vector2(140, 0) });
        formatOption = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        formatOption.AddItem(GameOptions.UiText("Single .zip archive (recommended)"), 0);
        formatOption.AddItem(GameOptions.UiText("Folder"), 1);
        fmtRow.AddChild(formatOption);
        root.AddChild(fmtRow);

        // Character selector
        var charRow = new HBoxContainer();
        charRow.AddThemeConstantOverride("separation", 10);
        charRow.AddChild(new Label
        {
            Text = mode == Mode.Export ? GameOptions.UiText("Character files:") : GameOptions.UiText("Restore character to:"),
            CustomMinimumSize = new Vector2(140, 0),
        });
        characterOption = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        PopulateCharacters();
        characterOption.ItemSelected += OnCharacterSelectionChanged;
        charRow.AddChild(characterOption);
        root.AddChild(charRow);

        if (mode == Mode.Import)
        {
            customCharacterEdit = new LineEdit
            {
                PlaceholderText = GameOptions.UiText("Target accountId/characterId (e.g. 1001/2002)"),
                Visible = false,
            };
            root.AddChild(customCharacterEdit);
        }

        statusLabel = new Label
        {
            Text = "",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        statusLabel.AddThemeColorOverride("font_color", new Color(0.75f, 0.90f, 1.0f));
        root.AddChild(statusLabel);

        var buttons = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        buttons.AddThemeConstantOverride("separation", 8);
        actionButton = new Button
        {
            Text = mode == Mode.Export ? GameOptions.UiText("Choose destination...") : GameOptions.UiText("Choose archive..."),
        };
        actionButton.Pressed += OpenNativePicker;
        buttons.AddChild(actionButton);

        var closeBtn = new Button { Text = GameOptions.UiText("Close") };
        closeBtn.Pressed += Leave;
        buttons.AddChild(closeBtn);
        root.AddChild(buttons);
        mainRow = buttons;

        // the display question after an import, in place of the buttons
        keepRow = new HBoxContainer { Visible = false };
        keepRow.AddThemeConstantOverride("separation", 8);
        keepLabel = new Label { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        keepRow.AddChild(keepLabel);
        keepButton = new Button { Text = GameOptions.UiText("Keep") };
        keepButton.Pressed += KeepDisplay;
        keepRow.AddChild(keepButton);
        var revertButton = new Button { Text = GameOptions.UiText("Revert") };
        revertButton.Pressed += RevertDisplay;
        keepRow.AddChild(revertButton);
        root.AddChild(keepRow);
        SetProcess(false);

        fileDialog = new FileDialog
        {
            Access = FileDialog.AccessEnum.Filesystem,
            UseNativeDialog = true,
        };
        fileDialog.FileSelected += OnPathChosen;
        fileDialog.DirSelected += OnPathChosen;
        AddChild(fileDialog);

        confirmDialog = new ConfirmationDialog
        {
            Title = GameOptions.UiText("Confirm Settings Import"),
            OkButtonText = GameOptions.UiText("Backup & Import"),
            CancelButtonText = GameOptions.UiText("Cancel"),
        };
        confirmDialog.Confirmed += RunConfirmedImport;
        AddChild(confirmDialog);
    }

    void PopulateCharacters()
    {
        charChoices.Clear();
        characterOption.Clear();
        var active = SettingsBackupHost.ActiveCharacter();
        var discovered = SettingsBackupHost.DiscoverCharacters();

        if (active is { } a)
        {
            charChoices.Add(a);
            characterOption.AddItem(GameOptions.ChineseUi ? $"当前角色（{a.AccountId}/{a.CharacterId}）" : $"Current character ({a.AccountId}/{a.CharacterId})");
        }

        foreach (var slot in discovered)
        {
            if (active is { } act && act.AccountId == slot.AccountId && act.CharacterId == slot.CharacterId) continue;
            charChoices.Add((slot.AccountId, slot.CharacterId));
            characterOption.AddItem(GameOptions.ChineseUi ? $"角色 {slot.AccountId}/{slot.CharacterId}（{slot.FileCount} 个文件）" : $"Character {slot.AccountId}/{slot.CharacterId} ({slot.FileCount} files)");
        }

        if (mode == Mode.Import)
        {
            charChoices.Add(null);
            characterOption.AddItem(GameOptions.UiText("Keep archive's original character"));
            charChoices.Add(null);
            characterOption.AddItem(GameOptions.UiText("Other character (enter accountId/characterId)..."));
        }
        else
        {
            charChoices.Add(null);
            characterOption.AddItem(GameOptions.UiText("None (global settings and keybinds only)"));
        }

        characterOption.Selected = 0;
    }

    void OnCharacterSelectionChanged(long index)
    {
        if (customCharacterEdit != null)
            customCharacterEdit.Visible = mode == Mode.Import && index == characterOption.ItemCount - 1;
    }

    bool TryGetSelectedCharacter(out ulong? accountId, out ulong? characterId, out string error)
    {
        accountId = null;
        characterId = null;
        error = null;
        int idx = characterOption.Selected;
        if (idx < 0 || idx >= charChoices.Count) return true;

        if (mode == Mode.Import && idx == characterOption.ItemCount - 1)
        {
            string raw = customCharacterEdit?.Text?.Trim() ?? "";
            var parts = raw.Split('/', StringSplitOptions.TrimEntries);
            if (parts.Length != 2
                || !ulong.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out ulong a)
                || !ulong.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out ulong c))
            {
                error = GameOptions.UiText("Enter target character as accountId/characterId (numbers only).");
                return false;
            }
            accountId = a;
            characterId = c;
            return true;
        }

        if (charChoices[idx] is { } picked)
        {
            accountId = picked.AccountId;
            characterId = picked.CharacterId;
        }
        return true;
    }

    void OpenNativePicker()
    {
        if (!TryGetSelectedCharacter(out _, out _, out string err))
        {
            SetStatus(err, isError: true);
            return;
        }

        bool isZip = formatOption.Selected == 0;
        fileDialog.ClearFilters();
        if (mode == Mode.Export)
        {
            if (isZip)
            {
                fileDialog.Title = GameOptions.UiText("Export Settings Archive");
                fileDialog.FileMode = FileDialog.FileModeEnum.SaveFile;
                fileDialog.AddFilter(GameOptions.ChineseUi ? "*.zip ; MS2Godot 设置压缩包" : "*.zip ; MS2Godot Settings Archive");
                fileDialog.CurrentFile = "ms2godot-settings.zip";
            }
            else
            {
                fileDialog.Title = GameOptions.UiText("Export Settings to Folder");
                fileDialog.FileMode = FileDialog.FileModeEnum.OpenDir;
            }
        }
        else
        {
            if (isZip)
            {
                fileDialog.Title = GameOptions.UiText("Choose Settings Archive (.zip)");
                fileDialog.FileMode = FileDialog.FileModeEnum.OpenFile;
                fileDialog.AddFilter(GameOptions.ChineseUi ? "*.zip ; MS2Godot 设置压缩包" : "*.zip ; MS2Godot Settings Archive");
            }
            else
            {
                fileDialog.Title = GameOptions.UiText("Choose Settings Backup Folder");
                fileDialog.FileMode = FileDialog.FileModeEnum.OpenDir;
            }
        }
        fileDialog.PopupCentered(new Vector2I(720, 480));
    }

    void OnPathChosen(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        if (!TryGetSelectedCharacter(out var acct, out var chr, out string err))
        {
            SetStatus(err, isError: true);
            return;
        }

        if (mode == Mode.Export)
        {
            try
            {
                string dest = formatOption.Selected == 0 && !path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                    ? path + ".zip" : path;
                var res = SettingsBackupHost.ExportNow(dest, acct, chr);
                SetStatus(GameOptions.ChineseUi
                    ? $"已导出 {res.FileCount} 项，其中包括 {res.KeybindCount} 个按键设置和 {res.CharacterFileCount} 个角色文件。\n{res.DestinationPath}"
                        + (res.Skipped.Count > 0 ? $"\n已跳过损坏的文件：{string.Join("、", res.Skipped)}" : "")
                    : $"Exported {res.FileCount} items ({res.KeybindCount} keybinds, {res.CharacterFileCount} character files) to:\n{res.DestinationPath}"
                    + (res.Skipped.Count > 0 ? $"\nLeft out, damaged: {string.Join(", ", res.Skipped)}" : ""), res.Skipped.Count > 0);
            }
            catch (Exception ex)
            {
                SetStatus((GameOptions.ChineseUi ? "导出失败：" : "Export failed: ") + ex.Message, isError: true);
            }
            return;
        }

        // Import mode: inspect first and ask explicit confirmation before touching user://.
        var summary = SettingsArchive.Inspect(path);
        if (!summary.Valid)
        {
            SetStatus(summary.ErrorKey is { } key ? new UiAssets(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir)).Str(key)
                : (GameOptions.ChineseUi ? "无法导入：" : "Cannot import: ") + summary.Error, isError: true);
            return;
        }

        pendingImportPath = path;
        ulong? targetAcct = acct ?? summary.SourceAccountId;
        ulong? targetChr = chr ?? summary.SourceCharacterId;
        string targetText = targetAcct.HasValue && targetChr.HasValue
            ? $"{targetAcct.Value}/{targetChr.Value}"
            : GameOptions.UiText("none (global only)");
        string sourceText = summary.SourceAccountId.HasValue && summary.SourceCharacterId.HasValue
            ? $"{summary.SourceAccountId.Value}/{summary.SourceCharacterId.Value}"
            : GameOptions.UiText("global only");

        confirmDialog.DialogText = GameOptions.ChineseUi
            ? $"从以下位置导入设置？\n{path}\n\n"
                + $"• settings.cfg：{(summary.HasSettingsCfg ? "有" : "无")}\n"
                + $"• GameOption.xml：{(summary.HasGameOptionXml ? "有" : "无")}\n"
                + $"• 键盘和手柄按键设置：{summary.KeybindCount} 项\n"
                + $"• 角色界面及聊天文件：{summary.CharacterFiles.Count} 个（{sourceText} → {targetText}）\n\n"
                + "恢复前会将当前设置备份到 user://backups/。"
            : $"Import settings from:\n{path}\n\n"
            + $"• settings.cfg: {(summary.HasSettingsCfg ? "yes" : "no")}\n"
            + $"• GameOption.xml: {(summary.HasGameOptionXml ? "yes" : "no")}\n"
            + $"• Keybinds (keyboard + pad): {summary.KeybindCount}\n"
            + $"• Character UI / chat files: {summary.CharacterFiles.Count} (source: {sourceText} -> target: {targetText})\n\n"
            + "Your current settings will be backed up to user://backups/ before restoring.";
        confirmDialog.PopupCentered();
    }

    void RunConfirmedImport()
    {
        if (string.IsNullOrWhiteSpace(pendingImportPath)) return;
        if (!TryGetSelectedCharacter(out var acct, out var chr, out string err))
        {
            SetStatus(err, isError: true);
            return;
        }
        try
        {
            var res = SettingsBackupHost.ImportNow(pendingImportPath, acct, chr);
            string waits = Ms2.Formats.Options.SettingsWaits.Text(res.Waits);
            SetStatus(
                (GameOptions.ChineseUi
                    ? $"设置已导入，共 {res.ImportedKeybinds.Count} 个按键设置、{res.RestoredCharacterFiles.Count} 个角色文件。\n备份位置：\n{res.BackupPath}"
                    : $"Imported settings ({res.ImportedKeybinds.Count} keybinds, {res.RestoredCharacterFiles.Count} character files).\n"
                + $"Backup saved to:\n{res.BackupPath}")
                + (waits.Length > 0 ? "\n" + waits : ""),
                isError: false);
            if (res.DisplayBefore is { } before) AskKeepDisplay(before);
        }
        catch (Exception ex)
        {
            SetStatus((GameOptions.ChineseUi ? "导入失败：" : "Import failed: ") + ex.Message, isError: true);
        }
    }

    /// <summary>The imported display waits for the player's answer, as one picked in the options does
    /// (<see cref="GraphicOptionPage.KeepDisplayQuestion"/>): this screen may not show it.</summary>
    public bool AskingDisplay => revertTo != null;

    void AskKeepDisplay(GraphicOptionPage.DisplayState before)
    {
        revertTo = before;
        keepLeft = GraphicOptionPage.KeepDisplaySeconds;
        keepShown = -1;
        mainRow.Visible = false;
        keepRow.Visible = true;
        UpdateKeepLabel();
        keepButton.GrabFocus();
        SetProcess(true);
    }

    public override void _Process(double delta)
    {
        if (revertTo == null) { SetProcess(false); return; }
        keepLeft -= delta;
        if (keepLeft <= 0) { RevertDisplay(); return; }
        UpdateKeepLabel();
    }

    void UpdateKeepLabel()
    {
        int s = (int)Math.Ceiling(keepLeft);
        if (s == keepShown) return;   // the text only when the second changes
        keepShown = s;
        keepLabel.Text = GameOptions.ChineseUi ? $"保留当前显示设置吗？{s} 秒后将还原。" : GraphicOptionPage.KeepDisplayQuestion + " Back in " + s.ToString(CultureInfo.InvariantCulture) + " s.";
    }

    /// <summary>The question's yes.</summary>
    public void KeepDisplay()
    {
        revertTo = null;
        EndKeep();
    }

    /// <summary>The question's no, Esc, the end of its countdown, or the dialog or the game closing under it.</summary>
    public void RevertDisplay()
    {
        if (revertTo is not { } before) return;
        revertTo = null;
        EndKeep();
        SettingsBackupHost.RevertDisplay(before);
        SetStatus(GameOptions.UiText("Settings imported. The display was put back."), isError: false);
    }

    void EndKeep()
    {
        SetProcess(false);
        keepRow.Visible = false;
        mainRow.Visible = true;
    }

    void Leave()
    {
        RevertDisplay();
        QueueFree();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMCloseRequest) RevertDisplay();
    }

    void SetStatus(string text, bool isError)
    {
        statusLabel.Text = text;
        statusLabel.AddThemeColorOverride("font_color", isError
            ? new Color(1.0f, 0.55f, 0.55f)
            : new Color(0.68f, 0.94f, 0.72f));
    }

    public override void _Input(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape })
        {
            GetViewport()?.SetInputAsHandled();
            if (AskingDisplay) RevertDisplay();
            else Leave();
        }
    }
}
