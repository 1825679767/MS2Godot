using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/action_tooltip_busy.tscn) of the action key tooltip's busy switch, UIActionTooltip::FUN_1418b2140
/// (uiactiontooltip.cpp:262-306), for its three dialog rows. On the offline HUD with the tooltip's current action forced:
/// action 0x10 reads busy while the image upload dialog (0x4e56) is open, the fitting doll (0xe) while its window (0x4e77) is
/// open and the portal (0x13) while the dungeon room window (0x4ebd) is open; each reads free once its dialog has closed.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class ActionTooltipBusyCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new ActionTooltipBusyDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class ActionTooltipBusyDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly ulong startMs = Time.GetTicksMsec();
    HudScene hud;
    int wait, failures;
    bool started;

    static object Get(object o, string name) => o?.GetType().GetField(name, Private)?.GetValue(o);
    static void Call(object o, string name)
    {
        var m = o.GetType().GetMethod(name, Private, null, System.Type.EmptyTypes, null) ?? throw new System.MissingMethodException(o.GetType().Name, name);
        m.Invoke(o, null);
    }
    void Fail(string what) { failures++; GD.Print("action tooltip busy: FAIL " + what); }
    void Finish(string what)
    {
        GD.Print("action tooltip busy: " + (failures == 0 ? "OK " : "FAIL ") + what);
        GetTree().Quit(failures == 0 ? 0 : 1);
        SetProcess(false);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task<bool> Until(System.Func<bool> cond, int frames)
    {
        for (int i = 0; i < frames && !cond(); i++) await Frames(1);
        return cond();
    }

    bool Settled() => Field.LoadComplete && GetTree().GetFirstNodeInGroup(FieldContents.Group) is FieldContents { Portals: not null };

    async Task Row(ActionTooltipController tip, int action, string dialog, System.Action open, System.Func<UiController> controller)
    {
        int current = action;
        tip.Current = () => current;
        if (tip.Busy()) Fail($"0x{action:x}: busy before the {dialog} opened");
        open();
        bool opened = await Until(() => controller() is { IsClosed: false }, 600);
        if (!opened) { Fail($"0x{action:x}: the {dialog} did not open"); return; }
        bool busyOpen = tip.Busy();
        if (!busyOpen) Fail($"0x{action:x}: not busy while the {dialog} is open");
        current = 0x14;   // another action reads its own row, not the dialog
        if (tip.Busy()) Fail($"0x{action:x}: the talk row read busy with the {dialog} open");
        current = action;
        controller().Close();
        bool closed = await Until(() => controller() is null or { IsClosed: true }, 600);
        if (!closed) Fail($"0x{action:x}: the {dialog} did not close");
        bool busyClosed = tip.Busy();
        if (busyClosed) Fail($"0x{action:x}: busy after the {dialog} closed");
        GD.Print($"action tooltip busy: 0x{action:x} {dialog}: busy open {busyOpen}, busy closed {busyClosed}");
        await Frames(5);
    }

    async Task Run()
    {
        var tip = hud.ActionTooltip;
        if (tip == null) { Fail("no action tooltip"); Finish("no tooltip"); return; }
        tip.HasPlayer = () => true;
        tip.Talking = () => false;
        await Row(tip, 0x10, "image upload dialog", () => Call(hud, "OpenUploadDialog"), () => Get(hud, "uploadDialog") as UiController);
        await Row(tip, 0xe, "fitting doll window", () => hud.OpenFittingDoll(1, _ => null), () => Get(hud, "fittingDoll") as UiController);
        await Row(tip, 0x13, "dungeon room window", () => Call(hud, "ToggleDungeonRoom"), () => Get(hud, "dungeonRoom") as UiController);
        Finish("the upload, fitting doll and dungeon room rows read their dialogs");
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 300_000) { Fail("timed out"); Finish("timed out"); return; }
        if (started || GetTree().CurrentScene is not HudScene h || !Settled()) return;
        if (++wait < 40) return;
        hud = h; started = true;
        _ = Run();
    }
}
