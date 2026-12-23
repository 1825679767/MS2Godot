using System;
using System.Collections.Generic;
using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// UITriggerEditorDialog (0x4e6b, movie uitriggereditordialog) as <see cref="TriggerEditorDialogController"/>,
/// synchronized with <see cref="Net.LiveSession.TriggerEditor"/> (open/close state, FunctionCube mode 7 on close,
/// install list refreshes on cube add/remove) and Trigger packet types 0xc (OnTextPopup -> LoadTriggerScript) and
/// 0x16 (rollback result -> box 0xb03).
/// </summary>
public partial class HudScene
{
    TriggerEditorDialogController triggerEditorDialog;
    MovieDialog triggerEditorMovie;
    Action unwatchTriggerEditor;

    /// <summary>The open trigger editor dialog, for live checks and HUD queries.</summary>
    public TriggerEditorDialogController TriggerEditorDialog =>
        triggerEditorDialog is { IsClosed: false } && triggerEditorMovie != null ? triggerEditorDialog : null;

    void WatchTriggerEditor()
    {
        UnwatchTriggerEditor();
        if (Net.LiveSession.Instance is not { } live) return;
        void OnEditorChanged()
        {
            if (live.TriggerEditor.IsOpen) OpenTriggerEditorDialog(live, live.TriggerEditor.CubeId, live.TriggerEditor.CubeKey);
            else CloseTriggerEditorDialog(sendPacket: false);
        }
        void OnInstallListChanged() => TriggerEditorDialog?.RefreshInstallList();
        void OnScriptReceived(string xml) => TriggerEditorDialog?.LoadTriggerScript(xml);
        void OnBoxResult(int result)
        {
            if (TriggerEditorDialog is { } dlg) dlg.OnRollbackResult(result);
            else if (result == 0) MessageBoxQueue.ShowCommon(0xb03, 0, null, "");
        }
        live.TriggerEditor.Changed += OnEditorChanged;
        live.TriggerEditor.InstallListChanged += OnInstallListChanged;
        live.TriggerScriptReceived += OnScriptReceived;
        live.TriggerBoxResultReceived += OnBoxResult;
        unwatchTriggerEditor = () =>
        {
            live.TriggerEditor.Changed -= OnEditorChanged;
            live.TriggerEditor.InstallListChanged -= OnInstallListChanged;
            live.TriggerScriptReceived -= OnScriptReceived;
            live.TriggerBoxResultReceived -= OnBoxResult;
            CloseTriggerEditorDialog(sendPacket: false);
        };
        if (live.TriggerEditor.IsOpen) OnEditorChanged();
    }

    void UnwatchTriggerEditor()
    {
        unwatchTriggerEditor?.Invoke();
        unwatchTriggerEditor = null;
    }

    void OpenTriggerEditorDialog(Net.LiveSession live, string cubeStrId, int cubeKey)
    {
        if (triggerEditorDialog != null && !triggerEditorDialog.IsClosed
            && string.Equals(triggerEditorDialog.CubeStrId, cubeStrId, StringComparison.Ordinal)
            && triggerEditorDialog.CubeKey == cubeKey)
            return;
        CloseTriggerEditorDialog(sendPacket: false);
        var constants = Ms2.Ui.FeatureElements.Constants(assets.Packs);
        var c = new TriggerEditorDialogController
        {
            CubeStrId = cubeStrId ?? "",
            CubeKey = cubeKey,
            UserTriggerStateMax = constants.UInt("UserTriggerStateMax", 10),
            UserTriggerEnterActionMax = constants.UInt("UserTriggerEnterActionMax", 3),
            UserTriggerConditionMax = constants.UInt("UserTriggerConditionMax", 3),
            UserTriggerConditionActionMax = constants.UInt("UserTriggerConditionActionMax", 3),
            HelpUrl = constants.String("TriggerEditorHelpURL", "maview:/Encyclopedia/MapView?c=02000087"),
            HasPlayer = () => live.HasLocalPlayer,
            FindCubeItemId = key => live.CurrentCubeCells is { } cells && cells.TryCubeItemAtKey(key, out var item) && item != null ? item.ItemId : null,
            ListInstallCubes = () => CollectTriggerInstallCubes(live),
            IsValidTriggerCube = key => IsTriggerControlCubeAt(live, key),
            Send = p => live.SendTrigger(p),
            ShowBox = MessageBoxQueue.Show,
            OpenHelp = WebBrowser.Navigate,
            TickMs = () => (long)Time.GetTicksMsec(),
            ClosedCube = _ => live.TriggerEditor.Close(),
        };
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.DepthLayerSwapped += m.SwapDepthLayer;
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (triggerEditorMovie == m) triggerEditorMovie = null;
            if (triggerEditorDialog == c) triggerEditorDialog = null;
        };
        triggerEditorDialog = c;
        triggerEditorMovie = m;
        uiRoot.AddChild(m);
    }

    void CloseTriggerEditorDialog(bool sendPacket)
    {
        var dlg = triggerEditorDialog;
        if (dlg != null && !dlg.IsClosed)
        {
            if (sendPacket) dlg.Close();
            else dlg.CloseWithoutPacket();
        }
        if (triggerEditorMovie != null)
        {
            triggerEditorMovie.Host.Unload();
            triggerEditorMovie.QueueFree();
            triggerEditorMovie = null;
        }
        triggerEditorDialog = null;
    }

    IEnumerable<TriggerEditorCubeEntry> CollectTriggerInstallCubes(Net.LiveSession live) =>
        TriggerEditorDialogController.CollectOwnedInstallCubes(
            live.CurrentCubeCells, live.OwnAccountId, id => hudModel.Tables.ObjectDataOf(id)?.Cube);

    bool IsTriggerControlCubeAt(Net.LiveSession live, int cellKey) =>
        TriggerEditorDialogController.IsOwnedTriggerControlCube(
            live.CurrentCubeCells, live.OwnAccountId, cellKey, id => hudModel.Tables.ObjectDataOf(id)?.Cube);

    /// <summary>UITriggerEditorDialog::vfunc_13 (@0x141b2b3d0, uitriggereditordialog.cpp:398-401): Tab folds/unfolds the editor.</summary>
    void TriggerEditorKey(InputEvent e)
    {
        if (TriggerEditorDialog is not { } dlg) return;
        if (e is not InputEventKey { Echo: false, Keycode: Key.Tab } k) return;
        if (k.Pressed && (!Ms2Godot.Movement.MoveInput.IsAppActive || !ViewShown(triggerEditorMovie))) return;
        if (k.Pressed) dlg.FoldDialog(UiFocus.IsTyping || Ms2.Ui.InputBlock.TextFieldFocused());
        else dlg.UnfoldDialog();
    }
}
