using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.World;

namespace Ms2Godot.Ui;

/// <summary>
/// The options' house layout buttons (our feature, <see cref="HouseBlueprint"/>): export the house the player stands in
/// to a file, import a file as the plan <see cref="FieldCubes"/> draws in the player's own house, and clear that plan. The
/// files go through the system's file dialog as the settings backup's do; the results come back as the client's message
/// box, and the list of missing items is also written to the chat log. No packet is sent: the player builds the plan with
/// the items they own.
/// </summary>
public static class HouseLayoutFiles
{
    const string DialogName = "HouseLayoutFileDialog";
    const string Filter = "*." + HouseBlueprint.Extension + " ; House layout";

    public static void OpenExport()
    {
        if (CurrentHouse() == null) { Notice(HouseBlueprintText.NoHouse); return; }
        string name = CurrentHouseName();
        var dlg = NewDialog(FileDialog.FileModeEnum.SaveFile, "Export House Layout");
        if (dlg == null) return;
        dlg.CurrentFile = FileNameOf(name) + "." + HouseBlueprint.Extension;
        dlg.FileSelected += path => ExportTo(path);
        dlg.PopupCentered(new Vector2I(720, 480));
    }

    public static void OpenImport()
    {
        var dlg = NewDialog(FileDialog.FileModeEnum.OpenFile, "Import House Layout");
        if (dlg == null) return;
        dlg.FileSelected += path => ImportFrom(path);
        dlg.PopupCentered(new Vector2I(720, 480));
    }

    public static void Clear()
    {
        bool had = HouseLayout.Plan != null;
        HouseLayout.Clear();
        Notice(had ? HouseBlueprintText.Cleared : HouseBlueprintText.NoPlan);
    }

    /// <summary>Writes the current house's layout to <paramref name="path"/> and tells the player; false when nothing was written.</summary>
    public static bool ExportTo(string path) => ExportTo(path, CurrentHouse(), CurrentHouseName());

    /// <summary>Writes <paramref name="cells"/>'s layout (a house's cube map, null: none) named <paramref name="name"/>.</summary>
    internal static bool ExportTo(string path, CubeCellMap cells, string name)
    {
        if (cells == null) { Notice(HouseBlueprintText.NoHouse); return false; }
        var bp = HouseBlueprint.FromCells(cells, name, out int skipped);
        if (bp == null) { Notice(HouseBlueprintText.NoHouse); return false; }
        if (bp.Cubes.Count == 0) { Notice(HouseBlueprintText.Empty); return false; }
        try
        {
            if (!path.EndsWith("." + HouseBlueprint.Extension, StringComparison.OrdinalIgnoreCase)) path += "." + HouseBlueprint.Extension;
            Ms2.Formats.Options.AtomicFile.Write(path, bp.ToBytes());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Notice(HouseBlueprintText.SaveFailed(ex.Message));
            return false;
        }
        Notice(HouseBlueprintText.Saved(bp.Cubes.Count, skipped, Path.GetFileName(path)));
        return true;
    }

    /// <summary>Reads <paramref name="path"/> (an untrusted file: a bounded read of a regular file, then every field), sets
    /// it as the plan and tells the player what it needs; false when the file was refused.</summary>
    public static bool ImportFrom(string path)
    {
        try
        {
            return Import(path);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // the last line: whatever a file does to the reader, the player gets the message box, not a stopped import
            Notice(HouseBlueprintText.LoadFailed(ex.Message));
            return false;
        }
    }

    static bool Import(string path)
    {
        byte[] bytes;
        try
        {
            if (HouseBlueprint.ReadFile(path, out bytes) is { } why) { Notice(HouseBlueprintText.LoadFailed(why)); return false; }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Notice(HouseBlueprintText.LoadFailed(ex.Message));
            return false;
        }
        var read = HouseBlueprint.Read(bytes, IsHousingItem);
        if (read.Blueprint == null) { Notice(HouseBlueprintText.LoadFailed(read.Error)); return false; }
        var plan = new HouseBlueprintPlan(read.Blueprint);
        var live = Net.LiveSession.Instance;
        var house = CurrentHouse();
        bool own = house != null && live != null && house.Owner != 0 && house.Owner == live.OwnAccountId;
        if (own) plan.Bind(house);   // the counts below; the field's layer binds it again (no-op rebind refresh)
        HouseLayout.Set(plan);
        Func<int, int> stored = live == null ? null : id => live.Furnishing.StoredCount(id);
        var needs = plan.Needs(stored, whole: !own);
        Notice(HouseBlueprintText.Loaded(plan, own, read.Rejected.Count, needs, ItemName, read.Unsupported.Count));
        if (HouseBlueprintText.MissingLines(needs, ItemName) is { Count: > 1 } lines)
            foreach (string line in lines) HudScene.ChatLog.AddSystemLine(line, TalkKind.SystemNotice);
        return true;
    }

    static bool IsHousingItem(int id) => HouseBlueprint.IsHousingItem(Net.LiveSession.ItemDataOf(id));

    static string ItemName(int id)
    {
        try { return GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage).ItemName(id); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException) { return null; }
    }

    /// <summary>The house the player stands in (a home map with an owner and an area), else null.</summary>
    static CubeCellMap CurrentHouse() =>
        Net.LiveSession.Instance?.CurrentCubeCells is { Owner: not 0, Bounds: not null } c ? c : null;

    static string CurrentHouseName() => HouseBlueprint.CleanName(Net.LiveSession.Instance?.CubeMap?.Name ?? "");

    static string FileNameOf(string name)
    {
        var bad = Path.GetInvalidFileNameChars();
        var chars = new List<char>(name.Length);
        foreach (char ch in name) chars.Add(Array.IndexOf(bad, ch) >= 0 || char.IsControl(ch) ? '_' : ch);
        string s = new string(chars.ToArray()).Trim().TrimEnd('.');
        return s.Length == 0 ? "house" : s;
    }

    static FileDialog NewDialog(FileDialog.FileModeEnum mode, string title)
    {
        if (Engine.GetMainLoop() is not SceneTree tree || tree.Root == null) return null;
        tree.Root.GetNodeOrNull<FileDialog>(DialogName)?.QueueFree();
        var dlg = new FileDialog
        {
            Name = DialogName,
            Access = FileDialog.AccessEnum.Filesystem,
            UseNativeDialog = true,
            FileMode = mode,
            Title = title,
        };
        dlg.AddFilter(Filter);
        dlg.FileSelected += _ => dlg.QueueFree();
        dlg.Canceled += dlg.QueueFree;
        tree.Root.AddChild(dlg);
        return dlg;
    }

    static void Notice(string text) => MessageBoxQueue.Show(MessageBoxQueue.Create(0, text, null, ""));
}
