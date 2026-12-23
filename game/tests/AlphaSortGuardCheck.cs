using System.Threading;
using System.Threading.Tasks;
using Godot;

namespace Ms2Godot.Tests;

/// <summary>
/// Scene check (res://tests/alpha_sort_guard.tscn, needs a real renderer): the engine's sort of the transparent draws with one
/// quad of 100 at a distance that is not a number (<see cref="AlphaSortGuard"/>). The quads move to random places each frame, and
/// eight cameras among them each sort them anew. A
/// world without the guard runs the sort off its list: the editor's engine prints "bad comparison function" there, an export dies.
/// This world is the control: without errors there the check saw nothing and fails. In a world with the guard there is none, for a
/// broken sorting offset and for a broken box (a broken transform is refused by the editor's engine and not by an export).
/// The guard costs one draw. <c>--frames N</c> per case (1000). Quits with 0 when all hold, else 1.
/// </summary>
public partial class AlphaSortGuardCheck : Node
{
    sealed partial class Errors : Logger
    {
        public int Bad;
        public override void _LogError(string function, string file, int line, string code, string rationale, bool editorNotify, int errorType,
            Godot.Collections.Array<ScriptBacktrace> scriptBacktraces)
        {
            if ((code + rationale).Contains("bad comparison function")) Interlocked.Increment(ref Bad);
        }
    }

    readonly Errors errors = new();
    readonly RandomNumberGenerator rng = new() { Seed = 249 };
    int failures, frames = 1000;

    void Check(bool ok, string what)
    {
        if (!ok) failures++;
        GD.Print("alpha sort guard: " + (ok ? "OK " : "FAIL ") + what);
    }

    async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    public override async void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--frames" && int.TryParse(args[i + 1], out int n)) frames = n;
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        Engine.MaxFps = 0;
        OS.AddLogger(errors);
        Check(GetTree().Root.GetNodeOrNull(nameof(QuitFinalizers) + "/" + nameof(AlphaSortGuard)) != null, "the main window's world has the guard");
        (int bad, int draws) = await Run(guard: false, box: false);
        // an engine with patch 0050 (docs/render-thread.md, bug 12) gives a draw with no distance one, and its sort holds by itself
        bool repaired = OS.HasFeature("finite_sort_keys");
        Check(repaired ? bad == 0 : bad > 0, $"control, no guard, an engine that {(repaired ? "repairs" : "does not repair")} the distance: the sort leaves its list {bad} times in {frames} frames of 8 cameras, {draws} draws");
        (int badOffset, int drawsOffset) = await Run(guard: true, box: false);
        Check(badOffset == 0, $"guard, a broken sorting offset: {badOffset} times");
        (int badBox, _) = await Run(guard: true, box: true);
        Check(badBox == 0, $"guard, a broken box: {badBox} times");
        Check(drawsOffset == draws + 1, $"the guard is one draw ({draws} -> {drawsOffset})");
        OS.RemoveLogger(errors);
        GD.Print(failures == 0 ? "alpha sort guard: PASS" : $"alpha sort guard: FAIL ({failures})");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    async Task<(int bad, int draws)> Run(bool guard, bool box)
    {
        var view = new SubViewport { Size = new Vector2I(16, 16), OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        AddChild(view);
        if (guard) AlphaSortGuard.Attach(view);
        // cameras that see one layer only, and not the guard's
        var cameras = new Camera3D[8];
        for (int i = 0; i < cameras.Length; i++)
        {
            var v = view;
            if (i > 0) AddChild(v = new SubViewport { Size = new Vector2I(16, 16), World3D = view.FindWorld3D(), RenderTargetUpdateMode = SubViewport.UpdateMode.Always });
            v.AddChild(cameras[i] = new Camera3D { Current = true, Fov = 170, Far = 1000, CullMask = 2 });
        }
        var mesh = new QuadMesh();
        var mat = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, AlbedoColor = new Color(1, 0, 0, 0.1f) };
        var quads = new MeshInstance3D[100];
        for (int i = 0; i < quads.Length; i++) view.AddChild(quads[i] = new MeshInstance3D { Mesh = mesh, MaterialOverride = mat, Layers = 2 });
        await Frame();
        int before = Volatile.Read(ref errors.Bad), draws = 0;
        // through the server and drawn at once: no wait for the window, so a run takes seconds
        Rid broken = quads[0].GetInstance();
        for (int f = 0; f < frames; f++)
        {
            foreach (var c in cameras)
                RenderingServer.CameraSetTransform(c.GetCameraRid(), new Transform3D(Basis.Identity, new Vector3(rng.RandfRange(-3, 3), rng.RandfRange(-3, 3), rng.RandfRange(-40, 0))));
            foreach (var q in quads)
                RenderingServer.InstanceSetTransform(q.GetInstance(), new Transform3D(Basis.Identity, new Vector3(rng.RandfRange(-3, 3), rng.RandfRange(-3, 3), rng.RandfRange(-60, -8))));
            RenderingServer.InstanceSetPivotData(broken, 0, true);
            RenderingServer.InstanceSetCustomAabb(broken, default);
            broken = quads[rng.RandiRange(0, quads.Length - 1)].GetInstance();
            if (box) RenderingServer.InstanceSetCustomAabb(broken, new Aabb(new Vector3(float.NaN, 0, 0), Vector3.One));
            else RenderingServer.InstanceSetPivotData(broken, float.NaN, true);
            RenderingServer.ForceDraw(false);
        }
        // every quad in front of the first camera, for the count
        RenderingServer.CameraSetTransform(cameras[0].GetCameraRid(), Transform3D.Identity);
        await Frame(); await Frame();
        draws = RenderingServer.ViewportGetRenderInfo(view.GetViewportRid(), RenderingServer.ViewportRenderInfoType.Visible, RenderingServer.ViewportRenderInfo.DrawCallsInFrame);
        foreach (var c in cameras) c.GetParent().QueueFree();
        await Frame();
        return (Volatile.Read(ref errors.Bad) - before, draws);
    }
}
