using Godot;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Check of the cursor over a Godot window (res://tests/mouse_cursor_popup.tscn, GitHub issue #125). The root draws an
/// embedded window above every canvas layer, the software cursor's included, so while one is shown the system cursor must
/// show and the cursor movie hide (the client's mode 2 under an OS modal dialog, CFileDialog::DoModal); once it hides or
/// leaves, the software cursor comes back. Steps: Godot's own file dialog shown, hidden, shown again and freed while shown;
/// an option list (PopupMenu) shown and hidden; then the game's own file picker (UgcFileService.PickFile, the display reservation's
/// open file: a native dialog request), which on a platform with no native file dialog (no desktop portal on the session bus) is
/// Godot's own dialog and must show the system cursor too, cancelled again by hiding it. Quits with 0 when every step holds, else 1.
/// </summary>
public partial class MouseCursorPopupCheck : Node
{
    int step, wait, failures, checks;
    ulong startMs;
    FileDialog dialog;
    PopupMenu menu;
    bool native;
    string picked;

    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        startMs = Time.GetTicksMsec();
        MouseCursorLayer.Ensure(this);
    }

    void Expect(bool soft, string what)
    {
        checks++;
        var mode = Input.MouseMode;
        bool movieShown = MouseCursorLayer.Instance?.Movie?.Visible == true;
        bool ok = soft ? mode == Input.MouseModeEnum.Hidden && movieShown : mode == Input.MouseModeEnum.Visible && !movieShown;
        GD.Print($"mouse cursor popup: {what}: mouse mode {mode}, cursor movie shown {movieShown} -> {(ok ? "ok" : "FAIL")}");
        if (!ok) failures++;
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 120_000) { failures++; GD.Print("mouse cursor popup: FAIL timed out at step " + step); Finish(); return; }
        if (++wait < 4) return;
        wait = 0;
        switch (step)
        {
            case 0:
                if (MouseCursorLayer.Cursor is not { Ready: true }) return;
                Expect(true, "no window up");
                dialog = new FileDialog { FileMode = FileDialog.FileModeEnum.OpenFile, Access = FileDialog.AccessEnum.Filesystem, UseNativeDialog = false };
                AddChild(dialog);
                dialog.PopupCentered(new Vector2I(720, 480));
                step = 1; return;
            case 1:
                Expect(false, "file dialog shown");
                dialog.Hide();
                step = 2; return;
            case 2:
                Expect(true, "file dialog hidden");
                dialog.PopupCentered(new Vector2I(720, 480));
                step = 3; return;
            case 3:
                Expect(false, "file dialog shown again");
                dialog.QueueFree();
                dialog = null;
                step = 4; return;
            case 4:
                Expect(true, "file dialog freed while shown");
                menu = new PopupMenu();
                menu.AddItem("one");
                menu.AddItem("two");
                AddChild(menu);
                menu.Popup(new Rect2I(300, 200, 160, 60));
                step = 5; return;
            case 5:
                Expect(false, "option list shown");
                menu.Hide();
                step = 6; return;
            case 6:
                Expect(true, "option list hidden");
                native = DisplayServer.HasFeature(DisplayServer.Feature.NativeDialogFile);
                GD.Print($"mouse cursor popup: platform native file dialog: {native}");
                Ms2Godot.Net.UgcFileService.PickFile(this, "./", "*.png ; PNG", false, p => picked = p);
                step = 7; return;
            case 7:
                // a native dialog is the OS's own window, whose cursor is the OS's: only the fallback is ours to check
                if (!native) Expect(false, "game file picker shown (no native dialog)");
                else GD.Print("mouse cursor popup: game file picker is the platform's native dialog (not checked here)");
                foreach (var c in GetChildren())
                    if (c is FileDialog f) f.Hide();
                step = 8; return;
            case 8:
                if (!native) Expect(true, "game file picker hidden");
                if (!native && picked != null) { failures++; GD.Print("mouse cursor popup: FAIL a hidden picker answered '" + picked + "'"); }
                Finish(); return;
        }
    }

    void Finish()
    {
        GD.Print($"mouse cursor popup: {checks} steps checked, {failures} failed");
        GetTree().Quit(failures == 0 && checks >= (native ? 7 : 9) ? 0 : 1);
    }
}
