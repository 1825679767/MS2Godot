using System.Reflection;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// The kill counter and the cast bar drawn natively beside the movies' (res://tests/kill_cast_look.tscn): the offline HUD gets the same
/// kills and casts in both modes, stepped by one clock, and every case is compared in the same frame: arriving, standing, leaving, at
/// several window, interface and text sizes and with the readable font. The loops of the cast bar's light run at each form's own time:
/// the movie's are run on until they stand as ours do. <c>-- --out DIR</c> gets a picture per case (the movie's, ours, the difference).
/// Quits with 1 when more than <c>--allow N</c> pixels (60) of a case differ clearly, when an edge of what is drawn stands more than a
/// pixel off, when a switch loses a combo or a cast or its place among the display's parts, or when a still part keeps running
/// (<c>--only a,b</c>: cases whose name starts so). <c>--cost</c> compares no pictures: it writes what a fight and a rest cost the
/// main thread in both forms, and is 1 when ours allocates at rest or costs more than the movies.
/// </summary>
public partial class KillCastLookCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new KillCastLookDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class KillCastLookDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const long Self = 1;
    const double Frame = 1000.0 / 60;
    static readonly Color Back = new(0.45f, 0.55f, 0.4f);
    readonly ulong startMs = Time.GetTicksMsec();
    HudScene hud;
    double tick = 1_000_000;
    int wait, failures;
    bool started, begun;
    readonly (double X, double Y)[] placed = new (double, double)[2];     // the movie's and ours, on the stage

    static object Get(object o, string name) => o.GetType().GetField(name, Private)?.GetValue(o);
    static string Arg(string name)
    {
        var a = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(a, name);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }
    static bool Asked(string name) => Arg("--only") is not { } only || only.Split(',').Any(name.StartsWith);

    static void Say(string s) => GD.Print("kill and cast look: " + s);
    void Fail(string what) { failures++; Say("FAIL " + what); }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 1_500_000) { Fail("timed out"); GetTree().Quit(1); SetProcess(false); return; }
        if (started || GetTree().CurrentScene is not HudScene h || !Field.LoadComplete || ++wait < 30) return;
        hud = h;
        started = true;
        _ = Guarded();
    }

    async Task Guarded()
    {
        try { await Run(); }
        catch (Exception e) { Fail(e.ToString()); }
        Say($"{(failures == 0 ? "PASS" : "FAIL")} ({failures} failure(s))");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    MovieDialog KillDialog => (MovieDialog)Get(hud, "killCount");
    MovieDialog CastDialog => (MovieDialog)Get(hud, "castingBar");

    void Mode(bool classic)
    {
        Settings.OriginalInventory = classic;
        hud.GetType().GetMethod("ShowNativeParts", Private).Invoke(hud, null);
        if ((hud.KillCount.PartHost == null) != classic || (hud.CastingBar.PartHost == null) != classic) Fail($"the mode did not change (original {classic})");
        foreach (var d in new[] { KillDialog, CastDialog })
        {
            d.View.AutoPlay = false;
            d.Player.Clock = () => tick;
        }
    }

    /// <summary>What the game starts in a frame: a frame's time after the last picture, handled and drawn in that frame.</summary>
    void Begin(Action what)
    {
        if (!begun) tick += Frame;
        what();
        begun = true;
    }

    /// <summary>One frame of the game after another, for the controllers and for the movies; the first may have begun
    /// (<see cref="Begin"/>).</summary>
    void Step(int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            if (!begun) tick += Frame;
            begun = false;
            hud.KillCount.Process();
            hud.CastingBar.Process();
            KillDialog.Player.Advance(Frame, 1);
            CastDialog.Player.Advance(Frame, 1);
        }
    }

    /// <summary>The rest of the interface blinks and changes by itself (the start's banner, quest buttons, the map's marks).</summary>
    void Alone(MovieDialog dialog)
    {
        var way = new HashSet<Node>();
        for (Node n = dialog.View; n != null && n != hud; n = n.GetParent()) way.Add(n);
        foreach (var own in way)
            foreach (var n in own.GetParent().GetChildren())
                if (n is CanvasLayer layer) layer.Visible = way.Contains(n);
                else if (n is CanvasItem item && (item.Modulate.A > 0) != way.Contains(n)) item.Modulate = way.Contains(n) ? Colors.White : Colors.Transparent;
    }

    /// <summary>What is seen round a part's room.</summary>
    const float More = 70;

    /// <summary>The place of every named clip of a movie and the frame it is at (<c>--parts</c>, to find why a case differs).</summary>
    static void Parts(AsContainer c, string way)
    {
        foreach (var k in c.Children.ToArray())
        {
            if (string.IsNullOrEmpty(k.name)) continue;
            Say($"  {way}/{k.name} at {k.x:0.###},{k.y:0.###} {k.width:0.###}x{k.height:0.###} visible {k.visible} alpha {k.alpha:0.###}{(k is AsMovieClip m ? $" frame {m.currentFrame}/{m.totalFrames}" : "")}");
            if (k is AsContainer own) Parts(own, way + "/" + k.name);
        }
    }

    readonly HashSet<string> unseen = new();

    async Task<Image> Drawn(MovieDialog dialog, RectD room, int frames = 1)
    {
        Alone(dialog);
        if (OS.GetCmdlineUserArgs().Contains("--parts") && frames > 1)
        {
            if (dialog.Host.Controller.PartHost == null) Parts((AsContainer)dialog.Host.Entity, dialog.Name);
            else if (dialog == CastDialog) Say($"  ours: frame {hud.CastingBar.Bar.Frame}, fill {hud.CastingBar.Bar.Share * 377:0.###}, tick {tick:0.##}");
            else Say($"  ours: frame {hud.KillCount.Counter.Frame}, tick {tick:0.##}");
        }
        await Frames(frames);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var all = GetViewport().GetTexture().GetImage();
        var e = (AsDisplayObject)dialog.Host.Entity;
        // the counter's movie holds its picture at a place inside a clip that stays at the corner
        double x = e.x, y = e.y;
        if (dialog == KillDialog) (x, y) = ((AsContainer)e).Children[0].LocalToGlobal(0, 0);
        placed[dialog.Host.Controller.PartHost == null ? 0 : 1] = (x, y);
        var at = dialog.View.GetGlobalTransformWithCanvas() * new Rect2((float)(x + room.X) - More, (float)(y + room.Y) - More, (float)room.W + 2 * More, (float)room.H + 2 * More);
        var part = all.GetRegion(new Rect2I((Vector2I)at.Position.Round(), (Vector2I)at.Size.Round()).Intersection(new Rect2I(Vector2I.Zero, all.GetSize())));
        part.Convert(Image.Format.Rgb8);
        if (Ink(part).Size.X == 0 && unseen.Add($"{dialog.Name} {tick}"))
        {
            var way = new List<string>();
            for (Node n = dialog.View; n != null; n = n.GetParent())
                if (n is CanvasItem i && (!i.Visible || i.Modulate.A < 1 || i.SelfModulate.A < 1)) way.Add($"{n.Name} visible {i.Visible}, alpha {i.Modulate.A} {i.SelfModulate.A}");
                else if (n is CanvasLayer { Visible: false }) way.Add($"{n.Name} hidden");
            Say($"  nothing seen of {dialog.Name}: clip visible {e.visible}, alpha {e.alpha}; on the way up: {(way.Count == 0 ? "all shown" : string.Join("; ", way))}; tick {tick}");
        }
        return part;
    }

    /// <summary>The picture without what is written on the cast bar, for a text the two forms write in another way on purpose.</summary>
    void Unwritten(Image part)
    {
        var scale = CastDialog.View.GetGlobalTransformWithCanvas().Scale;
        var caption = new Rect2(10 + More - 2, 9 + More - 4, 376, 27);
        part.FillRect(new Rect2I((Vector2I)(caption.Position * scale).Round(), (Vector2I)(caption.Size * scale).Round()), Back);
    }

    /// <summary>The darkest and the brightest each pixel of our bar gets while its gloss and its sparks run, which go by the engine's
    /// own clock.</summary>
    async Task<(byte[] Least, byte[] Most, Vector2I Size)> Range()
    {
        byte[] least = null, most = null;
        Vector2I size = default;
        for (int i = 0; i < 16; i++)
        {
            using var part = await Drawn(CastDialog, NativeCastBar.Room, 3);
            var now = part.GetData();
            size = part.GetSize();
            if (least == null) { (least, most) = (now, (byte[])now.Clone()); continue; }
            for (int k = 0; k < now.Length; k++) (least[k], most[k]) = (Math.Min(least[k], now[k]), Math.Max(most[k], now[k]));
        }
        return (least, most, size);
    }

    /// <summary>A name longer than the bar: all that it adds to the picture lies in the bar's inside, and as far from its left end as
    /// from its right. A pixel is the name's when it is never what it is without the name.</summary>
    void Inside(string name, (byte[] Least, byte[] Most, Vector2I Size) ours, (byte[] Least, byte[] Most, Vector2I Size) bare)
    {
        var scale = CastDialog.View.GetGlobalTransformWithCanvas().Scale;
        int left = int.MaxValue, right = -1, top = int.MaxValue, bottom = -1;
        for (int i = 0; i < ours.Least.Length; i++)
        {
            if (ours.Least[i] <= bare.Most[i] + 20 && ours.Most[i] >= bare.Least[i] - 20) continue;
            int x = i / 3 % ours.Size.X, y = i / 3 / ours.Size.X;
            (left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x + 1), Math.Min(top, y), Math.Max(bottom, y + 1));
        }
        if (right < 0) { Fail($"{name}: the name is not written"); return; }
        // in the movie's pixels, from the bar's own corner
        float l = left / scale.X - More, r = right / scale.X - More, t = top / scale.Y - More, u = bottom / scale.Y - More;
        Say($"{name}: the name stands at {l:0.0} to {r:0.0}, {t:0.0} to {u:0.0} of a bar of 388 x 36");
        if (l < 6 || r > 382 || t < 6 || u > 30) Fail($"{name}: the name leaves the bar");
        if (Math.Abs(l - (388 - r)) > 4) Fail($"{name}: the name is not in the middle");
    }

    /// <summary>The pixels that differ clearly; those in a line one pixel wide apart (a picture's edge at a part of a pixel).</summary>
    static (int Apart, int Lines) Differ(byte[] p, byte[] q, byte[] d)
    {
        int apart = 0, lines = 0;
        bool before = false, one = false;
        for (int i = 0; i + 2 < p.Length; i += 3)
        {
            int m = 0;
            for (int k = 0; k < 3; k++)
            {
                int by = Math.Abs(p[i + k] - q[i + k]);
                m = Math.Max(m, by);
                if (d != null) d[i + k] = (byte)Math.Min(255, by * 4);
            }
            bool far = m > 16;
            if (far && before) { apart += one ? 2 : 1; one = false; }
            else if (far) one = true;
            else if (one) { lines++; one = false; }
            before = far;
        }
        return (apart, lines);
    }

    /// <summary>The box of what is drawn over the plain ground.</summary>
    static Rect2I Ink(Image a)
    {
        byte[] p = a.GetData();
        int w = a.GetWidth(), h = a.GetHeight(), l = w, t = h, r = -1, b = -1;
        for (int y = 0, i = 0; y < h; y++)
            for (int x = 0; x < w; x++, i += 3)
            {
                if (Math.Abs(p[i] - Back.R8) + Math.Abs(p[i + 1] - Back.G8) + Math.Abs(p[i + 2] - Back.B8) < 48) continue;
                (l, t, r, b) = (Math.Min(l, x), Math.Min(t, y), Math.Max(r, x), Math.Max(b, y));
            }
        return r < 0 ? default : new Rect2I(l, t, r - l + 1, b - t + 1);
    }

    void Judge(string name, Image movie, Image ours, bool shown = true)
    {
        int allow = int.TryParse(Arg("--allow"), out int n) ? n : 60;
        if (movie.GetSize() != ours.GetSize()) { Fail($"{name}: {movie.GetSize()} and {ours.GetSize()}"); return; }
        var size = movie.GetSize();
        var d = new byte[size.X * size.Y * 3];
        var (apart, lines) = Differ(movie.GetData(), ours.GetData(), d);
        Rect2I a = Ink(movie), b = Ink(ours);
        var off = new[] { b.Position.X - a.Position.X, b.Position.Y - a.Position.Y, b.End.X - a.End.X, b.End.Y - a.End.Y };
        Say($"{name}: {apart} pixels differ clearly, {lines} in lines one pixel wide; drawn {a.Size.X}x{a.Size.Y}, edges off by {string.Join(" ", off)}; at {placed[0]} and {placed[1]}");
        if (Math.Abs(placed[0].X - placed[1].X) + Math.Abs(placed[0].Y - placed[1].Y) > .02) Fail($"{name}: it stands at {placed[1]}, not {placed[0]}");
        if (apart > allow) Fail($"{name}: {apart} pixels differ");
        // a bar that only begins to show has no edges yet when a loop's moment decides which of its pixels can be seen
        if ((shown || a.Size.X > 0 && b.Size.X > 0) && off.Any(o => Math.Abs(o) > 1)) Fail($"{name}: an edge stands off");
        if (shown && (a.Size.X == 0 || b.Size.X == 0)) Fail($"{name}: nothing is drawn");
        if (Arg("--out") is not { } dir) return;
        using var diff = Image.CreateFromData(size.X, size.Y, false, Image.Format.Rgb8, d);
        using var sheet = Image.CreateEmpty(size.X, size.Y * 3 + 8, false, Image.Format.Rgb8);
        sheet.Fill(Colors.Magenta);
        var whole = new Rect2I(Vector2I.Zero, size);
        sheet.BlitRect(movie, whole, Vector2I.Zero);
        sheet.BlitRect(ours, whole, new Vector2I(0, size.Y + 4));
        sheet.BlitRect(diff, whole, new Vector2I(0, size.Y * 2 + 8));
        sheet.SavePng($"{dir}/{name}.png");
    }

    // ---- the kill counter

    /// <summary>No combo, and the counter of the mode.</summary>
    void NoCombo(bool classic)
    {
        Mode(classic);
        tick += 60_000;
        Step(40);
    }

    async Task Kills(string name, int kills, params int[] at)
    {
        if (!Asked("kill-" + name)) return;
        var seen = new List<Image>();
        foreach (bool classic in new[] { true, false })
        {
            NoCombo(classic);
            Begin(() => { for (int i = 0; i < kills; i++) hud.KillCount.OnHitRecord(Self, Self, true, 10, 0, false, 20, 20); });
            int now = 0;
            foreach (int f in at)
            {
                // from 1000 on: that many frames after the counter began to leave
                if (f >= 1000 && now < 1000) { Begin(hud.KillCount.Hide); now = 1000; }
                Step(f - now);
                now = f;
                seen.Add(await Drawn(KillDialog, NativeKillCount.Room, 3));
            }
        }
        for (int i = 0; i < at.Length; i++) Judge($"kill-{name}-{(at[i] < 1000 ? "in" : "out")}{at[i] % 1000:00}", seen[i], seen[i + at.Length], at[i] < 1030);
        foreach (var p in seen) p.Dispose();
    }

    // ---- the cast bar

    const string Long = "A Skill With A Very Long Name That Does Not Fit Into The Bar Of A Cast Anywhere At All";

    /// <summary>One cast in both modes; ours first, then the movie with its loops run on until they stand as ours do.</summary>
    async Task Cast(string name, string show = "show", string color = "yellow", string text = "Fire Wave", bool time = false, int loops = 60, float start = 0, bool words = true, params int[] at)
    {
        if (!Asked("cast-" + name)) return;
        if (at.Length == 0) at = new[] { 70 };
        var p = new CastingParam { Duration = 2500, Text = text, ShowTime = time, Str18 = show, Str20 = color, Start = start, End = "Done" };
        foreach (int f in at)
        {
            void Play(bool classic)
            {
                // a cast that still runs would go on in the other form, and this one would break it off
                hud.CastingBar.Cancel();
                Mode(classic);
                Step(60);
                Begin(() => hud.CastingBar.StartCasting(null, p));
                Step(f < 1000 ? f : 100);
                if (f < 1000) return;
                Begin(() => hud.CastingBar.Cancel());
                Step(f - 1000);
            }
            Play(false);
            using var ours = await Drawn(CastDialog, NativeCastBar.Room, 3);
            if (!words)
            {
                // the same moment with and without the name: the whole name stands inside the bar
                ours.SavePng($"{Arg("--out")}/cast-{name}-name.png");
                var with = await Range();
                hud.CastingBar.Bar.SetText("");
                Inside($"cast-{name}", with, await Range());
            }
            Play(true);
            // the bar's own timeline stands, the loops inside it run on
            CastDialog.Host.Invoke(CastDialog.Host.Entity, "stop");
            Image nearest = null;
            int least = int.MaxValue;
            byte[] want = ours.GetData();
            for (int i = 0; i < loops && least > 0; i++)
            {
                var movie = await Drawn(CastDialog, NativeCastBar.Room, i == 0 ? 3 : 1);
                var (apart, lines) = movie.GetSize() == ours.GetSize() ? Differ(movie.GetData(), want, null) : (int.MaxValue - 1, 0);
                if (apart + lines < least) { nearest?.Dispose(); (nearest, least) = (movie, apart + lines); }
                else movie.Dispose();
                CastDialog.Player.Advance(Frame, 1);
            }
            if (!words)
            {
                Unwritten(nearest);
                Unwritten(ours);
            }
            Judge($"cast-{name}-{(f < 1000 ? "in" : "out")}{f % 1000:00}", nearest, ours, f is > 4 and < 1037);
            nearest.Dispose();
            hud.CastingBar.Cancel();
        }
    }

    // ---- the switch

    async Task Switch()
    {
        if (!Asked("switch")) return;
        NoCombo(true);
        for (int i = 0; i < 25; i++) hud.KillCount.OnHitRecord(Self, Self, true, 10, 0, false, 20, 20);
        hud.CastingBar.StartCasting(null, new CastingParam { Duration = 9000, Text = "Fire Wave" });
        Step(80);
        await Frames(3);
        var dialogs = new Func<MovieDialog>[] { () => KillDialog, () => CastDialog };
        // the other parts change their form too and may bring nodes of their own: what counts is which parts lie under each. The
        // controller of a part stays the same one
        List<UiController> Under(MovieDialog d) => d.GetParent().GetChildren().OfType<MovieDialog>().TakeWhile(m => m != d).Select(m => m.Host?.Controller).Where(c => c != null).ToList();
        List<UiController> Over(MovieDialog d) => d.GetParent().GetChildren().OfType<MovieDialog>().SkipWhile(m => m != d).Skip(1).Select(m => m.Host?.Controller).Where(c => c != null).ToList();
        var slots = dialogs.Select(d => (Parent: d().GetParent(), Under: Under(d()), Over: Over(d()))).ToArray();
        if (slots.Any(s => s.Under.Count == 0 && s.Over.Count == 0)) Fail("switch: no other parts to compare the order with");
        var met = new List<string>();
        for (int turn = 0; turn < 4; turn++)
        {
            bool classic = turn % 2 == 0;
            Mode(classic);
            Step(3);
            await Frames(3);
            if (hud.KillCount.Shown != 25 || !hud.CastingBar.IsCasting) Fail($"switch {turn}: the combo or the cast is gone");
            for (int i = 0; i < 2; i++)
                if (dialogs[i]().GetParent() != slots[i].Parent || Under(dialogs[i]()).Intersect(slots[i].Over).Any() || Over(dialogs[i]()).Intersect(slots[i].Under).Any()) Fail($"switch {turn}: {dialogs[i]().Name} stands at another place among the parts");
            string On(MovieDialog d, double x, double y)
            {
                var e = (AsDisplayObject)d.Host.Entity;
                return d.Player.MouseTarget(e.x + x, e.y + y) is null or AsStage ? "nothing" : "a part";
            }
            met.Add(On(KillDialog, 60, 50) + " " + On(CastDialog, 50, 0));
            foreach (var (d, canvas) in new[] { (KillDialog, "KillCount"), (CastDialog, "CastBar") })
            {
                var own = d.View.FindChild(canvas, true, false);
                if (own != null == classic) Fail($"switch {turn}: {canvas} canvas {own != null} (original {classic})");
                if (own == null || canvas != "KillCount") continue;
                Step(70);
                await Frames(3);
                if (own.IsProcessing()) Fail("the still counter runs every frame");
            }
        }
        Say("the mouse meets " + string.Join(", ", met));
        if (met.Distinct().Count() != 1) Fail("the mouse meets something else over the two forms");
        hud.CastingBar.Cancel();
        Step(60);
        await Frames(3);
        if (CastDialog.View.FindChild("CastBar", true, false) is { } bar && bar.IsProcessing()) Fail("the ended cast bar runs every frame");
    }

    // ---- what they cost

    /// <summary>Frames of a fight (a kill every 20 frames past two grades, casts of every way, some broken off) and of a rest, timed
    /// over the controllers, the views and our own drawing. Every round is the same frames again and a frame counts with its fastest
    /// round, so other programs on the machine do not count.</summary>
    async Task Cost()
    {
        const int rounds = 6;
        string[] whats = { "fight", "rest" }, parts = { "controllers", "views", "canvases" };
        var least = new Dictionary<(string, bool), double[][]>();
        var bytes = new Dictionary<(string, bool), long[]>();
        for (int round = -1; round < rounds; round++)
            foreach (bool classic in new[] { true, false })
                foreach (string what in whats)
                {
                    if (what == "fight")
                    {
                        // our canvases are made when their parts show for the first time
                        NoCombo(classic);
                        for (int i = 0; i < 25; i++) hud.KillCount.OnHitRecord(Self, Self, true, 10, 0, false, 20, 20);
                        Fight(0);
                        Step(10);
                        await Frames(5);
                    }
                    hud.CastingBar.Cancel();
                    hud.KillCount.Hide();
                    tick += 60_000;
                    Step(120);
                    await Frames(5);
                    // looked up here: the search itself allocates
                    var (kills, cast) = (Own(KillDialog, "KillCount"), Own(CastDialog, "CastBar"));
                    if (!classic && (kills == null || cast == null)) { Fail("our canvases are not there"); return; }
                    if (!least.TryGetValue((what, classic), out var fast)) least[(what, classic)] = fast = parts.Select(_ => Enumerable.Repeat(1e9, 600).ToArray()).ToArray();
                    var made = bytes[(what, classic)] = new long[3];
                    for (int f = 0; f < 600; f++)
                    {
                        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                        tick += Frame;
                        for (int k = 0; k < 3; k++)
                        {
                            long b0 = GC.GetAllocatedBytesForCurrentThread(), t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                            if (k == 0)
                            {
                                if (what == "fight") Fight(f);
                                hud.KillCount.Process();
                                hud.CastingBar.Process();
                            }
                            else if (k == 1) { Turn(KillDialog); Turn(CastDialog); }
                            else
                            {
                                if (kills != null && kills.IsProcessing()) kills._Process(Frame / 1000);
                                if (cast != null && cast.IsProcessing()) cast._Process(Frame / 1000);
                            }
                            double us = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMicroseconds;
                            made[k] += GC.GetAllocatedBytesForCurrentThread() - b0;
                            if (round >= 0) fast[k][f] = Math.Min(fast[k][f], us);     // the first one only warms up
                        }
                    }
                }
        var mean = new Dictionary<(string, bool), double>();
        foreach (var (key, fast) in least)
        {
            var whole = Enumerable.Range(0, 600).Select(f => fast[0][f] + fast[1][f] + fast[2][f]).ToArray();
            mean[key] = whole.Average();
            Say($"cost {key.Item1}, {(key.Item2 ? "movies" : "ours")}: {whole.Average():0.0} us a frame, worst {whole.Max():0}; "
                + string.Join(", ", parts.Select((n, k) => $"{n} {fast[k].Average():0.0} us, worst {fast[k].Max():0}, {bytes[key][k] / 600.0:0.#} bytes a frame")));
        }
        var rest = bytes[("rest", false)];
        if (rest[0] + rest[2] > 0) Fail($"at rest the controllers made {rest[0]} bytes and our canvases {rest[2]}");
        foreach (string what in whats)
            if (mean[(what, false)] > mean[(what, true)]) Fail($"{what}: ours costs more than the movies");

        static Node Own(MovieDialog d, string canvas) => d.Host.Controller.PartHost == null ? null : d.View.FindChild(canvas, true, false);

        static void Turn(MovieDialog d)
        {
            d.View.AutoPlay = true;
            d.View._Process(Frame / 1000);
            d.View.AutoPlay = false;
        }
        void Fight(int f)
        {
            if (f % 20 == 0) hud.KillCount.OnHitRecord(Self, Self, true, 10, 0, false, 20, 20);
            int way = f / 100 % 3;
            if (f % 100 == 0)
                hud.CastingBar.StartCasting(null, new CastingParam
                {
                    Duration = 1500, ShowTime = way != 1, Text = "Fire Wave", End = "Done", N10 = way == 2 ? 1 : 0,
                    Str18 = way switch { 1 => "showBlue", 2 => "showchargingred_start", _ => "show" }, Str20 = way switch { 1 => "blue", 2 => "red2", _ => "yellow" },
                });
            else if (way == 2 && f % 100 == 50) hud.CastingBar.Cancel();
        }
    }

    async Task Run()
    {
        hud.KillCount.TickMs = () => (uint)tick;
        hud.CastingBar.NowMs = () => (long)tick;
        if (OS.GetCmdlineUserArgs().Contains("--cost")) { await Cost(); return; }
        var ground = new CanvasLayer { Layer = 9 };
        AddChild(ground);
        ground.AddChild(new ColorRect { Color = Back, Size = new Vector2(8000, 5000), MouseFilter = Control.MouseFilterEnum.Ignore });

        bool original = Settings.OriginalInventory, font = Settings.ReadableFont;
        (int text, int scale) = (Settings.TextSize, Settings.UiScale);
        void Scale(int percent) { Settings.UiScale = percent; UiScale.SetExtraScale(percent); }

        await Switch();
        int[] whole = { 1, 3, 6, 10, 16, 24, 40, 75, 1002, 1006, 1012, 1035 };
        await Kills("grade1", 7, whole);
        await Kills("grade2", 38, whole);
        await Kills("grade3", 196, whole);
        await Kills("most", 12345, 75);

        await Cast("yellow", at: new[] { 2, 6, 12, 25, 70, 1003, 1008, 1016, 1030, 1040 });
        await Cast("blue", "showBlue", "blue", at: new[] { 4, 15, 30, 50, 70 });
        await Cast("green", color: "green", time: true);
        await Cast("red", color: "red", time: true);
        await Cast("red2", "showchargingred_start", "red2", at: new[] { 4, 20, 40 });
        await Cast("full", "showchargingred_start", "red2", start: 1, loops: 420);
        await Cast("empty", text: "", at: new[] { 22 });
        // a name the movie cuts at the end of the bar is written smaller by ours: only the bar round it is compared
        await Cast("long", text: Long, time: true, words: false);
        // Korean, Japanese, Chinese and Thai
        await Cast("korean", text: "\uB9C8\uB098 \uCDA9\uC804");
        await Cast("japanese", text: "\u30B9\u30AD\u30EB\u3092\u6E96\u5099\u3057\u3066\u3044\u307E\u3059");
        await Cast("chinese", text: "\u6280\u80FD\u84C4\u529B\u4E2D");
        await Cast("thai", text: "\u0E01\u0E33\u0E25\u0E31\u0E07\u0E43\u0E0A\u0E49\u0E17\u0E31\u0E01\u0E29\u0E30");

        async Task All(string how)
        {
            await Kills("grade3-" + how, 1234, 75);
            await Kills("grade2-" + how, 38, 75);
            await Cast("yellow-" + how, time: true);
            await Cast("long-" + how, text: Long, words: false);
        }
        foreach (int percent in new[] { 125, 150 }) { Settings.TextSize = percent; await All("text" + percent); }
        Settings.TextSize = text;
        Settings.ReadableFont = !font;
        await All("font");
        Settings.ReadableFont = font;
        Scale(150);
        await Frames(10);
        await All("scale150");
        Scale(scale);
        foreach (var size in new[] { new Vector2I(1024, 768), new Vector2I(1920, 1080), new Vector2I(2400, 1080), new Vector2I(2560, 1440), new Vector2I(3840, 2160) })
        {
            GetWindow().Size = size;
            await Frames(10);
            if (GetWindow().Size != size) Fail($"the window is {GetWindow().Size}, not {size}");
            await All($"window{size.X}x{size.Y}");
        }
        Mode(original);
    }
}
