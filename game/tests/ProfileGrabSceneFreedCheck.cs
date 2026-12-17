using Godot;
using Ms2Godot.Ui.Create;

namespace Ms2Godot.Tests;

/// <summary>
/// Scene check (res://tests/profile_grab_scene_freed.tscn, needs a display, no game data): the UI is given back when the page is freed
/// during the profile grab. The grab hides the canvas layers and zeroes the root viewport's cull mask for some frames; a page
/// freed meanwhile (the login connection lost) used to leave its wait pending for good, so the login UI stayed blank.
/// Fails when the cull mask or a visible root layer is not back after the page is freed, when the grab does not end with
/// null, or when an untouched grab does not give them back either. Quits with 0 when it holds, else 1.
/// </summary>
public partial class ProfileGrabSceneFreedCheck : Node
{
    int failures;

    void Is(bool ok, string what)
    {
        if (!ok) failures++;
        GD.Print($"profile grab scene freed: {(ok ? "ok" : "FAIL")} {what}");
    }

    async System.Threading.Tasks.Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    public override async void _Ready()
    {
        await Frames(2);   // the root is still setting up its children in _Ready
        var root = GetTree().Root;
        var main = (Viewport)root;
        uint mask = main.CanvasCullMask;

        var rootLayer = new CanvasLayer { Name = "RootLayer" };
        root.AddChild(rootLayer);

        // the page is freed after two frames of a grab that never has a picture
        var page = new Node { Name = "Page" };
        AddChild(page);
        var pageLayer = new CanvasLayer { Name = "PageLayer" };
        page.AddChild(pageLayer);
        await Frames(1);

        var task = CharacterCreateScene.GrabWithoutUi(main, page, _ => null);
        await Frames(2);
        Is(main.CanvasCullMask == 0 && !rootLayer.Visible, "the canvases are off during the grab");
        page.QueueFree();
        await Frames(60);
        Is(task.IsCompleted, "the grab ended after the page was freed");
        Is(task.IsCompleted && task.Result == null, "the grab of a freed page gives nothing");
        Is(main.CanvasCullMask == mask, "the cull mask is back");
        Is(rootLayer.Visible, "the root layer is visible again");

        // a page that stays: the grab takes the first image and gives the UI back
        var page2 = new Node { Name = "Page2" };
        AddChild(page2);
        int taken = 0;
        var task2 = CharacterCreateScene.GrabWithoutUi(main, page2, img => { taken++; return new byte[] { 1 }; });
        await Frames(60);
        Is(task2.IsCompleted && task2.Result is { Length: 1 } && taken == 1, "a page that stays gets its grab once");
        Is(main.CanvasCullMask == mask && rootLayer.Visible, "the UI is back after a finished grab");

        // offscreen 3D grab: renders via SubViewport without ever hiding UI layers or touching CanvasCullMask
        var page3 = new Node { Name = "Page3" };
        var cam = new Camera3D { Name = "Cam3", Compositor = Ms2Bloom.GammaOut() };
        page3.AddChild(cam);
        AddChild(page3);
        await Frames(1);
        int offTaken = 0;
        bool uiStayedVisible = true;
        var task3 = CharacterCreateScene.Grab3DOffscreen(main, cam, page3, img =>
        {
            offTaken++;
            if (main.CanvasCullMask != mask || !rootLayer.Visible) uiStayedVisible = false;
            return img != null && img.GetWidth() > 0 && img.GetHeight() > 0 ? new byte[] { 2 } : null;
        });
        for (int i = 0; i < 12 && !task3.IsCompleted; i++)
        {
            if (main.CanvasCullMask != mask || !rootLayer.Visible) uiStayedVisible = false;
            await Frames(1);
        }
        Is(uiStayedVisible, "offscreen grab never hides UI layers or changes cull mask");
        Is(task3.IsCompleted && task3.Result is { Length: 1 } && offTaken == 1, "offscreen grab captures 3D image once");

        // mid-grab freed check for Grab3DOffscreen: freeing the page ends with null, keeps UI visible, and frees SubViewport
        var page4 = new Node { Name = "Page4" };
        var cam4 = new Camera3D { Name = "Cam4", Compositor = Ms2Bloom.GammaOut() };
        page4.AddChild(cam4);
        AddChild(page4);
        await Frames(1);
        bool uiStayedVisible4 = true;
        var task4 = CharacterCreateScene.Grab3DOffscreen(main, cam4, page4, _ => null);
        await Frames(1);
        if (main.CanvasCullMask != mask || !rootLayer.Visible) uiStayedVisible4 = false;
        page4.QueueFree();
        for (int i = 0; i < 20 && !task4.IsCompleted; i++)
        {
            if (main.CanvasCullMask != mask || !rootLayer.Visible) uiStayedVisible4 = false;
            await Frames(1);
        }
        await Frames(3);   // let QueueFree of the temporary SubViewport finish
        int leakedSubViewports = 0;
        for (int i = 0; i < root.GetChildCount(); i++)
            if (root.GetChild(i) is SubViewport) leakedSubViewports++;
        Is(uiStayedVisible4, "mid-grab freed offscreen grab never hides UI layers");
        Is(task4.IsCompleted && task4.Result == null, "mid-grab freed offscreen grab returns null");
        Is(leakedSubViewports == 0, $"no SubViewport left under root ({leakedSubViewports})");

        GD.Print($"profile grab scene freed: {(failures == 0 ? "ok" : failures + " failures")}");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }
}
