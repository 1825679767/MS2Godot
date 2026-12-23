using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// The fog effects on a field (res://tests/fog_effect.tscn): it opens field.tscn, waits for the load and runs its steps, each a
/// trigger event of an effect object as the server sends it, then checks the depth fog the field shows (Field.FogNow, FogShown).
/// Args after `--`: the field's own (--field XBLOCK, --spawn x,y,z, --no-npcs); --dir SHOTDIR for a picture after each step;
/// --eye x,y,z and --look x,y,z (the camera and its direction in the client's units; without them the field's camera);
/// --steps "name:key=value,key=value;name2:..." with the keys:
/// <list type="bullet">
/// <item>off, on: the TriggerObjectIDs that are set, the off ones first (a "+" between two)</item>
/// <item>telescope: a telescope's depth and height fog is set (TelescopeView's SetFogRange and SetFogEffect)</item>
/// <item>again: the own FieldAddUser comes once more on this field (LiveSession.TryBindPlayer), last of the three</item>
/// <item>t: the seconds it runs then (0)</item>
/// <item>want: NEAR/FAR/RRGGBB the fog must be at the end, own for the field's own, or mid for one strictly between the fog
/// before the step and the end of the effect that runs; own asks for the field's own height fog too</item>
/// </list>
/// and --paths EFFECT: that effect also plays as a region skill's and as a combat effect, each from the field's own fog.
/// While the path tracer draws the field the environment's fog stays off (the traced picture draws the fog itself), and turning
/// it off brings that back. Quits with 0 when all holds, 1 when not, 2 when the field does not load in time.
/// </summary>
public partial class FogEffectCheck : Node
{
    const int LoadFrames = 60 * 300;
    readonly List<(string Name, Dictionary<string, string> Set)> steps = new();
    readonly List<string> fails = new();
    string dir, paths;
    Vector3? eye;
    Vector3 look = Vector3.Forward;
    double clock;
    Field field;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        ProcessPriority = 1000;   // after the field's own frame
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--dir") dir = args[i + 1];
            if (args[i] == "--paths") paths = args[i + 1];
            if (args[i] == "--eye") eye = Point(args[i + 1]);
            if (args[i] == "--look") look = Point(args[i + 1]).Normalized();
            if (args[i] == "--steps")
                foreach (var s in args[i + 1].Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    var p = s.Split(':', 2);
                    steps.Add((p[0], (p.Length > 1 ? p[1] : "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(kv => kv.Split('=', 2)).ToDictionary(kv => kv[0], kv => kv[^1])));
                }
        }
        if (dir != null) DirAccess.MakeDirRecursiveAbsolute(dir = ProjectSettings.GlobalizePath(dir));
        CallDeferred(MethodName.Move);
    }

    static float Number(string s) => float.Parse(s, CultureInfo.InvariantCulture);
    static Vector3 Point(string s)
    {
        var v = s.Split(',').Select(Number).ToArray();
        return FieldBuilder.ToGodotPoint(new Vec3(v[0], v[1], v[2]));
    }

    public override void _Process(double delta)
    {
        clock += delta;
        if (field is { PathTraced: true } && Env().FogEnabled && !fails.Contains(TracedFog)) fails.Add(TracedFog);
    }
    const string TracedFog = "the environment's fog is on while the field is path traced";

    Godot.Environment Env() => field.GetWorld3D().Environment;

    async void Move()
    {
        var tree = GetTree();
        GetParent().RemoveChild(this);
        tree.Root.AddChild(this);
        tree.ChangeSceneToFile("res://field.tscn");
        int code = 2;
        try { code = await Run(tree); }
        catch (Exception e) { GD.PrintErr("fog effect: FAIL " + e); }
        foreach (var f in fails) GD.Print("fog effect: FAIL " + f);
        GD.Print($"fog effect: {(code == 0 ? "ok" : "FAIL")}");
        tree.Quit(code);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Wait(double seconds) { double end = clock + seconds; while (clock < end) await Frames(1); }

    static FogState Own(Field f) => new(f.LoadedFog.FogNear, f.LoadedFog.FogFar, f.LoadedFog.FogColor);
    static string Text(FogState s) => string.Create(CultureInfo.InvariantCulture, $"{s.Near:0.#}/{s.Far:0.#}/{s.Color & 0xffffff:x6}");

    /// <summary>The trigger event packet of an effect object: type 3, its id, on, a byte and an int.</summary>
    static byte[] Event(int id, bool on)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(TriggerObjects.Update);
        w.Write(id); w.Write(on); w.Write((byte)0); w.Write(3);
        return ms.ToArray();
    }

    async Task<int> Run(SceneTree tree)
    {
        for (int i = 0; !(Field.LoadComplete && tree.CurrentScene is Field); i++)
        {
            if (i > LoadFrames) { GD.PrintErr("fog effect: FAIL the field did not load"); return 2; }
            await Frames(1);
        }
        field = (Field)tree.CurrentScene;
        await Frames(30);
        var fx = field.FindChild("RegionSkills", true, false) as RegionSkills;
        if (fx?.Fog == null) { fails.Add("the field's effect service has no fog"); return 1; }
        var own = Own(field);
        ownHeightFog = HeightFog();
        GD.Print($"fog effect: own fog {Text(own)}, on {field.LoadedFog.Fog}, shown {field.FogShown.Split(' ')[0]}, day and night {field.DayNightActive}, path traced {field.PathTraced}");
        Camera3D cam = null;
        if (dir != null && eye is { } at)
        {
            field.AddChild(cam = new Camera3D { Fov = tree.Root.GetCamera3D().Fov, Near = tree.Root.GetCamera3D().Near, Far = tree.Root.GetCamera3D().Far });
            cam.LookAtFromPosition(at, at + look * 100, Vector3.Up);
            cam.MakeCurrent();
        }
        foreach (var (name, set) in steps)
        {
            var before = field.FogNow;
            foreach (bool on in new[] { false, true })
                foreach (var id in set.TryGetValue(on ? "on" : "off", out var ids) ? ids.Split('+') : [])
                    if (field.Triggers.Apply(new Maple2.PacketLib.Tools.ByteReader(Event(int.Parse(id), on))) != 1) fails.Add($"{name}: no effect object {id}");
            if (set.ContainsKey("telescope"))
            {
                field.SetFogRange(true, 300, 900, 0xff102030);
                field.SetFogEffect(true, field.LoadedFog.HeightFogColor, 800, -200, 70);
                if (HeightFog() == ownHeightFog) fails.Add($"{name}: the telescope's height fog is the field's own");
            }
            if (set.ContainsKey("again")) AddAgain();
            await Wait(set.TryGetValue("t", out var t) ? Number(t) : 0.05);
            Check(name, set.TryGetValue("want", out var want) ? want : null, before, own, fx.Fog.Count);
            if (dir != null) await Shot(name);
        }
        if (paths != null) await Paths(fx, own);
        if (field.PathTraced)
        {
            field.PtSet(false);
            await Frames(2);
            if (Env().FogEnabled != field.LoadedFog.Fog) fails.Add("the environment's fog did not come back after the path tracer");
        }
        return fails.Count == 0 ? 0 : 1;
    }

    string ownHeightFog;
    /// <summary>The height fog globals and their colour (<see cref="Field.FogShown"/> after the depth fog's).</summary>
    string HeightFog() => field.FogShown[(field.FogShown.IndexOf(')') + 2)..];

    LiveSession session;
    /// <summary>The own FieldAddUser on the field the player is in already: a session bound to this field and its player.</summary>
    void AddAgain()
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var t = typeof(LiveSession);
        if (session == null)
        {
            var player = (Player)GetTree().Root.FindChild("Player", true, false);
            player.Live = true;
            AddChild(session = new LiveSession { ProcessMode = ProcessModeEnum.Disabled });
            ((System.Threading.CancellationTokenSource)t.GetField("exitCts", Any).GetValue(session)).Cancel();
            t.GetField("player", Any).SetValue(session, player);
            t.GetField("triggerField", Any).SetValue(session, field);
        }
        t.GetField("bindPending", Any).SetValue(session, true);
        t.GetMethod("TryBindPlayer", Any).Invoke(session, null);
    }

    void Check(string name, string want, FogState before, FogState own, int running)
    {
        var now = field.FogNow;
        bool ok = want switch
        {
            null => true,
            "own" => now == own && HeightFog() == ownHeightFog,
            "mid" => running > 0 && now != before && now.Far != before.Far,
            _ => Text(now) == want && running == 0,
        };
        // the shaders' switch follows the field: off where its mapxblock has no fog
        bool shownOn = field.FogShown.Split(' ')[0].Split(',')[2] == "0";
        if (shownOn != field.LoadedFog.Fog) { ok = false; fails.Add($"{name}: the shaders' fog is {(shownOn ? "on" : "off")}"); }
        GD.Print($"fog effect {name}: {Text(before)} -> {Text(now)}, {running} running, shown {field.FogShown.Split(' ')[0]}, height fog {HeightFog()}, environment {Env().FogEnabled} {Env().FogDepthBegin:0.#} {Env().FogDepthEnd:0.#}: {(ok ? "ok" : "FAIL want " + want)}");
        if (!ok) fails.Add($"{name}: fog {Text(now)}, want {want}");
    }

    /// <summary>The other part loops that can meet a fog part: a region skill's effect and a combat effect.</summary>
    async Task Paths(RegionSkills fx, FogState own)
    {
        var packs = Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir);
        var part = EffectTable.For(packs).Get(paths)?.FirstOrDefault(p => p.Fog != null);
        if (part == null) { fails.Add($"{paths} has no fog part"); return; }
        var combat = new CombatLayer(packs, new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs), EffectTable.For(packs), field) { FogOf = () => fx.Fog };
        foreach (var (name, play) in new (string, Action)[]
                 {
                     ("region skill", () => fx.Insert(paths, new Xform(new Vec3(0, 0, 0), new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }, 1), false, 0)),
                     ("combat effect", () => combat.PlayEffect(paths, Vector3.Zero, 0f, 0)),
                 })
        {
            field.ApplyFieldFog();
            if (field.FogNow != own) fails.Add($"{name}: the field's own fog did not come back");
            play();
            if (fx.Fog.Count != 1) fails.Add($"{name}: {fx.Fog.Count} fog effects run");
            await Wait(part.Duration + 0.2);
            Check(name, Text(part.Fog.State), own, own, fx.Fog.Count);
        }
        field.ApplyFieldFog();
    }

    async Task Shot(string name)
    {
        await Frames(field.PathTraced ? 120 : 2);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var tex = GetTree().Root.GetTexture();
        using var img = tex.GetImage();
        if (HdrOutput.Hdr2DActive) img.LinearToSrgb();
        img.SavePng($"{dir}/{name}.png");
    }
}
