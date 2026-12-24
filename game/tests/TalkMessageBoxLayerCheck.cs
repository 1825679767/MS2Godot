using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Scene check (res://tests/talk_msgbox_layer.tscn): a message box raised during an NPC talk draws over the talk and takes the
/// click, as the client's does. The client's talk cinematic loads into CommonDepth Cinematic (28, LoadSwf(0x1c),
/// uitalkcinematic.cpp:194); a modal box goes to PopupModal (34, AS3 Modal.popUp -> PopUpManager.showModal), which the talk
/// scene keeps showing (FUN_141adb4c0, uiservice.cpp:1808-1844, never hides it); the system lines (36) stay shown too
/// (FUN_141ada6f0, uiservice.cpp:834-842) and draw over the talk. The mouse goes to the movies top first and stops at the
/// one whose shapes are hit (gfxmanager.cpp:954, gfxmovie.cpp:357), so the box's button takes the click and the talk does
/// not see it. On the HUD (offline) it starts a real talk with a field npc, then checks
/// <list type="bullet">
/// <item>the box movie's canvas layer is over the talk window's, and the system lines' canvas layer is over the talk's;</item>
/// <item>the cut scene, message box, guide and system line canvases are over the talk and under the tooltip, the tooltip
/// under the cursor (<see cref="UiCanvasOrder"/>);</item>
/// <item>the top layer notice's canvas is over the tooltip's (TopLayerNotify 38 over Tooltip 37);</item>
/// <item>a mouse click on the box's first button answers the box, and the talk stays open on the same page; the same for a tall
/// box whose button lies on the talk window's shapes, so the click lands where both are drawn;</item>
/// <item>with the screen reader on, a talk opens in the movie it can read, without it in the native window.</item>
/// </list>
/// <c>--shot &lt;dir&gt;</c> saves the screen with the box over the talk. Quits with 0 when all hold, else 1.
/// </summary>
public partial class TalkMessageBoxLayerCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        var driver = new TalkMessageBoxLayerDriver();
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--shot") driver.ShotDir = args[i + 1];
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, driver);
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

/// <summary>Records the answer; false lets the box close (MessageBoxController.Click).</summary>
sealed class TalkBoxListener : IMessageBoxListener
{
    public int Button = -1;
    public bool OnMessageBox(MessageBoxController sender, int button, string tag) { Button = button; return false; }
}

public partial class TalkMessageBoxLayerDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    public string ShotDir;
    readonly ulong startMs = Time.GetTicksMsec();
    int wait, failures;
    bool started;

    static object Get(object o, string name) => o?.GetType().GetField(name, Private)?.GetValue(o);

    void Check(bool ok, string what)
    {
        if (!ok) failures++;
        GD.Print("talk msgbox layer: " + (ok ? "OK " : "FAIL ") + what);
    }

    async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    async Task<bool> Until(System.Func<bool> cond, int frames)
    {
        for (int i = 0; i < frames && !cond(); i++) await Frames(1);
        return cond();
    }

    static void SendButton(Vector2 at, bool pressed) =>
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = pressed, Position = at, GlobalPosition = at });

    static CanvasLayer CanvasOf(Node n)
    {
        for (var p = n; p != null; p = p.GetParent()) if (p is CanvasLayer c) return c;
        return null;
    }

    void Shot(string name)
    {
        if (ShotDir == null) return;
        System.IO.Directory.CreateDirectory(ShotDir);
        GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(ShotDir, name + ".png"));
    }

    void Finish()
    {
        MovieLayerHost.Layers.LeaveTalk();
        GD.Print($"talk msgbox layer: {(failures == 0 ? "PASS" : "FAIL")} ({failures} failure(s))");
        SetProcess(false);
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    async Task Run(HudScene hud)
    {
        var boxes = MessageBoxLayer.Ensure(this);
        var talk = NpcTalk.Current;
        var npc = (Get(talk, "npcs") as List<FieldNpcs.Placed>)?.FirstOrDefault(n => n.Row != null && !n.Mob);
        if (boxes == null || talk == null || npc == null) { Check(false, "no message box layer, talk or field npc"); Finish(); return; }
        await Until(() => boxes.IsInsideTree() && talk.TalkIntervalElapsed, 1200);
        if (!talk.Start(npc)) { Check(false, "the npc talk did not start"); Finish(); return; }
        bool ready = await Until(() => Get(talk, "side") is TalkCinematicController { Talking: true } c
            && Get(c, "loaded") is true && Get(c, "shown") != null && Get(c, "talkComplete") is true, 1200);
        if (!ready) { Check(false, "the npc talk did not come up"); Finish(); return; }
        var side = (TalkCinematicController)Get(talk, "side");
        var talkCanvas = Get(talk, "layer") as CanvasLayer;
        int page = side.Page, script = side.ScriptId;
        await Frames(10);
        Shot("talk-only");

        var listener = new TalkBoxListener();
        var box = MessageBoxQueue.Create(1, "A question over the talk", listener, "talkbox");
        MessageBoxQueue.Show(box);
        await Frames(30);       // the open tween (160 + 80 ms) and the input grace
        await Until(() => !boxes.Controller.InputGuarded, 120);
        Check(boxes.Drawn, $"the box is drawn during the talk (draw layer {boxes.Controller.DrawLayer})");
        Check(boxes.Controller.DrawLayer == Ms2.Ui.CommonDepth.PopupModal, $"the modal box's draw layer is PopupModal ({boxes.Controller.DrawLayer})");
        var boxCanvas = CanvasOf(boxes.Controller.DrawnNative ? MessageBoxLayer.NativeLayer : MessageBoxLayer.LayerMovie);
        Check(talkCanvas != null && boxCanvas != null && boxCanvas.Layer > talkCanvas.Layer,
            $"the box's canvas layer ({boxCanvas?.Layer}) is over the talk's ({talkCanvas?.Layer})");
        var lines = hud.FindChild("uisystemtext", true, false);
        var linesCanvas = lines == null ? null : CanvasOf(lines);
        Check(talkCanvas != null && linesCanvas != null && linesCanvas.Layer > talkCanvas.Layer,
            $"the system lines' canvas layer ({linesCanvas?.Layer}) is over the talk's ({talkCanvas?.Layer})");
        Check(UiCanvasOrder.Hud < UiCanvasOrder.HudOverlay && UiCanvasOrder.HudOverlay < UiCanvasOrder.Talk
            && UiCanvasOrder.Talk < UiCanvasOrder.Dialogs && UiCanvasOrder.Dialogs < UiCanvasOrder.MassiveEvent
            && UiCanvasOrder.MassiveEvent < UiCanvasOrder.MessageBox && UiCanvasOrder.MessageBox < UiCanvasOrder.GuideEvent
            && UiCanvasOrder.GuideEvent < UiCanvasOrder.SystemText && UiCanvasOrder.SystemText < UiCanvasOrder.Tooltip
            && UiCanvasOrder.Tooltip < UiCanvasOrder.TopLayerNotify && UiCanvasOrder.TopLayerNotify < UiCanvasOrder.MouseCursor,
            "the canvas layers run in the client's depth order: HUD, own HUD texts, talk, cut scene, massive event, message box, guide, system lines, tooltip, top layer notice, cursor");
        Check(TooltipLayer.Instance == null || (talkCanvas != null && TooltipLayer.Instance.Layer > (boxCanvas?.Layer ?? 0) && TooltipLayer.Instance.Layer > talkCanvas.Layer),
            $"the tooltip ({TooltipLayer.Instance?.Layer}) is over the box and the talk");
        var notice = hud.FindChild("uitoplayernotify", true, false);
        var noticeCanvas = notice == null ? null : CanvasOf(notice);
        Check(noticeCanvas != null && TooltipLayer.Instance != null && noticeCanvas.Layer > TooltipLayer.Instance.Layer,
            $"the top layer notice's canvas layer ({noticeCanvas?.Layer}) is over the tooltip's ({TooltipLayer.Instance?.Layer})");
        Check(MouseCursorLayer.Instance == null || MouseCursorLayer.Instance.Layer > Mathf.Max(TooltipLayer.Instance?.Layer ?? 0, noticeCanvas?.Layer ?? 0),
            $"the cursor ({MouseCursorLayer.Instance?.Layer}) is over the tooltip and the top layer notice");
        Shot("talk-msgbox");

        var at = boxes.ButtonPoint(0);
        Check(at != null, "the box shows its first button");
        if (at is { } p)
        {
            SendButton(p, true);
            await Frames(2);
            SendButton(p, false);
            await Until(() => listener.Button >= 0, 60);
            Check(listener.Button == 0, $"the click on the box's first button answered the box (button {listener.Button})");
            await Frames(10);
            Check(talk.Open && side.Page == page && side.ScriptId == script,
                $"the talk stays open on its page (open {talk.Open}, page {side.Page} of script {side.ScriptId}, was {page} of {script})");
        }
        // a box tall enough that its button lies on the talk window's shapes: the click there must reach the box, which is
        // drawn over the talk, and not the talk window under it
        var window = Get(talk, "window") as MovieDialog;
        Vector2? over = null;
        TalkBoxListener tallListener = null;
        for (int n = 14; n <= 30 && over == null && talk.Open; n += 4)
        {
            tallListener = new TalkBoxListener();
            MessageBoxQueue.Show(MessageBoxQueue.Create(1, string.Join("\n", Enumerable.Range(1, n).Select(i => "Line " + i + " of a long question")), tallListener, "talkboxtall"));
            await Frames(30);
            await Until(() => !boxes.Controller.InputGuarded, 120);
            if (boxes.ButtonPoint(0) is { } bp && window?.View != null && window.View.HitsShapesAt(bp)) over = bp;
            else { MessageBoxQueue.Next(); await Frames(5); }
        }
        Check(over != null, $"a tall box puts its first button over the talk window's shapes (at {over})");
        if (over is { } q)
        {
            Shot("talk-msgbox-tall");
            int tallPage = side.Page, tallScript = side.ScriptId;
            SendButton(q, true);
            await Frames(2);
            SendButton(q, false);
            await Until(() => tallListener.Button >= 0, 60);
            Check(tallListener.Button == 0, $"a click on the box's button over the talk window answered the box (button {tallListener.Button})");
            await Frames(10);
            Check(talk.Open && side.Page == tallPage && side.ScriptId == tallScript,
                $"the talk under the box did not take that click (open {talk.Open}, page {side.Page} of script {side.ScriptId}, was {tallPage} of {tallScript})");
            if (boxes.Drawn) { MessageBoxQueue.Next(); await Frames(5); }
        }
        if (talk.Open) talk.End();
        await Reader(talk, npc);
        Finish();
    }

    /// <summary>With the screen reader on a talk opens in the movie, whose fields and buttons the reader reads; without it in the native window.</summary>
    async Task Reader(NpcTalk talk, FieldNpcs.Placed npc)
    {
        var (original, reader) = (Settings.OriginalInventory, Settings.ScreenReader);
        try
        {
            Settings.OriginalInventory = false;
            foreach (bool on in new[] { true, false })
            {
                Settings.ScreenReader = on;
                await Until(() => !talk.Open && talk.TalkIntervalElapsed, 1200);
                bool open = talk.Start(npc) && await Until(() => Get(talk, "window") is MovieDialog { View: not null }, 600);
                Check(open, $"a talk opens with the screen reader {(on ? "on" : "off")}");
                if (!open) continue;
                Check(((MovieDialog)Get(talk, "window")).View.Native == null == on, $"the talk is {(on ? "the movie, which the screen reader reads" : "the native window")}");
                talk.End();
            }
        }
        finally { (Settings.OriginalInventory, Settings.ScreenReader) = (original, reader); }
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 240_000) { Check(false, "timed out"); Finish(); return; }
        if (started || GetTree().CurrentScene is not HudScene h || !Field.LoadComplete) return;
        if (++wait < 40) return;
        started = true;
        _ = Run(h);
    }
}
