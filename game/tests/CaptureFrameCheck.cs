using System;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Pack;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Check on a display (res://tests/capture_frame.tscn; GitHub issue #172): the game's frame captures hold a frame drawn
/// after the change they wait for (DrawnFrame). The scene is a blue background, a green box in the middle and a red
/// canvas layer over the top band (the UI). Several times, after a full-window magenta texture was drawn and freed (old
/// video memory, as after a field's teardown), the select scene's map-change capture (CharacterListScene.CaptureField: a
/// new viewport, one render) must be the background with the box: not black (a viewport never drawn) nor anything that
/// the memory held before. Then the screenshot under a field move's loading screen (FieldContents.ShowLoadingOverField:
/// the UI layers hidden for the frame it takes) must be the same picture, with no red band. Quits with 0 when every
/// capture holds, else 1.
/// </summary>
public partial class CaptureFrameCheck : Node3D
{
    const int Captures = 4;
    int failures;

    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        var env = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0, 0, 1) };
        AddChild(new Camera3D { Environment = env, Compositor = Ms2Bloom.GammaOut(), Current = true, Position = new Vector3(0, 0, 4) });
        var box = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(1.5f, 1.5f, 1.5f) },
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0, 1, 0) },
        };
        AddChild(box);
        AddChild(Layer(1, new Color(1, 0, 0), "Ui", 120));
        Run();
    }

    static CanvasLayer Layer(int layer, Color color, string name, int height = 720)
    {
        var c = new CanvasLayer { Layer = layer, Name = name };
        c.AddChild(new ColorRect { Color = color, Size = new Vector2(1280, height) });
        return c;
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    /// <summary>A full-window magenta texture drawn for a few frames over everything, then freed.</summary>
    async Task Churn()
    {
        var img = Image.CreateEmpty(1280, 720, false, Image.Format.Rgba8);
        img.Fill(new Color(1, 0, 1));
        var top = new CanvasLayer { Layer = 50 };
        top.AddChild(new TextureRect { Texture = ImageTexture.CreateFromImage(img) });
        AddChild(top);
        await Frames(3);
        top.QueueFree();
        await Frames(3);
    }

    /// <summary>The picture: blue at the corners, green in the middle.</summary>
    void Expect(string what, Image img)
    {
        if (img == null) { Fail(what + ": no picture"); return; }
        int w = img.GetWidth(), h = img.GetHeight();
        static bool Is(Color c, int ch) => (ch == 0 ? c.R : ch == 1 ? c.G : c.B) > 0.6f && (ch == 0 ? c.G + c.B : ch == 1 ? c.R + c.B : c.R + c.G) < 0.5f;
        Color mid = img.GetPixel(w / 2, h / 2), corner = img.GetPixel(8, 8), far = img.GetPixel(w - 8, h - 8);
        bool ok = Is(mid, 1) && Is(corner, 2) && Is(far, 2);
        GD.Print($"capture frame: {what} {(ok ? "ok" : "FAIL")}: middle {mid}, corners {corner} {far}");
        if (!ok) failures++;
    }

    void Fail(string what) { failures++; GD.Print("capture frame: FAIL " + what); }

    async void Run()
    {
        await Frames(10);
        if (!DisplayServer.WindowCanDraw()) { GD.Print("capture frame: FAIL no window can draw (the check needs a display)"); GetTree().Quit(1); return; }
        for (int i = 0; i < Captures; i++)
        {
            await Churn();
            Expect($"select capture {i}", await CharacterListScene.CaptureField(this));
        }
        await CoverCapture();
        GD.Print($"capture frame: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    /// <summary>The loading screen's screenshot over a field move: captured offscreen so the live red UI layer stays
    /// visible on every frame and never blinks out, while the screenshot holds only the 3D scene.</summary>
    async Task CoverCapture()
    {
        await Churn();
        var uiLayer = GetNode<CanvasLayer>("Ui");
        var field = new FieldContents(PackSet.Shared(Settings.DataDir), null, null);
        AddChild(field);
        await Frames(2);
        bool done = false, uiHid = false;
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(FieldContents).GetMethod("BuildOverlay", Private).Invoke(field, null);   // the field's loading screen
        await Frames(20);   // its first, slow draws over: the frames are drawn at the pace of the window again
        long at = Engine.GetFramesDrawn(), taken = -1;
        typeof(FieldContents).GetMethod("ShowLoadingOverField", Private).Invoke(field, new object[] { "", (Action)(() => { done = true; taken = Engine.GetFramesDrawn(); }) });
        for (int i = 0; i < 60 && !done; i++)
        {
            if (!uiLayer.Visible) uiHid = true;
            await Frames(1);
        }
        if (uiHid) Fail("cover: live UI CanvasLayer was hidden during screenshot capture");
        if (!done) { Fail("cover: the screenshot step never ran"); return; }
        GD.Print($"capture frame: cover asked at frame {at}, taken at frame {taken}, ui stayed visible {!uiHid}");
        var loading = typeof(FieldContents).GetField("loading", Private).GetValue(field) as LoadingMovie;
        Expect("cover screenshot", loading?.ScreenShot?.GetImage());
    }
}
