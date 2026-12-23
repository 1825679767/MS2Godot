using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/screen_pass.tscn, needs a display and the game data) of the full-screen effects (monochrome, radial blur,
/// gaussian blur, post shimmer) on the drawn picture:
/// - a still 3D picture is drawn, each effect is started on it and the result compared with the client's pixel shader worked out
///   here on the picture before it, at full size and at half size with FSR, with 2D in gamma and in linear (HDR 2D) space;
/// - an interface rectangle over it keeps its colour, and the picture is the one before again once the effect has ended;
/// - with none running there is no node and no extra draw; a running one allocates nothing per frame;
/// - every effect xml of the data with such a part starts it for the own player and not for another one, ends it on its stop and
///   leaves with the field; every area effect plays all its screen parts, a new one takes the place of the one before.
/// Quits with 0 when all hold, else 1. <c>-- --shots &lt;dir&gt;</c> writes the pictures; <c>-- --cost</c> prints the graphics time
/// and the texture memory of none to four passes at two window sizes instead.
/// </summary>
public partial class ScreenPassCheck : Node
{
    readonly List<string> fails = new();
    RegionSkills service;
    PackSet packs;
    ColorRect ui;

    public override async void _Ready()
    {
        try { await Check(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        foreach (var f in fails) GD.PrintErr("screen pass: FAIL " + f);
        GD.Print($"screen pass: {(fails.Count == 0 ? "ok" : $"FAIL {fails.Count}")}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static EffectPart Part(int kind, string attrs) => new()
    {
        TypeId = kind, Loop = true,
        ScreenPass = EffectScreenPassParam.Read(kind, System.Xml.Linq.XElement.Parse("<effect " + attrs + " loop=\"true\"/>")),
    };

    async Task Check()
    {
        packs = PackSet.Shared(Settings.DataDir);
        AddChild(service = new RegionSkills(packs, new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs)));
        if (ScreenEffects.Current == null) fails.Add("the field's effects are not the running ones");
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--cost") >= 0) { Scene3D(); await Cost(); return; }
        Data();
        if (DisplayServer.GetName() == "headless") { GD.Print("screen pass: no display, the drawn picture is not checked"); return; }
        Scene3D();
        foreach (bool hdr in new[] { false, true })
            foreach (float scale in new[] { 1f, 0.5f })
            {
                var root = GetTree().Root;
                root.UseHdr2D = hdr;
                HdrOutput.Apply(root);
                if (HdrOutput.Hdr2DActive != hdr) { fails.Add($"HDR 2D {hdr} was not set"); continue; }
                root.Scaling3DMode = scale < 1 ? Viewport.Scaling3DModeEnum.Fsr : Viewport.Scaling3DModeEnum.Bilinear;
                root.Scaling3DScale = scale;
                await Pictures($"{(hdr ? "hdr" : "sdr")}_{scale * 100:0}");
            }
    }

    /// <summary>A still 3D picture with edges in both directions and all colours, and an interface rectangle on canvas layer 1.</summary>
    void Scene3D()
    {
        const int w = 320, h = 180;
        var img = Image.CreateEmpty(w, h, false, Image.Format.Rgb8);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                bool odd = (x / 16 + y / 16) % 2 == 1;
                img.SetPixel(x, y, odd ? new Color(x / (float)w, y / (float)h, 0.25f) : new Color(0.15f, 1f - x / (float)w, 0.9f * y / h));
            }
        var mat = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoTexture = ImageTexture.CreateFromImage(img) };
        AddChild(new MeshInstance3D { Mesh = new QuadMesh { Size = new Vector2(16, 9), Material = mat }, Position = new Vector3(0, 0, -5) });
        AddChild(new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = 9, Current = true });
        var layer = new CanvasLayer { Layer = 1 };
        layer.AddChild(ui = new ColorRect { Color = new Color(1f, 0.2f, 0.1f), Position = new Vector2(20, 20), Size = new Vector2(80, 40) });
        AddChild(layer);
    }

    /// <summary>The root viewport's graphics time (the least and the median over eight rounds of all sets, so other work on the
    /// graphics card meets every set alike) and the texture memory with none to four passes, and the memory once they have ended.</summary>
    async Task Cost()
    {
        var root = GetTree().Root;
        var view = root.GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(view, true);
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        const int M = EffectSkipTable.TypeMonochrome, R = EffectSkipTable.TypeRadialBlur, G = EffectSkipTable.TypeGaussianBlur, S = EffectSkipTable.TypePostShimmer;
        string Attrs(int kind) => kind switch { M => "saturationMax=\"0.5\"", R => "distMax=\"1\"", G => "offsetMax=\"1\"", _ => "blendingMax=\"0.3\"" };
        int[][] sets = { Array.Empty<int>(), new[] { M }, new[] { R }, new[] { G }, new[] { S }, new[] { M, S }, new[] { M, R, S }, new[] { M, R, G, S } };
        double Memory() => RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TextureMemUsed) / 1048576;
        foreach (bool hdr in new[] { false, true })
            foreach (var size in new[] { new Vector2I(1920, 1080), new Vector2I(3440, 1440) })
            {
                root.UseHdr2D = hdr;
                HdrOutput.Apply(root);
                root.Size = size;
                await Frames(10);
                using (var tex = root.GetTexture())
                using (var img = tex.GetImage())
                    if (img.GetSize() != size) fails.Add($"the picture is {img.GetSize()}, not {size}");
                double memory = Memory(), held = 0;
                var times = sets.Select(_ => new List<double>()).ToArray();
                for (int round = 0; round < 8; round++)
                    for (int s = 0; s < sets.Length; s++)
                    {
                        foreach (int k in sets[s]) ScreenEffects.Current.Play(Part(k, Attrs(k)), EffectOwner.OfKind(1), kept: true);
                        await Frames(4);   // the measured time is some frames old
                        for (int i = 0; i < 6; i++) { await Frames(1); times[s].Add(RenderingServer.ViewportGetMeasuredRenderTimeGpu(view)); }
                        held = Math.Max(held, Memory() - memory);
                        foreach (int k in sets[s]) (ScreenEffects.Current.Running(k) as ScreenPassNode)?.RequestEnd();
                        await Frames(1);
                    }
                foreach (var t in times) t.Sort();
                for (int s = 0; s < sets.Length; s++)
                    GD.Print($"screen pass cost: {(hdr ? "hdr" : "sdr")} {size.X}x{size.Y} [{Names(sets[s])}]: least {times[s][0]:0.000} ms ({times[s][0] - times[0][0]:+0.000;-0.000}), "
                        + $"median {times[s][times[s].Count / 2]:0.000} ms ({times[s][times[s].Count / 2] - times[0][times[0].Count / 2]:+0.000;-0.000})");
                await Frames(10);
                GD.Print($"screen pass cost: {(hdr ? "hdr" : "sdr")} {size.X}x{size.Y}: texture memory {held:+0.0} MB with passes, {Memory() - memory:+0.0;-0.0;0} MB after them");
            }
    }

    async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    /// <summary>The drawn screen in gamma space, 3 floats a pixel.</summary>
    async Task<(float[] P, int W, int H, double Draws)> Shot(string name)
    {
        await Frames(4);
        using var tex = GetViewport().GetTexture();
        using var img = tex.GetImage();
        double draws = RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame);
        img.Convert(Image.Format.Rgbaf);
        var raw = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(img.GetData());
        int w = img.GetWidth(), h = img.GetHeight();
        var p = new float[w * h * 3];
        bool lin = HdrOutput.Hdr2DActive;
        for (int i = 0; i < w * h; i++)
            for (int c = 0; c < 3; c++)
            {
                float v = raw[i * 4 + c];
                p[i * 3 + c] = !lin ? v : v <= 0.0031308f ? v * 12.92f : 1.055f * MathF.Pow(v, 1 / 2.4f) - 0.055f;
            }
        var args = OS.GetCmdlineUserArgs();
        int at = Array.IndexOf(args, "--shots");
        if (at >= 0 && at + 1 < args.Length && !lin) { img.Convert(Image.Format.Rgb8); img.SavePng($"{args[at + 1]}/{name}.png"); }
        return (p, w, h, draws);
    }

    static float At(float[] p, int w, int h, int x, int y, int c) => p[(Math.Clamp(y, 0, h - 1) * w + Math.Clamp(x, 0, w - 1)) * 3 + c];
    static float Point(float[] p, int w, int h, float u, float v, int c) => At(p, w, h, (int)MathF.Floor(u * w), (int)MathF.Floor(v * h), c);

    static float Linear(float[] p, int w, int h, float u, float v, int c)
    {
        float x = u * w - 0.5f, y = v * h - 0.5f;
        int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
        float fx = x - x0, fy = y - y0;
        return Mathf.Lerp(Mathf.Lerp(At(p, w, h, x0, y0, c), At(p, w, h, x0 + 1, y0, c), fx),
            Mathf.Lerp(At(p, w, h, x0, y0 + 1, c), At(p, w, h, x0 + 1, y0 + 1, c), fx), fy);
    }

    async Task Pictures(string tag)
    {
        ui.Visible = false;
        var before = await Shot($"{tag}_before");
        float[] src = before.P;
        int w = before.W, h = before.H;
        float[] taps = { -0.08f, -0.05f, -0.03f, -0.02f, -0.01f, 0.01f, 0.02f, 0.03f, 0.05f, 0.08f };
        float[] weights = { 0.05f, 0.09f, 0.13f, 0.15f, 0.16f, 0.15f, 0.13f, 0.09f, 0.05f };
        using var shimmerTex = ScreenMaskEffectNode.PictureOf(packs, "shimmer.tga").GetImage();
        int sw = shimmerTex.GetWidth(), sh = shimmerTex.GetHeight();
        float[] acrossOnly = null;

        float[] Across(float spacing)
        {
            var o = new float[src.Length];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    for (int c = 0; c < 3; c++)
                    {
                        float s = 0;
                        for (int i = 0; i < 9; i++) s += At(src, w, h, (int)MathF.Floor(x + 0.5f + (i - 4) * spacing), y, c) * weights[i];
                        o[(y * w + x) * 3 + c] = s;
                    }
            return o;
        }

        var cases = new (string Name, EffectPart Part, Func<int, int, int, float> Want)[]
        {
            ("monochrome", Part(EffectSkipTable.TypeMonochrome, "saturationMax=\"0.3\""), (x, y, c) =>
            {
                float mean = (At(src, w, h, x, y, 0) + At(src, w, h, x, y, 1) + At(src, w, h, x, y, 2)) / 3f;
                return At(src, w, h, x, y, c) * 0.3f + mean * 0.7f;
            }),
            ("monochrome_below0", Part(EffectSkipTable.TypeMonochrome, "saturationMax=\"-0.1\""), (x, y, c) =>
            {
                float mean = (At(src, w, h, x, y, 0) + At(src, w, h, x, y, 1) + At(src, w, h, x, y, 2)) / 3f;
                return At(src, w, h, x, y, c) * -0.1f + mean * 1.1f;
            }),
            ("radial", Part(EffectSkipTable.TypeRadialBlur, "distMax=\"0.5\""), (x, y, c) =>
            {
                float u = (x + 0.5f) / w, v = (y + 0.5f) / h, dx = 0.5f - u, dy = 0.5f - v, d = MathF.Sqrt(dx * dx + dy * dy);
                float own = At(src, w, h, x, y, c), sum = own;
                foreach (float t in taps) sum += Linear(src, w, h, u + dx / d * 0.5f * t, v + dy / d * 0.5f * t, c);
                return Mathf.Lerp(own, sum / 11f, Math.Clamp(d * 2.2f, 0f, 1f));
            }),
            ("gaussian", Part(EffectSkipTable.TypeGaussianBlur, "offsetMax=\"2\""), (x, y, c) =>
            {
                acrossOnly ??= Across(2f);
                float s = 0, down = 2f * h / w;
                for (int i = 0; i < 9; i++) s += At(acrossOnly, w, h, x, (int)MathF.Floor(y + 0.5f + (i - 4) * down), c) * weights[i];
                return s;
            }),
            ("shimmer", Part(EffectSkipTable.TypePostShimmer, "blendingMax=\"0.6\""), (x, y, c) =>
            {
                float u = (x + 0.5f) / w, v = (y + 0.5f) / h;
                var t = shimmerTex.GetPixel(Math.Clamp((int)(u * sw), 0, sw - 1), Math.Clamp((int)(v * sh), 0, sh - 1));
                return Math.Min(Point(src, w, h, u + t.R * 0.006f, v + t.G * 0.006f, c) * (1 + t.B * 0.6f), 1f);
            }),
        };
        foreach (var (name, part, want) in cases)
        {
            ui.Visible = false;
            var node = service.GetChildCount();
            var pass = ScreenEffects.Current.Play(part, EffectOwner.OfKind(1), kept: true) as ScreenPassNode;
            if (pass == null) { fails.Add($"{tag} {name}: not started"); continue; }
            var on = await Shot($"{tag}_{name}");
            int off = 0, seen = 0, changed = 0;
            float worst = 0;
            for (int y = 3; y < h; y += 7)
                for (int x = 2; x < w; x += 5)
                {
                    bool bad = false, diff = false;
                    for (int c = 0; c < 3; c++)
                    {
                        float got = At(on.P, w, h, x, y, c), e = MathF.Abs(got - Math.Clamp(want(x, y, c), 0f, 1f));
                        worst = Math.Max(worst, e);
                        if (e > 4 / 255f) bad = true;
                        if (MathF.Abs(got - At(src, w, h, x, y, c)) > 4 / 255f) diff = true;
                    }
                    seen++;
                    if (bad) off++;
                    if (diff) changed++;
                }
            GD.Print($"screen pass: {tag} {name}: {off} of {seen} pixels off the client's sums (worst {worst * 255:0.0} / 255), {changed} changed by it, draws {before.Draws} -> {on.Draws}");
            // a point sample on the edge between two texels may round to either side
            if (off > seen / 100) fails.Add($"{tag} {name}: {off} of {seen} pixels are not the client's");
            if (changed < seen / 20) fails.Add($"{tag} {name}: the picture is not changed");
            if (on.Draws <= before.Draws) fails.Add($"{tag} {name}: no draw");

            ui.Visible = true;
            var withUi = await Shot($"{tag}_{name}_ui");
            float r = At(withUi.P, w, h, 60, 40, 0), g = At(withUi.P, w, h, 60, 40, 1), b = At(withUi.P, w, h, 60, 40, 2);
            if (MathF.Abs(r - 1f) > 2 / 255f || MathF.Abs(g - 0.2f) > 2 / 255f || MathF.Abs(b - 0.1f) > 2 / 255f) fails.Add($"{tag} {name}: the interface is changed to {r:0.00} {g:0.00} {b:0.00}");
            ui.Visible = false;

            long least = long.MaxValue;
            for (int round = 0; round < 4 && least != 0; round++)
            {
                long a = GC.GetAllocatedBytesForCurrentThread();
                for (int f = 0; f < 100; f++) pass._Process(1 / 60.0);
                least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - a);
            }
            if (least != 0) fails.Add($"{tag} {name}: {least} B in 100 frames");

            pass.RequestEnd();
            var after = await Shot($"{tag}_{name}_after");
            if (service.GetChildCount() != node) fails.Add($"{tag} {name}: a node is left");
            if (after.Draws != before.Draws) fails.Add($"{tag} {name}: {after.Draws} draws after its end, {before.Draws} before");
            float left = 0;
            for (int i = 0; i < src.Length; i += 13) left = Math.Max(left, MathF.Abs(src[i] - after.P[i]));
            if (left > 1.5f / 255) fails.Add($"{tag} {name}: the picture is not the one before after its end ({left * 255:0.0} / 255)");
        }
    }

    static readonly int[] AllKinds = { EffectSkipTable.TypeMonochrome, EffectSkipTable.TypeRadialBlur, EffectSkipTable.TypeScreenMasking, EffectSkipTable.TypeGaussianBlur, EffectSkipTable.TypePostShimmer };

    static string Names(IEnumerable<int> kinds) => string.Join(" ", kinds.OrderBy(k => k));
    IEnumerable<int> Running() => AllKinds.Where(k => ScreenEffects.Current.Running(k) != null);

    void Step(double seconds)
    {
        for (double t = 0; t < seconds; t += 0.05)
            foreach (int k in AllKinds) ScreenEffects.Current.Running(k)?._Process(0.05);
    }

    /// <summary>A looping screen part of an effect nobody keeps the id of (a hit, a cast, an insert) could never be stopped: it is
    /// not made, by any of the three ways to play one, and what runs in its place stays.</summary>
    void Loops(Net.CombatLayer combat, EffectTable table, Node3D actor)
    {
        const string Huge = "BG/Common/Eff_Blunt_Hit_Huge.xml", Break = "BG/Common/ScreenMask/Eff_CameraMasking_SkillBreak.xml", Rain = "BG/Weather/Eff_Rain.xml";
        foreach (var file in new[] { Huge, Break })
        {
            if (table.Get(file)?.Any(p => p.Post is { Loop: true }) != true) { fails.Add($"{file}: no looping screen part"); continue; }
            combat.PlayEffectOn(file, actor, 1);
            Step(6);
            if (Running().Any()) fails.Add($"{file} as a hit's effect: {Names(Running())} never ends");
            Clear();
            service.Insert(file, Ms2.Formats.Model.Xform.Identity, true, 0, 1);
            Step(6);
            if (Running().Any()) fails.Add($"{file} as an insert: {Names(Running())} never ends");
            Clear();
        }
        int rain = service.Spawn(Rain, Ms2.Formats.Model.Xform.Identity, false, 0);
        Step(0.5);
        var on = ScreenEffects.Current.Running(EffectSkipTable.TypeMonochrome);
        service.Release(service.SpawnOn(Break, actor, 1, noCull: true));
        if (Names(Running()) != Names(new[] { EffectSkipTable.TypeMonochrome }) || ScreenEffects.Current.Running(EffectSkipTable.TypeMonochrome) != on)
            fails.Add($"an insert with a loop takes the rain's grey away (runs {Names(Running())})");
        Step(1);
        if (on is not ScreenPassNode { Drawing: true }) fails.Add("the rain's grey does not run on after the insert");
        service.FadeOut(rain, 0);
        Step(1);
        if (Running().Any()) fails.Add($"after the rain's end {Names(Running())} is on");
    }

    void Clear()
    {
        foreach (int k in AllKinds) ScreenEffects.Current.Running(k)?.QueueFree();
    }

    /// <summary>A new effect of a kind that runs: the picture before stays until the new one starts, so no unchanged frame shows
    /// between them; an end asked for in between leaves nothing. A pass that changes nothing is not drawn.</summary>
    void Replacing()
    {
        ScreenPassNode Start(string attrs) => ScreenEffects.Current.Play(Part(EffectSkipTable.TypeMonochrome, attrs), EffectOwner.OfKind(1), kept: true) as ScreenPassNode;
        static bool Shown(ScreenPassNode n) => IsInstanceValid(n) && !n.IsQueuedForDeletion() && n.Drawing;
        var a = Start("saturationMax=\"0.3\"");
        Step(0.1);
        var b = Start("saturationMax=\"0.5\" startDelay=\"0.4\"");
        if (!Shown(a)) fails.Add("the grey before goes at once, the new one starts 0.4 s later");
        ScreenEffects.RequestEnd(a);
        Step(0.2);
        if (!Shown(a) || Shown(b)) fails.Add($"in the start delay: the one before {Shown(a)}, the new one {Shown(b)}");
        var c = Start("saturationMax=\"0.6\" startDelay=\"0.4\"");   // takes the place of one that waits
        Step(0.2);
        if (!Shown(a) || Shown(c)) fails.Add($"in the second start delay: the first {Shown(a)}, the new one {Shown(c)}");
        Step(0.4);
        if (Shown(a) || Shown(b) || !Shown(c)) fails.Add($"after the start delay: {Shown(a)} {Shown(b)} {Shown(c)}, only the last one should show");
        var d = Start("saturationMax=\"0.5\" startDelay=\"0.4\"");
        ScreenEffects.RequestEnd(d);
        if (Shown(c) || Running().Any()) fails.Add("a grey stays after the end of one that had not started");

        foreach (int kind in ScreenPassNode.Kinds)
        {
            string name = kind == EffectSkipTable.TypeMonochrome ? "saturation" : kind == EffectSkipTable.TypeRadialBlur ? "dist" : kind == EffectSkipTable.TypeGaussianBlur ? "offset" : "blending";
            string none = kind == EffectSkipTable.TypeMonochrome ? "1" : "0", some = "0.5";
            var n = ScreenEffects.Current.Play(Part(kind, $"{name}Min=\"{none}\" {name}Max=\"{some}\" useFade=\"true\" fadeStartDuration=\"1\""), EffectOwner.OfKind(1), kept: true) as ScreenPassNode;
            n._Process(0.05);
            if (n.Drawing) fails.Add($"kind {kind}: the first frame of its fade changes nothing and is drawn");
            Step(0.5);
            if (!n.Drawing) fails.Add($"kind {kind}: not drawn in its fade");
            n.QueueFree();
        }
    }

    void Data()
    {
        var actor = new Node3D();
        AddChild(actor);
        var table = new EffectTable(packs);
        int files = 0;
        foreach (var entry in packs.List("Xml"))
        {
            if (!entry.StartsWith("effect/", StringComparison.OrdinalIgnoreCase) || !entry.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) continue;
            var file = entry["effect/".Length..];
            if (table.Get(file) is not { } parts || !parts.Any(p => p.ScreenPass != null)) continue;
            files++;
            var want = parts.Where(p => p.Post != null).Select(p => p.TypeId).Distinct().ToList();
            int other = service.SpawnOn(file, actor, 3, noCull: true);
            if (Running().Any()) fails.Add($"{file}: another player's effect changes the own screen ({Names(Running())})");
            if (other != 0) service.FadeOut(other, 0);
            int own = service.SpawnOn(file, actor, 1, noCull: true);
            if (Names(Running()) != Names(want)) fails.Add($"{file}: runs {Names(Running())}, not {Names(want)}");
            if (own == 0) { fails.Add($"{file}: not made"); continue; }
            Step(1);
            service.FadeOut(own, 0);
            Step(4);
            if (Running().Any()) fails.Add($"{file}: {Names(Running())} still on after its stop");
        }

        // a cast's or a hit's effect, which keeps no handle: it ends by itself
        const string Cast = "CH/Skill/Berserker/Eff_Berserker_MoonSmack_Cast_02.xml";
        var combat = new Net.CombatLayer(packs, new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs), table, actor);
        combat.PlayEffectOn(Cast, actor, 3);
        if (Running().Any()) fails.Add("another player's cast changes the own screen");
        combat.PlayEffectOn(Cast, actor, 1);
        if (Names(Running()) != Names(new[] { EffectSkipTable.TypeRadialBlur })) fails.Add($"the own cast runs {Names(Running())}, not the radial blur");
        Step(2);
        if (Running().Any()) fails.Add("the cast's blur does not end by itself");

        Loops(combat, table, actor);
        Replacing();

        // the area effects: every map's and the seven weathers'
        var ids = FieldData.Document(packs).Root.Descendants().Select(e => (string)e.Attribute("mapEffectId")).Where(s => !string.IsNullOrEmpty(s)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var tables = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage);
        for (byte weather = 1; weather <= 7; weather++) ids.Add(tables.CommonResource(Ms2.Ui.Hud.FieldProperties.WeatherEffectKey(weather)));
        int screens = 0;
        foreach (var id in ids)
        {
            var want = (table.Get(id) ?? new List<EffectPart>()).Where(p => p.Post != null).Select(p => p.TypeId).Distinct().ToList();
            service.PlayAreaEffect(id);
            Step(4);   // the one before has faded out
            if (Names(Running()) != Names(want)) fails.Add($"area effect {id}: runs {Names(Running())}, not {Names(want)}");
            if (want.Count > 0) screens++;
        }
        service.PlayAreaEffect(null);
        Step(4);
        if (Running().Any()) fails.Add("an area effect stays after its end");
        GD.Print($"screen pass: {files} effect files run and ended, {ids.Count} area effects, {screens} with a screen part");
        if (files < 20 || screens < 6) fails.Add("the data's effects are not found");

        // the field goes: the running effects go with it, and the next field's stay the running ones
        service.PlayAreaEffect(ids.First(i => table.Get(i)?.Any(p => p.ScreenPass != null) == true));
        var node = Running().Select(k => ScreenEffects.Current.Running(k)).First();
        var gone = service;
        AddChild(service = new RegionSkills(packs, new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs)));
        var now = ScreenEffects.Current;
        gone.Free();
        if (IsInstanceValid(node)) fails.Add("an effect outlives its field");
        if (ScreenEffects.Current != now || now == null) fails.Add("the next field's effects are not the running ones");
        if (Running().Any()) fails.Add("the next field starts with an effect of the one before");
        actor.Free();
    }
}
