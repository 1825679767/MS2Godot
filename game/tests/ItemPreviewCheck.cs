using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using Ms2.Avm2;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2.Ui.Items;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Scene check (res://tests/item_preview.tscn, needs the game data and a display) of the picture or film under an item's tooltip,
/// for the client's own tooltips and, with --window-ui=classic, for the tooltip movie's:
/// <list type="bullet">
/// <item>a picture stands in its box at its own size; a worker decodes it at the first open, and the second open shows it at once
/// and decodes nothing;</item>
/// <item>a tooltip closed before its picture is there lets it go;</item>
/// <item>a film runs, a closed tooltip's player holds nothing, and of a compared pair one film runs;</item>
/// <item>an item whose file the packs lack opens no box;</item>
/// <item>of the items the mouse only passed, no film and no picture is read once its tooltip is gone;</item>
/// <item>a tooltip the delay option holds back reads no film before it shows;</item>
/// <item>a film with a sound plays it on the movie bus, a film stops while the UI is hidden, and one under a newer tooltip is covered;</item>
/// <item>the box stands on the screen wherever the item is; 50 films opened and closed leave no thread, file or texture.</item>
/// </list>
/// Prints what a picture costs at the first and the second open, and what a film costs per frame. MS2_PREVIEW_SHOTS=&lt;dir&gt; saves the screens. Quits with 0 when
/// it holds, else 1.
/// </summary>
public partial class ItemPreviewCheck : Node
{
    const int Named = 70300006, Film = 34000016, OtherFilm = 20210001, LargeFilm = 20910005, Lacking = 70700019;      // OtherFilm has a sound
    static readonly int[] Closed = { 70300001, 70300002, 70300003, 70300004, 70300005, 70300007, 70300008, 70300009 };

    readonly List<string> fails = new();
    readonly Dictionary<string, object> rect = new() { ["x"] = 300.0, ["y"] = 60.0, ["width"] = 40.0, ["height"] = 40.0 };
    TooltipLayer layer;
    UiAssets assets;
    UiModel model;
    int next = 100;

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception e) { GD.PrintErr($"item preview: FAIL {e}"); GetTree().Quit(1); }
    }

    void Is(bool ok, string what) { if (!ok) fails.Add(what); }
    async System.Threading.Tasks.Task Frame(int n = 1) { while (n-- > 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    bool Native => layer.Items.Tips.Shown.Count > 0;
    int Waiting => layer.PicturesWaiting + layer.Items.PicturesWaiting;
    IEnumerable<VideoPlayerNode> Players => layer.Films.Select(f => f.Player).Concat(layer.Items.Films);

    Dictionary<string, object> Data(int id)
    {
        var t = new ItemTooltip(model, 0) { Localize = k => k };
        return t.FillById(id, 1) ? new Dictionary<string, object>(t.Data) : null;
    }

    int Open(object data)
    {
        UiHost.Tooltips.Call("createTooltip", new[] { ++next, data, rect });
        return next;
    }

    static void Close(int id) => UiHost.Tooltips.Call("destroyTooltip", new object[] { id });

    async System.Threading.Tasks.Task<Image> Shot(string name)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var img = GetViewport().GetTexture().GetImage();
        img.Convert(Image.Format.Rgba8);
        if (System.Environment.GetEnvironmentVariable("MS2_PREVIEW_SHOTS") is { Length: > 0 } dir)
            img.SavePng($"{dir}/{name}.png");
        return img;
    }

    async System.Threading.Tasks.Task<bool> Until(Func<bool> done, int frames = 1200)
    {
        for (int i = 0; i < frames && !done(); i++) await Frame();
        return done();
    }

    async System.Threading.Tasks.Task Run()
    {
        layer = TooltipLayer.Ensure(this);
        if (layer == null) { GD.PrintErr("item preview: no data"); GetTree().Quit(1); return; }
        var packs = PackSet.Shared(Settings.DataDir);
        assets = UiAssets.Shared(packs);
        model = new UiModel(GameTables.Shared(packs, assets.Language)) { HasLocalPlayer = true };      // without one, no lines under the icon
        layer.PrepareItems();

        // the tooltip's own art, texts and icon first, so the opens below differ by the preview only
        var plain = Data(Named);
        string file = plain?["itemMovie"] as string;
        string entry = As3View.PackImage("img://icon:" + file);
        Is(!string.IsNullOrEmpty(entry), $"item {Named} names a picture (\"{file}\")");
        plain["itemMovie"] = "";
        bool wantNative = !Settings.OriginalInventory;
        await Until(() =>
        {
            int id = Open(plain);
            bool up = wantNative ? Native : layer.Controller.Open.Count > 0;
            Close(id);
            return up;
        });
        int first = Open(plain);
        await Frame(20);
        Is(Native == wantNative, $"the tooltips are drawn by the {(wantNative ? "client" : "movie")}");
        Close(first);
        await Frame(5);

        // what the read and decode cost when the main thread did them
        var watch = Stopwatch.StartNew();
        using var source = Pixels(new UiAssets(packs).ImageFile(entry));
        double decodeMs = watch.Elapsed.TotalMilliseconds;
        Is(source != null, $"{entry} decodes");

        await Pictures(source, decodeMs);
        await ClosedEarly();
        await Films();
        await Sound();
        await Hidden();
        await HeldBack();
        await Covered(source);
        await Corners();
        await BesideAnother(packs);
        await PassedOver();
        await Cost(packs);
        await Fifty();

        int lacking = Open(Data(Lacking));
        await Frame(10);
        Is(!Players.Any(p => p.MovieName != null && p.Playing) && !HasBox(Data(Lacking)), $"item {Lacking} opens a box for a file the packs lack");
        await Shot("lacking");
        Close(lacking);

        GD.Print($"item preview: {(fails.Count == 0 ? "ok" : "FAIL " + string.Join("; ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static bool HasBox(Dictionary<string, object> data) => data["itemMovie"] is string { Length: > 0 };

    static Image Pixels(Texture2D tex)
    {
        var img = tex?.GetImage();
        img?.Convert(Image.Format.Rgba8);
        return img;
    }

    async System.Threading.Tasks.Task Pictures(Image source, double decodeMs)
    {
        double[] call = new double[2], shown = new double[2], frame = new double[2];
        Vector2I?[] at = new Vector2I?[2];
        for (int i = 0; i < 2; i++)
        {
            var data = Data(Named);
            int soon = assets.ImagesSoon, decodes = assets.ImageDecodes;
            await Frame();
            var watch = Stopwatch.StartNew();
            int id = Open(data);
            call[i] = watch.Elapsed.TotalMilliseconds;
            await Frame();
            frame[i] = watch.Elapsed.TotalMilliseconds;
            if (i == 1) Is(Waiting == 0, "the second open waits for its picture");
            // the movie asks for its picture in the frame after it is made
            if (i == 0) Is(await Until(() => assets.ImagesSoon > soon && Waiting == 0), "the picture never came");
            shown[i] = watch.Elapsed.TotalMilliseconds;
            await Frame(3);
            using var shot = await Shot($"picture{i + 1}");
            at[i] = Find(shot, source);
            Is(assets.ImagesSoon - soon == (i == 0 ? 1 : 0), $"open {i + 1}: {assets.ImagesSoon - soon} pictures read by a worker");
            Is(assets.ImageDecodes == decodes, $"open {i + 1}: {assets.ImageDecodes - decodes} pictures decoded on the main thread");
            Is(at[i] != null, $"open {i + 1}: the picture is not on the screen at its own size");
            Close(id);
            await Frame(5);
        }
        Is(at[0] == at[1], $"the picture stands at {at[0]} and then at {at[1]}");
        using var after = await Shot("closed");
        Is(Find(after, source) == null, "the picture stays after its tooltip closed");
        GD.Print($"item preview: picture {source.GetWidth()}x{source.GetHeight()} at {at[0]} in scale {layer.Items.GetGlobalTransformWithCanvas().Scale.X:F3}; read and decode {decodeMs:F2} ms, on a worker; " +
                 $"first open: call {call[0]:F2} ms, there after {shown[0]:F1} ms; second open: call {call[1]:F2} ms, with its frame {frame[1]:F1} ms");
    }

    async System.Threading.Tasks.Task ClosedEarly()
    {
        int tried = 0;
        foreach (int item in Closed)
        {
            if (Data(item) is not { } data || !HasBox(data)) continue;
            // its icon first: that one is no preview
            int bare = Open(new Dictionary<string, object>(data) { ["itemMovie"] = "" });
            await Frame(5);
            Close(bare);
            await Frame(2);
            int soon = assets.ImagesSoon, decodes = assets.ImageDecodes;
            Close(Open(data));      // in one frame: the movie's loader asks for the picture in the next one
            await Frame(5);
            // no worker decodes while this thread has the gate, so the picture cannot be there before the close
            System.Threading.Monitor.Enter(EngineCalls.Gate);
            bool waited;
            try
            {
                int id = Open(data);
                for (int i = 0; i < 5 && Waiting == 0; i++) await Frame();
                waited = Waiting > 0;
                Close(id);
                Is(Waiting == 0, $"item {item}: its picture is waited for after the tooltip closed");
            }
            finally { System.Threading.Monitor.Exit(EngineCalls.Gate); }
            await Frame(30);
            Is(waited, $"item {item}: no picture was waited for");
            tried++;
            Is(assets.ImagesSoon == soon, $"item {item}: a picture nobody waits for arrived");
            Is(assets.ImageDecodes == decodes, $"item {item}: its picture was decoded on the main thread after the tooltip closed");
        }
        Is(tried > 0, "no item to close early");
    }

    async System.Threading.Tasks.Task Films()
    {
        int id = Open(Data(Film));
        Is(await Until(() => Players.Any(p => p.HasFrame)), $"the film of item {Film} never showed");
        var player = Players.FirstOrDefault(p => p.HasFrame);
        if (player != null)
        {
            double t = player.Time;
            using var one = await Shot("film1");
            Is(await Until(() => player.Time > t + 0.3), "the film stands");
            using var two = await Shot("film2");
            Is(!one.GetData().AsSpan().SequenceEqual(two.GetData()), "the film's picture does not change");
            Is(!player.SoundPlaying, "a tooltip's film has a sound");
            Close(id);
            await Frame(2);
            Is(!player.HasFrame && !player.Playing && player.Video == null, "a closed tooltip's player keeps its film");
        }
        else Close(id);

        // the hovered item's film runs, the other's stands at its first picture
        var hovered = new ItemTooltip(model, 0) { Localize = k => k };
        Item Of(int item) => Item.Create(model.Tables.Items, item, 1);
        if (!hovered.FillCompare(Of(Film), Of(OtherFilm))) { fails.Add("no compare tooltip"); return; }
        id = Open(hovered.Data);
        Is(await Until(() => Players.Count(p => p.HasFrame) == 2), $"{Players.Count(p => p.HasFrame)} films of a compared pair show");
        await Frame(30);
        var running = Players.Where(p => p.HasFrame && !p.Hold).ToList();
        Is(running.Count == 1, $"{running.Count} films run at once");
        Is(running.All(p => p.MovieName?.Contains($"{OtherFilm}") == true), $"{string.Join(", ", running.Select(p => p.MovieName))} runs, not the hovered item's film");
        foreach (var held in Players.Where(p => p.HasFrame && p.Hold))
        {
            double t = held.Time;
            await Frame(10);
            Is(held.Time == t, "a held film runs");
        }
        GD.Print($"item preview: compared pair runs {string.Join(", ", running.Select(p => p.MovieName))}");
        await Shot("pair");
        Close(id);
        await Frame(2);
        Is(!Players.Any(p => p.HasFrame || p.Playing), "a film goes on after its tooltip closed");
    }

    async System.Threading.Tasks.Task<VideoPlayerNode> Shown(string what)
    {
        Is(await Until(() => Players.Any(p => p.HasFrame)), $"{what}: no film showed");
        return Players.FirstOrDefault(p => p.HasFrame);
    }

    async System.Threading.Tasks.Task Sound()
    {
        int id = Open(Data(OtherFilm));
        if (await Shown("sound") is { } player)
        {
            await Frame(3);
            Is(player.SoundPlaying, "a film's sound does not play");
            Is(player.SoundBus == SoundBuses.Movie && player.SoundVolumeDb == 0, $"the sound is on {player.SoundBus} at {player.SoundVolumeDb} dB");
        }
        Close(id);
        await Frame(2);
        Is(!Players.Any(p => p.SoundPlaying), "a closed tooltip's film goes on sounding");
    }

    async System.Threading.Tasks.Task Hidden()
    {
        int id = Open(Data(OtherFilm));
        if (await Shown("hidden") is { } player)
        {
            MovieLayerHost.Layers.SetHudHidden(true);
            await Frame(3);
            double t = player.Time;
            await Frame(10);
            Is(player.Time == t || !player.Playing, "a film runs while the UI is hidden");
            Is(!player.SoundPlaying, "a film sounds while the UI is hidden");
            MovieLayerHost.Layers.SetHudHidden(false);
            await Until(() => Players.Any(p => p.HasFrame));
            t = Players.First().Time;
            Is(await Until(() => Players.Any(p => p.Time > t + 0.1), 300), "the film stands once the UI is back");
        }
        Close(id);
        await Frame(2);
    }

    /// <summary>A tooltip the delay option still holds back reads no film; its film comes with it.</summary>
    async System.Threading.Tasks.Task HeldBack()
    {
        int mode = TooltipDelay.Mode;
        TooltipDelay.Mode = TooltipDelay.Smooth;
        bool tried = false;
        for (int i = 0; i < 20 && !tried; i++)
        {
            await ToSignal(GetTree().CreateTimer(0.4), SceneTreeTimer.SignalName.Timeout);      // past the grace from slot to slot
            int read = VideoPlayerNode.FileReads;
            var watch = Stopwatch.StartNew();
            int id = Open(Data(Film));
            await Frame(2);
            tried = watch.Elapsed.TotalMilliseconds < TooltipDelay.SmoothFirstMs * 0.8;
            Close(id);
            await Frame(10);
            if (tried) Is(VideoPlayerNode.FileReads == read, "a tooltip that never showed read its film");
        }
        Is(tried, "no two frames fit into the delay");
        int shown = Open(Data(Film));
        await Shown("held back");
        Close(shown);
        TooltipDelay.Mode = mode;
        await Frame(2);
    }

    /// <summary>A running film under a newer tooltip's picture: nothing of it shows through.</summary>
    async System.Threading.Tasks.Task Covered(Image source)
    {
        int under = Open(Data(Film));
        if (await Shown("covered") is { } player)
        {
            int over = Open(Data(Named));
            await Until(() => Waiting == 0);
            await Frame(5);
            using var one = await Shot("covered1");
            double t = player.Time;
            Is(await Until(() => player.Time > t + 0.5), "the film under a tooltip without one stands");
            using var two = await Shot("covered2");
            var scale = layer.Items.GetGlobalTransformWithCanvas().Scale;
            if (Find(one, source) is { } at)
            {
                byte[] a = one.GetData(), b = two.GetData();
                int w = one.GetWidth(), changed = 0;
                for (int y = at.Y + 4; y < at.Y + (int)(source.GetHeight() * scale.Y) - 4; y++)
                    for (int x = at.X + 4; x < at.X + (int)(source.GetWidth() * scale.X) - 4; x++)
                    {
                        int i = (y * w + x) * 4;
                        if (Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2]) > 12) changed++;
                    }
                Is(changed == 0, $"{changed} pixels of a film move on the tooltip over it");
            }
            else fails.Add("the picture of the tooltip over a film is not whole on the screen");
            Close(over);
        }
        Close(under);
        await Frame(2);
    }

    async System.Threading.Tasks.Task Corners()
    {
        double w = layer.Movie.Player.StageW, h = layer.Movie.Player.StageH;
        foreach (int item in new[] { Film, Named })
            foreach (var (x, y) in new[] { (0.0, 0.0), (w - 40, 0), (0, h - 40), (w - 40, h - 40), (w / 2, h - 40), (w / 2, h / 2) })
            {
                (rect["x"], rect["y"]) = (x, y);
                var data = Data(item);
                int id = Open(data);
                await Frame(3);
                var box = Box(id);
                if (x > w / 2 && y > h / 2) using (await Shot($"corner{item}")) { }
                Is(box is { } r && r.X >= -1 && r.Y >= -1 && r.X + r.W <= w + 1 && r.Y + r.H <= h + 1, $"item {item} at {x:F0},{y:F0} of {w:F0}x{h:F0}: its tooltip stands at {box}");
                Close(id);
                await Frame();
            }
        (rect["x"], rect["y"]) = (300.0, 60.0);
    }

    // the open tooltip, its film box with it, on the stage
    (double X, double Y, double W, double H)? Box(int id)
    {
        if (Native) return layer.Items.Tips.Shown[^1] is var t ? (t.X, t.Y, t.Layout.Width, t.Layout.DrawnHeight) : null;
        if (layer.Controller.TooltipById(id) is not { } tip) return null;
        var host = layer.Movie.Host;       // the size it is placed by: its bounds take in the shine beside the panel
        return (tip.x, tip.y, Rt.ToNumber(host.Invoke(tip, "getRealW")), Rt.ToNumber(host.Invoke(tip, "getRealH")));
    }

    /// <summary>A cut scene's or the login's film at the same time: neither stops the other.</summary>
    async System.Threading.Tasks.Task BesideAnother(PackSet packs)
    {
        var other = new VideoPlayerNode { Visible = false };
        AddChild(other);
        Is(other.Play(packs, model.Tables.Items.Get(LargeFilm).Movie, loop: false), "the other film is not found");
        int id = Open(Data(Film));
        var player = await Shown("beside");
        Is(await Until(() => other.HasFrame), "the other film never showed");
        double t = other.Time, own = player?.Time ?? 0;
        Is(await Until(() => other.Time > t + 0.2 && player?.Time > own + 0.2), "two films do not run side by side");
        Close(id);
        await Frame(2);
        t = other.Time;
        await Frame(5);
        Is(other.HasFrame && other.Time > t, "the other film stops with the tooltip's");
        other.QueueFree();
        await Frame(2);
    }

    /// <summary>The mouse passes over a bag: what it left before its turn came is not read.</summary>
    async System.Threading.Tasks.Task PassedOver()
    {
        var items = model.Tables.Items;
        var all = items.Ids().Distinct().Order().Select(items.Get).Where(d => d != null && model.Tables.TooltipMovie(d) is { Length: > 0 }).DistinctBy(d => d.Movie).ToList();
        var films = all.Where(d => d.Movie.EndsWith(".usm", StringComparison.OrdinalIgnoreCase)).Take(61).Select(d => d.Id).ToArray();
        var pictures = all.Where(d => !d.Movie.EndsWith(".usm", StringComparison.OrdinalIgnoreCase) && !Closed.Contains(d.Id)).Take(60).Select(d => d.Id).ToArray();
        await VideoPlayerNode.Turn.WaitAsync();
        await UiAssets.ImageTurn.WaitAsync();
        int read = VideoPlayerNode.FileReads, decoded = assets.ImagesSoonRead, last;
        try
        {
            for (int i = 0; i < 30; i++)
                foreach (int item in new[] { films[i], pictures[i] })
                {
                    int id = Open(Data(item));
                    await Frame(2);
                    Close(id);
                }
            last = Open(Data(films[30]));
            await Frame(2);
        }
        finally { VideoPlayerNode.Turn.Release(); UiAssets.ImageTurn.Release(); }
        await Shown("the item the mouse stopped at");
        await Frame(20);
        Is(VideoPlayerNode.FileReads - read == 1, $"{VideoPlayerNode.FileReads - read} films read for 30 items passed and one looked at");
        Is(assets.ImagesSoonRead == decoded, $"{assets.ImagesSoonRead - decoded} pictures read for 30 items passed");
        Close(last);

        // as it goes in play, 30 items in a second
        foreach (var (name, list) in new[] { ("films", films[31..61]), ("pictures", pictures[30..60]) })
        {
            (read, decoded) = (VideoPlayerNode.FileReads, assets.ImagesSoonRead);
            double worst = 0;
            var clock = Stopwatch.StartNew();
            for (int i = 0; i < list.Length; i++)
            {
                int id = Open(Data(list[i]));
                do
                {
                    double from = clock.Elapsed.TotalMilliseconds;
                    await Frame();
                    worst = Math.Max(worst, clock.Elapsed.TotalMilliseconds - from);
                }
                while (clock.Elapsed.TotalSeconds < (i + 1) / 30.0);
                Close(id);
            }
            double passed = clock.Elapsed.TotalSeconds;
            await Until(() => VideoPlayerNode.Turn.CurrentCount == 1 && UiAssets.ImageTurn.CurrentCount == 1);
            GD.Print($"item preview: {list.Length} {name} passed in {passed:F2} s: {VideoPlayerNode.FileReads - read + assets.ImagesSoonRead - decoded} read, " +
                     $"quiet {(clock.Elapsed.TotalSeconds - passed) * 1000:F0} ms after the last, longest frame {worst:F1} ms");
        }
    }

    /// <summary>What a film costs: the decode on its worker, and the main thread's part (the planes' upload) with its managed bytes.</summary>
    async System.Threading.Tasks.Task Cost(PackSet packs)
    {
        foreach (int item in new[] { Film, OtherFilm, LargeFilm })
        {
            var video = VideoPlayerNode.Load(packs, model.Tables.Items.Get(item).Movie);
            int frames = 0;
            double most = 0;
            var watch = Stopwatch.StartNew();
            for (double from = 0; frames < 120 && video.Next() != null; frames++)
            {
                most = Math.Max(most, watch.Elapsed.TotalMilliseconds - from);
                from = watch.Elapsed.TotalMilliseconds;
            }
            double decode = watch.Elapsed.TotalMilliseconds / Math.Max(1, frames);
            int id = Open(Data(item));
            if (await Shown("cost") is { } player)
            {
                player.SetProcess(false);
                double sum = 0, worst = 0;
                long bytes = 0;
                const int N = 120;
                for (int i = 0; i < N; i++)
                {
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    watch.Restart();
                    player._Process(1 / video.FrameRate);
                    double ms = watch.Elapsed.TotalMilliseconds;
                    bytes += GC.GetAllocatedBytesForCurrentThread() - before;
                    sum += ms;
                    worst = Math.Max(worst, ms);
                    await Frame();
                }
                player.SetProcess(true);
                GD.Print($"item preview: film {video.Width}x{video.Height} at {video.FrameRate:F0}/s: decode {decode:F2} ms a frame ({most:F2} the longest) on its worker; " +
                         $"main thread {sum / N:F3} ms a frame ({worst:F2} the longest), {bytes / N} B");
            }
            Close(id);
            await Frame(2);
        }
    }

    async System.Threading.Tasks.Task Fifty()
    {
        async System.Threading.Tasks.Task Step(int i)
        {
            int id = Open(Data(i % 2 == 0 ? Film : OtherFilm));
            await Shown("fifty");
            Close(id);
            await Frame(2);
        }
        async System.Threading.Tasks.Task<(int Decoders, int Files, long Textures, int Nodes)> Count()
        {
            await Until(() => Decoders() == 0, 300);
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            await Frame(5);
            return (Decoders(), System.IO.Directory.GetFileSystemEntries("/proc/self/fd").Length, (long)Performance.GetMonitor(Performance.Monitor.RenderTextureMemUsed),
                (int)Performance.GetMonitor(Performance.Monitor.ObjectNodeCount));
        }
        for (int i = 0; i < 4; i++) await Step(i);
        var before = await Count();
        for (int i = 0; i < 50; i++) await Step(i);
        var after = await Count();
        GD.Print($"item preview: decoders, files, texture bytes, nodes: {before} before, {after} after 50 films");
        Is(after.Decoders == 0, $"{after.Decoders} decoder threads are left after 50 films");
        Is(after.Files <= before.Files + 2, $"{after.Files - before.Files} files are left open after 50 films");
        Is(after.Textures <= before.Textures + (1 << 20), $"{after.Textures - before.Textures} texture bytes are left after 50 films");
        Is(after.Nodes == before.Nodes, $"{after.Nodes - before.Nodes} nodes are left after 50 films");
    }

    // the player's decoder threads that live, by the name they carry
    static int Decoders()
    {
        int n = 0;
        foreach (var task in System.IO.Directory.GetDirectories("/proc/self/task"))
        {
            try { if (System.IO.File.ReadAllText(task + "/comm").Trim() == "usm decode") n++; }
            catch (System.IO.IOException) { }       // it ended meanwhile
        }
        return n;
    }

    /// <summary>Where the picture stands on the screen at its own size (in the tooltip layer's scale), or null: the place where
    /// sample points of it match best, half of them from its coloured part, if nearly all of them do.</summary>
    Vector2I? Find(Image shot, Image picture)
    {
        using var scaled = (Image)picture.Duplicate();
        var scale = layer.Items.GetGlobalTransformWithCanvas().Scale;
        scaled.Resize((int)Math.Round(picture.GetWidth() * scale.X), (int)Math.Round(picture.GetHeight() * scale.Y), Image.Interpolation.Bilinear);
        byte[] s = shot.GetData(), p = scaled.GetData();
        int sw = shot.GetWidth(), sh = shot.GetHeight(), pw = scaled.GetWidth(), ph = scaled.GetHeight();
        var plain = new List<(int X, int Y, int At)>();
        var coloured = new List<(int X, int Y, int At)>();
        for (int i = 0; i < 40000 && plain.Count + coloured.Count < 60; i++)
        {
            int x = 8 + (int)(i * 7919L % (pw - 16)), y = 8 + (int)(i * 104729L % (ph - 16)), at = (y * pw + x) * 4;
            if (p[at + 3] != 255) continue;
            int spread = Math.Max(p[at], Math.Max(p[at + 1], p[at + 2])) - Math.Min(p[at], Math.Min(p[at + 1], p[at + 2]));
            var into = spread > 60 ? coloured : plain;
            if (into.Count < 30) into.Add((x, y, at));
        }
        if (coloured.Count < 30) { fails.Add("the picture has too little colour to look for"); return null; }
        var points = coloured.Concat(plain).ToArray();
        int best = int.MaxValue;
        Vector2I? found = null;
        for (int y = 0; y + ph <= sh; y++)
            for (int x = 0; x + pw <= sw; x++)
            {
                int bad = 0, off = 0;
                foreach (var q in points)
                {
                    int at = ((y + q.Y) * sw + x + q.X) * 4;
                    int d = Math.Abs(s[at] - p[q.At]) + Math.Abs(s[at + 1] - p[q.At + 1]) + Math.Abs(s[at + 2] - p[q.At + 2]);
                    off += d;
                    if (d > 90 && ++bad > 10 || off >= best) { bad = 99; break; }
                }
                if (bad <= 10) (best, found) = (off, new Vector2I(x, y));
            }
        return found;
    }
}
