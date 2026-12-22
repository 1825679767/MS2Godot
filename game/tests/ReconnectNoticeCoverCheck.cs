using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/reconnect_notice_cover.tscn, game data): a connection lost during a map change shows the reconnect
/// notice over the loading screen, under the mouse cursor, and a click on its Cancel answers there; with the screen gone the
/// notice is back in its own place under the message box. In an npc talk it is drawn while the connection is held.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class ReconnectNoticeCoverCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new ReconnectNoticeCoverDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class ReconnectNoticeCoverDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly ulong startMs = Time.GetTicksMsec();
    HudScene hud;
    int failures, wait;
    bool started;

    object Get(string name) => typeof(HudScene).GetField(name, Private).GetValue(hud);
    void Call(string name, params object[] args) => typeof(HudScene).GetMethod(name, Private).Invoke(hud, args);
    MovieDialog Notice => Get("reconnectNotify") as MovieDialog;
    int NoticeLayer => ((CanvasLayer)Get("reconnectNotifyLayer")).Layer;
    bool NoticeDrawn => ((CanvasLayer)Get("reconnectNotifyLayer")).Visible && Notice?.View is { Visible: true };

    void Is(bool ok, string what)
    {
        if (!ok) failures++;
        GD.Print($"reconnect notice cover: {(ok ? "OK" : "FAIL")} {what}");
    }

    public override void _Process(double delta)
    {
        if (started) return;
        if (Time.GetTicksMsec() - startMs > 480_000) { Is(false, "the field did not load"); Finish(); return; }
        if (GetTree().CurrentScene is not HudScene h || !Field.LoadComplete || FieldContents.CoverUp || ++wait < 30) return;
        hud = h;
        started = true;
        _ = Run();
    }

    void Finish()
    {
        FieldMoveCover.Lower();
        InputBlock.ConnectionHeld = () => false;
        GD.Print($"reconnect notice cover: {(failures == 0 ? "PASS" : "FAIL")} ({failures} failure(s))");
        GetTree().Quit(failures == 0 ? 0 : 1);
        started = true;
    }

    async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    /// <summary>The middle of each of the notice's buttons, the smallest first.</summary>
    List<Vector2> Buttons()
    {
        var found = new List<(Vector2 At, double Area)>();
        var xf = Notice.View.GetGlobalTransformWithCanvas();
        void Walk(AsDisplayObject o)
        {
            if (o == null || !o.IsVisible) return;
            if (o is AsInteractiveObject)
            {
                var b = o.GetBounds(null);
                var at = xf * new Vector2((float)(b.X + b.W / 2), (float)(b.Y + b.H / 2));
                if (b.W >= 6 && b.H >= 6 && Notice.View.HitsShapesAt(at)) found.Add((at, b.W * b.H));
            }
            if (o is AsContainer c) foreach (var child in c.Children) Walk(child);
        }
        Walk(Notice.Host.Entity as AsDisplayObject);
        return found.OrderBy(f => f.Area).Select(f => f.At).ToList();
    }

    /// <summary>Clicks the notice's buttons until one takes the notice away (Cancel); false when none does.</summary>
    async Task<bool> Cancels()
    {
        foreach (var at in Buttons())
        {
            Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at });
            await Frames(6);
            foreach (bool down in new[] { true, false })
            {
                Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, Position = at, GlobalPosition = at });
                await Frames(3);
            }
            await Frames(5);
            if (Notice == null) return true;
        }
        return false;
    }

    async Task Run()
    {
        try
        {
            InputBlock.ConnectionHeld = () => true;
            Call("ShowReconnectNotify", 1, 3);
            await Frames(20);
            Is(NoticeLayer == UiCanvasOrder.Dialogs, $"over the field the notice stands in its own place ({NoticeLayer})");

            // the map change's loading screen, as a field's load shows it
            var layer = new CanvasLayer { Layer = UiCanvasOrder.LoadingCover, Name = "Loading" };
            var movie = new LoadingMovie(new UiAssets(PackSet.Shared(Settings.DataDir)), GetTree().Root.Size);
            layer.AddChild(movie);
            movie.Start(null, null, "", false, true);
            GetTree().Root.AddChild(layer);
            var shown = typeof(FieldContents).GetField("shownCover", BindingFlags.Static | BindingFlags.NonPublic);
            shown.SetValue(null, movie);
            FieldMoveCover.Raise();
            await Frames(20);
            Is(FieldContents.CoverUp, "the loading screen is up");
            Is(NoticeLayer > layer.Layer, $"the notice is drawn over it ({NoticeLayer} over {layer.Layer})");
            Is(MouseCursorLayer.LayerMovie?.GetParent() is not CanvasLayer cursor || cursor.Layer > NoticeLayer, "the cursor is drawn over the notice");
            Is(await Cancels(), "a click on Cancel answers under the loading screen");

            if (Notice == null) Call("ShowReconnectNotify", 2, 3);
            FieldMoveCover.Lower();
            await Frames(2);
            Is(NoticeLayer > layer.Layer, "the notice stays over the screen while it fades");
            shown.SetValue(null, null);
            layer.QueueFree();
            await Frames(2);
            Is(NoticeLayer == UiCanvasOrder.Dialogs, $"with the screen gone the notice is back in its place ({NoticeLayer})");
            await Frames(10);
            Is(await Cancels(), "a click on Cancel answers over the field");

            // an npc talk hides the movie layer of the notice (MovieLayers.EnterTalk)
            if (Notice == null) Call("ShowReconnectNotify", 3, 3);
            MovieLayerHost.Layers.EnterTalk();
            await Frames(20);
            Is(NoticeDrawn, "the notice is drawn in a talk whose connection is lost");
            Is(await Cancels(), "a click on Cancel answers in the talk");
            if (Notice == null) Call("ShowReconnectNotify", 3, 3);
            InputBlock.ConnectionHeld = () => false;   // a server without the session resume: the client's own rule
            await Frames(2);
            Is(!NoticeDrawn, "without a held connection the talk hides it, as in the client");
            MovieLayerHost.Layers.LeaveTalk();
            await Frames(2);
            Is(NoticeDrawn && NoticeLayer == UiCanvasOrder.Dialogs, "after the talk it is drawn in its own place");
        }
        catch (Exception e) { Is(false, e.ToString()); }
        Finish();
    }
}
